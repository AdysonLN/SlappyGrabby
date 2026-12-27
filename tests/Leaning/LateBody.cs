using System;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

// A body moved late in the frame (source/ReceiverClimax.cs, source/SoloClimax.cs): what it stands on and holds stays where it was, and what
// somebody else has of it isn't moved.
//   dotnet run -- late <dll> <new file> [fps]   every bone of every frame of what's below, for "against" (Frames.cs)
internal static unsafe partial class Program {
    private static readonly string[] Feet = ["j_asi_d_l", "j_asi_d_r"], Knees = ["j_asi_b_l", "j_asi_b_r"], Hands = ["j_te_l", "j_te_r"], Head = ["j_kao"], Back = ["j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kao"];

    /// <summary>Someone posed anew each frame, then moved: how far the bones watched go from where they were before that (m).</summary>
    private static float[] Moved(Two two, bool alone, object?[] hands, Action<Two>? pose, string[][] watch, Action<Two>? seen = null) {
        double Time(string of) => Convert.ToDouble(Headless.Kind("ClimaxTimes")!.GetField(of, Headless.Any)!.GetRawConstantValue());
        double build = Time("SoloBuild"), length = Time("ReceiverLength"), all = alone ? Time("SoloLength") : length;
        var far = new float[watch.Length];
        var start = two.Frame;
        two.Go((int)(all / Dt), t => {
            pose?.Invoke(t);
            var was = watch.Select(some => some.Select(t.Mine.At).ToArray()).ToArray();
            var at = (t.Frame - start) * (double)Dt;
            if(alone) h.Call("SoloBuildBody", Me.Address, hands, at);
            var coming = alone ? at - build : at;
            if(coming >= 0 && coming < length) h.Call("ReceiverBody", Me.Address, hands, coming, false);
            for(var i = 0; i < far.Length; i++)
                for(var j = 0; j < watch[i].Length; j++) {
                    var by = Vector3.Distance(was[i][j], t.Mine.At(watch[i][j]));
                    if(!(by <= far[i])) far[i] = by;
                }
            seen?.Invoke(t);
        });
        return far;
    }

    private static object?[] Empty => (object?[])Array.CreateInstance(Headless.Kind("HandHold")!, 2);

