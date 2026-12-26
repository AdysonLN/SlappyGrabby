using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

// Who's there (source/Presence.cs) on a made-up list of the game's: nobody gone is said to be there, nobody there is refused, and asking
// after somebody gone all the time doesn't go through the list all the time. And that the pose getters ask it before they read. No game needed.
internal static class Program {
    private const int Size = Presence.ListSize, Slots = 240;
    private static readonly nint[] table = new nint[Size], slots = new nint[Slots];
    private static readonly Dictionary<nint, bool> loose = new();
    private static readonly ConcurrentQueue<string> told = new();
    private static int reads, failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    /// <summary>An empty world, nothing remembered.</summary>
    private static void Fresh() {
        Array.Clear(table);
        Array.Clear(slots);
        loose.Clear();
        told.Clear();
        Presence.Use(i => { reads++; return table[i]; }, Size, i => slots[i], Slots, a => loose.TryGetValue(a, out var drawn) ? drawn : null, told.Enqueue);
        Presence.Begin("the tick");
        reads = 0;
    }

    private static int Main() {
        MakingRoom();
        Fresh();
        table[4] = 0x100;
        table[818] = 0x200;
        Check("somebody in the list is there, at the last place too", Presence.Has(0x100) && Presence.Has(0x200) && Presence.Place(0x100) == 4 && Presence.Place(0x200) == 818);
        reads = 0;
        for(var i = 0; i < 1000; i++) Presence.Has(0x200);
        Check("...asked for a thousand times: looked at once each, not gone through", reads == 1000, reads);
        Check("0 is nobody, though the list is full of it", !Presence.Has(0, "Pose") && Presence.Place(0) == -1 && told.IsEmpty);

        table[4] = 0;
        Check("taken away in the middle of a phase: gone at once", !Presence.Has(0x100) && Presence.Place(0x100) == -1);
        table[4] = 0x300;
        Check("somebody else in its place: the old one's still gone, the new one's there", !Presence.Has(0x100) && Presence.Place(0x300) == 4);

        Fresh();
        table[4] = 0x100;
        Presence.Has(0x100);
        (table[4], table[9]) = (0, 0x100);
        Check("moved to another place in the middle of a phase: still there, at the new one", Presence.Has(0x100) && Presence.Place(0x100) == 9);

        Fresh();
        for(var i = 0; i < 1000; i++) Presence.Has(0x500);
        Check("a thousand times somebody gone: gone through once", reads == Size, reads);
        table[7] = 0x500;
        Check("...not looked for again in this phase", !Presence.Has(0x500));
        Presence.Begin("the bone update");
        Check("...in the next one, yes", Presence.Has(0x500) && Presence.Place(0x500) == 7);
        reads = 0;
        for(var i = 0; i < 1000; i++) Presence.Has(0x10000 + i);
        Check("a thousand gone ones: each once", reads == 1000 * Size, reads);
        table[8] = 0x10000;
        Presence.Made();
        Check("made in the middle of a phase, where one was missed: there", Presence.Has(0x10000));

        Fresh();
        slots[30] = 0x600;
        Check("a copy that's in no list, only in its slot: there, with no place in the list", Presence.Has(0x600, "Pose") && Presence.Place(0x600) == -1);
        reads = 0;
        for(var i = 0; i < 1000; i++) Presence.Has(0x600);
        Check("...not gone through the list for each time", reads == 0, reads);
        slots[30] = 0;
        Check("...taken away: gone at once", !Presence.Has(0x600));
        slots[30] = 0x601;
        Check("...another in its slot: still gone", !Presence.Has(0x600) && Presence.Has(0x601));
        table[230] = 0x601;
        Presence.Begin("the bone update");
        Check("...in the list by the next phase: at its place", Presence.Place(0x601) == 230);

        Fresh();
        loose[0x700] = false;
        Check("a loose model not drawn yet: not there, and nothing to tell", !Presence.Has(0x700, "MinionPose") && told.IsEmpty);
        loose[0x700] = true;
        Check("...drawn: there at once, in the same phase", Presence.Has(0x700, "MinionPose") && reads == 0, reads);
        Check("...with no place in the list", Presence.Place(0x700) == -1);

        Fresh();
        table[4] = 0x100;
        Presence.Has(0x100);
        table[4] = 0;
        for(var i = 0; i < 5; i++) { Presence.Has(0x100, "ApplyLeashes"); Presence.Begin("the tick"); }
        Check("a reader refused: told once, and who it was", told.Count == 1 && told.First().Contains("ApplyLeashes") && told.First().Contains("object 4"), string.Join(" / ", told));
        Presence.Has(0x999, "ApplyLeashes");
        Check("...somebody no list ever had: told apart from that", told.Count == 2 && told.Last().Contains("in no list"), told.Last());
        Presence.Has(0x999, "ApplyKiss");
        Presence.Has(0x999);
        Check("...another reader: told too - who only asks isn't", told.Count == 3 && told.Last().Contains("ApplyKiss"), told.Last());

        Fresh();
        for(var i = 0; i < 10000; i++) { table[5] = 0x100000 + i; Presence.Has(table[5]); }
        table[6] = 0x100;
        Presence.Has(0x100);
        reads = 0;
        Check("ten thousand come and gone: who's there now is still known by the place", Presence.Has(0x100) && Presence.Has(table[5]) && reads == 2, reads);

        Fresh();
        Presence.OnThread("set position");
        Check("the frame's own thread: nothing to tell", told.IsEmpty);
        var other = new Thread(() => { for(var i = 0; i < 3; i++) { Presence.OnThread("set position"); Presence.Begin("the bone update"); } });
        other.Start();
        other.Join();
        Check("another thread: told once for each, nothing thrown", told.Count == 2 && told.Any(t => t.Contains("set position")) && told.Any(t => t.Contains("the bone update")), string.Join(" / ", told));
        Presence.Use(_ => 0, Size, _ => 0, Slots, _ => null, _ => throw new InvalidOperationException());
        Check("a log that fails doesn't get in the way", !Presence.Has(0x100, "Pose"));

        Fresh();
        table[4] = 0x100;
        slots[30] = 0x600;   // (in its slot only: found again after each Begin, which another thread's may cut in on)
        var wrong = 0;
        Parallel.For(0, 8, n => {
            for(var i = 0; i < 20000; i++) {
                if(n == 0) Presence.Begin("the tick");
                if(!Presence.Has(0x100) || !Presence.Has(0x600) || Presence.Has(0x900 + n)) Interlocked.Increment(ref wrong);
            }
        });
        Check("asked from several threads at once: right each time", wrong == 0, wrong);

        ComeAndGo();
        Kept();

        // ---- the getters themselves: they ask before the first read
        var source = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "source");
        foreach(var (file, getter) in new[] { ("SkeletonBones.cs", "Pose"), ("StandInBones.cs", "MinionPose"), ("SkeletonBones.cs", "FacePose") }) {
            var body = Regex.Match(File.ReadAllText(Path.Combine(source, file)), $@"hkaPose\* {getter}\(nint actor.*?\n    }}", RegexOptions.Singleline).Value;
            int asks = body.IndexOf("if(!Presence.Has(actor, reader)) return null;", StringComparison.Ordinal), casts = body.IndexOf("*)actor)", StringComparison.Ordinal);
            Check($"{getter} asks before it reads", asks > 0 && casts > asks, $"{asks}, {casts}");
        }

        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---- what's kept by their address (source/ByAddress.cs)

