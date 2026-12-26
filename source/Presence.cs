using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace GrabbySlappy;

/// <summary>Who is there right now: an address the game still has somebody at, in its own list or in the slots plugins' characters are
/// made in, or a loose model of ours while it's drawn. Anything else isn't read - a gone one's skeleton crashed the game.
/// What's found is remembered by its place and looked at there again each time it's asked: one taken away in the middle of a frame
/// is gone at once. What isn't found is gone through once a phase (Begin).
/// Any thread may ask. No game in here: what it reads is given to it (WalkWithPair.cs), or made up: tests/Presence.</summary>
internal static partial class Presence {
    internal const int ListSize = 819;                              // (the game's list)
    private const int Most = 2048;                                  // (remembered places)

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
        occupants = null;
    }

    /// <summary>A phase of the frame starts (the tick, the bone update, the drawing of our windows): who wasn't there is looked for again.</summary>
    internal static void Begin(string phase) {
        Interlocked.CompareExchange(ref thread, Environment.CurrentManagedThreadId, 0);
        OnThread(phase);
        Made();
        if(Environment.CurrentManagedThreadId == thread) Look(phase);
    }

    /// <summary>A character was just made: it may be where one was missed a moment ago.</summary>
    internal static void Made() {
        looked.Clear();
        Interlocked.Increment(ref asOf);
    }

    /// <summary>Another number: another phase, or somebody made in it. What's worked out from who's there holds for as long as it's the same.</summary>
    internal static int AsOf => asOf;
    private static int asOf;

    // ---- who has gone

    private static Occupants? occupants;
    private static PresenceNotes? notes;
    private static Func<uint> zone = () => 0;
    private static uint zoneNow;
    private static bool loggedOut;                                  // (till there's no zone: the last one may still be said for a moment)
    private static Action<string> sayFailed = _ => { };
    private static readonly ConcurrentDictionary<string, bool> failed = new();

    /// <summary>Whether anything's let go of because somebody has gone, or in another zone. Not till a look in the game has shown that nobody
    /// who's still there is called gone ('BACK' in the log): they'd lose what's theirs. Till then it's only counted and told.</summary>
    internal static bool Acts { get; set; }

    // (loose models' bodies let go of: ours, in no list - LooseModels.cs)
    private static readonly ConcurrentQueue<nint> letGo = new();

    /// <summary>Whoever was at this address has gone, or somebody else is there now. Told as a phase starts, never in the middle of a step -
    /// after what's kept by it was dropped (ByAddress.cs: enough for most).</summary>
    internal static event Action<nint>? Gone;
    /// <summary>Everybody's left behind at once. Told when it happens.</summary>
    internal static event Action<LeftWhy>? Left;

    /// <summary>From now on who comes and goes is noted, on the frame's own thread. (After Use: the same places.)</summary>
    /// <param name="read">Who's at every place, and their entity ids (0: nobody): the list's first, the slots' after them.</param>
    /// <param name="zone">Which zone it is, 0: none.</param>
    /// <param name="telling">Whether what's noted is written to the log.</param>
    /// <param name="now">Milliseconds.</param>
    /// <param name="called">What somebody who just came is called in the log: asked while they're there, told once they've gone too.</param>
    /// <param name="sayFailed">Where an error goes: seen with logging off too.</param>
    internal static void Watch(Action<nint[], uint[]> read, Func<uint> zone, Func<bool> telling, Func<long> now, Func<nint, string> called, Action<string> sayFailed) {
        occupants = new(tableSize, slotCount, read);
        notes = new(telling, Say, now, called);
        (Presence.zone, zoneNow, loggedOut, Presence.sayFailed) = (zone, 0, false, sayFailed);
        failed.Clear();
        letGo.Clear();
        (Gone, Left) = (null, null);
    }

    /// <summary>Which one it is that's at an address, as this phase began: another number, another one, though the address is the same.
    /// 0: nobody, or somebody who came since. (The frame's own thread only.)</summary>
    internal static uint Number(nint address) => Has(address) ? occupants?.Number(address) ?? 0 : 0;

    /// <summary>A body of ours that's another's from now on: gone too, when the next phase starts. (Any thread.)</summary>
    internal static void LetGo(nint body) => letGo.Enqueue(body);

    private static void Look(string phase) {
        if(occupants is not { } here || notes is not { } note) return;
        try {
            var start = Stopwatch.GetTimestamp();
            here.Look();
            note.Looked(phase, here, Stopwatch.GetElapsedTime(start).TotalMicroseconds);
            // (a zone's told once the next is known: none in between doesn't count, and the same one again isn't another)
            var (was, now) = (zoneNow, zone());
            if(now == 0) loggedOut = false;
            else if(loggedOut) now = 0;
            if(now != 0) zoneNow = now;
            if(was != 0 && now != 0 && was != now) Leave(LeftWhy.Zone, $"{was} to {now}");
        } catch(Exception ex) { Failed("looking who's there", ex); }
        if(Acts && here.Gone.Count > 0 || !letGo.IsEmpty) DropGone(here);
        if(!Acts || Gone is not { } listeners || here.Gone.Count == 0) return;
        foreach(var listener in listeners.GetInvocationList())
            foreach(var address in here.Gone.Keys)
                try { ((Action<nint>)listener)(address); } catch(Exception ex) { Failed($"{listener.Method.DeclaringType?.Name}.{listener.Method.Name}, somebody gone", ex); }
    }

    /// <summary>Everybody's left behind.</summary>
    internal static void Leave(LeftWhy why, string more = "") {
        if(why == LeftWhy.LoggedOut) (zoneNow, loggedOut) = (0, true);   // (logging in again isn't another zone)
        notes?.Left(why, more, occupants?.Count ?? 0);
        // (logged out: nobody's who they were. Another zone: whoever is still there - you - keeps what's theirs; the rest was mostly told gone
        // already, this is for what came to be kept of them after)
        if(why == LeftWhy.LoggedOut) Drop(_ => true);
        else if(why == LeftWhy.Zone && Acts) Drop(who => who != 0 && !Has(who));
        if(Left is not { } listeners) return;
        foreach(var listener in listeners.GetInvocationList())
            try { ((Action<LeftWhy>)listener)(why); } catch(Exception ex) { Failed($"{listener.Method.DeclaringType?.Name}.{listener.Method.Name}, left: {why}", ex); }
    }

    private static void DropGone(Occupants here) {
        var bodies = new HashSet<nint>();
        while(letGo.TryDequeue(out var body)) bodies.Add(body);
        Drop(who => Acts && here.Gone.ContainsKey(who) || bodies.Contains(who));
    }

    private static void Drop(Func<nint, bool> gone) => ByAddress.Drop(gone, ex => Failed("dropping what's kept of somebody gone", ex));

    private static void Failed(string what, Exception ex) {
        if(failed.Count >= 50 || !failed.TryAdd(what + ex.GetType().Name, true)) return;
        try { sayFailed($"[presence] {what} failed (told once): {ex}"); } catch(Exception) { }
    }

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

