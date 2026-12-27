using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// A titjob (DPS spot 5): the shaft between the breasts. The one whose breasts they are stays as their animation (and
// their crouch) has them - no lean - with only a slight bob of the torso, the head going with it. Their hands grab the
// breasts from the sides (the grab system) and work them up and down the shaft, pressed together; the shaft bends into
// the cleavage - found from the breasts' skin as it's drawn - and runs up between them (Dps.cs). A second one on the
// same shaft: from the other side, the shaft bent into the first one's.
internal sealed class Tits(Settings config, Scene scene, BreastShape shape, DpsBender dpsBender, HoleSpots holeSpots, DpsSpeeds dpsSpeeds,
    Crouching crouching, Leaning leaning, Kissing kissing, Oral oral, HandPoser handPoser, Holds holds, HandGrips grips, Springs springs, OwnToys ownToys,
    Func<nint, RemotePlayer?> RemoteFor, Func<nint, double, bool> TitsComingFor) {
    // (bobs a minute at 100% DPS speed; how far up the shaft the cleavage's bottom goes - from, to, of its length;
    // s to ease in and out, knelt: longer; the breasts' own push with each stroke, degrees)
    private const float TitsBobPerMinute = 40f, TitsFrom = 0.12f, TitsTo = 0.55f, TitsEase = 0.5f, TitsKneelEase = 1.0f;
    // (of each stroke: how much the body rocks with it - the rest is the breasts pushed up and down it by the hands;
    // how far the breasts go either way at most, m at size 1)
    private const float TitsBodyShare = 0f, TitsBreastMost = 0.045f;
    // (the torso's own bob with each stroke: the lower and upper back tipped this far, degrees - the head kept looking where it was)
    private const float TitsTorsoLow = 4f, TitsTorsoHigh = 5f, TitsNod = 4f;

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
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, TitsRun> titsRuns = ByAddress.Shared<TitsRun>();   // (render's - the UI reads it: UpdateTitsHands)
    private readonly List<nint> titsOrder = new(16), titsGroup = new(2);
    private readonly HashSet<int> titsTouched = new();

    internal bool TitsRunning(nint on) => titsRuns.ContainsKey(on);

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
    internal void UpdateTitsCrouch() {
        var me = SelfActor()?.Address ?? 0;
        nint from = 0;
        if(me != 0 && config.Enabled && !Client.IsGPosing && !SelfLalafell)
            foreach(var d in scene.Dps) if(d.Which == DpsTits && d.On == me && d.From != me) { from = d.From; break; }
        if(from == 0) {
            // (over: up again - if it was this that took you down)
            if(titsCrouchFrom != 0 && titsCrouchSet) crouching.Stand();
            titsCrouchFrom = 0;
            titsCrouchSet = false;
            return;
        }
        var now = clock.Elapsed.TotalSeconds;
        if(titsCrouchFrom != from) { titsCrouchFrom = from; titsCrouchSet = false; titsCrouchDone = false; titsCrouchSince = now; }
        if(titsCrouchDone) return;
        // (off; down already - by hand, sat: as you are; the shaft not measured within a few seconds: left)
        if(!config.TitsCrouch || crouching.Yours > 0.001f || Seated(me) || now - titsCrouchSince > 4) { titsCrouchDone = true; return; }
        if(TitsCrouchLevel(from, me) is not { } level) return;
        titsCrouchDone = true;
        if(level > 0.02f) {
            crouching.Set(me, Math.Clamp(level, 0f, 1f));
            titsCrouchSet = true;
            Log.Event("tits", $"crouched to the shaft: level {level:0.00}");
        }
    }

    /// <summary>The starting level (0 to 1) for the drop to the middle of the stroke, measured in world metres.
    /// Null until measured. After that the crouch key and wheel take over.</summary>
    private unsafe float? TitsCrouchLevel(nint from, nint on) {
        if(!dpsBender.Metres(from, out var length) || !(length > 0.01f) || !float.IsFinite(length)) return null;
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(from, out var rootAt, out var rootTurn, out var rootScale)) return null;
        if(!DpsChain(from, out var chain) || chain.Length == 0 || !PeekModel(pose, chain[0], out var bone)) return null;
        var baseAt = rootAt + Vector3.Transform(ToVector(dpsBender.StartOf(HandBody(from), chain[0], bone).Translation) * rootScale, rootTurn);
        if(!holeSpots.World(on, DpsTits, DpsTitsSpot, out var spot, out var way, out _, out _)) return null;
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
        var size = unit * myScale.Y;
        // Without a measured thigh only the squat is known.
        var thigh = Read(mine, BoneIndex(body, mine, "j_asi_a_l"), out var hip, out _) &&
            Read(mine, BoneIndex(body, mine, "j_asi_b_l"), out var knee, out _) ? Vector3.Distance(hip, knee) * myScale.Y : 0f;
        return BodyReach.LevelForDrop(down, size, hip.Y * myScale.Y, thigh, KissKneeUp * size,
            sitMost: Crouching.KneelSitMost * MathF.PI / 180f, squatDrop: 0.28f, squatEnd: 0.4f, kneelStart: 0.41f);
    }

    /// <summary>(Render, with the kisses' leans - before the shafts are bent: they bend to where the cleavage's gone.)</summary>
    internal void ApplyTits() {
        shape.BeginBends();
        var list = scene.Dps;
        if(titsOrder.Count == 0 && !list.Into(DpsTits)) return;
        var dt = Math.Clamp(lastDt, 0f, 0.1f);
        var joined = false;
        foreach(var (from, on, which, _) in list) {
            if(which != DpsTits || from == 0 || on == 0 || from == on) continue;
            if(!titsRuns.TryGetValue(on, out var run)) {
                ByAddress.MakeRoom(titsRuns, 16, on);
                titsRuns[on] = run = new TitsRun();
                joined = true;
            }
            run.From = from;
            run.Frame = renderFrame;
        }
        // Keep the draw order through the fade without copying the shared map's keys every frame.
        if(joined) {
            titsOrder.Clear();
            foreach(var (on, _) in titsRuns) titsOrder.Add(on);
        }
        for(var i = 0; i < titsOrder.Count; i++) {
            var on = titsOrder[i];
            if(!titsRuns.TryGetValue(on, out var run)) { titsOrder.RemoveAt(i--); continue; }
            var going = run.Frame == renderFrame;
            if(!ObjectAlive(on) || !ObjectAlive(run.From)) { titsRuns.TryRemove(on, out _); continue; }
            var ease = run.Kneel ? TitsKneelEase : TitsEase;
            // (a kiss or a mouth's bob has the body meanwhile; a Lalafell: none of it)
            if(kissing.InPose(on) || oral.PosedOn(on) || DrawnLalafell(on) || DrawnLalafell(run.From)) {
                run.Weight = MathF.Max(0f, run.Weight - dt / ease);
                if(!going) titsRuns.TryRemove(on, out _);
                continue;
            }
            try {
                titsGroup.Clear();
                titsGroup.Add(run.From);
                titsGroup.Add(on);
                var speed = dpsSpeeds.Now(titsGroup, config);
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
                if(want && run.Weight > 0.5f) ownToys.ToyStrokeNote(run.From, on, DpsTits, (1f + run.Stroke) * run.Reach);   // (your toy: the breasts down at the base, all the way in)
                var w = SmoothStep(run.Weight);
                // (no lean, no kneeling: the body and head stay as the animation (and your crouch) have them - only a
                // slight bob of the torso, the head kept looking where it does)
                var log = LoggingOn && (DateTime.UtcNow - titsTickLogged).TotalSeconds >= 0.25;
                var bobbed = TitsTorsoBob(on, w, run.Stroke, log);
                if(log) {
                    titsTickLogged = DateTime.UtcNow;
                    var shaft = dpsBender.Metres(run.From, out var len) ? len : -1f;
                    var spotOk = holeSpots.World(on, DpsTits, DpsTitsSpot, out var spotW, out var wayW, out _, out var insideW);
                    var skin = shape.TitsFromSkin(on, out var cl) ? $"{cl.X * 100:0.0}/{cl.Y * 100:0.0}/{cl.Z * 100:0.0}" : "none (bones)";
                    Log.Trace("tits", $"tick on={on:X} w={w:0.00} phase={run.Phase:0.00} reach={run.Reach * 100:0.0}cm shaft={shaft * 100:0.0}cm torso={bobbed} spot={(spotOk ? $"{spotW.X:0.000}/{spotW.Y:0.000}/{spotW.Z:0.000}" : "none")} way={wayW.X:0.00}/{wayW.Y:0.00}/{wayW.Z:0.00} inside={insideW.X:0.000}/{insideW.Y:0.000}/{insideW.Z:0.000} cleavage(chest axes,cm)={skin} pulled={(titsPullLogged ?? "-")}");
                }
                // (the hands and breasts: your own - your hands grab them (the grab system, synced to your pairs: UpdateTitsHands);
                // a pair's - their game grabs, as synced; anyone else's (your copy, GPose) - posed here)
                var me = SelfActor()?.Address ?? 0;
                if(on != me && RemoteFor(on) == null && !TitsGrabbed(on)) TitsArms(on, w, run.Stroke, run.Reach);
            } catch(Exception ex) { Log.Warning($"[tits] {ex}"); }
        }
    }

    private void TitsLog(string why) {
        if(!LoggingOn || (DateTime.UtcNow - titsLogged).TotalSeconds < 1) return;
        titsLogged = DateTime.UtcNow;
        Log.Trace("tits", $"not leant: {new OurText(why)}");
    }

    /// <summary>Where the lips go for the cleavage to be at the middle of the stroke on the shaft (along the line from the
    /// shaft's base to the cleavage); <paramref name="stroke"/>: how far off that middle the stroke has it now;
    /// <paramref name="facing"/>: up that line - the face looks down it, at the shaft.</summary>
    private unsafe bool TitsGoal(nint from, nint on, TitsRun run, bool fresh, out Vector3 goal, out bool inReach, out Vector3 legsAt, out Vector3 stroke, out Vector3 facing) {
        goal = legsAt = stroke = facing = default;
        inReach = false;
        if(!dpsBender.Metres(from, out var length) || !(length > 0.01f) || !float.IsFinite(length)) { titsMiss = "the shaft not measured yet"; return false; }
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(from, out var rootAt, out var rootTurn, out var rootScale)) { titsMiss = "the shaft's owner not posed"; return false; }
        if(!DpsChain(from, out var chain) || chain.Length == 0 || !PeekModel(pose, chain[0], out var bone)) { titsMiss = "no shaft base"; return false; }
        var model = ToVector(dpsBender.StartOf(HandBody(from), chain[0], bone).Translation);
        var baseAt = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        if(!holeSpots.World(on, DpsTits, DpsTitsSpot, out var spot, out var way, out _, out _)) { titsMiss = "no cleavage"; return false; }
        if(!leaning.Mouth(on, out var lips)) { titsMiss = "no lips"; return false; }
        if(!Root(on, out var themAt, out _, out var themScale)) { titsMiss = "not posed"; return false; }
        var toSpot = spot - baseAt;
        var far = toSpot.Length();
        if(!float.IsFinite(far)) { titsMiss = "not finite"; return false; }
        // (stood up, the chest well above it and a way off: down on the knees to it, the whole time - as a bob kneels)
        var free = crouching.Level(on) <= 0.001f && !Seated(on);
        if(fresh) run.Kneel = free && far > 1.2f * length && spot.Y - baseAt.Y > 0.2f * themScale.Y;
        Vector3 along;
        if(run.Kneel) {
            var toThem = themAt - baseAt;
            toThem.Y = 0f;
            var off = toThem.Length();
            inReach = free && off <= Oral.KneelReach * themScale.Y;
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
        run.Reach = MathF.Min(length * 0.5f * (TitsTo - TitsFrom) * (1f - TitsBodyShare), TitsBreastMost * themScale.Y) * shape.TitsSetOf(on).Move;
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
        for(var side = 0; side < 2; side++) {
            var i = BoneIndex(body, pose, side == 0 ? "j_mune_l" : "j_mune_r");
            if(i >= 0) MoveSubtree(body, pose, i, shift, titsTouched);
        }
        // the hands: each palm on the outside of its breast as it is now, pressing it in toward the other
        if(!shape.TitsBreasts(actor, body, pose, out var left, out var right, out var size)) return;
        var middle = (left + right) * 0.5f;
        for(var side = 0; side < 2; side++) {
            var centre = side == 0 ? left : right;
            var outward = SafeNormal(centre - middle, side == 0 ? Vector3.UnitX : -Vector3.UnitX);
            var palmAt = centre + outward * (size * 0.55f);
            // (on the skin as it's drawn, where that's known: the breast's bone as it is now, and out to its side from there)
            if(shape.SideFromSkin(actor, side, out var onSkin) && Read(pose, BoneIndex(body, pose, side == 0 ? "j_mune_l" : "j_mune_r"), out var boneNow, out _)) {
                palmAt = boneNow + Vector3.Transform(onSkin, chestTurn);
                outward = SafeNormal(palmAt - middle, outward);
            }
            if(!handPoser.PalmNormal(body, pose, side, out _, out _, out var palmNow)) continue;
            var hand = BoneIndex(body, pose, side == 0 ? PinChains.HandL : PinChains.HandR);
            TitsHandBy(body, pose, side, hand, chestTurn, (palmAt - palmNow) * w);
            // Even a straight arm turns its palm. Keep the small turns that ReachPalm skips below .02 radians.
            if(!Read(pose, hand, out var wrist, out _) || !handPoser.PalmNormal(body, pose, side, out var palm, out _, out _)) continue;
            if(Vector3.Dot(palm, -outward) > 0.99999f) continue;
            var turn = TwoBone.Between(palm, -outward);
            RotateSubtree(body, pose, hand, wrist, Quaternion.Slerp(Quaternion.Identity, turn, 0.8f * w), titsTouched);
        }
    }

    /// <summary>Move the wrist by the palm's offset in model metres. Each frame the posed elbow gives the bend direction.</summary>
    private unsafe void TitsHandBy(Body body, hkaPose* pose, int side, int hand, Quaternion chest, Vector3 by) {
        var upper = BoneIndex(body, pose, side == 0 ? "j_ude_a_l" : "j_ude_a_r");
        var fore = BoneIndex(body, pose, side == 0 ? "j_ude_b_l" : "j_ude_b_r");
        if(!Read(pose, upper, out var shoulder, out var upperTurn) || !Read(pose, fore, out var elbow, out var foreTurn) ||
           !Read(pose, hand, out var wrist, out var handTurn)) return;
        var pole = elbow - shoulder;
        var target = wrist + by;
        if(Vector3.Cross(pole, SafeNormal(target - shoulder, Vector3.Zero)).LengthSquared() < 1e-8f) return;
        var arm = new ArmTurns(chest, shoulder, upperTurn, elbow, foreTurn, wrist, handTurn);
        var goal = new PalmGoal(target, handTurn, default, pole, 0);
        Span<ReachMove> moves = stackalloc ReachMove[3];
        if(!ArmPlacer.ReachPalm(arm, goal, keepPlane: false, near: 0, far: float.PositiveInfinity, faceMost: 0,
            moves, out _, side: side == 0 ? MotionSide.Left : MotionSide.Right)) return;
        RotateSubtree(body, pose, upper, shoulder, moves[0].Rotation, titsTouched);
        if(Read(pose, fore, out var pivot, out _)) RotateSubtree(body, pose, fore, pivot, moves[1].Rotation, titsTouched);
    }

    /// <summary>A slight bob of the torso with each stroke: the lower and upper back tipped forward and back about the
    /// body's left-right line - the neck and head going with it, as part of the body.</summary>
    private readonly Dictionary<int, hkQsTransformf> titsBefore = new();

    private unsafe string TitsTorsoBob(nint actor, float w, float strokeNow, bool log) {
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
        var s = strokeNow * w * shape.TitsSetOf(actor).Bob * MathF.PI / 180f;
        RotateSubtree(body, pose, a, aAt, Quaternion.CreateFromAxisAngle(across, s * TitsTorsoLow), titsTouched);
        if(Read(pose, b, out var bAt, out _)) RotateSubtree(body, pose, b, bAt, Quaternion.CreateFromAxisAngle(across, s * TitsTorsoHigh), titsTouched);
        var neck = BoneIndex(body, pose, "j_kubi");
        if(Read(pose, neck, out var neckAt, out _)) RotateSubtree(body, pose, neck, neckAt, Quaternion.CreateFromAxisAngle(across, s * TitsNod), titsTouched);
        MoveHungSkeletons(actor, pose, titsBefore);
        if(!log) return "";
        return FormattableString.Invariant($"{s * 180f / MathF.PI:0.00}x(low {TitsTorsoLow}, high {TitsTorsoHigh}, nod {TitsNod}) deg, axis {across.X:0.00}/{across.Y:0.00}/{across.Z:0.00}");
    }

    // ---------------------------------------------------------------- the head kept

    // ---------------------------------------------------------------- your hands on your own breasts (UI)

    /// <summary>(Every frame, UI) your breasts on a shaft: each hand takes hold of its breast (the grab system - as a
    /// grab by the mouse, sent to your pairs), and pulls it up and down the shaft with the stroke, pressed in toward
    /// the other. Over: let go.</summary>
    internal void UpdateTitsHands() {
        shape.UpdateTitsCleavage();
        var me = SelfActor()?.Address ?? 0;
        TitsHandsFor(me, holds.ActingNow.Hands, true);
        // (your copy, a GPose actor - no game of their own to grab for them: theirs kept with the other actors' grabs, and
        // posed with those. A pair's: their own game grabs, as synced)
        titsOthers.Clear();
        foreach(var (_, on, which, _) in scene.Dps) if(which == DpsTits && on != me && on != 0 && RemoteFor(on) == null && ObjectAlive(on)) titsOthers.Add(on);
        foreach(var on in titsOthers) {
            var set = holds.KeepFor(on);
            TitsHandsFor(on, set, false);
        }
        // (over for one: let go)
        try {
            foreach(var (who, set) in holds.Others)
                if(!titsOthers.Contains(who))
                    foreach(var hold in set) if(hold is { Titjob: true, Releasing: false }) hold.LetGo(HandRelease.GrabEnded);
        } catch(InvalidOperationException) { }   // (changed under us this frame: next frame)
        UpdateTitsCome();
    }

    private readonly HashSet<nint> titsOthers = new();

    // ---------------------------------------------------------------- the shaft's owner coming

    internal const double TitsBuildFor = 1.6;   // (s: the Cum button to the first shot - the breasts quicker and quicker)
    private readonly Dictionary<nint, (double At, Action Fire)> titsComeDue = ByAddress.Map<(double, Action)>();
    private bool titsComeFiring;

    /// <summary>(The Cum button, UI) this one's between someone's breasts: not yet - the breasts go quicker first, then it
    /// comes (<paramref name="fire"/> called then). False: not between any - now, as ever.</summary>
    internal bool TitsComeLater(nint from, Action fire) {
        if(titsComeFiring || from == 0) return false;
        var now = clock.Elapsed.TotalSeconds;
        var until = titsComeDue.TryGetValue(from, out var due) ? due.At : now + TitsBuildFor;
        var any = false;
        foreach(var run in titsRuns.Values)
            if(run.From == from && run.Weight > 0.5f) { any = true; if(run.BuildUntil < now) run.BuildUntil = until; }
        if(!any) return false;
        titsComeDue.TryAdd(from, (until, fire));
        return true;
    }

    /// <summary>(Every frame, UI) the ones waiting on the breasts: their time's come.</summary>
    private void UpdateTitsCome() {
        if(titsComeDue.Count == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        foreach(var (from, (at, fire)) in titsComeDue) {
            if(now < at) continue;
            titsComeDue.Remove(from);
            titsComeFiring = true;
            try { fire(); } finally { titsComeFiring = false; }
        }
    }

    /// <summary>Whether this one's hands are on their breasts by the grab system (yours, your copy's, a GPose actor's) -
    /// not posed by hand.</summary>
    private bool TitsGrabbed(nint actor) {
        if(actor == (SelfActor()?.Address ?? 0)) return true;
        return holds.Others.TryGetValue(actor, out var set) && (set[0] is { Titjob: true } || set[1] is { Titjob: true });
    }

    private void TitsHandsFor(nint me, Holds.Slots hands, bool mine) {
        TitsRun? run = null;
        var on = me != 0 && config.Enabled && (!mine || (config.UseHands && !SelfLalafell)) && scene.Dps.Takes(me, DpsTits) &&
            titsRuns.TryGetValue(me, out run) && run.Weight > 0.05f;
        for(var side = 0; side < 2; side++) {
            var hold = hands[side];
            if(!on || run == null) {
                if(hold is { Titjob: true, Releasing: false }) hold.LetGo(HandRelease.GrabEnded);
                continue;
            }
            var zone = BreastShape.GrabTitsZone(side);
            if(zone < 0 || !grips.TargetFor(me, zone, out var t)) continue;
            // (a hand busy with something else of yours: left to it)
            if(hold is { Releasing: false, Titjob: false }) continue;
            if(hold is not { Titjob: true, Releasing: false }) {
                // (the skin point it lands on: the outside of that breast, at its middle - none yet: next frame)
                if(!shape.TitsSideVertex(me, side, out var cloud, out var vertex)) continue;
                // (from the side: the palm on the outside of the breast, facing in toward the other one - a little to the front)
                var front = Vector3.Normalize(Vector3.Transform(t.Outward, t.RootRotation));
                var at = t.Centre;
                var outward = front;
                if(shape.TitsSideWorld(me, side, out var sideAt, out var sideWay)) { at = sideAt; outward = SafeNormal(sideWay * 0.9f + front * 0.3f, front); }
                hold = HandHold.ForTitjob(side, me, zone,
                    new(at, outward, Vector3.Normalize(Vector3.Transform(t.BodyUp, t.RootRotation)), t.Size), hold?.Weight ?? 0);
                hands.Take(side, hold);
                hold.Spot.ClickedVertex = vertex;
                hold.Spot.ClickedCloud = cloud;
                grips.StartGrip(hold, at);
            }
            // the pull: up and down the cleavage's way with the stroke (a beat ahead of the body), pressed in to the middle
            if(!holeSpots.World(me, DpsTits, DpsTitsSpot, out _, out var way)) continue;
            // (mirrored: the right one the other way - up as the left goes down; held at the end, both together still)
            var strokeNow = side == 1 && shape.TitsSetOf(me).Mirror ? 2f * run.Hold - run.Stroke : run.Stroke;
            var stroke = way * (run.Reach * -strokeNow);
            var spring = springs.Of(BodyFor(me), zone);
            // (the grab gives a breast only so much of a pull - about 0.43 of what's asked: asked for more, so it really goes)
            var local = GrabMath.ToModel(stroke, t) * 2.3f;
            local.X += (side == 0 ? -1f : 1f) * (0.012f + 0.014f * run.Hold);   // (model X: the body's left - each pressed in toward the other)
            var (offset, turn) = GrabRules.GrabTargets(spring.Zone, local, t.Outward, t.SpinAxis, t.Size, GrabMath.Strength(config) * MathF.Max(config.PullLimit, 3f), t.Lever);
            spring.Hold(offset, turn, -spring.Zone.Squeeze * GrabMath.Strength(config) * config.GrabSqueeze * (1f + 0.6f * run.Hold));
            if(LoggingOn && side == 0 && mine) titsPullLogged = FormattableString.Invariant($"asked {local.X * 100:0.0}/{local.Y * 100:0.0}/{local.Z * 100:0.0}cm got {offset.X * 100:0.0}/{offset.Y * 100:0.0}/{offset.Z * 100:0.0}cm");
        }
    }
}

