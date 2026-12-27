using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>What the keeper has to know of a skin (SkinCloud.cs): whose, of what, and whether it's read.</summary>
internal abstract class KeptSkin {
    public string Signature = string.Empty;   // race + model files it was read from (changes: read again. Empty: it couldn't be, whole)
    public string Ident = string.Empty;       // (who it's of, wherever they are. Empty: can't be told - not kept once they've gone)
    public uint Number;                       // (which one was at the address as it was last asked for: another by now, and it isn't theirs. 0: couldn't be told)
    public long CheckedAt;                    // when it was last asked for (ms)
    public bool IncludeGhostHand;
    public volatile bool Done;
}

/// <summary>What it asks of the game.</summary>
internal sealed class SkinWorld<T> {
    internal required Func<long> Now { get; init; }                 // (ms)
    internal required Func<nint, string> Ident { get; init; }       // who's at an address, empty: can't be told
    internal required Func<nint, uint> Number { get; init; }        // which one it is that's at an address: another number, another one. 0: can't be told
    internal required Func<nint, string?> Worn { get; init; }       // what they're drawn with. Null: can't be said in this frame
    internal required Func<nint, bool> Near { get; init; }          // there, and not far off
    internal required Func<nint, bool> There { get; init; }         // still to be read
    internal required Func<nint, bool> First { get; init; }         // read before the others: you, and whoever your hands are on
    internal required Action<nint, T> Read { get; init; }           // begins reading it, as they are now: Done by itself, at once or later on another thread
    internal required Action<nint, T, string> Changed { get; init; }   // about to be read again: what they had is another by now
    internal required Action<nint> Dropped { get; init; }           // let go of: what was made from it goes too
}

/// <summary>Whose skin is there, and for how long: nobody else lets go of one. It's asked for, read in the background and given out once it's through;
/// what's worn another by then: read again. Gone, it isn't given out from that moment, but kept a while under who it was and what they wore: somebody
/// only redrawn, or back at another address, has it again without a reading. One that's Done never changes, so whoever still reads a dropped one
/// (a ghost made beside the frame) can go on to its end. Two are read at once, no more: a crowd come into view at the same moment took every core, and
/// the memory for all of their models. The others wait for a turn. No game in here (tests/SkinKeeper).</summary>
internal sealed class SkinKeeper<T>(SkinWorld<T> world) where T : KeptSkin, new() {
    internal const long GoneMs = 10_000;         // (somebody gone, or in other clothes: theirs is kept this long)
    private const int GoneMost = 16;             // (...of this many: some MB each)
    internal const int AtOnce = 2;
    private const long WaitMs = 10_000;          // (nobody's asked again this long: they don't get a turn any more. One asked for only once is waited for less long than that - Hug.cs)
    private const long UnaskedMs = 120_000;      // (nobody's asked for it this long: every hold, every look of the mouse asks - and they're gone or far off)

    private readonly ConcurrentDictionary<nint, T> there = new();   // (read from any thread. Written under the lock)
    private readonly Dictionary<nint, T> upgrades = new();          // (the ghost's hand to come: takes the place of the one that's there)
    private readonly List<(T Skin, long At)> gone = new();
    private readonly Dictionary<nint, (T Skin, long At, long Asked)> waiting = new();   // (for a turn: when it was last asked for, and the how manieth asking that was)
    private readonly List<T> reading = new();
    private long asks;
    private readonly object gate = new();
    private long tidiedAt;

    /// <summary>That one's skin as it was read. Null: none, or not through yet. (Any thread.)</summary>
    internal T? Of(nint who) => there.TryGetValue(who, out var one) && one.Done ? one : null;
    internal bool BeingRead(nint who) => there.TryGetValue(who, out var one) && !one.Done;
    internal int Count => there.Count;
    internal IEnumerable<KeyValuePair<nint, T>> All => there;

    internal bool Pending(nint who, T skin) {
        lock(gate) return !skin.Done && (there.TryGetValue(who, out var one) && one == skin || upgrades.GetValueOrDefault(who) == skin);
    }

    /// <summary>On the tick after checking the draw. A late answer mustn't take the next one's skin away either.</summary>
    internal void Finish(nint who, T skin, bool current) {
        lock(gate) {
            reading.Remove(skin);
            if(!Pending(who, skin)) return;
            var upgrade = upgrades.GetValueOrDefault(who) == skin;
            if(upgrade) upgrades.Remove(who);
            if(current) {
                skin.Done = true;
                if(upgrade) there[who] = skin;
            } else if(!upgrade) Drop(who);
        }
    }