    private static void Kept() {
        Watched();
        var map = ByAddress.Map<string>();
        var shared = ByAddress.Shared<string>();
        var set = ByAddress.Set();
        var hands = ByAddress.Map<(nint Who, int Side), int>(k => k.Who);
        var pairs = ByAddress.Map<(nint From, nint On), int>(k => k.From, k => k.On);
        var sharedPairs = ByAddress.Shared<(nint From, nint On), int>(k => k.From, k => k.On);
        var setPairs = ByAddress.Set<(nint From, nint On)>(k => k.From, k => k.On);
        void Fill() {
            foreach(nint who in new[] { 0x100, 0x200, 0x300 }) {
                (map[who], shared[who], hands[(who, 0)], hands[(who, 1)]) = ("theirs", "theirs", 1, 1);
                set.Add(who);
            }
            foreach(var pair in new (nint, nint)[] { (0x100, 0x200), (0x200, 0x100), (0x200, 0x300), (0, 0x300) }) { (pairs[pair], sharedPairs[pair]) = (1, 1); setPairs.Add(pair); }
        }
        string Now() => $"{map.Count} {shared.Count} {set.Count} {hands.Count} {pairs.Count} {sharedPairs.Count} {setPairs.Count}";
        Put(4, 0x100, 1);
        Put(5, 0x200, 2);
        Put(6, 0x300, 3);
        Next();
        Fill();
        Next();
        Check("nobody gone: all of it kept", Now() == "3 3 3 6 4 4 4", Now());
        var wereThere = -1;
        Presence.Gone += who => wereThere = map.Count;
        Put(4, 0);
        Next();
        Check("one gone: what's kept of them dropped, in a pair with somebody else too - the others' kept", Now() == "2 2 2 4 2 2 2" && !map.ContainsKey(0x100) && pairs.ContainsKey((0x200, 0x300)), Now());
        Check("...before whoever listens is told", wereThere == 2, wereThere);
        Put(4, 0x100, 9);
        Next();
        Check("...somebody else at that address: nothing of the one before them", !map.ContainsKey(0x100) && !hands.ContainsKey((0x100, 1)) && !shared.ContainsKey(0x100));
        Fill();
        Put(4, 0x100, 10);
        Next();
        Check("...and with no look at it empty in between: the same", Now() == "2 2 2 4 2 2 2", Now());
        Put(5, 0);
        Put(6, 0);
        Next();
        Check("0 is nobody: never gone, but who it's kept with is", pairs.Count == 0, Now());
        pairs[(0, 0x100)] = 1;
        Next();
        Check("...kept with somebody there: kept", pairs.Count == 1);

        // (a body of ours: in no list, so said by whoever lets go of it)
        (map[0x900], map[0x100]) = ("a loose model's", "theirs");
        Next();
        Check("what's kept of a loose body stays while it's ours", map.Count == 2);
        Presence.LetGo(0x900);
        Check("...let go of: still there in the same phase", map.ContainsKey(0x900));
        Next();
        Check("...dropped in the next, and nobody told gone for it", map.Count == 1 && map.ContainsKey(0x100) && gone.Count == 0, string.Join(",", gone));

        Fill();
        zone = 131;
        Next();
        Check("another zone: who's still there keeps it, who isn't doesn't, though nobody was told gone", map.Count == 1 && map.ContainsKey(0x100) && gone.Count == 0, Now());
        Fill();
        Presence.Leave(LeftWhy.TurnedOff);
        Check("turned off: nothing dropped, who goes meanwhile still is", map.Count == 3);
        Presence.Leave(LeftWhy.LoggedOut);
        Check("logged out: all of it dropped, what's kept with nobody too", Now() == "0 0 0 0 0 0 0", Now());

        // (till the look in the game: who goes is only noted)
        Watched();
        Presence.Acts = false;
        Put(4, 0x100, 1);
        Next();
        Fill();
        Put(4, 0);
        Next();
        zone = 131;
        Next();
        Check("not acting on it yet: noted, nobody told, all of it kept, in another zone too", Now() == "3 3 3 6 4 4 4" && gone.Count == 0 && Told("gone: object 4") && Told("LEFT: Zone"), Now());
        map[0x900] = "a loose model's";
        Presence.LetGo(0x900);
        Next();
        Check("...but a body of ours let go of: dropped", map.Count == 3 && !map.ContainsKey(0x900), Now());
        Presence.Leave(LeftWhy.LoggedOut);
        Check("...and logged out: all of it", Now() == "0 0 0 0 0 0 0", Now());

        // (one that can't: a key that throws)
        Watched();
        Put(4, 0x100, 1);
        Next();
        var bad = ByAddress.Map<(nint Who, int Side), int>(_ => throw new InvalidOperationException("invented"));
        var after = ByAddress.Map<int>();
        (bad[(0x100, 0)], after[0x100], map[0x100]) = (1, 1, "theirs");
        Put(4, 0);
        Next();
        Check("one that fails: the others are dropped all the same, and it's in the log", after.Count == 0 && map.Count == 0 && failures.Count(t => t.Contains("dropping")) == 1, string.Join(" / ", failures));
        bad.Clear();

        // (nothing holds on to a map nobody has any more)
        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Short() { var one = ByAddress.Map<int>(); one[0x100] = 1; return new(one); }
        var short_ = Short();
        GC.Collect();
        Check("a map whose owner's gone isn't kept for this", !short_.IsAlive);
        ByAddress.Drop(_ => false, _ => { });

        // (what it costs with a crowd's worth in as many as there are)
        var many = Enumerable.Range(0, 300).Select(_ => ByAddress.Map<int>()).ToList();
        foreach(var one in many) for(var i = 0; i < 100; i++) one[0x10000 + i] = i;
        for(var i = 0; i < 300; i++) ByAddress.Drop(who => who == 1, _ => { });
        var from = System.Diagnostics.Stopwatch.GetTimestamp();
        for(var i = 0; i < 20; i++) ByAddress.Drop(who => who == 1, _ => { });
        Console.WriteLine($"     300 maps of 100 each gone through: {System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMicroseconds / 20:0} us");
        GC.KeepAlive(many);
    }