// The bender and the hands go by the same measurements, whichever is posed first.
internal sealed partial class BreastShape(Scene scene, ActorSettings actorSettings, BreastShape.Points SkinPointsNow) {
    internal delegate bool Points(nint actor, SkinCloud cloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> output,
        ZoneKind only, List<SkinVertex>? which = null);
    private Settings config => actorSettings.Yours();

    private readonly HashSet<nint> titsBent = new();   // (shafts already bent into a cleavage this frame - the first one's)
    // (a shaft between several pairs of breasts: whose were there first - it's bent into theirs, and how deep between
    // them it sits is as they have it set, for everyone on it; they stop: the next one's)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, nint> titsLead = ByAddress.Shared<nint>();

    /// <summary>(Every frame, UI - after what's going is worked out) each shaft's first pair of breasts kept, while it's still on it.</summary>
    internal void TitsLeadsFind() {
        var list = scene.Dps;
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
        foreach(var d in scene.Dps) if(d.Which == DpsTits && d.On == on) return titsLead.TryGetValue(d.From, out var lead) ? lead : on;
        return on;
    }

    internal float TitsDepthFor(nint on) => TitsSetOf(TitsLeadFor(on)).Depth;

    internal bool TitsTakeBend(nint from, nint on) =>
        (!titsLead.TryGetValue(from, out var lead) || lead == on) && titsBent.Add(from);

