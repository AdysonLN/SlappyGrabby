using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace GrabbySlappy.Tests;

/// <summary>A file of tests/ as it was and as it is, line by line. Null: it wasn't there, or isn't any more.</summary>
internal sealed record Changed(string Path, string[]? Was, string[]? Now);

// The lists hold source, and this holds the lists: what a branch changed in them since it left main. The suite can't tell, it only sees them as they are.
// - limits.txt: no number higher, none new, no line gone that still counts something
// - shape.txt: no number higher, nothing new
// - solvers.txt: nothing new under what's still to go to APE; anything else says why beside it
// - layers.txt: no new part of Plugin
// - byaddress.txt, othernames.txt, plain data in layers.txt: a new one is told. Its reason is the line it stands under, the suite sees to that
// - tests/Contracts/reference: what others were promised, written by older builds. No line changed or gone. A new file, and a line more in differences.txt may be
// - tests/Contracts/settings.txt, neither.txt and quickbar.txt: no saved name gone
// Is it meant, a commit of the branch says so in a line of its own: "Raises: <what>, because <why>". What: as it's named in the failure.
internal static class Since {
    private const string Lists = "tests/Structure/", Promised = "tests/Contracts/", Reference = Promised + "reference/";
    private static readonly string[] Saved = [Promised + "settings.txt", Promised + "neither.txt", Promised + "quickbar.txt"];
    private static readonly string[] Reasoned = [Lists + "byaddress.txt", Lists + "othernames.txt"];
    private static readonly Regex Raise = new(@"^\s*Raises:\s*(?<what>.+?),\s*because\s+(?<why>\S.{9,})$", RegexOptions.Multiline);

