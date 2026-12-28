using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy.Tests;

// What the plugin worked out itself before APE did (source/Leash.cs, CarryPoser.cs): the old sums, kept here only to compare with.
internal static unsafe partial class Program {
    private static T Handed<T>(string part, string method) where T : Delegate {
        var of = h.Its(part);
        return of.GetType().GetMethod(method, Headless.Any)!.CreateDelegate<T>(of);
    }

    /// <summary>A body's bones as they are now, turned the way Skeletons.RotateSubtree does.</summary>
    private sealed class OldPose {
        internal readonly hkQsTransformf[] Bones;
        private readonly int[] parents;
        private readonly string[] names;

        internal OldPose(Figure f) {
            var pose = f.Pose;
            Bones = new Span<hkQsTransformf>(pose->ModelPose.Data, pose->ModelPose.Length).ToArray();
            parents = Enumerable.Range(0, Bones.Length).Select(i => (int)pose->Skeleton->ParentIndices[i]).ToArray();
            names = Enumerable.Range(0, Bones.Length).Select(i => pose->Skeleton->Bones[i].Name.String!).ToArray();
        }

        internal int Of(string bone) => Array.IndexOf(names, bone);
        internal Vector3 At(string bone) => Position(Bones[Of(bone)]);
        internal Quaternion TurnOf(string bone) => Turn(Bones[Of(bone)]);

        internal void Rotate(string root, Vector3 pivot, Quaternion turn) {
            var from = Of(root);
            for(var i = from; i < Bones.Length; i++) {
                var up = i;
                while(up > from) up = parents[up];
                if(up != from) continue;
                var at = pivot + Vector3.Transform(Position(Bones[i]) - pivot, turn);
                var bone = Figure.Bone(at, Quaternion.Normalize(turn * Turn(Bones[i])));
                bone.Scale = Bones[i].Scale;
                Bones[i] = bone;
            }
        }

        /// <summary>The furthest any of these bones is from where the figure has it (mm), and the most it's turned otherwise (degrees).</summary>
        internal (float Mm, float Degrees) Off(Figure f, Func<string, bool>? which = null) {
            float far = 0, turned = 0;
            for(var i = 0; i < Bones.Length; i++) {
                if(which != null && !which(names[i])) continue;
                var now = f.Pose->ModelPose.Data[i];
                far = MathF.Max(far, 1000 * Vector3.Distance(Position(now), Position(Bones[i])));
                turned = MathF.Max(turned, Between(Turn(now), Turn(Bones[i])));
                if(!float.IsFinite(Position(now).LengthSquared() + Turn(now).LengthSquared())) far = float.PositiveInfinity;
            }
            return (far, turned);
        }
    }

    // (by the chord: an arc cosine can't tell a turn under .03 degrees from none)
    private static float Between(Quaternion a, Quaternion b) {
        if(Quaternion.Dot(a, b) < 0) b = -b;
        return 4 * MathF.Asin(MathF.Min(1, (a - b).Length() / 2)) * 180 / MathF.PI;
    }

