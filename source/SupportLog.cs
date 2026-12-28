using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace GrabbySlappy;

/// <summary>What happened in the last sessions, always kept, for a bug report: a file for each time the plugin is loaded or a character logs
/// in, the newest three. Players send it, so it holds nothing that says who anybody is: it's only given texts that are fit for that
/// (LogLine.cs), people under other names, and of an error its kind and where it came from, never what it says.
/// Lines are taken on any thread and written by one of its own, a second later at most: that much is missing after a crash.
/// No game in here: tests/SupportLog.</summary>
internal sealed class SupportLog : IDisposable {
    /// <summary>The one running (none: not loaded yet, or unloaded).</summary>
    internal static SupportLog? Now;

    internal enum Kind { Detail, Event, Act, Warning, Error }
    private static readonly string[] KindNames = { "detail ", "event  ", "did    ", "WARNING", "ERROR  " };

    private const int Keep = 3;
    private const int WriteWithin = 1000;         // (ms)
    private const int EachOften = 10;             // (lines from one place in the source written as they come; after that one in EachEvery)
    private const long EachEvery = 10_000;        // (ms)
    private const int MostASecond = 200;          // (past it: counted, not written)
    private const long Full = 4L << 20, Stop = 5L << 20;   // (bytes a session: past the first only warnings and errors, past the second nothing)
    private const long ZipPast = 8L << 20;
    private const int MostPeople = 2000, MostErrors = 5, MostFrames = 40;
    private const string Exports = "SlappyGrabby-log-";
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly record struct Waiting(DateTime At, Kind Kind, string? Area, string Text, Exception? Ex, string? NewFile);
    private sealed class Place { internal int Times, Missed; internal long Last; }

    private readonly string folder;
    private readonly Func<long> clock;   // (ms)
    private readonly Thread writer;

    // (all under it)
    private readonly object gate = new();
    private List<Waiting> waiting = new();
    private readonly Dictionary<int, Place> places = new();
    private readonly Dictionary<(string Kind, object Who), string> people = new();
    private readonly Dictionary<string, int> peopleOf = new();
    private (string Header, Action<string?, Exception?> Done)? export;
    private DateTime nextFileTime;
    private long second;
    private int thisSecond, dropped, marks;
    private bool urgent, stopping;
    private volatile bool full;

    // (the writer's)
    private FileStream? file;
    private long written;

    /// <summary>The name of this session's file.</summary>
    internal string File { get; private set; } = string.Empty;
    /// <summary>The character has logged out: the next one's session is a new one.</summary>
    internal bool LoggedOut;

    internal SupportLog(string folder, string header, Func<long>? clock = null) {
        this.folder = folder;
        this.clock = clock ?? (() => Environment.TickCount64);
        NewSession(header);
        writer = new Thread(Write) { IsBackground = true, Name = "Slappy support log" };
        writer.Start();
    }

    /// <summary>A file of its own from here on, and everybody numbered anew. Returns its name.</summary>
    internal string NewSession(string header, DateTime? started = null) {
        lock(gate) {
            // Names sort by second. The last file may still be queued, or already there after a reload.
            var now = started ?? DateTime.Now;
            if(now > nextFileTime) nextFileTime = now;
            string name;
            do {
                name = FormattableString.Invariant($"session-{nextFileTime:yyyy-MM-dd_HH-mm-ss}_{Environment.ProcessId}.log");
                nextFileTime = nextFileTime.AddSeconds(1);
            } while(System.IO.File.Exists(Path.Combine(folder, name)));
            LoggedOut = false;
            full = false;
            places.Clear();
            people.Clear();
            peopleOf.Clear();
            (marks, dropped) = (0, 0);
            Put(new(now, Kind.Event, null, header, null, name), true);
            return File = name;
        }
    }

    // ---------------------------------------------------------------- who

    /// <summary>What somebody's called in here: "pair 1", the same as long as the session lasts.</summary>
    internal string Named(string kind, object who) {
        lock(gate) {
            if(people.TryGetValue((kind, who), out var known)) return known;
            if(people.Count >= MostPeople) return $"another {kind}";
            peopleOf[kind] = peopleOf.GetValueOrDefault(kind) + 1;
            return people[(kind, who)] = $"{kind} {peopleOf[kind]}";
        }
    }

