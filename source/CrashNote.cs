using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;

namespace GrabbySlappy;

/// <summary>What of ours was running when the game went down, kept two ways, both always on and both only on this PC.
/// The note: a small file mapped into memory, one per game process. Writing to it is writing to memory, and Windows keeps that when the
/// process dies, however it dies. Unloaded properly, it's deleted; still there at the next start, the game closed with us in it.
/// The errors: .NET tells of every error thrown in the game's process, whoever throws it, before anything catches it. The kinds that
/// crash games go to crash_trace.txt at once, each distinct stack once.
/// Only names of features and functions in either: no characters, no messages of errors (they may hold a name or a path).
/// No game in here: tests/CrashNote.</summary>
internal sealed class CrashNote : IDisposable {
    /// <summary>The one running (none: not loaded yet, or unloaded).</summary>
    internal static CrashNote? Now;

    internal enum Phase { Tick, Bones, Ui, Unload }
    private static readonly string[] PhaseNames = { "frame update", "bone update", "windows and keys", "unloading" };

    // the file's places
    internal const uint Magic = 0x544F4E43;   // "CNOT"
    internal const int Layout = 1;
    internal const int MagicAt = 0, LayoutAt = 4, CleanAt = 8, SoundAt = 12, BeatAt = 16, VersionAt = 24, PhasesAt = 48, SectionAt = 64, ObjectAt = 68, ObjectTimeAt = 72, DrawingAt = 80, LogAt = 84, NamesAt = 128;
    private const int VersionSize = 24, LogSize = 44, NameSize = 48;
    internal const int MostNames = 280;       // (steps, sections and object work together; past it: written without a name)
    internal const int Size = NamesAt + MostNames * NameSize;
    private const int NoStep = -1;            // (in a phase, no step named)
    private const string Files = "crash_note_";
    private const double ObjectMatters = 10;  // (seconds: object work longer ago than this isn't told)

    private readonly FileStream? file;
    private readonly MemoryMappedFile? map;
    private readonly MemoryMappedViewAccessor? view;
    private readonly ConcurrentDictionary<string, int> names = new(StringComparer.Ordinal);
    private int named;

    /// <summary>What the note of a game that closed with us in it says, for the window. Empty: none.</summary>
    internal string Closed = string.Empty;
    /// <summary>That game closed in our drawing in its picture, or soon after that began.</summary>
    internal bool ClosedDrawing;

    internal static void Start(string folder, string version, Action<string> say, string log = "") {
        var past = Past(folder);
        foreach(var one in past) say($"[crash note] {one.At:yyyy-MM-dd HH:mm:ss}, version {one.Version}: {one.Text}");
        Now = new CrashNote(folder, version);
        Now.LogIs(log);
        // (the window only tells of one with us at something: the game can also just be closed, and be gone before we're unloaded)
        Now.Closed = past.FindLast(one => one.Busy)?.Text ?? string.Empty;
        Now.ClosedDrawing = past.Exists(one => one.Drawing);
        if(!Now.Kept) say("[crash note] can't be kept this time: a crash won't say what was running");
        AppDomain.CurrentDomain.FirstChanceException += Now.OnFirstChance;
    }

    internal static void Stop() {
        var note = Now;
        Now = null;
        if(note == null) return;
        AppDomain.CurrentDomain.FirstChanceException -= note.OnFirstChance;
        note.Dispose();
    }

