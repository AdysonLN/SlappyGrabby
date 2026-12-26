using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// A hand DPS on a flaccid penis: it can't be made erect, so it isn't stroked - it's tapped. Made from an example
// animation (one hand, a 30-frame loop): the hand hangs in front of it, palm toward the body, fingers down; the wrist
// cocks back (frames 0-7, the hand up a little), flicks in (7-15: the fingers hit it, the shaft knocked back toward
// the body - about 16 degrees on its middle bone - the balls swinging after it), holds a moment, and eases back
// (17-30). Both hands: side by side, taking turns. Its own speed and strength (HandStroke). The flaccid penis's own
// bones (iv_funyachin_phy_*) - not the erect one's, which stay where they are under it.
public sealed partial class Plugin {
    private const float PatGrip = 0.55f;   // (a tapping hand's GripT: steady, so nothing reads it as strokes)
    private static readonly string[] PatBones = { "iv_funyachin_phy_a", "iv_funyachin_phy_b", "iv_funyachin_phy_c", "iv_funyachin_phy_d" };
    private readonly Dictionary<(nint, nint, int), double> patPhaseSeen = ByAddress.Map<(nint, nint, int), double>(k => k.Item1, k => k.Item2);

    // the example's hand (metres, for a character of size 1): the wrist this far above the shaft's root and in front of
    // it; the palm's middle this far from the wrist; each hand this far off the middle, to its own side
    private const float PatWristUp = 0.043f, PatWristForward = 0.047f, PatPalmFromWrist = 0.048f, PatHandApart = 0.014f;
    // ...its wrist's angle (the fingers from straight down, + toward the body): resting, cocked back, the hit
    private const float PatRestAngle = -10f, PatCockAngle = -23f, PatHitAngle = 14f, PatCockLift = 0.007f;
    private const float PatHitAt = 0.48f;   // (where in the loop the fingers land on it)

    // the example's hand (left; the right mirrored), off its rest pose against the hand: the fingers straight, the
    // thumb a little in
    internal static readonly (string Joint, Quaternion K)[] PatShapeLeft = {
        ("j_oya_a", new(0.0099f, 0.0634f, 0.0986f, 0.9931f)), ("j_oya_b", new(-0.0873f, 0.2930f, -0.0452f, 0.9510f)),
        ("j_hito_a", Quaternion.Identity), ("j_hito_b", Quaternion.Identity), ("iv_hito_c", Quaternion.Identity),
        ("j_naka_a", Quaternion.Identity), ("j_naka_b", Quaternion.Identity), ("iv_naka_c", Quaternion.Identity),
        ("j_kusu_a", Quaternion.Identity), ("j_kusu_b", Quaternion.Identity), ("iv_kusu_c", Quaternion.Identity),
        ("j_ko_a", Quaternion.Identity), ("j_ko_b", Quaternion.Identity), ("iv_ko_c", Quaternion.Identity),
    };
    internal static readonly (string Joint, Quaternion K)[] PatShapeRight = Array.ConvertAll(PatShapeLeft, j => (j.Joint, new Quaternion(j.K.X, -j.K.Y, -j.K.Z, j.K.W)));

    /// <summary>Whether a hand DPS on this one taps instead of strokes: their penis is the flaccid one.</summary>
    private bool PatsOn(nint actor) => actor != 0 && testToy.ShaftOf(actor) == null && penisModes.PenisModeOf(actor) == PenisFlaccid;

    /// <summary>...as the hand's owner set it: by itself (the flaccid one), always stroked, always tapped.</summary>
    private bool PatsFor(nint actor, int mode) => mode switch {
        1 => false,
        2 => actor != 0 && testToy.ShaftOf(actor) == null,
        _ => PatsOn(actor),
    };

