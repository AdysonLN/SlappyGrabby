using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace GrabbySlappy;

// When what's ours in the world is taken away: never while something may still be drawing it, never twice, and never what's somebody
// else's by now. No game in here: what it asks of it is given to it (OwnObjectsGame.cs, RpWeapon.cs), or made up: tests/OwnObjects.

/// <summary>The characters we made, each by its slot and where it was made. Another one in that slot isn't ours: ours is gone then, never
/// "moved". (The game makes characters in a fixed store: somebody else's made in the same slot can be at the same address too. So one
/// that's gone has to be noticed while its slot's empty: those let go of are looked at every time.)</summary>
/// <param name="at">Who's in a slot, 0: nobody.</param>
/// <param name="hide">...hidden: the game takes its model down.</param>
/// <param name="delete">...taken away.</param>
internal sealed class OwnCharacters(Func<ushort, nint> at, Action<ushort> hide, Action<ushort> delete) {
    internal const double GoneAfter = .3;   // (seconds hidden before it's taken away)

    private readonly object gate = new();
    private readonly Dictionary<ushort, nint> made = new();
    private readonly List<(ushort Index, nint Address, double At)> going = new();

    internal int Count { get { lock(gate) return made.Count; } }
    internal (ushort Index, nint Address)[] All { get { lock(gate) return made.Select(m => (m.Key, m.Value)).ToArray(); } }

    /// <summary>Is the one we made still in its slot?</summary>
    internal bool There(ushort index, nint address) => address != 0 && at(index) == address;

    internal void Made(ushort index, nint address) {
        lock(gate) {
            made[index] = address;
            going.RemoveAll(g => g.Index == index);   // (its slot was free: the one that was to go has gone by itself)
        }
    }

    /// <summary>Found gone by itself (a zone change, the game cleared it): what's in its slot later is someone else's.</summary>
    internal void Forget(ushort index, nint address) { lock(gate) if(made.TryGetValue(index, out var ours) && ours == address) made.Remove(index); }

    /// <summary>Hidden now, taken away a moment later (Step) - or at once. Nothing's done to another one in its slot.</summary>
    internal void LetGo(ushort index, nint address, double now, bool atOnce) {
        lock(gate) {
            Forget(index, address);
            if(!There(index, address)) return;
            var before = going.FindIndex(g => g.Index == index && g.Address == address);
            if(before >= 0 && !atOnce) return;
            if(before >= 0) going.RemoveAt(before);
            if(!atOnce) going.Add((index, address, now));
        }
        hide(index);
        if(atOnce) delete(index);
    }

    /// <summary>Let go of - hidden, and there a moment still.</summary>
    internal bool Going(nint address) { lock(gate) return going.Exists(g => g.Address == address); }

    /// <summary>Those hidden long enough taken away - or all of them.</summary>
    internal void Step(double now, bool all) {
        while(true) {
            ushort index;
            lock(gate) {
                going.RemoveAll(g => !There(g.Index, g.Address));
                var due = going.FindIndex(g => all || now - g.At >= GoneAfter);
                if(due < 0) return;
                index = going[due].Index;
                going.RemoveAt(due);   // (first: should it fail, it's not tried again)
            }
            delete(index);
        }
    }
}

/// <summary>The loose models let go of: hidden at once, destroyed once they've been hidden for a moment and aren't loading any more - and only
/// those the world still has. What it hasn't, the game's freed: not touched again. All of it in the game's tick.</summary>
/// <param name="world">All that's in the world, put in the set. False: there's no world.</param>
/// <param name="loaded">Has it loaded, or failed to?</param>
internal sealed class RetiredModels(Func<HashSet<nint>, bool> world, Func<nint, bool> loaded, Action<nint> hide, Action<nint> destroy) {
    internal const double HiddenFor = .3, LoadsAtMost = 6;   // (seconds. Longer than that: it's not going to load)

    private sealed class One { public nint Model; public double MadeAt, At; public Action? Ended; public bool Hidden; }
    private readonly List<One> ones = new();
    private readonly HashSet<nint> there = new();

    internal int Count => ones.Count;

    /// <param name="ended">(Still loading) told once that's over, one way or another.</param>
    internal void Add(nint model, double madeAt, double now, Action? ended) {
        if(model == 0 || ones.Exists(o => o.Model == model)) return;
        ones.Add(new One { Model = model, MadeAt = madeAt, At = now, Ended = ended });
    }

    /// <summary>(Every tick, after the last was let go of.) All: every one now, whatever it's doing.</summary>
    /// <returns>How many the world hadn't any more.</returns>
    internal int Step(double now, bool all = false) {
        if(ones.Count == 0) return 0;
        there.Clear();
        if(!world(there)) there.Clear();
        var gone = 0;
        for(var i = ones.Count - 1; i >= 0; i--) {
            var one = ones[i];
            var has = there.Contains(one.Model);
            if(has && !one.Hidden) { hide(one.Model); one.Hidden = true; }
            var ended = !has || all || now - one.MadeAt >= LoadsAtMost || loaded(one.Model);
            if(ended) { one.Ended?.Invoke(); one.Ended = null; }
            if(has && !all && (!ended || now - one.At < HiddenFor)) continue;
            ones.RemoveAt(i);   // (first: should it fail, it's not tried again)
            if(has) destroy(one.Model); else gone++;
        }
        return gone;
    }
}

/// <summary>Something asked of another thread that's not to be done any more once we've stopped waiting for it.</summary>
internal sealed class LastJob(Action work) {
    private int state;   // (0 not begun, 1 begun, 2 called off)
    internal void Run() { if(Interlocked.CompareExchange(ref state, 1, 0) == 0) work(); }
    /// <summary>False: too late, it's begun.</summary>
    internal bool CallOff() => Interlocked.CompareExchange(ref state, 2, 0) == 0;
}
