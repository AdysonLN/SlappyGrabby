using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GrabbySlappy.Tests;

// What others hold the plugin to - saved settings, what's sent to pairs, what other plugins call - kept as it was. The built
// GrabbySlappy.dll, started outside the game on stand-ins, against what the two it came from had: upstream's 0.1.1885 (1163ef5)
// and the local one (03bfa75), written down in reference/ from a build of each. Anything of theirs that's gone or different fails,
// unless reference/differences.txt says why it is. What's new is only counted.
//   dotnet run                          today's Debug build
//   dotnet run -- write <dll> <folder>  a reference, from the build of what it's called after (never from today's)
internal static class Program {
    private static readonly string Here = Headless.Meta("Here"), References = Path.Combine(Here, "reference"), Shapes = Path.Combine(References, "states.txt");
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
            made["wire-in"] = Wire.In(made["wire-out"], Shapes);
            // (what it had no such thing for yet: nothing to be kept)
            foreach(var no in made["wire-out"].Where(s => s.Value.StartsWith('!')).ToArray()) { Console.WriteLine($"left out: {no.Key} {no.Value}"); made["wire-out"].Remove(no.Key); }
            Console.WriteLine($"it has no: {string.Join(", ", Headless.Lacks)}");
            foreach(var (name, lines) in made) Write(Path.Combine(folder, name + ".txt"), lines);
            return 0;
        }
        var source = Path.Combine(Here, "..", "..", "source");
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(source, "bin", "Debug", "GrabbySlappy.dll"));
        var now = Collect(source);
        Check("every setting gone for by its name is there", now["names"].Where(n => n.Value == Contract.NoSuch).Select(n => n.Key).ToArray(), $"{now["names"].Count} names");
        Check("all that's said can be read", now["wire-out"].Where(s => s.Value.StartsWith('!')).Select(s => $"{s.Key}: {s.Value}").ToArray(), $"{now["wire-out"].Count} cases");
        var explained = Read(Path.Combine(References, "differences.txt"));
        var used = new HashSet<string>();
        foreach(var of in new[] { "1163ef5", "03bfa75" })
            foreach(var file in now.Keys.Append("wire-in")) {
                var reference = Read(Path.Combine(References, of, file + ".txt"));
                // (theirs read here: what's said by the one of then, not by today's)
                var today = file == "wire-in" ? Wire.In(Read(Path.Combine(References, of, "wire-out.txt")), Shapes) : now[file];
                if(file == "wire-out") (reference, today) = (Words(reference, reference), Words(today, reference));
                var (wrong, known, added) = Compare(reference, today, $"{of}/{file}/", explained, used);
                Check($"{of} {file}", wrong, $"{reference.Count - known} as they were, {known} explained, {added} new");
            }
        Check("nothing explained that isn't so any more", explained.Keys.Except(used).ToArray(), $"{explained.Count} lines");
        Tried();
        Console.WriteLine(failed == 0 ? "all as it was" : $"{failed} failed");
        return failed;
    }

    private static Dictionary<string, SortedDictionary<string, string>> Collect(string? source) => new() {
        ["types"] = Contract.Types(), ["orders"] = Contract.Orders(), ["names"] = Contract.Names(Headless.Start(), source), ["ipc"] = Contract.Ipc(Headless.Start()),
        ["migrations"] = Contract.Migrations(), ["wire-out"] = Wire.Out(),
    };

    /// <summary>What's gone or different and not explained; how many are explained; how many there are more. An explanation is of what's
    /// there now ("name = what it is now  # why", or "gone"): changed once more, it fails again.</summary>
    private static (List<string> Wrong, int Known, int Added) Compare(IReadOnlyDictionary<string, string> reference, IReadOnlyDictionary<string, string> today, string at, IReadOnlyDictionary<string, string> explained, HashSet<string> used) {
        var wrong = new List<string>();
        var known = 0;
        foreach(var (name, was) in reference) {
            var now = today.GetValueOrDefault(name, "gone");
            if(now == was) continue;
            if(explained.TryGetValue(at + name, out var why) && why.StartsWith(Say(now) + "  # ")) { used.Add(at + name); known++; }
            else wrong.Add($"{at}{name} = {Say(now)}  # was {Say(was)}");
        }
        return (wrong, known, today.Keys.Count(k => !reference.ContainsKey(k)));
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
        void Fails(string what, string file, Action<SortedDictionary<string, string>> change) {
            var reference = Read(Path.Combine(References, "03bfa75", file + ".txt"));
            var changed = new SortedDictionary<string, string>(reference, StringComparer.Ordinal);
            change(changed);
            Check($"it fails for {what}", Compare(reference, changed, "", NotExplained, []).Wrong.Count > 0 ? [] : ["it didn't"], "it does");
        }
        void Moved(SortedDictionary<string, string> all, string from, string to) { all.Remove(from, out var was); all[to] = was ?? throw new InvalidOperationException(from); }
        Fails("a setting taken out", "types", t => t.Remove("GrabbySlappy.Settings.DpsOn"));
        Fails("a setting called something else", "types", t => Moved(t, "GrabbySlappy.Settings.DpsOn", "GrabbySlappy.Settings.DpsActive"));
        Fails("a saved type somewhere else", "types", t => Moved(t, "GrabbySlappy.SyncPair", "GrabbySlappy.Sync.SyncPair"));
        Fails("two in a list changed about", "orders", o => (o["DuoNames[001]"], o["DuoNames[002]"]) = (o["DuoNames[002]"], o["DuoNames[001]"]));
        Fails("a word said no more", "wire-out", w => w["dps"] = w["dps"].Replace("\"dpm\":", "\"dpx\":"));
        Fails("another plugin's call gone", "ipc", i => i.Remove("GrabbySlappy.Dps.TurnOn"));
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
