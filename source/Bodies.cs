using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// The characters being touched: their springs, and writing them onto the bones every frame.
public sealed partial class Plugin {
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastStep;
    private readonly Random random = new();
    // the bounce slider's 100% is 1.5x the parts' own spring speeds (it used to be the 150% setting)
    private const float BounceScale = 1.5f;
    internal readonly HashSet<string> missingBones = new();

    private BoneSpring SpringFor(Body body, int zone) =>
        ZoneDef.All[zone].Kind is ZoneKind.Skin or ZoneKind.Hand ? new BoneSpring(DefFor(zone))      // (a hand resting on the skin pulls nothing: a spring that goes nowhere)
            : body.Springs[zone] ??= new BoneSpring(DefFor(zone));

    /// <summary>The part as set up now: the Rue belly and thigh jiggle bone options swap in their soft bones.</summary>
    private ZoneDef DefFor(int zone) {
        var def = ZoneDef.All[zone];
        if(def.Kind == ZoneKind.Belly && config.RueBelly) return ZoneDef.RueBelly;
        if(def.Kind == ZoneKind.Thighs && config.ThighJiggleBones)
            return def.Bone.EndsWith("_l", StringComparison.Ordinal) ? ZoneDef.SoftThighs[0] : ZoneDef.SoftThighs[1];
        return def;
    }

