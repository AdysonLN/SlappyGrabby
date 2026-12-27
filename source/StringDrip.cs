using System;
using System.Collections.Generic;
using System.Numerics;
using static GrabbySlappy.StringPhysics;

namespace GrabbySlappy;

// The stringy drip (Cum settings: Stringy drip test): something thick hanging out of the hole - a bead at the opening
// that grows heavy, sags, and draws out into a string as its weight pulls on it: thinning in the middle, the blob at its
// end swinging as the body moves; long enough, it snaps - the end falls (to the floor, a puddle there - kept if it
// stays) and what's left springs back up to the opening to start again. A rope of nine points, the first held at the
// opening, drawn as two of the strands' tubes end to end; the falling piece a third. One per person.
internal sealed class Strings(Settings mainConfig, ActorSettings whose, HoleSpots holeSpots, MeasuredTips measuredTips,
    FluidLooks fluidLooks, Puddles puddles, Strings.TipWorld penisTipWorld, Func<nint, TipSettings?> tipSettingsOf, PropModels propModels) {
    internal delegate bool TipWorld(nint actor, bool drawn, out Vector3 at, out Vector3 dir, bool bare = false, bool skinTip = false);

    private const int StringPoints = 9;

    private sealed class Run {
        public nint Actor;   // (0: yours)
        public int Spot;     // (0 pussy, 1 anus, 2 tip)
        public double Until, FloorAt;
        public float Seg, SnapAt, Floor = float.NaN, Mass, FallFloor = float.NaN;
        public readonly StringBit[] Rope = MakeStringBits(StringPoints);
        public readonly StringBit[] Fall = MakeStringBits(5);
        public float FallSeg, FallMass;
        public bool Falling;
    }

    private readonly Dictionary<nint, Run> runs = ByAddress.Map<Run>();
    private readonly Dictionary<nint, int> asked = ByAddress.Map<int>();
    private readonly Dictionary<nint, double> tipDrips = ByAddress.Map<double>();
    private readonly Random stringRandom = new();
    private double stringLastAt;
    private bool stringLoop;

    internal bool On(nint actor) => runs.ContainsKey(actor);
    internal bool StringDripOn => On(0);
    internal bool StringLoop => stringLoop;
    internal void LoopStrings(bool on) => stringLoop = on;
    internal void StringDripStart(int spot) => asked[0] = Math.Clamp(spot, 0, 2);
    internal void StringDripFor(nint actor, int spot) {
        if(actor != 0 && !On(actor)) asked.TryAdd(actor, Math.Clamp(spot, 0, 1));
    }

    internal void TipDripAfter(nint actor, double at) => tipDrips[actor] = at;

    // (learn each tip before it starts dripping, and while it drips)
    internal void LearnTips(nint me, DpsBender bender) {
        foreach(var (actor, _) in tipDrips)
            if(actor == 0 || Presence.Has(actor)) bender.LearnTip(actor == 0 ? me : actor);
        foreach(var (actor, run) in runs)
            if(run.Spot == 2 && !tipDrips.ContainsKey(actor) && (actor == 0 || Presence.Has(actor))) bender.LearnTip(actor == 0 ? me : actor);
    }

    internal void StringDripStop() {
        stringLoop = false;
        asked.Remove(0);
        runs.Remove(0);
    }

    internal void CleanString() {
        stringLoop = false;
        runs.Clear();
        asked.Clear();
        tipDrips.Clear();
    }

    /// <summary>(The bone update) each string a frame on and onto its stand-in.</summary>
    internal void ApplyStringDrip() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(stringLastAt > 0 ? now - stringLastAt : 0, 0, 0.033);
        stringLastAt = now;
        if(runs.Count == 0 && asked.Count == 0 && tipDrips.Count == 0) return;
        if(!whose.Yours().Enabled || !mainConfig.CumOn || SelfActor() is not { } self) { CleanString(); return; }
        UpdateRuns(self.Address, now);
        foreach(var (actor, run) in runs) Step(run, actor == 0 ? self.Address : actor, now, dt);
    }

    private void UpdateRuns(nint me, double now) {
        // (in GPose you're whoever is targeted: their own string goes on, unless yours hangs there too - one stand-in for both)
        bool YoursToo(nint actor) => actor == me && (runs.ContainsKey(0) || asked.ContainsKey(0));
        bool Allowed(nint actor) => actor == 0 ? !SelfLalafell : !YoursToo(actor) && Presence.Has(actor) && !DrawnLalafell(actor);

        foreach(var (actor, run) in runs) {
            if(actor == 0 && stringLoop) run.Until = now + 10;
            if((now > run.Until && !run.Falling) || !Allowed(actor)) runs.Remove(actor);
        }
        foreach(var (actor, at) in tipDrips) {
            if(actor != 0 && !Presence.Has(actor)) { tipDrips.Remove(actor); continue; }
            if(now < at) continue;
            tipDrips.Remove(actor);
            if(!On(actor)) asked.TryAdd(actor, 2);
        }
        foreach(var (actor, spot) in asked) {
            if(!Allowed(actor) || !MakeRoom(runs, actor, me)) continue;
            var run = new Run { Actor = actor, Spot = spot, Until = now + (spot == 2 ? 30 + stringRandom.NextDouble() * 30 : 14) };
            NewString(run, Vector3.Zero, true);
            runs[actor] = run;
        }
        asked.Clear();
    }

    // (a stand-in each: keep yours and the nearest others, keeping the one going on a tie)
    internal const int MostRuns = 4;

    internal static bool MakeRoom<T>(Dictionary<nint, T> active, nint actor, nint me) {
        if(active.Count < MostRuns || active.ContainsKey(actor)) return true;
        var here = Root(me, out var origin, out _, out _);
        float Distance(nint who) => here && Root(who, out var at, out _, out _) ? Vector3.DistanceSquared(origin, at) : float.PositiveInfinity;
        var far = actor == 0 || actor == me ? -1f : Distance(actor);
        nint drop = 0;
        foreach(var (who, _) in active) {
            if(who == 0 || who == me) continue;
            var distance = Distance(who);
            if(distance > far) { far = distance; drop = who; }
        }
        return drop != 0 && active.Remove(drop);
    }

    private void Step(Run run, nint me, double now, float dt) {
        Vector3 outward, mouth;
        if(run.Spot == 2) {
            // (the tip: hanging off it as it points)
            if(!penisTipWorld(me, true, out var tipAt, out var tipDir, skinTip: true)) return;
            outward = SafeNormal(tipDir, -Vector3.UnitY);
            // (moved as set: along the shaft, up / down, left / right of it - cm)
            var tipUp = Root(me, out _, out var tipTurn, out _) ? Vector3.Transform(Vector3.UnitY, tipTurn) : Vector3.UnitY;
            tipUp = SafeNormal(tipUp - outward * Vector3.Dot(tipUp, outward), Vector3.UnitY);
            var tipSide = Vector3.Cross(outward, tipUp);
            // (moved as its owner set it - not known, right at the tip. Left as it comes on a measured body: just out of it)
            mouth = measuredTips.At(me, tipSettingsOf(me), out _) ? tipAt + outward * MeasuredTips.TipOut : tipSettingsOf(me) is { } tips ? tipAt + outward * (tips.DripAlong / 100f) + tipUp * (tips.DripUp / 100f) + tipSide * (tips.DripSide / 100f) : tipAt;
        } else {
            if((run.Actor != 0 ? holeSpots.For(me, run.Spot) : HoleIn(whose.Yours(), run.Spot)) is not { Set: true } hole || !holeSpots.World(me, run.Spot, hole, out var opening, out var way)) return;
            outward = SafeNormal(-way, -Vector3.UnitY);
            mouth = opening + outward * 0.003f;
        }
        // (what it lands on, under the opening: looked at again every half second - you move, you get on the bed)
        var groundNow = Root(me, out var rootAt, out _, out _) ? rootAt.Y : mouth.Y - 1f;
        if(float.IsNaN(run.Floor)) {
            run.Floor = CumFloor(mouth, me);
            run.FloorAt = now;
            NewString(run, mouth, true);
        } else if(now - run.FloorAt > 0.5) {
            run.Floor = CumFloor(mouth, me);
            run.FloorAt = now;
        }
        if(dt > 0) {
            // the string: held at the opening, the rest hanging and swinging - drawing out as its weight pulls on it
            // (the further it's drawn, the faster - till it's long enough to snap)
            var stretch = run.Seg * (StringPoints - 1);
            run.Seg += dt * (0.0018f + 0.012f * run.Mass * MathF.Min(1f, stretch / 0.03f + 0.25f)) / (StringPoints - 1);
            Verlet(run.Rope, dt, 0.985f);
            run.Rope[0].At = run.Rope[0].Was = mouth;
            for(var pass = 0; pass < 8; pass++) {
                run.Rope[0].At = mouth;
                for(var i = 0; i + 1 < StringPoints; i++) Tie(run.Rope[i], run.Rope[i + 1], run.Seg, i == 0);
            }
            // (hanging down to the bed / floor: it lies on it, not through it)
            for(var i = 1; i < StringPoints; i++)
                if(run.Rope[i].At.Y < run.Floor + 0.001f) { run.Rope[i].At.Y = run.Floor + 0.001f; run.Rope[i].Was.Y = run.Rope[i].At.Y; }
            // (it's heavy at its end: grown at the bead a little while it hangs)
            run.Mass = MathF.Min(1.4f, run.Mass + dt * 0.12f);
            if(stretch >= run.SnapAt) Snap(run, mouth);
            // the falling piece: down, still a string - to the floor, a puddle there
            if(run.Falling) {
                // (where the piece that snapped off lands: under where it is now)
                if(float.IsNaN(run.FallFloor)) run.FallFloor = CumFloor(run.Fall[^1].At, me);
                Verlet(run.Fall, dt, 0.995f);
                for(var pass = 0; pass < 4; pass++) for(var i = 0; i + 1 < run.Fall.Length; i++) Tie(run.Fall[i], run.Fall[i + 1], run.FallSeg, false);
                var lowest = float.MaxValue;
                foreach(var b in run.Fall) lowest = MathF.Min(lowest, b.At.Y);
                if(!float.IsNaN(run.FallFloor) && lowest <= run.FallFloor + 0.002f) {
                    var at = run.Fall[^1].At;
                    StringPuddle(run, new Vector3(at.X, run.FallFloor + 0.0012f, at.Z), run.FallMass);
                    run.Falling = false;
                }
            }
        }
        DrawString(run, me, mouth);
    }

    /// <summary>A new bead at the opening (all the points there - the string's yet to draw out).</summary>
    private void NewString(Run run, Vector3 mouth, bool first) {
        run.Seg = 0.0012f;
        run.Mass = first ? 0.35f : 0.15f;
        run.SnapAt = 0.035f + (float)stringRandom.NextDouble() * 0.06f;   // (3.5 to 9.5 cm before it snaps)
        foreach(var b in run.Rope) b.At = b.Was = mouth;
    }

    /// <summary>Long enough: it snaps two thirds of the way down - the end falls on its own, the rest springs back up.</summary>
    private void Snap(Run run, Vector3 mouth) {
        var from = StringPoints - 5;
        for(var i = 0; i < 5; i++) { run.Fall[i].At = run.Rope[from + i].At; run.Fall[i].Was = run.Rope[from + i].Was; }
        run.FallSeg = run.Seg;
        run.FallMass = run.Mass;
        run.Falling = true;
        run.FallFloor = float.NaN;
        // (what's left: back up to the opening - quick, as a stretched string does)
        var keep = run.Rope[from].At;
        for(var i = from; i < StringPoints; i++) { run.Rope[i].At = keep; run.Rope[i].Was = keep + (mouth - keep) * 0.35f; }
        run.Seg *= 0.35f;
        run.Mass = 0.15f;
        run.SnapAt = 0.035f + (float)stringRandom.NextDouble() * 0.06f;
        if((run.Actor != 0 || !stringLoop) && clock.Elapsed.TotalSeconds > run.Until - 5) run.Until = clock.Elapsed.TotalSeconds + 2;
    }

    /// <summary>Where the falling end lands: a puddle - kept with the rest if it stays.</summary>
    private void StringPuddle(Run run, Vector3 at, float mass) => puddles.DripIntoPool(run.Actor != 0 ? puddles.RemotePoolKey(run.Actor, run.Spot) : run.Spot, at, 0.45f + 0.5f * mass, run.Actor);   // (into the puddle under whoever's it is)

    /// <summary>The string as two tubes end to end (thick at the bead and the opening, thin where it's drawn out), the
    /// falling piece as a third.</summary>
    private void DrawString(Run run, nint me, Vector3 mouth) {
        if(!propModels.StandInFor(me, FluidSlots.StringDrip, fluidLooks.LookOf(me), mouth, 3f, CumSolid, out var stand, nameof(DrawString))) return;   // (whose it is: their colour)
        CameraPosition(out var camera);
        var thick = Math.Clamp(fluidLooks.StyleOf(me).Thickness, 0.4f, 2.5f);   // (and their thickness)
        // (how thin the middle's drawn: the longer it is, the thinner - never to nothing)
        var drawn = MathF.Max(run.Seg * (StringPoints - 1), 0.001f);
        var thin = Math.Clamp(MathF.Sqrt(0.02f / (drawn + 0.02f)), 0.18f, 1f);
        float RopeWidth(int i) {
            var t = i / (float)(StringPoints - 1);
            var bead = 0.9f + 0.9f * run.Mass;                          // (the blob at its end)
            var top = 0.9f;                                               // (at the opening)
            var middle = thin;
            var w = t < 0.5f ? top + (middle - top) * (t / 0.5f) : middle + (bead - middle) * MathF.Pow((t - 0.5f) / 0.5f, 2.2f);
            return w * thick;
        }
        void Tube(int tube, Func<int, Vector3> at, Func<int, float> width, int count) {
            for(var k = 0; k < StrandPoints; k++) {
                var bone = tube * 5 + k;
                if(count < 2) { PutTubeBone(stand, StrandBoneBase + bone, StrandModelSpacing, mouth, Quaternion.Identity, 0.0001f, k); continue; }
                var n = Math.Min(k, count - 1);
                var p = at(n);
                var along = SafeNormal(at(Math.Min(n + 1, count - 1)) - at(Math.Max(n - 1, 0)), -Vector3.UnitY);
                var turn = TowardCamera(p, along, camera, Vector3.Cross(along, Vector3.UnitX));
                PutTubeBone(stand, StrandBoneBase + bone, StrandModelSpacing, p, turn, k < count ? MathF.Max(width(n), 0.0001f) : 0.0001f, k);
            }
        }
        Tube(0, i => run.Rope[i].At, RopeWidth, 5);
        Tube(1, i => run.Rope[4 + i].At, i => RopeWidth(4 + i), 5);
        if(run.Falling) Tube(2, i => run.Fall[i].At, i => (0.5f + (0.9f + 0.9f * run.FallMass - 0.5f) * (i / 4f)) * thick, 5);
        else Tube(2, _ => mouth, _ => 0f, 0);
        for(var tube = 3; tube < StrandTubes; tube++) Tube(tube, _ => mouth, _ => 0f, 0);   // (the cum model's other tubes: folded away)
        FoldBlobs(stand, 0, mouth);   // (...and its blobs)
    }
}

/// <summary>Provides Verlet integration and distance-constraint helpers for simulating hanging fluid strings.</summary>
internal static class StringPhysics {
    internal sealed class StringBit { public Vector3 At, Was; }

    internal static StringBit[] MakeStringBits(int n) { var a = new StringBit[n]; for(var i = 0; i < n; i++) a[i] = new StringBit(); return a; }

    internal static void Verlet(StringBit[] bits, float dt, float keep) {
        var g = new Vector3(0, -9.8f * dt * dt, 0);
        foreach(var b in bits) {
            var moved = (b.At - b.Was) * keep;
            b.Was = b.At;
            b.At += moved + g;
        }
    }

    internal static void Tie(StringBit a, StringBit b, float length, bool aHeld) {
        var gap = b.At - a.At;
        var far = gap.Length();
        if(far < 1e-6f || far <= length) return;
        var fix = gap / far * (far - length);
        if(aHeld) b.At -= fix;
        else { a.At += fix * 0.5f; b.At -= fix * 0.5f; }
    }
}