    internal static float PatEase(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3 - 2 * x); }

    /// <summary>The wrist through a tap (as the example): its angle (degrees, the fingers from straight down - + toward
    /// the body) and how far up the hand is (0..1). Harder: cocked back further.</summary>
    internal static (float Angle, float Lift) PatMotion(double phase, float hard) {
        var u = (float)(phase / (Math.PI * 2));
        u -= MathF.Floor(u);
        var cock = PatRestAngle + PatCockAngle * (0.4f + 1.2f * hard);
        var hit = PatRestAngle + PatHitAngle;
        if(u < 0.233f) { var k = PatEase(u / 0.233f); return (PatRestAngle + (cock - PatRestAngle) * k, k); }
        if(u < 0.5f) {
            // (flicked in: quicker and quicker, onto it)
            var k = (u - 0.233f) / 0.267f;
            return (cock + (hit - cock) * k * k, 1f - PatEase(k));
        }
        if(u < 0.567f) return (hit, 0f);
        return (hit + (PatRestAngle - hit) * PatEase((u - 0.567f) / 0.433f), 0f);
    }

    /// <summary>A tapping hand: where its wrist hangs - in front of the soft shaft's root, by the body's own up and front
    /// (SurfaceWorld the wrist, OutwardWorld the body's front, UpWorld its up).</summary>
    private void PatFrame(HandHold hold) {
        if(!hold.Pat || !Root(hold.Actor, out var at, out var turn, out var scale)) return;
        var body = BodyFor(hold.Actor);
        if(!BodyFrameNow(hold.Actor, out _, out var up, out var forward)) return;
        var size = Math.Clamp(hold.Part.Size, 0.3f, 3f);
        var upWorld = SafeNormal(Vector3.Transform(up, turn), Vector3.UnitY);
        var forwardWorld = SafeNormal(Vector3.Transform(forward, turn), Vector3.UnitZ);
        Vector3 rootWorld, endWorld;
        // (a cage set up as one: from the hips out to its hole - it has no bones of its own, maybe)
        if(cages.CageOf(hold.Actor) is { } cage && cages.CageHole(hold.Actor, cage, false, out var hole, out _) && cages.CageHole(hold.Actor, new CageSetup { Hole = new Vector3(0f, -2f, 4f) }, false, out var hips, out _)) {
            rootWorld = hips;
            endWorld = hole;
        } else {
            if(!ModelPoint(hold.Actor, body, PatBones[0], out var root) || !ModelPoint(hold.Actor, body, PatBones[^1], out var end)) return;
            rootWorld = at + Vector3.Transform(root * scale, turn);
            endWorld = at + Vector3.Transform(end * scale, turn);
        }
        hold.Grip.ShaftDirWorld = SafeNormal(endWorld - rootWorld, -upWorld);
        hold.Part.SurfaceWorld = rootWorld + upWorld * PatWristUp * size + forwardWorld * PatWristForward * size;
        hold.Grip.GripPointWorld = Vector3.Lerp(rootWorld, endWorld, 0.6f);
        hold.Part.OutwardWorld = forwardWorld;
        hold.Part.UpWorld = upWorld;
    }

    /// <summary>(Posing a tapping hand, its own model space) the palm's spot, facing and fingers from the wrist's spot,
    /// the body's front and up there. The shoulder: which side of the middle this hand keeps to.</summary>
    internal static void PatHandPose(HandHold hold, Vector3 wrist, Vector3 front, Vector3 up, Vector3 shoulder, float unit,
        out Vector3 palmAt, out Vector3 palmFace, out Vector3 fingers) {
        var size = Math.Clamp(hold.Part.Size, 0.3f, 3f) * unit;
        var hard = Math.Clamp(hold.Grip.StrokeAmount, 0.1f, 1f);
        up = SafeNormal(up - front * Vector3.Dot(up, front), Vector3.UnitY);
        var across = SafeNormal(Vector3.Cross(up, front), Vector3.UnitX);   // (turning round it: + swings the fingers toward the body)
        var (angle, lift) = PatMotion(hold.Grip.StrokePhase, hard);
        var side = Vector3.Dot(shoulder - wrist, across) >= 0 ? 1f : -1f;
        wrist += across * side * PatHandApart * size + up * PatCockLift * lift * size;
        // (its owner's offsets, metres: toward their left / up / out in front - sent to pairs with the hand)
        wrist += (across * hold.Grip.StrokeNudge.X + up * hold.Grip.StrokeNudge.Y + front * hold.Grip.FingerHigh) * unit;
        // the hand at rest, as its owner turned it: tilted and rolled at the wrist, and turned round them (round the
        // shaft's root, up their body) so it comes in more from their left or right
        var rad = MathF.PI / 180f;
        var tilt = Quaternion.CreateFromAxisAngle(across, (PatRestAngle + hold.Grip.PatTurn.Y) * rad);
        fingers = SafeNormal(Vector3.Transform(-up, tilt), -up);
        palmFace = SafeNormal(Vector3.Transform(-front, tilt), -front);
        if(hold.Grip.PatTurn.Z != 0) palmFace = SafeNormal(Vector3.Transform(palmFace, Quaternion.CreateFromAxisAngle(fingers, hold.Grip.PatTurn.Z * rad)), palmFace);
        if(hold.Grip.PatTurn.X != 0) {
            var round = Quaternion.CreateFromAxisAngle(up, hold.Grip.PatTurn.X * rad);
            var pivot = wrist - front * PatWristForward * size;
            wrist = pivot + Vector3.Transform(wrist - pivot, round);
            fingers = SafeNormal(Vector3.Transform(fingers, round), fingers);
            palmFace = SafeNormal(Vector3.Transform(palmFace, round), palmFace);
        }
        // then the tap: the wrist bending the hand the way its palm faces - round its own hinge, whichever way it's
        // turned (not round their body's side: turned, that swung it sideways - a chop)
        var hinge = SafeNormal(Vector3.Cross(fingers, palmFace), across);
        var bend = Quaternion.CreateFromAxisAngle(hinge, (angle - PatRestAngle) * rad);
        fingers = SafeNormal(Vector3.Transform(fingers, bend), fingers);
        palmFace = SafeNormal(Vector3.Transform(palmFace, bend), palmFace);
        palmAt = wrist + fingers * PatPalmFromWrist * size;
    }

    /// <summary>A tap landing: the shaft knocked back toward the body, the balls swinging after it, a soft slap - their
    /// moan.</summary>
    private void PatHit(nint from, nint on, HandHold hold) {
        if(!TargetFor(from, PenisZone, out var t)) return;
        var hard = Math.Clamp(hold.Grip.StrokeAmount, 0.1f, 1f);
        // (the shaft and the balls: knocked by the tap itself - PatKicks, on their own bones; the springs' bend for an
        // erect shaft keeps it off the body, so it never went back)
        var period = 60.0 / Math.Clamp(hold.Grip.StrokeSpeed, 10f, 240f);
        lock(patKicks) patKicks[from] = new PatKick(clock.Elapsed.TotalSeconds, period, 0.5f + 0.5f * hard);
        voices.Impact(from, on, 0.3f + 0.5f * hard, 0.3f);
    }

    // ---------------------------------------------------------------- the knock (from the example)
    // The shaft: its middle bone swung back toward the body ~16.5 degrees in 2 frames of the 30, back over 15. The balls:
    // from the hit, back and down most 8 frames on (frame 21), settled by frame 30.
    private const float PatShaftKick = 16.5f, PatBallsKick = 14f;
    internal sealed record PatKick(double At, double Period, float Hard);
    private readonly Dictionary<nint, PatKick> patKicks = ByAddress.Map<PatKick>();
    private readonly Dictionary<nint, (float Shaft, float Balls, Vector3 ShaftEnd, Vector3 BallL)> patKicksWritten = ByAddress.Map<(float Shaft, float Balls, Vector3 ShaftEnd, Vector3 BallL)>();
    private readonly HashSet<int> patTouched = new();

    /// <summary>(Bone update) the tapped flaccid shafts - and their balls - knocked back and settling, on their own bones.</summary>
    private unsafe void ApplyPatKicks() {
        if(patKicks.Count == 0 && patKicksWritten.Count == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        using var lent = Spare.List(out List<KeyValuePair<nint, PatKick>> kicks);
        lock(patKicks) kicks.AddRange(patKicks);
        foreach(var (actor, kick) in kicks) {
            var u = (float)((now - kick.At) / Math.Max(kick.Period, 0.2));
            if(u >= 1f || !ObjectAlive(actor)) {
                lock(patKicks) if(patKicks.TryGetValue(actor, out var k) && k == kick) patKicks.Remove(actor);
                patKicksWritten.Remove(actor);
                continue;
            }
            var pose = Pose(actor, out _);
            if(pose == null || pose->Skeleton == null || !BodyFrameNow(actor, out var left, out _, out _)) continue;
            var body = BodyFor(actor);
            // (2 frames up, 15 back down)
            var shaft = u < 2f / 30 ? PatEase(u * 15f) : 1f - PatEase((u - 2f / 30) / (15f / 30));
            // (8 frames up, 9 back)
            var balls = u < 8f / 30 ? PatEase(u * 30f / 8) : 1f - PatEase((u - 8f / 30) / (9f / 30));
            shaft *= PatShaftKick * kick.Hard;
            balls *= PatBallsKick * kick.Hard;
            // (the pose not redrawn since our last turn - a still GPose: only what's changed is turned on top)
            int a = BoneIndex(body, pose, PatBones[0]), b = BoneIndex(body, pose, PatBones[1]), d = BoneIndex(body, pose, PatBones[^1]);
            int bl = BoneIndex(body, pose, "iv_kintama_phys_l"), br = BoneIndex(body, pose, "iv_kintama_phys_r");
            var had = patKicksWritten.TryGetValue(actor, out var was);
            var shaftBy = shaft;
            var ballsBy = balls;
            if(had && Read(pose, d, out var endNow, out _) && Vector3.DistanceSquared(endNow, was.ShaftEnd) < 1e-10f) shaftBy -= was.Shaft;
            if(had && Read(pose, bl, out var ballNow, out _) && Vector3.DistanceSquared(ballNow, was.BallL) < 1e-10f) ballsBy -= was.Balls;
            patTouched.Clear();
            // (+ round its left: the hanging shaft swings back toward the body - a quarter at its root, the rest at its middle)
            var rad = MathF.PI / 180f;
            if(a >= 0 && Read(pose, a, out var aAt, out _)) RotateSubtree(body, pose, a, aAt, Quaternion.CreateFromAxisAngle(left, shaftBy * 0.25f * rad), patTouched);
            if(b >= 0 && Read(pose, b, out var bAt, out _)) RotateSubtree(body, pose, b, bAt, Quaternion.CreateFromAxisAngle(left, shaftBy * 0.75f * rad), patTouched);
            // (tapped on the erect one: knocked too - standing out, down a little; gone soft (dynamic / perma soft),
            // hanging: swung back like the flaccid one)
            if(penisModes.PenisModeOf(actor) != PenisFlaccid) {
                var soft = softStates.TryGetValue(actor, out var softNow) ? Math.Clamp(softNow.Soft, 0f, 1f) : 0f;
                int ea = BoneIndex(body, pose, "iv_ochinko_a"), eb = BoneIndex(body, pose, "iv_ochinko_b");
                if(ea >= 0 && Read(pose, ea, out var eaAt, out _)) RotateSubtree(body, pose, ea, eaAt, Quaternion.CreateFromAxisAngle(left, shaftBy * (0.2f + 0.1f * soft) * rad), patTouched);
                if(eb >= 0 && Read(pose, eb, out var ebAt, out _)) RotateSubtree(body, pose, eb, ebAt, Quaternion.CreateFromAxisAngle(left, shaftBy * (0.3f + 0.4f * soft) * rad), patTouched);
            }
            // (the balls: whichever bones the body has them on - the penis models' iv_kougan, the physics ones - each once)
            var parents = pose->Skeleton->ParentIndices;
            bool Under(int bone, int above) {
                for(var p = bone; p >= 0 && p < parents.Length; p = parents[p]) if(p == above) return true;
                return false;
            }
            for(var side = 0; side < 2; side++) {
                int kougan = BoneIndex(body, pose, side == 0 ? "iv_kougan_l" : "iv_kougan_r"), phys = side == 0 ? bl : br;
                foreach(var ball in (ReadOnlySpan<int>)[kougan, phys]) {
                    if(ball < 0 || (ball == phys && kougan >= 0 && Under(phys, kougan)) || (ball == kougan && phys >= 0 && Under(kougan, phys))) continue;
                    if(Read(pose, ball, out var ballAt, out _)) RotateSubtree(body, pose, ball, ballAt, Quaternion.CreateFromAxisAngle(left, ballsBy * rad), patTouched);
                }
            }
            Read(pose, d, out var endAfter, out _);
            Read(pose, bl, out var ballAfter, out _);
            patKicksWritten[actor] = (shaft, balls, endAfter, ballAfter);
        }
    }

    /// <summary>Whether a hand's tapping this one's penis now (yours, a pair's, a GPose one).</summary>
    private bool PatTapped(nint actor) {
        if(actor == 0) return false;
        foreach(var h in hands) if(h is { Pat: true, Releasing: false } && h.Actor == actor) return true;
        foreach(var remote in remotes.Values) foreach(var h in remote.Hands) if(h is { Pat: true, Releasing: false } && h.Actor == actor) return true;
        foreach(var set in holds.Others.Values) foreach(var h in set) if(h is { Pat: true, Releasing: false } && h.Actor == actor) return true;
        return false;
    }

    /// <summary>Each tap, as the fingers land (whoever's hand: run on every screen from its speed and place in the loop).</summary>
    private bool PatLanded((nint, nint, int) key, double phase) {
        var u = phase / (Math.PI * 2);
        u -= Math.Floor(u);
        var landed = patPhaseSeen.TryGetValue(key, out var was) && (was < PatHitAt ? u >= PatHitAt || u < was : u >= PatHitAt && u < was);
        patPhaseSeen[key] = u;
        return landed;
    }
}
