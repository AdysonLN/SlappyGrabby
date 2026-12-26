using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// Soap bubbles: blown up on a wand's ring, let go of, carried off by the air, gone. No game in here (RpBubbles.cs has that).
internal sealed class SoapBubbles {
    internal struct Bubble { public Vector3 At, Go; public float R, Age, Life, Own, Shake; public long Who; public bool Mine; }
    internal sealed class Blower { public float Owed, R, Grown, For; public Vector3 At, Way; public bool Blows; public double Seen; }
    internal readonly List<Bubble> All = new();
    internal readonly Dictionary<long, Blower> Blowers = new();
    /// <summary>What's burst since it was last looked at: where, how big.</summary>
    internal readonly List<(Vector3 At, float R, Vector3 Go)> Burst = new();
    internal int Most = 160;
    private readonly Random by;
    private int turn;
    internal SoapBubbles(int seed = 0) => by = seed == 0 ? new Random() : new Random(seed);
    private float Some(float from, float to) => from + (to - from) * by.NextSingle();

    /// <summary>Someone's blowing (much: 0 to 1) through a ring there, that way. One grows on it, is let go of, the next one does.</summary>
    internal void Blow(long who, Vector3 ring, Vector3 way, float much, float scale, float dt, bool mine) {
        if(!Blowers.TryGetValue(who, out var b)) Blowers[who] = b = new Blower();
        (b.At, b.Way, b.Blows) = (ring, way, much > .15f);
        if(!b.Blows) { b.Grown = MathF.Max(0, b.Grown - dt * 6); return; }
        if(b.For <= 0) Next(b, scale);
        b.Grown += dt / b.For * (.35f + .65f * much);
        for(var k = 0; b.Grown >= 1 && k < 4; k++) {
            b.Grown -= 1;
            if(All.Count < Most) {
                var side = Vector3.Normalize(Vector3.Cross(way, MathF.Abs(way.Y) < .9f ? Vector3.UnitY : Vector3.UnitX)); var up = Vector3.Cross(side, way);
                var (s, c) = MathF.SinCos(Some(0, MathF.Tau)); var off = Some(0, .30f);
                // (small ones shoot off, a big one wobbles away)
                var fast = (.65f + .95f * much) * (1.25f - .45f * Math.Clamp(b.R / (.022f * scale), 0, 1)) * Some(.8f, 1.2f);
                All.Add(new Bubble { Who = who, Mine = mine, At = ring + way * (b.R * 1.02f), Go = Vector3.Normalize(way + (side * c + up * s) * off) * (fast * scale), R = b.R, Life = Some(3.2f, 9.5f), Own = Some(0, 60), Shake = 1 });
            }
            Next(b, scale);
        }
    }
    private void Next(Blower b, float scale) {
        // (more small ones than big ones)
        var k = by.NextSingle(); b.R = (.0070f + .0190f * k * k + .0050f * by.NextSingle()) * scale; b.For = .030f + b.R / scale * 6.5f;
    }
    /// <summary>The one on the ring yet: where, how big. Null: none.</summary>
    internal static (Vector3 At, float R)? OnRing(Blower b) {
        if(b.Grown < .06f || b.R <= 0) return null;
        var r = b.R * MathF.Pow(Math.Clamp(b.Grown, 0, 1), .42f); return (b.At + b.Way * (r * .92f), r);
    }

    /// <summary>All of them a moment on. hits: what a line from there, that far, comes up against (asked for a few of them a frame). touched: whether something's there that bursts one.</summary>
    internal void Step(float dt, float time, Func<Vector3, Vector3, bool>? hits, Func<Vector3, float, float, long, bool>? touched) {
        turn++;
        for(var i = All.Count - 1; i >= 0; i--) {
            var b = All[i]; b.Age += dt;
            var small = Math.Clamp(1 - b.R / .024f, 0, 1);
            // the air: slow, turning over, the same for those near each other. Warm breath in it: up a little at first, down in the end
            var a = b.At; var air = new Vector3(MathF.Sin(a.Y * 2.3f + time * .55f) + .6f * MathF.Sin(a.Z * 4.1f - time * .8f + b.Own * .05f), .45f * MathF.Sin(a.X * 3.1f + time * .7f) + .25f * MathF.Sin(a.Z * 2.7f - time * .5f),
                MathF.Cos(a.Y * 2.1f - time * .48f) + .6f * MathF.Cos(a.X * 3.7f + time * .75f + b.Own * .05f)) * .055f;
            air.Y += .105f * MathF.Exp(-b.Age * .75f) - (.030f + 1.5f * b.R) * (1 - MathF.Exp(-b.Age * .6f));
            b.Go = Vector3.Lerp(b.Go, air, 1 - MathF.Exp(-dt * (2.0f + 2.4f * small)));
            var to = b.At + b.Go * dt; b.Shake *= MathF.Exp(-dt * 2.2f);
            var gone = b.Age > b.Life || !float.IsFinite(to.LengthSquared());
            // (looked ahead now and then: as far as it'll be before it's looked at again)
            const int each = 6; if(!gone && hits != null && (i + turn) % each == 0) { var far = b.Go * (dt * each); var l = far.Length(); gone = l > 1e-5f && hits(b.At, far + far / l * b.R); }
            if(!gone && touched != null && (i + turn) % 2 == 0) gone = touched(to, b.R, b.Age, b.Who);
            if(gone) { if(float.IsFinite(to.LengthSquared())) Burst.Add((b.At, b.R, b.Go)); All.RemoveAt(i); continue; }
            b.At = to; All[i] = b;
        }
    }
    /// <summary>How it's to be drawn: a little longer one way than the other, shaken as it's let go of. Its skin: how thin by now (0 to 1).</summary>
    internal static (float Stretch, float Turn, float Thin) Look(in Bubble b, float time) {
        var w = .07f * b.Shake + .012f; return (1 + w * MathF.Sin(time * (26 - 500 * b.R) + b.Own), b.Own + time * .15f, Math.Clamp(b.Age / MathF.Max(b.Life, .1f), 0, 1));
    }
    internal void Clear() { All.Clear(); Blowers.Clear(); Burst.Clear(); }
}
