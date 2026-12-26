using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>What's out now in one look, and the stand-ins it's drawn on.</summary>
internal sealed class LiveLook(string look) {
    internal string Look => look;
    internal List<Plugin.ShotPiece> Blobs { get; } = new();
    internal List<Plugin.CumStrand> Strands { get; } = new();
    internal List<nint> Slots { get; } = new();
    /// <summary>As many stand-ins as all of it takes.</summary>
    internal int Need => Math.Max((Blobs.Count + ShotPerStandIn - 1) / ShotPerStandIn, (Strands.Count + StrandTubes - 1) / StrandTubes);
    internal void Empty() { Blobs.Clear(); Strands.Clear(); }
}

// Each one's cum in their own colour: what's flying, landing and settling sorted by whose it is - each look on stand-ins
// of its own (yours on the live ones you always had, each pair's on a few more kept for them while theirs is out).
internal sealed partial class FluidLooks {
    private LiveLook yours = new(string.Empty);
    private readonly List<LiveLook> others = new();   // (each with its stand-ins, for as long as it's out)
    private readonly List<LiveLook> live = new();     // (this frame's, as they're drawn)

    /// <summary>(The bone update) what's out now, by look - yours first (always: its stand-in kept ready), then the others'. The same
    /// list each time: good till it's asked again.</summary>
    internal List<LiveLook> Live(nint me, Plugin.ShotPiece[] pieces, Plugin.CumStrand[] strands) {
        using var lent = Spare.Map(out Dictionary<nint, string> lookOf);
        string Look(nint from) {
            if(from == 0) from = me;
            if(!lookOf.TryGetValue(from, out var look)) lookOf[from] = look = LookOf(from);
            return look;
        }
        var mine = Look(me);
        if(yours.Look != mine) yours = new(mine);
        yours.Empty();
        foreach(var one in others) one.Empty();
        foreach(var p in pieces) if(p.Stage is >= 1 and <= 5) Its(Look(p.From)).Blobs.Add(p);
        foreach(var s in strands) if(s.On) Its(Look(s.From)).Strands.Add(s);
        others.Sort(static (a, b) => string.CompareOrdinal(a.Look, b.Look));
        live.Clear();
        live.Add(yours);
        yours.Slots.Clear();
        for(var i = 0; i < Math.Clamp(yours.Need, 1, FluidSlots.Shots.Length); i++) yours.Slots.Add(FluidSlots.Shots[i]);
        foreach(var one in others) {
            if(one.Need == 0) continue;
            GiveSlots(one);
            live.Add(one);
        }
        // (those not out any more: their stand-ins free for another - from the next frame on)
        others.RemoveAll(static one => one.Need == 0);
        return live;
    }

    private LiveLook Its(string look) {
        if(look == yours.Look) return yours;
        foreach(var one in others) if(one.Look == look) return one;
        var made = new LiveLook(look);
        others.Add(made);
        return made;
    }

    /// <summary>The live stand-ins a pair's look gets: its own from the spare ones (kept for it while it's out - as many as it
    /// needs, as there are).</summary>
    private void GiveSlots(LiveLook one) {
        while(one.Slots.Count > one.Need) one.Slots.RemoveAt(one.Slots.Count - 1);
        while(one.Slots.Count < one.Need && FreeSlot() is var free and not 0) one.Slots.Add(free);
    }

    private nint FreeSlot() {
        foreach(var slot in FluidSlots.OthersShots) {
            var taken = false;
            foreach(var one in others) taken |= one.Slots.Contains(slot);
            if(!taken) return slot;
        }
        return 0;
    }
}
