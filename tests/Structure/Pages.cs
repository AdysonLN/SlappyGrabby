using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>What the pages on the architecture say of the code is there: a class, a member or a file in backticks, and what they link to. A page
/// that names what's gone sends whoever reads it looking for it, or has it written a second time.</summary>
internal static class Pages {
    private const string Mend = "A page names what isn't there any more: write there how it is now, in the commit that changed it";
    // (`SkinNow`, `Skeletons.StartOf`, `Contracts -- promises` isn't one)
    private static readonly Regex Ticked = new("`([^`]+)`"), Name = new(@"^[A-Z]\w{2,}(\.[A-Z]\w+)*(?=$|\()"), CodeFile = new(@"^[\w./]+\.cs$"), Link = new(@"\]\(([^)\s]+)\)");

    /// <summary>The pages that say how it is now. docs/refactor says how it came to be, and may name what's gone.</summary>
    public static IEnumerable<string> All(string root) => new[] { "AGENTS.md", "CONTRIBUTING.md", "CLAUDE.md", "GEMINI.md", "docs/ARCHITECTURE.md" }.Where(p => File.Exists(Path.Combine(root, p)))
        .Concat((Directory.Exists(Path.Combine(root, "docs", "architecture")) ? Directory.EnumerateFiles(Path.Combine(root, "docs", "architecture"), "*.md") : []).Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).Order(StringComparer.Ordinal));

    /// <summary>Every name there is in the plugin, the suites and APE. Null: APE isn't there, so nobody knows which are its.</summary>
    public static HashSet<string>? Words(string root) {
        var files = new[] { "source", "tests", "Ape" }.Select(d => Path.Combine(root, d)).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Select(f => f.Replace('\\', '/')).Where(f => !f.Contains("/obj/") && !f.Contains("/bin/")).ToList();
        if(!files.Any(f => f.StartsWith(Path.Combine(root, "Ape").Replace('\\', '/') + "/"))) return null;
        var words = new HashSet<string>();
        foreach(var file in files) {
            words.Add(Path.GetFileName(file));
            foreach(Match word in Regex.Matches(File.ReadAllText(file), @"[A-Za-z_]\w+")) words.Add(word.Value);
        }
        // (a suite is called as its folder is)
        words.UnionWith(Directory.EnumerateDirectories(Path.Combine(root, "tests")).Select(d => Path.GetFileName(d)));
        return words;
    }

    /// <summary>What each class of the plugin has, by name: all of its parts together. One that has a base isn't in it, for that may have more.</summary>
    public static Dictionary<string, HashSet<string>> Members(IEnumerable<SyntaxTree> trees) {
        var all = new Dictionary<string, HashSet<string>>();
        var based = new HashSet<string>();
        foreach(var type in trees.SelectMany(t => t.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())) {
            var name = type.Identifier.Text;
            if(!all.TryGetValue(name, out var has)) all[name] = has = [];
            if(type is not EnumDeclarationSyntax && type.BaseList != null) based.Add(name);
            if(type is EnumDeclarationSyntax { Members: var values }) has.UnionWith(values.Select(v => v.Identifier.Text));
            if(type is not TypeDeclarationSyntax { Members: var members } full) continue;
            if(full.ParameterList is { } handed) has.UnionWith(handed.Parameters.Select(p => p.Identifier.Text));
            foreach(var member in members)
                has.UnionWith(member switch {
                    BaseFieldDeclarationSyntax field => field.Declaration.Variables.Select(v => v.Identifier.Text),
                    MethodDeclarationSyntax method => [method.Identifier.Text],
                    PropertyDeclarationSyntax property => [property.Identifier.Text],
                    BaseTypeDeclarationSyntax inner => [inner.Identifier.Text],
                    DelegateDeclarationSyntax asked => [asked.Identifier.Text],
                    EventDeclarationSyntax happens => [happens.Identifier.Text],
                    _ => Array.Empty<string>(),
                });
        }
        foreach(var name in based) all.Remove(name);
        return all;
    }

    public static List<(string What, bool Ok, object? Saw)> Against(IEnumerable<(string Path, string Text)> pages, HashSet<string>? words, IReadOnlyDictionary<string, HashSet<string>> members, Func<string, string?> read) {
        var said = new List<(string, bool, object?)>();
        int names = 0, links = 0;
        foreach(var (path, text) in pages) {
            var lines = text.Split('\n');
            var code = false;
            for(var i = 0; i < lines.Length; i++) {
                if(lines[i].StartsWith("```")) code = !code;
                if(code) continue;
                foreach(Match link in Link.Matches(lines[i])) {
                    var to = link.Groups[1].Value;
                    if(to.Contains("://") || to.StartsWith("mailto:")) continue;
                    links++;
                    var (file, part) = to.Split('#') is [var f, var p] ? (f, p) : (to, "");
                    var there = file == "" ? text : read(Path.GetRelativePath(".", Path.Combine(Path.GetDirectoryName(path)!, file)).Replace('\\', '/'));
                    if(there == null) said.Add(("a link that leads nowhere: say where that is now", false, $"{path}:{i + 1} {to}"));
                    else if(part != "" && !Parts(there).Contains(part)) said.Add(("a link to a heading that page hasn't got: take the heading as it's written now", false, $"{path}:{i + 1} {to}"));
                }
                if(words == null || path.EndsWith("/classes.md")) continue;
                foreach(Match tick in Ticked.Matches(lines[i])) {
                    var what = tick.Groups[1].Value;
                    if(CodeFile.IsMatch(what)) {
                        names++;
                        if(!words.Contains(what[(what.LastIndexOf('/') + 1)..])) said.Add((Mend, false, $"{path}:{i + 1} {what}"));
                        continue;
                    }
                    if(Name.Match(what) is not { Success: true, Value: var name }) continue;
                    names++;
                    var way = name.Split('.');
                    var gone = way.FirstOrDefault(w => !words.Contains(w));
                    for(var at = 1; gone == null && at < way.Length; at++) if(members.TryGetValue(way[at - 1], out var has) && !has.Contains(way[at])) gone = $"{way[at - 1]} has no {way[at]}";
                    if(gone != null) said.Add((Mend, false, $"{path}:{i + 1} {what}{(gone == what ? "" : $" ({gone})")}"));
                }
            }
        }
        said.Add(("what the pages on the architecture name and link to is there", said.Count == 0, $"{names} names{(words == null ? " (not looked at: the submodule Ape isn't there)" : "")}, {links} links"));
        return said;
    }

    // (a heading's name in a link, as GitHub makes it)
    private static HashSet<string> Parts(string page) => page.Split('\n').Where(l => Regex.IsMatch(l, "^#{1,6} ")).Select(l => Regex.Replace(l.TrimStart('#').Trim().ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-')).ToHashSet();
}
