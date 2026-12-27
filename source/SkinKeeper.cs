using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>What the keeper has to know of a skin (SkinCloud.cs): whose, of what, and whether it's read.</summary>
internal abstract class KeptSkin {
    public string Signature = string.Empty;   // the resolved outfit, shared across redraws. Empty: it couldn't be read whole
    public string Ident = string.Empty;       // (who it's of, wherever they are. Empty: can't be told - not kept once they've gone)
    public uint Number;                       // (which one was at the address as it was last asked for: another by now, and it isn't theirs. 0: couldn't be told)
    public long CheckedAt;                    // when it was last asked for (ms)
    public long Bytes;                        // (about, with the decoded outfit it was read from: set before it's Done)
    public bool IncludeGhostHand;             // requested while reading, attached once Done
    public volatile bool Done;
    internal virtual bool Outdated => false;  // (of a draw that's gone, though they may wear the same again: not given out any more)
}

/// <summary>What it asks of the game.</summary>
internal sealed class SkinWorld<T> {
    // A cached skin may already be back at the same address when the first request ends.
    internal sealed class Ghost(T skin, uint number) {
        internal T Skin => skin;
        internal uint Number => number;
    }
    internal required Func<long> Now { get; init; }                 // (ms)
    internal required Func<nint, string> Ident { get; init; }       // who's at an address, empty: can't be told
    internal required Func<nint, uint> Number { get; init; }        // which one it is that's at an address: another number, another one. 0: can't be told
    internal required Func<nint, string?> Worn { get; init; }       // what they're drawn with. Null: can't be said in this frame
    internal required Func<nint, bool> Near { get; init; }          // there, and not far off
    internal required Func<nint, bool> There { get; init; }         // still to be read
    internal required Func<nint, bool> First { get; init; }         // read before the others: you, and whoever your hands are on
    internal required Func<nint, bool, bool> Rests { get; init; }   // reading them - or their ghost's hand - failed a moment ago: not begun again yet
    internal required Action<nint, T> Read { get; init; }           // begins reading it, as they are now: Finish at once or on a later frame
    internal required Action<nint, Ghost> Upgrade { get; init; }
    internal required Action<nint, T, string> Changed { get; init; }   // about to be read again: what they had is another by now
    internal required Action<nint> Dropped { get; init; }           // let go of: what was made from it goes too
}

/// <summary>Whose skin is there, and for how long: nobody else lets go of one. It's asked for, read in the background and given out once it's through;
/// what's worn another by then: read again. Gone, it isn't given out from that moment, but kept a while under who it was and what they wore: somebody
/// only redrawn, or back at another address, has it again once its files match. Its points don't change, so whoever still reads a dropped one
/// (a ghost made beside the frame) can go on to its end. Two are read at once, no more: a crowd come into view at the same moment took every core, and
/// the memory for all of their models. The others wait for a turn. No game in here (tests/SkinKeeper).</summary>
internal sealed class SkinKeeper<T>(SkinWorld<T> world) where T : KeptSkin, new() {
    internal const long GoneMs = 10_000;         // (somebody gone, or in other clothes: theirs is kept this long)
    private const int GoneMost = 16;             // (...of this many: some MB each)
    internal const int AtOnce = 2;
    private const long WaitMs = 10_000;          // (nobody's asked again this long: they don't get a turn any more. One asked for only once is waited for less long than that - Hug.cs)
    private const long UnaskedMs = 120_000;      // (nobody's asked for it this long: every hold, every look of the mouse asks - and they're gone or far off)

    internal const long MostBytes = 256L << 20;  // (over this much together, those not asked for go, near or not. In a mod's clothes one is 5 to 30 MB)
    internal const long IdleMs = 30_000;         // (...this long, the one asked for longest ago first. Never yours, nor of whoever your hands are on)

    private readonly ConcurrentDictionary<nint, T> there = new();   // (read from any thread. Written under the lock)
    private readonly Dictionary<nint, SkinWorld<T>.Ghost> upgrades = new();
    private readonly List<(T Skin, long At)> gone = new();
    private readonly Dictionary<nint, (T Skin, long At, long Asked)> waiting = new();   // (for a turn: when it was last asked for, and the how manieth asking that was)
    private readonly List<T> reading = new();
    private readonly List<SkinWorld<T>.Ghost> adding = new();
    private long asks;
    private readonly object gate = new();
    private long tidiedAt;