/// <summary>Why everybody's left behind.</summary>
internal enum LeftWhy { Zone, LoggedOut, TurnedOff, Unloaded }

/// <summary>Who's at which place, from one look to the next: who has gone, who came. An address with somebody else at it by now counts as
/// both. Somebody else is: it was missing in a look, or its place in the list or its entity id is another - what kind it is doesn't count
/// (we change that ourselves, LeashActor.cs), nor an id that's only given to it later.
/// What can't be told apart: two without an id (minions, copies), one after the other at the same place with no look in between.</summary>
/// <param name="read">Who's at every place, and their entity ids: the list's first, the slots' after them.</param>
internal sealed class Occupants(int listSize, int slotCount, Action<nint[], uint[]> read) {
    /// <param name="Place">In the list - from its size on: only in a slot.</param>
    internal readonly record struct One(int Place, uint Id, uint Number);

    private nint[] seen = new nint[listSize + slotCount], seenLast = new nint[listSize + slotCount];   // (as read)
    private uint[] seenIds = new uint[listSize + slotCount], seenIdsLast = new uint[listSize + slotCount];
    private readonly nint[] at = new nint[listSize + slotCount];                                       // (those in the list not in their slots too)
    private readonly uint[] ids = new uint[listSize + slotCount];
    private readonly Dictionary<nint, One> there = new();
    private readonly List<int> changed = new();
    private uint last;