    private static Quaternion OldFromTo(Vector3 from, Vector3 to) {
        from = Vector3.Normalize(from); to = Vector3.Normalize(to);
        var dot = Vector3.Dot(from, to);
        if(dot > 0.99999f) return Quaternion.Identity;
        var cross = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(cross.X, cross.Y, cross.Z, 1 + dot));
    }

    private static void OldBend(OldPose p, Vector3 toward, float degrees, float headBack, float hang) {
        Vector3 waistAt = p.At("j_sebo_a"), up = p.At("j_kubi") - waistAt, to = toward - waistAt;
        if(up.LengthSquared() < 1e-6f || to.LengthSquared() < 1e-6f) return;
        var axis = Vector3.Cross(Vector3.Normalize(up), Vector3.Normalize(to));
        if(axis.LengthSquared() < 1e-8f) return;
        axis = Vector3.Normalize(axis);
        var most = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(up), Vector3.Normalize(to)), -1, 1));
        var angle = MathF.Min(most, MathF.Max(degrees, 0) * MathF.PI / 180);
        Quaternion[] was = [p.TurnOf("j_ude_a_l"), p.TurnOf("j_ude_a_r")];
        foreach(var (name, share) in new[] { ("j_sebo_a", 0.35f), ("j_sebo_b", 0.3f), ("j_sebo_c", 0.2f), ("j_kubi", 0.15f) })
            if(p.Of(name) >= 0) p.Rotate(name, p.At(name), Quaternion.CreateFromAxisAngle(axis, angle * share));
        if(headBack > 0) p.Rotate("j_kao", p.At("j_kao"), Quaternion.CreateFromAxisAngle(axis, -angle * Math.Clamp(headBack, 0, 1)));
        if(hang <= 0) return;
        for(var side = 0; side < 2; side++) {
            var upper = side == 0 ? "j_ude_a_l" : "j_ude_a_r";
            p.Rotate(upper, p.At(upper), Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(was[side] * Quaternion.Inverse(p.TurnOf(upper))), hang));
        }
    }

    private static void LeashBends() {
        float far = 0, turned = 0, straight = 0, least = float.PositiveInfinity;
        var cases = 0;
        foreach(var size in new[] { .6f, 1f, 1.4f }) {
            var two = new Two(size);
            var bend = Handed<Action<nint, Vector3, float, bool>>("leashArms", "BendBody");
            foreach(var (head, hang) in new[] { (0f, .5f), (.5f, 1f), (1f, 0f) }) {
                h["LeashBendHead"] = head;
                h["LeashBendArmsHang"] = hang;
                foreach(var toward in new Vector3[] { new(0, 1, .5f), new(.6f, .8f, .2f), new(-.6f, 1.6f, .2f), new(.1f, .5f, -.7f), new(0, .99f, 1.5f) })
                    foreach(var degrees in new[] { 0f, 8f, 80f, 170f })
                        foreach(var lame in new[] { false, true }) {
                            OldPose old = null!;
                            two.Go(1, t => {
                                if(lame) t.Mine.Unreadable("j_asi_d_l");
                                old = new(t.Mine);
                                OldBend(old, toward * size, degrees, head, hang);
                                bend(Me.Address, Here + toward * size, degrees, false);
                            });
                            var off = old.Off(two.Mine, b => !lame || b != "j_asi_d_l");
                            (far, turned) = (MathF.Max(far, off.Mm), MathF.Max(turned, off.Degrees));
                            if(degrees >= 8) least = MathF.Min(least, Between(two.Mine.TurnOf("j_kubi"), OldNeck(two)));
                            two.Go(1, t => { old = new(t.Mine); bend(Me.Address, default, 0, true); });
                            straight = MathF.Max(straight, old.Off(two.Mine).Mm);
                            cases++;
                        }
            }
            // (straight up, where the back already points: nothing to turn about)
            two.Go(1, t => {
                var up = t.Mine.At("j_kubi") - t.Mine.At("j_sebo_a");
                var old = new OldPose(t.Mine);
                bend(Me.Address, t.Mine.At("j_kubi") + up, 40, false);
                straight = MathF.Max(straight, old.Off(t.Mine).Mm);
            });
        }
        Check($"bent toward a pull as before, {cases} ways", far < .01f && turned < .01f && least > 5, $"{far} mm, {turned} degrees, the neck turned {least} at least");
        Check("...and straight again when it's let go", straight < 1e-3f, $"{straight} mm");

        static Quaternion OldNeck(Two two) { two.Theirs.Stand(); return two.Theirs.TurnOf("j_kubi"); }
    }

    // (minions and monsters: fewer bones in the back, some without the hips' own)
    private static void LeashBendsCreatures() {
        foreach(var (what, without) in new (string, string[])[] {
            ("with three bones in the back", []), ("with two", ["j_sebo_b"]), ("with the other two", ["j_sebo_c"]), ("with one", ["j_sebo_b", "j_sebo_c"]),
            ("without n_hara", ["n_hara"]), ("with one, without n_hara", ["n_hara", "j_sebo_b", "j_sebo_c"]) }) {
            float far = 0, turned = 0, least = float.PositiveInfinity;
            foreach(var size in new[] { .3f, 1f, 2.5f }) {
                var two = new Two(size, without: without);
                var bend = Handed<Action<nint, Vector3, float, bool>>("leashArms", "BendBody");
                foreach(var (head, hang) in new[] { (0f, .5f), (.5f, 1f) }) {
                    h["LeashBendHead"] = head;
                    h["LeashBendArmsHang"] = hang;
                    foreach(var toward in new Vector3[] { new(0, 1, .5f), new(.6f, .8f, .2f), new(.1f, .5f, -.7f) })
                        foreach(var degrees in new[] { 8f, 80f }) {
                            OldPose old = null!;
                            Quaternion neck = default;
                            two.Go(1, t => {
                                neck = t.Mine.TurnOf("j_kubi");
                                old = new(t.Mine);
                                OldBend(old, toward * size, degrees, head, hang);
                                bend(Me.Address, Here + toward * size, degrees, false);
                            });
                            var off = old.Off(two.Mine);
                            (far, turned) = (MathF.Max(far, off.Mm), MathF.Max(turned, off.Degrees));
                            least = MathF.Min(least, Between(two.Mine.TurnOf("j_kubi"), neck));
                        }
                }
            }
            Check($"a creature {what} bends toward a pull as before", far < .02f && turned < .01f && least > 3, $"{far} mm, {turned} degrees, the neck turned {least} at least");
        }
    }

    private static void LeashAllocates() {
        var two = new Two();
        var bend = Handed<Action<nint, Vector3, float, bool>>("leashArms", "BendBody");
        var cuff = Handed<Action<nint, float, bool, bool>>("leashArms", "CuffArms");
        var bytes = new long[2];
        var aim = Here + new Vector3(.2f, 1, .5f);
        two.Go(80, t => {
            var before = GC.GetAllocatedBytesForCurrentThread();
            bend(Me.Address, aim, 40, false);
            var bent = GC.GetAllocatedBytesForCurrentThread();
            cuff(Me.Address, 1, true, false);
            var cuffed = GC.GetAllocatedBytesForCurrentThread();
            if(t.Frame < 40) return;
            bytes[0] += bent - before;
            bytes[1] += cuffed - bent;
        });
        // (what's left: the shared notes of what was posed go through a set as an IEnumerable)
        Check("a bend and cuffs make no scratch of their own", bytes.Max() / 40 <= 160, $"{string.Join(", ", bytes.Select(b => b / 40))} bytes a frame");
    }

    private delegate void CarryArms(nint actor, float weight, bool done, bool onlyClipArm, nint reachTo, float reach);

    private static void LeashCarried() {
        static float Tan(float degrees) => MathF.Tan(Math.Clamp(degrees, -85f, 85f) * MathF.PI / 180);
        foreach(var (what, upperOut, upperForward, foreIn, foreUp, most) in new[] {
            ("as set", 21.2f, 15.6f, 8.4f, 6.2f, .05f), ("arms out", 60f, 0f, 60f, 40f, .05f), ("across the body", -20f, 30f, -30f, -20f, .05f),
            // (the forearm all but on from the upper arm: APE leaves a millimetre of bend in a straight arm)
            ("straight down ahead", 0f, 45f, 0f, -45.1f, 25f) }) {
            float far = 0, wrists = 0, turned = 0, half = 0, straight = 0;
            foreach(var size in new[] { .6f, 1f, 1.4f }) {
                var two = new Two(size);
                (h["CarryUpperOut"], h["CarryUpperForward"], h["CarryForeIn"], h["CarryForeUp"]) = (upperOut, upperForward, foreIn, foreUp);
                var carry = Handed<CarryArms>("leashArms", "PoseCarryArms");
                foreach(var weight in new[] { 1f, .5f }) {
                    OldPose start = null!, old = null!;
                    two.Go(1, t => {
                        start = new(t.Mine);
                        old = new(t.Mine);
                        for(var side = 0; side < 2; side++) {
                            var s = side == 0 ? "l" : "r";
                            var outward = side == 0 ? 1f : -1f;
                            string upper = "j_ude_a_" + s, fore = "j_ude_b_" + s, hand = "j_te_" + s;
                            old.Rotate(upper, old.At(upper), OldFromTo(old.At(fore) - old.At(upper), new(outward * Tan(upperOut), -1f, Tan(upperForward))));
                            old.Rotate(fore, old.At(fore), OldFromTo(old.At(hand) - old.At(fore), new(-outward * Tan(foreIn), Tan(foreUp), 1f)));
                        }
                        carry(Me.Address, weight, false, false, 0, 0);
                    });
                    if(weight < 1) {
                        // (halfway: the model lerp it always had)
                        foreach(var bone in new[] { "j_ude_b_l", "j_ude_b_r", "j_te_l", "j_te_r" })
                            half = MathF.Max(half, 1000 * Vector3.Distance(two.Mine.At(bone) - Here, Vector3.Lerp(start.At(bone), old.At(bone), weight)));
                        two.Go(1, t => { old = new(t.Mine); carry(Me.Address, 0, true, false, 0, 0); });
                        straight = MathF.Max(straight, old.Off(two.Mine).Mm);
                        continue;
                    }
                    var elbow = old.Off(two.Mine, b => b.StartsWith("j_ude_"));
                    (far, turned) = (MathF.Max(far, elbow.Mm), MathF.Max(turned, elbow.Degrees));
                    wrists = MathF.Max(wrists, old.Off(two.Mine, b => b.StartsWith("j_te_")).Mm);
                }
            }
            Console.WriteLine($"     a carried leash, {what}: elbow {far:F3} mm, wrist {wrists:F3} mm, arm turned {turned:F3} degrees, halfway {half:F3} mm");
            Check($"the arms carrying a leash as before, {what}", far < most && wrists < MathF.Max(.05f, most / 10) && half < most && straight < 1e-3f && (most > 1 || turned < .05f),
                $"elbow {far} mm, wrist {wrists} mm, turned {turned}, halfway {half} mm, let go {straight} mm");
        }
    }

    // ---------------------------------------------------------------- one carried by another

    private static void Carries(bool show) {
        var kinds = (bool[])Headless.Kind("CarryData")!.GetField("ByGrab", Headless.Any)!.GetValue(null)!;
        foreach(var (mine, theirs) in new[] { (1f, 1f), (1.3f, .75f), (.75f, 1.2f) })
            for(var kind = 0; kind < kinds.Length; kind++) {
                var two = new Two(mine, theirs);
                // (what hangs starts again after half a second unseen: a busy machine paused that long, and the numbers were others)
                ((System.Diagnostics.Stopwatch)h.Get("clock")!).Stop();
                bits = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
                var drag = kind == 6;
                object? fit = null;
                if(kinds[kind]) {
                    fit = Headless.New("CarryFit", ("Kind", kind));
                    // (the carrier's two on the other's back and thigh, the other's on the carrier's shoulders)
                    (string Joint, Vector3 At, Vector3 Out)[] spots = [("j_sebo_b", new(.09f, .02f, -.06f), new(.4f, 0, -.9f)), ("j_asi_a_l", new(.02f, -.2f, -.08f), new(0, -.2f, -1)),
                        ("j_sebo_c", new(.12f, .1f, .02f), new(.3f, .9f, 0)), ("j_sebo_c", new(-.12f, .1f, -.05f), new(-.3f, .5f, -.8f))];
                    for(var i = 0; i < 4; i++) {
                        ((string[])Headless.Field(fit.GetType(), "Joint")!.GetValue(fit)!)[i] = spots[i].Joint;
                        ((Vector3[])Headless.Field(fit.GetType(), "At")!.GetValue(fit)!)[i] = spots[i].At * (i < 2 ? theirs : mine);
                        ((Vector3[])Headless.Field(fit.GetType(), "Out")!.GetValue(fit)!)[i] = Vector3.Normalize(spots[i].Out);
                    }
                }
                foreach(var weight in new[] { .5f, 1f }) {
                    two.Go(20, t => {
                        h.Going("Carries", "no such field", (object)new object?[] { Me.Address, Pal.Address, kind, weight, .4f, mine, drag, At(.1f, .15f, -.6f), Quaternion.CreateFromYawPitchRoll(.3f, -1.4f, 0), true, fit });
                        h.Call("carryPoser.ApplyCarry");
                    });
                    string Arms(Figure f) => string.Join(" ", new[] { "l", "r" }.Select(s => $"{N(f.At("j_ude_b_" + s) - Here)} {N(f.At("j_te_" + s) - Here)} {N(f.At("j_naka_a_" + s) - Here)}"));
                    said.Add($"carried way {kind}, {mine} and {theirs}, by {weight} | {N(two.Theirs.At("n_hara") - Here)} {Arms(two.Mine)} / {Arms(two.Theirs)}");
                }
                if(show) said.Add($"carried way {kind}, {mine} and {theirs} | bits {Convert.ToHexString(bits.GetHashAndReset())[..16]}");
            }
        h.Going("Carries", "no such field");
    }
}
