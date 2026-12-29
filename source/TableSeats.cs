using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Who sits at a card table or a board of ours: the game doesn't know them for sat.</summary>
internal static class TableSeats {
    private static HashSet<nint> taken = new();        // (another one each time it changes: asked while bodies are posed as well)

    internal static bool Has(nint who) => taken.Contains(who);
    internal static void Are(HashSet<nint>? now) { if(!taken.SetEquals(now ?? (IEnumerable<nint>)Array.Empty<nint>())) taken = now ?? new(); }
}
