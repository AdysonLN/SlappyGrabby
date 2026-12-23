using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// A titjob (DPS spot 5): the shaft between the breasts. The one whose breasts they are stays as their animation (and
// their crouch) has them - no lean - with only a slight bob of the torso, the head going with it. Their hands grab the
// breasts from the sides (the grab system) and work them up and down the shaft, pressed together; the shaft bends into
// the cleavage - found from the breasts' skin as it's drawn - and runs up between them (Dps.cs). A second one on the
// same shaft: from the other side, the shaft bent into the first one's.
public sealed partial class Plugin {
    internal const int DpsTits = 5;
    // (the point between the spot and the inside one almost at the inside one: the shaft only bunches up past that - 30 cm and
    // more up the cleavage, never reached - so the tip goes on out the top as it is)
    private static readonly DpsHole DpsTitsSpot = new() { Set = true, At = TitsData.SpotAt, Way = TitsData.SpotWay, MidAlong = 0.95f };

    // (bobs a minute at 100% DPS speed; how far up the shaft the cleavage's bottom goes - from, to, of its length;
    // s to ease in and out, knelt: longer; the breasts' own push with each stroke, degrees)
    private const float TitsBobPerMinute = 40f, TitsFrom = 0.12f, TitsTo = 0.55f, TitsEase = 0.5f, TitsKneelEase = 1.0f;
    // (of each stroke: how much the body rocks with it - the rest is the breasts pushed up and down it by the hands;
    // how far the breasts go either way at most, m at size 1)
    private const float TitsBodyShare = 0f, TitsBreastMost = 0.045f;
    // (the torso's own bob with each stroke: the lower and upper back tipped this far, degrees - the head kept looking where it was)
    private const float TitsTorsoLow = 4f, TitsTorsoHigh = 5f, TitsNod = 4f;
    // (each one's breasts as pushed this frame - model, from where the chest has them: the shaft's bend goes by it, Dps.cs)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, Vector3> titsShift = new();

    private sealed class TitsRun {
        public nint From;
        public float Phase, Weight;
        public float Stroke;        // (where the breasts are in their stroke: 1 down at the base, -1 up at the tip)
        public float Hold;          // (the shaft's owner coming: 0-1 - squeezed, held down at the base)
        public double BuildUntil;   // (about to: quicker and quicker till then)
        public int Frame;
        public bool Kneel;
        public Vector3 Wanted, Along;
        public float DepthFix, Settled, Reach;
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, TitsRun> titsRuns = new();   // (render's - the UI reads it: UpdateTitsHands)
    private readonly HashSet<int> titsTouched = new();
    private readonly HashSet<nint> titsBent = new();   // (shafts already bent into a cleavage this frame - the first one's)
    // (a shaft between several pairs of breasts: whose were there first - it's bent into theirs, and how deep between
    // them it sits is as they have it set, for everyone on it; they stop: the next one's)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, nint> titsLead = new();

    /// <summary>(Every frame, UI - after what's going is worked out) each shaft's first pair of breasts kept, while it's still on it.</summary>
    private void TitsLeadsFind() {
        var list = dpsNow;
        foreach(var (from, was) in titsLead) {
            var still = false;
            foreach(var d in list) if(d.Which == DpsTits && d.From == from && d.On == was) { still = true; break; }
            if(!still) titsLead.TryRemove(from, out _);
        }
        foreach(var d in list) if(d.Which == DpsTits && d.From != 0 && d.On != 0) titsLead.TryAdd(d.From, d.On);
    }

    /// <summary>The one whose settings a pair of breasts on a shaft goes by: the first on that shaft - alone on it, or on none: their own.</summary>
    private nint TitsLeadFor(nint on) {
        if(titsLead.IsEmpty) return on;
        foreach(var d in dpsNow) if(d.Which == DpsTits && d.On == on) return titsLead.TryGetValue(d.From, out var lead) ? lead : on;
        return on;
    }
    private string titsMiss = "";
    private DateTime titsTickLogged;
    private string? titsPullLogged;   // (the hands' pull last set, for the log - UpdateTitsHands)
    private DateTime titsLogged;

    // ---------------------------------------------------------------- down to the shaft (UI)

    // (yours, as it starts: crouched so the cleavage is at the shaft - by the crouch itself (Crouch.cs): pairs see it as
    // any crouch, and the crouch key and the wheel take it from there. Stood up again when it's over)
    private nint titsCrouchFrom;
    private bool titsCrouchSet, titsCrouchDone;
    private double titsCrouchSince;

    /// <summary>(Every frame, UI) the shaft between your breasts: once, as it starts - stood up, not down by hand already -
    /// down to it.</summary>
    private void UpdateTitsCrouch() {
        var me = SelfActor()?.Address ?? 0;
        nint from = 0;
        if(me != 0 && config.Enabled && !Client.IsGPosing && !SelfLalafell)
            foreach(var d in dpsNow) if(d.Which == DpsTits && d.On == me && d.From != me) { from = d.From; break; }
        if(from == 0) {
            // (over: up again - if it was this that took you down)
            if(titsCrouchFrom != 0 && titsCrouchSet && crouchLevel > 0f) crouchLevel = 0f;
            titsCrouchFrom = 0;
            titsCrouchSet = false;
            return;
        }
        var now = clock.Elapsed.TotalSeconds;
        if(titsCrouchFrom != from) { titsCrouchFrom = from; titsCrouchSet = false; titsCrouchDone = false; titsCrouchSince = now; }
        if(titsCrouchDone) return;
        // (off; down already - by hand, sat: as you are; the shaft not measured within a few seconds: left)
        if(!config.TitsCrouch || crouchLevel > 0.001f || Seated(me) || now - titsCrouchSince > 4) { titsCrouchDone = true; return; }
        if(TitsCrouchLevel(from, me) is not { } level) return;
        titsCrouchDone = true;
        if(level > 0.02f) {
            crouchLevel = Math.Clamp(level, 0f, 1f);
            titsCrouchSet = true;
            if(LoggingOn) Log.Warning(FormattableString.Invariant($"[tits] crouched to the shaft: level {level:0.00}"));
        }
    }

