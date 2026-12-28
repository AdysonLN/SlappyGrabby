using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Your own body's outline as a held arm goes by it (ElbowSwing.cs): BodyRound's, twice as fine, at the middle of your skin in each
// cell and not its furthest point, and how deep something is in it by the skin's own slope there, not straight in to the spine.
// Measured against the drawn triangles 2026-12-21, points up to 4 cm in: by BodyRound's they read 3 cm deeper than they are (over
// the chest up to 6), by this one half a centimetre off. 3 cm fatter than you, there was no way in front of you to your other arm
// hanging at your side, and the hand went for it round behind your back.
public sealed partial class Plugin {
    private const int OutlineHigh = 46, OutlineWide = 32;            // (rows up, and ways round)
    private const float OutlineLow = -0.3f, OutlineTall = 0.025f;    // (m: the rows from here up, against the hips - this tall each)
    private const float OutlineSkin = 0.03f;                         // (m: a cell's skin is what's this near its furthest - not the back of a fold)
    private const int OutlineFrames = 24;                            // (read bit by bit: all of you in this many frames)

    private sealed class ArmOutline {
        public bool Ready;
        public SkinCloud? Cloud;
        public int[] Points = Array.Empty<int>();
        public int Next;
        public readonly List<(int Cell, float Off)> Seen = new();
        public readonly float[] Far = new float[OutlineHigh * OutlineWide], Most = new float[OutlineHigh * OutlineWide], Some = new float[OutlineHigh * OutlineWide];

        /// <summary>How deep under your trunk's skin a point is (over 0), in model units.</summary>
        public float Deep(in BodyRound round, Vector3 p) {
            var (high, off, way) = round.Of(p);
            var h = (high * round.Unit - OutlineLow) / OutlineTall - 0.5f;
            var r = way / (2 * MathF.PI) * OutlineWide;
            if(!(h > -1 && h < OutlineHigh)) return -off;
            int h0 = (int)MathF.Floor(h), r0 = (int)MathF.Floor(r);
            float One(int a, int b) => a < 0 || a >= OutlineHigh ? 0 : Far[a * OutlineWide + ((b % OutlineWide) + OutlineWide) % OutlineWide];
            float fh = h - h0, fr = r - r0;
            float a = One(h0, r0), b = One(h0, r0 + 1), c = One(h0 + 1, r0), d = One(h0 + 1, r0 + 1);
            float low = a + (b - a) * fr, top = c + (d - c) * fr;
            var deep = low + (top - low) * fh - off * round.Unit;
            var up = (top - low) / OutlineTall;
            var across = ((b - a) * (1 - fh) + (d - c) * fh) / (2 * MathF.PI / OutlineWide) / MathF.Max(off * round.Unit, 0.03f);
            return deep / MathF.Sqrt(1 + up * up + across * across) / round.Unit;
        }
    }

    /// <summary>Your outline read on by a frame's worth (all of it the first time), in <paramref name="round"/>'s frame.</summary>
    private unsafe void ReadOutline(ArmOutline outline, Body body, hkaPose* pose, SkinCloud cloud, in BodyRound round) {
        if(outline.Cloud != cloud) {
            (outline.Cloud, outline.Points, outline.Next, outline.Ready) = (cloud, RowOf(cloud).Trunk, 0, false);
            outline.Seen.Clear();
        }
        var till = outline.Ready ? Math.Min(outline.Points.Length, outline.Next + outline.Points.Length / OutlineFrames + 1) : outline.Points.Length;
        var row = RowOf(cloud);
        for(; outline.Next < till; outline.Next++) {
            if(!RowAt(body, pose, cloud, row, outline.Points[outline.Next], out var at)) continue;
            var (high, off, way) = round.Of(at);
            var up = (high * round.Unit - OutlineLow) / OutlineTall;
            if(!(up >= 0 && up < OutlineHigh) || !float.IsFinite(off)) continue;
            outline.Seen.Add(((int)up * OutlineWide + (((int)MathF.Round(way / (2 * MathF.PI) * OutlineWide) % OutlineWide) + OutlineWide) % OutlineWide, MathF.Min(off * round.Unit, RoundFarthest)));
        }
        if(outline.Next < outline.Points.Length) return;
        float[] far = outline.Far, most = outline.Most, some = outline.Some;
        Array.Clear(far);
        Array.Clear(most);
        Array.Clear(some);
        foreach(var (cell, off) in outline.Seen) most[cell] = MathF.Max(most[cell], off);
        foreach(var (cell, off) in outline.Seen) if(off > most[cell] - OutlineSkin) { far[cell] += off; some[cell]++; }
        for(var i = 0; i < far.Length; i++) if(some[i] > 0) far[i] /= some[i];
        // (cells the points missed: closed from the ones either side)
        for(var h = 0; h < OutlineHigh; h++) {
            var line = h * OutlineWide;
            var first = 0;
            while(first < OutlineWide && some[line + first] <= 0) first++;
            for(int a = first, done = 0; first < OutlineWide && done < OutlineWide;) {
                var gap = 1;
                while(gap < OutlineWide && some[line + (a + gap) % OutlineWide] <= 0) gap++;
                var b = (a + gap) % OutlineWide;
                if(gap < OutlineWide / 2) for(var k = 1; k < gap; k++) far[line + (a + k) % OutlineWide] = far[line + a] + (far[line + b] - far[line + a]) * k / gap;
                done += gap;
                a = b;
            }
        }
        outline.Ready = true;
        outline.Next = 0;
        outline.Seen.Clear();
    }
}
