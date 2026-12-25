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
    private const int Size = 819, Slots = 240;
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

        // ---- the getters themselves: they ask before the first read
        var source = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "source");
        foreach(var (file, getter) in new[] { ("Bodies.cs", "Pose"), ("Leash.cs", "MinionPose"), ("MouthFace.cs", "FacePose") }) {
            var body = Regex.Match(File.ReadAllText(Path.Combine(source, file)), $@"hkaPose\* {getter}\(nint actor.*?\n    }}", RegexOptions.Singleline).Value;
            int asks = body.IndexOf("if(!Presence.Has(actor, reader)) return null;", StringComparison.Ordinal), casts = body.IndexOf("*)actor)", StringComparison.Ordinal);
            Check($"{getter} asks before it reads", asks > 0 && casts > asks, $"{asks}, {casts}");
        }

        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