    /// <summary>That one's skin as it was read. Null: none, or not through yet. (Any thread.)</summary>
    internal T? Of(nint who) => there.TryGetValue(who, out var one) && one.Done ? one : null;
    internal bool BeingRead(nint who) => there.TryGetValue(who, out var one) && !one.Done;
    internal int Count => there.Count;
    internal IEnumerable<KeyValuePair<nint, T>> All => there;

    internal bool Pending(nint who, T skin) {
        lock(gate) return !skin.Done && there.TryGetValue(who, out var one) && one == skin;
    }

    /// <summary>Before measurements, after checking the draw. A late answer mustn't take the next one's skin away either.</summary>
    internal void Finish(nint who, T skin, bool current, T? back = null) {
        lock(gate) {
            reading.Remove(skin);
            if(!Pending(who, skin)) return;
            if(current && world.There(who) && world.Number(who) == skin.Number) {
                var ready = back ?? skin;
                var ghost = skin.IncludeGhostHand;
                if(back == null) ready.IncludeGhostHand = false;
                (ready.CheckedAt, ready.Number) = (world.Now(), skin.Number);
                ready.Done = true;
                if(back != null) there[who] = ready;
                if(ghost && !ready.IncludeGhostHand) Wait(who, ready, ready.CheckedAt);
            } else Drop(who);
        }
    }

    internal bool Pending(nint who, SkinWorld<T>.Ghost ghost) {
        lock(gate) return upgrades.GetValueOrDefault(who) == ghost && Of(who) == ghost.Skin;
    }

    // The points stay in use throughout. Only the frame that still owns this request can attach the meshes.
    internal bool FinishGhost(nint who, SkinWorld<T>.Ghost ghost, Action<T>? attach) {
        lock(gate) {
            if(!adding.Remove(ghost) || !Pending(who, ghost)) return false;
            upgrades.Remove(who);
            if(attach == null || !world.There(who) || world.Number(who) != ghost.Number || ghost.Skin.Number != ghost.Number) return false;
            attach(ghost.Skin);
            ghost.Skin.IncludeGhostHand = true;
            return true;
        }
    }

    /// <summary>Somebody's skin is wanted: read if it isn't there, or they're drawn with something else by now.</summary>
    /// <param name="ghostHand">With the mesh of the hands, for a ghost of them.</param>
    internal void Ask(nint who, bool ghostHand = false) {
        lock(gate) {
            var (now, number) = (world.Now(), world.Number(who));
            string? worn = null;
            // (somebody else's: before it's asked what's worn, that may be said in a later frame only)
            if(there.TryGetValue(who, out var old) && Another(who, old, number)) { Take(who); world.Dropped(who); old = null; }
            if(old != null) {
                if(!old.Done) {
                    if(waiting.TryGetValue(who, out var turn)) Wait(who, turn.Skin, now);
                    old.IncludeGhostHand |= ghostHand;
                    return;
                }
                old.CheckedAt = now;
                worn = world.Worn(who);
                if(worn == null) return;
                if(worn == old.Signature && !old.Outdated) {
                    if(ghostHand && !old.IncludeGhostHand && !upgrades.ContainsKey(who) && !world.Rests(who, true)) Begin(who, old);
                    return;
                }
            }
            if(old == null && world.Rests(who, false)) world.Worn(who);   // (a look at them: drawn anew, it isn't the one that failed)
            if(world.Rests(who, false)) return;
            if(old != null) {
                world.Changed(who, old, worn!);
                ghostHand |= old.IncludeGhostHand;
                Take(who);
            }
            Begin(who, there[who] = new T { Signature = worn ?? string.Empty, Ident = world.Ident(who), Number = number, CheckedAt = now, IncludeGhostHand = ghostHand });
        }
    }

    /// <summary>Whether somebody else is at the address than when that skin was asked for. The same person with another number - they were gone for a
    /// moment, or it's another zone: only noted, it's still theirs.</summary>
    private bool Another(nint who, T old, uint number) {
        if(number == 0 || number == old.Number) return false;
        if(old.Number != 0 && (old.Ident.Length == 0 || old.Ident != world.Ident(who))) return true;
        // A job already on its way still has to answer for the number it began with.
        if(old.Done) old.Number = number;
        if(waiting.TryGetValue(who, out var turn)) turn.Skin.Number = number;
        return false;
    }

    private void Begin(nint who, T skin) { Wait(who, skin, world.Now()); Turns(); }
    private void Wait(nint who, T skin, long now) => waiting[who] = (skin, now, ++asks);

