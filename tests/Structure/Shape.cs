using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>A file or a class that is beyond what a new one may be.</summary>
internal sealed record Shaped(string Rule, string Name, int Count, string At);

// How files and classes are cut. Each rule has a line that new ones keep to, and shape.txt names the old ones beyond it, with how far each may go:
// that only falls. The lines are where nine of ten were when this was written (671 files, half of them under 200 lines): what's beyond is
// what was hard to work with, and nobody has to write a new one so. The numbers in shape.txt are rounded up a little, so that a small mend in an old
// file isn't a matter for the list.
// - a file's name begins with that of a class in it, or the other way round: HandPoserAim.cs may hold a part of HandPoser, Dangle.cs Dangles
// - a class of its own: over 60 lines, whatever it is. Smaller ones, records, enums may stand beside their owner
// - fields: what a class keeps for each of it, properties that keep something and what a primary constructor is handed included; what's made
//   once for all (const, static readonly) not. Plain data (layers.txt) may have any number, Plugin has its own number in limits.txt
// - methods: those written in it, without those of the classes in it
// - what a class is for: Map.cs looks for it, for those that stand in no other
internal static class Shape {
    public const int OwnClass = 60;
    internal const string Named = "files named after no class in them", Several = "files with several classes of their own", Long = "files that are too long", Spread = "classes in several files", Fields = "classes with many fields", Methods = "classes with many methods", Unsaid = "classes that don't say what they're for";

    // (Most: what a new one may have. Step: what an old one's number is rounded up to)
    private static readonly (string Rule, int Most, int Step, string Instead)[] Rules = [
        (Named, 0, 1, "Name the file after its main class, or put the class into the file that has its name"),
        (Several, 1, 1, $"Give each class over {OwnClass} lines a file of its own, named after it. Small ones may stay beside their owner"),
        (Long, 500, 100, "Take what belongs together out into a class of its own with its own fields. Cutting the file in two alone doesn't help"),
        (Spread, 1, 1, "Don't write another part of it. Make a class of its own, hand it what it needs when it's made, and let the old one ask it"),
        (Fields, 30, 5, "It does more than one thing: take out some of the fields, with the methods that use them, into a class of their own"),
        (Methods, 40, 10, "It does more than one thing: take out the methods that share some of its fields into a class of their own"),
        (Unsaid, 0, 1, "Say in one sentence what it is for, in a <summary> above it: the map of all classes shows it (docs/architecture/classes.md)"),
    ];
    private const string Docs = "(docs/refactor/testing.md, section 5, How files and classes are cut)";

    public static List<Shaped> All(IReadOnlyList<(string Path, SyntaxTree Tree)> files, IReadOnlySet<string> plain) {
        var all = new List<Shaped>();
        foreach(var (path, tree) in files) {
            var types = tree.GetRoot().DescendantNodes(n => n is not BaseTypeDeclarationSyntax).OfType<BaseTypeDeclarationSyntax>().ToList();
            var file = Path.GetFileNameWithoutExtension(path);
            // (Plugin's own files are listed in layers.txt, by what they'll be)
            if(types.Count > 0 && !types.Any(t => t.Identifier.Text is var name && (file.StartsWith(name) || name.StartsWith(file))) && types.Any(t => t.Identifier.Text != "Plugin")) all.Add(new(Named, path, 1, $"it has {string.Join(", ", types.Select(t => t.Identifier.Text).Distinct().Take(6))}"));
            var own = types.Where(t => Counter.Lines(t) > OwnClass).Select(t => t.Identifier.Text).Distinct().ToList();
            all.Add(new(Several, path, own.Count, $"it has {string.Join(", ", own)}"));
            all.Add(new(Long, path, tree.GetText().Lines.Count(l => !l.ToString().TrimStart().StartsWith("///")), "lines"));
        }
        foreach(var one in files.SelectMany(f => f.Tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().Select(t => (f.Path, Type: t))).GroupBy(t => FullName(t.Type)).Where(g => g.Key != "Plugin")) {
            var parts = one.Select(p => p.Path).Distinct().ToList();
            all.Add(new(Spread, one.Key, parts.Count, $"{string.Join(", ", parts.Take(6))}{(parts.Count > 6 ? " and more" : "")}"));
            if(!plain.Contains(one.Key)) all.Add(new(Fields, one.Key, one.Sum(p => FieldsOf(p.Type)), $"in {parts[0]}"));
            all.Add(new(Methods, one.Key, one.Sum(p => p.Type.Members.OfType<MethodDeclarationSyntax>().Count()), $"in {parts[0]}"));
        }
        return all.Where(s => s.Count > Rules.Single(r => r.Rule == s.Rule).Most).ToList();
    }

