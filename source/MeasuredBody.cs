using System;
using System.Collections.Concurrent;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using LinkIk;
using LinkIk.Game;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// A character's body as LinkIk measures it (its breasts, butt, waist, limbs...), with its bones as they are now, for any
// part of Slappy that asks (MeasuredFor). Behind Settings.MeasuredSpots: the breasts' and butt's circles, the front of a
// breast and the nipples go by it, and so do its parts: a pussy's / butthole's spot left as it comes and how wide it is, the
// shaft's thickness, a held tail and ear. Never of a Lalafell's or a child's body. Not there (yet), or the setting off:
// nothing, and whoever asked does it the old way.
//  - a body is read and measured in the background, once for each thing worn; a few characters at most (you, your target
//    and who you hold or have on a leash first), let go of when not asked for a while, in another area and with the
//    setting off;
//  - its spots are in the rest pose, and go with its bones: model space, as everything read off the pose here is.
public sealed partial class Plugin {
    private const int MeasuredMost = 4;             // (characters at once: each keeps a whole body)
    private const long MeasuredKeptMs = 10_000;     // (not asked for this long: let go of)
    private const int MeasuredWait = 5;             // (frames with bones not in sync: as last seen, no longer)
    private const int MeasuredClosedMs = 250;       // (an opening not posed by us for this long is closed)
    private const float MeasuredNear = 0.02f;       // (m, at rest: a skin point this near a measured spot is that spot)

    private sealed class Measured(LiveBody live, nint draw, ushort index) {
        public readonly LiveBody Live = live;       // (its Pose: the bones as last drawn)
        public readonly nint Draw = draw;           // (what's drawn for it, and its place among the objects: someone else
        public readonly ushort Index = index;       // at the same address has others - MeasuredSame)
        public long AskedAt;
        public int Waited;
        public bool Good;                           // (its bones are this frame's)
        public CharacterBody? Body;                 // (the one Shape and Parts are of)
        public Task<(BodyShape, BodyParts)>? Measuring;
        public BodyShape? Shape;
        public BodyParts? Parts;                    // (there whenever Shape is)
        public OpeningPlace?[] Openings = new OpeningPlace?[2];   // (its pussy's and butthole's places: MeasuredOpenings - kept while it's measured again)
        public long OpenedAt;                       // (when we last posed an opening of it: HolePose)
        public uint Entity;                         // (whose it is)
        public readonly TailFit?[] Fits = new TailFit?[3];   // (made from Parts' tail and ears - TailFit.cs)
        public Matrix4x4[] Bones = Array.Empty<Matrix4x4>();   // (the bone update's: MeasuredBones)
        public int Recorded = -10, RecordedBefore = -10;       // (the last two frames RecordPre took its bones)
    }

    /// <summary>Where an opening's skin is, in the hip bone's own space: at rest and as last drawn closed. Start: the StartBy a
    /// spot comes with, there (it's At and StartBy together that sit on the opening).</summary>
    private sealed record OpeningPlace(Vector3 Rest, Vector3 Now, Vector3 Start);

    private readonly ConcurrentDictionary<nint, Measured> measured = new();
    private CharacterCapture? measuredCapture;
    private uint measuredArea;

    /// <summary>That character's measured body, asked for by this: null while there's none (being read, too many others, not
    /// allowed, the setting off). Its Shape and Parts are there when it is. <paramref name="ask"/> false: only if it's there
    /// already (for what's asked about everyone near: a crowd would take the few places there are).</summary>
    private unsafe Measured? MeasuredFor(nint actor, bool ask = true) {
        if(!config.MeasuredSpots || actor == 0 || !MeasuredAllowed(actor)) return null;
        Measured? before = null;
        if(measured.TryGetValue(actor, out var m) && !MeasuredSame(actor, m)) { measured.TryRemove(actor, out before); m = null; }
        if(!ask) return m is { Good: true, Shape: not null } ? m : null;
        if(m == null) {
            if(measured.Count >= MeasuredMost && !MeasuredMakeRoom(actor)) return null;
            var obj = &((GameCharacter*)actor)->GameObject;
            m = measured.GetOrAdd(actor, new Measured(new LiveBody(measuredCapture ??= new CharacterCapture(Interface, Data, RawLog)), (nint)obj->DrawObject, obj->ObjectIndex) { Entity = obj->EntityId });
            if(before != null && before.Entity == m.Entity) m.Openings = before.Openings;   // (drawn anew: till it's measured)
        }
        m.AskedAt = Environment.TickCount64;
        return m.Good && m.Shape != null ? m : null;
    }