    // ---- who has gone

    private static readonly uint[] ids = new uint[Size + Slots];
    private static readonly List<nint> gone = new();
    private static readonly List<LeftWhy> left = new();
    private static uint zone;
    /// <summary>Full: only who isn't there any more goes, all of it only past what there can be.</summary>
    private static void MakingRoom() {
        Fresh();
        for(var i = 0; i < 6; i++) table[i] = 0x100 * (i + 1);
        Presence.Begin("the tick");
        const nint Away = 0x9900;
        var one = new Dictionary<nint, int> { [0x100] = 1, [0x200] = 2, [Away] = 3 };
        ByAddress.MakeRoom(one, 4, 0x300);
        Check("room for one more yet: nobody's let go of", one.Count == 3);
        ByAddress.MakeRoom(one, 3, 0x200);
        Check("...or they're in it already", one.Count == 3);
        ByAddress.MakeRoom(one, 3, 0x300);
        Check("full: who isn't there any more goes, the others stay", one.Count == 2 && one[0x100] == 1 && one[0x200] == 2);
        ByAddress.MakeRoom(one, 2, 0x300);
        Check("full of who's there: all stay, one more than was asked for", one.Count == 2);
        var sides = new ConcurrentDictionary<(nint, int), int> { [(0x100, 0)] = 1, [(0x100, 1)] = 1, [(Away, 1)] = 1 };
        ByAddress.MakeRoom(sides, 3);
        Check("by somebody and a side", sides.Count == 2 && !sides.ContainsKey((Away, 1)));
        var pairs = new Dictionary<(nint, nint), int> { [(0x100, 0x200)] = 1, [(0x100, Away)] = 1, [(Away, 0x100)] = 1 };
        ByAddress.MakeRoom(pairs, 3, (0x300, 0x100));
        Check("by two: either gone and it goes", pairs.Count == 1 && pairs.ContainsKey((0x100, 0x200)));
        var wrong = Enumerable.Range(0, 1024).ToDictionary(i => ((nint)0x100, i), i => i);
        ByAddress.MakeRoom(wrong, 16);
        Check("more than there can be of who's there: all of it", wrong.Count == 0);
    }

