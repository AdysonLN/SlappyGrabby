using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>A class that stands in no other: its file, whether it goes on in others, and what's said above it (null: nothing is).</summary>
internal sealed record Mapped(string Name, string File, bool More, string? Says);

// The map of all classes (docs/architecture/classes.md): by layer, then by what their files' names begin with, each with one line on what it's for.
// Written by "map", and the suite fails when it isn't what "map" would write. Nothing in it changes with the time, the machine or a line more above a
// class: no numbers, and everything by the alphabet, byte by byte.
// - the one line: the first sentence of the <summary>, or of the comment right above the class, without its marks. A remark in brackets says nothing
// - a group: the first word of the file's name, from four classes on, with and without an s at its end the same. RpScene.cs and PropGhost.cs are both about props
internal static class Map {
    private const int Group = 4, Longest = 180;
    private const string Rest = "Others";

    public static List<Mapped> Classes(IReadOnlyList<(string Path, SyntaxTree Tree)> files) => files
        .SelectMany(f => f.Tree.GetRoot().DescendantNodes(n => n is not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)).Where(n => n is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
            .Select(n => (Name: Counter.OwnerOf(n, "Plugin"), f.Path, Above: n.GetLeadingTrivia().ToFullString())))
        .GroupBy(c => c.Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => {
            // (one in several files: the file that has its name comes first. In the others a comment is about what's in that file, only a <summary> is about it all)
            var parts = g.OrderBy(p => Unlike(g.Key, p.Path)).ThenBy(p => !p.Above.Contains("<summary>")).ThenBy(p => p.Path, StringComparer.Ordinal).ToList();
            var more = parts.Any(p => p.Path != parts[0].Path);
            return new Mapped(g.Key, parts[0].Path, more, parts.Where(p => !more || Unlike(g.Key, p.Path) < 2 || p.Above.Contains("<summary>")).Select(p => Said(p.Above)).FirstOrDefault(s => s != null));
        }).ToList();

    // (0: its own name; 1: nearly, Jiggle.cs of Jiggles; 2: more than that, or another)
    private static int Unlike(string name, string path) => Path.GetFileNameWithoutExtension(path) is var file && file == name ? 0 : name.StartsWith(file, StringComparison.Ordinal) ? 1 : 2;

    public static IEnumerable<Shaped> Unsaid(IReadOnlyList<(string Path, SyntaxTree Tree)> files) => Classes(files).Where(c => c.Says == null).Select(c => new Shaped(Shape.Unsaid, c.Name, 1, $"in {c.File}"));

    /// <summary>The first sentence of what stands right above a class, as plain text.</summary>
    internal static string? Said(string above) {
        // (the last line is what the class itself is moved in by)
        var lines = above.Replace("\r", "").Split('\n').Select(l => l.Trim()).SkipLast(1).Reverse().TakeWhile(l => l.StartsWith("//")).Reverse().ToList();
        var doc = string.Join(" ", lines.Where(l => l.StartsWith("///")).Select(l => l[3..].Trim()));
        var text = Regex.Match(doc, "<summary>(.*?)</summary>") is { Success: true } summary ? summary.Groups[1].Value : string.Join(" ", lines.Where(l => !l.StartsWith("///")).Select(l => l[2..].Trim()));
        text = Regex.Replace(text, "<(?:see|seealso|paramref|typeparamref) (?:cref|name|langword)=\"(?:[A-Z]:)?([^\"]*)\"\\s*/>", "$1");
        text = Regex.Replace(Regex.Replace(Regex.Replace(text, "</?(?:c|b|i|code)>", ""), "</?(?:para|br|list|item)\\s*/?>", " "), "\\s+", " ").Trim().Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
        return text.Length == 0 || text[0] == '(' && text.TrimEnd('.')[^1] == ')' ? null : Short(Sentence(text));
    }

    // (a full stop within brackets or before a small letter ends nothing)
    private static string Sentence(string text) {
        var deep = 0;
        for(var i = 0; i < text.Length; i++) {
            if(text[i] is '(' or '[') deep++;
            else if(text[i] is ')' or ']') deep--;
            else if(deep <= 0 && text[i] is '.' or '!' or '?' && i + 2 < text.Length && text[i + 1] == ' ' && !char.IsLower(text[i + 2])) return text[..(i + 1)];
        }
        return text;
    }

    /// <summary>A long one, cut where it takes a breath, else between two words.</summary>
    private static string Short(string text) {
        if(text.Length <= Longest) return text;
        var start = text[..Longest];
        var breath = new[] { ", ", "; ", ": ", " - ", " (" }.Max(b => start.LastIndexOf(b, StringComparison.Ordinal));
        return start[..(breath > Longest / 2 ? breath : start.LastIndexOf(' '))].TrimEnd() + " ...";
    }

    private static string Word(Mapped one) => Regex.Match(Path.GetFileNameWithoutExtension(one.File), "^([A-Z]+(?![a-z])|[A-Z]?[a-z0-9]+)").Value switch {
        "Rp" or "Prop" or "Props" => "Props",
        var word => word,
    };

    public static List<string> Written(Layers layers, IReadOnlyList<Mapped> classes) {
        var lines = new List<string> {
            "# The classes", "",
            "What there is, and where. Written by `dotnet run --project tests/Structure -- map`, never by hand: the layer is from `tests/Structure/layers.txt`, the line on what a class is for from the comment above it. The suite `Structure` fails when this page is out of date. Has a merge a conflict here, take either side and write it anew.", "",
            "A class names only what is in its own layer or in a lower one. Within a layer they stand by the first word of their file's name; `Rp...` and `Prop...` are both about props. No line: nobody has said yet what it is for.",
        };
        foreach(var (layer, name) in layers.Names) {
            lines.AddRange(["", $"## {layer} {name}"]);
            var here = classes.Where(c => layers.Of(c.Name) == layer).ToList();
            // (HandSpares.cs and HandsUsed.cs: one word)
            var words = here.Select(Word).ToHashSet();
            string GroupOf(Mapped one) => Word(one) is var word && word.EndsWith('s') && words.Contains(word[..^1]) ? word[..^1] : word;
            var big = here.GroupBy(GroupOf).Where(g => g.Count() >= Group).Select(g => g.Key).ToHashSet();
            foreach(var group in here.GroupBy(c => GroupOf(c) is var word && big.Contains(word) ? word : Rest).OrderBy(g => g.Key == Rest).ThenBy(g => g.Key, StringComparer.Ordinal)) {
                lines.AddRange(big.Count > 0 ? ["", $"### {group.Key}", ""] : [""]);
                lines.AddRange(["| Class | File | What it is for |", "|---|---|---|"]);
                lines.AddRange(group.Select(c => $"| `{c.Name}` | `{c.File}`{(c.More ? " and others" : "")} | {Plain(c.Says ?? "")} |"));
            }
        }
        return lines;
    }

    private static string Plain(string text) => Regex.Replace(text, @"[\\|<>*_`\[\]]", @"\$0");

    public static (string What, bool Ok, object? Saw) Against(IReadOnlyList<string> there, IReadOnlyList<string> now) {
        if(there.SequenceEqual(now)) return ("the map of the classes is up to date", true, null);
        var at = Enumerable.Range(0, Math.Max(there.Count, now.Count)).First(i => i >= there.Count || i >= now.Count || there[i] != now[i]);
        return ("docs/architecture/classes.md isn't what it would be now. Write it anew with \"dotnet run --project tests/Structure -- map\" and commit it with your change (docs/refactor/testing.md, section 5, How files and classes are cut)", false,
            at < now.Count ? now[at] : there[at]);
    }
}