    /// <summary>Still who was measured (alive): drawn by the same object, at the same place among the objects.</summary>
    private static unsafe bool MeasuredSame(nint actor, Measured m) {
        var obj = &((GameCharacter*)actor)->GameObject;
        return (nint)obj->DrawObject == m.Draw && obj->ObjectIndex == m.Index;
    }

    /// <summary>All places taken: whoever comes after this one and was asked for longest ago is let go of. False: nobody
    /// comes after them.</summary>
    private bool MeasuredMakeRoom(nint actor) {
        var rank = MeasuredRank(actor);
        if(rank == MeasuredAnyone) return false;
        nint oldest = 0;
        var askedAt = long.MaxValue;
        foreach(var (other, m) in measured)
            if(m.AskedAt < askedAt && MeasuredRank(other) > rank) { oldest = other; askedAt = m.AskedAt; }
        return oldest != 0 && measured.TryRemove(oldest, out _);
    }

    private const int MeasuredAnyone = 4;

    /// <summary>Who comes first: you, your target, who you hold (or carry), who's on a leash of yours (GPose: on any there) -
    /// then anyone. (Only ever one further down is let go of for another: two that want the same place don't take turns.)</summary>
    private int MeasuredRank(nint actor) {
        if(SelfActor()?.Address == actor) return 0;
        if((Client.IsGPosing ? Targets.GPoseTarget : Targets.Target)?.Address == actor) return 1;
        if(press?.Target.Actor == actor || hands[0]?.Actor == actor || hands[1]?.Actor == actor || CarryOf(actor) != null) return 2;
        if(Array.Exists(poseLeashesNow, l => l.Line.Actor == actor) || LeashLineOf(actor) != null) return 3;
        return MeasuredAnyone;
    }

    /// <summary>(RecordPre) its bones taken this frame as we leave them: what Customize+ does to them is known the next.</summary>
    private void MeasuredRecorded(nint actor) {
        if(!config.MeasuredSpots || !measured.TryGetValue(actor, out var m) || m.Recorded == renderFrame) return;
        m.RecordedBefore = m.Recorded;
        m.Recorded = renderFrame;
    }

    /// <summary>One whose bones nobody took yet this frame.</summary>
    private bool MeasuredUnrecorded(nint actor) => config.MeasuredSpots && measured.TryGetValue(actor, out var m) && m.Recorded != renderFrame;

    /// <summary>A person, drawn - no Lalafell (nor you one: LalaGuard), and no child (NPCs' bodies: 0104, 0204...).</summary>
    private static unsafe bool MeasuredAllowed(nint actor) {
        if(Pose(actor, out _) == null || LalaGuard(actor)) return false;
        return ((CharacterBase*)((GameCharacter*)actor)->GameObject.DrawObject)->GetModelType() == CharacterBase.ModelType.Human;
    }

