using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy;

// Each one's cum in their own colour: what's flying, landing and settling sorted by whose it is - each look on stand-ins
// of its own (yours on the live ones you always had, each pair's on a few more kept for them while theirs is out).
internal sealed partial class FluidLooks {
    internal static readonly nint[] OtherLiveSlots = { 39, 40, 41, 42, 43, 44 };
    private readonly Dictionary<string, List<nint>> liveLookSlots = new();

    /// <summary>(The bone update) what's out now, by look - yours first (always: its stand-in kept ready), then the others'.</summary>
    internal List<(string Look, List<ShotPiece> Blobs, List<CumStrand> Strands, bool Mine)> LiveLookGroups(nint me) {
        var lookOf = new Dictionary<nint, string>();
        string Look(nint from) {
            if(from == 0) from = me;
            if(!lookOf.TryGetValue(from, out var look)) lookOf[from] = look = CumLookOf(from);
            return look;
        }
        var mine = Look(me);
        var groups = new Dictionary<string, (List<ShotPiece> Blobs, List<CumStrand> Strands)> { [mine] = (new(), new()) };
        foreach(var p in shotPieces) {
            if(p.Stage is < 1 or > 5) continue;
            var look = Look(p.From);
            if(!groups.TryGetValue(look, out var g)) groups[look] = g = (new(), new());
            g.Blobs.Add(p);
        }
        foreach(var s in cumStrands) {
            if(!s.On) continue;
            var look = Look(s.From);
            if(!groups.TryGetValue(look, out var g)) groups[look] = g = (new(), new());
            g.Strands.Add(s);
        }
        var list = new List<(string, List<ShotPiece>, List<CumStrand>, bool)> { (mine, groups[mine].Blobs, groups[mine].Strands, true) };
        foreach(var (look, g) in groups.OrderBy(x => x.Key, StringComparer.Ordinal))
            if(look != mine) list.Add((look, g.Blobs, g.Strands, false));
        return list;
    }

    /// <summary>The live stand-ins a look gets: yours, the two it always had; a pair's, its own from the spare ones (kept
    /// for it while it's out - as many as it needs, as there are).</summary>
    internal List<nint> LiveSlotsFor(string look, bool mine, int need) {
        if(mine) return CumShotSlots.Take(Math.Clamp(need, 1, CumShotSlots.Length)).ToList();
        if(!liveLookSlots.TryGetValue(look, out var slots)) liveLookSlots[look] = slots = new List<nint>();
        while(slots.Count > need) slots.RemoveAt(slots.Count - 1);
        while(slots.Count < need) {
            var free = Array.Find(OtherLiveSlots, x => !liveLookSlots.Values.Any(l => l.Contains(x)));
            if(free == 0) break;
            slots.Add(free);
        }
        return slots;
    }

    /// <summary>The spare live stand-ins no look used this frame: free for another.</summary>
    internal void ReleaseLiveSlots(HashSet<nint> used) {
        foreach(var look in liveLookSlots.Keys.ToList()) {
            liveLookSlots[look].RemoveAll(x => !used.Contains(x));
            if(liveLookSlots[look].Count == 0) liveLookSlots.Remove(look);
        }
    }

    internal static bool OtherLiveSlot(nint leashed) => Array.IndexOf(OtherLiveSlots, leashed) >= 0;
}
