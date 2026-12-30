using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GrabbySlappy.Tests;

// What others hold the plugin to - saved settings, what's sent to pairs, what other plugins call - kept as it was. The built
// GrabbySlappy.dll, started outside the game on stand-ins, against what those it came from had: upstream's 0.1.1885 (1163ef5), the
// local one (03bfa75) and upstream's 0.1.1933 (cc2c698), written down in reference/ from a build of each. Anything of theirs that's gone or different fails,
// unless reference/differences.txt says why it is. What's new is only counted - but a word, a field or a setting they knew too,
// turning up where they had none, isn't new: that fails as well.
//   dotnet run                          today's Debug build
//   dotnet run -- write <dll> <folder>  a reference, from the build of what it's called after (never from today's)
//   dotnet run -- gates <dll> <file>    what each IPC gate answers when (Gates.cs), from a build of before
//   dotnet run -- promises              only what's saved, sent and refused, against the references: run.ps1 -Quick
//   dotnet run -- settings              write settings.txt from the Debug build (neither.txt is kept by hand)
internal static class Program {
    private static readonly string Here = Headless.Meta("Here"), References = Path.Combine(Here, "reference"), Shapes = Path.Combine(References, "states.txt"), Newer = Path.Combine(References, "states-1933.txt");
    private static readonly Dictionary<string, string> NotExplained = new();
    private static int failed;

    private static void Check(string what, IReadOnlyList<string> wrong, string right) {
        Console.WriteLine($"{(wrong.Count == 0 ? "ok  " : "FAIL")} {what}: {(wrong.Count == 0 ? right : wrong.Count + " not as they were")}");
        foreach(var line in wrong) Console.WriteLine("       " + line);
        if(wrong.Count > 0) failed++;
    }

    private static int Main(string[] args) {
        if(args is ["write", var dll, var folder]) {
            Headless.Load(dll);
            Headless.Older = true;
            Directory.CreateDirectory(folder);
            var made = Collect(null);
            made["wire-in"] = Wire.In(made["wire-out"], Shapes, Newer);
            // (what it had no such thing for yet: nothing to be kept)
            foreach(var no in made["wire-out"].Where(s => s.Value.StartsWith('!')).ToArray()) { Console.WriteLine($"left out: {no.Key} {no.Value}"); made["wire-out"].Remove(no.Key); }
            Console.WriteLine($"it has no: {string.Join(", ", Headless.Lacks)}");
            foreach(var (name, lines) in made) Write(Path.Combine(folder, name + ".txt"), lines);
            return 0;
        }
        if(args is ["gates", var old, var into]) {
            Headless.Load(old);
            Write(into, Gates.Answers());
            return 0;
        }
        var source = Path.Combine(Here, "..", "..", "source");
        bool writeSettings = args is ["settings"], promises = args is ["promises"];
        Headless.Load(args.Length > 0 && !writeSettings && !promises ? args[0] : Path.Combine(source, "bin", "Debug", "GrabbySlappy.dll"));
        if(args is [_, "skin", var cases]) { Hover.RaceSpots(cases, Check); return failed; }
        if(writeSettings) { SettingsNames.Run(Here, source, true, Check); return failed; }
        var now = Collect(source);
        Check("every setting gone for by its name is there", now["names"].Where(n => n.Value == Contract.NoSuch).Select(n => n.Key).ToArray(), $"{now["names"].Count} names");
        Check("all that's said can be read", now["wire-out"].Where(s => s.Value.StartsWith('!')).Select(s => $"{s.Key}: {s.Value}").ToArray(), $"{now["wire-out"].Count} cases");
        var explained = Read(Path.Combine(References, "differences.txt"));
        var used = new HashSet<string>();
        foreach(var of in new[] { "1163ef5", "03bfa75", "cc2c698" })
            foreach(var file in now.Keys.Append("wire-in")) {
                var reference = Read(Path.Combine(References, of, file + ".txt"));
                // (theirs read here: what's said by the one of then, not by today's)
                var today = file == "wire-in" ? Wire.In(Read(Path.Combine(References, of, "wire-out.txt")), of == "cc2c698" ? [Shapes, Newer] : [Shapes]) : now[file];
                if(file == "wire-out") (reference, today) = (Words(reference, reference), Words(today, reference));
                var types = file == "migrations" ? Read(Path.Combine(References, of, "types.txt")) : null;
                var (wrong, known, added) = Compare(reference, today, $"{of}/{file}/", explained, used, KnownTo(file, reference, types));
                Check($"{of} {file}", wrong, $"{reference.Count - known} as they were, {known} explained, {added} new");
            }
        Check("nothing explained that isn't so any more", explained.Keys.Except(used).ToArray(), $"{explained.Count} lines");
        Writers.Run(Check, now["wire-out"]);
        Gates.Run(Check, Read(Path.Combine(References, "gates.txt")), Read(Path.Combine(References, "03bfa75", "ipc.txt")));
        if(promises) { SettingsNames.Run(Here, source, false, Check); QuickIds.Run(Here, Check); return failed; }
        Arrive.Run(Check);
        ConsentAnswers.Run(Check);
        Gone.Run(Check);
        Unheld.Run(Check);
        Hover.Run(Check);
        ReadAgain.Run(Check);
        ReadFails.Run(Check);
        ModelLocked.Run(Check);
        ShaftKept.Run(Check);
        OwnActor.Run(Check);
        ActorsOwn.Run(Check);
        SettingsNames.Run(Here, source, false, Check);
        Copies.Run(Check);
        LogNames.Run(Check);
        PairChoices.Run(Check);
        Wire.CarryConsent(Check);
        SyncOff.Run(Check);
        // (a stand-in's look is written from these: they aren't in the repository, and the plugin builds without)
        if(Headless.Dll.GetManifestResourceNames().Any(n => n.Contains("m8146b0001"))) Looks.Run(Check);
        else Console.WriteLine("     (stand-ins' looks not tried: source/LeashFiles is missing)");
        Clothes.Run(Check);
        ArmAnew.Run(Check);
        ArmBodiesStop.Run(Check);
        Tried();
        Named();
        Commands();
        QuickIds.Run(Here, Check);
        Console.WriteLine(failed == 0 ? "all as it was" : $"{failed} failed");
        return failed;
    }