    /// <summary>(Every frame, UI, before anything asks) the measured bodies kept up: read, measured, their bones as drawn now.</summary>
    private void UpdateMeasured() {
        if(!config.Enabled || !config.MeasuredSpots) { MeasuredDrop(); return; }
        // (between areas, or in another one: an address could be someone else's now)
        var area = (uint)Client.TerritoryType;
        if(!WorldSteady() || area != measuredArea) measured.Clear();
        measuredArea = area;
        if(!WorldSteady()) return;
        // (yours and your target's: there before they're grabbed - of players, only those you could)
        if(SelfActor() is { } me) MeasuredFor(me.Address);
        if((Client.IsGPosing ? Targets.GPoseTarget : Targets.Target) is ICharacter target &&
           (target is not IPlayerCharacter || Client.IsGPosing || IsPair(target.Address) || LocalOne(target.Address) || StrangersTest)) MeasuredFor(target.Address);
        var now = Environment.TickCount64;
        foreach(var (actor, m) in measured) {
            if(now - m.AskedAt > MeasuredKeptMs || !ObjectAlive(actor) || !MeasuredSame(actor, m)) { measured.TryRemove(actor, out _); continue; }
            // (LinkIk asks for the bones in sync, and from the UI that must not change them - see UpdateDelta: only when they are)
            if(!BonesInSync(actor)) {
                if(++m.Waited > MeasuredWait) m.Good = false;
                continue;
            }
            m.Waited = 0;
            m.Good = m.Live.Update(actor) && m.Live.Body != null;
            if(m.Good && m.Shape != null && m.Live.Body == m.Body && now - m.OpenedAt > MeasuredClosedMs) MeasuredOpeningsNow(m);
            if(m.Good && m.Live.Body != m.Body) {
                m.Shape = null;
                var body = m.Body = m.Live.Body!;
                m.Measuring = Task.Run(() => (body.Shape(), body.Parts()));
            }
            if(m.Measuring is not { IsCompleted: true } done) continue;
            m.Measuring = null;
            if(done.IsCompletedSuccessfully) {
                (var shape, m.Parts) = done.Result;
                m.Openings = MeasuredOpenings(m.Body!, m.Parts, m.Openings);
                if(m.Good && now - m.OpenedAt > MeasuredClosedMs) MeasuredOpeningsNow(m);
                m.Shape = shape;   // (after Parts: it's what tells they're there)
                if(LoggingOn) Log.Warning($"[measured] {NameOf(actor)}: {(m.Shape.Missing.Length + m.Parts.Missing.Length == 0 ? "all there" : string.Join(" ", m.Shape.Missing) + " " + string.Join(" ", m.Parts.Missing))}");
            } else Log.Error(done.Exception!, $"Slappy & Grabby: the body of {NameOf(actor)} couldn't be measured.");
        }
    }

    private void MeasuredDrop() {
        if(!measured.IsEmpty) measured.Clear();
        measuredCapture = null;
    }

