using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Where on a body a kept point goes, in this reading of its skin or in another. Used by name alone (Globals.cs).</summary>
internal static class KeptAnchors {
    private const float KeptOnSkinMost = 0.02f;    // (m at rest: the skin's read a point every centimetre or so)
    private const float KeptOnWornMost = 0.015f;   // (m at rest: the same piece - the thinning may keep a point of it a little off)

    /// <summary>A skin point cum can stick to: not a shaft, the balls or a hand (it slides off them, on by), nor anything
    /// hung on a penis's or testicle's bones (a flaccid one, the balls - whatever part it was read as), nor hair, ears or
    /// a tail (it passes them by - skin only).</summary>
    internal static bool CumSticksTo(SkinCloud cloud, SkinVertex v) {
        if(v.Kind is ZoneKind.Penis or ZoneKind.Balls or ZoneKind.Hand) return false;
        var genital = cloud.GenitalBone ??= cloud.BoneNames.Select(n => n.StartsWith("iv_ochinko", StringComparison.Ordinal) || n.StartsWith("iv_funyachin", StringComparison.Ordinal) ||
                                                                       n.StartsWith("iv_kintama", StringComparison.Ordinal) || n.StartsWith("iv_tama", StringComparison.Ordinal)).ToArray();
        for(var w = 0; w < v.Bones.Length; w++) if(v.Weights[w] > 0.25f && v.Bones[w] < genital.Length && genital[v.Bones[w]]) return false;
        return !(v.Area == TouchArea.Hair || v.Kind is ZoneKind.Ears or ZoneKind.Tail);
    }

    /// <summary>The skin points nearest one (at rest, a couple of centimetres round it): for its smoothed facing.</summary>
    internal static int[] SkinAround(nint actor, int vertex) =>
        Skin(actor) is { } cloud ? SkinAround(cloud, vertex) : Array.Empty<int>();

    /// <summary>The same, from the skin itself (its grid: the cubes round the point, not every point).</summary>
    internal static int[] SkinAround(SkinCloud cloud, int vertex) {
        if(vertex < 0 || vertex >= cloud.Vertices.Count) return Array.Empty<int>();
        var centre = cloud.Vertices[vertex].Rest;
        var near = new List<(float D, int I)>();
        foreach(var i in cloud.RestGrid != null ? RestNear(cloud, centre) : Enumerable.Range(0, cloud.Vertices.Count)) {
            if(i == vertex) continue;
            var d = Vector3.DistanceSquared(cloud.Vertices[i].Rest, centre);
            if(d < 0.025f * 0.025f) near.Add((d, i));
        }
        near.Sort((a, b) => a.D.CompareTo(b.D));
        var take = Math.Min(8, near.Count);
        var result = new int[take];
        for(var i = 0; i < take; i++) result[i] = near[i].I;
        return result;
    }

    /// <summary>Where a skin point sits on the body at rest, and what it is - not Known: no such point.</summary>
    internal static KeptAnchor KeptAnchorOf(SkinCloud cloud, int vertex) {
        if(vertex < 0 || vertex >= cloud.Vertices.Count) return default;
        var v = cloud.Vertices[vertex];
        var normal = SafeNormal(v.RestNormal, Vector3.Zero);
        return new KeptAnchor(true, v.Rest, normal, v.OwnSkin, v.Model, v.OwnSkin ? KeptWornAlong(cloud, v.Rest, normal) : null, OldRest: v.OldRest);
    }

    /// <summary>The point a kept one goes on in a new reading: the nearest of the same kind that cum sticks to, facing
    /// about the same way (not round a fold onto the other side of it) - -1: none that near, or skin with something worn
    /// right over it (<paramref name="wornOver"/>).</summary>
    internal static int KeptPlace(SkinCloud cloud, KeptAnchor anchor, out bool wornOver) {
        wornOver = false;
        if(!anchor.Known) return -1;
        var most = anchor.OwnSkin ? KeptOnSkinMost : KeptOnWornMost;
        var best = most * most;
        var found = -1;
        foreach(var i in RestNear(cloud, anchor.Rest, anchor.Sent)) {
            var v = cloud.Vertices[i];
            if(v.OwnSkin != anchor.OwnSkin || (!anchor.OwnSkin && !anchor.Sent && v.Model != anchor.Model) || !CumSticksTo(cloud, v)) continue;
            if(anchor.Normal != Vector3.Zero && Vector3.Dot(SafeNormal(v.RestNormal, anchor.Normal), anchor.Normal) < 0.3f) continue;
            var d = Vector3.DistanceSquared(v.RestAt(anchor.Sent), anchor.Rest);
            if(d < best) { best = d; found = i; }
        }
        if(found >= 0 && anchor.Sent) anchor = anchor with { Rest = cloud.Vertices[found].FromWire(anchor.Rest) };
        // (sent by the one it's on, with something worn right there on their screen too: shown as they show it)
        if(found >= 0 && anchor.OwnSkin && !(anchor.Sent && anchor.WornThen == null) && KeptWornOver(cloud, anchor)) { wornOver = true; return -1; }
        return found;
    }

    /// <summary>The worn pieces right in front of a spot of skin at rest: out along its facing (to 2.5 cm), and a little
    /// to each side of that line - a garment's points can be a couple of centimetres apart, none of them right on it -
    /// null: none.</summary>
    internal static int[]? KeptWornAlong(SkinCloud cloud, Vector3 rest, Vector3 normal) {
        if(normal == Vector3.Zero) return null;
        var side = SafeNormal(Vector3.Cross(normal, MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX), Vector3.UnitX) * 0.007f;
        var side2 = Vector3.Cross(normal, side);   // (as long: the facing's one long, square to it)
        List<int>? found = null;
        for(var t = 0.003f; t <= 0.025f; t += 0.006f)
            for(var k = 0; k < 5; k++) {
                var off = k switch { 1 => side, 2 => -side, 3 => side2, 4 => -side2, _ => Vector3.Zero };
                if(cloud.Worn.TryGetValue(CubeKey(rest + normal * t + off, 0.01f), out var pieces))
                    foreach(var piece in pieces) if(!(found ??= new()).Contains(piece)) found.Add(piece);
            }
        return found?.ToArray();
    }

    /// <summary>Something worn right over a spot of skin at rest that wasn't there when the cum was kept - a top put on
    /// over it. What was there already (a neckline, a strap beside it, that the cum landed next to) doesn't count.</summary>
    internal static bool KeptWornOver(SkinCloud cloud, KeptAnchor anchor) {
        var now = KeptWornAlong(cloud, anchor.Rest, anchor.Normal);
        if(now == null) return false;
        foreach(var piece in now) if(anchor.WornThen == null || Array.IndexOf(anchor.WornThen, piece) < 0) return true;
        return false;
    }

    internal static bool KeptStrandLost(KeptStrand s) {
        foreach(var p in s.P) if(p.State == 2 && p.Vertex < 0) return true;
        return false;
    }
}