    private static string FullName(TypeDeclarationSyntax type) => string.Join(".", type.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text));

    private static int FieldsOf(TypeDeclarationSyntax type) => type.Members.Sum(m => m switch {
        BaseFieldDeclarationSyntax f => f.Modifiers.Any(SyntaxKind.ConstKeyword) || f.Modifiers.Any(SyntaxKind.StaticKeyword) && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) ? 0 : f.Declaration.Variables.Count,
        PropertyDeclarationSyntax { AccessorList.Accessors: var ways } => ways.All(a => a.Body == null && a.ExpressionBody == null) ? 1 : 0,
        _ => 0,
    }) + (type.ParameterList?.Parameters.Count ?? 0);

    /// <summary>What an old one may have: its number, rounded up.</summary>
    public static int Rounded(Shaped one) => Rules.Single(r => r.Rule == one.Rule) is var rule ? (one.Count + rule.Step - 1) / rule.Step * rule.Step : 0;

    /// <summary>Which rule a heading of shape.txt is for. Null: none.</summary>
    internal static string? RuleOf(string reason) => Rules.Select(r => r.Rule).FirstOrDefault(reason.StartsWith);

    private static bool For(Entry entry, Shaped one) => entry.Name == one.Name && entry.Reason.StartsWith(one.Rule);

    public static List<(string What, bool Ok, object? Saw)> Against(IEnumerable<string> lines, IReadOnlyList<Shaped> found) {
        var said = new List<(string, bool, object?)>();
        var listed = Listed.Read(lines, said);
        foreach(var entry in listed.Where(e => !Rules.Any(r => e.Reason.StartsWith(r.Rule)))) said.Add(($"shape.txt has no such rule: a reason begins with one of \"{string.Join("\", \"", Rules.Select(r => r.Rule))}\"", false, entry.Reason));
        foreach(var one in found) {
            var (rule, most, _, instead) = Rules.Single(r => r.Rule == one.Rule);
            if(listed.Find(e => For(e, one)) is not { } old) said.Add(($"{rule}, a new one. {instead} {Docs}", false, $"{one.Name}{(most > 0 ? $", {one.Count}, a new one may have {most}" : "")} ({one.At})"));
            else if(one.Count > old.Most) said.Add(($"{rule}, an old one that grew. {instead} {Docs}", false, $"{one.Name}, {one.Count}, {one.Count - old.Most} more than the {old.Most} it may have ({one.At})"));
        }
        said.Add(("how files and classes are cut", said.Count == 0, string.Join(", ", Rules.Select(r => $"{found.Count(f => f.Rule == r.Rule)} {r.Rule}"))));
        if(listed.Count(e => Now(e, found) < e.Most) is var less && less > 0) said.Add(("shape.txt", true, $"{less} of its lines are below its limit or gone: write it down with \"lower\""));
        return said;
    }

    private static int Now(Entry entry, IReadOnlyList<Shaped> found) => found.FirstOrDefault(f => For(entry, f)) is { } one ? Math.Min(entry.Most, Rounded(one)) : 0;

    public static List<string> Lowered(IEnumerable<string> lines, IReadOnlyList<Shaped> found) => Listed.Lowered(lines, e => Now(e, found));
}