    /// <summary>Whoever's next is read: you and those your hands are on, then the one asked for last - that's who's looked at now.</summary>
    private void Turns() {
        if(waiting.Count == 0) return;
        var now = world.Now();
        foreach(var (who, turn) in waiting) if(now - turn.At >= WaitMs || !world.There(who) || world.Rests(who, turn.Skin.Done)) NoTurn(who, turn.Skin);
        while(reading.Count + adding.Count < AtOnce && waiting.Count > 0) {
            var (next, best) = ((nint)0, (First: false, Asked: -1L));
            foreach(var (who, turn) in waiting) if((world.First(who), turn.Asked) is var its && its.CompareTo(best) > 0) (next, best) = (who, its);
            var skin = waiting[next].Skin;
            waiting.Remove(next);
            if(skin.Done) {
                var ghost = upgrades[next] = new(skin, skin.Number);
                adding.Add(ghost);
                world.Upgrade(next, ghost);
            } else {
                reading.Add(skin);
                world.Read(next, skin);
            }
        }
    }

    private void NoTurn(nint who, T skin) {
        waiting.Remove(who);
        if(!skin.Done && there.TryRemove(who, out _)) world.Dropped(who);
    }

    // (the first is the one kept longest)
    private void Expire(long now) { while(gone.Count > 0 && now - gone[0].At >= GoneMs) gone.RemoveAt(0); }

    /// <summary>Only after resolving the new draw. The same names alone don't tell which files were read.</summary>
    internal T? Back(nint who, T pending, Predicate<T> fits) {
        lock(gate) {
            if(pending.Ident.Length == 0 || pending.Signature.Length == 0 || !Pending(who, pending) ||
                !world.There(who) || world.Number(who) != pending.Number) return null;
            Expire(world.Now());
            for(var i = gone.Count - 1; i >= 0; i--) {
                var old = gone[i].Skin;
                if(old.Ident != pending.Ident || old.Signature != pending.Signature || !fits(old)) continue;
                gone.RemoveAt(i);
                return old;
            }
            return null;
        }
    }

    /// <summary>Not theirs any more, kept for a while. (One still being read isn't: it may not have all of them.)</summary>
    private bool Take(nint who) {
        waiting.Remove(who);
        upgrades.Remove(who);
        if(!there.TryRemove(who, out var skin)) return false;
        if(!skin.Done || skin.Ident.Length == 0 || skin.Signature.Length == 0) return true;
        if(gone.Count >= GoneMost) gone.RemoveAt(0);
        gone.Add((skin, world.Now()));
        return true;
    }

    /// <summary>They've gone, or somebody else is at the address.</summary>
    internal void Gone(nint who) { lock(gate) if(Take(who)) world.Dropped(who); }

    /// <summary>Everybody <paramref name="who"/> says yes to is left behind: theirs isn't kept.</summary>
    internal void Forget(Func<nint, bool> who) { lock(gate) foreach(var (address, _) in there) if(who(address)) Drop(address); }

    /// <summary>All of them, those kept for a while too.</summary>
    internal void Clear() { lock(gate) { gone.Clear(); Forget(_ => true); } }

    private void Drop(nint who) {
        waiting.Remove(who);
        upgrades.Remove(who);
        if(there.TryRemove(who, out _)) world.Dropped(who);
    }

    /// <summary>Each frame: whoever's turn it is, and those let go of that nobody's asked for in a while.</summary>
    internal void Tidy() {
        lock(gate) {
            var now = world.Now();
            Expire(now);
            Turns();
            if(now - tidiedAt is >= 0 and < 5000) return;
            tidiedAt = now;
            foreach(var (who, skin) in there) if(skin.Done && now - skin.CheckedAt >= UnaskedMs && !world.Near(who)) Drop(who);
            Shrink(now);
        }
    }

    private void Shrink(long now) {
        var bytes = 0L;
        foreach(var (_, skin) in there) if(skin.Done) bytes += skin.Bytes;
        while(bytes > MostBytes) {
            var (idle, least) = ((nint)0, now - IdleMs + 1);
            foreach(var (who, skin) in there) if(skin.Done && skin.CheckedAt < least && !world.First(who)) (idle, least) = (who, skin.CheckedAt);
            if(idle == 0) return;
            bytes -= there[idle].Bytes;
            Drop(idle);
        }
    }
}
