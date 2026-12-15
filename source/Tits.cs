using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// A titjob (DPS spot 5): the shaft between the breasts. The one whose breasts they are leans to it as a mouth leans to
// a bob (KissLean - the back, the neck and head, down on the knees if they're stood up a long way above it), the cleavage
// put on the shaft instead of the lips; the body rocks up and down it, the head going with it. On top of that: the arms
// as a made pose has them, the hands pressing the breasts together - and the breasts pushed up and down the shaft with
// each stroke. The shaft bends into the cleavage as into any spot (Dps.cs). A second one on the same shaft: from the
// other side, the shaft bent into the first one's.
public sealed partial class Plugin {
    internal const int DpsTits = 5;
    private static readonly DpsHole DpsTitsSpot = new() { Set = true, At = TitsData.SpotAt, Way = TitsData.SpotWay };

    // (bobs a minute at 100% DPS speed; how far up the shaft the cleavage's bottom goes - from, to, of its length;
    // s to ease in and out, knelt: longer; the breasts' own push with each stroke, degrees)
    private const float TitsBobPerMinute = 40f, TitsFrom = 0.12f, TitsTo = 0.55f, TitsEase = 0.5f, TitsKneelEase = 1.0f;
    // (of each stroke: how much the body rocks with it - the rest is the breasts pushed up and down it by the hands;
    // how far the breasts go either way at most, m at size 1)
    private const float TitsBodyShare = 0.25f, TitsBreastMost = 0.045f;
    // (each one's breasts as pushed this frame - model, from where the chest has them: the shaft's bend goes by it, Dps.cs)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, Vector3> titsShift = new();

