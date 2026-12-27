using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy.Tests;

// The legs and the back taken to what the hands hold (source/KissLegs.cs, HandsLegs): each shoulder by its own arm to its own spot.
internal static unsafe partial class Program {
    private static readonly string[] HandsWatch = ["n_hara", "j_sebo_c", "j_ude_a_l", "j_ude_a_r", "j_kao", "j_asi_b_l", "j_asi_b_r", "j_asi_d_l", "j_asi_d_r"];

    /// <summary>How far each shoulder is left from as near its spot as its arm needs (m, 0: there), what of it moved the furthest in a frame, and
    /// where that leaves the hips and the chest's front.</summary>
    private readonly record struct HandsTook(float Left, float Right, float Step, string Where, float Hips, float Bow, float Back, bool Up);

    private static HandsTook HandsTake(Vector3? left, Vector3? right, float size, float shortRight = 1) {
        var two = new Two(size);
        two.Mine.RightArm = shortRight;
        two.Go(1, _ => { });
        h["GrabCrouchOn"] = true;
        var body = h.Call("HandBody", Me.Address);
        var pose = Pointer.Box(two.Mine.Pose, typeof(hkaPose*));
        var hands = (Array)h.Get(Headless.OwnHands)!;
        foreach(var (side, spot) in new[] { (0, left), (1, right) })
            hands.SetValue(spot is { } at ? Headless.New("HandHold", ("Side", side), ("Actor", Pal.Address), ("Zone", -1), ("SurfaceWorld", at)) : null, side);
        float Arm(string s) => Vector3.Distance(two.Mine.At("j_ude_a_" + s), two.Mine.At("j_ude_b_" + s)) + Vector3.Distance(two.Mine.At("j_ude_b_" + s), two.Mine.At("j_te_" + s)) + .07f * size;
        var (step, where) = (0f, "");
        var last = HandsWatch.Select(two.Mine.At).ToArray();
        void Look(string when) {
            for(var i = 0; i < last.Length; i++) {
                var now = two.Mine.At(HandsWatch[i]);
                if(Vector3.Distance(now, last[i]) is var moved && !(moved <= step)) (step, where) = (moved, $"{HandsWatch[i]} {when} {two.Frame}");
                last[i] = now;
            }
        }
        void Take(Two _) { h.Call("stances.HandsLegs", Me.Address, body, pose, hands, Here, Quaternion.Identity, Vector3.One); }
        two.Go(180, t => { Take(t); Look("on frame"); });
        float Left(string s, Vector3? spot) => spot is { } at ? MathF.Max(0, Vector3.Distance(two.Mine.At("j_ude_a_" + s), at) - .9f * Arm(s)) : 0;
        var (offLeft, offRight, hips) = (Left("l", left), Left("r", right), two.Mine.At("n_hara").Y - Here.Y);
        var bow = MathF.Asin(Math.Clamp(-two.Mine.Faces("j_sebo_c").Y, -1, 1)) * 180 / MathF.PI;
        Array.Clear(hands);
        two.Go(120, t => { Take(t); h.Call("stances.HandsBowsLeft"); h.Call("stances.KissStancesHold"); Look("off frame"); });
        var still = MathF.Asin(Math.Clamp(-two.Mine.Faces("j_sebo_c").Y, -1, 1)) * 180 / MathF.PI;
        return new(offLeft, offRight, step, where, hips, bow, still, !(bool)h.Call("stances.BowingToHands", Me.Address)!);
    }

