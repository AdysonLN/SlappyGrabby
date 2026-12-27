using System;
using System.Numerics;
using Ape.Posing;
using static GrabbySlappy.Tests.Replay;

namespace GrabbySlappy.Tests;

// The back turned after what the hands hold and the head kept where it looked (HandPoserTorso): the sums it had before APE took them,
// against APE's, on a body that moves.
internal static class Torso {
    private static readonly Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;
    private static readonly string[] Back = ["j_sebo_a", "j_sebo_b", "j_sebo_c"], Shown = ["j_sebo_c", "j_kao", "j_te_l", "j_te_r"];
    private static readonly float[] TwistShare = [.3f, .35f, .35f];
    private static Vector3 SafeNormal(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;
    private static float SmoothStep(float x) => x * x * (3 - 2 * x);

    /// <summary>Two holds that pull apart, one passing right behind, one let go of, a lean told on top of it, the last held alone.</summary>
    [Fixture]
    private static void TurnedToTheHolds() {
        foreach(var size in new[] { 1f, .55f }) foreach(var mirrored in new[] { 1f, -1f }) foreach(var leant in new[] { false, true }) foreach(var fps in Rates) {
            var body = new MadeBody(size);
            var rig = ReachRig.Prepare(body.Rig);
            var root = new MotionTransform(new(12, 3, -7), Quaternion.CreateFromAxisAngle(Y, .6f), new(1.1f, 1.1f, 1.1f));
            var replays = Array.ConvertAll(Shown, bone => new Replay($"{bone} with two holds, way {mirrored}, {(leant ? "leaning, " : "")}size {size}, {fps} fps", 1, .25f));
            float oldYaw = 0, yaw = 0;
            var spots = new Vector3[2];
            var weights = new float[2];
            var lean = new Quaternion[leant ? 3 : 0];
            var moves = new ReachMove[3];
            for(var i = 0; i < 5 * fps; i++) {
                var (t, dt) = (i / (float)fps, 1f / fps);
                body.Move(t);
                var (before, now) = ((MotionTransform[])body.Model.Clone(), (MotionTransform[])body.Model.Clone());
                var round = mirrored * 2.9f * MathF.Sin(1.1f * t);
                spots[0] = size * new Vector3(.5f * MathF.Sin(round), 1.1f, .5f * MathF.Cos(round));
                spots[1] = size * new Vector3(-mirrored * (.4f + .3f * MathF.Sin(1.7f * t)), 1, -.1f + .4f * MathF.Sin(1.3f * t));
                (weights[0], weights[1]) = (Math.Clamp(3 * t, 0, 1), Math.Clamp(5 * (2.5f - t), 0, 1));
                if(t > 4) weights[0] = Math.Clamp(1 - 4 * (t - 4), 0, 1);
                for(var j = 0; j < lean.Length; j++) lean[j] = MadeBody.Degrees(X, 7 * MathF.Sin(t + j)) * MadeBody.Degrees(Z, 5 * MathF.Sin(2 * t));

                var chestAt = before[body.Bone("j_sebo_c")].Position;
                float want = 0, all = 0, most = 0;
                for(var side = 0; side < 2; side++) {
                    var way = new Vector2(spots[side].X - chestAt.X, spots[side].Z - chestAt.Z);
                    if(way.LengthSquared() < 0.0025f) continue;
                    var angle = MathF.Atan2(way.X, way.Y);
                    var past = MathF.Max(MathF.Abs(angle) - 30f * MathF.PI / 180f, 0f);
                    var w = SmoothStep(weights[side]);
                    want += MathF.Sign(angle) * MathF.Min(past * 0.75f, 50f * MathF.PI / 180f) * w;
                    all += w;
                    most = MathF.Max(most, w);
                }
                if(all > 0.001f) want /= all; else want = 0;
                oldYaw += (want - oldYaw) * (1 - MathF.Exp(-Math.Clamp(dt, 0f, 0.1f) * 5f));
                var turned = oldYaw * most;
                if(MathF.Abs(turned) >= .002f || leant)
                    for(var j = 0; j < 3; j++) MadeBody.Turn(body.Rig, before, body.Bone(Back[j]), (leant ? lean[j] : Quaternion.Identity) * Quaternion.CreateFromAxisAngle(Y, turned * TwistShare[j]));
                else if(most <= .001f) oldYaw = 0;

                for(var side = 0; side < 2; side++) spots[side] = root.Position + Vector3.Transform(spots[side] * root.Scale, root.Rotation);
                body.Put(now, moves[..BodyReach.TurnFor(new(rig, now, root), spots, weights, lean, dt, ref yaw, moves)]);
                for(var b = 0; b < Shown.Length; b++) replays[b].Frame(body.At(before, Shown[b]), body.At(now, Shown[b]));
            }
            foreach(var replay in replays) replay.Check();
        }
    }

    /// <summary>Turned for a hand by three angles in the body's heading, then bent at the waist till the shoulder reaches: each joint its share.</summary>
    [Fixture]
    private static void TurnedAndBent() {
        float[] shares = [.4f, .35f, .25f, -.3f];
        var fromTo = Headless.Kind("PlainMath")!.GetMethod("FromTo", Headless.Any)!.CreateDelegate<Func<Vector3, Vector3, Quaternion>>();
        foreach(var size in new[] { 1f, .55f }) foreach(var outward in new[] { 1f, -1f }) foreach(var fps in Rates) {
            var body = new MadeBody(size);
            var rig = ReachRig.Prepare(body.Rig);
            var replays = Array.ConvertAll(Shown, bone => new Replay($"{bone} turned and bent, way {outward}, size {size}, {fps} fps", 1, .25f));
            var bentMost = 0f;
            var moves = new ReachMove[4];
            for(var i = 0; i < 4 * fps; i++) {
                var t = i / (float)fps;
                body.Move(t);
                var (before, now) = ((MotionTransform[])body.Model.Clone(), (MotionTransform[])body.Model.Clone());
                var heading = MadeBody.Degrees(Y, 40 * MathF.Sin(t));
                var by = new Vector3(.5f * MathF.Sin(1.3f * t), .4f * MathF.Sin(2.1f * t), .3f * MathF.Sin(1.7f * t));
                for(var j = 0; j < 3; j++) {
                    var part = by * TwistShare[j];
                    var turn = Quaternion.CreateFromAxisAngle(Y, -outward * part.X) * Quaternion.CreateFromAxisAngle(X, part.Y) * Quaternion.CreateFromAxisAngle(Z, -outward * part.Z);
                    MadeBody.Turn(body.Rig, before, body.Bone(Back[j]), Quaternion.Normalize(heading * turn * Quaternion.Inverse(heading)));
                }
                body.Put(now, moves[..BodyReach.TurnBack(new(rig, now, MotionTransform.Identity), heading, new(-outward * by.X, by.Y, -outward * by.Z), TwistShare, moves)]);

                // (how far the shoulder's to come down for something low: the first angle that's enough, 45 degrees at most)
                Vector3[] joints = Array.ConvertAll(Back, bone => before[body.Bone(bone)].Position);
                var left = SafeNormal(before[body.Bone("j_asi_a_l")].Position - before[body.Bone("j_asi_a_r")].Position, X);
                var shoulder = before[body.Bone(outward > 0 ? "j_ude_a_l" : "j_ude_a_r")].Position;
                var target = size * new Vector3(outward * .05f, .75f + .4f * MathF.Sin(1.1f * t), .5f + .15f * MathF.Sin(1.9f * t));
                float reach = .5f * size, angle = 0, bendMost = 45f * MathF.PI / 180f;
                if(Vector3.Distance(shoulder, target) > reach) {
                    angle = bendMost;
                    if(Vector3.Distance(BendPoint(joints, left, shoulder, bendMost), target) <= reach) {
                        float lo = 0f, hi = bendMost;
                        for(var step = 0; step < 10; step++) {
                            var mid = (lo + hi) * 0.5f;
                            if(Vector3.Distance(BendPoint(joints, left, shoulder, mid), target) > reach) lo = mid; else hi = mid;
                        }
                        angle = hi;
                    }
                }
                var pitch = BodyReach.PitchForReach(joints, shares.AsSpan(0, 3), left, shoulder, target, reach, bendMost);
                Require(MathF.Abs(pitch - angle) < 1e-5f, $"bent {pitch} for {angle}");
                bentMost = MathF.Max(bentMost, pitch);
                for(var j = 0; j < 3; j++) MadeBody.Turn(body.Rig, before, body.Bone(Back[j]), Quaternion.CreateFromAxisAngle(left, angle * shares[j]));
                MadeBody.Turn(body.Rig, before, body.Bone("j_kubi"), Quaternion.CreateFromAxisAngle(left, -angle * .3f));
                body.Put(now, moves[..BodyReach.TurnBack(new(rig, now, MotionTransform.Identity), fromTo(X, left), new(0, pitch, 0), shares, moves)]);
                for(var b = 0; b < Shown.Length; b++) replays[b].Frame(body.At(before, Shown[b]), body.At(now, Shown[b]));
            }
            Require(bentMost > .5f, "it had to bend");
            foreach(var replay in replays) replay.Check();
        }

        Vector3 BendPoint(Vector3[] joints, Vector3 axis, Vector3 point, float angle) {
            var at = new Vector3[3];
            for(var j = 0; j < 3; j++) at[j] = joints[j];
            for(var j = 0; j < 3; j++) {
                var turn = Quaternion.CreateFromAxisAngle(axis, angle * shares[j]);
                point = at[j] + Vector3.Transform(point - at[j], turn);
                for(var k = j + 1; k < 3; k++) at[k] = at[j] + Vector3.Transform(at[k] - at[j], turn);
            }
            return point;
        }
    }

    /// <summary>The head given back what the body's turn took from it, half by the neck: past the 80 degrees it may, and coming in.</summary>
    [Fixture]
    private static void HeadOnItsTarget() {
        foreach(var size in new[] { 1f, .55f }) foreach(var way in new[] { 1f, -1f }) foreach(var fps in Rates) {
            var body = new MadeBody(size);
            var replays = Array.ConvertAll(new[] { "j_kubi", "j_kao" }, bone => (Bone: bone, Replay: new Replay($"{bone} kept, way {way}, size {size}, {fps} fps", 1, .25f)));
            for(var i = 0; i < 4 * fps; i++) {
                var t = i / (float)fps;
                body.Move(t);
                var (before, now) = ((MotionTransform[])body.Model.Clone(), (MotionTransform[])body.Model.Clone());
                var was = MadeBody.Degrees(Y, way * 110 * MathF.Sin(1.3f * t)) * MadeBody.Degrees(X, 40 * MathF.Sin(2.1f * t)) * body.Way("j_kao");
                var weight = Math.Clamp(.5f + .8f * MathF.Sin(1.1f * t), 0, 1);
                var (neck, head) = (body.Bone("j_kubi"), body.Bone("j_kao"));
                var back = Quaternion.Normalize(was * Quaternion.Inverse(before[head].Rotation));
                if(back.W < 0) back = new Quaternion(-back.X, -back.Y, -back.Z, -back.W);
                var angle = 2f * MathF.Acos(Math.Clamp(back.W, -1f, 1f));
                const float most = 80f * MathF.PI / 180f;
                if(angle >= 0.003f) {
                    if(angle > most) back = Quaternion.Slerp(Quaternion.Identity, back, most / angle);
                    back = Quaternion.Slerp(Quaternion.Identity, back, weight);
                    var want = Quaternion.Normalize(back * before[head].Rotation);
                    MadeBody.Turn(body.Rig, before, neck, Quaternion.Slerp(Quaternion.Identity, back, 0.5f));
                    MadeBody.Turn(body.Rig, before, head, Quaternion.Normalize(want * Quaternion.Inverse(before[head].Rotation)));
                }
                var kept = HeadSolver.Keep(new(now[neck].Position, now[head].Position, default, Quaternion.Identity, now[neck].Rotation, now[head].Rotation, Quaternion.Identity, Quaternion.Identity), was, weight, most);
                Require(kept.Found, "the head's kept");
                body.Put(now, [new(neck, default, kept.NeckDelta), new(head, default, kept.HeadDelta)]);
                foreach(var (bone, replay) in replays) replay.Frame(body.At(before, bone), body.At(now, bone));
            }
            foreach(var (_, replay) in replays) replay.Check();
        }
    }
}
