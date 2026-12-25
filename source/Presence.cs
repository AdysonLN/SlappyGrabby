using System;
using System.Collections.Concurrent;
using System.Threading;

namespace GrabbySlappy;

/// <summary>Who is there right now: an address the game still has somebody at, in its own list or in the slots plugins' characters are
/// made in, or a loose model of ours while it's drawn. Anything else isn't read - a gone one's skeleton crashed the game.
/// What's found is remembered by its place and looked at there again each time it's asked: one taken away in the middle of a frame
/// is gone at once. What isn't found is gone through once a phase (Begin).
/// Any thread may ask. No game in here: what it reads is given to it (WalkWithPair.cs), or made up: tests/Presence.</summary>
internal static class Presence {
    private const int Most = 2048;                                  // (remembered places: the game has 819)

    private static Func<int, nint> table = _ => 0, slots = _ => 0;
    private static int tableSize, slotCount;
    private static Func<nint, bool?> loose = _ => null;
    private static Action<string> say = _ => { };

    private static readonly ConcurrentDictionary<nint, int> places = new();     // (in the game's list, when last seen there)
    private static readonly ConcurrentDictionary<nint, int> looked = new();     // (not in the list, this phase: its slot, or -1: nowhere)
    private static readonly ConcurrentDictionary<(string, bool), bool> refused = new();
    private static readonly ConcurrentDictionary<string, bool> otherThread = new();
    private static int thread;                                      // (the first phase's)

    /// <summary>Where to look, nothing remembered yet.</summary>
    /// <param name="table">Who's at a place of the game's list, 0: nobody. The same for <paramref name="slots"/>.</param>
    /// <param name="loose">A model of ours that's in neither: is it drawn? Null: it isn't one of those.</param>
    internal static void Use(Func<int, nint> table, int tableSize, Func<int, nint> slots, int slotCount, Func<nint, bool?> loose, Action<string> say) {
        (Presence.table, Presence.tableSize, Presence.slots, Presence.slotCount, Presence.loose, Presence.say) = (table, tableSize, slots, slotCount, loose, say);
        places.Clear();
        looked.Clear();
        refused.Clear();
        otherThread.Clear();
        thread = 0;
    }

    /// <summary>A phase of the frame starts (the tick, the bone update, the drawing of our windows): who wasn't there is looked for again.</summary>
    internal static void Begin(string phase) {
        Interlocked.CompareExchange(ref thread, Environment.CurrentManagedThreadId, 0);
        OnThread(phase);
        looked.Clear();
    }

    /// <summary>A character was just made: it may be where one was missed a moment ago.</summary>
    internal static void Made() => looked.Clear();

    /// <summary>Is somebody there? With <paramref name="reader"/>, who's about to read them: told in the log when there isn't, once for each
    /// (till addresses are let go of by themselves: it shows a stale one, or somebody we pose that no list knows).</summary>
    internal static bool Has(nint address, string? reader = null) {
        if(address == 0) return false;
        if(Known(address) >= 0) return true;
        if(loose(address) is { } drawn) return drawn;
        if(Place(address, out var slot) >= 0) return true;
        if(slot >= 0 && slots(slot) == address) return true;
        if(reader != null) Refused(address, reader);
        return false;
    }

    /// <summary>Its place in the game's list right now. -1: not in it.</summary>
    internal static int Place(nint address) => Place(address, out _);

    /// <param name="slot">Not in the list: the slot it's in, or was this phase. (Handed on, not looked up again: another thread's Begin
    /// may have forgotten it by then.)</param>
    private static int Place(nint address, out int slot) {
        slot = -1;
        if(address == 0) return -1;
        if(Known(address) is >= 0 and var known) return known;
        if(looked.TryGetValue(address, out var was)) { slot = was; return -1; }
        var place = Find(table, tableSize, address);
        if(place < 0) { looked[address] = slot = Find(slots, slotCount, address); return -1; }
        if(places.Count >= Most) foreach(var (old, at) in places) if(table(at) != old) places.TryRemove(old, out _);
        return places[address] = place;
    }

    private static int Known(nint address) => places.TryGetValue(address, out var place) && table(place) == address ? place : -1;

    private static int Find(Func<int, nint> list, int size, nint address) {
        for(var i = 0; i < size; i++) if(list(i) == address) return i;
        return -1;
    }

    private static void Refused(nint address, string reader) {
        var seen = places.TryGetValue(address, out var place);
        if(!refused.TryAdd((reader, seen), true)) return;
        Say(seen ? $"[presence] {reader}: asked for somebody who's gone (was object {place}) - not read"
            : $"[presence] {reader}: asked for somebody who's in no list, and wasn't seen in one before - not read");
    }

    /// <summary>What's expected on the frame's own thread: told once, each, if it isn't. (Nothing's stopped for it.)</summary>
    internal static void OnThread(string what) {
        int now = Environment.CurrentManagedThreadId, first = thread;
        if(first == 0 || now == first || !otherThread.TryAdd(what, true)) return;
        Say($"[presence] {what} runs on another thread than the rest of the frame ({now}, not {first})");
    }

    private static void Say(string line) { try { say(line); } catch(Exception) { } }
}