    internal void BeginBends() => titsBent.Clear();

    /// <summary>The middle of each breast as it is now (model), and how far a breast reaches from its bone (model) - as
    /// measured (MeasuredBreasts): the balls they are, on their bones as pushed this frame, and how big across.</summary>
    internal unsafe bool TitsBreasts(nint actor, Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, out Vector3 left, out Vector3 right, out float size) {
        left = right = default;
        size = 0f;
        int l = BoneIndex(body, pose, "j_mune_l"), r = BoneIndex(body, pose, "j_mune_r"), back = BoneIndex(body, pose, "j_sebo_b");
        if(l < 0 || r < 0 || !Read(pose, l, out var lAt, out var lTurn) || !Read(pose, r, out var rAt, out var rTurn)) return false;
        if(MeasuredBreasts(actor, out left, out right, out size)) return true;
        // (how big: the breast bones' own scale, against the chest's)
        static float Mean(FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf t) => (MathF.Abs(t.Scale.X) + MathF.Abs(t.Scale.Y) + MathF.Abs(t.Scale.Z)) / 3f;
        var grow = 1f;
        if(PeekModel(pose, l, out var lm) && PeekModel(pose, r, out var rm)) {
            var against = back >= 0 && PeekModel(pose, back, out var bm) && Mean(bm) > 0.05f ? Mean(bm) : 1f;
            grow = Math.Clamp((Mean(lm) + Mean(rm)) * 0.5f / against, 0.5f, 3f);
        }
        size = TitsBreastLength * grow;
        left = lAt + Vector3.Transform(TitsFrontL, lTurn) * (size * 0.5f);
        right = rAt + Vector3.Transform(TitsFrontR, rTurn) * (size * 0.5f);
        return float.IsFinite(left.X + left.Y + left.Z + right.X + right.Y + right.Z);
    }