    private static void HandsReachDown() {
        foreach(var size in new[] { 1f, .7f, 1.25f }) {
            Vector3 Spot(float x, float y, float z) => At(x * size, y * size, z * size);
            (string What, Vector3? Left, Vector3? Right, float Short)[] cases = [
                ("the left hand, low", Spot(.1f, .45f, .4f), null, 1), ("the right hand, low", null, Spot(-.1f, .45f, .4f), 1),
                ("the left hand, off to its side", Spot(.45f, .5f, .3f), null, 1), ("the right hand, across", null, Spot(.3f, .6f, .35f), 1),
                ("both, side by side", Spot(.15f, .5f, .4f), Spot(-.15f, .5f, .4f), 1),
                ("both, one low, one at the chest", Spot(.15f, .35f, .4f), Spot(-.15f, 1.1f, .4f), 1),
                ("both, far apart", Spot(.5f, .5f, .3f), Spot(-.5f, .7f, .3f), 1),
                ("both, the right arm shorter", Spot(.15f, .6f, .35f), Spot(-.15f, .6f, .35f), .7f)];
            foreach(var (what, left, right, shorter) in cases) {
                var took = HandsTake(left, right, size, shorter);
                Console.WriteLine(FormattableString.Invariant($"     {what}, size {size}: left {took.Left * 1000:0.0} mm off, right {took.Right * 1000:0.0} mm off; hips at {took.Hips:0.000}, bowed {took.Bow:0.0}, after {took.Back:0.0}; worst step {took.Step * 1000:0.0} mm ({took.Where})"));
                Check($"{what}, size {size}: each shoulder near enough for its own arm", took.Left < .01f * size && took.Right < .01f * size, $"{took}");
                Check($"{what}, size {size}: nothing jumps, and the bow's let out after", took.Step <= .04f * MathF.Max(1, size) && took.Up, $"{took}");
            }
        }
    }

    /// <summary>Bent forward to finger someone out of reach: as far as the search that was in HandPoserTorso.cs had it.</summary>
    private static void FingerPitch() {
        float[] shares = [.4f, .35f, .25f];
        const float most = 45f * MathF.PI / 180f;
        float Was(Vector3[] joints, Vector3 axis, Vector3 shoulder, Vector3 target, float reach) {
            Vector3 Bent(float angle) {
                var (at, point) = (joints.ToArray(), shoulder);
                for(var j = 0; j < 3; j++) {
                    var turn = Quaternion.CreateFromAxisAngle(axis, angle * shares[j]);
                    point = at[j] + Vector3.Transform(point - at[j], turn);
                    for(var k = j + 1; k < 3; k++) at[k] = at[j] + Vector3.Transform(at[k] - at[j], turn);
                }
                return point;
            }
            if(Vector3.Distance(shoulder, target) <= reach) return 0;
            if(Vector3.Distance(Bent(most), target) > reach) return most;
            float lo = 0, hi = most;
            for(var step = 0; step < 10; step++) { var mid = (lo + hi) * .5f; if(Vector3.Distance(Bent(mid), target) > reach) lo = mid; else hi = mid; }
            return hi;
        }
        var random = new Random(11);
        var (worst, bent, full) = (0f, 0, 0);
        for(var n = 0; n < 2000; n++) {
            float Off(float by) => (random.NextSingle() - .5f) * 2 * by;
            var size = .5f + random.NextSingle();
            Vector3[] joints = [new Vector3(Off(.02f), 1, Off(.02f)) * size, new Vector3(Off(.02f), 1.1f, Off(.02f)) * size, new Vector3(Off(.02f), 1.23f, Off(.02f)) * size];
            var axis = Vector3.Normalize(new Vector3(1, Off(.2f), Off(.2f)));
            var shoulder = new Vector3(n % 2 == 0 ? .14f : -.14f, 1.34f, -.03f) * size;
            var target = new Vector3(Off(.4f), .5f + random.NextSingle() * .8f, random.NextSingle() * .8f) * size;
            var reach = .85f * (.45f + random.NextSingle() * .25f) * size;
            var was = Was(joints, axis, shoulder, target, reach);
            worst = MathF.Max(worst, MathF.Abs(was - BodyReach.PitchForReach(joints, shares, axis, shoulder, target, reach, most)));
            if(was > 0) { if(was < most) bent++; else full++; }
        }
        Check("bent forward to finger someone: as far as before", worst < .0015f && bent > 200 && full > 200, $"{worst * 180 / MathF.PI:0.0000} degrees, {bent} bent, {full} all the way");
    }
}
