using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Where a kept point sat on the body at rest - its spot, its facing, whether that was the skin itself or
/// something worn, which piece it was in, and (skin) the worn pieces already right in front of it then. Not Known:
/// no such point. Sent: a pair's, as they sent it - any worn piece of theirs (the pieces' numbers are each screen's own),
/// and what was worn in front of it known only as nothing (WornThen empty) or as something (null: shown as they show it) -
/// CumKeepSync.cs.</summary>
internal readonly record struct KeptAnchor(bool Known, Vector3 Rest, Vector3 Normal, bool OwnSkin, int Model, int[]? WornThen, bool Sent = false);

/// <summary>Where on a body a kept point goes, in this reading of its skin or in another. Used by name alone (Globals.cs).</summary>
internal static class KeptAnchors {
    private const float KeptOnSkinMost = 0.02f;    // (m at rest: the skin's read a point every centimetre or so)
    private const float KeptOnWornMost = 0.015f;   // (m at rest: the same piece - the thinning may keep a point of it a little off)

    /// <summary>Where a skin point sits on the body at rest, and what it is - not Known: no such point.</summary>
    internal static KeptAnchor KeptAnchorOf(SkinCloud cloud, int vertex) {
        if(vertex < 0 || vertex >= cloud.Vertices.Count) return default;
        var v = cloud.Vertices[vertex];
        var normal = SafeNormal(v.RestNormal, Vector3.Zero);
        return new KeptAnchor(true, v.Rest, normal, v.OwnSkin, v.Model, v.OwnSkin ? KeptWornAlong(cloud, v.Rest, normal) : null);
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
        foreach(var i in RestNear(cloud, anchor.Rest)) {
            var v = cloud.Vertices[i];
            if(v.OwnSkin != anchor.OwnSkin || (!anchor.OwnSkin && !anchor.Sent && v.Model != anchor.Model) || !CumSticksTo(cloud, v)) continue;
            if(anchor.Normal != Vector3.Zero && Vector3.Dot(SafeNormal(v.RestNormal, anchor.Normal), anchor.Normal) < 0.3f) continue;
            var d = Vector3.DistanceSquared(v.Rest, anchor.Rest);
            if(d < best) { best = d; found = i; }
        }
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