    private static void Commands() {
        var h = Headless.Start();
        var wrong = new List<string>();
        var tiles = h.TileCommands();
        foreach(var id in "hold carry tail kiss hug leash fight phone dangle balloon face signs props status".Split(' ')) {
            var words = id switch { "kiss" => "kiss target", "face" => "faces", _ => id };
            if(tiles.GetValueOrDefault(id) != "/slappy " + words) wrong.Add(id);
        }
        foreach(var bottom in new[] { false, true })
            foreach(var spot in "pussy butthole mouth lhand rhand tits".Split(' ')) {
                var which = (int)h.Call("DpsWord|dpsCommands.DpsWord", spot)!;
                if(which < 0 || !Equals(h.Call("DpsCommandText", which, bottom), $"/slappy {(bottom ? "bot" : "top")} {spot}")) wrong.Add(spot);
            }
        Check("the tiles show their commands, giving and receiving too", wrong, "so they do");

        wrong = [];
        var parts = Headless.SettingsType.GetField("DangleParts")!;
        foreach(var (text, keep) in new[] { ("  StOp  ", false), ("let go", true), ("letgoall", false) }) {
            h.Setting("DangleParts", 1);
            h.Setting("PermaDangle", keep);
            h.Call("slashCommands.OnCommand", text);
            if(!Equals(parts.GetValue(h.Settings), keep ? 1 : 0)) wrong.Add(text);
        }
        Check("stop ends loose limbs like the button, unless set to stay", wrong, "so it does");
    }

    private static Dictionary<string, SortedDictionary<string, string>> Collect(string? source) => new() {
        ["types"] = Contract.Types(), ["orders"] = Contract.Orders(), ["names"] = Contract.Names(Headless.Start(), source), ["ipc"] = Contract.Ipc(Headless.Start()),
        ["migrations"] = Contract.Migrations(), ["wire-out"] = Wire.Out(),
    };