    /// <summary>The file can't be made: goes on without it.</summary>
    internal CrashNote(string folder, string version, Func<long>? clock = null) {
        this.clock = clock ?? (() => Environment.TickCount64);
        tracePath = Path.Combine(folder, "crash_trace.txt");
        try {
            // (shared with nobody: while this process lives nobody else can open it. That's how a start tells whose are left over)
            file = new FileStream(Path.Combine(folder, $"{Files}{Environment.ProcessId}.bin"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            file.Write(new byte[Size]);
            file.Flush();
            map = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, true);
            view = map.CreateViewAccessor(0, Size, MemoryMappedFileAccess.ReadWrite);
            WriteText(VersionAt, VersionSize, version);
            Beat();
            view.Write(LayoutAt, Layout);
            view.Write(MagicAt, Magic);   // (last: without it it's no note)
        } catch(Exception) {
            view?.Dispose();
            map?.Dispose();
            file?.Dispose();
            view = null;
        }
    }

    internal bool Kept => view != null;

    // ---------------------------------------------------------------- written while running (any thread, nothing thrown)

    /// <summary>In a phase till it's disposed. Each has a place of its own: they may be on different threads.</summary>
    internal readonly struct Span : IDisposable {
        private readonly CrashNote note;
        private readonly Phase phase;
        internal Span(CrashNote note, Phase phase) => (this.note, this.phase) = (note, phase);
        public void Dispose() => note.Write(PhasesAt + (int)phase * 4, 0);
    }

    internal Span During(Phase phase) {
        Beat();
        Write(PhasesAt + (int)phase * 4, NoStep);
        return new(this, phase);
    }

    /// <summary>What that phase is at now. The same few names every frame, never a character's.</summary>
    internal void Step(Phase phase, string name) => Write(PhasesAt + (int)phase * 4, NumberOf(name) is > 0 and var number ? number : NoStep);

    /// <summary>What our drawing on the render thread is at now (null: out of it).</summary>
    internal void Section(string? name) => Write(SectionAt, name == null ? 0 : NumberOf(name));

    /// <summary>Our drawing there is new, not proven yet (OverlayGate.Proving).</summary>
    internal void Drawing(bool unproven) => Write(DrawingAt, unproven ? 1 : 0);

    /// <summary>The game's sound thread can call us even between frames. (These four bytes were zero in older notes.)</summary>
    internal void GameSound(bool there) => Write(SoundAt, there ? 1 : 0);

    /// <summary>An object of ours about to be made or taken away.</summary>
    internal void Object(string what) {
        Write(ObjectAt, NumberOf(what));
        Write(ObjectTimeAt, DateTime.UtcNow.Ticks);
    }

    /// <summary>The support log of what happens now (SupportLog.cs): its file's name.</summary>
    internal void LogIs(string file) { try { WriteText(LogAt, LogSize, file); } catch(ObjectDisposedException) { } }

    private void Beat() => Write(BeatAt, DateTime.UtcNow.Ticks);

    // (unloaded while another thread's still in it: the accessor says so instead of writing where nothing is any more)
    private void Write(int at, int value) { try { view?.Write(at, value); } catch(ObjectDisposedException) { } }
    private void Write(int at, long value) { try { view?.Write(at, value); } catch(ObjectDisposedException) { } }

    /// <summary>A name's number in the file, written there the first time. 0: no room for it.</summary>
    private int NumberOf(string name) {
        if(names.TryGetValue(name, out var number)) return number;
        lock(names) {
            if(names.TryGetValue(name, out number)) return number;
            if(named >= MostNames) return 0;
            number = ++named;
            try { WriteText(NamesAt + (number - 1) * NameSize, NameSize, name); } catch(ObjectDisposedException) { }
            names[name] = number;
            return number;
        }
    }

    private void WriteText(int at, int size, string text) {
        var bytes = new byte[size];
        Encoding.UTF8.GetEncoder().Convert(text, bytes.AsSpan(0, size - 1), true, out _, out _, out _);   // (what fits, whole letters)
        view?.WriteArray(at, bytes, 0, size);
    }

    public void Dispose() {
        if(view == null) return;
        Write(CleanAt, 1);
        view.Dispose();
        map!.Dispose();
        var path = file!.Name;
        file.Dispose();
        try { File.Delete(path); } catch(Exception) { }   // (then it says it ended properly)
    }

    // ---------------------------------------------------------------- read at the next start

    /// <summary>Busy: we were in one of our parts just then (but being unloaded), or drawing, or had only begun to.</summary>
    internal sealed record Left(DateTime At, string Version, string Text, bool Drawing, bool Busy);

    /// <summary>The notes of games that closed with us in them, the oldest first. Each is told once: read, it's deleted.</summary>
    internal static List<Left> Past(string folder) {
        var past = new List<Left>();
        string[] paths;
        try { paths = Directory.GetFiles(folder, Files + "*.bin"); } catch(Exception) { return past; }
        foreach(var path in paths)
            try {
                // (fails while the game it's of still runs, or another start is just reading it)
                using var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 4096, FileOptions.DeleteOnClose);
                if(read.Length != Size) continue;
                var bytes = new byte[Size];
                read.ReadExactly(bytes);
                if(Read(bytes) is { } left) past.Add(left);
            } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        past.Sort((a, b) => a.At.CompareTo(b.At));
        return past;
    }

