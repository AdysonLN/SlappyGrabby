using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// Ears, tails and hair: their bones aren't in the body's own skeleton but in the extra ones the game attaches (the face's
// skeleton holds the ears, the tail its own, the hair its own) - so they're looked up in all of them. Pulled, the chain
// bends toward the pull, shared along its links (the tip turns the most), and everything hanging off it goes along.
public sealed partial class Plugin {
    private static readonly WrittenOn<Written> looseWritten = new();   // (static: RotateSubtree keeps it up to date)
    private readonly HashSet<string> looseSaid = new();
    private readonly List<Vector3> looseLine = new();   // (scratch: an ear / tail as a line)

    /// <summary>A bone by name in any of the character's skeletons (the body's, the face's, the hair's, the tail's...).</summary>
    internal static unsafe bool FindAnyBone(nint actor, string name, out hkaPose* pose, out int index) {
        pose = null; index = -1;
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return false;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return false;
        var skeleton = characterBase->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return false;
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var partial = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(partial == null || partial->Skeleton == null || partial->Skeleton->Bones.Length > 4096) continue;
            var bones = partial->Skeleton->Bones;
            for(var i = 0; i < bones.Length; i++)
                if(BoneName.Is(BoneText(partial, i), name)) { pose = partial; index = i; return true; }
        }
        return false;
    }

    // a bone of the other skeletons, found by name once (looked for again only if its skeleton's gone - a redraw)
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Actor, string Name), (nint Pose, int Index)> anyBoneCache = ByAddress.Shared<(nint Actor, string Name), (nint Pose, int Index)>(k => k.Actor);   // (asked from the bone update too)
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Actor, string Name), long> anyBoneMissing = ByAddress.Shared<(nint Actor, string Name), long>(k => k.Actor);

    /// <summary>Like <see cref="FindAnyBone"/>, remembered (it's asked every frame by the skin points).</summary>
    internal static unsafe bool CachedAnyBone(nint actor, string name, out hkaPose* pose, out int index) {
        pose = null; index = -1;
        if(anyBoneCache.TryGetValue((actor, name), out var known) && known.Pose != 0 && StillPartial(actor, known.Pose) && StillBone((hkaPose*)known.Pose, known.Index, name)) {
            pose = (hkaPose*)known.Pose;
            index = known.Index;
            return index >= 0;
        }
        // (not found: not looked for again for a couple of seconds)
        if(anyBoneMissing.TryGetValue((actor, name), out var missedAt) && Environment.TickCount64 - missedAt < 2000) return false;
        var found = FindAnyBone(actor, name, out pose, out index);
        if(found) { anyBoneCache[(actor, name)] = ((nint)pose, index); anyBoneMissing.TryRemove((actor, name), out _); }
        else { anyBoneCache.TryRemove((actor, name), out _); anyBoneMissing[(actor, name)] = Environment.TickCount64; }
        return found;
    }

    /// <summary>Whether that bone's still the one of that name. (Someone turned into another race can have their new face's pose
    /// right where the old one was, its bones in another order: the lips were then found up by the nose, a cigarette with them.)</summary>
    internal static unsafe bool StillBone(hkaPose* pose, int index, string name) =>
        pose->Skeleton != null && index >= 0 && index < pose->Skeleton->Bones.Length &&
        BoneName.Is((byte*)((nint)pose->Skeleton->Bones[index].Name.StringAndFlag & ~1), name);

    /// <summary>Whether that's still one of the character's skeletons' poses.</summary>
    internal static unsafe bool StillPartial(nint actor, nint pose) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return false;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return false;
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++)
            if((nint)skeleton->PartialSkeletons[p].GetHavokPose(0) == pose) return true;
        return false;
    }

    /// <summary>The bones of the character's other skeletons (face, hair, tail...) that the body's doesn't have, with
    /// their rest transforms (model space): each from the nearest bone above it the body's skeleton does have.</summary>
    internal static unsafe void AddOtherSkeletons(nint actor, Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)> rest, Dictionary<string, string> parentsOut) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return;
        var skeleton = characterBase->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return;
        var known = new Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)>(rest);   // (the body's)
        for(var p = 1; p < skeleton->PartialSkeletonCount; p++) {
            var partial = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(partial == null || partial->Skeleton == null) continue;
            var bones = partial->Skeleton->Bones;
            var parents = partial->Skeleton->ParentIndices;
            var reference = partial->Skeleton->ReferencePose;
            if(bones.Length > 4096) continue;
            var names = new string[bones.Length];
            for(var i = 0; i < bones.Length; i++) names[i] = bones[i].Name.String ?? string.Empty;
            for(var i = 0; i < bones.Length; i++) {
                var name = names[i];
                if(string.IsNullOrEmpty(name) || rest.ContainsKey(name)) continue;
                if(parents[i] >= 0 && parents[i] < bones.Length) parentsOut[name] = names[parents[i]];
                // up to a bone the body has (or this skeleton's root), then down again by the rest pose
                var chain = new List<int>();
                (Vector3 At, Quaternion Turn, Vector3 Scale) from = (Vector3.Zero, Quaternion.Identity, Vector3.One);
                for(var b = i; b >= 0 && b < bones.Length; b = parents[b]) {
                    if(b != i && known.TryGetValue(names[b], out var anchor)) { from = anchor; break; }
                    chain.Add(b);
                }
                var (at, turn, scale) = from;
                for(var k = chain.Count - 1; k >= 0; k--) {
                    var local = reference[chain[k]];
                    at += Vector3.Transform(ToVector(local.Translation) * scale, turn);
                    turn = Quaternion.Normalize(turn * new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W));
                    scale *= ToVector(local.Scale);
                }
                rest[name] = (at, turn, scale);
            }
        }
    }

    /// <summary>An ear / tail / the lock of hair being pulled as a line (model space), base to tip (see ChainLine).</summary>
    private unsafe bool LooseLine(nint actor, ZoneDef zone, List<Vector3> points) {
        points.Clear();
        return LooseChain(actor, zone, out var pose, out var links, out _) && ChainLineShown(actor, pose, links, zone.Kind, points);
    }

    /// <summary>ChainLine where it's drawn: off the bone update, a crouched one's hair / ears moved with their head and a
    /// tail with their hips (the game's pose has them standing - CrouchShown).</summary>
    private unsafe bool ChainLineShown(nint actor, hkaPose* pose, List<int> links, ZoneKind kind, List<Vector3> points) {
        if(!ChainLine(actor, pose, links, kind, points)) return false;
        var part = kind == ZoneKind.Tail ? CrouchShiftHips : CrouchShiftHead;
        for(var i = 0; i < points.Count; i++) points[i] = CrouchShown(actor, points[i], part);
        var shift = PhoneHungShift(actor, pose);
        if(shift != Matrix4x4.Identity) for(var i = 0; i < points.Count; i++) points[i] = Vector3.Transform(points[i], shift);
        return true;
    }

    /// <summary>A chain as a line (model space), base to tip: through its links' joints and on past the last one to about
    /// where the tip is (a single bone: see OneBoneTip).</summary>
    private unsafe bool ChainLine(nint actor, hkaPose* pose, List<int> links, ZoneKind kind, List<Vector3> points) {
        points.Clear();
        hkQsTransformf last = default;
        foreach(var link in links) {
            if(!PeekModel(pose, link, out var bone)) break;   // (only read: this runs from the UI)
            var at = new Vector3(bone.Translation.X, bone.Translation.Y, bone.Translation.Z);
            if(!float.IsFinite(at.X)) break;
            points.Add(at);
            last = bone;
        }
        if(points.Count == 0) return false;
        if(points.Count == 1) points.Add(OneBoneTip(actor, pose, links[0], last, kind));
        else points.Add(points[^1] + (points[^1] - points[^2]) * 0.6f);
        return true;
    }

    /// <summary>About where a one-bone part's tip is (model space), its bone there: an ear's as measured (MeasuredBody.cs),
    /// else up and out from its bone, as ears go; a lock of hair down, and out from the head (its parent) the way it sits on it.</summary>
    private unsafe Vector3 OneBoneTip(nint actor, hkaPose* pose, int bone, hkQsTransformf now, ZoneKind kind) {
        var at = ToVector(now.Translation);
        if(kind == ZoneKind.Ears && config.MeasuredSpots && MeasuredEarTip(actor, pose, bone,
            ToMatrix(at, new Quaternion(now.Rotation.X, now.Rotation.Y, now.Rotation.Z, now.Rotation.W), ToVector(now.Scale)), out var tip)) return tip;
        if(kind != ZoneKind.Hair) return at + SafeNormal(Vector3.UnitY * 0.85f + Vector3.UnitX * MathF.Sign(at.X) * 0.5f, Vector3.UnitY) * 0.07f;
        var away = Vector3.Zero;
        var parents = pose->Skeleton->ParentIndices;
        if(bone >= 0 && bone < parents.Length) {
            int parent = parents[bone];
            if(PeekModel(pose, parent, out var head)) away = at - new Vector3(head.Translation.X, head.Translation.Y, head.Translation.Z);
        }
        away.Y = 0;
        return at + SafeNormal(-Vector3.UnitY * 0.85f + SafeNormal(away, Vector3.Zero) * 0.5f, -Vector3.UnitY) * 0.1f;
    }

    /// <summary>The point that far along a line (0 base .. 1 tip) and which way the line runs there - turning smoothly
    /// from one piece's way to the next's round each joint (at a joint itself, halfway between): a spot right on one (the
    /// tail dragged by its D bone) had which piece it was on decided by rounding, frame to frame, and the hand holding it
    /// flipped ~55° back and forth with it.</summary>
    internal static bool AlongLine(List<Vector3> points, float t, out Vector3 at, out Vector3 dir, out float total) {
        at = dir = default;
        total = 0;
        for(var i = 1; i < points.Count; i++) total += Vector3.Distance(points[i - 1], points[i]);
        if(points.Count < 2 || total < 1e-5f) return false;
        var want = total * Math.Clamp(t, 0, 1);
        for(var i = 1; i < points.Count; i++) {
            var piece = Vector3.Distance(points[i - 1], points[i]);
            if(want > piece && i < points.Count - 1) { want -= piece; continue; }
            var way = SafeNormal(points[i] - points[i - 1], Vector3.UnitY);
            var u = MathF.Min(want, piece);
            at = points[i - 1] + way * u;
            dir = way;
            // (near the joint before this piece: partway toward the piece before; near the one after: toward the next)
            if(i > 1) {
                var before = Vector3.Distance(points[i - 2], points[i - 1]);
                var blend = JointBlend * MathF.Min(piece, before);
                if(blend > 1e-6f && u < blend)
                    dir = SafeNormal(Vector3.Lerp(way, SafeNormal(points[i - 1] - points[i - 2], way), 0.5f * (1 - u / blend)), way);
            }
            if(i < points.Count - 1) {
                var after = Vector3.Distance(points[i], points[i + 1]);
                var blend = JointBlend * MathF.Min(piece, after);
                if(blend > 1e-6f && piece - u < blend)
                    dir = SafeNormal(Vector3.Lerp(dir, SafeNormal(points[i + 1] - points[i], way), 0.5f * (1 - (piece - u) / blend)), way);
            }
            return true;
        }
        return false;
    }
    private const float JointBlend = 0.3f;   // (of the shorter piece either side of a joint: how far round it the way turns)

    /// <summary>The spot on an ear / the tail nearest a point (world) - where a hand reaching from there takes it -
    /// as how far along it (kept off the very base and tip) and where that is (world).</summary>
    private bool LooseNearest(nint actor, ZoneDef zone, Vector3 fromWorld, out float t, out Vector3 atWorld) {
        t = 0.5f; atWorld = default;
        var line = new List<Vector3>();
        if(!LooseLine(actor, zone, line) || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var best = float.MaxValue;
        for(var k = 0; k <= 20; k++) {
            var along = 0.15f + 0.75f * k / 20;
            if(!AlongLine(line, along, out var at, out _, out _)) return false;
            var world = rootAt + Vector3.Transform(at * rootScale, rootTurn);
            var d = Vector3.DistanceSquared(world, fromWorld);
            if(d < best) { best = d; t = along; atWorld = world; }
        }
        return true;
    }

    /// <summary>The spot that far along an ear / the tail (world), and its whole length (world).</summary>
    private bool LoosePointWorld(nint actor, ZoneDef zone, float t, out Vector3 atWorld, out float length) {
        atWorld = default; length = 0;
        var line = new List<Vector3>();
        if(!LooseLine(actor, zone, line) || !AlongLine(line, t, out var at, out _, out var total) ||
            !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        atWorld = rootAt + Vector3.Transform(at * rootScale, rootTurn);
        length = total * rootScale.Y;
        return true;
    }

    /// <summary>A hand on an ear / the tail (UI thread): where it holds it (that far along it, as it's drawn now -
    /// bent and swinging) and which way it runs there. (Also from the bone update, once it's bent: see ApplyHandSet.)
    /// Not found for a moment: the last one kept (half a second) - not the hand's other frame for a frame (it flipped).</summary>
    private unsafe void LooseGripFromPose(HandHold hold) {
        var zone = ZoneDef.All[hold.Zone];
        using var lent = Spare.List(out List<Vector3> line);
        if(!LooseChain(hold.Actor, zone, out var pose, out var links, out var names) || !ChainLineShown(hold.Actor, pose, links, zone.Kind, line) ||
            !AlongLine(line, hold.GripT, out var at, out var dir, out var total) || !Root(hold.Actor, out var rootAt, out var rootTurn, out var rootScale)) {
            if((DateTime.UtcNow - hold.LooseAt).TotalSeconds > 0.5) hold.Loose = false;
            return;
        }
        // (the tail: the middle of its skin there, off the bones' line, and how thick it is - TailFit.cs)
        hold.TailFitRadius = float.NaN;
        // (a measured ear: its middle too - but it's flat and folds in the hand, so as thick as it's set)
        if(zone.Kind is ZoneKind.Tail or ZoneKind.Ears && TailFitNow(hold.Actor, pose, links, names, hold.GripT, out var fitOffset, out var fitRadius)) {
            at += fitOffset;
            if(zone.Kind == ZoneKind.Tail) hold.TailFitRadius = fitRadius * rootScale.Y;
        }
        hold.GripPointWorld = rootAt + Vector3.Transform(at * rootScale, rootTurn);
        hold.ShaftDirWorld = SafeNormal(Vector3.Transform(dir, rootTurn), Vector3.UnitY);
        hold.ShaftLength = total * rootScale.Y;
        hold.Loose = true;
        hold.LooseAt = DateTime.UtcNow;
    }

    /// <summary>The first of a zone's chains this character has (its links, in whichever skeleton holds them) - hair: the
    /// lock being pulled (see PickHair; none taken: the one a hand has, out of reach for now - else the first).</summary>
    private unsafe bool LooseChain(nint actor, ZoneDef zone, out hkaPose* pose, out List<int> links, out string[]? names) {
        pose = null; links = Rig.NoLinks; names = null;
        if(zone.Kind == ZoneKind.Hair) {
            var locks = HairChains(actor);
            if(locks.Count == 0) return false;
            var chosen = hairPicked.TryGetValue(actor, out var picked) ? locks.Find(c => c.Key == picked) : null;
            if(chosen == null && HeldHairLock(actor) is { } held && locks.Find(c => c.Key == held) is { } heldChain) {
                chosen = heldChain;
                hairPicked[actor] = held;
            }
            chosen ??= locks[0];
            pose = (hkaPose*)chosen.Pose;
            links = chosen.Links;
            names = chosen.Names;
            return true;
        }
        if(zone.Chains == null) return false;
        foreach(var chain in zone.Chains) {
            if(!FindAnyBone(actor, chain[0], out var p, out var root)) continue;
            links = LooseLinks(p, chain, root);
            pose = p;
            names = chain;
            return true;
        }
        return false;
    }


    /// <summary>That chain's bones in this skeleton, as far as it has them: looked for once. (Not to be changed.)</summary>
    private static unsafe List<int> LooseLinks(hkaPose* pose, string[] chain, int root) {
        var known = Skeletons.Of(pose).LooseLinks;
        if(known.TryGetValue(chain, out var links)) return links;
        known[chain] = links = new List<int> { root };
        var bones = pose->Skeleton->Bones;
        for(var i = 1; i < chain.Length; i++) {
            var found = -1;
            for(var b = 0; b < bones.Length; b++) if(BoneName.Is(BoneText(pose, b), chain[i])) { found = b; break; }
            if(found < 0) break;
            links.Add(found);
        }
        return links;
    }

    // Each link of a tail / ear swings on its own: it has weight (it keeps going the way it went), a joint spring that
    // pulls it toward its share of the bend (stiff at the base, loose toward the tip), and drag. A link's spring pushes
    // its parent back the other way, so a swing at the base runs down the tail as a wave and the tip whips after it.
    internal sealed class LooseSim {
        public Vector3[] Angle = Array.Empty<Vector3>();   // each link's turn so far from the base (model space, axis * angle)
        public Vector3[] Speed = Array.Empty<Vector3>();
        public Vector3 Reach;   // held in a hand: the extra bend that brings the held spot to meet the hand (axis * angle)
        public Dictionary<int, hkQsTransformf>? PinLocal;   // held: its bones as they were against their parents (see Pin)
        public Rig? Rig;        // (...in this skeleton)
        public float PinWeight;
        public string Chain = string.Empty;   // (which chain it's swinging - hair: another lock taken, this one's put back)
        public string[]? Names;               // (...as it was given last)
        public nint Pose;
        public readonly List<int> Under = new();
    }
    private readonly Dictionary<(nint Actor, string Zone), LooseSim> looseSims = ByAddress.Map<(nint Actor, string Zone), LooseSim>(k => k.Actor);
    // dragged with the mouse: the spot taken (how far along) and where it's dragged to (the part's model space) - Pair: a
    // pair's hand has it there (RemoteHands.cs)
    private readonly Dictionary<(nint Actor, string Zone), (float Along, Vector3 To, bool Pair)> looseDrag = ByAddress.Map<(nint Actor, string Zone), (float Along, Vector3 To, bool Pair)>(k => k.Actor);

    /// <summary>How a part swings: joint stiffness at the base (Hz), how much looser the tip is (0..1), damping, drag.</summary>
    internal static (float Hz, float TipLoose, float Damping, float Drag) LooseFeel(ZoneKind kind) => kind switch {
        ZoneKind.Tail => (2.6f, 0.75f, 0.16f, 0.6f),   // a tail: soft, the tip trailing a long way behind
        ZoneKind.Hair => (2.0f, 0.6f, 0.3f, 1.0f),     // a lock of hair: softer still and calm - it falls back, it doesn't flick
        _ => (4.2f, 0.45f, 0.22f, 0.8f),               // an ear: springier, it flicks
    };

    /// <summary>Moves a part's links on by <paramref name="dt"/>: each pulled toward its share of the bend.</summary>
    internal static bool StepLoose(LooseSim sim, Vector3 bend, ZoneKind kind, float maxAngle, float dt) {
        var n = sim.Angle.Length;
        var (hz, tipLoose, damping, drag) = LooseFeel(kind);
        var steps = Math.Clamp((int)MathF.Ceiling(dt / (1f / 240)), 1, 16);
        var h = dt / steps;
        Span<float> k = stackalloc float[n];
        Span<float> c = stackalloc float[n];
        for(var i = 0; i < n; i++) {
            var w = 2 * MathF.PI * hz * (1 - tipLoose * (n > 1 ? i / (float)(n - 1) : 0));
            k[i] = w * w;
            c[i] = 2 * damping * w;
        }
        Span<Vector3> force = stackalloc Vector3[n];
        for(var step = 0; step < steps; step++) {
            for(var i = 0; i < n; i++) force[i] = -drag * sim.Speed[i];
            for(var i = 0; i < n; i++) {
                // the joint between link i and the one before it (the base: the body)
                var parentAngle = i > 0 ? sim.Angle[i - 1] : Vector3.Zero;
                var parentSpeed = i > 0 ? sim.Speed[i - 1] : Vector3.Zero;
                var want = bend / n;   // (each joint's share of the whole bend)
                var torque = -k[i] * (sim.Angle[i] - parentAngle - want) - c[i] * (sim.Speed[i] - parentSpeed);
                force[i] += torque;
                if(i > 0) force[i - 1] -= torque * 0.5f;   // (pushes the link before back - half: it's held by its own joint too)
            }
            for(var i = 0; i < n; i++) {
                sim.Speed[i] += force[i] * h;
                sim.Angle[i] += sim.Speed[i] * h;
            }
        }
        // nothing flies off: each joint at most a little past its share of the limit, the tip at most well past it
        var jointMax = maxAngle * 1.5f / n;
        for(var i = 0; i < n; i++) {
            var parentAngle = i > 0 ? sim.Angle[i - 1] : Vector3.Zero;
            var joint = sim.Angle[i] - parentAngle;
            var len = joint.Length();
            if(len > jointMax) sim.Angle[i] = parentAngle + joint * (jointMax / len);
        }
        var still = true;
        for(var i = 0; i < n; i++)
            if(sim.Angle[i].LengthSquared() > 1e-6f || sim.Speed[i].LengthSquared() > 1e-4f) { still = false; break; }
        return still;
    }

    /// <summary>Your hand holding an ear / the tail: it bends to meet the hand, like a hand being held - the held spot
    /// is brought toward your shoulder until it's comfortably within your arm's reach. (Worked out on the part as the
    /// game posed it, bent by the whole wanted bend at once; nudged a bit every frame until it lands right.) Let go,
    /// it eases back (and swings).</summary>
    private unsafe void UpdateReach(nint actor, BoneSpring driver, LooseSim sim, List<int> links,
        Dictionary<int, hkQsTransformf> starts, hkaPose* pose, float maxAngle, float dt, string[]? names) {
        var zone = Array.IndexOf(ZoneDef.All, driver.Zone);
        var hold = zone >= 0 ? HandOn(actor, zone) : null;
        if(hold is { Weight: <= 0 }) hold = null;
        var key = (actor, driver.Zone.Name);
        // (a drag that's over: the mouse's - no hand keeping it, and the mouse let go; a pair's - no hand of theirs on it any
        // more, or yours has it: yours wins)
        var pairHold = zone >= 0 ? PairHandOn(actor, zone) : null;
        if(looseDrag.TryGetValue(key, out var was) && (was.Pair ? pairHold == null || hold != null
               : hold == null && !(press is { } p && p.Target.Actor == actor && p.Target.Zone == zone))) looseDrag.Remove(key);
        var dragged = looseDrag.TryGetValue(key, out var drag);
        if((hold == null && !dragged) || !Root(actor, out var tAt, out var tTurn, out var tScale)) {
            sim.Reach *= MathF.Exp(-dt * 6);
            if(sim.Reach.LengthSquared() < 1e-6f) sim.Reach = Vector3.Zero;
            return;
        }
        // your arm (holding it): its shoulder and reach, in the part's model space
        var toPart = Quaternion.Inverse(tTurn);
        Vector3 shoulderHere = default;
        var comfortable = 0f;
        if(hold != null && SelfActor() is { } self && Root(self.Address, out var mAt, out var mTurn, out var mScale)) {
            var handBody = HandBody(self.Address);
            if(ModelPoint(self.Address, handBody, Sided.Bone("j_ude_a_", SideName[hold.Side]), out var shoulder) && ModelPoint(self.Address, handBody, Sided.Bone("j_ude_b_", SideName[hold.Side]), out var elbow) &&
                ModelPoint(self.Address, handBody, Sided.Bone("j_te_", SideName[hold.Side]), out var wrist)) {
                var shoulderWorld = mAt + Vector3.Transform(shoulder * mScale, mTurn);
                shoulderHere = Vector3.Transform(shoulderWorld - tAt, toPart) / tScale;
                comfortable = (Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist)) * mScale.Y * 0.8f / MathF.Max(tScale.Y, 0.01f);
            }
        }
        var along = dragged ? drag.Along : hold!.GripT;
        // its line unbent (as the game posed it)
        using var lent = Spare.List(out List<Vector3> line);
        foreach(var link in links) line.Add(ToVector(starts[link].Translation));
        if(line.Count == 1) line.Add(OneBoneTip(actor, pose, links[0], starts[links[0]], driver.Zone.Kind));
        else line.Add(line[^1] + (line[^1] - line[^2]) * 0.6f);
        var pivot = line[0];
        if(!AlongLine(line, along, out var restSpot, out _, out _)) return;
        // (a held tail: the middle of its skin there, not the bones' line - it's that the hand holds (LooseGripFromPose), so
        // it's that that's brought to the hand; not while the mouse drags it. A pair's hand: the spot they send is that middle too)
        var restOffset = Vector3.Zero;
        var fitted = (!dragged || drag.Pair) && driver.Zone.Kind is ZoneKind.Tail or ZoneKind.Ears && TailFitBent(actor, links, names, starts, along, null, out restOffset);
        restSpot += restOffset;
        // where the spot should be: where the mouse drags it (else as it is) - and held in a hand, if that's too far from
        // you, toward you to a comfortable reach
        var wanted = dragged ? drag.To : restSpot;
        if(comfortable > 0) {
            var fromShoulder = wanted - shoulderHere;
            if(fromShoulder.Length() > comfortable) wanted = shoulderHere + SafeNormal(fromShoulder, Vector3.UnitZ) * comfortable;
        }
        // where the whole bend puts it now (pulls on top included), and the turn round the base still missing
        var bend = BoneSpring.SoftLimit(driver.Turn + sim.Reach, maxAngle);
        using var lentBent = Spare.List(line, out var bent);
        BendLine(bent, bend);
        if(!AlongLine(bent, along, out var spotNow, out _, out _)) return;
        if(fitted && TailFitBent(actor, links, names, starts, along, bend, out var bentOffset)) spotNow += bentOffset;
        var missing = FromTo(spotNow - pivot, wanted - pivot);
        var angle = 2 * MathF.Acos(Math.Clamp(missing.W, -1, 1));
        if(angle > MathF.PI) angle -= 2 * MathF.PI;
        var axis = new Vector3(missing.X, missing.Y, missing.Z);
        if(axis.LengthSquared() < 1e-12f || !float.IsFinite(angle)) return;
        // (as the hand eases in - a pair's too)
        var step = Math.Clamp(dt * (dragged ? 14 : 8), 0, 1) * (hold?.Weight ?? (dragged && drag.Pair ? pairHold?.Weight ?? 0 : 1));
        sim.Reach = BoneSpring.Limit(sim.Reach + Vector3.Normalize(axis) * angle * step, maxAngle * 1.2f);
    }

    /// <summary>A tail in a hand of yours, held far enough off: how taut it's pulled (0 slack .. 1 straight, eased in and
    /// out with the hand), toward where (your shoulder, the tail's model space) and up to which link (the last whose piece
    /// of the line leads to the hand's spot). Slack - you're close, the tail would have to fold - it's held as it hangs.
    /// Not while the mouse drags it around, nor a pair's hand (theirs pulls it to where they have it: RemoteHands.cs).</summary>
    private unsafe float TautTail(nint actor, BoneSpring driver, int zone, List<int> links, Dictionary<int, hkQsTransformf> posed,
        out Vector3 toward, out int upTo) {
        toward = default; upTo = -1;
        if(driver.Zone.Kind != ZoneKind.Tail || zone < 0 || links.Count < 2) return 0;
        if(looseDrag.TryGetValue((actor, driver.Zone.Name), out var mouse) && !mouse.Pair) return 0;
        HandHold? hold = null;
        foreach(var h in hands)
            if(h is { Finger: false } && h.Actor == actor && h.Zone == zone && h.Weight > 0 && (hold == null || h.Weight > hold.Weight)) hold = h;
        if(hold == null || SelfActor() is not { } self || !Root(actor, out var tAt, out var tTurn, out var tScale) ||
           !Root(self.Address, out var mAt, out var mTurn, out var mScale)) return 0;
        if(!ModelPoint(self.Address, HandBody(self.Address), Sided.Bone("j_ude_a_", SideName[hold.Side]), out var shoulder)) return 0;
        toward = Vector3.Transform(mAt + Vector3.Transform(shoulder * mScale, mTurn) - tAt, Quaternion.Inverse(tTurn)) / tScale;
        // (the line's pieces - their lengths don't change, however it's turned - and how far along them the hand is)
        using var lent = Spare.List(out List<Vector3> line);
        foreach(var link in links) line.Add(ToVector(posed[link].Translation));
        line.Add(line[^1] + (line[^1] - line[^2]) * 0.6f);
        var total = 0f;
        for(var i = 1; i < line.Count; i++) total += Vector3.Distance(line[i - 1], line[i]);
        var spot = total * hold.GripT;
        var run = 0f;
        upTo = 0;
        for(var i = 1; i < line.Count; i++) {
            run += Vector3.Distance(line[i - 1], line[i]);
            upTo = i - 1;
            if(run >= spot) break;
        }
        // (the piece past the last link carries on the last one's line: turning the link before it lines it up too)
        upTo = Math.Min(upTo, links.Count - 2);
        // taut once the tail up to the hand, pulled straight, still leaves your arm room (TautArmLeast of the way to the
        // shoulder); eased in over TautEase - no snap from hanging to straight
        var slack = Vector3.Distance(toward, line[0]) - spot - TautArmLeast / MathF.Max(tScale.Y, 0.01f);
        var tautness = Math.Clamp(slack / (TautEase / MathF.Max(tScale.Y, 0.01f)), 0, 1);
        return SmoothStep(tautness) * SmoothStep(hold.Weight);
    }
    private const float TautArmLeast = 0.2f, TautEase = 0.15f;   // (m: the hand at least this far off your shoulder; over this much more, all taut)

    /// <summary>A line bent by a whole bend shared evenly between its joints (each turning what comes after it).</summary>
    internal static List<Vector3> BentLine(List<Vector3> line, Vector3 bend) {
        var points = new List<Vector3>(line);
        BendLine(points, bend);
        return points;
    }

    /// <summary>...in place.</summary>
    private static void BendLine(List<Vector3> points, Vector3 bend) {
        var joints = points.Count - 1;
        if(joints < 1) return;
        var turn = BoneSpring.RotationOf(bend / joints);
        for(var i = 0; i < joints; i++)
            for(var j = i + 1; j < points.Count; j++) points[j] = points[i] + Vector3.Transform(points[j] - points[i], turn);
    }

    /// <summary>Ears / tail: the chain bent by the zone's spring - each link swinging on its own (see the sim), turned
    /// round its own joint, carrying everything after it. False once it has settled (put back as it was).</summary>
    private unsafe bool BendLooseChain(nint actor, BoneSpring driver, float dt) {
        var key = (actor, driver.Zone.Name);
        if(!LooseChain(actor, driver.Zone, out var pose, out var links, out var names) || links.Count == 0) {
            if(looseSaid.Add($"{driver.Zone.Name}?")) Log.Warning($"[zones] {new OurText(driver.Zone.Name)}: none of its bones are in this character's skeletons");
            looseSims.Remove(key);
            if(driver.Zone.Kind == ZoneKind.Hair) hairPicked.TryRemove(actor, out _);
            return false;
        }
        var parents = pose->Skeleton->ParentIndices;
        var count = pose->Skeleton->Bones.Length;
        // everything hanging off the chain's root (in bone order: parents come before their children)
        using var lentUnder = Spare.List(out List<int> under);
        using var lentInside = Spare.Array(count, out bool[] inside);
        inside[links[0]] = true;
        under.Add(links[0]);
        for(var b = links[0] + 1; b < count; b++) {
            int parent = parents[b];
            if(parent >= 0 && parent < count && inside[parent]) { inside[b] = true; under.Add(b); }
        }
        bool Below(int bone, int link) {
            for(var b = bone; b >= 0 && b < count; b = parents[b]) if(b == link) return true;
            return false;
        }
        // where each starts: as the game posed it (or, if it hasn't since our last change, what it was before that)
        using var lentResult = Spare.Map(out Dictionary<int, hkQsTransformf> result);
        using var lentStarts = Spare.Map(out Dictionary<int, hkQsTransformf> starts);
        foreach(var b in under) {
            var bone = BoneAt(pose, b, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            var current = *bone;
            var start = looseWritten.TryGetValue(pose, b, out var last) && last.Valid && Same(current, last.Result) ? last.Base : current;
            starts[b] = start;
            result[b] = start;
        }
        // the links' swing (another lock of hair taken meanwhile: the one before put back, this one's swing from the start)
        var sim = looseSims.TryGetValue(key, out var was) ? was : null;
        if(sim == null || !ReferenceEquals(sim.Names, names) || sim.Angle.Length != links.Count) {
            var chainKey = string.Join(",", names!);
            if(looseSaid.Add($"{driver.Zone.Name}:{chainKey}")) Log.Trace("zones", $"{new OurText(driver.Zone.Name)}: bending {string.Join(" > ", names![..links.Count])}");
            if(sim != null && sim.Chain != chainKey) { LoosePutBack(actor, sim); sim = null; }
            if(sim == null || sim.Angle.Length != links.Count) {
                sim = new LooseSim { Angle = new Vector3[links.Count], Speed = new Vector3[links.Count], Chain = chainKey };
                looseSims[key] = sim;
            }
            sim.Names = names;
        }
        sim.Pose = (nint)pose;
        sim.Under.Clear();
        sim.Under.AddRange(under);
        if(Skeletons.Of(pose) is var rig && sim.Rig != rig) (sim.Rig, sim.PinLocal) = (rig, null);
        // held: its own animation (a tail's sway) stops - it stays as it was when taken, still moving with the body
        // (a hand on it holds it, the mouse's or not: a hand kept after the button's let go - locked, a tail you drag them by,
        // a pair's - left its own sway playing, and the hand chased it back and forth)
        var zoneIndex = Array.IndexOf(ZoneDef.All, driver.Zone);
        var held = driver.Held || zoneIndex >= 0 && (HandOn(actor, zoneIndex) is { Weight: > 0 } || PairHandOn(actor, zoneIndex) is { Weight: > 0 });
        using var lentPinned = Spare.Map(out Dictionary<int, hkQsTransformf> into);
        var pinned = Pin(under, starts, into, pose, null, held, dt, ref sim.PinLocal, ref sim.PinWeight);
        foreach(var b in under) result[b] = pinned[b];
        var maxAngle = driver.Zone.MaxAngle * MathF.PI / 180;
        // a tail in your hand, far enough off: pulled straight from its base to the hand (below) - not bent to meet it
        var taut = TautTail(actor, driver, zoneIndex, links, pinned, out var tautToward, out var tautUpTo);
        if(taut > 0) sim.Reach *= MathF.Exp(-dt * 6);
        else UpdateReach(actor, driver, sim, links, pinned, pose, maxAngle, dt, names);
        var bend = BoneSpring.SoftLimit(driver.Turn + sim.Reach, maxAngle);
        var still = StepLoose(sim, bend, driver.Zone.Kind, maxAngle, dt);
        var settled = !held && taut <= 0 && driver.Resting && still && sim.Reach.LengthSquared() < 1e-6f && sim.PinWeight <= 0;
        if(!settled) {
            for(var i = 0; i < links.Count; i++) {
                var joint = sim.Angle[i] - (i > 0 ? sim.Angle[i - 1] : Vector3.Zero);
                var turn = BoneSpring.RotationOf(joint);
                if(turn == Quaternion.Identity) continue;
                var link = links[i];
                var pivot = ToVector(result[link].Translation);
                foreach(var b in under) if(Below(b, link)) result[b] = Moved(result[b], pivot, pivot, turn, 1);
            }
            // pulled taut: each link from the base up to the hand's spot turned to point straight at your shoulder - the
            // spot lands on that line, as far out as the tail's that long; what's past the hand hangs on from it as it swings.
            // The hand goes to that spot: it's where their hips and your shoulder put it, nothing of the tail's own swing
            if(taut > 0) {
                var basePos = ToVector(result[links[0]].Translation);
                var way = SafeNormal(tautToward - basePos, Vector3.UnitZ);
                for(var i = 0; i <= tautUpTo; i++) {
                    var link = links[i];
                    var pivot = ToVector(result[link].Translation);
                    var turn = Quaternion.Slerp(Quaternion.Identity, FromTo(ToVector(result[links[i + 1]].Translation) - pivot, way), taut);
                    foreach(var b in under) if(Below(b, link)) result[b] = Moved(result[b], pivot, pivot, turn, 1);
                }
            }
        }
        foreach(var b in under) {
            var bone = BoneAt(pose, b, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var written = settled ? starts[b] : result[b];
            *bone = written;
            if(settled) looseWritten.Remove(pose, b, out _);
            else looseWritten[pose, b] = new Written { Valid = true, Base = starts[b], Result = written };
        }
        if(settled) {
            looseSims.Remove(key);
            // (hair: the lock's forgotten - the next pull takes whichever's nearest. Not while a hand has it, out of reach for
            // now included: it's that one it takes again)
            if(driver.Zone.Kind == ZoneKind.Hair && !HandOnHairBut(actor, null)) hairPicked.TryRemove(actor, out _);
        }
        return !settled;
    }

    /// <summary>A chain swung no more (another lock of hair taken): its bones put back as the game posed them, where it
    /// hasn't posed them since (a frozen pose - GPose - would keep the bend).</summary>
    private unsafe void LoosePutBack(nint actor, LooseSim sim) {
        if(sim.Pose == 0 || !StillPartial(actor, sim.Pose)) return;
        var pose = (hkaPose*)sim.Pose;
        foreach(var b in sim.Under) {
            if(!looseWritten.Remove(pose, b, out var last)) continue;
            var bone = BoneAt(pose, b, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null && last.Valid && Same(*bone, last.Result)) *bone = last.Base;
        }
    }

    // ---- hair: which bones it has depends on the hair model (custom ones bring their own skeleton), so each character's
    // locks are found as it's drawn, and one lock at a time is pulled - the one taken nearest the mouse / the hand

    /// <summary>A lock of hair: its bones, base to tip, in the skeleton that holds them. Known by its tip bone (where locks
    /// branch they share their first bones; the tip is each one's own).</summary>
    internal sealed class HairChain {
        public nint Pose;
        public List<int> Links = new();
        public string[] Names = Array.Empty<string>();
        public string Key => Names[^1];
    }
    internal sealed record HairSet(long Print, SkinCloud? Skin, List<HairChain> Chains);
    private static readonly List<HairChain> NoHair = new();   // (never changed)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, HairSet> hairSets = ByAddress.Shared<HairSet>();       // (asked from the bone update too)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, string> hairPicked = ByAddress.Shared<string>();     // whose hair: the lock being pulled
    private static readonly int HairZone = Array.FindIndex(ZoneDef.All, z => z.Kind == ZoneKind.Hair);
    private (nint Actor, string Key, float Along)? hairAim;   // (the hair mesh under the mouse: the lock and spot HairSpot gives - see HairTarget)

    internal static bool HairBone(string name) => name.StartsWith("j_kami", StringComparison.Ordinal) || name.StartsWith("j_ex_h", StringComparison.Ordinal);

    /// <summary>Which skeletons the character has now (0: none) - a redraw, new hair, changes it.</summary>
    internal static unsafe long SkeletonsPrint(nint actor) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return 0;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return 0;
        var skeleton = characterBase->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return 0;
        var print = new HashCode();
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var partial = skeleton->PartialSkeletons[p].GetHavokPose(0);
            print.Add((nint)partial);
            if(partial != null && partial->Skeleton != null) print.Add(Skeletons.Of(partial));
        }
        return ((long)print.ToHashCode() << 1) | 1;
    }

    /// <summary>The character's locks of hair, sorted by name (found again after a redraw, and once its skin's read).</summary>
    private List<HairChain> HairChains(nint actor) {
        var print = SkeletonsPrint(actor);
        if(print == 0) return NoHair;
        var skin = skins.TryGetValue(actor, out var cloud) && cloud.Done ? cloud : null;
        if(hairSets.TryGetValue(actor, out var known) && known.Print == print && known.Skin == skin) return known.Chains;
        var chains = FindHairChains(actor, HairWeighted(skin), out var fromBody);
        hairSets[actor] = new HairSet(print, skin, chains);
        Log.Trace("zones", $"Hair: found {chains.Count} chains ({fromBody} of them the body skeleton's{(skin == null ? ", its skin not read yet" : string.Empty)}) on {actor:X}" +
            $" ({string.Join(", ", chains.ConvertAll(c => c.Names.Length == 1 ? c.Key : $"{c.Names[0]} > {c.Key} ({c.Names.Length})"))})");
        return chains;
    }

    /// <summary>The bones the character's hair is weighted to (its skin's hair points); null: its skin not read yet (or no
    /// hair found in it).</summary>
    internal static HashSet<string>? HairWeighted(SkinCloud? skin) {
        if(skin == null) return null;
        var bones = new HashSet<string>();
        foreach(var v in skin.Vertices) {
            if(v.Area != TouchArea.Hair) continue;
            for(var k = 0; k < v.Bones.Length && k < v.Weights.Length; k++)
                if(v.Weights[k] > 0.05f && v.Bones[k] >= 0 && v.Bones[k] < skin.BoneNames.Count) bones.Add(skin.BoneNames[v.Bones[k]]);
        }
        return bones.Count > 0 ? bones : null;
    }

    /// <summary>Every lock: from a hair bone (j_kami..., j_ex_h...) hanging off something else, down each branch to its
    /// end. The hair's own skeletons' (custom j_ex_hair_NN chains, the game's j_ex_h####_ke ones), and with them the body
    /// skeleton's j_kami ones (every body has those) the hair is weighted to - many hairs' front locks are. Its skin not
    /// read yet: all of those, unless the hair's a custom rig (j_ex_hair_NN: made with its own bones only). How many came
    /// from the body skeleton: <paramref name="fromBody"/>.</summary>
    internal static unsafe List<HairChain> FindHairChains(nint actor, HashSet<string>? weighted, out int fromBody) {
        fromBody = 0;
        var own = new List<HairChain>();
        var body = new List<HairChain>();
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return own;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return own;
        var skeleton = characterBase->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return own;
        var keys = new HashSet<string>();
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var partial = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(partial == null || partial->Skeleton == null || partial->Skeleton->Bones.Length > 4096) continue;
            var bones = partial->Skeleton->Bones;
            var parentIndices = partial->Skeleton->ParentIndices;
            var count = bones.Length;
            var into = p == 0 ? body : own;
            var poseAt = (nint)partial;
            var names = new string[count];
            var hair = new bool[count];
            var parent = new int[count];
            for(var i = 0; i < count; i++) {
                names[i] = bones[i].Name.String ?? string.Empty;
                hair[i] = HairBone(names[i]);
                int q = i < parentIndices.Length ? parentIndices[i] : -1;
                parent[i] = q >= 0 && q < count ? q : -1;
            }
            var children = new List<int>?[count];
            for(var i = 0; i < count; i++) if(hair[i] && parent[i] >= 0 && hair[parent[i]]) (children[parent[i]] ??= new()).Add(i);
            var path = new List<int>();
            void Walk(int bone) {
                path.Add(bone);
                if(children[bone] is { } kids && path.Count < 64) foreach(var kid in kids) Walk(kid);
                else if(into.Count < 64 && keys.Add($"{(p == 0 ? 0 : 1)}:{names[bone]}"))   // (a lock in two skeletons: once)
                    into.Add(new HairChain { Pose = poseAt, Links = new List<int>(path), Names = path.ConvertAll(b => names[b]).ToArray() });
                path.RemoveAt(path.Count - 1);
            }
            for(var i = 0; i < count; i++) if(hair[i] && parent[i] is var up && (up < 0 || !hair[up])) Walk(i);
        }
        var custom = own.Exists(c => c.Names[0].StartsWith("j_ex_hair_", StringComparison.Ordinal));
        var chains = new List<HairChain>(own);
        foreach(var bodyLock in body) {
            if(own.Exists(c => c.Key == bodyLock.Key)) continue;
            if(weighted != null ? Array.Exists(bodyLock.Names, weighted.Contains) : own.Count == 0 || !custom) { chains.Add(bodyLock); fromBody++; }
        }
        chains.Sort((a, b) => string.CompareOrdinal(a.Names[0], b.Names[0]) is var c && c != 0 ? c : string.CompareOrdinal(a.Key, b.Key));
        return chains;
    }

    /// <summary>Hair: that lock (by its tip bone) is the one pulled from now on - unless a hand's on their hair already
    /// (it stays the lock that hand has: a second hand takes the same one) other than <paramref name="mover"/> (a pair's
    /// hand gone over to another lock). False: not taken.</summary>
    private bool PickHair(nint actor, string? key, HandHold? mover = null) {
        if(string.IsNullOrEmpty(key) || !HairChains(actor).Exists(c => c.Key == key)) return false;
        if(hairPicked.TryGetValue(actor, out var was) && was == key) return true;
        if(hairPicked.ContainsKey(actor) && HandOnHairBut(actor, mover)) return false;
        hairPicked[actor] = key;
        return true;
    }

    /// <summary>A hand on their hair (yours, a pair's, GPose's - out of reach for now too) other than <paramref name="but"/>.</summary>
    private bool HandOnHairBut(nint actor, HandHold? but) {
        bool On(HandHold? h) => h != null && h != but && !h.Releasing && h.Actor == actor && h.Zone == HairZone;
        foreach(var h in hands) if(On(h)) return true;
        foreach(var remote in remotes.Values) foreach(var h in remote.Hands) if(On(h)) return true;
        try {
            foreach(var set in gposeHands.Values) foreach(var h in set) if(On(h)) return true;
        } catch(InvalidOperationException) { }   // (changed under us this frame)
        return false;
    }

    /// <summary>The lock a hand on their hair has (yours, a pair's, GPose's - out of reach for now too; not one letting go),
    /// by its tip bone; null: none.</summary>
    private string? HeldHairLock(nint actor) {
        static string? On(HandHold? h, nint actor) => h is { Releasing: false } && h.Actor == actor && h.Zone == HairZone ? h.HairLock : null;
        foreach(var h in hands) if(On(h, actor) is { } mine) return mine;
        foreach(var remote in remotes.Values) foreach(var h in remote.Hands) if(On(h, actor) is { } theirs) return theirs;
        try {
            foreach(var set in gposeHands.Values) foreach(var h in set) if(On(h, actor) is { } posed) return posed;
        } catch(InvalidOperationException) { }   // (changed under us this frame)
        return null;
    }

    /// <summary>A hand on their hair gone: the lock forgotten, if no other hand has it and it isn't still swinging back (then
    /// its settling forgets it - see BendLooseChain). Settled while the hand was out of reach, nothing else would.</summary>
    private void ForgetHairIfFree(nint actor) {
        if(HairZone < 0 || HandOnHairBut(actor, null) || looseSims.ContainsKey((actor, ZoneDef.All[HairZone].Name))) return;
        hairPicked.TryRemove(actor, out _);
    }

    private static readonly int TailZone = Array.FindIndex(ZoneDef.All, z => z.Kind == ZoneKind.Tail);

    /// <summary>A hand on their tail (yours, a pair's, GPose's - out of reach for now too).</summary>
    private bool HandOnTail(nint actor) {
        bool On(HandHold? h) => h != null && !h.Releasing && h.Actor == actor && h.Zone == TailZone;
        foreach(var h in hands) if(On(h)) return true;
        foreach(var remote in remotes.Values) foreach(var h in remote.Hands) if(On(h)) return true;
        try {
            foreach(var set in gposeHands.Values) foreach(var h in set) if(On(h)) return true;
        } catch(InvalidOperationException) { }   // (changed under us this frame)
        return false;
    }

    /// <summary>A pair's hand on this part.</summary>
    private HandHold? PairHandOn(nint actor, int zone) {
        foreach(var remote in remotes.Values)
            foreach(var hold in remote.Hands)
                if(hold != null && !hold.Releasing && !hold.Away && !hold.Finger && hold.Actor == actor && hold.Zone == zone) return hold;
        return null;
    }

    /// <summary>The bone the tail / the lock being pulled hangs from (its first bone's parent: the hips, the head), as posed
    /// now (model space) - a held spot is sent in its frame: the same spot on a pair's screen, whatever that bone's animation
    /// is doing.</summary>
    private unsafe bool LooseBase(nint actor, int zone, out Vector3 at, out Quaternion turn) {
        at = default; turn = Quaternion.Identity;
        if((uint)zone >= (uint)ZoneDef.All.Length || !LooseChain(actor, ZoneDef.All[zone], out var pose, out var links, out _) || links.Count == 0) return false;
        var parents = pose->Skeleton->ParentIndices;
        if(links[0] >= parents.Length) return false;
        int parent = parents[links[0]];
        if(!PeekModel(pose, parent, out var head)) return false;
        at = new Vector3(head.Translation.X, head.Translation.Y, head.Translation.Z);
        turn = Quaternion.Normalize(new Quaternion(head.Rotation.X, head.Rotation.Y, head.Rotation.Z, head.Rotation.W));
        return float.IsFinite(turn.W);
    }

    /// <summary>The lock passing nearest a spot (model space) - its tip bone; empty: no hair found.</summary>
    private unsafe string HairNearest(nint actor, Vector3 spot) {
        var key = string.Empty;
        var best = float.MaxValue;
        using var lent = Spare.List(out List<Vector3> line);
        foreach(var chain in HairChains(actor)) {
            if(!ChainLineShown(actor, (hkaPose*)chain.Pose, chain.Links, ZoneKind.Hair, line)) continue;
            for(var k = 0; k <= 10; k++)
                if(AlongLine(line, k / 10f, out var at, out _, out _) && Vector3.DistanceSquared(at, spot) < best) { best = Vector3.DistanceSquared(at, spot); key = chain.Key; }
        }
        return key;
    }

    /// <summary>The lock a point of the hair mesh hangs from, and how far along it: the lock it's weighted to most (of
    /// two about as much: the one passing nearer it, as posed now). None weighted to it - hair on the head bone only, the
    /// crown: none (a hand rests there). With a hand on their hair already, only that lock.</summary>
    private readonly Dictionary<string, float> hairVertexWeights = new();   // (HairAtVertex's: kept, not made each frame the mouse is on hair)
    private readonly List<Vector3> hairVertexLine = new();
    private unsafe bool HairAtVertex(nint actor, int vertex, out string key, out float along) {
        key = string.Empty; along = 0.6f;
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done || vertex < 0 || vertex >= cloud.Vertices.Count) return false;
        var v = cloud.Vertices[vertex];
        if(v.Area != TouchArea.Hair) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !SkinPointNow(BodyFor(actor), pose, cloud, v, out var spot, out _)) return false;
        var weighted = hairVertexWeights;
        weighted.Clear();
        for(var k = 0; k < v.Bones.Length && k < v.Weights.Length; k++)
            if(v.Weights[k] > 0 && v.Bones[k] >= 0 && v.Bones[k] < cloud.BoneNames.Count && HairBone(cloud.BoneNames[v.Bones[k]]))
                weighted[cloud.BoneNames[v.Bones[k]]] = weighted.GetValueOrDefault(cloud.BoneNames[v.Bones[k]]) + v.Weights[k];
        if(weighted.Count == 0) return false;
        var only = hairPicked.TryGetValue(actor, out var pickedKey) && HandOnHairBut(actor, null) ? pickedKey : null;
        const float AboutAsMuch = 0.1f;   // (weight: two locks this close in it - the nearer one)
        var bestWeight = 0f;
        var best = float.MaxValue;
        var line = hairVertexLine;
        foreach(var chain in HairChains(actor)) {
            if(only != null && chain.Key != only) continue;
            var weight = 0f;
            foreach(var name in chain.Names) weight += weighted.GetValueOrDefault(name);
            if(weight <= 0.05f || weight < bestWeight - AboutAsMuch) continue;
            if(!ChainLineShown(actor, (hkaPose*)chain.Pose, chain.Links, ZoneKind.Hair, line)) continue;
            var total = 0f;
            for(var k = 1; k < line.Count; k++) total += Vector3.Distance(line[k - 1], line[k]);
            if(total < 1e-4f) continue;
            // (the spot on it nearest the point)
            float nearest = float.MaxValue, nearAlong = 0.6f, sofar = 0f;
            for(var k = 1; k < line.Count; k++) {
                var span = line[k] - line[k - 1];
                var piece = span.Length();
                var s = piece > 1e-6f ? Math.Clamp(Vector3.Dot(spot - line[k - 1], span) / (piece * piece), 0f, 1f) : 0f;
                var distance = Vector3.Distance(spot, line[k - 1] + span * s);
                if(distance < nearest) { nearest = distance; nearAlong = Math.Clamp((sofar + piece * s) / total, 0.1f, 1f); }
                sofar += piece;
            }
            // (weighted to it clearly more: this one; about as much: the nearer)
            if(weight > bestWeight + AboutAsMuch || nearest < best) {
                bestWeight = MathF.Max(bestWeight, weight);
                best = nearest;
                key = chain.Key;
                along = nearAlong;
            }
        }
        return key.Length > 0;
    }

    /// <summary>Hair's circle: the spot on a lock nearest the mouse, if it's within <paramref name="radius"/> (world) of it
    /// on the screen - where locks cross, the one nearer the camera; with a hand on their hair, only that lock. Or, with
    /// <paramref name="held"/>, on the lock being pulled (none: the first), a bit past its middle - where a hand on it is
    /// looked for. As the lock (its tip bone), how far along it, where (model space), which way it runs there and how far
    /// out from its base (model units).</summary>
    private unsafe bool HairSpot(nint actor, Vector3 camera, float radius, bool held, out string key, out float along, out Vector3 at, out Vector3 dir, out float lever) {
        key = string.Empty; along = 0.6f; at = dir = default; lever = 0;
        var chains = HairChains(actor);
        if(chains.Count == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var picked = hairPicked.TryGetValue(actor, out var pickedKey) ? chains.Find(c => c.Key == pickedKey) : null;
        var line = new List<Vector3>();
        // (the hair mesh under the mouse told the lock and how far along: that spot of it)
        if(!held && hairAim is { } aim && aim.Actor == actor) {
            var aimed = chains.Find(c => c.Key == aim.Key);
            if(aimed == null || !ChainLineShown(actor, (hkaPose*)aimed.Pose, aimed.Links, ZoneKind.Hair, line) || !AlongLine(line, aim.Along, out at, out dir, out var aimLength)) return false;
            key = aimed.Key;
            along = aim.Along;
            lever = aimLength * along;
            return true;
        }
        if(held) {
            var chain = picked ?? chains[0];
            if(!ChainLineShown(actor, (hkaPose*)chain.Pose, chain.Links, ZoneKind.Hair, line) || !AlongLine(line, along, out at, out dir, out var length)) return false;
            key = chain.Key;
            lever = length * along;
            return true;
        }
        var only = picked != null && HandOnHairBut(actor, null) ? picked : null;
        var mouse = ImGui.GetMousePos();
        var found = new List<(HairChain Chain, float Along, Vector3 At, Vector3 Dir, float Lever, float Score, float Depth)>();
        foreach(var chain in chains) {
            if(only != null && chain != only) continue;
            if(!ChainLineShown(actor, (hkaPose*)chain.Pose, chain.Links, ZoneKind.Hair, line)) continue;
            var total = 0f;
            for(var k = 1; k < line.Count; k++) total += Vector3.Distance(line[k - 1], line[k]);
            if(total < 1e-4f) continue;
            var sofar = 0f;
            for(var k = 1; k < line.Count; k++) {
                var piece = Vector3.Distance(line[k - 1], line[k]);
                Vector3 a = rootAt + Vector3.Transform(line[k - 1] * rootScale, rootTurn), b = rootAt + Vector3.Transform(line[k] * rootScale, rootTurn);
                if(GameGui.WorldToScreen(a, out var sa) && GameGui.WorldToScreen(b, out var sb)) {
                    // (the spot on this bit of it nearest the mouse, on the screen)
                    var span = sb - sa;
                    var s = span.LengthSquared() > 1e-6f ? Math.Clamp(Vector2.Dot(mouse - sa, span) / span.LengthSquared(), 0f, 1f) : 0f;
                    var world = Vector3.Lerp(a, b, s);
                    var side = SafeNormal(Vector3.Cross(SafeNormal(world - camera, Vector3.UnitZ), Vector3.UnitY), Vector3.UnitX);
                    if(GameGui.WorldToScreen(world, out var screen) && GameGui.WorldToScreen(world + side * radius, out var edge)) {
                        var pixels = Math.Clamp(Vector2.Distance(screen, edge), 6f, 400f);
                        var distance = Vector2.Distance(mouse, screen);
                        if(distance <= pixels) {
                            var alongHere = Math.Clamp((sofar + piece * s) / total, 0.1f, 1f);
                            found.Add((chain, alongHere, Vector3.Lerp(line[k - 1], line[k], s), SafeNormal(line[k] - line[k - 1], -Vector3.UnitY),
                                alongHere * total, distance / pixels, Vector3.Distance(camera, world)));
                        }
                    }
                }
                sofar += piece;
            }
        }
        if(found.Count == 0) return false;
        // (as the circles go: the nearer the camera wins, not just the one nearer the mouse)
        var front = float.MaxValue;
        foreach(var f in found) front = MathF.Min(front, f.Depth);
        var bestScore = float.MaxValue;
        foreach(var f in found) {
            var score = f.Score + (f.Depth - front) * 8f;
            if(score >= bestScore) continue;
            bestScore = score;
            key = f.Chain.Key; along = f.Along; at = f.At; dir = f.Dir; lever = f.Lever;
        }
        return true;
    }
}

internal sealed partial class Rig {
    internal readonly System.Collections.Concurrent.ConcurrentDictionary<string[], List<int>> LooseLinks = new();   // (a tail's / an ear's bones, by their names)
    internal static readonly List<int> NoLinks = new();   // (never changed)
}