    /// <summary>A pose of their own: the knees from straight to well bent, the arms any way, all of it breathing a little.</summary>
    private static Action<Two> Posed(int seed, float bent, float lying = 0) {
        var random = new Random(seed);
        float R(float most) => most * (2 * random.NextSingle() - 1);
        var turns = new[] { "j_sebo_a", "j_sebo_b", "j_kubi", "j_ude_a_l", "j_ude_a_r", "j_ude_b_l", "j_ude_b_r", "j_asi_a_l", "j_asi_a_r" }
            .Select(bone => (bone, axis: Vector3.Normalize(new(R(1), R(1), R(1.01f))), by: bone.StartsWith("j_ude_a_") ? .7f : .12f, pace: 1 + R(.6f))).ToArray();
        return t => {
            foreach(var (bone, axis, by, pace) in turns) t.Mine.Turn(bone, Quaternion.CreateFromAxisAngle(axis, by + .04f * MathF.Sin(pace * t.Time)));
            // (no arm so straight that the shoulder can take the hand along)
            foreach(var s in "lr") t.Mine.Turn("j_ude_b_" + s, Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(t.Mine.At("j_te_" + s) - t.Mine.At("j_ude_b_" + s), Vector3.UnitZ)), .9f));
            foreach(var (side, more) in new[] { ('l', .06f), ('r', -.03f) }) {
                var knee = bent + more * MathF.Min(1, bent * 5);
                t.Mine.Turn("j_asi_a_" + side, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -knee));
                t.Mine.Turn("j_asi_b_" + side, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2 * knee));
            }
            if(lying != 0) t.Mine.Turn("n_hara", Quaternion.CreateFromAxisAngle(Vector3.UnitX, lying * MathF.PI / 180));
        };
    }

    private static void LateBody() {
        // (nothing of theirs is anybody else's)
        float feet = 0, hands = 0, head = 0;
        var n = 0;
        foreach(var size in new[] { .84f, 1, 1.16f })
            foreach(var bent in new[] { -.04f, 0f, .05f, .15f, .4f }) {
                foreach(var alone in new[] { false, true }) {
                    // (every third one lying, on their back or their front)
                    var lying = n % 3 == 2 ? n % 2 == 0 ? -90 : 90 : 0;
                    Scene($"{(alone ? "alone" : "coming")}, size {size:0.00}, bent {bent:0.00}, lying {lying}");
                    var far = Moved(new(size, 1), alone, Empty, Posed(n, bent, lying), [Feet, alone ? Feet : Hands, Head]);
                    (feet, hands, head) = (MathF.Max(feet, far[0]), MathF.Max(hands, far[1]), MathF.Max(head, far[2]));
                }
                n++;
            }
        Check("moved late, the feet and free hands stay where they were", feet < .0001f && hands < .0001f && head > .04f, $"feet {feet * 1000:0.00} mm, hands {hands * 1000:0.00} mm, the head {head * 1000:0} mm");

        // (a finger of their own in them)
        Scene("a hand on their own hips");
        var own = Empty;
        own[1] = Headless.New("HandHold", ("Side", 1), ("Actor", Me.Address), ("Zone", -1), ("Finger", true));
        var kept = 0f;
        foreach(var alone in new[] { false, true }) kept = MathF.Max(kept, Moved(new(), alone, own, Posed(3, .1f), [Feet])[0]);
        Check("...with a hand going along with the hips too", kept < .0001f, $"{kept * 1000:0.00} mm");

        // (a hand on the other one - or stroking them, which is somebody else's to bring back)
        foreach(var stroking in new[] { false, true }) {
            Scene(stroking ? "a hand stroking the other one" : "a hand on the other one");
            var on = Empty;
            on[0] = Headless.New("HandHold", ("Side", 0), ("Actor", Pal.Address), ("Zone", -1), ("Stroking", stroking));
            var off = new[] { false, true }.Select(alone => Moved(new(), alone, on, Posed(3, .1f), [["j_te_l"]])[0]).ToArray();
            Check(stroking ? "a stroking hand is left to its strokes" : "a hand on somebody else stays on them", stroking ? off.Min() > .01f : off.Max() < .0001f, $"{off[0] * 1000:0.00} and {off[1] * 1000:0.00} mm");
        }

        // (their mouth on a spot)
        foreach(var share in new[] { .5f, 1f }) {
            Scene($"a mouth on a spot, {share:0.0} of the way");
            Vector3 lips = default;
            float mouth = 0, hips = 0;
            foreach(var alone in new[] { false, true }) {
                void Leant(Two t) {
                    var off = lips == default || t.Frame == 0 ? 0 : Vector3.Distance(lips, t.Mine.Lip());
                    mouth = MathF.Max(mouth, off);
                }
                var two = new Two();
                var far = Moved(two, alone, Empty, t => { t.Lean(new(At(.05f, 1.35f, .3f), -Vector3.UnitZ, share, Legs: false)); lips = t.Mine.Lip(); }, [Head, ["j_kosi"], Feet], seen: Leant);
                hips = MathF.Max(hips, alone ? 0 : far[1]);
            }
            Check($"{share * 100:0}% on a spot, the mouth stays there and the hips still go", share < 1 ? mouth is > .01f and < .06f : mouth < .001f && hips > .015f, $"the mouth {mouth * 1000:0.00} mm, the hips {hips * 1000:0.0} mm");
        }

        // (one carried by the other)
        foreach(var weight in new[] { .5f, 1f }) {
            Scene($"carrying, {weight:0.0} of the way");
            var far = Moved(new(), false, Empty, _ => {
                h.Going("Carries", "no such field", (object)new object?[] { Me.Address, Pal.Address, 0, weight, .4f, 1f, false, Vector3.Zero, Quaternion.Identity, false, null });
                h.Call("carryPoser.ApplyCarry");
            }, [["j_kosi"], Back]);
            h.Going("Carries", "no such field");
            h.Call("scene.BeginCarryPose");
            Check($"carrying somebody, {weight * 100:0}% of the way", weight < 1 ? far[0] is > .005f and < .02f : MathF.Max(far[0], far[1]) < .0005f, $"the hips {far[0] * 1000:0.00} mm, the back {far[1] * 1000:0.00} mm");
        }

        // (down on their knees)
        foreach(var level in new[] { 1.1f, 1.4f, 2f }) {
            Scene($"on their knees, {level:0.0}");
            var two = new Two();
            Crouch(level);
            void Down(Two t) => h.Call("stances.LegsByHand", t.Mine.Address, level, false);
            two.Go(3 * (int)(1 / Dt), Down);
            var far = Moved(two, false, Empty, Down, [Feet, Knees]);
            var solo = Moved(two, true, Empty, Down, [Feet, Knees]);
            Check($"on their knees ({level:0.0}), knees and feet stay down", MathF.Max(far[0], solo[0]) < .0005f && MathF.Max(far[1], solo[1]) < .001f,
                $"feet {far[0] * 1000:0.00} and {solo[0] * 1000:0.00} mm, knees {far[1] * 1000:0.00} and {solo[1] * 1000:0.00} mm");
        }
    }
}
