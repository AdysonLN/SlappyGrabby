using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace GrabbySlappy.Tests;

// Without arguments: the checks. With "child <folder> <how>": a game that goes down (or waits to be killed) with a note open.
internal static class Program {
    private static int failed;

    [DllImport("kernel32.dll")] private static extern uint SetErrorMode(uint mode);
    [DllImport("kernel32.dll")] private static extern void RtlFillMemory(nint at, nint length, byte with);

    private static int Main(string[] args) {
        if(args.Length == 3 && args[0] == "child") return Child(args[1], args[2]);
        var top = Path.Combine(Path.GetTempPath(), $"CrashNote.Tests.{Environment.ProcessId}");
        Directory.CreateDirectory(top);
        try {
            Processes(top);
            Torn(top);
            Going(top);
            Errors(top);
        } finally { Directory.Delete(top, true); }
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool good) {
        if(!good) failed++;
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}");
    }

    private static string Folder(string top, string name) => Directory.CreateDirectory(Path.Combine(top, name)).FullName;
    private static string[] Notes(string folder) => Directory.GetFiles(folder, "crash_note_*.bin");

    // ---------------------------------------------------------------- the game that goes down

    private static int Child(string folder, string how) {
        SetErrorMode(3);   // (no window of Windows' about it)
        var note = new CrashNote(folder, "1.2.3");
        var phase = note.During(CrashNote.Phase.Bones);   // (no using, as in OnRender: an error nobody catches would run its end first)
        note.Object("deleting a character");
        note.Step(CrashNote.Phase.Bones, "leashes");
        if(how == "violation") RtlFillMemory(8, 4, 1);          // (in native code, as the game's own)
        if(how == "our violation") Marshal.WriteInt32(8, 1);    // (in ours: .NET makes an error of it)
        if(how == "clean") { phase.Dispose(); note.Dispose(); return 0; }
        if(how == "draw") note.Drawing(true);
        if(how == "log") { note.LogIs("one of the character before.log"); note.LogIs(LogName); }
        if(how is "kill" or "draw" or "log") Process.GetCurrentProcess().Kill();
        Console.WriteLine("ready");
        Thread.Sleep(60000);
        return 0;
    }

    private static Process Run(string folder, string how) {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach(var arg in new[] { "child", folder, how }) start.ArgumentList.Add(arg);
        var child = Process.Start(start)!;
        child.ErrorDataReceived += (_, _) => { };
        child.BeginErrorReadLine();
        return child;
    }

    private const string LogName = "session-2026-12-25_23-59-59_1234567890.log";   // (the longest there can be)
    private const string Expected = "The game closed while Slappy was in: bone update / leashes. Just before (0.0 s): deleting a character.";

    private static void Processes(string top) {
        foreach(var how in new[] { "kill", "violation", "our violation" }) {
            var folder = Folder(top, how);
            using var child = Run(folder, how);
            child.WaitForExit();
            var past = CrashNote.Past(folder);
            Check($"{how}: went down (exit {child.ExitCode:X})", child.ExitCode != 0);
            Check($"{how}: the note says where", past.Count == 1 && past[0].Text == Expected && past[0].Version == "1.2.3");
            if(past.Count == 1 && past[0].Text != Expected) Console.WriteLine($"     {past[0].Text}");
            Check($"{how}: when", past.Count == 1 && Math.Abs((DateTime.Now - past[0].At).TotalSeconds) < 60);
            Check($"{how}: told once", CrashNote.Past(folder).Count == 0 && Notes(folder).Length == 0);
        }
        var clean = Folder(top, "clean");
        using(var child = Run(clean, "clean")) child.WaitForExit();
        Check("ended properly: nothing left, nothing told", Notes(clean).Length == 0 && CrashNote.Past(clean).Count == 0);

        var two = Folder(top, "two");
        using var first = Run(two, "wait");
        using var second = Run(two, "wait");
        try {
            Check("two at once: both start", first.StandardOutput.ReadLine() == "ready" && second.StandardOutput.ReadLine() == "ready");
            Check("... a note each", Notes(two).Length == 2);
            Check("... neither told while they run", CrashNote.Past(two).Count == 0 && Notes(two).Length == 2);
            first.Kill();
            first.WaitForExit();
            Check("... one down: only its note told, the other's left alone", CrashNote.Past(two).Count == 1 && Notes(two).Single().Contains($"_{second.Id}."));
        } finally {
            if(!first.HasExited) first.Kill();
            second.Kill();
            second.WaitForExit();
        }
        Check("... then the other's", CrashNote.Past(two).Count == 1);
    }

    // ---------------------------------------------------------------- torn files

    /// <summary>A whole note's bytes, as a game that went down leaves them.</summary>
    private static byte[] Whole(string folder) {
        using var child = Run(folder, "kill");
        child.WaitForExit();
        var bytes = File.ReadAllBytes(Notes(folder).Single());
        File.Delete(Notes(folder).Single());
        return bytes;
    }

    private static void Torn(string top) {
        var folder = Folder(top, "torn");
        var whole = Whole(folder);
        Check("a whole one is read", CrashNote.Read(whole)?.Text == Expected);
        byte[] With(int at, byte[] value) { var copy = (byte[])whole.Clone(); value.CopyTo(copy, at); return copy; }
        var noise = new byte[CrashNote.Size];
        new Random(1).NextBytes(noise);
        var noiseInside = (byte[])noise.Clone();
        Array.Copy(whole, noiseInside, 12);
        var torn = new (string What, byte[] Bytes)[] {
            ("empty", Array.Empty<byte>()),
            ("cut off", whole[..100]),
            ("too long", whole.Concat(new byte[1]).ToArray()),
            ("all zeros", new byte[CrashNote.Size]),
            ("noise", noise),
            ("noise behind a good start", noiseInside),
            ("another layout", With(CrashNote.LayoutAt, BitConverter.GetBytes(CrashNote.Layout + 1))),
            ("a step that isn't there", With(CrashNote.PhasesAt, BitConverter.GetBytes(CrashNote.MostNames + 1))),
            ("a step without its name", With(CrashNote.PhasesAt, BitConverter.GetBytes(CrashNote.MostNames))),
            ("a time that can't be", With(CrashNote.BeatAt, BitConverter.GetBytes(-1L))),
            ("marked as ended properly", With(CrashNote.CleanAt, BitConverter.GetBytes(1))),
        };
        foreach(var (what, bytes) in torn) {
            File.WriteAllBytes(Path.Combine(folder, "crash_note_1.bin"), bytes);
            Check($"{what}: ignored, and gone", CrashNote.Past(folder).Count == 0 && Notes(folder).Length == 0);
        }
        File.WriteAllBytes(Path.Combine(folder, "crash_note_1.bin"), whole[..100]);
        File.WriteAllBytes(Path.Combine(folder, "crash_note_2.bin"), whole);
        Check("a torn one doesn't hide a whole one", CrashNote.Past(folder).Count == 1);
        Check("nothing running", CrashNote.Read(With(CrashNote.PhasesAt, new byte[16]))!.Text.StartsWith("The game closed without Slappy being unloaded. It was in none of its noted parts just then", StringComparison.Ordinal));
        Check("two phases at once: both", CrashNote.Read(With(CrashNote.PhasesAt, BitConverter.GetBytes(-1)))!.Text.Contains("in: frame update and bone update / leashes."));
        Check("the render thread's section", CrashNote.Read(With(CrashNote.SectionAt, BitConverter.GetBytes(1)))!.Text.Contains("bone update / leashes and drawing in the game's picture / "));
        Check("... in it: known as drawing", CrashNote.Read(With(CrashNote.SectionAt, BitConverter.GetBytes(1)))!.Drawing && !CrashNote.Read(whole)!.Drawing);
        var begun = CrashNote.Read(With(CrashNote.DrawingAt, BitConverter.GetBytes(1)))!;
        Check("drawing only just begun: known, and said", begun.Drawing && begun.Text == Expected.Replace("leashes.", "leashes. It had only just begun to draw in the game's picture."));
        Check("a mark that can't be: ignored", CrashNote.Read(With(CrashNote.DrawingAt, BitConverter.GetBytes(7))) == null);
        Check("object work long before: not told", CrashNote.Read(With(CrashNote.ObjectTimeAt, BitConverter.GetBytes(1L)))!.Text == "The game closed while Slappy was in: bone update / leashes.");
    }

    // ---------------------------------------------------------------- within one process

    private static void Going(string top) {
        var folder = Folder(top, "going");
        var note = new CrashNote(folder, "1");
        Check("kept", note.Kept && Notes(folder).Length == 1);
        var again = new CrashNote(folder, "1");
        Check("a second in the same game: goes on without", !again.Kept);
        using(again.During(CrashNote.Phase.Ui)) { again.Step(CrashNote.Phase.Ui, "a"); again.Section("b"); again.Object("c"); }
        again.Dispose();
        Check("... and leaves the first's alone", Notes(folder).Length == 1);
        for(var i = 0; i < CrashNote.MostNames + 20; i++) note.Step(CrashNote.Phase.Tick, $"step {i} {new string('ä', 60)}");
        note.Dispose();
        using(note.During(CrashNote.Phase.Ui)) { note.Step(CrashNote.Phase.Ui, "after"); note.Section(null); note.Object("after"); }
        note.Dispose();
        Check("too many, too long names, written after the end: nothing thrown, nothing left", Notes(folder).Length == 0);

        var racing = new CrashNote(folder, "1");
        var thrown = 0;
        var stop = false;
        var writers = Enumerable.Range(0, 4).Select(n => new Thread(() => {
            try { while(!Volatile.Read(ref stop)) { using var _ = racing.During((CrashNote.Phase)n); racing.Step((CrashNote.Phase)n, $"writer {n}"); } } catch(Exception) { Interlocked.Increment(ref thrown); }
        })).ToArray();
        foreach(var one in writers) one.Start();
        Thread.Sleep(50);
        racing.Dispose();
        Thread.Sleep(50);
        Volatile.Write(ref stop, true);
        foreach(var one in writers) one.Join();
        Check("ended while other threads write: nothing thrown", thrown == 0 && Notes(folder).Length == 0);

        var nowhere = Path.Combine(folder, "a file");
        File.WriteAllText(nowhere, string.Empty);
        var said = new List<string>();
        CrashNote.Start(nowhere, "1", said.Add);
        Check("a folder that can't be: loads, says so once", CrashNote.Now is { Kept: false, Closed: "" } && said.Count == 1);
        Throw(0);
        CrashNote.Stop();
        Check("... and ends", CrashNote.Now == null);

        var next = Folder(top, "next");
        using(var child = Run(next, "kill")) child.WaitForExit();
        said.Clear();
        CrashNote.Start(next, "1", said.Add);
        Check("... not in our drawing: that stays on", !CrashNote.Now!.ClosedDrawing);
        Check("started after a crash: one line in the log, one for the window", said.Count == 1 && said[0].EndsWith(Expected, StringComparison.Ordinal) && CrashNote.Now!.Closed == Expected);
        CrashNote.Stop();
        // (only closed, with us at nothing: in the log, not in the window. One of ours before it is still told)
        var idle = Whole(next);
        Array.Clear(idle, CrashNote.PhasesAt, 4 * sizeof(int));
        Check("at nothing: known", CrashNote.Read(idle) is { Busy: false, Drawing: false } && CrashNote.Read(Whole(next)) is { Busy: true });
        var leaving = (byte[])idle.Clone();
        BitConverter.GetBytes(-1).CopyTo(leaving, CrashNote.PhasesAt + 3 * sizeof(int));
        Check("being unloaded: said, nothing for the window", CrashNote.Read(leaving) is { Busy: false } left && left.Text.Contains("unloading"));
        said.Clear();
        File.WriteAllBytes(Path.Combine(next, "crash_note_1.bin"), idle);
        CrashNote.Start(next, "1", said.Add);
        Check("only closed: a line in the log, nothing in the window", said.Count == 1 && CrashNote.Now!.Closed.Length == 0);
        CrashNote.Stop();
        using(var child = Run(next, "kill")) child.WaitForExit();
        File.WriteAllBytes(Path.Combine(next, "crash_note_1.bin"), idle);
        CrashNote.Start(next, "1", said.Add);
        Check("... and one of ours beside it: that one", CrashNote.Now!.Closed == Expected);
        CrashNote.Stop();
        said.Clear();
        CrashNote.Start(next, "1", said.Add);
        CrashNote.Stop();
        CrashNote.Start(next, "1", said.Add);
        Check("loaded, unloaded, loaded: no message", said.Count == 0 && CrashNote.Now!.Closed.Length == 0);
        CrashNote.Now!.Drawing(true);
        CrashNote.Stop();
        CrashNote.Start(next, "1", said.Add);
        Check("unloaded while drawing was new: nothing found", !CrashNote.Now!.ClosedDrawing);
        CrashNote.Stop();
        // (it goes down in the first pictures; another one of the same folder later, not)
        using(var child = Run(next, "draw")) child.WaitForExit();
        using(var child = Run(next, "kill")) child.WaitForExit();
        CrashNote.Start(next, "1", said.Add);
        Check("gone down while drawing was new: found at the next start, whichever note it's in", CrashNote.Now!.ClosedDrawing);
        CrashNote.Stop();
        CrashNote.Start(next, "1", _ => { });
        Check("... and only at that one", !CrashNote.Now!.ClosedDrawing);
        CrashNote.Stop();
        using(var child = Run(next, "log")) child.WaitForExit();
        CrashNote.Start(next, "1", _ => { });
        Check("the support log of then is named", CrashNote.Now!.Closed == Expected + $" What happened before is in the support log, {LogName}.");
        CrashNote.Stop();
    }

    // ---------------------------------------------------------------- errors

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Throw(int kind) {
        try {
            throw kind switch { 0 => new NullReferenceException("Secret Name"), 1 => new ArgumentOutOfRangeException("Secret Name"), 2 => new IndexOutOfRangeException("Secret Name"), _ => new InvalidOperationException("Secret Name") };
        } catch(Exception) { }
    }

    /// <summary>A stack of its own for each depth.</summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    private static void Deep(int depth, int kind = 0) { if(depth > 0) Deep(depth - 1, kind); else Throw(kind); }

    private static void Errors(string top) {
        var folder = Folder(top, "errors");
        var path = Path.Combine(folder, "crash_trace.txt");
        var now = 0L;
        string Text() => File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        int Count(string what) => Text().Split(what).Length - 1;
        using var note = new CrashNote(folder, "1", () => now);
        AppDomain.CurrentDomain.FirstChanceException += note.OnFirstChance;
        try {
            Throw(3);
            Check("another kind of error: not written", Text().Length == 0);
            for(var i = 0; i < 100; i++) { now += 1000; Throw(0); }
            Check("the same stack 100 times: one entry", Count("#1 NullReferenceException") == 1 && Count("==== ") == 3);
            Check("... and its count at 10 and 100", Count("#1 again: at least 10 times") == 1 && Count("#1 again: at least 100 times") == 1);
            Check("where it was thrown", Text().Contains("Program.Throw(") && Text().Contains("Program.Errors("));
            now += 1000;
            Throw(1);
            Throw(2);
            Check("other kinds: an entry each", Count("#2 ArgumentOutOfRangeException") == 1 && Count("#3 IndexOutOfRangeException") == 1);
            Check("the message isn't in it", !Text().Contains("Secret"));
            now += 1000;
            for(var i = 1; i <= 10; i++) Deep(i);
            Check("ten new stacks in a second: three looked at", Count("NullReferenceException") == 4);
            now += 1000;
            Deep(11);
            Check("... the next says how many weren't", Count("(7 errors not looked at before it)") == 1);
            // (more than are remembered: the first is forgotten, and new ones still come through)
            for(var i = 0; i < 225; i++) { now += 1000; Deep(12 + i / 3, i % 3); }
            now += 1000;
            Throw(3);
            Deep(100);
            Check("past the most remembered: a new one is still written", Count($"#{3 + 3 + 1 + 225 + 1} NullReferenceException") == 1);
            Check("the file stays small", new FileInfo(path).Length < 600 * 1024);
        } finally { AppDomain.CurrentDomain.FirstChanceException -= note.OnFirstChance; }
    }
}