    /// <summary>In the last look: who had gone since the one before, and who had come.</summary>
    internal readonly Dictionary<nint, One> Gone = new();
    internal readonly List<(nint Address, One Who)> Came = new();
    internal int Count => there.Count;
    internal bool Has(nint address) => there.ContainsKey(address);
    internal int LateIds { get; private set; }

    internal static bool NoId(uint id) => id is 0 or 0xE0000000;
    private static bool Same(uint was, uint now) => was == now || NoId(was);

    internal void Look() {
        Gone.Clear();
        Came.Clear();
        (seen, seenLast, seenIds, seenIdsLast) = (seenLast, seen, seenIdsLast, seenIds);
        read(seen, seenIds);
        if(seen.AsSpan().SequenceEqual(seenLast) && seenIds.AsSpan().SequenceEqual(seenIdsLast)) return;   // (nearly always)
        for(var i = 0; i < listSize; i++) See(i, seen[i]);
        Arrive();
        // (the slots after that: only who isn't in the list)
        for(var i = listSize; i < seen.Length; i++) See(i, there.TryGetValue(seen[i], out var one) && one.Place < listSize ? 0 : seen[i]);
        Arrive();
    }

    internal uint Number(nint address) => there.TryGetValue(address, out var one) ? one.Number : 0;

    private void See(int place, nint who) {
        var (was, now) = (at[place], who == 0 ? 0 : seenIds[place]);
        if(who == was) {
            if(now == ids[place]) return;
            if(NoId(ids[place])) {
                ids[place] = now;
                if(there.TryGetValue(who, out var one) && one.Place == place) there[who] = one with { Id = now };
                if(!NoId(now)) LateIds++;
                return;
            }
        }
        if(there.TryGetValue(was, out var old) && old.Place == place) { there.Remove(was); Gone[was] = old; }
        (at[place], ids[place]) = (who, now);
        if(who != 0) changed.Add(place);
    }

    private void Arrive() {
        foreach(var place in changed) {
            var (who, now, listed) = (at[place], ids[place], place < listSize);
            if(there.TryGetValue(who, out var one)) {
                if(!listed || one.Place < listSize) { at[place] = 0; continue; }   // (there twice: looked at again next time)
                // (till now only in its slot: listed too, and the same one)
                if(Same(one.Id, now)) { there[who] = one with { Place = place, Id = now }; continue; }
                Gone[who] = one;
            } else if(!listed && Gone.TryGetValue(who, out one) && Same(one.Id, now)) {   // (the other way round)
                Gone.Remove(who);
                there[who] = one with { Place = place, Id = now };
                continue;
            }
            there[who] = one = new(place, now, ++last);
            Came.Add((who, one));
        }
        changed.Clear();
    }
}

/// <summary>What's to be known before anything's let go of because somebody's gone: is it ever said of one who's still there, and how often
/// is somebody else at an address by then. Counted always, told in the log when that's on.</summary>
internal sealed class PresenceNotes(Func<bool> telling, Action<string> say, Func<long> now, Func<nint, string> called) {
    private const int People = 489;                                 // (the list's places from there on: things)
    private const int Listed = 8, Remembered = 2000;
    private const long Blink = 2000, Every = 60_000;                // (ms: gone for less, and the same one again - it hadn't really gone)

    private readonly Dictionary<nint, (Occupants.One Who, long At)> before = new();
    private readonly Dictionary<nint, string> names = new();        // (of those there, not of things)
    private readonly int[] left = new int[Enum.GetValues<LeftWhy>().Length];
    private int gone, goneThings, replaced, back, maybeBack, others, looks, lateIds, there;
    private double longest, took;
    private long toldAt = now();
    private string toldLast = string.Empty;