    public static List<(string What, bool Ok, object? Saw)> Against(string root, string commit) {
        // (only what the branch did: main may have gone on meanwhile)
        var from = Git(root, "merge-base", commit, "HEAD").Trim();
        if(from.Length == 0) throw new StructureException($"no way from {commit} to here: is the whole history there (git fetch --unshallow)?");
        var files = new List<Changed>();
        foreach(var line in Git(root, "diff", "--no-renames", "--name-status", from, "--", Lists, Promised).Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
            var (how, path) = (line[0], line[1..].Trim());
            files.Add(new(path, how == 'A' ? null : Git(root, "show", $"{from}:{path}").Replace("\r", "").Split('\n'), how == 'D' ? null : File.ReadAllLines(Path.Combine(root, path))));
        }
        var said = Against(files, Git(root, "log", "--format=%B", $"{from}..HEAD"));
        if(Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
            File.AppendAllLines(summary, said.Select(s => $"- {(s.Ok ? "" : "**FAIL** ")}{s.What}: {s.Saw}").Prepend("### The lists and what's promised others, since " + from[..Math.Min(8, from.Length)]).Append(""));
        return said;
    }

    private static string Git(string root, params string[] args) {
        using var git = Program.Start(root, "git", args);
        var said = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        return git.ExitCode == 0 ? said : throw new StructureException($"git {string.Join(" ", args)} came to nothing: is that commit here?");
    }

    public static List<(string What, bool Ok, object? Saw)> Against(IReadOnlyList<Changed> files, string messages) {
        var said = new List<(string, bool, object?)>();
        var raises = Raise.Matches(messages.Replace("\r", "")).Select(m => (What: m.Groups["what"].Value.Trim(), Why: m.Groups["why"].Value.Trim())).ToList();
        var used = new HashSet<string>();
        void Meant(string what, string wrong, string instead) {
            if(raises.FirstOrDefault(r => r.What == what) is { Why: { } why }) { used.Add(what); said.Add(("raised on purpose", true, $"{what} ({wrong}), because {why}")); }
            else said.Add(($"{wrong}. {instead}. Only if it can't be otherwise, say so in a commit: \"Raises: {what}, because <why>\" (docs/refactor/testing.md, section 5, What GitHub checks)", false, what));
        }
        foreach(var file in files) {
            var name = file.Path[(file.Path.LastIndexOf('/') + 1)..];
            if(file.Path.StartsWith(Reference)) Kept(file, name);
            else if(Saved.Contains(file.Path)) {
                // (moved to another place or file: it's still written down)
                var moved = files.Where(f => Saved.Contains(f.Path)).SelectMany(f => Names(f, f.Now).Except(Names(f, f.Was))).Select(n => n.Name).ToHashSet();
                foreach(var (at, gone) in Names(file, file.Was).Except(Names(file, file.Now)).Where(n => !moved.Contains(n.Name))) Meant(gone, $"a saved name gone from {name}{(at == "" ? "" : ", " + at)}", "Settings and slots are read by it: put it back, and give what's new a new name (docs/refactor/architecture.md, section 9)");
            }
            // (a list that's new hasn't been raised)
            else if(file.Path.StartsWith(Lists) && file.Was != null && name.EndsWith(".txt")) {
                if(file.Now == null) Meant(file.Path, "a list of the structure's gone", "Put it back: without it nothing's held");
                else if(name == "limits.txt") Limits(file.Was, file.Now);
                else if(name == "layers.txt") Layered(file.Was, file.Now);
                else if(name == "shape.txt") foreach(var rule in New(file.Was, file.Now).GroupBy(e => Shape.RuleOf(e.Reason))) {
                    // (a rule that's new comes with all that was there before it)
                    if(rule.Key != null && !file.Was.Any(l => Shape.RuleOf(l) == rule.Key)) said.Add(("a new rule in shape.txt", true, $"{rule.Key}, {rule.Count()} from before it"));
                    else foreach(var one in rule) Meant(one.Name, $"more than it had in shape.txt, under \"{one.Reason}\"", "Do what the suite says instead of raising its number");
                }
                else if(name == "solvers.txt") foreach(var one in New(file.Was, file.Now)) {
                    if(one.Reason.StartsWith(Solvers.ToGo)) Meant(one.Name, "a new solver in the plugin", "Work it out in APE and ask it from here");
                    else if(one.Why.Length < 10) said.Add(($"a new line in solvers.txt without its reason: write \"{one.Name}  # why it isn't about a body's joints\"", false, one.Name));
                    else said.Add(("a new line in solvers.txt", true, $"{one.Name}, {one.Reason}: {one.Why}"));
                }
                else if(Reasoned.Contains(file.Path)) foreach(var (reason, line) in Under(file.Now).Except(Under(file.Was))) said.Add(($"a new line in {name}", true, $"{line}, {reason}"));
            }
        }
        var checks = files.Where(f => f.Path.StartsWith(Lists) && f.Path.EndsWith(".cs")).Select(f => f.Path[Lists.Length..]).ToList();
        if(checks.Count > 0) said.Add(("the checks themselves were changed, look at how", true, string.Join(", ", checks)));
        foreach(var (what, why) in raises.Where(r => !used.Contains(r.What))) said.Add(("said to be raised, but nothing of that name was", true, $"{what}, because {why}"));
        said.Add(("the lists and what's promised others", said.All(s => s.Item2), $"{files.Count} files changed, {used.Count} raised on purpose"));
        return said;

        void Limits(string[] was, string[] now) {
            var before = was.Select(Counter.LimitIn).OfType<(string Name, int Limit)>().ToDictionary(l => l.Name, l => l.Limit);
            var after = now.Select(Counter.LimitIn).OfType<(string Name, int Limit)>().ToDictionary(l => l.Name, l => l.Limit);
            foreach(var (what, limit) in after)
                if(!before.TryGetValue(what, out var had)) Meant(what, $"a new line in limits.txt, {limit}", "The suite says what to do instead when it fails for it");
                else if(limit > had) Meant(what, $"a limit raised from {had} to {limit}", "The suite says what to do instead when it fails for it");
            // (one kept for each thread may go, with the field)
            foreach(var what in before.Keys.Except(after.Keys).Where(n => !n.StartsWith(Counter.OneThread))) Meant(what, "a limit taken off", "Put it back: without it nothing counts it");
        }

        void Layered(string[] was, string[] now) {
            foreach(var (reason, line) in Under(now).Except(Under(was)))
                if(line.EndsWith(".cs")) { if(!Under(was).Any(u => u.Line == line)) Meant(line, "a new part of Plugin", "Write a class of its own and make it in Plugin.cs"); }
                else if(reason.StartsWith(Layers.PlainHead)) said.Add(("new plain data in layers.txt, its fields may be open", true, $"{line}, {reason}"));
        }

        void Kept(Changed file, string name) {
            if(file.Was == null) said.Add(("a new reference", true, file.Path));
            else if(file.Now == null || Without(file.Was, file.Now).Any() || name != "differences.txt" && Without(file.Now, file.Was).Any())
                Meant(file.Path, "a reference changed", "It says what an older build did, and nothing changes that: mend the plugin, or explain a difference that's meant in differences.txt (docs/refactor/architecture.md, section 8, Contracts)");
        }
    }

    // (each line as often as it's there)
    private static IEnumerable<string> Without(string[] some, string[] others) {
        var left = others.Select(o => o.Trim()).GroupBy(o => o).ToDictionary(g => g.Key, g => g.Count());
        return some.Select(s => s.Trim()).Where(s => s.Length > 0 && !(left.TryGetValue(s, out var n) && (left[s] = n - 1) >= 0)).ToList();
    }

    private static IEnumerable<Entry> New(string[] was, string[] now) {
        var before = Listed.Read(was, []);
        return Listed.Read(now, []).Where(e => !before.Any(b => b.Name == e.Name && b.Reason.Split(',', '(')[0] == e.Reason.Split(',', '(')[0] && b.Most >= e.Most)).ToList();
    }

    /// <summary>Each name with what it stands under: a line ending in ":", or in othernames.txt a comment.</summary>
    private static List<(string Reason, string Line)> Under(string[] lines) {
        var all = new List<(string, string)>();
        var reason = "";
        foreach(var line in lines.Where(l => l.Trim().Length > 0)) {
            if(line[0] == '#' || !char.IsWhiteSpace(line[0]) && line.EndsWith(':')) reason = line.Trim('#', ':', ' ');
            else all.AddRange(line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => (reason, n)));
        }
        return all;
    }

    /// <summary>The names saved, each with the heading it's under, for one can be in a preset, a section and a pair's profile: every word that's
    /// no comment and no heading; of the Quick Bar's lines the id, in the middle.</summary>
    private static HashSet<(string At, string Name)> Names(Changed file, string[]? lines) {
        var (all, at) = (new HashSet<(string, string)>(), "");
        foreach(var line in (lines ?? []).Select(l => l.Trim())) {
            if(line is "" or ['#', ..]) continue;
            if(line is ['[', ..]) { at = line; continue; }
            foreach(var name in file.Path.EndsWith("quickbar.txt") ? line.Split('|').Skip(1).Take(1) : line.Split(' ', StringSplitOptions.RemoveEmptyEntries)) all.Add((at, name.Trim()));
        }
        return all;
    }
}
