using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;

namespace GrabbySlappy;

// The ways to pass out: going down, lying there, getting up again. Worked out with weight and limp joints outside the game, kept ten to a
// second (RpOutData.cs). Every bone's turn against the one before it, as a change from the rest - what FightPose.cs has too.
internal static class RpOutPose {
    internal enum Way : byte { Back, Side, Face, Knees, Wall, Chair, Table, HighTable, LowBar, Bar, HighBar }
    internal const int Bones = 18;
    internal static readonly string[] Names = { "n_hara", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao", "j_ude_a_l", "j_ude_b_l", "j_te_l", "j_ude_a_r", "j_ude_b_r", "j_te_r", "j_asi_a_l", "j_asi_b_l", "j_asi_d_l", "j_asi_a_r", "j_asi_b_r", "j_asi_d_r" };
    internal static readonly int[] Other = { 0, 1, 2, 3, 4, 5, 9, 10, 11, 6, 7, 8, 15, 16, 17, 12, 13, 14 };
    private const float PerSecond = 10;
    private sealed class Clip { public Vector3[] Hips = Array.Empty<Vector3>(); public Quaternion[] Turns = Array.Empty<Quaternion>(); public float Long; }
    private static readonly Clip[] clips = Read();

    private static Clip[] Read() {
        using var data = new BinaryReader(new DeflateStream(new MemoryStream(Convert.FromBase64String(RpOutData.Clips)), CompressionMode.Decompress));
        var all = new Clip[data.ReadByte()];
        for(var c = 0; c < all.Length; c++) {
            var n = data.ReadUInt16();
            var clip = all[c] = new Clip { Hips = new Vector3[n], Turns = new Quaternion[n * Bones], Long = (n - 1) / PerSecond };
            for(var f = 0; f < n; f++) {
                clip.Hips[f] = new Vector3(data.ReadInt16(), data.ReadInt16(), data.ReadInt16()) / 8192;
                for(var b = 0; b < Bones; b++) clip.Turns[f * Bones + b] = Quaternion.Normalize(new Quaternion(data.ReadInt16(), data.ReadInt16(), data.ReadInt16(), data.ReadInt16()));
            }
        }
        return all;
    }
    internal static float Falls(Way way) => clips[(int)way * 2].Long;
    internal static float Rises(Way way) => clips[(int)way * 2 + 1].Long;

    /// <summary>So far into going down (or getting up): every bone's turn, and where the hips are (of a body whose hips stand 1 m high at rest).</summary>
    internal static void Sample(Way way, bool up, float t, bool mirror, Span<Quaternion> turns, out Vector3 hips) {
        var clip = clips[(int)way * 2 + (up ? 1 : 0)];
        var at = Math.Clamp(t * PerSecond, 0, clip.Hips.Length - 1);
        var i = Math.Min((int)at, clip.Hips.Length - 2); var u = at - i;
        hips = Vector3.Lerp(clip.Hips[i], clip.Hips[i + 1], u);
        if(mirror) hips.X = -hips.X;
        for(var b = 0; b < Bones; b++) {
            var from = mirror ? Other[b] : b;
            var q = Quaternion.Slerp(clip.Turns[i * Bones + from], clip.Turns[(i + 1) * Bones + from], u);
            turns[b] = mirror ? new Quaternion(q.X, -q.Y, -q.Z, q.W) : q;
        }
    }

    /// <summary>How much of what the shoes lift them is gone, the hips so high (1: stood): none of it on their feet, all of it from their knees down.</summary>
    internal static float OffShoes(float hips) => Ease((.95f - hips) / .40f);

    /// <summary>Not a stone: breath, slow and deep, and now and then a hand or a foot jumps. From the clock and who it is - the same on every screen.</summary>
    internal static void Alive(Way way, Span<Quaternion> turns, double clock, uint seed, float much) {
        if(much <= 0) return;
        const float d = MathF.PI / 180;
        // (4.4 seconds a breath: in, out quicker, a rest)
        var b = (float)(clock / 4.4 + seed * .37 % 1); b -= MathF.Floor(b);
        var air = (b < .40f ? Ease(b / .40f) : 1 - Ease((b - .40f) / .38f)) * much;
        // (folded over something it's the back that lifts)
        var over = way is Way.Face or Way.Knees or >= Way.Table;
        turns[2] *= Quaternion.CreateFromAxisAngle(Vector3.UnitX, (over ? -1.0f : -1.3f) * air * d);
        turns[3] *= Quaternion.CreateFromAxisAngle(Vector3.UnitX, (over ? -.8f : -1.6f) * air * d);
        turns[4] *= Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1.4f * air * d);
        turns[6] *= Quaternion.CreateFromAxisAngle(Vector3.UnitZ, .8f * air * d);
        turns[9] *= Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -.8f * air * d);
        var n = Math.Floor(clock / 17); var k = seed * 53 + (uint)(long)n * 7919u; var t = (float)(clock - n * 17) - RpTipsy.Hash(k) * 14;
        if(t is < 0 or > 1.6f) return;
        var jump = MathF.Min(t / .07f, 1) * MathF.Exp(-MathF.Max(0, t - .07f) * 3.2f) * much;
        var which = (int)(RpTipsy.Hash(k + 1) * 3.99f);
        ReadOnlySpan<int> bone = stackalloc int[] { 8, 11, 14, 17 };
        turns[bone[which]] *= Quaternion.CreateFromAxisAngle(which < 2 ? Vector3.UnitZ : Vector3.UnitX, (which == 0 ? -14 : 14) * jump * d);
        turns[5] *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, (RpTipsy.Hash(k + 2) - .5f) * 7 * jump * d);
    }
    private static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    // ---------------------------------------------------------------- where

    /// <summary>What's round them, in metres of a body whose hips stand 1 m high: nothing there is a big number.</summary>
    internal struct Round { public float WallBehind, TableAhead, TableTop, FreeAhead, FreeBack, FreeLeft, FreeRight; public bool Sits; }

    /// <summary>The way that fits there. Lean: which way they're going over right now (x: to their left, y: ahead).</summary>
    internal static (Way Way, bool Mirror) Pick(in Round r, Vector2 lean, uint seed) {
        var other = (seed & 1) == 1;
        if(r.TableAhead < .42f && r.Sits && r.TableTop is > .60f and < .84f) return (r.TableTop < .72f ? Way.Table : Way.HighTable, other);
        if(r.Sits) return (Way.Chair, other);
        if(r.TableAhead < .45f && r.TableTop is > .84f and < 1.18f) return (r.TableTop < .95f ? Way.LowBar : r.TableTop < 1.05f ? Way.Bar : Way.HighBar, other);
        if(r.WallBehind < .45f) return (Way.Wall, other);
        // the floor: over the way they lean, if there's room to lie
        Span<(Way, bool, float)> ways = stackalloc (Way, bool, float)[] {
            (Way.Back, other, Fits(r.FreeBack, 1.25f) - lean.Y), (Way.Side, false, Fits(MathF.Min(r.FreeLeft, r.FreeBack), .85f) + lean.X), (Way.Side, true, Fits(MathF.Min(r.FreeRight, r.FreeBack), .85f) - lean.X),
            (Way.Face, other, Fits(r.FreeAhead, 1.2f) + lean.Y), (Way.Knees, other, Fits(r.FreeAhead, .75f) + .55f * lean.Y - .1f),
        };
        var best = 0;
        for(var i = 1; i < ways.Length; i++) if(ways[i].Item3 > ways[best].Item3) best = i;
        return (ways[best].Item1, ways[best].Item2);
        static float Fits(float free, float needs) => free >= needs ? 0 : -4 * (needs - free) / needs - 1;
    }
}