    /// <summary>The cleavage's bottom (model): between the two breasts' middles, down the breastbone's way by half a
    /// breast - where the shaft comes in under them; and that way, up the cleavage (model).</summary>
    internal unsafe bool TitsCleavage(nint actor, Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Quaternion chestTurn, out Vector3 at, out Vector3 way) {
        at = default;
        way = SafeNormal(Vector3.Transform(TitsData.SpotWay, chestTurn), Vector3.UnitY);
        if(!TitsBreasts(actor, body, pose, out var left, out var right, out var size)) return false;
        at = (left + right) * 0.5f - way * (size * 0.45f);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>How far one's breasts go, how much their torso bobs (of what's usual): yours as set, a pair's as they
    /// sent it (none sent: as usual), anyone else's as you have it.</summary>
    internal (float Move, float Bob, float Depth, bool Mirror) TitsSetOf(nint actor) {
        static float In(float v, float most, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, 0f, most) : otherwise;
        // (posed in GPose with settings of its own: those)
        if(!actorSettings.Mine(actor) && actorSettings.StyleOf(actor) is { } remote) return remote.Breasts.Tits ?? (0.5f, 0.25f, 0f, false);
        return (In(config.TitsMove, 2f, 0.5f), In(config.TitsBob, 3f, 0.25f), float.IsFinite(config.TitsDepth) ? Math.Clamp(config.TitsDepth, -0.1f, 0.04f) : 0f, config.TitsMirror);
    }