    /// <summary>All of its skeletons (the hair's and face's too): in sync, so that reading them changes nothing.</summary>
    private static unsafe bool BonesInSync(nint actor) {
        if(Pose(actor, out var skeleton) == null) return true;   // (none to change)
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose != null && pose->ModelInSync == 0) return false;
        }
        return true;
    }

    /// <summary>Its bones in the measured body's order (model space), for the spots' At: as drawn - in the bone update, as
    /// they'll be drawn from the pose as it is just then, as SkinBoneNow has it.</summary>
    private unsafe Matrix4x4[]? MeasuredBones(nint actor, Measured m) {
        var seen = m.Live.Pose.Bones;
        if(!OnBoneThread) return seen;
        var pose = Pose(actor, out _);
        if(pose == null || m.Body is not { } measuredBody || seen.Length < measuredBody.Bones.Length) return null;
        var body = BodyFor(actor);
        if(m.Bones.Length != measuredBody.Bones.Length) m.Bones = new Matrix4x4[measuredBody.Bones.Length];
        // (posed by a kiss, after this: as drawn last frame)
        var drawn = body.KissPosedFrame >= renderFrame - 2 && !(skins.TryGetValue(actor, out var cloud) && cloud.ClimaxPosedFrame == renderFrame) ? body.Drawn : null;
        // (what Customize+ does: only as measured on the last frame's bones - left from longer ago, it has the change of
        // pose since then in it too)
        var customized = (m.Recorded == renderFrame ? m.RecordedBefore : m.Recorded) == renderFrame - 1;
        for(var b = 0; b < m.Bones.Length; b++) {
            var index = BoneIndex(body, pose, measuredBody.Bones[b].Name);
            if(index < 0) { m.Bones[b] = seen[b]; continue; }   // (the face's, the hair's...: as last drawn)
            var asDrawn = drawn != null && index < drawn.Length;
            var bone = asDrawn ? drawn![index] : default;
            if(!asDrawn && (pose->ModelInSync == 0 || !PeekModel(pose, index, out bone))) {
                var there = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(there == null) return null;
                bone = *there;
            }
            var now = ToMatrix(ToVector(bone.Translation), new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W), ToVector(bone.Scale));
            m.Bones[b] = asDrawn || !customized ? now : now * DeltaOf(body, index);
        }
        return m.Bones;
    }

    // ---------------------------------------------------------------- what goes by it

    /// <summary>A breast or a cheek as measured: the ball it is (its middle and size) and its front on the skin, now (model space).</summary>
    private bool MeasuredBall(nint actor, ZoneDef zone, out (Vector3 At, float Radius) ball, out Vector3 front) {
        ball = default;
        front = default;
        if(MeasuredFor(actor) is not { } m) return false;
        var left = zone.Bone.EndsWith("_l", StringComparison.Ordinal);
        if((zone.Kind == ZoneKind.Breasts ? m.Shape!.Breast(left) : m.Shape!.Butt(left)) is not { } part || MeasuredBones(actor, m) is not { } bones) return false;
        ball = part.At(bones);
        front = part.Front.At(bones).At;
        return float.IsFinite(ball.At.X + ball.At.Y + ball.At.Z + front.X + front.Y + front.Z) && ball.Radius is > 0.005f and < 1f;
    }

    /// <summary>A nipple as measured (world: 0 left, 1 right), that far out of the skin, and the way the skin faces there.</summary>
    private bool MeasuredNipple(nint actor, int side, float outBy, out Vector3 point, out Vector3 outWay) {
        point = outWay = default;
        if(MeasuredFor(actor) is not { } m || m.Shape!.Breast(side == 0) is not { } breast || MeasuredBones(actor, m) is not { } bones ||
           !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var (at, facing) = breast.Front.At(bones);
        point = rootAt + Vector3.Transform((at + facing * outBy) * rootScale, rootTurn);
        outWay = SafeNormal(Vector3.Transform(facing, rootTurn), Vector3.UnitZ);
        return float.IsFinite(point.X + point.Y + point.Z + outWay.X + outWay.Y + outWay.Z);
    }

    /// <summary>The skin point nearest the measured front of a breast (0 the left). Both are in the rest pose - but Slappy's
    /// skin can be some way off there (men's models): none near, none.</summary>
    private bool MeasuredFrontVertex(nint actor, int breast, out SkinCloud? cloud, out int vertex) {
        cloud = null;
        vertex = -1;
        if(MeasuredFor(actor) is not { } m || m.Shape!.Breast(breast == 0) is not { } ball || !skins.TryGetValue(actor, out cloud) || !cloud.Done) return false;
        var front = ball.Front;
        var side = breast == 0 ? "_l" : "_r";
        var nearest = MeasuredNear * MeasuredNear;
        foreach(var v in cloud.Vertices) {
            if(v.Kind != ZoneKind.Breasts || !v.PartBone.EndsWith(side, StringComparison.Ordinal) || Vector3.Dot(v.RestNormal, front.RestFacing) <= 0) continue;
            var off = Vector3.DistanceSquared(v.Rest, front.Rest);
            if(off < nearest) { nearest = off; vertex = v.Index; }
        }
        return vertex >= 0;
    }

    /// <summary>Its pussy's (0) or butthole's (1) opening as measured. Null: not measured, or its skin doesn't tell.</summary>
    private BodyOpening? MeasuredOpening(nint actor, int which, out Measured? m) {
        m = which is 0 or 1 ? MeasuredFor(actor) : null;
        return which == 0 ? m?.Parts!.Front : m?.Parts!.Rear;
    }

    /// <summary>A pussy's or butthole's spot left as it comes: its place is DpsDefault's (a pair's come rounded to 1 mm). How
    /// deep, the way in and where it heads for can be tuned and it's still left alone.</summary>
    private bool HoleLeftAlone(DpsHole hole, int which) =>
        which is 0 or 1 && Vector3.Distance(hole.At, dpsDefaults[which].At) < 0.001f && Vector3.Distance(hole.Way, dpsDefaults[which].Way) < 0.002f &&
        Vector3.Distance(hole.StartBy, dpsDefaults[which].StartBy) < 0.001f && MathF.Abs(hole.InOut - dpsDefaults[which].InOut) < 0.001f;

    /// <summary>A spot's place in its bone's own space: as set - but one left as it comes, on a measured body, where its
    /// opening is. (One that's been picked or moved, a preset, a pair's or an actor's own stays where it's put.) <paramref name="atRest"/>: on the skin as it rests, not as drawn.</summary>
    internal Vector3 HoleAt(nint actor, int which, DpsHole hole, bool atRest = false) {
        if(!config.MeasuredSpots || !HoleLeftAlone(hole, which) || !MeasuredAllowed(actor)) return hole.At;
        MeasuredFor(actor);
        // (a body being measured again - other clothes on: where it was till then)
        return measured.TryGetValue(actor, out var m) && MeasuredSame(actor, m) && m.Openings[which] is { } at
            ? (atRest ? at.Rest : at.Now) - at.Start : hole.At;
    }

    /// <summary>Where a body's openings are. They go with the hip bone alone, as the spots do: the opening's own bones are moved
    /// by what goes in (HolePose), and where that goes would follow them. (Measured again: as far off its rest as it was till now.)</summary>
    private OpeningPlace?[] MeasuredOpenings(CharacterBody body, BodyParts parts, OpeningPlace?[] before) {
        var found = new OpeningPlace?[2];
        for(var which = 0; which < 2; which++) {
            if((which == 0 ? parts.Front : parts.Rear) is not { } opening || body.BoneNamed(DpsBone(which)) is not (>= 0 and var hip) ||
               !Matrix4x4.Decompose(body.Bones[hip].Reference, out _, out var turn, out var bone)) continue;
            var undo = Quaternion.Inverse(turn);
            var at = Vector3.Transform(opening.Spot.Rest - bone, undo);
            if(float.IsFinite(at.X + at.Y + at.Z)) found[which] = new(at, before[which] is { } was ? at + was.Now - was.Rest : at, Vector3.Transform(dpsDefaults[which].StartBy, undo));
        }
        return found;
    }

    /// <summary>The openings' places as drawn now, closed: Customize+ and the legs move their skin against the hip bone too.</summary>
    private static void MeasuredOpeningsNow(Measured m) {
        var bones = m.Live.Pose.Bones;
        for(var which = 0; which < 2; which++) {
            if(m.Openings[which] is not { } place || (which == 0 ? m.Parts!.Front : m.Parts!.Rear) is not { } opening || m.Body!.BoneNamed(DpsBone(which)) is not (>= 0 and var hip) ||
               hip >= bones.Length || !Matrix4x4.Decompose(bones[hip], out _, out var turn, out var bone)) continue;
            var at = Vector3.Transform(opening.Spot.At(bones).At - bone, Quaternion.Inverse(turn));
            if(float.IsFinite(at.X + at.Y + at.Z) && Vector3.DistanceSquared(at, place.Now) > 1e-8f) m.Openings[which] = place with { Now = at };
        }
    }
    /// <summary>Its shaft as measured. Null: not measured, or none found (one that isn't skin, a strap-on's say, isn't).</summary>
    private BodyTube? MeasuredShaft(nint actor, bool ask) => MeasuredFor(actor, ask)?.Parts!.Shaft;

    /// <summary>The tip of an ear that's all on one bone, as measured, with that bone there (model space). Not asked for by
    /// this: it's looked for on everyone near.</summary>
    private bool MeasuredEarTip(nint actor, string? name, Matrix4x4 bone, out Vector3 tip) {
        tip = default;
        if(name == null || MeasuredFor(actor, ask: false) is not { } m || m.Parts!.Ear(name.EndsWith("_l", StringComparison.Ordinal)) is not { Bones.Length: > 0 } ear) return false;
        var first = m.Body!.Bones[ear.Bones[0]];
        if(first.Name != name || !Matrix4x4.Invert(first.Reference, out var undo)) return false;
        tip = Vector3.Transform(Vector3.Transform(ear.Tip.Rest, undo), bone);
        return Vector3.Distance(tip, bone.Translation) is > 0.01f and < 1f;
    }

    /// <summary>(The Tuning window) how it's going with yours.</summary>
    internal string MeasuredNote {
        get {
            if(!config.MeasuredSpots || SelfActor() is not { } me) return string.Empty;
            if(!measured.TryGetValue(me.Address, out var m)) return "You: not measured";
            if(m.Live.Failure is { } failure) return $"You: couldn't be read: {failure}";
            if(m.Waited > MeasuredWait) return "You: waiting, bones not in sync";
            if(!m.Good || m.Shape is not { } shape) return m.Live.Reading || m.Measuring != null ? "You: being measured" : "You: not measured";
            return $"You: measured{(shape.Missing.Length == 0 ? string.Empty : ". " + string.Join(" ", shape.Missing))}";
        }
    }
}