    /// <summary>Every frame, after the game has posed everyone: move the springs on and put them on the bones.</summary>
    private readonly HashSet<nint> stepAlive = new();
    private unsafe void StepAndApply() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(now - lastStep, 0, 0.05);
        lastDtReal = (float)Math.Clamp(now - lastStep, 0, 1);   // (as long as the frame really took: not cut short)
        lastStep = now;
        lastDt = dt;
        Tick60(dt);
        if(bodies.Count == 0) return;
        var alive = stepAlive;
        alive.Clear();
        foreach(var obj in Objects) alive.Add(obj.Address);
        List<nint>? gone = null;
        foreach(var (actor, body) in bodies) {
            var any = false;
            foreach(var spring in body.Springs) if(spring != null) { any = true; break; }
            if(!alive.Contains(actor) || (!any && !FollowedLast.Contains(actor))) { (gone ??= new()).Add(actor); continue; }
            if(!any) continue;   // (kept: Customize+ is measured on it - nothing to move)
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0) continue;
            for(var z = 0; z < body.Springs.Length; z++) {
                if(body.Springs[z] is not { } spring) continue;
                if(dt > 0) {
                    if(spring.Zone.Chains != null && AnyHandOn(actor, z) != null) {
                        // a hand holds it: it goes where it's pulled, smoothly - no bounce (the hand would shake with it)
                        var ease = 1 - MathF.Exp(-dt * 12);
                        spring.Turn += (spring.TurnTarget - spring.Turn) * ease;
                        spring.Offset += (spring.OffsetTarget - spring.Offset) * ease;
                        spring.Spin = spring.Velocity = Vector3.Zero;
                    } else spring.Step(dt, config.Bounce * BounceScale);
                }
                // ears, tail, hair: their bones are in the other skeletons (face, tail, hair...)
                if(spring.Zone.Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) {
                    if(!BendLooseChain(actor, spring, dt)) body.Springs[z] = null;
                    continue;
                }
                if(spring.Zone.Chains != null) {
                    if(!ApplyChain(body, pose, z, spring, dt)) { body.Springs[z] = null; body.Links[z] = null; }
                    continue;
                }
                var index = BoneIndex(body, pose, spring.Zone.Bone);
                if(index < 0) {
                    // say so once: this body's skeleton doesn't have that bone
                    if(missingBones.Add(spring.Zone.Bone)) Log.Warning($"{spring.Zone.Bone} isn't in the skeleton of {actor:X} - nothing to move.");
                    body.Springs[z] = null;
                    continue;
                }
                if(!spring.Held && spring.Resting && body.PinWeight[z] <= 0) { body.Springs[z] = null; body.PinLocal[z] = null; continue; }
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                var rawBefore = *bone;   // (debug: as found, before this frame's change - and whether still as we left it)
                var rawFrozen = body.Last.TryGetValue(index, out var rawLast) && rawLast.Valid && Same(rawBefore, rawLast.Result);
                // where it and the bones it carries start: as animated - held, as they were when taken (see Pin)
                using var lentBones = Spare.List(out List<int> pinBones);
                pinBones.Add(index);
                var carried = CarriedBones(body, pose, spring.Zone);
                foreach(var ci in carried) if(!pinBones.Contains(ci)) pinBones.Add(ci);
                pinBones.Sort();
                using var lentAnimated = Spare.Map(out Dictionary<int, hkQsTransformf> animated);
                using var lentStarts = Spare.Map(out Dictionary<int, hkQsTransformf> held);
                foreach(var b in pinBones) { var pb = BoneAt(pose, b, hkaPose.PropagateOrNot.DontPropagate); if(pb != null) animated[b] = StartOf(body, b, *pb); }
                var starts = Pin(pinBones, animated, held, pose, body, spring.Held, dt, ref body.PinLocal[z], ref body.PinWeight[z]);
                var start = starts[index];
                var turn = spring.Rotation;
                var grow = 1 + spring.Bulge;
                var pivot = ToVector(start.Translation);
                var result = Moved(start, pivot, pivot + spring.Offset, turn, grow);
                *bone = result;
                body.Last[index] = new Written { Valid = true, Base = animated[index], Result = result };
                var sizeLog = LoggingOn && spring.Zone.Kind == ZoneKind.Breasts && renderFrame - zoneScaleLogFrame >= 600 && SelfActor()?.Address == actor;   // (yours, now and then: a crowd's filled the log)
                if(sizeLog) { zoneScaleLogFrame = renderFrame; ZoneScaleLog(actor, spring.Zone.Bone, body, index, spring, rawBefore, rawFrozen, animated[index], result, body.PinWeight[z]); MuneBonesLog(actor); }
                // the bones hanging off it go along, turning round the same point
                if(config.MoveCarriedBones) foreach(var childIndex in carried) {
                    var child = BoneAt(pose, childIndex, hkaPose.PropagateOrNot.DontPropagate);
                    if(child == null) continue;
                    var childFound = *child;
                    var childFrozen = body.Last.TryGetValue(childIndex, out var childLast) && childLast.Valid && Same(childFound, childLast.Result);
                    var childAnimated = StartOf(body, childIndex, *child);
                    var childStart = starts.TryGetValue(childIndex, out var pinnedChild) ? pinnedChild : childAnimated;
                    var childResult = Moved(childStart, pivot, pivot + spring.Offset, turn, grow);
                    *child = childResult;
                    if(sizeLog) ZoneScaleLog(actor, pose->Skeleton->Bones[childIndex].Name.String ?? string.Empty, body, childIndex, spring, childFound, childFrozen, childStart, childResult, body.PinWeight[z]);
                    body.Last[childIndex] = new Written { Valid = true, Base = childAnimated, Result = childResult };
                }
            }
        }
        if(gone != null) foreach(var actor in gone) bodies.Remove(actor);
    }

    /// <summary>
    /// A chain (the penis): each link has its own spring chasing its share of the part's bend - the links further out
    /// are slower, so the tip trails the base like a snake. Then the chain is posed from the base out: each link turns
    /// with everything before it, plus its own bend. False once it has all settled.
    /// </summary>
    private unsafe bool ApplyChain(Body body, hkaPose* pose, int zone, BoneSpring driver, float dt) {
        var chains = driver.Zone.Chains!;
        var links = body.Links[zone] ??= ChainSprings(driver.Zone, chains);
        // never past its limits (a slap's swing included); hitting one takes the speed out of that way
        // (ears, tail: as far as the part's own angle, any way)
        if(driver.Zone.Kind != ZoneKind.Penis) {
            var most = driver.Zone.MaxAngle * MathF.PI / 180;
            var angle = driver.Turn.Length();
            if(angle > most) { driver.Turn *= most / angle; driver.Spin *= 0.3f; }
        }
        else if(GrabRules.ClampBend(ref driver.Turn, driver.BendDir, driver.BendUp)) driver.Spin *= 0.3f;
        var moving = !driver.Resting || driver.Held;
        // held in a hand: the shaft up to the hand follows the hand, the rest wiggles on past it
        var grip = AnyHandOn(body.Actor, zone);
        var gripBend = Vector3.Zero;   // the bend (axis * angle) the part up to the hand needs
        var gripLinks = 0f;            // how far along (in links) the hand is
        var chain0Length = chains[0].Length;
        string[]? gripChain = null;
        if(grip != null && Root(body.Actor, out var rootAt, out var rootTurn, out var rootScale)) {
            moving = true;
            // the chain that shows (erect if the skeleton has it)
            var chain0 = chains[0];
            foreach(var c in chains) if(TryStart(body, pose, c[0], out _) && TryStart(body, pose, c[^1], out _)) { chain0 = c; break; }
            if(TryStart(body, pose, chain0[0], out var baseAt) && TryStart(body, pose, chain0[^1], out var tipAt)) {
                var length = Vector3.Distance(baseAt, tipAt);
                var dir = SafeNormal(tipAt - baseAt, Vector3.UnitZ);
                var bend = Vector3.Transform(grip.BendWorld, Quaternion.Inverse(rootTurn)) / rootScale;
                // (measured from at least a third of the way out: near the base a small pull would swing it wildly)
                var restPoint = dir * length * MathF.Max(grip.GripT, 0.35f);
                var turn = FromTo(restPoint, restPoint + bend);
                var angle = 2 * MathF.Acos(Math.Clamp(turn.W, -1, 1));
                var axisPart = new Vector3(turn.X, turn.Y, turn.Z);
                gripBend = axisPart.LengthSquared() > 1e-12f ? Vector3.Normalize(axisPart) * angle : Vector3.Zero;
                var up = SafeNormal(Vector3.Transform(grip.UpWorld, Quaternion.Inverse(rootTurn)), Vector3.UnitY);
                GrabRules.ClampBend(ref gripBend, dir, up);
                gripBend *= SmoothStep(grip.Weight);
                gripLinks = grip.GripT * chain0.Length;
                chain0Length = chain0.Length;
                gripChain = chain0;
                // the shaft's own scale where the hand is (Customize+ and the like), times the body's
                var gripBone = BoneIndex(body, pose, chain0[Math.Clamp((int)(grip.GripT * chain0.Length), 0, chain0.Length - 1)]);
                var boneScale = 1f;
                if(gripBone >= 0) {
                    var gb = BoneAt(pose, gripBone, hkaPose.PropagateOrNot.DontPropagate);
                    if(gb != null) boneScale = (gb->Scale.X + gb->Scale.Y + gb->Scale.Z) / 3;
                }
                grip.ShaftScale = Math.Clamp(boneScale, 0.2f, 5f) * rootScale.Y;
                grip.RestDirWorld = Vector3.Normalize(Vector3.Transform(dir, rootTurn));
            }
        }
        // (ears, tail: only the first chain this skeleton has - the others are other races' bones, or a second chain
        // that would turn the same ear twice)
        var onlyChain = -1;
        if(driver.Zone.Kind != ZoneKind.Penis)
            for(var c = 0; c < chains.Length && onlyChain < 0; c++) if(BoneIndex(body, pose, chains[c][0]) >= 0) onlyChain = c;
        // held: the chain's own animation stops (each link as it was against the one before when taken)
        using var lentBones = Spare.List(out List<int> chainBones);
        using var lentAnimated = Spare.Map(out Dictionary<int, hkQsTransformf> chainAnimated);
        using var lentStarts = Spare.Map(out Dictionary<int, hkQsTransformf> chainHeld);
        foreach(var names0 in chains)
            foreach(var name in names0) {
                var ci = BoneIndex(body, pose, name);
                if(ci < 0 || chainAnimated.ContainsKey(ci)) continue;
                var cb = BoneAt(pose, ci, hkaPose.PropagateOrNot.DontPropagate);
                if(cb == null) continue;
                chainBones.Add(ci);
                chainAnimated[ci] = StartOf(body, ci, *cb);
            }
        chainBones.Sort();
        var chainStarts = Pin(chainBones, chainAnimated, chainHeld, pose, body, driver.Held, dt, ref body.PinLocal[zone], ref body.PinWeight[zone]);
        if(body.PinWeight[zone] > 0) moving = true;
        for(var c = 0; c < chains.Length; c++) {
            if(onlyChain >= 0 && c != onlyChain) continue;
            var names = chains[c];
            var springs = links[c];
            var share = 1f / names.Length;
            {
                // the shaft moves by its own springs (pulled by the drag); the hand follows it. In a hand: up to the hand
                // it's held still (no wobble there), past it the rest still wobbles
                var heldLinks = grip != null && ReferenceEquals(names, gripChain ?? chains[0]) && !grip.Stroking ? Math.Clamp((int)MathF.Ceiling(grip.GripT * names.Length), 0, names.Length) : 0;
                for(var i = 0; i < springs.Length; i++) {
                    var link = springs[i];
                    link.TurnTarget = driver.Turn * share;
                    if(i < heldLinks) { link.Turn = link.TurnTarget; link.Spin = Vector3.Zero; }
                    else if(dt > 0) link.Step(dt, config.Bounce * BounceScale);
                    if(!link.Resting) moving = true;
                }
            }
            var turnBefore = Quaternion.Identity;
            Vector3 startBefore = default, placedBefore = default;
            for(var i = 0; i < names.Length; i++) {
                var index = BoneIndex(body, pose, names[i]);
                if(index < 0) break;   // this skeleton's chain is shorter (or missing)
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) break;
                var animatedStart = StartOf(body, index, *bone);
                var start = chainStarts.TryGetValue(index, out var pinnedStart) ? pinnedStart : animatedStart;
                var startAt = ToVector(start.Translation);
                var placed = i == 0 ? startAt : placedBefore + Vector3.Transform(startAt - startBefore, turnBefore);
                var turn = Quaternion.Normalize(turnBefore * springs[i].Rotation);
                var result = start;
                result.Translation.X = placed.X; result.Translation.Y = placed.Y; result.Translation.Z = placed.Z;
                var rotation = Quaternion.Normalize(turn * new Quaternion(start.Rotation.X, start.Rotation.Y, start.Rotation.Z, start.Rotation.W));
                result.Rotation.X = rotation.X; result.Rotation.Y = rotation.Y;
                result.Rotation.Z = rotation.Z; result.Rotation.W = rotation.W;
                *bone = result;
                body.Last[index] = new Written { Valid = true, Base = animatedStart, Result = result };
                turnBefore = turn;
                startBefore = startAt;
                placedBefore = placed;
            }
            // (the grip point comes from the drawn pose - see GripFromPose - so the hand follows the shaft as shown)
        }
        if(grip != null) grip.LastBend = gripBend;
        return moving;
    }

    private static BoneSpring[][] ChainSprings(ZoneDef zone, string[][] chains) => Array.ConvertAll(chains, chain => {
        var springs = new BoneSpring[chain.Length];
        for(var i = 0; i < chain.Length; i++) {
            var along = chain.Length > 1 ? (float)i / (chain.Length - 1) : 0;
            springs[i] = new BoneSpring(zone with { Frequency = zone.Frequency * (1.15f - 0.6f * along), Damping = 0.16f });
        }
        return springs;
    });

    private int zoneScaleLogFrame;

    /// <summary>The bones that go with a part's bone: its listed soft bones (the breasts' iv bones), any other bone named
    /// for it (a modded top's own breast bones - nf_shrt_j_mune_l, nf_bra_j_mune_l...: left behind, that top stayed put while
    /// the breast moved) and everything hanging under all of those. Worked out once per skeleton.</summary>
    internal static unsafe int[] CarriedBones(Body body, hkaPose* pose, ZoneDef zone) {
        BoneIndex(body, pose, zone.Bone);   // (checks the skeleton's the same - else the cache is cleared)
        if(body.Carried.TryGetValue(zone.Bone, out var cached)) return cached;
        var list = new List<int>();
        var own = BoneIndex(body, pose, zone.Bone);
        foreach(var name in zone.Carry) { var i = BoneIndex(body, pose, name); if(i >= 0 && i != own && !list.Contains(i)) list.Add(i); }
        // (the breasts only: other parts' bones have whole limbs under them)
        if(zone.Kind != ZoneKind.Breasts) return body.Carried[zone.Bone] = list.ToArray();
        var bones = pose->Skeleton->Bones;
        for(var i = 0; i < bones.Length; i++) {
            if(i == own || list.Contains(i)) continue;
            var name = bones[i].Name.String;
            if(name == null) continue;
            // (the part's bone - or one of its soft bones, a male body's chest muscle bone too: a top's own copy of it)
            if(name.Length > zone.Bone.Length && name.EndsWith("_" + zone.Bone, StringComparison.Ordinal)) { list.Add(i); continue; }
            foreach(var carried in zone.Carry)
                if(name.Length > carried.Length && name.EndsWith("_" + carried, StringComparison.Ordinal)) { list.Add(i); break; }
        }
        // (and what hangs under them - and under the part's own bone: posed in place, nothing follows by itself)
        var parents = pose->Skeleton->ParentIndices;
        var inTree = new HashSet<int>(list);
        if(own >= 0) inTree.Add(own);
        for(var i = 0; i < parents.Length; i++)
            if(i != own && !inTree.Contains(i) && parents[i] >= 0 && inTree.Contains(parents[i])) { inTree.Add(i); list.Add(i); }
        list.Sort();
        return body.Carried[zone.Bone] = list.ToArray();
    }

    /// <summary>Debug: a breast's size through the frame - as found, where it started, as written, as drawn after
    /// Customize+ & co last frame, and what they were taken to do to it.</summary>
    private void ZoneScaleLog(nint actor, string bone, Body body, int index, BoneSpring spring, hkQsTransformf found, bool frozen, hkQsTransformf start, hkQsTransformf written, float pin) {
        static string S(hkQsTransformf t) => FormattableString.Invariant($"{t.Scale.X:0.000}/{t.Scale.Y:0.000}/{t.Scale.Z:0.000}");
        var drawn = body.Drawn is { } d && index < d.Length ? S(d[index]) + FormattableString.Invariant($" at {d[index].Translation.X:0.000}/{d[index].Translation.Y:0.000}/{d[index].Translation.Z:0.000}") : "-";
        var delta = body.Delta is { } dl && index < dl.Length ? FormattableString.Invariant($"{new Vector3(dl[index].M11, dl[index].M12, dl[index].M13).Length():0.000}") : "-";
        var post = body.Post is { } p && index < p.Length ? FormattableString.Invariant($"{new Vector3(p[index].M11, p[index].M12, p[index].M13).Length():0.000}") : "-";
        Log.Trace("zone size", $"{(Objects.LocalPlayer is { } me && me.Address == actor ? "YOU" : "THEM")} {ZoneDefName(spring)} {bone}: found {S(found)}{(frozen ? " (as we left it)" : "")} at {found.Translation.X:0.000}/{found.Translation.Y:0.000}/{found.Translation.Z:0.000}, start {S(start)}, written {S(written)} at {written.Translation.X:0.000}/{written.Translation.Y:0.000}/{written.Translation.Z:0.000}, drawn last frame {drawn}; Customize+ taken as x{delta} (post {post}); held {spring.Held}, squeeze {spring.Bulge:0.000} -> {spring.BulgeTarget:0.000}, pin {pin:0.00}");
    }

    internal static string ZoneDefName(BoneSpring spring) => spring.Zone.Name;

    /// <summary>Debug: every skeleton on them with breast bones (a modded body's iv bones may be in one of its own) -
    /// which, hung on what, and each such bone's size and place now.</summary>
    internal static unsafe void MuneBonesLog(nint actor) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return;
        var line = new System.Text.StringBuilder($"{(Objects.LocalPlayer is { } me && me.Address == actor ? "YOU" : "THEM")} skeletons:");
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var partial = skeleton->PartialSkeletons[p];
            var pose = partial.GetHavokPose(0);
            if(pose == null || pose->Skeleton == null) continue;
            var bones = pose->Skeleton->Bones;
            var count = Math.Min(bones.Length, pose->ModelPose.Length);
            line.Append(FormattableString.Invariant($" | #{p} ({bones.Length} bones, hung on main bone {partial.ConnectedParentBoneIndex} by its {partial.ConnectedBoneIndex}, in sync {pose->ModelInSync})"));
            for(var i = 0; i < count; i++) {
                var name = bones[i].Name.String ?? string.Empty;
                if(!name.Contains("mune", StringComparison.Ordinal)) continue;
                var t = pose->ModelPose[i];
                line.Append(FormattableString.Invariant($" {name}[{i}] {t.Scale.X:0.000}/{t.Scale.Y:0.000}/{t.Scale.Z:0.000} at {t.Translation.X:0.000}/{t.Translation.Y:0.000}/{t.Translation.Z:0.000}"));
            }
        }
        Log.Trace("zone size", line.ToString());
    }

    // ---------------------------------------------------------------- held parts keep still

    /// <summary>
    /// Held: a part's bones stop following their own animation (a tail swaying, a jiggle in the idle) - each stays as it
    /// was against its parent when taken, so it still moves with the body, just not on its own. Eased in when taken and
    /// back out when let go. <paramref name="bones"/>: parents before children; <paramref name="animated"/>: each as the
    /// game posed it; <paramref name="body"/>: whose pose it is (null: another of their skeletons - its bones outside the part taken as they
    /// are). Returns where each starts: <paramref name="animated"/>, or <paramref name="result"/> (empty till now) filled.
    /// </summary>
    internal static unsafe Dictionary<int, hkQsTransformf> Pin(List<int> bones, Dictionary<int, hkQsTransformf> animated, Dictionary<int, hkQsTransformf> result, hkaPose* pose, Body? body,
        bool held, float dt, ref Dictionary<int, hkQsTransformf>? locals, ref float weight) {
        var parents = pose->Skeleton->ParentIndices;
        weight = Math.Clamp(weight + (held ? dt * 10 : -dt * 3.5f), 0, 1);
        if(held && locals == null) {
            locals = new Dictionary<int, hkQsTransformf>();
            foreach(var b in bones) {
                if(!animated.TryGetValue(b, out var self)) continue;
                var p = b >= 0 && b < parents.Length ? parents[b] : -1;
                hkQsTransformf? parent = animated.TryGetValue(p, out var inside) ? inside : BodyStart(body, pose, p);
                if(parent is { } pt) locals[b] = LocalOf(pt, self);
            }
        }
        if(!held && weight <= 0) locals = null;
        if(locals == null || weight <= 0) return animated;
        var w = weight * weight * (3 - 2 * weight);
        foreach(var (b, was) in animated) result[b] = was;
        using var lent = Spare.Map(out Dictionary<int, hkQsTransformf> pinned);
        foreach(var b in bones) {
            if(!animated.TryGetValue(b, out var self) || !locals.TryGetValue(b, out var local)) continue;
            var p = b >= 0 && b < parents.Length ? parents[b] : -1;
            hkQsTransformf? parent = pinned.TryGetValue(p, out var inside) ? inside : BodyStart(body, pose, p);
            if(parent is not { } pt) continue;
            var full = ComposeWith(pt, local);
            pinned[b] = full;
            result[b] = Blend(self, full, w);
        }
        return result;
    }

    // Lalafell are left out (they look like children) - as they're drawn: a Lalafell made another race with
    // Glamourer / Mare is drawn as that race (allowed); anyone made a Lalafell that way is drawn as one (left out).
    // Children of any race (NPCs, or anyone drawn with a child's body) are left out just the same: wherever a Lalafell's
    // spoken of here or asked about with these, a child is one too.

    /// <summary>You're drawn as a Lalafell: grabbing, slapping and hand holding only as LalaGuard allows; no leashing anyone - the phone and a
    /// leash on a minion only.</summary>
    private static bool SelfLalafell => Objects.LocalPlayer is { } me && DrawnLalafell(me.Address);

    /// <summary>Lalafell (as they're drawn) - or you one: grabs, slaps and hand holding, yes; but nothing of the breasts,
    /// butt, thighs, penis or balls, or the skin round the hips.</summary>
    internal static bool LalaGuard(nint actor) => LalaOnly(actor) || outCold.Contains(actor) || outColdMe;
    /// <summary>...a Lalafell only, passed out or not: how an arm's placed doesn't change because somebody passes out, nor what they've put over their name.</summary>
    internal static bool LalaOnly(nint actor) => SelfLalafell || DrawnLalafell(actor) || ActingLalafell;
    /// <summary>Passed out, nobody starts any of that with them either - nor they with anyone: no DPS, no kiss, nothing below a shoulder or a hand (RpPassOut.cs).</summary>
    private static volatile System.Collections.Generic.HashSet<nint> outCold = new();
    private static volatile bool outColdMe;
    /// <summary>...or the one whose hands the mouse has instead of yours (Actor Hands; GPose: your target there).</summary>
    private static bool ActingLalafell => (selfScoped != null || GposePuppetOn) && SelfActor() is { } acting && DrawnLalafell(acting.Address);
    internal static bool LalaOff(ZoneKind kind) => kind is ZoneKind.Butt or ZoneKind.Breasts or ZoneKind.Thighs or ZoneKind.Penis or ZoneKind.Balls;

    internal static unsafe bool Allowed(IGameObject obj) {
        if(obj is not ICharacter || IsMinion(obj.Address)) return false;   // (minions: no body like ours - only kissed, Pet.cs)
        return !DrawnLalafell(obj.Address) && !outCold.Contains(obj.Address) && !outColdMe;
    }

    /// <summary>Drawn as a Lalafell - or as a child, of any race: by the body it's drawn with (its skeleton's race - 1101 /
    /// 1201 / NPCs' 1104 / 1204, a child's ends in 04: 0104, 0804, 9104... - or the drawn body's own settings); not drawn
    /// yet: by the character's settings.</summary>
    internal static unsafe bool DrawnLalafell(nint actor) {
        var character = (GameCharacter*)actor;
        var draw = character->GameObject.DrawObject;
        if(draw != null && draw->Object.GetObjectType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) {
            var characterBase = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw;
            if(characterBase->GetModelType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase.ModelType.Human) {
                var human = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)characterBase;
                var code = human->RaceSexId;
                if(code % 100 == 4 || human->Customize.BodyType == ChildBody) return true;
                if(code >= 101 && code <= 1899) return code / 100 is 11 or 12;
                return human->Customize.Race == 3;
            }
        }
        return character->DrawData.CustomizeData.Race == 3 || character->DrawData.CustomizeData.BodyType == ChildBody;
    }
    private const byte ChildBody = 4;   // (the settings' body type that's a child's)
}