    /// <summary>The outside of a breast (world): its middle, out away from the other one by most of its size - and that way out.</summary>
    internal unsafe bool TitsSideWorld(nint actor, int side, out Vector3 at, out Vector3 way) {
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
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, Vector3> titsCleavage = ByAddress.Shared<Vector3>();
    private readonly Dictionary<nint, double> titsCleavageWhen = ByAddress.Map<double>();
    private readonly Dictionary<nint, int> titsCleavageRead = ByAddress.Map<int>();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Actor, int Side), Vector3> titsSides = ByAddress.Shared<(nint Actor, int Side), Vector3>(k => k.Actor);   // (each breast's outside on the skin: from its bone, chest axes)
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> titsSkin = new();
    private readonly List<float> titsFwd = new(), titsUp = new();
    private readonly List<SkinVertex> titsSkinVerts = new();

    internal bool SideFromSkin(nint actor, int side, out Vector3 local) => titsSides.TryGetValue((actor, side), out local);
    internal bool TitsFromSkin(nint actor, out Vector3 local) => titsCleavage.TryGetValue(actor, out local);

    /// <summary>The bottom of their cleavage (model): off their skin, where it's been found on it - by the bones, else.</summary>
    internal unsafe bool TitsCleavageAt(nint actor, Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Vector3 chestAt, Quaternion chestTurn, out Vector3 at) {
        if(!TitsFromSkin(actor, out var fromSkin)) return TitsCleavage(actor, body, pose, chestTurn, out at, out _);
        at = chestAt + Vector3.Transform(fromSkin, chestTurn);
        return true;
    }

