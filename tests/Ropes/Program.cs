using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

// A leash's sums on plain points: how much of it hangs free, laid out between its ends, relaxed frame by frame, kept off a body and the ground
// (ShortenLeash, LayOutLeash, RelaxLeash of LeashRopes, source/Leash.cs). They're asked of the built dll by name (tests/Contracts/Headless.cs), one after
// another as PoseLeash does. numbers.txt has where the points of some scenes are: a faster way has to end up within a tenth of a millimetre of it.
//   dotnet run            today's Debug build
//   dotnet run -- show    the same, and what was measured in every check
//   dotnet run -- write   numbers.txt anew: only for a new scene, or a rope that's meant to hang otherwise
internal static class Program {
    private static int failed;
    private static bool show;

    private static int Main(string[] args) {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(string[] args) {
        show = args is ["show"];
        Rope.Reach(Headless.Start());
        if(args is ["write"]) { File.WriteAllLines(Numbers, Scenes().Select(s => $"{s.Name} | {string.Join(" ", s.At.Select(N))}")); return 0; }
        LaidOut();
        Standing();
        PulledTight();
        Moving();
        OffBodies();
        OnTheGround();
        AsWrittenDown();
        Garbage();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string saw = "") {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{((ok && !show) || saw == "" ? "" : $": {saw}")}");
        if(!ok) failed++;
    }
    private static string Mm(float metres) => FormattableString.Invariant($"{metres * 1000:0.####} mm");

    private static readonly string[] Types = ["chain", "leather", "thin", "retract", "nipple", "cuffs", "plug", "cockring"];
    private static readonly Vector3 Neck = new(10, 1.4f, 5);
    /// <summary>What a check allows: a reel's cord is only 3% longer than the way, and comes to its length slowest.</summary>
    private static float Allowed(string type, float others, float reel) => type == "retract" ? reel : others;

    private static Vector3 OnLine(Vector3 p, Vector3 a, Vector3 b) => a + (b - a) * Math.Clamp(Vector3.Dot(p - a, b - a) / (b - a).LengthSquared(), 0, 1);
    private static float Beside(Vector3 p, Vector3 a, Vector3 b) => Vector3.Distance(p, OnLine(p, a, b));
    private static float Under(Vector3 p, Vector3 a, Vector3 b) => OnLine(p, a, b).Y - p.Y;

    // ---------------------------------------------------------------- laid out

    private static void LaidOut() {
        var hand = Neck + new Vector3(.3f, -.4f, .6f);
        foreach(var type in Types) {
            var rope = new Rope(type);
            rope.Lay(Neck, hand);
            Check($"{type}: laid out, its ends are where they go", rope.OffPins() == 0 && rope.Finite, Mm(rope.OffPins()));
            // (a line with a little sag, whatever its length: the first frame's rounds bring that)
            float off = rope.Free.Max(i => Beside(rope.At[i], Neck, hand)), least = rope.Free.Min(i => Under(rope.At[i], Neck, hand));
            Check($"{type}: ...the rest along the line between them, at most 5 cm under it", off <= .0501f && least >= 0, $"{Mm(off)} off it, {Mm(least)} under it");
        }
        var chain = new Rope("chain");
        chain.Lay(Neck, Neck + new Vector3(0, 0, .9f));
        var steps = Enumerable.Range(0, 15).Select(i => chain.At[i + 1].Z - chain.At[i].Z).ToArray();
        Check("chain: ...evenly from one end to the other", steps.All(s => MathF.Abs(s - .06f) < .00001f), string.Join(" ", steps));
        foreach(var (length, free) in new[] { (1f, 15), (.7f, 11), (.5f, 8), (.3f, 5), (.1f, 5) }) {   // (somebody else's: no shorter than 0.3)
            chain = new Rope("chain") { Length = length };
            chain.Lay(Neck, hand);
            Check(FormattableString.Invariant($"chain: {length} of its length asked for, {free} links hang free"), chain.Hangs == free, $"{chain.Hangs}");
        }
    }

    // ---------------------------------------------------------------- ends that stand

    private static void Standing() {
        var hand = Neck + new Vector3(.1f, -.3f, .5f);
        foreach(var type in Types) foreach(var length in type == "retract" ? new[] { 1f } : [1f, .8f]) {
            var rope = new Rope(type) { Length = length };
            var what = $"{type}{(length < 1 ? ", four fifths of it" : "")}";
            rope.Step(Neck, hand);
            var first = rope.Stretch();
            for(var i = 0; i < 400; i++) rope.Step(Neck, hand);
            Check($"{what}: as long as asked, nearly so after one frame", first < .05f && rope.Stretch() < Allowed(type, .008f, .04f), $"{first}, then {rope.Stretch()}");
            var least = rope.Free.Min(i => Under(rope.At[i], Neck, hand));
            Check($"{what}: ...its slack hangs down, every point of it", least > Allowed(type, .02f, .005f), Mm(least));
            Check($"{what}: ...held at its ends, and at rest", rope.OffPins() == 0 && rope.Finite && rope.Moved < .00003f, Mm(rope.Moved));
        }
    }

    private static void PulledTight() {
        foreach(var type in Types) {
            var rope = new Rope(type);
            var (near, far) = type == "retract" ? (2.9f, 3.2f) : (1f, 1.36f);   // (a reel gives 3 m)
            var way = Vector3.Normalize(new(.2f, -.2f, 1));
            var hand = Neck + way * far;
            for(var i = 0; i < 60; i++) rope.Step(Neck, Neck + way * near);
            for(var i = 0; i < 60; i++) rope.Step(Neck, hand);
            Check($"{type}: its ends further apart than it's long: held at both", rope.OffPins() == 0 && rope.Finite && rope.Tight() > 1.03f, $"{Mm(rope.OffPins())}, {rope.Tight()}");
            var under = rope.Free.Max(i => Under(rope.At[i], Neck, hand));
            // (one straight chain is laid out straight. As it is today those with two ends, a plug or a ring go through the rounds all the same)
            if(type is "nipple" or "cuffs" or "plug" or "cockring") Check($"{type}: ...hardly any slack", under < .025f, Mm(under));
            else Check($"{type}: ...straight, every link as long as the others", rope.Free.Max(i => Beside(rope.At[i], Neck, hand)) < .00001f && MathF.Abs(rope.Stretch() - (rope.Tight() - 1)) < .0001f,
                $"{Mm(under)}, {rope.Stretch()} and {rope.Tight()}");
        }
    }

    // ---------------------------------------------------------------- ends that move

    private static readonly int[] Jumps = [0, 420, 440, 460, 480, 500];

    /// <summary>They stand, walk with the hand going up and down and to and fro, jump apart and back, once past each other, teleport, and stand again.</summary>
    private static (Vector3 Neck, Vector3 Hand) Walk(int i) {
        var walked = Math.Clamp(i - 100, 0, 300);
        var on = new Vector3(0, 0, walked * .025f);   // (1.5 m a second)
        var neck = Neck + on + new Vector3(0, .02f * MathF.Sin(walked * .2f), 0);
        var hand = Neck + on + new Vector3(.2f, -.4f + .06f * MathF.Sin(walked * .17f), .7f + .4f * MathF.Sin(walked * .05f));
        if(i is >= 420 and < 440) hand += new Vector3(0, 0, .9f);   // (further than it's long)
        if(i is >= 460 and < 480) hand += new Vector3(-.5f, .5f, -1);
        var gone = i >= 500 ? new Vector3(40, 3, -20) : default;
        return (neck + gone, hand + gone);
    }

    private static void Moving() {
        // (PoseLeash lets a frame be no shorter than a millisecond and no longer than a thirtieth of a second)
        foreach(var type in Types) foreach(var (name, dt, walked, stood, rest) in new[] {
            ("60 frames a second", 1 / 60f, .04f, .035f, .00003f), ("the longest frames", 1 / 30f, .055f, .07f, .00003f), ("the shortest", .001f, .04f, .03f, .0006f), ("no time at all", 0f, .04f, .03f, .0006f) }) {
            var rope = new Rope(type);
            float pins = 0, stretch = 0;
            var finite = true;
            for(var i = 0; i < 900; i++) {
                var (neck, hand) = Walk(i);
                rope.Step(neck, hand, dt);
                pins = MathF.Max(pins, rope.OffPins());
                finite &= rope.Finite;
                // (not while it's as good as tight, nor in the first 20 frames after a jump)
                if(rope.Tight() < Allowed(type, .9f, 1) && !Jumps.Any(j => i >= j && i < j + 20)) stretch = MathF.Max(stretch, rope.Stretch());
            }
            Check($"{type}, {name}: never off its ends", pins == 0 && finite, Mm(pins));
            Check($"{type}, {name}: ...as long as asked, walked and after jumps", stretch < Allowed(type, walked, walked * 2), $"{stretch}");
            Check($"{type}, {name}: ...at rest once they stand", rope.Moved < rest && rope.Stretch() < stood, $"{Mm(rope.Moved)}, {rope.Stretch()}");
        }
        // (a jump of more than 3 m: laid out anew where they are now, nothing flies there)
        var chain = new Rope("chain");
        for(var i = 0; i < 100; i++) chain.Step(Neck, Neck + new Vector3(.1f, -.3f, .5f));
        var (there, held) = (Neck + new Vector3(40, 3, -20), Neck + new Vector3(40.1f, 2.7f, -19.5f));
        chain.Step(there, held);
        Check("chain: a teleport lays it out there in the same frame", chain.Free.All(i => Vector3.Distance(chain.At[i], there) < 1) && chain.Stretch() < .01f, $"{chain.Stretch()}");
        chain.Step(there, held);
        Check("chain: ...and it doesn't whip", chain.Moved < .1f, Mm(chain.Moved));
    }

    // ---------------------------------------------------------------- kept off a body and the ground

    private static readonly Vector3 Stood = new(10, 0, 5);
    private static readonly (Vector3 Chest, Vector3 Hips) Torso = (Stood + new Vector3(0, 1.25f, 0), Stood + new Vector3(0, .95f, 0));
    private static Vector3 Round(float turned, float far, float high) => Stood + new Vector3(MathF.Sin(turned) * far, high, MathF.Cos(turned) * far);

    private static void OffBodies() {
        foreach(var type in Types) {
            // (somebody between the two ends, neither of them in their shape - and so far apart that it can't hang under them)
            var rope = new Rope(type) { Body = Torso };
            var behind = type switch { "nipple" => .5f, "cuffs" => .55f, "plug" or "cockring" => .7f, _ => .75f };   // (fewer links)
            for(var i = 0; i < 400; i++) rope.Step(Round(0, .35f, 1.3f), Round(3, behind, 1.1f));
            Check($"{type}: a body between its ends: round it, as long as asked and at rest", rope.InBody() < Allowed(type, .003f, .01f) && rope.Stretch() < Allowed(type, .012f, .12f) && rope.Moved < .00005f,
                $"{Mm(rope.InBody())} in it, {rope.Stretch()}, {Mm(rope.Moved)}");
            // (clipped on at the throat, 7 cm from the neck's middle: the ring slides round to where the hand is. Not asked here: a clip that stays in
            // front with the hand behind them. Today a chain's first link then goes right through)
            rope = new Rope(type) { Body = Torso };
            var (deep, stretch) = (0f, 0f);
            for(var i = 0; i < 480; i++) {
                var turned = Math.Max(i - 60, 0) * MathF.Tau / 360;
                rope.Step(Round(turned, .07f, 1.42f), Round(turned, .75f, 1));
                if(i >= 20) (deep, stretch) = (MathF.Max(deep, rope.InBody()), MathF.Max(stretch, rope.Stretch()));
            }
            Check($"{type}: on somebody, the hand once round them: never in them", deep < .002f && stretch < Allowed(type, .012f, .04f), $"{Mm(deep)}, {stretch}");
        }
    }

    private static float[] Steps(float from) => Enumerable.Range(0, 9).Select(i => from + i / 2 * .02f).ToArray();

    private static void OnTheGround() {
        foreach(var type in Types) {
            // (a reel's cord hardly hangs: held level, the ground right under it)
            var rope = new Rope(type) { Floor = Allowed(type, 1, 1.38f) };
            var least = float.MaxValue;
            for(var i = 0; i < 400; i++) {
                rope.Step(Neck, Neck + new Vector3(.1f + .05f * MathF.Sin(MathF.Min(i, 200) * .1f), Allowed(type, -.3f, 0), .4f));
                least = MathF.Min(least, rope.Free.Min(rope.OverGround));
            }
            var lie = rope.Free.Count(i => rope.OverGround(i) < .0001f);
            Check($"{type}: on a floor: lies on it, never under it", lie > 0 && least > -.00001f, $"{lie} points, {Mm(least)}");
            Check($"{type}: ...as long as asked, and as good as at rest", rope.Stretch() < Allowed(type, .008f, .04f) && rope.Moved < .0003f, $"{rope.Stretch()}, {Mm(rope.Moved)}");
            rope = new Rope(type) { Ground = (Neck, Neck + new Vector3(0, 0, .8f), Steps(Allowed(type, 1.1f, 1.29f))) };
            least = float.MaxValue;
            for(var i = 0; i < 400; i++) { rope.Step(Neck, Neck + new Vector3(0, 0, .8f)); least = MathF.Min(least, rope.Free.Min(rope.OverGround)); }
            lie = rope.Free.Count(i => rope.OverGround(i) < .0061f);
            Check($"{type}: on steps: 6 mm over them", lie > 0 && least > .00599f && rope.Stretch() < Allowed(type, .008f, .04f), $"{lie} points, {Mm(least)}, {rope.Stretch()}");
        }
    }

    // ---------------------------------------------------------------- against numbers.txt

    private static string Numbers => Path.Combine(Headless.Meta("Here"), "numbers.txt");
    private static string N(Vector3 v) => FormattableString.Invariant($"{(double)v.X:0.000000},{(double)v.Y:0.000000},{(double)v.Z:0.000000}");

    private static IEnumerable<(string Name, Vector3[] At)> Scenes() {
        // (the walk, the hand only so far from the neck as a shorter one lets it)
        static Func<int, (Vector3, Vector3)> Nearer(float share) => i => { var (neck, hand) = Walk(i); return (neck, neck + (hand - neck) * share); };
        foreach(var (name, rope, ends) in new (string, Rope, Func<int, (Vector3, Vector3)>)[] {
            ("chain, walked over a floor", new("chain") { Floor = .75f }, Walk),
            ("chain, half of it, walked", new("chain") { Length = .5f }, Nearer(.5f)),
            ("chain, on steps, the hand up and down", new("chain") { Ground = (Neck, Neck + new Vector3(0, 0, .8f), Steps(1.1f)) }, i => (Neck, Neck + new Vector3(0, .1f * MathF.Sin(i * .1f), .8f))),
            ("thin, on somebody, round them", new("thin") { Body = Torso, Floor = .8f }, i => (Round(i * .02f, .07f, 1.42f), Round(i * .02f, .75f, 1))),
            ("retract, walked", new("retract"), Walk),
            ("nipple, on somebody, to both sides of them", new("nipple") { Body = Torso }, i => (Stood + new Vector3(0, 1.25f, .2f), Round(MathF.Sin(i * .02f), .8f, 1))),
            ("cuffs, walked", new("cuffs"), Nearer(.8f)),
            ("plug, four fifths of it, walked", new("plug") { Length = .8f }, Nearer(.8f)) })
            for(var i = 1; i <= 400; i++) {
                var (neck, hand) = ends(i);
                rope.Step(neck, hand);
                if(i is 1 or 90 or 250 or 400) yield return ($"{name}, frame {i}", rope.At.ToArray());
            }
    }

    private static void AsWrittenDown() {
        var (now, again, was) = (Scenes().ToList(), Scenes().ToList(), File.ReadAllLines(Numbers));
        Check("done again: the same to the last bit", now.Zip(again).All(p => p.First.At.SequenceEqual(p.Second.At)));
        Check("as many as are written down", was.Length == now.Count, $"{now.Count}, {was.Length} in numbers.txt");
        foreach(var ((name, at), line) in now.Zip(was)) {
            var parts = line.Split(" | ");
            var before = parts[1].Split(' ').Select(p => p.Split(',').Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray()).Select(p => new Vector3(p[0], p[1], p[2])).ToArray();
            var off = before.Zip(at, Vector3.Distance).ToArray();
            Check($"{name}: where it was", parts[0] == name && before.Length == at.Length && off.Max() < .0001f, $"point {Array.IndexOf(off, off.Max())} is {Mm(off.Max())} from there ({parts[0]})");
        }
    }

    // ---------------------------------------------------------------- garbage

    private static void Garbage() {
        foreach(var type in Types) {
            var rope = new Rope(type) { Length = .7f, Body = Torso, Floor = .8f };
            var left = 0L;
            for(var i = 0; i < 200; i++) {
                rope.Step(Neck, Neck + new Vector3(.1f, -.3f, i < 150 ? .5f : 2));   // (hanging, then tight)
                if(i >= 100) left += rope.Left;
            }
            Check($"{type}: laid out and relaxed, a frame leaves no garbage", left == 0, $"{left} bytes in 100 frames");
        }
    }
}
