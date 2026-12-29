using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>The tops of the card tables that are out, for whatever's put down or thrown: none of them is the game's own.</summary>
internal static class TableTops {
    private static (CardFrame Table, CardKind Kind, long Item)[] tops = [];

    internal static IReadOnlyList<(CardFrame Table, CardKind Kind, long Item)> All => tops;
    internal static void Are((CardFrame Table, CardKind Kind, long Item)[] now) => tops = now;

    /// <summary>The first of them that way. False: none, as far as that.</summary>
    internal static bool Hit(Vector3 from, Vector3 way, float far, out Vector3 at) {
        at = default; if(way.Y > -.02f) return false; var least = far;
        foreach(var (table, kind, _) in tops) { var t = (table.At.Y + table.High - from.Y) / way.Y; if(t <= 0 || t >= least) continue; var hit = from + way * t; var own = table.Own(hit); if(CardTable.Off(kind, new(own.X, own.Y)) > -.01f) continue; (least, at) = (t, hit); }
        return least < far;
    }
}