    /// <summary>How far down (the crouch's own level) puts the cleavage where the shaft's stroke has its middle: knees
    /// bent for a little, on the knees for more, sat back toward the heels for the most. Null: not measured yet.</summary>
    private unsafe float? TitsCrouchLevel(nint from, nint on) {
        if(!dpsShaftMetres.TryGetValue(from, out var length) || !(length > 0.01f) || !float.IsFinite(length)) return null;
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(from, out var rootAt, out var rootTurn, out var rootScale)) return null;
        if(!DpsChain(from, out var chain) || chain.Length == 0 || !PeekModel(pose, chain[0], out var bone)) return null;
        var baseAt = rootAt + Vector3.Transform(ToVector(ShaftStart(HandBody(from), chain[0], bone).Translation) * rootScale, rootTurn);
        if(!DpsHoleWorld(on, DpsTits, DpsTitsSpot, out var spot, out var way, out _, out _)) return null;
        var along = SafeNormal(way, Vector3.UnitY);
        var down = spot.Y - (baseAt.Y + along.Y * length * 0.5f * (TitsFrom + TitsTo));
        if(!float.IsFinite(down)) return null;
        if(down < 0.03f) return 0f;   // (level with it, or under it: nothing to go down for)
        var mine = Pose(on, out _);
        if(mine == null || mine->ModelInSync == 0 || mine->Skeleton == null || !Root(on, out _, out _, out var myScale)) return null;
        var body = HandBody(on);
        var count = Math.Min(Math.Min(mine->Skeleton->Bones.Length, mine->ModelPose.Length), Math.Min(mine->LocalPose.Length, mine->Skeleton->ReferencePose.Length));
        var unit = KissUnit(body, mine, count);
        if(unit <= 0f) return null;
        // (the knees bent: down by up to 0.28 of the body's size - the crouch's first notches)
        var size = unit * myScale.Y;
        var bent = 0.28f * size;
        if(down <= bent) return 0.4f * down / bent;
        if(!Read(mine, BoneIndex(body, mine, "j_asi_a_l"), out var hip, out _) || !Read(mine, BoneIndex(body, mine, "j_asi_b_l"), out var knee, out _)) return 0.4f;
        // (on the knees, upright: the hips a thigh above them - sat back from there, the thighs tipping: lower)
        var thigh = Vector3.Distance(hip, knee) * myScale.Y;
        var upright = hip.Y * myScale.Y - KissKneeUp * size - thigh;
        if(!(thigh > 0.05f) || upright <= bent) return 0.4f;
        if(down < upright) return down - bent < upright - down ? 0.4f : 0.41f;   // (between the two: the nearer)
        const float most = 68f * MathF.PI / 180f;
        var sit = MathF.Acos(Math.Clamp(1f - (down - upright) / thigh, MathF.Cos(most), 1f));
        return 0.41f + 0.59f * sit / most;
    }

    /// <summary>(Render, with the kisses' leans - before the shafts are bent: they bend to where the cleavage's gone.)</summary>
    private void ApplyTits() {
        titsBent.Clear();
        var list = dpsNow;
        if(titsRuns.Count == 0 && !list.Any(d => d.Which == DpsTits)) return;
        var dt = Math.Clamp(lastDt, 0f, 0.1f);
        foreach(var (from, on, which, _) in list) {
            if(which != DpsTits || from == 0 || on == 0 || from == on) continue;
            if(!titsRuns.TryGetValue(on, out var run)) {
                if(titsRuns.Count > 16) titsRuns.Clear();
                titsRuns[on] = run = new TitsRun();
            }
            run.From = from;
            run.Frame = renderFrame;
        }
        foreach(var on in titsRuns.Keys.ToArray()) {
            var run = titsRuns[on];
            var going = run.Frame == renderFrame;
            titsShift.TryRemove(on, out _);
            if(!ObjectAlive(on) || !ObjectAlive(run.From)) { titsRuns.TryRemove(on, out _); continue; }
            var ease = run.Kneel ? TitsKneelEase : TitsEase;
            // (a kiss or a mouth's bob has the body meanwhile; a Lalafell: none of it)
            if(kissWeight.ContainsKey(on) || oralPosedOn.Contains(on) || DrawnLalafell(on) || DrawnLalafell(run.From)) {
                run.Weight = MathF.Max(0f, run.Weight - dt / ease);
                if(!going) titsRuns.TryRemove(on, out _);
                continue;
            }
            try {
                var speed = DpsSpeedNow(new List<nint> { run.From, on });
                // (about to come: quicker and quicker; coming: squeezed and held down at the base, till it's done - then on
                // from there)
                var clockNow = clock.Elapsed.TotalSeconds;
                var build = run.BuildUntil > clockNow ? 1f - (float)Math.Clamp((run.BuildUntil - clockNow) / TitsBuildFor, 0, 1) : 0f;
                var coming = TitsComingFor(run.From, clockNow);
                run.Hold = Math.Clamp(run.Hold + (coming ? dt / 0.3f : -dt / 0.9f), 0f, 1f);
                var phase = run.Phase + dt * TitsBobPerMinute / 60f * Math.Clamp(speed, 0f, 4f) * (1f + 1.4f * build) * (1f - run.Hold) * 2f * MathF.PI;
                run.Phase = float.IsFinite(phase) ? phase % (2f * MathF.PI) : 0f;
                if(run.Hold >= 0.999f) run.Phase = 2f * MathF.PI - 0.5f;   // (held: let go, it starts from the bottom)
                run.Stroke = MathF.Cos(run.Phase + 0.5f) * (1f - run.Hold) + run.Hold;
                var fresh = run.Weight <= 0f;
                if(fresh) { run.DepthFix = 0f; run.Settled = 0f; }
                var found = TitsGoal(run.From, on, run, fresh, out var goal, out var inReach, out var legsAt, out var stroke, out var facing);
                var want = going && found;
                if(going && !want) TitsLog(titsMiss);
                run.Weight = Math.Clamp(run.Weight + (want ? 1f : -1f) * dt / ease, 0f, 1f);
                if(run.Weight <= 0f && !going) { titsRuns.TryRemove(on, out _); continue; }
                if(!found || run.Weight <= 0.001f) continue;
                if(want && run.Weight > 0.5f) ToyStrokeNote(run.From, on, DpsTits, (1f + run.Stroke) * run.Reach);   // (your toy: the breasts down at the base, all the way in)
                var w = SmoothStep(run.Weight);
                // (no lean, no kneeling: the body and head stay as the animation (and your crouch) have them - only a
                // slight bob of the torso, the head kept looking where it does)
                var bobbed = TitsTorsoBob(on, w, run.Stroke);
                if(LoggingOn && (DateTime.UtcNow - titsTickLogged).TotalSeconds >= 0.25) {
                    titsTickLogged = DateTime.UtcNow;
                    var shaft = dpsShaftMetres.TryGetValue(run.From, out var len) ? len : -1f;
                    var spotOk = DpsHoleWorld(on, DpsTits, DpsTitsSpot, out var spotW, out var wayW, out _, out var insideW);
                    var skin = titsCleavage.TryGetValue(on, out var cl) ? $"{cl.X * 100:0.0}/{cl.Y * 100:0.0}/{cl.Z * 100:0.0}" : "none (bones)";
                    Log.Warning(FormattableString.Invariant($"[tits] tick on={on:X} w={w:0.00} phase={run.Phase:0.00} reach={run.Reach * 100:0.0}cm shaft={shaft * 100:0.0}cm torso={bobbed} spot={(spotOk ? $"{spotW.X:0.000}/{spotW.Y:0.000}/{spotW.Z:0.000}" : "none")} way={wayW.X:0.00}/{wayW.Y:0.00}/{wayW.Z:0.00} inside={insideW.X:0.000}/{insideW.Y:0.000}/{insideW.Z:0.000} cleavage(chest axes,cm)={skin} pulled={(titsPullLogged ?? "-")}"));
                }
                // (the hands and breasts: your own - your hands grab them (the grab system, synced to your pairs: UpdateTitsHands);
                // a pair's - their game grabs, as synced; anyone else's (your copy, GPose) - posed here)
                var me = SelfActor()?.Address ?? 0;
                if(on != me && RemoteFor(on) == null && !TitsGrabbed(on)) TitsArms(on, w, run.Stroke, run.Reach);
            } catch(Exception ex) { Log.Warning($"[tits] {ex.Message}"); }
        }
    }

