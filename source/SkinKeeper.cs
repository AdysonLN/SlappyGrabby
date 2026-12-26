using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>What the keeper has to know of a skin (SkinCloud.cs): whose, of what, and whether it's read.</summary>
internal abstract class KeptSkin {
    public string Signature = string.Empty;   // race + model files it was read from (changes: read again. Empty: it couldn't be, whole)
    public string Ident = string.Empty;       // (who it's of, wherever they are. Empty: can't be told - not kept once they've gone)
    public long CheckedAt;                    // when it was last asked for (ms)
    public bool IncludeGhostHand;
    public volatile bool Done;
}

/// <summary>What it asks of the game.</summary>
internal sealed class SkinWorld<T> {
    internal required Func<long> Now { get; init; }                 // (ms)
    internal required Func<nint, string> Ident { get; init; }       // who's at an address, empty: can't be told
    internal required Func<nint, string> Worn { get; init; }        // what they're drawn with
    internal required Func<nint, bool> Near { get; init; }          // there, and not far off
    internal required Action<nint, T> Read { get; init; }           // begins reading it: Done by itself, at once or later on another thread
    internal required Action<nint, T, string> Changed { get; init; }   // about to be read again: what they had is another by now
    internal required Action<nint> Dropped { get; init; }           // let go of: what was made from it goes too
}

/// <summary>Whose skin is there, and for how long: nobody else lets go of one. It's asked for, read in the background and given out once it's through;
/// what's worn another by then: read again. Gone, it isn't given out from that moment, but kept a while under who it was and what they wore: somebody
/// only redrawn, or back at another address, has it again without a reading. One that's Done never changes, so whoever still reads a dropped one
/// (a ghost made beside the frame) can go on to its end. No game in here (tests/SkinKeeper).</summary>
internal sealed class SkinKeeper<T>(SkinWorld<T> world) where T : KeptSkin, new() {
    internal const long GoneMs = 10_000;         // (somebody gone, or in other clothes: theirs is kept this long)
    private const int GoneMost = 16;             // (...of this many: some MB each)
    private const long UnaskedMs = 120_000;      // (nobody's asked for it this long: every hold, every look of the mouse asks - and they're gone or far off)

    private readonly ConcurrentDictionary<nint, T> there = new();   // (read from any thread. Written under the lock)
    private readonly Dictionary<nint, T> upgrades = new();          // (the ghost's hand to come: takes the place of the one that's there)
    private readonly List<(T Skin, long At)> gone = new();
    private readonly object gate = new();
    private long tidiedAt;

    /// <summary>That one's skin as it was read. Null: none, or not through yet. (Any thread.)</summary>
    internal T? Of(nint who) => there.TryGetValue(who, out var one) && one.Done ? one : null;
    internal bool BeingRead(nint who) => there.TryGetValue(who, out var one) && !one.Done;
    internal int Count => there.Count;
    internal IEnumerable<KeyValuePair<nint, T>> All => there;

    /// <summary>Somebody's skin is wanted: read if it isn't there, or they're drawn with something else by now.</summary>
    /// <param name="ghostHand">With the mesh of the hands, for a ghost of them.</param>
    internal void Ask(nint who, bool ghostHand = false) {
        lock(gate) {
            var now = world.Now();
            string? worn = null;
            if(there.TryGetValue(who, out var old)) {
                if(!old.Done) return;
                if(upgrades.TryGetValue(who, out var coming)) {
                    if(coming.Done) {
                        upgrades.Remove(who);
                        there[who] = coming;
                        return;
                    }
                    ghostHand = false;   // (on its way)
                }
                var upgrade = ghostHand && !old.IncludeGhostHand;
                // (outfit changes: looked for twice a second. The hands' faces: at the first preview)
                if(!upgrade && now - old.CheckedAt < 500) return;
                old.CheckedAt = now;
                worn = world.Worn(who);
                if(worn == old.Signature) {
                    // (only the ghost's hand to add: read beside the one in use, and put in its place once it's done - taken away
                    // first, everything on the skin was without it meanwhile)
                    if(upgrade) Begin(who, upgrades[who] = new T { Signature = worn, Ident = old.Ident, CheckedAt = now, IncludeGhostHand = true });
                    return;
                }
                world.Changed(who, old, worn);
                ghostHand |= old.IncludeGhostHand;
                Take(who);
            }
            var ident = world.Ident(who);
            worn ??= world.Worn(who);
            if(Back(ident, worn, now) is { } back) {
                back.CheckedAt = now;
                there[who] = back;
                return;
            }
            Begin(who, there[who] = new T { Signature = worn, Ident = ident, CheckedAt = now, IncludeGhostHand = ghostHand });
        }
    }

    private void Begin(nint who, T skin) => world.Read(who, skin);

    // (the first is the one kept longest)
    private void Expire(long now) { while(gone.Count > 0 && now - gone[0].At >= GoneMs) gone.RemoveAt(0); }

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
        upgrades.Remove(who);
        if(there.TryRemove(who, out _)) world.Dropped(who);
    }

    /// <summary>Each frame: those let go of that nobody's asked for in a while.</summary>
    internal void Tidy() {
        lock(gate) {
            var now = world.Now();
            Expire(now);
            if(now - tidiedAt is >= 0 and < 5000) return;
            tidiedAt = now;
            foreach(var (who, skin) in there) if(skin.Done && now - skin.CheckedAt >= UnaskedMs && !world.Near(who)) Drop(who);
        }
    }
}