    private static long time;
    private static bool telling;
    private static readonly Dictionary<nint, string> called = new();
    private static readonly List<string> failures = new();

    private static void Watched() {
        Fresh();
        Array.Clear(ids);
        gone.Clear();
        left.Clear();
        called.Clear();
        failures.Clear();
        (zone, time, telling) = (130, 0, true);
        Presence.Watch((who, id) => { table.CopyTo(who, 0); slots.CopyTo(who, Size); ids.CopyTo(id, 0); }, () => zone, () => telling, () => time, who => called.GetValueOrDefault(who, ""), failures.Add);
        Presence.Gone += gone.Add;
        Presence.Left += left.Add;
        Presence.Acts = true;
    }

    /// <summary>A phase later: who was told gone.</summary>
    private static string Next(int ms = 5) {
        gone.Clear();
        time += ms;
        Presence.Begin("the tick");
        return string.Join(",", gone.Select(g => $"{g:X}").Order());
    }

    private static void Put(int place, nint who, uint id = 0) => (table[place], ids[place]) = (who, id);
    private static void PutSlot(int slot, nint who, uint id = 0) => (slots[slot], ids[Size + slot]) = (who, id);
    private static bool Told(string what) => told.Any(t => t.Contains(what));

    private static void ComeAndGo() {
        const uint None = 0xE0000000;
        Watched();
        Put(4, 0x100, 0xA1);
        Put(818, 0x200, None);
        Check("who comes isn't gone, and has a number from the next phase on", Presence.Number(0x100) == 0 && Next() == "" && Presence.Number(0x100) != 0 && Presence.Number(0x100) != Presence.Number(0x200));
        var number = Presence.Number(0x100);
        Check("...nothing changes: the same number, nothing told", Next() == "" && Next() == "" && Presence.Number(0x100) == number && told.IsEmpty, string.Join(" / ", told));
        Put(4, 0);
        Check("taken away in the middle of a phase: no number at once, told as the next one starts, once", Presence.Number(0x100) == 0 && gone.Count == 0 && Next() == "100" && Next() == "" && Told("gone: object 4 (id A1, at 100)"), told.LastOrDefault());
        Put(4, 0x100, 0xB2);
        Check("somebody else there later: not gone again, another number", Next() == "" && Presence.Number(0x100) > number);
        number = Presence.Number(0x100);
        Put(4, 0x100, 0xC3);
        Check("somebody else at once, never seen empty (another id): gone as the next phase starts, and another number", Next() == "100" && Presence.Number(0x100) > number && !told.Last().Contains("gone:") && Told("REPLACED, never seen empty: object 4 (id C3, at 100), was object 4 (id B2, at 100)"), told.LastOrDefault());
        number = Presence.Number(0x100);
        (table[4], table[9], ids[9]) = (0, 0x100, 0xC3);
        Check("at another place of the list: another one - the log says it's the same id", Next() == "100" && Told("BACK after 0 ms, the same one: object 9 (id C3, at 100), was at place 4") && Presence.Number(0x100) != number && Presence.Number(0x100) != 0);
        (table[9], table[4], ids[4]) = (0, 0x100, 0xC3);
        Check("...to a lower place too", Next() == "100" && Presence.Number(0x100) != 0 && Next() == "");
        Put(5, 0x300, 0xD4);
        Next();
        Put(4, 0x300, 0xD4);
        Put(5, 0x100, 0xC3);
        Check("two who swapped places: both", Next() == "100,300" && Next() == "" && Presence.Number(0x100) != 0 && Presence.Number(0x300) != 0);

        Watched();
        foreach(var none in new[] { 0u, None }) {
            Put(4, 0x100, none);
            Next();
            number = Presence.Number(0x100);
            Put(4, 0x100, 0xA1);
            Check($"given its id later ({none:X}): the same one", Presence.Number(0x100) == number && Next() == "" && Presence.Number(0x100) == number);
            Put(4, 0x100, None);
            Check("...an id taken from it: not the same one", Next() == "100");
        }

        Watched();
        PutSlot(30, 0x600, None);
        Next();
        number = Presence.Number(0x600);
        Check("a copy that's only in its slot: has a number", number != 0 && Next() == "");
        Put(230, 0x600, None);
        Check("...then listed too: the same one", Next() == "" && Presence.Number(0x600) == number && Next() == "");
        Put(230, 0);
        Check("...not listed any more, still in its slot: the same one", Next() == "" && Presence.Number(0x600) == number && Next() == "");
        Put(230, 0x600, None);
        Next();
        Put(230, 0);
        PutSlot(30, 0);
        Check("...taken away: gone, once", Presence.Number(0x600) == 0 && Next() == "600" && Next() == "");
        PutSlot(30, 0x600, None);
        Next();
        PutSlot(30, 0x601, None);
        Check("another in its slot: gone", Next() == "600" && Presence.Number(0x601) != 0);

        Watched();
        Put(4, 0x100, 0xA1);
        Put(5, 0x200, None);
        Put(6, 0x300, 0xC3);
        Next();
        Put(4, 0);
        Put(5, 0);
        Put(6, 0);
        Next(16);
        Put(4, 0x100, 0xA1);
        Put(5, 0x200, None);
        Next(16);
        Check("missing for a moment and there again: told apart, sure with an id", Told("BACK after 16 ms, the same one: object 4") && Told("BACK after 16 ms, maybe the same one: object 5"), string.Join(" / ", told));
        Put(6, 0x300, 0xC3);
        Next(5000);
        Check("...back after a while: left and came again", !told.Any(t => t.Contains("BACK") && t.Contains("object 6")));
        Put(6, 0);
        Next();
        Put(7, 0x300, 0xE5);
        Next(60_000);
        Check("the sums, once a minute, when they've changed", told.Last().Contains("since loading: gone 4 (and 0 things), replaced without being seen empty 0, back within 2 s as the same one 1 (maybe 1 more, without an id), somebody else at a gone one's address 1,"), told.Last());
        var lines = told.Count;
        Next(60_000);
        Check("...not when they haven't", told.Count == lines);

        Watched();
        Put(4, 0x100, 0xA1);
        called[0x100] = "Pc \"Testa\"";
        Next();
        called[0x100] = "Pc \"Other\"";
        Put(4, 0x100, 0xB2);
        Next();
        Check("what they're called: the one there now, and the one who was", Told("(id B2, at 100) Pc \"Other\", was object 4 (id A1, at 100) Pc \"Testa\""), told.LastOrDefault());
        Put(4, 0);
        called.Clear();
        Next();
        Check("...one who has gone: as they were called while there", Told("gone: object 4 (id B2, at 100) Pc \"Other\""), told.LastOrDefault());
        Put(4, 0x100, 0xB2);
        Next(5000);
        Put(4, 0);
        Next();
        Put(9, 0x100, 0xB2);
        Next(20);
        Check("missing for a moment, back at another place of the list: the same one", Told("BACK after 20 ms, the same one: object 9") && Told("was at place 4"), told.LastOrDefault());

        Watched();
        for(var i = 0; i < 20; i++) Put(10 + i, 0x1000 + i, 0x50u + (uint)i);
        Put(600, 0x9000);
        Next();
        for(var i = 0; i < 20; i++) Put(10 + i, 0);
        Put(600, 0);
        Next();
        Check("a crowd gone at once: one line", told.Count == 1 && told.First().Contains("and 12 more"), told.FirstOrDefault());
        Check("...each of them told to who listens, things too", gone.Count == 21, gone.Count);
        Put(600, 0x9000);
        Next();
        Put(600, 0);
        Next();
        Check("...only a thing: counted, no line", told.Count == 1);
        telling = false;
        Put(10, 0x1000, 1);
        Next();
        Put(10, 0);
        Check("logging off: told to who listens, nothing written", Next(100_000) == "1000" && told.Count == 1);

        Watched();
        Next();
        zone = 0;
        Next();
        Check("between two zones: not left yet", left.Count == 0);
        zone = 130;
        Next();
        Check("...the same one again: not left", left.Count == 0);
        zone = 131;
        Next();
        Next();
        Check("another zone: left, once", left.SequenceEqual([LeftWhy.Zone]) && Told("LEFT: Zone (130 to 131)"), string.Join(" / ", told));
        Presence.Leave(LeftWhy.LoggedOut);
        Next();   // (the last zone still said for a moment)
        zone = 0;
        Next();
        zone = 200;
        Next();
        Check("logged out: at once - logging in somewhere else isn't another zone", left.SequenceEqual([LeftWhy.Zone, LeftWhy.LoggedOut]));
        zone = 201;
        Next();
        Check("...the next one after that is", left.SequenceEqual([LeftWhy.Zone, LeftWhy.LoggedOut, LeftWhy.Zone]));

        Watched();
        Put(4, 0x100, 1);
        Put(5, 0x200, 2);
        Next();
        Presence.Gone -= gone.Add;
        Presence.Gone += _ => throw new InvalidOperationException("invented");
        Presence.Gone += gone.Add;
        Presence.Left -= left.Add;
        Presence.Left += _ => throw new InvalidOperationException("invented");
        Presence.Left += left.Add;
        (table[4], table[5]) = (0, 0);
        Check("one who listens fails: the others are told all the same, and it's in the log once", Next() == "100,200" && failures.Count(t => t.Contains("somebody gone failed")) == 1);
        Presence.Leave(LeftWhy.TurnedOff);
        Check("...leaving too", left.SequenceEqual([LeftWhy.TurnedOff]));

        Watched();
        Put(4, 0x100, 1);
        Next();
        Put(4, 0);
        gone.Clear();
        var elsewhere = new Thread(() => Presence.Begin("the bone update"));
        elsewhere.Start();
        elsewhere.Join();
        Check("a phase on another thread: nobody's told there, but in the next one here", gone.Count == 0 && Next() == "100");

        // (against a plain account of the same: whoever isn't where they were with the id they had is told, nobody else)
        Watched();
        var dice = new Random(7);
        var was = new Dictionary<nint, (int Place, uint Id)>();
        string? wrong = null;
        for(var round = 0; round < 3000 && wrong == null; round++) {
            for(var n = dice.Next(6); n > 0; n--) {
                var place = dice.Next(12);
                if(dice.Next(3) == 0) { Put(place, 0); continue; }
                nint who = 0x100 + dice.Next(16);
                if(Array.IndexOf(table, who) is >= 0 and var before) Put(before, 0);
                Put(place, who, dice.Next(4) == 0 ? None : (uint)dice.Next(1, 4));
            }
            var now = Enumerable.Range(0, 12).Where(p => table[p] != 0).ToDictionary(p => table[p], p => (p, ids[p]));
            var should = string.Join(",", was.Where(w => !now.TryGetValue(w.Key, out var n) || n.p != w.Value.Place || (w.Value.Id != None && n.Item2 != w.Value.Id)).Select(w => $"{w.Key:X}").Order());
            if(Next() is var said && said != should) wrong = $"round {round}: {said}, not {should}";
            if(now.Keys.Any(w => Presence.Number(w) == 0) || now.Keys.Select(Presence.Number).Distinct().Count() != now.Count) wrong ??= $"round {round}: numbers";
            was = now;
        }
        Check("three thousand phases of coming, going, swapping: right each time", wrong == null, wrong);

        // (how long a look takes, a full crowd standing still)
        Watched();
        for(var i = 0; i < 400; i++) Put(i, 0x10000 + i, (uint)i + 1);
        Next();
        for(var i = 0; i < 3; i++) { for(var n = 0; n < 2000; n++) Presence.Begin("the tick"); Thread.Sleep(150); }   // (compiled well first)
        var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        var from = System.Diagnostics.Stopwatch.GetTimestamp();
        for(var i = 0; i < 2000; i++) Presence.Begin("the tick");
        var us = System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMicroseconds / 2000;
        var bytes = (GC.GetAllocatedBytesForCurrentThread() - bytesBefore) / 2000;
        Check("nobody comes or goes: a look makes nothing", bytes == 0, $"{bytes} bytes, {us:0.0} us");
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