    /// <summary>What's gone or different and not explained; how many are explained; how many there are more. An explanation is of what's
    /// there now ("name = what it is now  # why", or "gone"): changed once more, it fails again.</summary>
    private static (List<string> Wrong, int Known, int Added) Compare(IReadOnlyDictionary<string, string> reference, IReadOnlyDictionary<string, string> today, string at, IReadOnlyDictionary<string, string> explained, HashSet<string> used, Func<string, bool> knew) {
        var wrong = new List<string>();
        var known = 0;
        foreach(var (name, was) in reference) if(today.GetValueOrDefault(name, "gone") is var now && now != was) Other(name, now, "was " + Say(was));
        var more = today.Where(t => !reference.ContainsKey(t.Key)).ToArray();
        foreach(var (name, now) in more) if(knew(name)) Other(name, now, "wasn't there");
        return (wrong, known, more.Count(m => !knew(m.Key)));

        void Other(string name, string now, string was) {
            if(explained.TryGetValue(at + name, out var why) && why.StartsWith(Say(now) + "  # ")) { used.Add(at + name); known++; }
            else wrong.Add($"{at}{name} = {Say(now)}  # {was}");
        }
    }

    /// <summary>Whether something that's in today's and not in the reference is of what that one knew too: a word said in a case it wasn't
    /// said in, a field a state didn't touch, a broken state that did nothing, a setting a start left alone.</summary>
    private static Func<string, bool> KnownTo(string file, IReadOnlyDictionary<string, string> reference, IReadOnlyDictionary<string, string>? types) {
        static string Last(string name) => Regex.Replace(name[(name.IndexOf('/') + 1)..].TrimEnd('+'), @"\[[^\]]*\]", "[]");
        var had = reference.Keys.Where(k => k.Contains('/')).Select(Last).ToHashSet();
        return file switch {
            "wire-out" => name => name.Contains('/') && had.Contains(Last(name)) && reference.ContainsKey(name[..name.IndexOf('/')] + ", in order"),   // (a case of later: all of it's new)
            "wire-in" => name => name.StartsWith("broken.") ? name.IndexOf(": ") is > 0 and var at && reference.ContainsKey(name[..at]) : name.Contains('/') && had.Contains(Last(name)),
            "migrations" => name => name.Split('.') is [_, _, var setting] && types!.ContainsKey("GrabbySlappy.Settings." + setting),
            _ => _ => false,
        };
    }
    /// <summary>(A long one: how it begins, and a number for the rest.)</summary>
    private static string Say(string text) => text.Length > 160 ? $"{text[..120]}... {Contract.Hash(text)}" : text;

    /// <summary>States word by word: each as it stands there, and in what order they come - of those said in the other too.</summary>
    private static SortedDictionary<string, string> Words(IReadOnlyDictionary<string, string> said, IReadOnlyDictionary<string, string> other) {
        var words = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach(var (name, state) in said) {
            if(!state.StartsWith('{')) { words[name] = state; continue; }
            using var d = JsonDocument.Parse(state);
            var order = new List<string>();
            var known = other.GetValueOrDefault(name) is { } text && text.StartsWith('{') ? JsonNode.Parse(text)!.AsObject() : [];
            foreach(var word in d.RootElement.EnumerateObject()) {
                var at = $"{name}/{word.Name}";
                while(words.ContainsKey(at)) at += "+";
                words[at] = word.Value.GetRawText();
                if(known.ContainsKey(word.Name)) order.Add(word.Name);
            }
            words[name + ", in order"] = string.Join(' ', order);
        }
        return words;
    }