    /// <summary>What a note says. Null: it ended properly, or it's no whole note.</summary>
    internal static Left? Read(byte[] bytes) {
        if(bytes.Length != Size || BitConverter.ToUInt32(bytes, MagicAt) != Magic || BitConverter.ToInt32(bytes, LayoutAt) != Layout || BitConverter.ToInt32(bytes, CleanAt) != 0) return null;
        var beat = BitConverter.ToInt64(bytes, BeatAt);
        if(beat <= 0 || beat > DateTime.MaxValue.Ticks) return null;
        var running = new List<string>();
        var busy = false;   // (being unloaded isn't: that's the game on its way out)
        for(var i = 0; i < PhaseNames.Length; i++) {
            var step = BitConverter.ToInt32(bytes, PhasesAt + i * 4);
            if(step == 0) continue;
            if(step != NoStep && !IsName(step)) return null;
            busy |= i != (int)Phase.Unload;
            running.Add(step == NoStep ? PhaseNames[i] : $"{PhaseNames[i]} / {NameAt(step)}");
        }
        var section = BitConverter.ToInt32(bytes, SectionAt);
        var work = BitConverter.ToInt32(bytes, ObjectAt);
        var drawing = BitConverter.ToInt32(bytes, DrawingAt);
        var sound = BitConverter.ToInt32(bytes, SoundAt);
        if(sound is not (0 or 1) || drawing is not (0 or 1) || section != 0 && !IsName(section) || work != 0 && !IsName(work)) return null;
        if(section != 0) running.Add($"drawing in the game's picture / {NameAt(section)}");
        // (not "nothing of ours was running": the smaller hooks, tasks and the drawing on the render thread have no phase)
        var text = running.Count > 0 ? $"The game closed while Slappy was in: {string.Join(" and ", running)}."
            : "The game closed without Slappy being unloaded. It was in none of its noted parts just then (frame update, bone update, windows).";
        if(drawing != 0) text += " It had only just begun to draw in the game's picture.";
        if(sound != 0) text += " The game's sound could still go through Slappy.";
        if(work != 0) {
            var before = Math.Max(0, TimeSpan.FromTicks(beat - BitConverter.ToInt64(bytes, ObjectTimeAt)).TotalSeconds);
            if(before <= ObjectMatters) text += FormattableString.Invariant($" Just before ({before:0.0} s): {NameAt(work)}.");
        }
        if(Text(LogAt, LogSize) is { Length: > 0 } log) text += $" What happened before is in the support log, {log}.";
        return new(new DateTime(beat, DateTimeKind.Utc).ToLocalTime(), Text(VersionAt, VersionSize), text, drawing != 0 || section != 0, busy || drawing != 0 || section != 0);

        bool IsName(int number) => number is > 0 and <= MostNames && bytes[NamesAt + (number - 1) * NameSize] != 0;
        string NameAt(int number) => Text(NamesAt + (number - 1) * NameSize, NameSize);
        string Text(int at, int size) {
            var end = Array.IndexOf(bytes, (byte)0, at, size);
            return Encoding.UTF8.GetString(bytes, at, (end < 0 ? at + size : end) - at);
        }
    }

    // ---------------------------------------------------------------- the errors

    private const int StacksASecond = 3;      // (a stack is dear, and every plugin's errors come by here)
    private const int MostStacks = 200;       // (remembered: past it the oldest is forgotten, and would be written anew)
    private const int LongestStack = 8192;    // (letters)
    private const long LargestTrace = 512 * 1024;
    private sealed class Seen { internal int Number, Times; }
    private readonly Dictionary<string, Seen> seen = new(StringComparer.Ordinal);
    private readonly Queue<string> seenOrder = new();
    private readonly Func<long> clock;        // (ms)
    private readonly string tracePath;
    private long secondFrom = long.MinValue;
    private int thisSecond, stacks, passedOver;
    [ThreadStatic] private static bool inFirstChance;

    internal void OnFirstChance(object? sender, FirstChanceExceptionEventArgs e) {
        if(inFirstChance) return;
        if(e.Exception is not (IndexOutOfRangeException or ArgumentOutOfRangeException or NullReferenceException or AccessViolationException)) return;
        inFirstChance = true;
        try {
            lock(seen) {
                var now = clock();
                if(secondFrom == long.MinValue || now - secondFrom >= 1000) (secondFrom, thisSecond) = (now, 0);
                if(thisSecond >= StacksASecond) { passedOver++; return; }
                thisSecond++;
            }
            var stack = new StackTrace(1, false).ToString();
            if(stack.Length > LongestStack) stack = stack[..LongestStack] + Environment.NewLine;
            var kind = e.Exception.GetType().Name;
            var key = kind + stack;
            lock(seen) {
                var at = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
                if(seen.TryGetValue(key, out var known)) {
                    // (the tenth time, the hundredth...: how often, without a line each time)
                    if(IsPowerOfTen(++known.Times)) Trace($"==== {at}  #{known.Number} again: at least {known.Times} times{Environment.NewLine}");
                    return;
                }
                if(seen.Count >= MostStacks) seen.Remove(seenOrder.Dequeue());
                seen[key] = new() { Number = ++stacks, Times = 1 };
                seenOrder.Enqueue(key);
                Trace($"==== {at}  #{stacks} {kind}{(passedOver > 0 ? $"  ({passedOver} errors not looked at before it)" : string.Empty)}{Environment.NewLine}{stack}{Environment.NewLine}");
                passedOver = 0;
            }
        } catch(Exception) {
        } finally { inFirstChance = false; }
    }

    private static bool IsPowerOfTen(int times) {
        while(times >= 10 && times % 10 == 0) times /= 10;
        return times == 1;
    }

    // (written at once, so it's there after a crash; kept small: started over)
    private void Trace(string text) {
        if(File.Exists(tracePath) && new FileInfo(tracePath).Length > LargestTrace) File.Delete(tracePath);
        using var to = new FileStream(tracePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);   // (two games, one file)
        to.Write(Encoding.UTF8.GetBytes(text));
    }
}