    // ---------------------------------------------------------------- a line (any thread)

    /// <param name="text">Fit to be sent.</param>
    /// <param name="place">Which place in the source it's from: one that says something every frame doesn't fill the file.</param>
    internal void Line(Kind kind, string? area, string text, int place, Exception? ex = null) {
        if(full && kind < Kind.Warning) return;
        lock(gate) {
            var now = clock();
            if(kind != Kind.Act) {
                if(ex != null) place = HashCode.Combine(place, ex.GetType());
                if(!places.TryGetValue(place, out var from)) places[place] = from = new();
                if(from.Times >= EachOften && now - from.Last < EachEvery) { from.Missed++; return; }
                from.Times++;
                from.Last = now;
                if(from.Missed > 0) text += $" ({from.Missed} more like it before this)";
                from.Missed = 0;
            }
            if(now / 1000 != second) {
                if(dropped > 0) Put(new(DateTime.Now, Kind.Event, "log", $"{dropped} lines left out: too many in a second", null, null), false);
                (second, thisSecond, dropped) = (now / 1000, 0, 0);
            }
            if(++thisSecond > MostASecond) { dropped++; return; }
            Put(new(DateTime.Now, kind, area, text, ex, null), kind == Kind.Error);
        }
    }

    /// <summary>A line to find a moment by. Returns its number.</summary>
    internal int Mark() {
        lock(gate) {
            Put(new(DateTime.Now, Kind.Act, "mark", $"======== mark {++marks} ========", null, null), true);
            return marks;
        }
    }

    private void Put(Waiting line, bool atOnce) {
        waiting.Add(line);
        urgent |= atOnce;
        if(atOnce || waiting.Count == 1) Monitor.Pulse(gate);
    }

    // ---------------------------------------------------------------- the file (the writer's thread)

    private void Write() {
        while(true) {
            List<Waiting> lines;
            (string Header, Action<string?, Exception?> Done)? asked;
            bool last;
            lock(gate) {
                while(!stopping && export == null && waiting.Count == 0) Monitor.Wait(gate);
                var until = Environment.TickCount64 + WriteWithin;
                while(!stopping && export == null && !urgent && until - Environment.TickCount64 is > 0 and var left) Monitor.Wait(gate, (int)left);
                (lines, waiting, urgent) = (waiting, new(), false);
                (asked, export) = (export, null);
                last = stopping;
            }
            // (nothing thrown out of here: a thread's end takes the game with it. A disk that's full: these are gone, the next tried again)
            try { Write(lines); } catch(Exception) { }
            if(asked is { } export1) {
                string? path = null;
                Exception? failed = null;
                try { path = Export(export1.Header); } catch(Exception ex) { failed = ex; }
                try { export1.Done(path, failed); } catch(Exception) { }
            }
            if(last) break;
        }
        Close();
    }

