using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

namespace GrabbySlappy.Tests;

// What falls, and how it's told: a glass pushed off a table ends on the floor, and a pair's ends where it was said to. The words for it there
// and back, and any that aren't right refused.
internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok, object? got = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || got == null ? "" : ": " + got)}");
        if(!ok) failed++;
    }

    private const float TableTop = .75f;
    /// <summary>A floor at 0, a table on it: 1.2 m by 0.8 m.</summary>
    private static TumbleRun Room(HashSet<RagWorld>? looked = null) => new(new TumbleMap((world, at, reach) => {
        looked?.Add(world);
        world.Clear(at, reach);
        world.AddBox(new(at.X, -.5f, at.Z), new(8, .5f, 8), Quaternion.Identity);
        world.AddBox(new(0, TableTop / 2, 0), new(.6f, TableTop / 2, .4f), Quaternion.Identity);
    }, static (_, _, _) => null)) { Budget = 1000, AtOnce = 1000 };
    private static readonly Quaternion Upright = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
    private static void Till(TumbleRun run, Func<bool> so) { for(var i = 0; i < 1200 && !so(); i++) run.Step(TumbleRun.Tick); }

    private static int Main() {
        Falls();
        Wall();
        Knocked();
        Again();
        Words();
        Console.WriteLine(failed == 0 ? "All good." : $"{failed} failed.");
        return failed == 0 ? 0 : 1;
    }

    private static void Falls() {
        var shape = TumbleShapes.Of("highball", 1)!;
        var stands = new Vector3(.5f, TableTop + shape.Half.Z, 0);

        // (pushed a little: it stays on the table)
        var run = Room();
        var glass = run.Rest(1, shape, stands, Upright, false);
        Till(run, () => false);
        Check("a glass on a table: stays as it stands", glass.At == stands && glass.Turn == Upright && run.Idle, glass.At);

        // (off the edge)
        Check("standing there: on its way to nowhere", TumbleRun.EndOf(glass) == null);
        run.Throw(glass, stands, Upright, new(1.5f, 0, 0), default);
        Check("just let go of: where it ends isn't known yet", glass.Moving && TumbleRun.EndOf(glass) == null);
        Till(run, () => run.Done.Count > 0);
        Check("pushed off it: it comes to rest", run.Done.Count == 1);
        if(run.Done.Count == 0) return;
        var flight = run.Done[0];
        Check("...where it ends is known while it's in the air (stopped there, it's put down where it'd have come to)", glass.Moving && Vector3.Distance(glass.At, flight.EndAt) > .3f &&
            TumbleRun.EndOf(glass) is { } end && end.At == flight.EndAt && end.Turn == flight.EndTurn, glass.At);
        glass.Breaks = new TumbleRun.Smash(3, default, Vector3.UnitY, default, default, 1);
        Check("...not one that's in pieces by then", TumbleRun.EndOf(glass) == null);
        glass.Breaks = null;
        var low = flight.EndAt.Y - TumbleWords.Under(shape, flight.EndTurn);
        Check("...on the floor, beside the table", MathF.Abs(low) < .02f && flight.EndAt.X > .6f, $"{flight.EndAt}, {low} m over the floor");
        Till(run, () => run.Idle);
        Check("...and is seen there", Vector3.Distance(glass.At, flight.EndAt) < .01f && !glass.Moving, glass.At);

        // (a pair's: told in one word, gone through here, it ends where they said)
        var from = flight.EndAt;
        var said = TumbleWords.Say(5, flight.After, flight.At, flight.Turn, flight.Speed, flight.Spin, from);
        Check("told: read as it was thrown", TumbleWords.Read(said, from, out var word, out var after, out var at, out var turn, out var speed, out var spin) && word == 5 && after == Math.Clamp(flight.After, 0, 4095) &&
            Vector3.Distance(at, flight.At) < .01f && Vector3.Distance(speed, flight.Speed) < .01f);
        var there = Room();
        var theirs = there.Rest(1, shape, stands, Upright, true);
        there.Fly(theirs, 0, at, turn, speed, spin, flight.EndAt, flight.EndTurn);
        var highest = 0f;
        there.Step(TumbleRun.Tick);
        Till(there, () => { highest = MathF.Max(highest, theirs.At.Y); return there.Idle; });
        Check("a pair's: it ends where they said it does", highest > TableTop && there.Idle && Vector3.Distance(theirs.At, flight.EndAt) < .01f && MathF.Abs(Quaternion.Dot(theirs.Turn, flight.EndTurn)) > .999f, $"{theirs.At}, not {flight.EndAt}");
    }

    // (the wall isn't in the triangles. In one step the middle goes 10 cm, the rim reaches the wall at 11)
    private static void Wall() {
        static (Vector3, Vector3)? Hit(Vector3 from, Vector3 way, float far) {
            if(way.X <= 0) return null;
            var d = (.11f - from.X) / way.X;
            return d >= 0 && d <= far ? (from + way * d, -Vector3.UnitX) : null;
        }
        var run = new TumbleRun(new TumbleMap((w, at, reach) => w.Clear(at, reach), Hit)) { Budget = 0 };
        var can = run.Rest(1, TumbleShapes.Of("can_cola", 1)!, Vector3.Zero, Upright, false);
        run.Throw(can, Vector3.Zero, Upright, new(6, 0, 0), default);
        run.Step(TumbleRun.Tick);
        Check("a can bounces off a wall before its middle gets there", can.Count > 1 && can.Path[1].At.X < .1f && can.Path[1].Speed.X < 0);
    }

    /// <summary>Two of a pair's knocked over by yours: one you may not have is forgotten as the ends are told, the rest goes on.</summary>
    private static void Knocked() {
        var shape = TumbleShapes.Of("can_cola", 1)!;
        var run = Room();
        TumbleRun.Thing Can(long id, float x) => run.Rest(id, shape, new(x, shape.Half.Z, 3), Upright, false);
        var (mine, one, other) = (Can(1, 1.7f), Can(2, 2), Can(3, 2.075f));
        run.Throw(mine, new(1.7f, .1f, 3), Quaternion.Identity, new(3.5f, .3f, 0), default);
        Till(run, () => run.Done.Count > 0);
        Check("a can thrown at two others: all three have an end", run.Done.Count == 3 && run.Done.Select(d => d.Thing.B.Id).Order().SequenceEqual([1, 2, 3]), run.Done.Count);
        foreach(var end in run.Done) if(end.Thing == other) run.Forget(3);
        run.Done.Clear();
        run.Step(TumbleRun.Tick);
        Check("...one not to be had: forgotten there and then, it isn't moved on", !run.Things.ContainsKey(3) && run.T.All.All(b => b.Id != 3) && run.Things.Count == 2);
        var told = Can(3, 2.075f);
        Check("...told of again, it stands where it did", told != other && !told.Moving && told.At == new Vector3(2.075f, shape.Half.Z, 3) && told.Turn == Upright, told.At);
        Till(run, () => run.Idle);
        Check("...the others come to rest", run.Idle && !mine.Moving && !one.Moving);
    }

    /// <summary>What was looked at round one throw is used again for the next, and nothing of it is left in that.</summary>
    private static void Again() {
        var shape = TumbleShapes.Of("highball", 1)!;
        (Vector3 At, Quaternion Turn) Throw(TumbleRun run, float x) {
            var glass = run.Rest(1, shape, new(x, 1, 2), Upright, false);
            run.Throw(glass, new(x, 1, 2), Upright, new(5, 2, 1), new(2, 3, 1));
            Till(run, () => run.Idle);
            run.Done.Clear();
            return (glass.At, glass.Turn);
        }
        var looked = new HashSet<RagWorld>(ReferenceEqualityComparer.Instance);
        var many = Room(looked);
        Throw(many, 0);
        var first = looked.Count;
        var ends = new[] { 30f, -60, 0 }.Select(x => (Here: Throw(many, x), Alone: Throw(Room(), x))).ToArray();
        Check("thrown again and again: no more is made for it than for the first", first > 0 && looked.Count == first, $"{first}, then {looked.Count}");
        Check("...and each ends where it does as the only one", ends.All(e => e.Here == e.Alone), string.Join("; ", ends.Select(e => $"{e.Here.At}, {e.Alone.At}")));
        many.Clear();
        Throw(many, 0);
        Check("all let go of: that too", looked.Count > first, looked.Count);
    }

    private static void Words() {
        var chance = new Random(7);
        float Some(float most) => (chance.NextSingle() * 2 - 1) * most;
        Vector3 Any(float most) => new(Some(most), Some(most), Some(most));
        var from = new Vector3(100, 5, 80);
        float worstAt = 0, worstTurn = 0, worstSpeed = 0, worstSpin = 0;
        var read = true;
        for(var i = 0; i < 500; i++) {
            var (at, turn, speed, spin) = (from + Any(30), Quaternion.Normalize(new(Some(1), Some(1), Some(1), Some(1))), Any(16), Any(60));
            var text = TumbleWords.Say(i, i * 7, at, turn, speed, spin, from);
            read &= text.Length == TumbleWords.Thrown && TumbleWords.Read(text, from, out var word, out var after, out var a, out var t, out var v, out var s) && word == (i & 63) && after == i * 7;
            TumbleWords.Read(text, from, out _, out _, out a, out t, out v, out s);
            worstAt = MathF.Max(worstAt, Vector3.Distance(a, at));
            worstTurn = MathF.Max(worstTurn, 1 - MathF.Abs(Quaternion.Dot(t, turn)));
            worstSpeed = MathF.Max(worstSpeed, Vector3.Distance(v, speed));
            worstSpin = MathF.Max(worstSpin, Vector3.Distance(s, spin));
        }
        Check("500 throws there and back", read && worstAt < .005f && worstTurn < 1e-5f && worstSpeed < .003f && worstSpin < .01f, $"{worstAt} m, {worstTurn}, {worstSpeed} m/s, {worstSpin}");

        var smash = new TumbleRun.Smash(77, new(.02f, -.04f, .01f), Vector3.UnitY, new(1, -5, 2), new(3, 4, 5), 4.25f);
        var broke = TumbleWords.SayBroke(smash);
        Check("gone to pieces: there and back", TumbleWords.ReadBroke(broke, out var b) && b.K == 77 && Vector3.Distance(b.At, smash.At) < .001f && Vector3.Distance(b.Way, smash.Way) < .001f && Vector3.Distance(b.Speed, smash.Speed) < .005f && b.Hard == 4.25f, b);
        var met = new TumbleRun.Met(40, new(3, 1, -2), 5);
        var hit = TumbleWords.SayHit(met);
        Check("somebody hit: there and back", TumbleWords.ReadHit(hit, out var m) && m.K == 40 && Vector3.Distance(m.Speed, met.Speed) < .005f && m.Hard == 5, m);

        // (a pair on an older version still has to read it)
        var resting = new StringBuilder();
        TumbleWords.Say(resting, new(-.5f, .5f, -.5f, .5f));
        var lies = resting.ToString();
        var flies = TumbleWords.Say(62, 321, from + new Vector3(-2, 1, .5f), new(0, .6f, 0, .8f), smash.Speed, smash.Spin, from);
        Check("q: how it lies", lies == "AL5pNsE", lies);
        Check("v: how it flew", flies == "-BFA49P4fgDAcyOAQhHap1wjMGChIli", flies);
        Check("y: when and how hard it hit", hit == "oAlWGeIPcP", hit);
        Check("z: how it broke", broke == "NBjCirXUgAA-_PAghHap1wjMGChIliR", broke);

        // (what nobody says)
        var good = TumbleWords.Say(1, 2, from, Upright, default, default, from);
        bool Lying(string s) => TumbleWords.Read(s, out _);
        bool Thrown(string s) => TumbleWords.Read(s, from, out _, out _, out _, out _, out _, out _);
        bool Everywhere(string s, Func<string, bool> taken) => Enumerable.Range(0, s.Length).Any(i => new[] { ' ', '+', '"', '\0', '\u624b' }.Any(c => taken(s[..i] + c + s[(i + 1)..])));
        Check("a wrong letter anywhere in it: refused", Thrown(good) && !Everywhere(good, Thrown));
        Check("...in how it lies", Lying(lies) && !Everywhere(lies, Lying) && !Lying(lies[1..]) && !Lying(lies + "A"));
        Check("...in how it broke, whom it hit", !Everywhere(broke, s => TumbleWords.ReadBroke(s, out _)) && !Everywhere(hit, s => TumbleWords.ReadHit(s, out _)));
        Check("too short, too long, nothing: refused", !Thrown(good[1..]) && !Thrown(good + "A") && !Thrown("") && !TumbleWords.ReadBroke("", out _) && !TumbleWords.ReadHit(hit + "A", out _));
        Check("hit from no way at all: refused", !TumbleWords.ReadBroke(TumbleWords.SayBroke(smash with { Way = default }), out _));
    }
}