    /// <summary>Keep the skin offsets in chest axes (model units) for as long as the hold lasts.</summary>
    internal unsafe void UpdateTitsCleavage() {
        var now = clock.Elapsed.TotalSeconds;
        var list = scene.Dps;
        foreach(var (_, on, which, _) in list) {
            if(which != DpsTits || on == 0) continue;
            if(titsCleavageWhen.TryGetValue(on, out var last) && now - last < 0.1) continue;
            ByAddress.MakeRoom(titsCleavageWhen, 32, on);
            titsCleavageWhen[on] = now;
            RequestSkin(on);
            if(Skin(on) is not { } cloud || !SkinPointsNow(on, cloud, titsSkin, ZoneKind.Breasts) || titsSkin.Count < 20) continue;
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
            ByAddress.MakeRoom(titsCleavageRead, 32, on);
            titsCleavageRead[on] = read;
            titsCleavage[on] = titsCleavage.TryGetValue(on, out var was) && read > 1 ? Vector3.Lerp(was, local, MathF.Max(1f / read, 0.03f)) : local;
            var found = titsFwd.Count;
            if(LoggingOn) Log.Trace("tits", $"cleavage: {found} skin points round the middle, between {back * 100:0.0} and {front * 100:0.0} cm in front, bottom {bottom * 100:0.0} cm down");
        }
        // A side can be known even when too few points fell between the breasts.
        foreach(var (on, _) in titsCleavageWhen) {
            if(list.Takes(on, DpsTits)) continue;
            titsCleavageWhen.Remove(on);
            titsCleavageRead.Remove(on);
            titsCleavage.TryRemove(on, out _);
            titsSides.TryRemove((on, 0), out _);
            titsSides.TryRemove((on, 1), out _);
        }
    }

    /// <summary>The skin point on the outside of a breast at its middle (a little to the front): where that hand grabs it.</summary>
    internal unsafe bool TitsSideVertex(nint actor, int side, out SkinCloud? cloud, out int vertex) {
        vertex = -1;
        RequestSkin(actor);
        if((cloud = Skin(actor)!) == null || !SkinPointsNow(actor, cloud, titsSkin, ZoneKind.Breasts, which: titsSkinVerts) || titsSkin.Count != titsSkinVerts.Count) return false;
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