    /// <summary>That it does fail.</summary>
    private static void Tried() {
        void Fails(string what, string file, Action<SortedDictionary<string, string>> change, int times = 1) {
            IReadOnlyDictionary<string, string> reference = Read(Path.Combine(References, "03bfa75", file + ".txt")), today;
            var changed = new SortedDictionary<string, string>((IDictionary<string, string>)reference, StringComparer.Ordinal);
            change(changed);
            (reference, today) = file == "wire-out" ? (Words(reference, reference), Words(changed, reference)) : (reference, changed);
            var wrong = Compare(reference, today, "", NotExplained, [], KnownTo(file, reference, Read(Path.Combine(References, "03bfa75", "types.txt")))).Wrong.Count;
            Check($"{(times > 0 ? "it fails" : "it doesn't fail")} for {what}", wrong > 0 == times > 0 ? [] : [$"{wrong} not as they were"], "so it is");
        }
        void Moved(SortedDictionary<string, string> all, string from, string to) { all.Remove(from, out var was); all[to] = was ?? throw new InvalidOperationException(from); }
        Fails("a setting taken out", "types", t => t.Remove("GrabbySlappy.Settings.DpsOn"));
        Fails("a setting called something else", "types", t => Moved(t, "GrabbySlappy.Settings.DpsOn", "GrabbySlappy.Settings.DpsActive"));
        Fails("a saved type somewhere else", "types", t => Moved(t, "GrabbySlappy.SyncPair", "GrabbySlappy.Sync.SyncPair"));
        Fails("two in a list changed about", "orders", o => (o["DuoNames[001]"], o["DuoNames[002]"]) = (o["DuoNames[002]"], o["DuoNames[001]"]));
        Fails("a word said no more", "wire-out", w => w["dps"] = w["dps"].Replace("\"dpm\":", "\"dpx\":"));
        Fails("another plugin's call gone", "ipc", i => i.Remove("GrabbySlappy.Dps.TurnOn"));
        Fails("a word said where it wasn't", "wire-out", w => w["nothing"] = w["nothing"][..^1] + ",\"hk\":[\"TESTAPAL22\"]}");
        Fails("a broken state that did nothing and does now", "wire-in", w => w.Add("broken.hk: planted", "AcceptsMe=true"));
        Fails("a state that touches one more field", "wire-in", w => w.Add("nothing/AcceptsMe", "true"));
        Fails("a start that changes a setting it left alone", "migrations", m => m.Add("51.plain.DpsOn", "false -> true"));
        Fails("a new word", "wire-out", w => w["nothing"] = w["nothing"][..^1] + ",\"brandnew\":1}", 0);
        Fails("a new setting", "types", t => t.Add("GrabbySlappy.Settings.BrandNew", "System.Boolean = false"), 0);
    }

    /// <summary>That a name with a dot finds what's inside a feature (Headless.cs), and a wrong one isn't passed over.</summary>
    private static void Named() {
        var h = Headless.Start();
        var wrong = new List<string>();
        void Is(string what, object? now, object right) { if(!Equals(now, right)) wrong.Add($"{what}: {now ?? "nothing"}, not {right}"); }
        h["characterStatus.pickedOn"] = 7;
        Is("set", h.Get("characterStatus.pickedOn"), 7UL);
        h.Call("characterStatus.Pick", 3);
        Is("called", h.Get("characterStatus.Mine"), 3);
        h["sounds.Hush.Se"] = true;
        Is("two deep", h.Get("sounds.Hush.Se"), true);
        h.Put("openHoles.clits", (nint)5, new object[] { default(System.Numerics.Vector3), 1 });
        Is("put in", ((System.Collections.ICollection)h.Get("openHoles.clits")!).Count, 1);
        h["statusOnceHere|characterStatus.pickedOn"] = 8;
        Is("by its newer name", h.Get("characterStatus.pickedOn|statusOnceHere"), 8UL);
        h.Call("PickOnceHere|characterStatus.Pick", 4);
        Is("called by its newer name", h.Get("characterStatus.Mine"), 4);
        Check("a name with a dot finds what's inside a feature", wrong, "so it does");

        wrong = [];
        void Throws(string what, Action asks) { try { asks(); wrong.Add($"{what}: nothing said"); } catch(MissingMemberException) { } }
        foreach(var name in new[] { "characterStatus.notThere", "notThere.pickedOn", "sounds.Hush.notThere", "notThere|characterStatus.notThere" }) {
            Throws($"{name}, asked", () => h.Get(name));
            Throws($"{name}, set", () => h[name] = 1);
            Throws($"{name}, put in", () => h.Put(name, 1));
            Throws($"{name}, called", () => h.Call(name));
        }
        // (writing a reference: left out, and listed)
        Headless.Older = true;
        try { h["characterStatus.notThere"] = 1; } finally { Headless.Older = false; }
        if(!Headless.Lacks.Remove("characterStatus.notThere")) wrong.Add("what an older build lacks isn't listed");
        Check("a wrong one is said", wrong, "so it is");
    }

    // ---- "name = value", a line each

    private static void Write(string path, SortedDictionary<string, string> made) {
        var text = new StringBuilder();
        foreach(var (key, value) in made) text.Append(key).Append(" = ").Append(value).Append('\n');
        File.WriteAllText(path, text.ToString());
        Console.WriteLine($"{Path.GetFileName(path)}: {made.Count}");
    }
    private static SortedDictionary<string, string> Read(string path) {
        var made = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach(var line in File.ReadAllLines(path)) if(line.IndexOf(" = ", StringComparison.Ordinal) is > 0 and var at && !line.StartsWith('#')) made[line[..at]] = line[(at + 3)..];
        return made;
    }
}