    private static bool IsThing(Occupants.One one) => one.Place is >= People and < Presence.ListSize;
    private static bool SameOne(Occupants.One was, Occupants.One now) => was.Id == now.Id && (was.Place == now.Place || !Occupants.NoId(now.Id));
    private static string Name(nint address, Occupants.One one, string? name) =>
        $"{(one.Place < Presence.ListSize ? $"object {one.Place}" : $"slot {one.Place - Presence.ListSize}, not listed")} ({(Occupants.NoId(one.Id) ? "no id" : $"id {one.Id:X}")}, at {address:X}){(string.IsNullOrEmpty(name) ? "" : " " + name)}";

    internal void Looked(string phase, Occupants here, double us) {
        (looks, took, longest, lateIds, there) = (looks + 1, took + us, Math.Max(longest, us), here.LateIds, here.Count);
        var (time, tell) = (now(), telling());
        foreach(var (address, who) in here.Came) {
            if(IsThing(who)) continue;
            var wasCalled = names.GetValueOrDefault(address);
            var name = names[address] = called(address);
            var atOnce = here.Gone.TryGetValue(address, out var was);
            var ms = 0L;
            if(!atOnce) {
                if(!before.Remove(address, out var earlier)) continue;
                (was, ms) = (earlier.Who, time - earlier.At);
            }
            if(SameOne(was, who)) {
                if(ms >= Blink) continue;   // (left, and came again)
                var sure = !Occupants.NoId(who.Id);
                if(sure) back++; else maybeBack++;
                if(tell) say($"[presence] {phase}: BACK after {ms} ms, {(sure ? "the same one" : "maybe the same one")}: {Name(address, who, name)}{(was.Place != who.Place ? $", was at place {was.Place}" : "")}");
            } else if(atOnce) {
                replaced++;
                if(tell) say($"[presence] {phase}: REPLACED, never seen empty: {Name(address, who, name)}, was {Name(address, was, wasCalled)}");
            } else others++;
        }
        if(here.Gone.Count > 0) {
            var people = 0;
            foreach(var (address, who) in here.Gone) if(IsThing(who)) goneThings++; else if(!here.Has(address)) people++;
            gone += people;
            foreach(var (address, who) in here.Gone) before[address] = (who, time);
            if(before.Count > Remembered) foreach(var old in before.OrderBy(b => b.Value.At).Take(before.Count - Remembered / 2).Select(b => b.Key).ToList()) before.Remove(old);
            if(tell && people > 0) say($"[presence] {phase}: gone: {Names(here)}{(people > Listed ? $" and {people - Listed} more" : "")}");
            foreach(var address in here.Gone.Keys) if(!here.Has(address)) names.Remove(address);
        }
        if(time - toldAt < Every) return;
        toldAt = time;
        if(tell) Tell();
    }

    private string Names(Occupants here) =>
        string.Join(", ", here.Gone.Where(g => !IsThing(g.Value) && !here.Has(g.Key)).Take(Listed).Select(g => Name(g.Key, g.Value, names.GetValueOrDefault(g.Key))));

    internal void Left(LeftWhy why, string more, int were) {
        left[(int)why]++;
        if(!telling()) return;
        say($"[presence] LEFT: {why}{(more.Length > 0 ? $" ({more})" : "")}, {were} there");
        Tell();
    }

    private void Tell() {
        var line = $"gone {gone} (and {goneThings} things), replaced without being seen empty {replaced}, back within {Blink / 1000} s as the same one {back} (maybe {maybeBack} more, without an id), " +
            $"somebody else at a gone one's address {others}, ids given late {lateIds}, left {string.Join(", ", Enum.GetValues<LeftWhy>().Select(w => $"{w} {left[(int)w]}"))}";
        if(line == toldLast) return;
        toldLast = line;
        say(FormattableString.Invariant($"[presence] since loading: {line}. There now {there}. A look: {took / Math.Max(1, looks):0.0} us, {longest:0} at most"));
    }
}
