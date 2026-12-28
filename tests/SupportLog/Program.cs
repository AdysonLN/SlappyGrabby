using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using Gate = GrabbySlappy.CommandTable.Gate;
using Verb = GrabbySlappy.CommandTable.Verb;

namespace GrabbySlappy.Tests;

// Without arguments: the checks. With "child <folder>": a game that writes a few lines and is killed.
internal static class Program {
    private static int failed;

    private static int Main(string[] args) {
        if(args is ["child", var folder]) return Child(folder);
        var top = Path.Combine(Path.GetTempPath(), $"SupportLog.Tests.{Environment.ProcessId}");
        Directory.CreateDirectory(top);
        try {
            Private(top);
            Lines();
            SettingsTold();
            Commands();
            Sources();
            Sessions(top);
            Crash(top);
            TooMuch(top);
            Watch();
            Cost(top);
        } finally {
            SupportLog.Now?.Dispose();
            try { Directory.Delete(top, true); } catch(IOException) { }
        }
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool good, object? saw = null) {
        if(!good) failed++;
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(good || saw == null ? "" : $": {saw}")}");
    }

    private static string Folder(string top, string name) => Path.Combine(top, name);
    private static string Source(string file = "", [CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "source", file);
    private static string[] Logs(string folder) => Directory.GetFiles(folder, "session-*.log").Order(StringComparer.Ordinal).ToArray();

    private static string ReadShared(string path) {
        using var read = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return read.ReadToEnd();
    }

    private static string Export(SupportLog log, string header = "header", Action? onWriter = null) {
        using var done = new ManualResetEventSlim();
        string? path = null;
        log.Save(header, (at, _) => { path = at; onWriter?.Invoke(); done.Set(); });
        return done.Wait(10_000) && path != null ? File.ReadAllText(path) : throw new InvalidOperationException("no export");
    }

    // ---------------------------------------------------------------- nobody's name

    private const string Name = "Testa Probenfrau", World = "Zodiark", Code = "K7Q2M9XW4T", Key = "sk_0f3b9a77c1", User = "windowsnutzer", Character = "18014449510112233", Typed = "meet me at the house", Mod = "Testas private mod";
    private const uint HomeWorld = 4021593u;
    private static readonly string File_ = $@"C:\Users\{User}\AppData\Roaming\pluginConfigs\GrabbySlappy\{Character}.json";
    private static readonly string[] Secrets = [Name, "Testa", "Probenfrau", World, Code, Key, User, Character, Typed, Mod, HomeWorld.ToString(), HomeWorld.ToString("X"), @"C:\"];

    private static Exception Thrown() {
        try { ThrowDeep(); throw new InvalidOperationException(); } catch(Exception ex) { return ex; }
    }
    private static void ThrowDeep() {
        try { throw new FileNotFoundException($"Could not find file '{File_}' of {Name}.", File_); }
        catch(Exception ex) { throw new InvalidDataException($"{Name}@{World} sent {Code}", ex); }
    }

    private enum Choice { Ask, Allow }

    private static void Private(string top) {
        var folder = Folder(top, "private");
        SupportLog.Now = new(folder, "version 1");
        var his = new HisLog();
        var log = new GatedLog(() => his);
        var ex = Thrown();
        string name = Name, code = Code, line = $"{Name} said something", builtBefore = $"[sync] {Code}";
        var place = new { Name, World };
        ulong id = ulong.Parse(Character);
        long signed = (long)id;
        var names = new List<string> { Name, Code };
        foreach(var on in new[] { false, true }) {
            Logging.LoggingOn = on;
            // every way there is, with what's put into lines today
            log.Warning($"[hands] {name}: denied");
            log.Warning($"[sync] {code} at {World} says {Typed}");
            log.Warning(line);
            log.Warning(builtBefore);
            log.Warning("[sync] " + code);
            log.Warning(ex, line);
            log.Warning(ex, $"[sync] {name}: {ex.Message}");
            log.Warning($"[sync] {File_} is damaged: {ex}");
            log.Warning($"[sync] {ex.ToString()}");
            log.Error(line);
            log.Error($"{place} {names} {string.Join(", ", names)}");
            log.Error(ex, $"Slappy: {name}");
            log.Error(ex, line);
            log.Error(ex, "[phone] the photo");
            log.Event("sync", $"connected as {code}, {id}, {signed}, {HomeWorld}, {HomeWorld:X}, {id:X}");
            log.Event("sync", line);
            log.Act("command", $"/slappy leash {Typed}");
            log.Act("command", $"/slappy {new OurText(CommandWords.Known($"devkey {Key}"))}");
            log.Act("command", $"/slappy {new OurText(CommandWords.Known($"{Name} {Typed}"))}");
            log.Trace("mods", $"{Mod,-40}|{Mod.AsMemory()}|{(on ? name : "nobody")}|{$"nested {name}"}");
            log.Trace("sync", line);
            log.Information($"{name}");
            log.Information(line);
            log.Debug($"{name[0]}{name} {code,20}");
            log.Debug(line);
            log.Event("pairs", $"{new Someone(Name, SupportLog.Now.Named("pair", Code))} and {new Someone("A Npc", SupportLog.Now.Named("NPC", 5ul))} and {new Someone(Name, SupportLog.Now.Named("pair", Code))}");
            log.Error($"{new Instead(line, "[settings] couldn't be saved")}");
            log.Error(new AggregateException(line, ex, ex), $"both");
        }
        Logging.LoggingOn = false;
        // (settings: what's typed or saved in them, under names that aren't on the list, and one that is but isn't a number any more)
        var mine = new OddSettings { SyncKey = Key, DevKey = Key, SyncServer = $"wss://{World}", Strength = Typed, MaxDistance = 7 };
        var header = $"summary\n{string.Join("\n", SupportSettings.Changed(mine, new OddSettings()))}";
        var text = Export(SupportLog.Now, header);
        var files = string.Join("\n", Logs(folder).Select(ReadShared));
        foreach(var secret in Secrets)
            Check($"never in the files or the export: {secret}", !text.Contains(secret, StringComparison.OrdinalIgnoreCase) && !files.Contains(secret, StringComparison.OrdinalIgnoreCase),
                text.Split('\n').FirstOrDefault(l => l.Contains(secret, StringComparison.OrdinalIgnoreCase)));
        Check("... though Dalamud's log has them, as before", his.Lines.Contains($"[hands] {Name}: denied") && his.Lines.Contains(line) && his.Lines.Contains($"[sync] {File_} is damaged: {ex.Message}"));
        Check("a pair is the same one each time", text.Contains("pair 1 and NPC 1 and pair 1"));
        Check("a command: its first word only", text.Contains("[command] /slappy devkey") && text.Contains("/slappy (something else)"));
        Check("an error: its kind, the one behind it, and where", text.Contains("System.IO.InvalidDataException") && text.Contains("because of System.IO.FileNotFoundException") && text.Contains("Program.ThrowDeep"));
        Check("a plain text goes in as it is", text.Contains("[phone] the photo"));
        Check("a setting that differs is told", text.Contains("MaxDistance = 7 (default 0)"), header);
        SupportLog.Now.Dispose();
        SupportLog.Now = null;
    }

    private sealed class OddSettings {
        public string SyncKey = "", DevKey = "", SyncServer = "", Strength = "";
        public float MaxDistance;
    }

    /// <summary>What a line looks like in both.</summary>
    private static void Lines() {
        static void Line(string what, LogLine<Always> line, string whole, string fit) =>
            Check($"a line: {what}", line.Whole == whole && line.ForSupport == fit, $"{line.Whole} | {line.ForSupport}");
        var left = true;
        Exception? none = null;
        Line("numbers, invariant", $"{1.25f:0.0}|{3,4}|{-7,-4}|{true}|{Choice.Allow}|{12L}|{(nint)255:X}|{new Vector2(1, 2):0.0}", "1.3|   3|-7  |True|Allow|12|FF|<1.0, 2.0>", "1.3|   3|-7  |True|Allow|12|FF|<1.0, 2.0>");
        Line("one of the texts in it", $"{(left ? "left" : "right")} hand", "left hand", "left hand");
        Line("a text from elsewhere", $"{Name} hand", $"{Name} hand", $"{LogLine<Always>.Hidden} hand");
        Line("nobody and nothing", $"a{none}b{string.Empty}c{(string?)null}d", "abcd", "abcd");
        static int ShapeOf(LogLine<Always> line) => line.Shape;
        static int Shape(string who) => ShapeOf($"{who} is here");
        Check("a line's shape: the place, not what's in it", Shape("a") == Shape("b") && Shape("a") != ShapeOf($"{1} is there"));
        Logging.LoggingOn = false;
        var asked = 0;
        int Ask() => ++asked;
        new GatedLog(() => new HisLog()).Trace("x", $"{Ask()}");
        Check("with logging off, what's in a Trace isn't even asked for", asked == 0);
        LogLine<WhenLogging> early = $"{asked}";
        Logging.LoggingOn = true;
        var his = new HisLog();
        var late = new GatedLog(() => his);
        late.Trace("x", early);
        late.Information(early);
        late.Debug(early);
        Check("logging turned on by another thread in between: left out, nothing thrown", his.Lines.Count == 0);
        Logging.LoggingOn = false;
    }

    // ---------------------------------------------------------------- the lists against the source

    private static void SettingsTold() {
        var source = Regex.Replace(File.ReadAllText(Source("Settings.cs")), @"//[^\n]*", "");
        var enums = string.Join("|", Regex.Matches(source, @"\benum (\w+)").Select(m => m.Groups[1].Value));
        // (each statement that declares switches, numbers or choices, and the names in it)
        var plain = Regex.Matches(source, $@"public (?:bool|int|float|{enums})\?? (?<what>\w+\b[^;{{(]*(?:\([^)]*\)[^;{{(]*)*);").SelectMany(m => Regex.Matches(m.Groups["what"].Value, @"(?:^|, )(\w+)(?![\w(])")).Select(m => m.Groups[1].Value).ToHashSet();
        var other = SupportSettings.May.Where(n => !plain.Contains(n)).ToArray();
        Check($"the {SupportSettings.May.Length} settings that may be told: all there, all switches, numbers or choices", other.Length == 0, string.Join(" ", other));
        Check("... each once", SupportSettings.May.Distinct().Count() == SupportSettings.May.Length);
        var personal = SupportSettings.May.Where(n => Regex.IsMatch(n, "^(Sync|Dev)Key|Code|Owner|Uid|Ident|Url|Server(?!Info)|Folder|File|^SyncPairs|Prefs|^Stat(?!sOn|usNote)")).ToArray();
        Check("... none about who you are", personal.Length == 0, string.Join(" ", personal));
    }

    private static void Commands() {
        var words = CommandTable.FirstWords().Distinct().ToArray();
        Check("only the command's own first word, even with a name or key after it",
            words.Length == 82 && words.All(w => Regex.IsMatch(w, "^[a-z]+$") && CommandWords.Known($"  {w.ToUpperInvariant()} {Name} {Key}") == w));
        Check("a prefix, a bare spot and an unknown word stay out",
            new[] { "milk" + Key, "throw" + Name, "devkey\t" + Key, "mouth", "bottom", Name }.All(arg => CommandWords.Known(arg) == "(something else)")
            && CommandWords.Known("  ") == "(the window)");

        var wrong = new List<string>();
        void Goes(string text, Verb? wanted, string rest = "", Gate gate = Gate.Anyone) {
            // DPS gets a try even for commands it doesn't know.
            foreach(var row in CommandTable.Matches(text)) {
                if(row.Call == Verb.Dps && wanted != Verb.Dps) continue;
                if(row.Call != wanted || row.Argument != rest || row.Who != gate) wrong.Add($"{text} -> {row}");
                return;
            }
            if(wanted != null) wrong.Add($"{text} -> nothing");
        }
        foreach(var call in Enum.GetValues<Verb>()) {
            var text = CommandTable.Text(call)["/slappy ".Length..];
            var gate = call switch {
                Verb.Tuning or Verb.PoseRecord or Verb.Step => Gate.Tuning,
                Verb.Loose or Verb.CumActors or Verb.Dev or Verb.EmoteRecord or Verb.Timeline or Verb.Capture or Verb.Skeletons
                    or Verb.FaceRecord or Verb.FaceCapture or Verb.HandDemo or Verb.Count or Verb.PropTest => Gate.Dev,
                _ => Gate.Anyone,
            };
            if(call == Verb.Dps) { Goes(text, call, text); continue; }
            var required = call is Verb.Key or Verb.StatusName or Verb.Face or Verb.Sign or Verb.Emote or Verb.Toys;
            var prefix = call is Verb.Gape or Verb.Penis or Verb.Squirt or Verb.Milk or Verb.Flood or Verb.PropTest or Verb.Throw;
            var optional = call is Verb.Caffeine or Verb.Loose or Verb.Perf or Verb.PoseRecord or Verb.Step or Verb.Remote or Verb.Fight or Verb.Leash;
            if(!required) Goes($"  {text.ToUpperInvariant()}  ", call, gate: gate);
            if(required || optional || prefix) Goes(text + "  Value ", call, prefix ? "  Value" : "Value", gate);
            else if(call is not (Verb.FaceRecord or Verb.FaceCapture or Verb.EmoteRecord or Verb.Status)) Goes(text + " Value", null);
        }
        Goes("face record now", Verb.Face, "record now");
        Goes("face  capture", Verb.Face, "capture");
        Goes("emote record now", Verb.Emote, "record now");
        Goes("pose recording", Verb.Sign, "recording");
        Goes("pose record now", Verb.PoseRecord, "now", Gate.Tuning);
        Goes("penis50%", Verb.Penis, "50%");
        Goes("lactateloop", Verb.Milk, "loop");
        Goes("prop test5", Verb.PropTest, "5", Gate.Dev);
        Goes("face", Verb.Faces);
        Goes("top mouth", Verb.Dps, "top mouth");
        Goes("bot mouth", Verb.Dps, "bot mouth");
        Goes("soft log", Verb.Dps, "soft log");
        Goes("aim cum", Verb.Aim);
        Goes("test push out", Verb.PushOut);
        Goes("test fill", Verb.Belly);
        Goes("redress target", Verb.DressTarget);
        Goes("let go all", Verb.Stop);
        Goes("handhold", Verb.Hold);
        Goes("animationsync", Verb.Sync);
        Goes("st", null);
        Goes("sign", null);
        Goes("step\tvalue", null);
        Goes("devkey", null);
        Goes("not a command", null);
        Check("the command shown reaches its row, with the right argument and key", wrong.Count == 0, string.Join(", ", wrong));
        Check("toys can pass on to DPS, and DPS to fight", CommandTable.Matches("toys other").Select(r => r.Call).SequenceEqual([Verb.Toys, Verb.Dps])
            && CommandTable.Matches("fight leave").Select(r => r.Call).SequenceEqual([Verb.Dps, Verb.Fight]));
    }

    /// <summary>What's called ours has to be: nothing that's somebody's name, code, path or an error's text by how it's written.</summary>
    private static void Sources() {
        var wrong = new List<string>();
        var ours = 0;
        foreach(var path in Directory.GetFiles(Source(), "*.cs")) {
            var number = 0;
            // (what's called ours by a name: neither may that name be given somebody's, or what an error says)
            var called = Regex.Matches(File.ReadAllText(path), @"new OurText\((\w+)\)").Select(m => m.Groups[1].Value).Distinct().ToArray();
            var given = called.Length == 0 ? null : new Regex($@"\b(?:{string.Join("|", called)}) \??\??= .*(?:NameOf|\.Uid|\.Message|\.Label)");
            foreach(var line in File.ReadLines(path)) {
                number++;
                if(given?.IsMatch(line) == true) wrong.Add($"{Path.GetFileName(path)}:{number} (called ours elsewhere)");
                if(Regex.IsMatch(line, @"\bLog\.\w+\((?:""[^""]*"", )?[^""$(]+ \?(?: |$)")) wrong.Add($"{Path.GetFileName(path)}:{number} (one of two lines: hidden whole, choose inside it)");
                foreach(Match m in Regex.Matches(line, @"new OurText\(((?:[^()]|\((?:[^()]|\([^()]*\))*\))*)\)")) {
                    ours++;
                    if(Regex.IsMatch(m.Groups[1].Value, @"NameOf|Uid|Ident|\.Message|TextValue|Path|File|Label|ModName|\bargs?\b(?!\)\)?$)")) wrong.Add($"{Path.GetFileName(path)}:{number}");
                }
                if(Regex.IsMatch(line, @"\bLog\.\w+\(.*FormattableString")) wrong.Add($"{Path.GetFileName(path)}:{number} (made before it's given)");
            }
        }
        Check($"the {ours} texts called ours in source: none a name, code, path or an error's words", ours > 50 && wrong.Count == 0, string.Join(", ", wrong));
    }

    // ---------------------------------------------------------------- the files

    private static void Sessions(string top) {
        var folder = Folder(top, "sessions");
        Directory.CreateDirectory(folder);
        for(var i = 1; i < 5; i++) File.WriteAllText(Path.Combine(folder, $"session-2020-01-0{i}_00-00-00_1.log"), $"old {i}\n");
        File.WriteAllText(Path.Combine(folder, "SlappyGrabby-log-2020-01-01_00-00-00.txt"), "old export");
        File.WriteAllText(Path.Combine(folder, "something else.txt"), "mine");
        var log = new SupportLog(folder, "first");
        Check("a name the crash note has room for", log.File.Length <= 43 && log.File.StartsWith("session-"), log.File);
        log.Line(SupportLog.Kind.Act, "hands", $"{log.Named("pair", "a")} {log.Named("pair", "b")} {log.Named("pair", "a")}", 1);
        var from = Stopwatch.StartNew();
        while(!(Logs(folder) is [.., var last] && Path.GetFileName(last) == log.File && ReadShared(last).Contains("pair 1 pair 2 pair 1")) && from.ElapsedMilliseconds < 5000) Thread.Sleep(20);
        Check("on the disk within about a second", from.ElapsedMilliseconds < 1700, from.ElapsedMilliseconds);
        Check("the newest three are kept", Logs(folder).Length == 3 && !File.Exists(Path.Combine(folder, "session-2020-01-02_00-00-00_1.log")) && File.Exists(Path.Combine(folder, "session-2020-01-03_00-00-00_1.log")));
        var text = Export(log);
        Check("an export: the header, then the sessions, the oldest first", text.StartsWith("header") && text.IndexOf("old 3") is > 0 and var a && text.IndexOf("old 4") is var b && b > a && text.IndexOf("pair 1 pair 2") > b);
        Check("... one of them, and nothing else gone", Directory.GetFiles(folder, "SlappyGrabby-log-*").Length == 1 && File.Exists(Path.Combine(folder, "something else.txt")));
        Check("marks are counted", log.Mark() == 1 && log.Mark() == 2);
        var at = DateTime.Now.AddMinutes(1);
        var previous = FormattableString.Invariant($"session-{at:yyyy-MM-dd_HH-mm-ss}_{Environment.ProcessId}.log");
        File.WriteAllText(Path.Combine(folder, previous), "before reload\n");
        log.LoggedOut = true;
        var second = log.NewSession("second", at);
        Check("another character: another file, people numbered anew, marks too", !log.LoggedOut && second == log.File && log.Named("pair", "b") == "pair 1" && log.Mark() == 1);
        var third = log.NewSession("third", at);
        log.Line(SupportLog.Kind.Detail, null, "the last line", 2);
        log.Dispose();
        Check("sessions in the same second keep separate files in order", Logs(folder).Select(Path.GetFileName).SequenceEqual([previous, second, third])
            && ReadShared(Path.Combine(folder, previous)) == "before reload\n" && ReadShared(Path.Combine(folder, second)).StartsWith("second\n")
            && ReadShared(Path.Combine(folder, third)).StartsWith("third\n"));
        Check("unloaded: what's waiting is written", ReadShared(Path.Combine(folder, third)).Contains("the last line") && Logs(folder).Length == 3);
        var file = Path.Combine(top, "a file");
        File.WriteAllText(file, "");
        using var nowhere = new SupportLog(file, "x");
        nowhere.Line(SupportLog.Kind.Error, null, "x", 3);
        Exception? why = null;
        using var done = new ManualResetEventSlim();
        nowhere.Save("x", (_, ex) => { why = ex; done.Set(); });
        Check("a folder that can't be: goes on, and saving says so", done.Wait(5000) && why != null);
    }

    private static int Child(string folder) {
        SupportLog.Now = new(folder, "child");
        var log = new GatedLog(() => new HisLog());
        log.Act("hands", $"before");
        log.Error($"the error just before");
        Thread.Sleep(300);
        log.Act("hands", $"half a second before");
        Thread.Sleep(1300);
        Process.GetCurrentProcess().Kill();
        return 0;
    }

    private static void Crash(string top) {
        var folder = Folder(top, "crash");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardError = true };
        start.ArgumentList.Add("child");
        start.ArgumentList.Add(folder);
        using(var child = Process.Start(start)!) child.WaitForExit();
        var text = Logs(folder) is [var one] ? ReadShared(one) : "";
        Check("killed: what was more than a second before is there", text.Contains("the error just before") && text.Contains("half a second before"), text);
    }

    private static void TooMuch(string top) {
        var now = 1_000_000L;
        var folder = Folder(top, "much");
        using(var log = new SupportLog(folder, "much", () => Volatile.Read(ref now))) {
            for(var i = 0; i < 600; i++) { log.Line(SupportLog.Kind.Warning, null, $"every frame {i}", 1); now += 16; }
            now += 10_000;
            log.Line(SupportLog.Kind.Warning, null, "every frame, last", 1);
            for(var i = 0; i < 300; i++) log.Line(SupportLog.Kind.Act, "hands", "an act", 2);
            now += 1000;
            log.Line(SupportLog.Kind.Act, "hands", "an act after", 2);
            var text = Export(log);
            Check("the same place every frame: ten lines, then counted", Regex.Matches(text, "every frame").Count == 11 && text.Contains("every frame, last (590 more like it before this)"));
            Check("too many in a second: left out, and said", Regex.Matches(text, @"\[hands\] an act\n").Count is > 100 and <= 200 && text.Contains("lines left out"));
            var big = new string('x', 100_000);
            for(var i = 0; i < 70; i++) { log.Line(SupportLog.Kind.Act, null, big, 3); if(i % 10 == 9) Export(log); }
            log.Line(SupportLog.Kind.Act, null, "an act after it was full", 3);
            log.Line(SupportLog.Kind.Warning, null, "a warning after it was full", 4);
            // The writer can't open the new file until this returns.
            Export(log, onWriter: () => {
                log.NewSession("next");
                log.Line(SupportLog.Kind.Act, "hands", "first action", 3);
            });
        }
        var files = Logs(folder);
        var file = new FileInfo(files[0]);
        var all = ReadShared(file.FullName);
        Check("a full file: no more but warnings", file.Length is > 4 << 20 and < 7 << 20 && all.Contains("file is full")
            && !all.Contains("an act after it was full") && all.Contains("a warning after it was full"), file.Length);
        Check("after a full file: the next session keeps its first action", files.Length == 2 && ReadShared(files[1]).Contains("[hands] first action"));
    }

    // ---------------------------------------------------------------- what goes on

    private static void Watch() {
        var said = new List<string>();
        var watch = new ActionWatch((area, line) => said.Add($"{area}: {line}"));
        var now = 0.0;
        void Frame(params (int What, bool Moment)[] all) {
            watch.Begin(now += 0.1);
            foreach(var (what, moment) in all) watch.See(new("hands", 1, 2, what, 0), 7, static (about, d) => $"{about} on {d.What}", moment);
            watch.End();
        }
        Frame((3, false)); Frame((3, false)); Frame((3, false), (4, false));
        Check("what's new is told once", said.SequenceEqual(["hands: 7 on 3", "hands: 7 on 4"]), string.Join(" | ", said));
        said.Clear();
        Frame((4, false)); Frame((3, false), (4, false));
        Check("away for a frame isn't over", said.Count == 0);
        for(var i = 0; i < 5; i++) Frame((4, false));
        Check("over: told once, with how long", said.SequenceEqual(["hands: over after 0.4 s: 7 on 3"]), string.Join(" | ", said));
        said.Clear();
        Frame((9, true));
        for(var i = 0; i < 9; i++) Frame();
        Check("a moment's end isn't told", said.SequenceEqual(["hands: 7 on 9", "hands: over after 0.6 s: 7 on 4"]) || said.Count == 2 && said[0] == "hands: 7 on 9" && !said[1].Contains("on 9"), string.Join(" | ", said));
        Frame((3, false));
        said.Clear();
        watch.Forget();
        for(var i = 0; i < 9; i++) Frame();
        Check("forgotten: nothing said of it", said.Count == 0);
    }

    // ---------------------------------------------------------------- what it costs

    private static void Cost(string top) {
        var watch = new ActionWatch((_, _) => { });
        void Frame() {
            watch.Begin(1);
            for(var who = 1; who <= 10; who++) for(var what = 0; what < 6; what++) watch.See(new("hands", who, 99, what, what & 1), "x", static (about, d) => about + d.What);
            watch.End();
        }
        for(var i = 0; i < 20_000; i++) Frame();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var from = Stopwatch.GetTimestamp();
        for(var i = 0; i < 20_000; i++) Frame();
        var us = Stopwatch.GetElapsedTime(from).TotalMicroseconds / 20_000;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check($"60 things going on, looked at each frame: {us:0.00} us, no garbage", bytes == 0, $"{bytes} bytes");
        SupportLog.Now = new(Folder(top, "cost"), "cost");
        var log = new GatedLog(() => new HisLog());
        double Each(int times, Action line) {
            for(var i = 0; i < 2000; i++) line();
            var at = Stopwatch.GetTimestamp();
            for(var i = 0; i < times; i++) line();
            return Stopwatch.GetElapsedTime(at).TotalMicroseconds / times;
        }
        var n = 0;
        Console.WriteLine($"     a line of ours: {Each(20_000, () => log.Act("hands", $"on {n++} at {1.5f:0.0}")):0.00} us; one held back: {Each(20_000, () => log.Warning($"on {n++} at {1.5f:0.0}")):0.00} us; a Trace with logging off: {Each(20_000, () => log.Trace("x", $"on {n++}")):0.000} us");
    }
}