    private void Write(List<Waiting> lines) {
        var text = new StringBuilder();
        foreach(var line in lines) {
            if(line.NewFile != null) {
                Append(text);
                Open(line.NewFile);
                text.Append(line.Text).Append('\n');
                continue;
            }
            text.Append(line.At.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append(' ').Append(KindNames[(int)line.Kind]).Append(' ');
            if(line.Area != null) text.Append('[').Append(line.Area).Append("] ");
            text.Append(line.Text.Replace("\n", "\n    ")).Append('\n');
            if(line.Ex != null) Tell(text, line.Ex);
        }
        Append(text);
    }

    private void Append(StringBuilder text) {
        if(file == null || text.Length == 0 || written > Stop) { text.Clear(); return; }
        var before = written;
        var bytes = Utf8.GetBytes(text.ToString());
        text.Clear();
        file.Write(bytes);
        written += bytes.Length;
        if(before <= Full && written > Full) {
            // The next session may already be taking lines while we finish this file.
            lock(gate) if(File == Path.GetFileName(file.Name)) full = true;
            file.Write("(this session's file is full: only warnings and errors from here)\n"u8);
        }
        if(written > Stop) file.Write("(nothing more from here)\n"u8);
        file.Flush();   // (Windows has it: there after a crash)
    }

    private void Open(string name) {
        Close();
        Directory.CreateDirectory(folder);
        // (not to be deleted while it's open: by another game on this PC)
        file = new FileStream(Path.Combine(folder, name), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        written = 0;
        foreach(var old in Sessions().SkipLast(Keep)) try { System.IO.File.Delete(old); } catch(Exception) { }
    }

    private void Close() {
        try { file?.Dispose(); } catch(Exception) { }
        file = null;
    }

    /// <summary>The oldest first: their names begin with the time.</summary>
    private string[] Sessions() => Directory.GetFiles(folder, "session-*.log").Order(StringComparer.Ordinal).ToArray();

    /// <summary>An error's kind and where it came from. Not what it says, nor the folders of the source.</summary>
    internal static void Tell(StringBuilder to, Exception ex) {
        var next = ex;
        for(var i = 0; next != null && i < MostErrors; i++, next = next.InnerException) {
            to.Append("    ").Append(i == 0 ? string.Empty : "because of ").Append(next.GetType()).Append('\n');
            foreach(var frame in new StackTrace(next, true).GetFrames().Take(MostFrames)) {
                var method = frame.GetMethod();
                to.Append("      at ").Append(method?.DeclaringType).Append('.').Append(method?.Name ?? "?");
                if(frame.GetFileLineNumber() is > 0 and var line) to.Append(", line ").Append(line);
                to.Append('\n');
            }
        }
    }

    // ---------------------------------------------------------------- one file to send

    /// <summary>The kept sessions in one file, the oldest first. <paramref name="done"/> is told where it is, or what went wrong, on the
    /// writer's thread.</summary>
    /// <param name="header">Fit to be sent.</param>
    internal void Save(string header, Action<string?, Exception?> done) {
        lock(gate) {
            if(stopping || export != null) return;   // (asked twice: once is enough)
            export = (header, done);
            Monitor.Pulse(gate);
        }
    }

    private string Export(string header) {
        var text = new StringBuilder(header).Append("\n\nPeople have no names in here: \"pair 1\" is the same one as long as a session lasts, and may be another in the next.\n");
        foreach(var path in Sessions().TakeLast(Keep)) {
            text.Append("\n===== ").Append(Path.GetFileName(path)).Append(" =====\n");
            try {
                using var read = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Utf8);
                text.Append(read.ReadToEnd());
            } catch(IOException ex) { text.Append("(couldn't be read: ").Append(ex.GetType().Name).Append(")\n"); }
        }
        foreach(var old in Directory.GetFiles(folder, Exports + "*")) try { System.IO.File.Delete(old); } catch(Exception) { }
        var name = Exports + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        var bytes = Utf8.GetBytes(text.ToString());
        var plain = Path.Combine(folder, name + ".txt");
        if(bytes.Length <= ZipPast) { System.IO.File.WriteAllBytes(plain, bytes); return plain; }
        var zipped = Path.Combine(folder, name + ".zip");
        using(var zip = ZipFile.Open(zipped, ZipArchiveMode.Create))
        using(var entry = zip.CreateEntry(name + ".txt").Open()) entry.Write(bytes);
        return zipped;
    }

    /// <summary>What's still waiting is written first.</summary>
    public void Dispose() {
        lock(gate) {
            stopping = true;
            Monitor.Pulse(gate);
        }
        writer.Join(TimeSpan.FromSeconds(5));
    }
}

internal static partial class SupportSessions {
    /// <summary>From here on it's kept.</summary>
    internal static void Start(string folder, string versions, GatedLog log) {
        SupportLog.Now = new(Path.Combine(folder, "support_log"), versions);
        ActionWatch.Now = new((area, line) => log.Act(area, $"{new OurText(line)}"));
    }

    internal static void Stop() {
        ActionWatch.Now = null;
        var log = SupportLog.Now;
        SupportLog.Now = null;
        log?.Dispose();
    }

    /// <summary>What an export says first. Only what's listed here goes in: no names, codes, paths, or anything typed.</summary>
    /// <param name="summary">The settings' own, as "Copy summary" copies it.</param>
    internal static string Header(string summary, string versions, string plugins, int pairs, int nearby, List<string> changed) =>
        $"{summary}\n{versions}\n{plugins}\nPairs: {pairs}, near you: {nearby}\n\n" +
        $"Settings that aren't the defaults (sync key, codes, pairs, folders and anything typed are never in here):\n{(changed.Count == 0 ? "none" : string.Join("\n", changed))}";
}