    private void TitsLog(string why) {
        if(!LoggingOn || (DateTime.UtcNow - titsLogged).TotalSeconds < 1) return;
        titsLogged = DateTime.UtcNow;
        Log.Warning($"[tits] not leant: {why}");
    }

    /// <summary>Where the lips go for the cleavage to be at the middle of the stroke on the shaft (along the line from the
    /// shaft's base to the cleavage); <paramref name="stroke"/>: how far off that middle the stroke has it now;
    /// <paramref name="facing"/>: up that line - the face looks down it, at the shaft.</summary>
    private unsafe bool TitsGoal(nint from, nint on, TitsRun run, bool fresh, out Vector3 goal, out bool inReach, out Vector3 legsAt, out Vector3 stroke, out Vector3 facing) {
        goal = legsAt = stroke = facing = default;
        inReach = false;
        if(!dpsShaftMetres.TryGetValue(from, out var length) || !(length > 0.01f) || !float.IsFinite(length)) { titsMiss = "the shaft not measured yet"; return false; }
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(from, out var rootAt, out var rootTurn, out var rootScale)) { titsMiss = "the shaft's owner not posed"; return false; }
        if(!DpsChain(from, out var chain) || chain.Length == 0 || !PeekModel(pose, chain[0], out var bone)) { titsMiss = "no shaft base"; return false; }
        var model = ToVector(ShaftStart(HandBody(from), chain[0], bone).Translation);
        var baseAt = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        if(!DpsHoleWorld(on, DpsTits, DpsTitsSpot, out var spot, out var way, out _, out _)) { titsMiss = "no cleavage"; return false; }
        if(!KissMouthWorld(on, out var lips)) { titsMiss = "no lips"; return false; }
        if(!Root(on, out var themAt, out _, out var themScale)) { titsMiss = "not posed"; return false; }
        var toSpot = spot - baseAt;
        var far = toSpot.Length();
        if(!float.IsFinite(far)) { titsMiss = "not finite"; return false; }
        // (stood up, the chest well above it and a way off: down on the knees to it, the whole time - as a bob kneels)
        var free = CrouchLevelOf(on) <= 0.001f && !Seated(on);
        if(fresh) run.Kneel = free && far > 1.2f * length && spot.Y - baseAt.Y > 0.2f * themScale.Y;
        Vector3 along;
        if(run.Kneel) {
            var toThem = themAt - baseAt;
            toThem.Y = 0f;
            var off = toThem.Length();
            inReach = free && off <= OralBobKneelReach * themScale.Y;
            if(!inReach) titsMiss = !free ? "knelt no longer" : "too far off to kneel to";
        } else {
            inReach = far <= 2.5f * length;
            if(!inReach) titsMiss = "out of reach";
        }
        // (the shaft runs up the cleavage, the way the breastbone goes: the cleavage put above its base, not beside it -
        // the tip comes out on top, between them)
        along = SafeNormal(way, Vector3.UnitY);
        // (how far up the shaft the cleavage's bottom is: between the two, eased at each end)
        var middle = length * 0.5f * (TitsFrom + TitsTo);
        var depth = length * (TitsFrom + (TitsTo - TitsFrom) * (0.5f - 0.5f * MathF.Cos(run.Phase)));
        // (the lips: kept where they are from the cleavage - the lean moves the two together)
        goal = lips + (baseAt + along * middle - spot);
        // (the body rocks a little of it; the breasts, pushed by the hands, the rest - TitsArms)
        stroke = along * ((depth - middle) * TitsBodyShare);
        run.Reach = MathF.Min(length * 0.5f * (TitsTo - TitsFrom) * (1f - TitsBodyShare), TitsBreastMost * themScale.Y) * TitsSetOf(on).Move;
        depth = middle + (depth - middle) * TitsBodyShare;
        facing = along;
        if(run.Kneel) legsAt = goal;
        run.Wanted = baseAt + along * depth;
        run.Along = along;
        goal += along * run.DepthFix;
        if(!float.IsFinite(goal.X) || !float.IsFinite(goal.Y) || !float.IsFinite(goal.Z) || !float.IsFinite(stroke.X)) { titsMiss = "the goal not finite"; return false; }
        return true;
    }

    /// <summary>The arms and hands as the pose has them against the chest (pressing the breasts together); then the
    /// breasts pushed up and down the cleavage's way with each stroke (<paramref name="reach"/> either way, world m) and
    /// the hands moved along with them - each arm bent to put its wrist where it was plus that.</summary>
    private unsafe void TitsArms(nint actor, float w, float strokeNow, float reach) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out _, out _, out var rootScale)) return;
        var body = HandBody(actor);
        titsTouched.Clear();
        foreach(var (bone, against, turn) in TitsData.Pose) {
            // (the back, neck and head: the lean's)
            if(bone is "j_sebo_a" or "j_sebo_b" or "j_sebo_c" or "j_kubi" or "j_kao") continue;
            var b = BoneIndex(body, pose, bone);
            var a = BoneIndex(body, pose, against);
            if(b < 0 || a < 0 || !Read(pose, a, out _, out var againstTurn) || !Read(pose, b, out var at, out var now)) continue;
            var by = Quaternion.Normalize(Quaternion.Normalize(againstTurn * turn) * Quaternion.Inverse(now));
            if(!float.IsFinite(by.W)) continue;
            RotateSubtree(body, pose, b, at, Quaternion.Slerp(Quaternion.Identity, by, w), titsTouched);
        }
        var chest = BoneIndex(body, pose, "j_sebo_c");
        if(chest < 0 || !Read(pose, chest, out _, out var chestTurn)) return;
        var way = SafeNormal(Vector3.Transform(TitsData.SpotWay, chestTurn), Vector3.UnitY);
        // (a beat ahead of the body's own rock - up the shaft as the body comes down)
        var shift = way * (reach / MathF.Max(rootScale.Y, 0.01f) * -strokeNow * w);
        if(!float.IsFinite(shift.X) || !float.IsFinite(shift.Y) || !float.IsFinite(shift.Z)) return;
        foreach(var name in new[] { "j_mune_l", "j_mune_r" }) {
            var i = BoneIndex(body, pose, name);
            if(i >= 0) MoveSubtree(body, pose, i, shift, titsTouched);
        }
        titsShift[actor] = shift;
        // the hands: each palm on the outside of its breast as it is now, pressing it in toward the other
        if(!TitsBreasts(actor, body, pose, out var left, out var right, out var size)) return;
        var middle = (left + right) * 0.5f;
        for(var side = 0; side < 2; side++) {
            var centre = side == 0 ? left : right;
            var outward = SafeNormal(centre - middle, side == 0 ? Vector3.UnitX : -Vector3.UnitX);
            var palmAt = centre + outward * (size * 0.55f);
            // (on the skin as it's drawn, where that's known: the breast's bone as it is now, and out to its side from there)
            if(titsSides.TryGetValue((actor, side), out var onSkin) && Read(pose, BoneIndex(body, pose, side == 0 ? "j_mune_l" : "j_mune_r"), out var boneNow, out _)) {
                palmAt = boneNow + Vector3.Transform(onSkin, chestTurn);
                outward = SafeNormal(palmAt - middle, outward);
            }
            if(!PalmNormal(body, pose, side, out _, out _, out var palmNow)) continue;
            TitsHandBy(body, pose, SideName[side], (palmAt - palmNow) * w);
            // (the palm turned onto it)
            var hand = BoneIndex(body, pose, $"j_te_{SideName[side]}");
            if(hand >= 0 && Read(pose, hand, out var wrist, out _) && PalmNormal(body, pose, side, out var palm, out _, out _))
                RotateSubtree(body, pose, hand, wrist, Quaternion.Slerp(Quaternion.Identity, FromTo(palm, -outward), 0.8f * w), titsTouched);
        }
    }

    // (each breast's front from its bone, in the bone's own axes - with its size: m at scale 1, as the pose's body has it)
    private static readonly Vector3 TitsFrontL = new(0.991f, 0.055f, -0.121f), TitsFrontR = new(0.991f, 0.055f, 0.121f);
    private const float TitsBreastLength = 0.1193f;

    /// <summary>The middle of each breast as it is now (model), and how far a breast reaches from its bone (model) - as
    /// measured (MeasuredBody.cs): the balls they are, on their bones as pushed this frame, and how big across.</summary>
    private unsafe bool TitsBreasts(nint actor, Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, out Vector3 left, out Vector3 right, out float size) {
        left = right = default;
        size = 0f;
        int l = BoneIndex(body, pose, "j_mune_l"), r = BoneIndex(body, pose, "j_mune_r"), back = BoneIndex(body, pose, "j_sebo_b");
        if(l < 0 || r < 0 || !Read(pose, l, out var lAt, out var lTurn) || !Read(pose, r, out var rAt, out var rTurn)) return false;
        // (how big: the breast bones' own scale, against the chest's)
        static float Mean(FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf t) => (MathF.Abs(t.Scale.X) + MathF.Abs(t.Scale.Y) + MathF.Abs(t.Scale.Z)) / 3f;
        var grow = 1f;
        Vector3 lGrow = Vector3.One, rGrow = Vector3.One;
        if(PeekModel(pose, l, out var lm) && PeekModel(pose, r, out var rm)) {
            var against = back >= 0 && PeekModel(pose, back, out var bm) && Mean(bm) > 0.05f ? Mean(bm) : 1f;
            grow = Math.Clamp((Mean(lm) + Mean(rm)) * 0.5f / against, 0.5f, 3f);
            static Vector3 Each(FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf t, float against) =>
                Vector3.Clamp(Vector3.Abs(ToVector(t.Scale)) / against, new(0.5f), new(3f));
            (lGrow, rGrow) = (Each(lm, against), Each(rm, against));
        }
        if(MeasuredAsk(actor)?.Rests?.Breasts is { } own) {
            // (the middle goes with its bone, each way as much as the bone's grown that way - the bone's rarely grown evenly; the
            // ball's skin goes about half with the chest, so it grows half as much. Read in the game on a body grown 1.13 / 1.56 /
            // 1.54: the middle 6 mm off so, 29 with the mean; the ball 1.17 times as big across)
            size = own.Size * (1f + grow) * 0.5f;
            left = lAt + Vector3.Transform(own.Left * lGrow, lTurn);
            right = rAt + Vector3.Transform(own.Right * rGrow, rTurn);
            return float.IsFinite(left.X + left.Y + left.Z + right.X + right.Y + right.Z);
        }
        size = TitsBreastLength * grow;
        left = lAt + Vector3.Transform(TitsFrontL, lTurn) * (size * 0.5f);
        right = rAt + Vector3.Transform(TitsFrontR, rTurn) * (size * 0.5f);
        return float.IsFinite(left.X + left.Y + left.Z + right.X + right.Y + right.Z);
    }

    /// <summary>The cleavage's bottom (model): between the two breasts' middles, down the breastbone's way by half a
    /// breast - where the shaft comes in under them; and that way, up the cleavage (model).</summary>
    private unsafe bool TitsCleavage(nint actor, Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Quaternion chestTurn, out Vector3 at, out Vector3 way) {
        at = default;
        way = SafeNormal(Vector3.Transform(TitsData.SpotWay, chestTurn), Vector3.UnitY);
        if(!TitsBreasts(actor, body, pose, out var left, out var right, out var size)) return false;
        at = (left + right) * 0.5f - way * (size * 0.45f);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>One arm bent (shoulder and elbow, bending the way it already bends) so its wrist moves by <paramref name="by"/> (model).</summary>
    private unsafe void TitsHandBy(Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, string side, Vector3 by) {
        int upper = BoneIndex(body, pose, $"j_ude_a_{side}"), fore = BoneIndex(body, pose, $"j_ude_b_{side}"), hand = BoneIndex(body, pose, $"j_te_{side}");
        if(upper < 0 || fore < 0 || hand < 0) return;
        if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return;
        float a = Vector3.Distance(shoulder, elbow), b = Vector3.Distance(elbow, wrist);
        var toTarget = wrist + by - shoulder;
        if(toTarget.LengthSquared() < 1e-8f || a < 1e-4f || b < 1e-4f) return;
        var d = Math.Clamp(toTarget.Length(), MathF.Abs(a - b) + 0.001f, (a + b) * 0.999f);
        var dir = Vector3.Normalize(toTarget);
        var bendWay = (elbow - shoulder) - dir * Vector3.Dot(elbow - shoulder, dir);
        if(bendWay.LengthSquared() < 1e-8f) return;
        bendWay = Vector3.Normalize(bendWay);
        var cos = Math.Clamp((a * a + d * d - b * b) / (2 * a * d), -1f, 1f);
        var elbowWanted = shoulder + a * (dir * cos + bendWay * MathF.Sqrt(1 - cos * cos));
        RotateSubtree(body, pose, upper, shoulder, FromTo(elbow - shoulder, elbowWanted - shoulder), titsTouched);
        if(!Read(pose, fore, out elbow, out _) || !Read(pose, hand, out wrist, out _)) return;
        RotateSubtree(body, pose, fore, elbow, FromTo(wrist - elbow, shoulder + dir * d - elbow), titsTouched);
    }

    /// <summary>A slight bob of the torso with each stroke: the lower and upper back tipped forward and back about the
    /// body's left-right line - the neck and head going with it, as part of the body.</summary>
    private readonly Dictionary<int, hkQsTransformf> titsBefore = new();

    /// <summary>How far one's breasts go, how much their torso bobs (of what's usual): yours as set, a pair's as they
    /// sent it (none sent: as usual), anyone else's as you have it.</summary>
    private (float Move, float Bob, float Depth, bool Mirror) TitsSetOf(nint actor) {
        static float In(float v, float most, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, 0f, most) : otherwise;
        // (posed in GPose with settings of its own: those)
        if(!MineFor(actor) && StyleFor(actor) is { } remote) return remote.Tits ?? (0.5f, 0.25f, 0f, false);
        return (In(config.TitsMove, 2f, 0.5f), In(config.TitsBob, 3f, 0.25f), float.IsFinite(config.TitsDepth) ? Math.Clamp(config.TitsDepth, -0.1f, 0.04f) : 0f, config.TitsMirror);
    }

    private unsafe string TitsTorsoBob(nint actor, float w, float strokeNow) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return "no pose";
        var body = HandBody(actor);
        int a = BoneIndex(body, pose, "j_sebo_a"), b = BoneIndex(body, pose, "j_sebo_b");
        if(!Read(pose, a, out var aAt, out _)) return "no j_sebo_a";
        titsTouched.Clear();
        // (as the bones are before the bob: the face and hair hang off the head as skeletons of their own, and are moved
        // after it by how far the head went)
        titsBefore.Clear();
        var bones = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        for(var i = 0; i < bones && i < 4096; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) titsBefore[i] = *bone;
        }
        // (the body's left-right line: model X, as the lower back has it turned)
        if(!Read(pose, BoneIndex(body, pose, "j_sako_l"), out var shoulderL, out _) || !Read(pose, BoneIndex(body, pose, "j_sako_r"), out var shoulderR, out _)) return "no shoulders";
        var across = SafeNormal(shoulderL - shoulderR, Vector3.UnitX);
        // (with the breasts: tipped forward as they're pushed down the shaft, back as they come up - the head nodding along)
        var s = strokeNow * w * TitsSetOf(actor).Bob * MathF.PI / 180f;
        RotateSubtree(body, pose, a, aAt, Quaternion.CreateFromAxisAngle(across, s * TitsTorsoLow), titsTouched);
        if(Read(pose, b, out var bAt, out _)) RotateSubtree(body, pose, b, bAt, Quaternion.CreateFromAxisAngle(across, s * TitsTorsoHigh), titsTouched);
        var neck = BoneIndex(body, pose, "j_kubi");
        if(Read(pose, neck, out var neckAt, out _)) RotateSubtree(body, pose, neck, neckAt, Quaternion.CreateFromAxisAngle(across, s * TitsNod), titsTouched);
        MoveHungSkeletons(actor, pose, titsBefore);
        return FormattableString.Invariant($"{s * 180f / MathF.PI:0.00}x(low {TitsTorsoLow}, high {TitsTorsoHigh}, nod {TitsNod}) deg, axis {across.X:0.00}/{across.Y:0.00}/{across.Z:0.00}");
    }

    // ---------------------------------------------------------------- the head kept

    private unsafe bool TitsHeadRead(nint actor, out Quaternion neck, out Quaternion head) {
        neck = head = Quaternion.Identity;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
        var body = HandBody(actor);
        int c = BoneIndex(body, pose, "j_sebo_c"), n = BoneIndex(body, pose, "j_kubi"), h = BoneIndex(body, pose, "j_kao");
        if(!Read(pose, c, out _, out var ct) || !Read(pose, n, out _, out var nt) || !Read(pose, h, out _, out var ht)) return false;
        neck = Quaternion.Normalize(Quaternion.Inverse(ct) * nt);
        head = Quaternion.Normalize(Quaternion.Inverse(nt) * ht);
        return float.IsFinite(neck.W) && float.IsFinite(head.W);
    }

    private unsafe void TitsHeadPut(nint actor, Quaternion neck, Quaternion head, float w) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(actor);
        int c = BoneIndex(body, pose, "j_sebo_c"), n = BoneIndex(body, pose, "j_kubi"), h = BoneIndex(body, pose, "j_kao");
        titsTouched.Clear();
        if(!Read(pose, c, out _, out var ct) || !Read(pose, n, out var nAt, out var nt)) return;
        RotateSubtree(body, pose, n, nAt, Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(ct * neck * Quaternion.Inverse(nt)), w), titsTouched);
        if(!Read(pose, n, out _, out nt) || !Read(pose, h, out var hAt, out var ht)) return;
        RotateSubtree(body, pose, h, hAt, Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(nt * head * Quaternion.Inverse(ht)), w), titsTouched);
    }

    // ---------------------------------------------------------------- your hands on your own breasts (UI)

    /// <summary>(Every frame, UI) your breasts on a shaft: each hand takes hold of its breast (the grab system - as a
    /// grab by the mouse, sent to your pairs), and pulls it up and down the shaft with the stroke, pressed in toward
    /// the other. Over: let go.</summary>
    private void UpdateTitsHands() {
        var me = SelfActor()?.Address ?? 0;
        TitsHandsFor(me, hands, true);
        // (your copy, a GPose actor - no game of their own to grab for them: theirs kept with the other actors' grabs, and
        // posed with those. A pair's: their own game grabs, as synced)
        titsOthers.Clear();
        foreach(var (_, on, which, _) in dpsNow) if(which == DpsTits && on != me && on != 0 && RemoteFor(on) == null && ObjectAlive(on)) titsOthers.Add(on);
        foreach(var on in titsOthers) {
            if(!gposeHands.TryGetValue(on, out var set)) gposeHands[on] = set = new HandHold?[2];
            TitsHandsFor(on, set, false);
        }
        // (over for one: let go)
        try {
            foreach(var (who, set) in gposeHands)
                if(!titsOthers.Contains(who))
                    foreach(var hold in set) if(hold is { Titjob: true, Releasing: false }) { hold.Releasing = true; LetPartGo(hold); }
        } catch(InvalidOperationException) { }   // (changed under us this frame: next frame)
    }

    private readonly HashSet<nint> titsOthers = new();

    // ---------------------------------------------------------------- the shaft's owner coming

    private const double TitsBuildFor = 1.6;   // (s: the Cum button to the first shot - the breasts quicker and quicker)
    private readonly List<(double At, Action Fire)> titsComeDue = new();
    private bool titsComeFiring;

    /// <summary>Whether this one's coming now (yours; anyone else's as shown here) - a little past the last shot.</summary>
    private bool TitsComingFor(nint from, double now) {
        if(from == (SelfActor()?.Address ?? 0)) return now - climaxAt < ClimaxLength + 0.5;
        foreach(var o in otherClimaxes) if(o.Actor == from && now - o.At < ClimaxLength + 0.5) return true;
        return false;
    }

    /// <summary>(The Cum button, UI) this one's between someone's breasts: not yet - the breasts go quicker first, then it
    /// comes (<paramref name="fire"/> called then). False: not between any - now, as ever.</summary>
    private bool TitsComeLater(nint from, Action fire) {
        if(titsComeFiring || from == 0) return false;
        var now = clock.Elapsed.TotalSeconds;
        var any = false;
        foreach(var run in titsRuns.Values)
            if(run.From == from && run.Weight > 0.5f) { any = true; if(run.BuildUntil < now) run.BuildUntil = now + TitsBuildFor; }
        if(!any) return false;
        if(!titsComeDue.Exists(d => d.At > now)) titsComeDue.Add((now + TitsBuildFor, fire));
        return true;
    }

    /// <summary>(Every frame, UI) the ones waiting on the breasts: their time's come.</summary>
    private void UpdateTitsCome() {
        if(titsComeDue.Count == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        for(var i = titsComeDue.Count - 1; i >= 0; i--) {
            if(now < titsComeDue[i].At) continue;
            var fire = titsComeDue[i].Fire;
            titsComeDue.RemoveAt(i);
            titsComeFiring = true;
            try { fire(); } finally { titsComeFiring = false; }
        }
    }

    /// <summary>Whether this one's hands are on their breasts by the grab system (yours, your copy's, a GPose actor's) -
    /// not posed by hand.</summary>
    private bool TitsGrabbed(nint actor) {
        if(actor == (SelfActor()?.Address ?? 0)) return true;
        return gposeHands.TryGetValue(actor, out var set) && (set[0] is { Titjob: true } || set[1] is { Titjob: true });
    }

    private void TitsHandsFor(nint me, HandHold?[] hands, bool mine) {
        TitsRun? run = null;
        var on = me != 0 && config.Enabled && (!mine || (config.UseHands && !SelfLalafell)) && dpsNow.Any(d => d.Which == DpsTits && d.On == me) &&
            titsRuns.TryGetValue(me, out run) && run.Weight > 0.05f;
        for(var side = 0; side < 2; side++) {
            var hold = hands[side];
            if(!on || run == null) {
                if(hold is { Titjob: true, Releasing: false }) { hold.Releasing = true; LetPartGo(hold); }
                continue;
            }
            var zone = TitsZone(side);
            if(zone < 0 || !TargetFor(me, zone, out var t)) continue;
            // (a hand busy with something else of yours: left to it)
            if(hold is { Releasing: false, Titjob: false }) continue;
            if(hold is not { Titjob: true, Releasing: false }) {
                // (the skin point it lands on: the outside of that breast, at its middle - none yet: next frame)
                if(!TitsSideVertex(me, side, out var cloud, out var vertex)) continue;
                // (from the side: the palm on the outside of the breast, facing in toward the other one - a little to the front)
                var front = Vector3.Normalize(Vector3.Transform(t.Outward, t.RootRotation));
                var at = t.Centre;
                var outward = front;
                if(TitsSideWorld(me, side, out var sideAt, out var sideWay)) { at = sideAt; outward = SafeNormal(sideWay * 0.9f + front * 0.3f, front); }
                hands[side] = hold = new HandHold {
                    Side = side, Actor = me, Zone = zone, SurfaceWorld = at, Titjob = true, OwnBody = true,
                    OutwardWorld = outward, HasTarget = true,
                    UpWorld = Vector3.Normalize(Vector3.Transform(t.BodyUp, t.RootRotation)),
                    Weight = hold?.Weight ?? 0, Size = t.Size,
                };
                hold.ClickedVertex = vertex;
                hold.ClickedCloud = cloud;
                StartGrip(hold, at);
            }
            // the pull: up and down the cleavage's way with the stroke (a beat ahead of the body), pressed in to the middle
            if(!DpsHoleWorld(me, DpsTits, DpsTitsSpot, out _, out var way)) continue;
            // (mirrored: the right one the other way - up as the left goes down; held at the end, both together still)
            var strokeNow = side == 1 && TitsSetOf(me).Mirror ? 2f * run.Hold - run.Stroke : run.Stroke;
            var stroke = way * (run.Reach * -strokeNow);
            var spring = SpringFor(BodyFor(me), zone);
            spring.Held = true;
            // (the grab gives a breast only so much of a pull - about 0.43 of what's asked: asked for more, so it really goes)
            var local = ToModel(stroke, t) * 2.3f;
            local.X += (side == 0 ? -1f : 1f) * (0.012f + 0.014f * run.Hold);   // (model X: the body's left - each pressed in toward the other)
            var (offset, turn) = GrabRules.GrabTargets(spring.Zone, local, t.Outward, t.SpinAxis, t.Size, Strength * MathF.Max(config.PullLimit, 3f), t.Lever);
            spring.OffsetTarget = offset;
            spring.TurnTarget = turn;
            spring.BulgeTarget = -spring.Zone.Squeeze * Strength * config.GrabSqueeze * (1f + 0.6f * run.Hold);
            if(LoggingOn && side == 0 && mine) titsPullLogged = FormattableString.Invariant($"asked {local.X * 100:0.0}/{local.Y * 100:0.0}/{local.Z * 100:0.0}cm got {offset.X * 100:0.0}/{offset.Y * 100:0.0}/{offset.Z * 100:0.0}cm");
        }
    }

    /// <summary>The breast zone each hand takes: the left hand the left one.</summary>
    private static int TitsZone(int side) {
        for(var i = 0; i < ZoneDef.All.Length; i++)
            if(ZoneDef.All[i].Kind == ZoneKind.Breasts && SideOf(i) == side) return i;
        return -1;
    }

    /// <summary>The outside of a breast (world): its middle, out away from the other one by most of its size - and that way out.</summary>
    private unsafe bool TitsSideWorld(nint actor, int side, out Vector3 at, out Vector3 way) {
        at = way = default;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        if(!TitsBreasts(actor, HandBody(actor), pose, out var left, out var right, out var size)) return false;
        var centre = side == 0 ? left : right;
        var outModel = SafeNormal(centre - (side == 0 ? right : left), side == 0 ? Vector3.UnitX : -Vector3.UnitX);
        var model = centre + outModel * (size * 0.45f);
        at = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        way = SafeNormal(Vector3.Transform(outModel, rootTurn), Vector3.UnitX);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    // ---------------------------------------------------------------- the cleavage, from the skin (UI)

    // (each one's: from the middle of the two breast bones, in the chest's own axes (model units) - where the shaft
    // comes in at the cleavage's bottom, between the breasts as they're drawn; found again a few times a second)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, Vector3> titsCleavage = new();
    private readonly Dictionary<nint, double> titsCleavageWhen = new();
    private readonly Dictionary<nint, int> titsCleavageRead = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Actor, int Side), Vector3> titsSides = new();   // (each breast's outside on the skin: from its bone, chest axes)
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> titsSkin = new();
    private readonly List<float> titsFwd = new(), titsUp = new();
    private readonly List<SkinVertex> titsSkinVerts = new();

    private unsafe void UpdateTitsCleavage() {
        var now = clock.Elapsed.TotalSeconds;
        foreach(var (_, on, which, _) in dpsNow) {
            if(which != DpsTits || on == 0) continue;
            if(titsCleavageWhen.TryGetValue(on, out var last) && now - last < 0.1) continue;
            if(titsCleavageWhen.Count > 32) titsCleavageWhen.Clear();
            titsCleavageWhen[on] = now;
            RequestSkin(on);
            if(!skins.TryGetValue(on, out var cloud) || !cloud.Done || !SkinNow(on, cloud, titsSkin, ZoneKind.Breasts) || titsSkin.Count < 20) continue;
            var pose = Pose(on, out _);
            if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) continue;
            var body = HandBody(on);
            if(!Read(pose, BoneIndex(body, pose, "j_mune_l"), out var l, out _) || !Read(pose, BoneIndex(body, pose, "j_mune_r"), out var r, out _) ||
               !Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chestAt, out var chestTurn)) continue;
            var middle = (l + r) * 0.5f;
            var across = SafeNormal(l - r, Vector3.UnitX);
            var way = SafeNormal(Vector3.Transform(TitsData.SpotWay, chestTurn), Vector3.UnitY);
            way = SafeNormal(way - across * Vector3.Dot(way, across), way);
            var ahead = SafeNormal(Vector3.Cross(across, way), Vector3.UnitZ);
            if(Vector3.Dot(ahead, Vector3.UnitZ) < 0f) ahead = -ahead;
            // (each breast's outside, on the skin as it's drawn - where a posed hand goes (a copy's, a GPose actor's): from
            // its own bone, in the chest's axes - so it goes with the breast as it's moved)
            for(var side = 0; side < 2; side++) {
                var mine = side == 0 ? l : r;
                var outward = side == 0 ? across : -across;
                var sum = Vector3.Zero;
                var count = 0;
                foreach(var p in titsSkin) if(Vector3.Dot(p.Model - middle, outward) > 0.02f) { sum += p.Model; count++; }
                if(count < 10) continue;
                var centre = sum / count;
                var best = float.MinValue;
                var bestAt = centre;
                foreach(var p in titsSkin) {
                    var d = p.Model - centre;
                    if(MathF.Abs(Vector3.Dot(d, way)) > 0.03f) continue;
                    var score = Vector3.Dot(d, outward) + 0.35f * Vector3.Dot(d, ahead);
                    if(score > best) { best = score; bestAt = p.Model; }
                }
                var sideLocal = Vector3.Transform(bestAt - mine, Quaternion.Inverse(chestTurn));
                if(!float.IsFinite(sideLocal.X + sideLocal.Y + sideLocal.Z)) continue;
                titsSides[(on, side)] = titsSides.TryGetValue((on, side), out var had) ? Vector3.Lerp(had, sideLocal, 0.15f) : sideLocal;
            }
            // (the skin near the middle line between them: its front and back at the breasts' height - the shaft between,
            // halfway; and how far down that goes - the cleavage's bottom. Taken a little in from the extremes, so a stray
            // point doesn't move it - and eased toward each new reading, so it doesn't jump)
            titsFwd.Clear();
            titsUp.Clear();
            foreach(var p in titsSkin) {
                var d = p.Model - middle;
                if(MathF.Abs(Vector3.Dot(d, across)) > 0.018f) continue;
                var up = Vector3.Dot(d, way);
                var fwd = Vector3.Dot(d, ahead);
                if(fwd < 0.01f) continue;   // (behind the breast bones: the chest itself)
                titsUp.Add(up);
                if(MathF.Abs(up) <= 0.04f) titsFwd.Add(fwd);
            }
            if(titsFwd.Count < 6 || titsUp.Count < 6) continue;
            titsFwd.Sort();
            titsUp.Sort();
            float front = titsFwd[(int)(titsFwd.Count * 0.8f)], back = titsFwd[(int)(titsFwd.Count * 0.2f)];
            var depth = (front + back) * 0.5f;
            var bottom = MathF.Max(MathF.Min(titsUp[(int)(titsUp.Count * 0.1f)], 0f), -0.15f) + 0.01f;
            var model = ahead * depth + way * bottom;
            // (kept from the chest bone - the breasts' own bones go up and down with the hands, and the shaft's place isn't
            // to go with them; and averaged over the strokes: the skin read rises and falls with each, the place stays)
            var local = Vector3.Transform(middle + model - chestAt, Quaternion.Inverse(chestTurn));
            if(!float.IsFinite(local.X + local.Y + local.Z)) continue;
            var read = titsCleavageRead.TryGetValue(on, out var n) ? n + 1 : 1;
            if(titsCleavageRead.Count > 32) titsCleavageRead.Clear();
            titsCleavageRead[on] = read;
            titsCleavage[on] = titsCleavage.TryGetValue(on, out var was) && read > 1 ? Vector3.Lerp(was, local, MathF.Max(1f / read, 0.03f)) : local;
            var found = titsFwd.Count;
            if(LoggingOn) Log.Warning(FormattableString.Invariant($"[tits] cleavage: {found} skin points round the middle, between {back * 100:0.0} and {front * 100:0.0} cm in front, bottom {bottom * 100:0.0} cm down"));
        }
        if(titsCleavage.Count > 0) foreach(var key in titsCleavage.Keys) if(!dpsNow.Any(d => d.Which == DpsTits && d.On == key)) { titsCleavage.TryRemove(key, out _); titsCleavageRead.Remove(key); titsSides.TryRemove((key, 0), out _); titsSides.TryRemove((key, 1), out _); }
    }

    /// <summary>The skin point on the outside of a breast at its middle (a little to the front): where that hand grabs it.</summary>
    private unsafe bool TitsSideVertex(nint actor, int side, out SkinCloud? cloud, out int vertex) {
        vertex = -1;
        RequestSkin(actor);
        if(!skins.TryGetValue(actor, out cloud) || !cloud.Done || !SkinNow(actor, cloud, titsSkin, ZoneKind.Breasts, which: titsSkinVerts) || titsSkin.Count != titsSkinVerts.Count) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
        var body = HandBody(actor);
        if(!Read(pose, BoneIndex(body, pose, "j_mune_l"), out var l, out _) || !Read(pose, BoneIndex(body, pose, "j_mune_r"), out var r, out _)) return false;
        var mine = side == 0 ? l : r;
        var outward = SafeNormal(mine - (side == 0 ? r : l), side == 0 ? Vector3.UnitX : -Vector3.UnitX);
        // (its middle: the average of its own skin - the points on its side of the middle line)
        var middle = (l + r) * 0.5f;
        var sum = Vector3.Zero;
        var count = 0;
        foreach(var p in titsSkin) if(Vector3.Dot(p.Model - middle, outward) > 0.02f) { sum += p.Model; count++; }
        if(count < 10) return false;
        var centre = sum / count;
        var best = float.MinValue;
        for(var i = 0; i < titsSkin.Count; i++) {
            var d = titsSkin[i].Model - centre;
            if(MathF.Abs(d.Y) > 0.03f) continue;
            var score = Vector3.Dot(d, outward) + 0.35f * d.Z;
            if(score > best) { best = score; vertex = cloud.Vertices.IndexOf(titsSkinVerts[i]); }
        }
        return vertex >= 0;
    }
}