    private sealed class TitsRun {
        public nint From;
        public float Phase, Weight;
        public int Frame;
        public bool Kneel;
        public Vector3 Wanted, Along;
        public float DepthFix, Settled, Reach;
    }
    private readonly Dictionary<nint, TitsRun> titsRuns = new();
    private readonly HashSet<int> titsTouched = new();
    private readonly HashSet<nint> titsBent = new();   // (shafts already bent into a cleavage this frame - the first one's)
    private string titsMiss = "";
    private DateTime titsLogged;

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
            if(!ObjectAlive(on) || !ObjectAlive(run.From)) { titsRuns.Remove(on); continue; }
            var ease = run.Kneel ? TitsKneelEase : TitsEase;
            // (a kiss or a mouth's bob has the body meanwhile; a Lalafell: none of it)
            if(kissWeight.ContainsKey(on) || oralPosedOn.Contains(on) || DrawnLalafell(on) || DrawnLalafell(run.From)) {
                run.Weight = MathF.Max(0f, run.Weight - dt / ease);
                if(!going) titsRuns.Remove(on);
                continue;
            }
            try {
                var speed = DpsSpeedNow(new List<nint> { run.From, on });
                var phase = run.Phase + dt * TitsBobPerMinute / 60f * Math.Clamp(speed, 0f, 4f) * 2f * MathF.PI;
                run.Phase = float.IsFinite(phase) ? phase % (2f * MathF.PI) : 0f;
                var fresh = run.Weight <= 0f;
                if(fresh) { run.DepthFix = 0f; run.Settled = 0f; }
                OralCrouchFirst(on);
                var found = TitsGoal(run.From, on, run, fresh, out var goal, out var inReach, out var legsAt, out var stroke, out var facing);
                var want = going && found && inReach;
                if(going && !want) TitsLog(titsMiss);
                run.Weight = Math.Clamp(run.Weight + (want ? 1f : -1f) * dt / ease, 0f, 1f);
                if(run.Weight <= 0f && !going) { titsRuns.Remove(on); continue; }
                if(!found || run.Weight <= 0.001f) continue;
                var w = SmoothStep(run.Weight);
                var legs = run.Kneel || kissStances.ContainsKey(on);
                bool leant;
                try {
                    kissLegsAt = run.Kneel ? legsAt : null;
                    kissLegsPaced = run.Kneel;
                    kissBobStroke = stroke;   // (the body rocked for the stroke - the head goes with it)
                    leant = KissLean(on, goal, facing, w, Vector2.Zero, 1f, legs);
                } finally { kissLegsPaced = false; kissBobStroke = Vector3.Zero; kissLegsAt = null; }
                if(!leant) { TitsLog($"the lean failed: {kissLeanMiss}"); run.Weight = 0f; continue; }
                if(legs) {
                    if(oralLegs.Count > 64) oralLegs.Clear();
                    oralLegs[on] = (renderFrame, w);
                }
                TitsArms(on, w, run.Phase, run.Reach);
                // (as deep as it's meant to be: the lean leaves it off a little - put right slowly, once it's settled)
                var landed = !kissStances.TryGetValue(on, out var stance) || !stance.To.Kneel || stance.KneelShown * SmoothStep(Math.Clamp(stance.W, 0f, 1f)) >= 0.99f;
                run.Settled = run.Weight >= 1f && landed ? run.Settled + dt : 0f;
                if(run.Settled > OralBobFixAfter && DpsHoleWorld(on, DpsTits, DpsTitsSpot, out var spotNow, out _) && Root(on, out _, out var onTurn, out var onScale)) {
                    // (where the chest has it - the breasts' push taken back out)
                    if(titsShift.TryGetValue(on, out var pushed)) spotNow -= Vector3.Transform(pushed * onScale, onTurn);
                    var off = Vector3.Dot(spotNow - run.Wanted, run.Along);
                    if(float.IsFinite(off)) run.DepthFix = Math.Clamp(run.DepthFix - off * MathF.Min(1f, dt / OralBobFixTime), -0.05f, 0.05f);
                }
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
        var model = ToVector(StartOf(HandBody(from), chain[0], bone).Translation);
        var baseAt = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        if(!DpsHoleWorld(on, DpsTits, DpsTitsSpot, out var spot, out var way)) { titsMiss = "no cleavage"; return false; }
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
            // (knelt: the shaft taken as pointing up at them - the cleavage comes down onto it from above)
            var ahead = Vector3.Transform(Vector3.UnitZ, rootTurn);
            ahead.Y = 0f;
            var level = off > 0.05f ? toThem / off : SafeNormal(ahead, Vector3.UnitZ);
            along = SafeNormal(level * 0.35f + Vector3.UnitY, Vector3.UnitY);
        } else {
            inReach = far <= 2.5f * length;
            if(!inReach) titsMiss = "out of reach";
            along = far > 0.02f ? toSpot / far : SafeNormal(-way, Vector3.UnitY);
        }
        // (how far up the shaft the cleavage's bottom is: between the two, eased at each end)
        var middle = length * 0.5f * (TitsFrom + TitsTo);
        var depth = length * (TitsFrom + (TitsTo - TitsFrom) * (0.5f - 0.5f * MathF.Cos(run.Phase)));
        // (the lips: kept where they are from the cleavage - the lean moves the two together)
        goal = lips + (baseAt + along * middle - spot);
        // (the body rocks a little of it; the breasts, pushed by the hands, the rest - TitsArms)
        stroke = along * ((depth - middle) * TitsBodyShare);
        run.Reach = MathF.Min(length * 0.5f * (TitsTo - TitsFrom) * (1f - TitsBodyShare), TitsBreastMost * themScale.Y);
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
    private unsafe void TitsArms(nint actor, float w, float phase, float reach) {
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
        var shift = way * (reach / MathF.Max(rootScale.Y, 0.01f) * -MathF.Cos(phase + 0.5f) * w);
        if(!float.IsFinite(shift.X) || !float.IsFinite(shift.Y) || !float.IsFinite(shift.Z)) return;
        foreach(var name in new[] { "j_mune_l", "j_mune_r" }) {
            var i = BoneIndex(body, pose, name);
            if(i >= 0) MoveSubtree(body, pose, i, shift, titsTouched);
        }
        titsShift[actor] = shift;
        foreach(var s in new[] { "l", "r" }) TitsHandBy(body, pose, s, shift);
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
}
