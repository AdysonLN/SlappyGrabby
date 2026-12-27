using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace GrabbySlappy.Tests;

// Without arguments: the checks. With "write": the order as it is in source goes into order.txt - only when it's meant to change.
internal static class Program {
    private static int failed;

    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private static int Main(string[] args) {
        if(args is ["child", var folder]) return Child(folder);
        Order Source() => new(new[] { "Frame.cs", "Frames.cs" }.Select(f => File.ReadAllText(Path.Combine(Here(), "..", "..", "source", f))).ToArray());
        var order = Path.Combine(Here(), "order.txt");
        if(args is ["write"]) { File.WriteAllLines(order, Source().Lines()); return 0; }
        OnItsOwn();
        Resting();
        Forgiven();
        NeverRests();
        CleansUp();
        Said();
        Noted();
        MadeToFail();
        Spread();
        LeashFails(File.ReadAllLines(order));
        InSource(Source(), File.ReadAllLines(order));
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool good, object? saw = null) {
        if(!good) failed++;
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(good || saw == null ? "" : $": {saw}")}");
    }

    /// <summary>A list on a clock of its own: what ran, what was cleared, what was said.</summary>
    private sealed class Bench {
        internal long Now = 1000;
        internal readonly List<string> Ran = new();
        internal readonly List<string> Lines = new();
        internal readonly HashSet<string> Bad = new();
        internal readonly FrameSteps List;
        internal Func<Exception> Error = () => new InvalidOperationException("no");

        internal Bench(bool rests, params string[] names) =>
            List = new FrameSteps(CrashNote.Phase.Bones, rests, () => Ran.Add("clear"), (_, run) => run(), (line, _) => Lines.Add(line), () => Now,
                names.Select(n => new FrameSteps.Step(n, () => Do(n), () => Ran.Add($"{n} cleaned up"))).ToArray());

        private void Do(string name) { Ran.Add(name); if(Bad.Contains(name)) throw Error(); }

        internal string Frame(long ms = 16) { Now += ms; Ran.Clear(); List.Run(); return string.Join(",", Ran.Where(r => r != "clear" && !r.Contains("cleaned"))); }
    }

    private static void OnItsOwn() {
        var b = new Bench(true, "one", "two", "three", "last");
        Check("in order", b.Frame() == "one,two,three,last");
        b.Bad.Add("two");
        Check("one throws: the others run", b.Frame() == "one,two,three,last");
        Check("it's tried again the next frame", b.Frame() == "one,two,three,last");
        foreach(var n in new[] { "one", "two", "three", "last" }) b.Bad.Add(n);
        Check("all throw: all were tried, the last one too", b.Frame() == "one,two,three,last");
        var thrown = false;
        var worst = new FrameSteps(CrashNote.Phase.Bones, true, () => throw new Exception(), (_, run) => run(), (_, _) => throw new Exception(), () => 0,
            new FrameSteps.Step("a", () => throw new Exception(), () => throw new Exception()), new FrameSteps.Step("b", () => thrown = true));
        try { worst.Run(); } catch(Exception) { thrown = false; }
        Check("nothing gets out, though clearing, cleaning up and the log throw as well", thrown);
    }

    private static void Resting() {
        var b = new Bench(true, "good", "bad", "last");
        b.Bad.Add("bad");
        for(var i = 0; i < 9; i++) b.Frame();
        Check("nine failures in a row: not left out yet", b.List.Resting.Length == 0);
        b.Frame();
        Check("the tenth: it rests, it alone", b.List.Resting.SequenceEqual(new[] { "bad" }) && b.List.Rests("bad") && !b.List.Rests("good"));
        Check("the others go on without it", b.Frame() == "good,last");
        var from = b.Now - 16;
        var rests = new List<long>();
        for(var i = 0; i < 7; i++) {
            while(!b.Frame(1).Contains("bad")) { }
            rests.Add(b.Now - from);
            from = b.Now;
        }
        Check("left out for 2 s, then twice as long each time, a minute at most", rests.SequenceEqual(new long[] { 2000, 4000, 8000, 16000, 32000, 60000, 60000 }), string.Join(" ", rests));
        b.Bad.Clear();
        b.Now += 60000;
        Check("it works again: it's back, and no longer named", b.Frame() == "good,bad,last" && b.List.Resting.Length == 0);
        for(var i = 0; i < 3; i++) b.Frame();
        b.Bad.Add("bad");
        for(var i = 0; i < 9; i++) b.Frame();
        Check("after it worked it takes ten in a row again", b.List.Resting.Length == 0);
        b.Frame();
        b.Frame(30000);
        Check("but failing again so soon, its rest is still the long one", b.List.Rests("bad") && b.Ran.All(r => r != "bad"));
    }

    private static void Forgiven() {
        var b = new Bench(true, "bad");
        void Ten() { b.Bad.Add("bad"); for(var i = 0; i < 10; i++) b.Frame(); b.Bad.Clear(); }
        bool Rests(long ms) { b.Now += ms - 17; var before = b.Frame() == ""; return before && b.Frame() == "bad"; }
        Ten();
        Check("(the first rest)", Rests(2000));
        for(var i = 0; i < 59; i++) b.Frame(1000);
        Ten();
        Check("less than a minute good: the next rest is the longer one", Rests(4000));
        for(var i = 0; i < 61; i++) b.Frame(1000);
        Ten();
        Check("a minute good: the next rest is the first again", Rests(2000));
        // (failing now and then, never ten in a row)
        for(var i = 0; i < 100; i++) { b.Bad.Add("bad"); b.Frame(); b.Bad.Clear(); b.Frame(); }
        Check("failing every other frame: never left out", b.List.Resting.Length == 0);
    }

    private static void NeverRests() {
        var b = new Bench(false, "sync", "last");
        b.Bad.Add("sync");
        var all = true;
        for(var i = 0; i < 500; i++) all &= b.Frame() == "sync,last";
        Check("a list that doesn't rest its steps tries each every frame", all && b.List.Resting.Length == 0);
    }

    private static void CleansUp() {
        var b = new Bench(true, "one", "two");
        b.Frame();
        Check("cleared before the first, and not in between", b.Ran.SequenceEqual(new[] { "clear", "one", "two" }));
        b.Bad.Add("one");
        b.Frame();
        Check("after a failure: cleared, cleaned up, cleared, then the next", b.Ran.SequenceEqual(new[] { "clear", "one", "clear", "one cleaned up", "clear", "two" }), string.Join(",", b.Ran));
    }

    private static void Said() {
        var b = new Bench(false, "one", "two");
        b.Bad.Add("one");
        for(var i = 0; i < 100; i++) b.Frame(100);   // (10 s)
        Check("the same error every frame for 10 s: said twice", b.Lines.Count == 2, b.Lines.Count);
        b.Lines.Clear();
        b.Error = () => new NullReferenceException();
        b.Frame();
        Check("another error of it: said at once", b.Lines.SequenceEqual(new[] { "one failed" }));
        b.Lines.Clear();
        b.Bad.Add("two");
        b.Frame();
        Check("the same kind from another step: said at once", b.Lines.SequenceEqual(new[] { "two failed" }));
        var resting = new Bench(true, "one");
        resting.Bad.Add("one");
        for(var i = 0; i < 1000; i++) resting.Frame();
        Check("the log says when it's left out", resting.Lines.Any(l => l.Contains("in a row, left out for")), string.Join("; ", resting.Lines));
    }

    /// <summary>A game that goes down in the middle of a list.</summary>
    private static int Child(string folder) {
        CrashNote.Now = new CrashNote(folder, "1");
        var phase = CrashNote.Now.During(CrashNote.Phase.Bones);
        new FrameSteps(CrashNote.Phase.Bones, true, () => { }, (_, run) => run(), (_, _) => { }, null,
            new FrameSteps.Step("first", () => { }), new FrameSteps.Step("second", () => Process.GetCurrentProcess().Kill()), new FrameSteps.Step("third", () => { })).Run();
        return 0;
    }

    private static void Noted() {
        var folder = Path.Combine(Path.GetTempPath(), $"FrameSteps.Tests.{Environment.ProcessId}");
        Directory.CreateDirectory(folder);
        try {
            using(var child = Process.Start(Environment.ProcessPath!, new[] { "child", folder })) child.WaitForExit();
            var past = CrashNote.Past(folder);
            Check("the crash note names the step it was in", past.Count == 1 && past[0].Text.Contains("bone update / second"), past.Count == 1 ? past[0].Text : past.Count);
        } finally { Directory.Delete(folder, true); }
        var timed = new List<string>();
        new FrameSteps(CrashNote.Phase.Bones, true, () => { }, (name, run) => { timed.Add(name); run(); }, (_, _) => { }, null, new FrameSteps.Step("first", () => { }), new FrameSteps.Step("second", () => { })).Run();
        Check("each step is timed under its name", timed.SequenceEqual(new[] { "first", "second" }));
    }
    private static void MadeToFail() {
        var b = new Bench(true, "hands", "deleting objects");
        Check("made to fail: only one that's there", !b.List.Fail("nobody", 1000) && b.List.Fail("Hands", 5000));
        Check("it fails without running, the last one still runs", b.Frame() == "deleting objects" && b.Lines.Count == 1);
        for(var i = 0; i < 20; i++) b.Frame();
        Check("again and again: it rests", b.List.Rests("hands"));
        for(var i = 0; i < 130; i++) b.Frame(100);
        Check("and comes back by itself", b.Frame() == "hands,deleting objects" && b.List.Resting.Length == 0);
    }

    /// <summary>The bone update's own parts, by their names: one of the leashes' throws, and the phones, the crowd and the signs go on.</summary>
    private static void LeashFails(string[] order) {
        var names = order.Select(l => l.Split(" | ")).Where(l => l[0] == "Bones").Select(l => l[1]).ToArray();
        var b = new Bench(true, names);
        b.Bad.Add("leash");
        string[] after = ["phones", "crowd", "hands after phones", "signs", "stand-ins unheld"];
        Check("the leash's part throws: the phones, the crowd, the hands after them and the signs run, in this order", b.Frame().Contains("leash," + string.Join(',', after) + ","));
        for(var i = 0; i < 20; i++) b.Frame();
        Check("...and while it's left out", b.List.Resting.SequenceEqual(["leash"]) && !b.Ran.Contains("leash") && after.All(b.Ran.Contains));

        var held = new HeldStandIns();
        string Hidden() => string.Join(',', new[] { (1, HeldStandIns.Whose.Leashes), (2, HeldStandIns.Whose.Leashes), (3, HeldStandIns.Whose.Phones), (4, HeldStandIns.Whose.Phones), (5, HeldStandIns.Whose.Others) }.Where(s => held.Unheld(s.Item1, s.Item2)).Select(s => s.Item1));
        void Frame(bool leashes, bool phones) {
            held.Begin();
            held.Add(1);
            if(leashes) held.Done(HeldStandIns.Whose.Leashes);
            held.Add(3);
            if(phones) held.Done(HeldStandIns.Whose.Phones);
        }
        Frame(true, true);
        Check("what nobody holds is hidden", Hidden() == "2,4,5", Hidden());
        Frame(false, true);
        Check("the leashes not gone through: none of them is, the rest as ever", Hidden() == "4,5", Hidden());
        Frame(true, false);
        Check("the phones not gone through: neither a phone nor a stick", Hidden() == "2,5", Hidden());
        held.Begin();
        Check("a new frame: nothing known of the one before", Hidden() == "5", Hidden());
    }

    /// <summary>Lists of one frame, each part taking so many ms the first time and none after.</summary>
    private static void Spread() {
        var clock = 0.0;
        var firsts = new FirstRuns(() => clock);
        var ran = new List<string>();
        FrameSteps List(params (string Name, double Ms)[] parts) => new(CrashNote.Phase.Ui, false, () => { }, (_, run) => run(), (_, _) => { }, () => 1000,
            parts.Select(p => new FrameSteps.Step(p.Name, () => {
                if(!ran.Contains(p.Name)) clock += p.Ms;
                ran.Add(p.Name);
                if(p.Name == "c") throw new InvalidOperationException();
            })).ToArray()) { Firsts = firsts };
        string? told = null;
        string Frame(params FrameSteps[] lists) {
            var from = ran.Count;
            told = firsts.Frame();
            foreach(var list in lists) list.Run();
            return string.Join(",", ran.Skip(from));
        }
        var first = List(("a", 3), ("b", 4), ("c", 30), ("d", 1));
        var last = List(("x", 6), ("y", 0));
        Check("first runs: a frame takes them till its time is up, the one that goes past it ends", Frame(first, last) == "a,b,c", string.Join(",", ran));
        Check("...the next goes on from there: what ran runs again, one that threw had its first run", Frame(first, last) == "a,b,c,d,x,y", string.Join(",", ran));
        Check("...nothing said while some wait", told == null, told);
        Check("...then it's said how it went", Frame(first, last) == "a,b,c,d,x,y" && told == "6 parts of the frame run for the first time, over 2 frames: 37 ms at most in one, 'c' the slowest with 30", told);
        Check("...once", Frame(first, last) == "a,b,c,d,x,y" && told == null, told);
        var slow = List(("s", 50), ("t", 50), ("u", 50));
        Check("however long they take: one a frame, and a list after it waits too", Frame(slow, List(("v", 0))) == "s" && Frame(slow) == "s,t" && Frame(slow) == "s,t,u");
        var late = List(("on 1", 9), ("on 2", 0));
        Check("a list that starts later: what ran before isn't held up by it", Frame(late, last) == "on 1,x,y" && Frame(late, last) == "on 1,on 2,x,y");
        var all = 0;
        new FrameSteps(CrashNote.Phase.Bones, true, () => { }, (_, run) => run(), (_, _) => { }, null, Enumerable.Range(0, 3).Select(n => new FrameSteps.Step($"{n}", () => { clock += 50; all++; })).ToArray()).Run();
        Check("a list that isn't spread: all of it in the first frame", all == 3);
    }

    private static void InSource(Order source, string[] kept) {
        var now = source.Lines().ToArray();
        var differ = Enumerable.Range(0, Math.Max(now.Length, kept.Length)).Where(i => i >= now.Length || i >= kept.Length || now[i] != kept[i]).ToArray();
        Check("the frame's parts are in the order kept in order.txt", differ.Length == 0,
            differ.Length == 0 ? null : $"line {differ[0] + 1} is '{(differ[0] < now.Length ? now[differ[0]] : "")}', kept as '{(differ[0] < kept.Length ? kept[differ[0]] : "")}'");
        var names = source.Lists.SelectMany(l => l.Steps).Select(s => s.Name).ToArray();
        Check("each name is there once", names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length, string.Join(", ", names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)));
        // (its room is shared with the objects made and taken away, and what the render thread's at)
        Check("the crash note has room for them, and some left", names.Length <= CrashNote.MostNames - 30, names.Length);
        Check("...and for each name whole", names.All(n => System.Text.Encoding.UTF8.GetByteCount(n) <= 47));
        Check("only the bone update's own steps rest", source.Lists.Where(l => l.Rests).Select(l => l.Name).SequenceEqual(new[] { "Bones" }));
        Check("the last thing as drawn is taking objects away", source.Lists.Single(l => l.Name == "Drawn").Steps[^1].Run == "ownObjects.DeleteQueuedObjects");
        Check("the step the grab key asks about is one of the bones'", source.Lists.Single(l => l.Name == "Bones").Steps.Any(s => s.Name == source.Const("HandsStep")));
        Check("the game's original: called on both ways through, outside every guard", source.OriginalAlwaysRuns(out var why), why);
        Check("the bone update's hook is never switched off there", new[] { "OnRender", "BonesBefore", "BonesAfter" }.All(m => new[] { "Disable(", ".Rest(", ".Off(" }.All(off => !source.Method(m).Contains(off))));
    }
}
