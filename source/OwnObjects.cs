using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace GrabbySlappy;

// When what's ours in the world is taken away: never while something may still be drawing it, never twice, and never what's somebody
// else's by now. No game in here: what it asks of it is given to it (OwnObjectsGame.cs), or made up: tests/OwnObjects.

/// <summary>Whether one of ours is still there: hidden and about to be taken away - or not there any more, for good.</summary>
internal enum OwnIs { There, Going, Gone }

/// <summary>One character of ours, given out as it's made (OwnCharacters.Made) and kept by whoever wanted it. Asked each time whether it's
/// there. Another one in its slot isn't ours: ours is gone then, never "moved" - and once it was seen gone it stays gone, whoever's made
/// there after. (The game makes characters in a fixed store: the next one in that slot is at the same address. One of ours made there is
/// told apart always; somebody else's only if the slot was looked at in between - every bone update does.)</summary>
/// <param name="at">Who's in a slot, 0: nobody.</param>
internal sealed class Own(Func<ushort, nint> at, ushort index, nint address) {
    /// <summary>None made: gone from the start.</summary>
    internal static readonly Own None = new(_ => 0, ushort.MaxValue, 0);

    internal readonly ushort Index = index;
    internal readonly nint Address = address;   // (where it was made: it stays, to forget by what was kept of it)
    /// <summary>Hidden since then.</summary>
    internal double? HiddenAt;
    private volatile bool gone = address == 0;

    internal OwnIs Is {
        get {
            if(!gone && at(Index) != Address) gone = true;
            return gone ? OwnIs.Gone : HiddenAt != null ? OwnIs.Going : OwnIs.There;
        }
    }
    internal bool There => Is == OwnIs.There;
    internal void Over() => gone = true;
}

/// <summary>The characters we made: those there, and those let go of.</summary>
/// <param name="at">Who's in a slot, 0: nobody.</param>
/// <param name="hide">...hidden: the game takes its model down.</param>
/// <param name="delete">...taken away.</param>
internal sealed class OwnCharacters(Func<ushort, nint> at, Action<ushort> hide, Action<ushort> delete) {
    internal const double GoneAfter = .3;   // (seconds hidden before it's taken away)

    private readonly object gate = new();   // (as far as read all of it's on the game's thread, unloading too: kept till that's been seen)
    private readonly List<Own> made = new(), going = new();
    private readonly List<(Own[] Of, Action Then)> after = new();

    internal int Count { get { lock(gate) return made.Count; } }
    internal Own[] All { get { lock(gate) return made.ToArray(); } }

    /// <summary>Made, but not in the game's list of skeletons yet.</summary>
    internal int WaitingForDraw(Func<nint, bool> drawn) {
        lock(gate) {
            var waiting = 0;
            foreach(var one in made) if(one.There && !drawn(one.Address)) waiting++;
            return waiting;
        }
    }

    internal Own Made(ushort index, nint address) {
        var own = new Own(at, index, address);
        lock(gate) {
            // (its slot was free: whoever of ours was in it has gone by itself)
            foreach(var old in made) if(old.Index == index) old.Over();
            foreach(var old in going) if(old.Index == index) old.Over();
            made.Add(own);
        }
        return own;
    }

    /// <summary>Hidden now, taken away a moment later (Step) - or at once. Nothing's done to another one in its slot.</summary>
    internal void LetGo(Own own, double now, bool atOnce) {
        lock(gate) {
            made.Remove(own);
            var state = own.Is;
            if(state == OwnIs.Gone || state == OwnIs.Going && !atOnce) return;
            going.Remove(own);
            own.HiddenAt = now;
            if(!atOnce) going.Add(own);
        }
        hide(own.Index);
        if(atOnce) Delete(own);
    }

    /// <summary>Let go of - hidden, and there a moment still.</summary>
    internal bool Going(nint address) { lock(gate) return going.Exists(g => g.Address == address && g.Is == OwnIs.Going); }

    /// <summary>(Every bone update) who has gone by themselves noticed; those hidden long enough taken away - or all of them.</summary>
    internal void Step(double now, bool all) {
        while(Due(now, all) is { } own) Delete(own);
        while(Told() is { } then) then();
    }

    /// <summary>Done once everyone let go of by now is gone (in Step) - at once if nobody's still going: what they were drawn with is taken
    /// away after them.</summary>
    internal void OnceGone(Action then) {
        lock(gate) {
            going.RemoveAll(static g => g.Is == OwnIs.Gone);
            if(going.Count > 0) { after.Add((going.ToArray(), then)); return; }
        }
        then();
    }

    private Action? Told() {
        lock(gate) {
            for(var i = 0; i < after.Count; i++) {
                var (of, then) = after[i];
                if(!Array.TrueForAll(of, static o => o.Is == OwnIs.Gone)) continue;
                after.RemoveAt(i);   // (first, as above)
                return then;
            }
            return null;
        }
    }

    private Own? Due(double now, bool all) {
        lock(gate) {
            made.RemoveAll(static m => m.Is == OwnIs.Gone);
            going.RemoveAll(static g => g.Is == OwnIs.Gone);
            for(var i = 0; i < going.Count; i++) {
                var own = going[i];
                if(!all && now - own.HiddenAt < GoneAfter) continue;
                going.RemoveAt(i);   // (first: should it fail, it's not tried again)
                return own;
            }
            return null;
        }
    }

    private void Delete(Own own) { try { delete(own.Index); } finally { own.Over(); } }
}

/// <summary>The loose models - and lights - let go of: hidden at once, destroyed once they've been hidden for a moment and aren't loading any more - and only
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

    /// <summary>A new one of ours made there: the one let go of at that address was freed by the game, and nobody had looked since. The
    /// world has the address again, so it'd be the new one that's destroyed.</summary>
    internal void Made(nint model) {
        if(ones.Find(o => o.Model == model) is not { } old) return;
        ones.Remove(old);
        old.Ended?.Invoke();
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
