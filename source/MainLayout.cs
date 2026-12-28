using System;

namespace GrabbySlappy;

/// <summary>Reorderable card sections displayed in the main plugin window.</summary>
public enum MainSection { Toolbar, RightNow, Together, Fun, Dps, Sync }

/// <summary>Computes main window section ordering, drag-and-drop insertion indices, and smooth row slide transitions.</summary>
internal static class MainLayout {
    internal static MainSection[] Default() => Enum.GetValues<MainSection>();

    internal static bool Valid(MainSection[]? order) {
        if(order == null || order.Length != (int)MainSection.Sync + 1) return false;
        var seen = 0;
        foreach(var section in order) {
            if((uint)section >= order.Length) return false;
            var bit = 1 << (int)section;
            if((seen & bit) != 0) return false;
            seen |= bit;
        }
        return true;
    }

    internal static bool ShareRow(MainSection first, MainSection second) =>
        (first, second) is (MainSection.Together, MainSection.Fun) or (MainSection.Fun, MainSection.Together);

    internal static int DropIndex(ReadOnlySpan<float> edges, int from, float top) {
        // Cross a neighbour's midpoint with the leading edge, even for an expanded Sync card.
        var bottom = top + edges[from + 1] - edges[from];
        var to = from;
        if(top < edges[from]) {
            while(to > 0 && top < (edges[to - 1] + edges[to]) / 2) to--;
        } else {
            while(to + 2 < edges.Length && bottom > (edges[to + 1] + edges[to + 2]) / 2) to++;
        }
        return to;
    }

    internal static float RowPosition(ReadOnlySpan<float> edges, int index, int from, int to) {
        if(index > from && index <= to) return edges[index] - (edges[from + 1] - edges[from]);
        if(index < from && index >= to) return edges[index] + (edges[from + 1] - edges[from]);
        return edges[index];
    }

    internal static float Blend(float seconds) => 1 - MathF.Exp(-26 * MathF.Max(0, seconds));

    internal static float Slide(float current, float target, float blend) =>
        MathF.Abs(current - target) < 0.5f ? target : current + (target - current) * blend;

    /// <summary>What's shown with this one out of sight. (The order itself keeps it, in its place)</summary>
    internal static MainSection[] Without(MainSection[] order, MainSection hidden) => Array.FindAll(order, s => s != hidden);

    /// <summary>One to where another is now, whatever is out of sight between them.</summary>
    internal static void Move(MainSection[] order, MainSection section, MainSection to) => Move(order, Array.IndexOf(order, section), Array.IndexOf(order, to));

    internal static void Move(MainSection[] order, int from, int to) {
        var section = order[from];
        if(from < to) Array.Copy(order, from + 1, order, from, to - from);
        if(from > to) Array.Copy(order, to, order, to + 1, from - to);
        order[to] = section;
    }
}