    /// <summary>Somebody's skin is wanted: read if it isn't there, or they're drawn with something else by now.</summary>
    /// <param name="ghostHand">With the mesh of the hands, for a ghost of them.</param>
    internal void Ask(nint who, bool ghostHand = false) {
        lock(gate) {
            var (now, number) = (world.Now(), world.Number(who));
            string? worn = null;
            // (somebody else's: before it's asked what's worn, that may be said in a later frame only)
            if(there.TryGetValue(who, out var old) && Another(who, old, number)) { Take(who); world.Dropped(who); }
            else if(old != null) {
                if(!old.Done) {
                    if(waiting.TryGetValue(who, out var turn)) { Wait(who, turn.Skin, now); old.IncludeGhostHand |= ghostHand; }
                    return;
                }
                if(upgrades.TryGetValue(who, out var coming)) {
                    if(coming.Done) {
                        upgrades.Remove(who);
                        there[who] = coming;
                        return;
                    }
                    if(waiting.ContainsKey(who)) Wait(who, coming, now);
                    ghostHand = false;   // (on its way)
                }
                var upgrade = ghostHand && !old.IncludeGhostHand;
                old.CheckedAt = now;
                worn = world.Worn(who);
                if(worn == null) return;
                if(worn == old.Signature) {
                    // (only the ghost's hand to add: read beside the one in use, and put in its place once it's done - taken away
                    // first, everything on the skin was without it meanwhile)
                    if(upgrade) Begin(who, upgrades[who] = new T { Signature = worn, Ident = old.Ident, Number = old.Number, CheckedAt = now, IncludeGhostHand = true });
                    return;
                }
                world.Changed(who, old, worn);
                ghostHand |= old.IncludeGhostHand;
                Take(who);
            }
            var ident = world.Ident(who);
            // (what they wear only matters here if something of theirs is kept: whoever's read is looked at then)
            if(KeptOf(ident)) worn ??= world.Worn(who);
            if(worn != null && Back(ident, worn, now) is { } back) {
                (back.CheckedAt, back.Number) = (now, number);
                there[who] = back;
                return;
            }
            Begin(who, there[who] = new T { Signature = worn ?? string.Empty, Ident = ident, Number = number, CheckedAt = now, IncludeGhostHand = ghostHand });
        }
    }

    /// <summary>Whether somebody else is at the address than when that skin was asked for. The same person with another number - they were gone for a
    /// moment, or it's another zone: only noted, it's still theirs.</summary>
    private bool Another(nint who, T old, uint number) {
        if(number == 0 || number == old.Number) return false;
        if(old.Number != 0 && (old.Ident.Length == 0 || old.Ident != world.Ident(who))) return true;
        old.Number = number;
        if(upgrades.TryGetValue(who, out var coming)) coming.Number = number;
        return false;
    }

    private void Begin(nint who, T skin) { Wait(who, skin, world.Now()); Turns(); }
    private void Wait(nint who, T skin, long now) => waiting[who] = (skin, now, ++asks);

    /// <summary>Whoever's next is read: you and those your hands are on, then the one asked for last - that's who's looked at now.</summary>
    private void Turns() {
        if(waiting.Count == 0) return;
        for(var i = reading.Count - 1; i >= 0; i--) if(reading[i].Done) reading.RemoveAt(i);
        var now = world.Now();
        foreach(var (who, turn) in waiting) if(now - turn.At >= WaitMs || !world.There(who)) NoTurn(who, turn.Skin);
        while(reading.Count < AtOnce && waiting.Count > 0) {
            var (next, best) = ((nint)0, (First: false, Asked: -1L));
            foreach(var (who, turn) in waiting) if((world.First(who), turn.Asked) is var its && its.CompareTo(best) > 0) (next, best) = (who, its);
            var skin = waiting[next].Skin;
            waiting.Remove(next);
            world.Read(next, skin);
            if(Pending(next, skin)) reading.Add(skin);
        }
    }

    private void NoTurn(nint who, T skin) {
        waiting.Remove(who);
        if(upgrades.TryGetValue(who, out var coming) && coming == skin) upgrades.Remove(who);
        else if(there.TryRemove(who, out _)) world.Dropped(who);   // (they may have had one before, in other clothes: what was made from that is still there)
    }

    // (the first is the one kept longest)
    private void Expire(long now) { while(gone.Count > 0 && now - gone[0].At >= GoneMs) gone.RemoveAt(0); }

    private bool KeptOf(string ident) => gone.Exists(one => one.Skin.Ident == ident);

    /// <summary>Theirs from before, if it's still kept and of the same things.</summary>
    private T? Back(string ident, string worn, long now) {
        Expire(now);
        var i = ident.Length == 0 || worn.Length == 0 ? -1 : gone.FindLastIndex(one => one.Skin.Ident == ident && one.Skin.Signature == worn);
        if(i < 0) return null;
        var skin = gone[i].Skin;
        gone.RemoveAt(i);
        return skin;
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
        }
    }
}
