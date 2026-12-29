using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

// Which one the mouse is on: the prop's own box, a few pixels larger all round - more for a small one far off.
internal static class RpPlacedPick {
    internal readonly record struct Box(Vector3 At, Quaternion Turn, Vector3 Least, Vector3 Most);   // (At: its own origin in the world)
    /// <returns>Which, or -1. The nearest the ray goes through; else the one it passes closest by.</returns>
    internal static int On(Vector3 from, Vector3 way, float pixel, ReadOnlySpan<Box> all, float slack = 7) {
        int best = -1; float least = float.MaxValue;
        for(var i = 0; i < all.Length; i++) {
            ref readonly var b = ref all[i];
            var mid = b.At + Vector3.Transform((b.Least + b.Most) / 2, b.Turn);
            var along = Vector3.Dot(mid - from, way); if(along < .05f) continue;
            var half = (b.Most - b.Least) / 2; var reach = half.Length() + slack * pixel * along;
            if(Vector3.DistanceSquared(from + way * along, mid) > reach * reach) continue;
            var back = Quaternion.Inverse(b.Turn);
            Vector3 o = Vector3.Transform(from - mid, back), d = Vector3.Transform(way, back), big = half + new Vector3(slack * pixel * along);
            float a = 0, z = float.MaxValue;
            for(var k = 0; k < 3; k++) {
                float ok = o[k], dk = d[k], h = big[k];
                if(MathF.Abs(dk) < 1e-6f) { if(MathF.Abs(ok) > h) { z = -1; break; } continue; }
                float t0 = (-h - ok) / dk, t1 = (h - ok) / dk; if(t0 > t1) (t0, t1) = (t1, t0);
                a = MathF.Max(a, t0); z = MathF.Min(z, t1);
            }
            if(z < a) continue;
            // (straight over it goes before near it)
            var off = Vector3.Distance(from + way * along, mid) / MathF.Max(reach, .01f);
            var score = along * (1 + .35f * off);
            if(score < least) { least = score; best = i; }
        }
        return best;
    }
}

/// <summary>The boxes there are this frame, and which of them the mouse is on: looked for anew only when they or the mouse have moved.</summary>
internal sealed class PlacedBoxes {
    private List<RpPlacedPick.Box> boxes = new(), last = new();
    private (Vector3 From, Vector3 Way, float Pixel) ray;
    private int picked = -1;

    internal void Clear() => boxes.Clear();
    internal void Add(in RpPlacedPick.Box box) => boxes.Add(box);
    /// <returns>Which, in the order they were added, or -1.</returns>
    internal int On(Vector3 from, Vector3 way, float pixel) {
        // (the same boxes in the same order give the same index, even if it's another glass there now)
        var all = CollectionsMarshal.AsSpan(boxes);
        if(ray != (from, way, pixel) || !all.SequenceEqual(CollectionsMarshal.AsSpan(last))) {
            picked = RpPlacedPick.On(from, way, pixel, all);
            ray = (from, way, pixel);
            (boxes, last) = (last, boxes);
        }
        return picked;
    }
}
