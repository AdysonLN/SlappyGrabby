using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>One owner names another: a class, or a file while it's a part of Plugin. By a type, or by anything that belongs to one.</summary>
internal sealed record Use(string From, string To, string Path, int Line, string What);

/// <summary>Which layer each class is in (layers.txt), and who names whom.</summary>
internal sealed class Layers {
    public const string Up = "classes that name a higher layer", Circles = "circles of two within the features";
    public const int Features = 4, Edges = 5;
    internal const string PlainHead = "plain data";
    private const string NotYet = "not yet";

    private readonly Dictionary<string, int> of = new();
    private readonly List<(string What, bool Ok, object? Saw)> wrong = [];
    /// <summary>Classes that only hold something for others: their fields may be open.</summary>
    public HashSet<string> Plain { get; } = [];

    /// <summary>What layers.txt calls each layer.</summary>
    public SortedDictionary<int, string> Names { get; } = [];
    /// <summary>The layer of a class or of a file of Plugin's. 0: nobody has said.</summary>
    public int Of(string owner) => of.GetValueOrDefault(owner);

    public static Layers Read(IEnumerable<string> lines) {
        var read = new Layers();
        int layer = 0;
        bool files = false, plain = false;
        foreach(var line in lines) {
            if(line.Trim() is "" or ['#', ..]) continue;
            if(!char.IsWhiteSpace(line[0])) {
                plain = line.StartsWith(PlainHead);
                files = line.TrimEnd().EndsWith($"{NotYet}:");
                layer = !plain && line.TrimEnd().EndsWith(':') && line[0] is >= '1' and <= '6' ? line[0] - '0' : 0;
                if(layer > 0 && !files) read.Names[layer] = line.TrimEnd()[2..^1];
                if(layer == 0 && !plain) read.wrong.Add(("a layer's line begins with its number and ends in \":\"", false, line));
                continue;
            }
            foreach(var name in line.Split(' ', StringSplitOptions.RemoveEmptyEntries)) {
                if(!(plain ? read.Plain.Add(name) : read.of.TryAdd(name, layer))) read.wrong.Add(("listed twice in layers.txt: take one of them off", false, name));
                if(!plain && files != name.EndsWith(".cs")) read.wrong.Add(("files stand under \"not yet\", classes don't: put it under its layer's other heading", false, name));
            }
        }
        return read;
    }

    /// <summary>The list against source: every class has its layer, and so has every file that's still a part of Plugin.</summary>
    public List<(string What, bool Ok, object? Saw)> Against(Seen seen) {
        var said = wrong.ToList();
        var there = new Dictionary<string, string>();
        var types = new HashSet<string>();
        foreach(var (path, tree) in seen.Own)
            foreach(var node in tree.GetRoot().DescendantNodes(n => n is not StatementSyntax)) {
                if(node is not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)) continue;
                there.TryAdd(Counter.OwnerOf(node, path), path);
                if(node is TypeDeclarationSyntax) types.Add(string.Join(".", node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text)));
            }
        // (the class itself, besides its files)
        there.TryAdd("Plugin", "Plugin.cs");
        foreach(var (owner, path) in there.Where(t => !of.ContainsKey(t.Key)).OrderBy(t => t.Key))
            said.Add(owner.EndsWith(".cs") ? ("a new part of Plugin. Don't: write a class of its own that's handed what it needs, make it in Plugin.cs, and name it in layers.txt (docs/refactor/architecture.md, section 14, Layers)", false, owner)
                : ("a class without a layer: write it into layers.txt, under the lowest layer that has all it names (docs/refactor/architecture.md, section 14, Layers)", false, $"{owner} ({path})"));
        foreach(var owner in of.Keys.Where(o => !there.ContainsKey(o)).Order())
            said.Add(owner.EndsWith(".cs") ? ("in layers.txt as \"not yet\", but no part of Plugin is in it any more: take it off", false, owner) : ("in layers.txt, but there's no such class: take it off", false, owner));
        foreach(var name in Plain.Where(p => !types.Contains(p)).Order()) said.Add(("plain data in layers.txt, but there's no such class: take it off", false, name));
        said.Add(("every class has its layer", said.Count == 0, $"{of.Keys.Count(k => !k.EndsWith(".cs"))} classes, {of.Keys.Count(k => k.EndsWith(".cs"))} files not yet out of Plugin"));
        return said;
    }

    public static List<Use> Uses(Seen seen) {
        var plugin = Counter.PluginOf(seen);
        var paths = seen.Own.ToDictionary(o => o.Tree, o => o.Path);
        // (only what has a name of ours can be ours: the compiler isn't asked about the rest)
        var ours = seen.Own.AsParallel().SelectMany(o => o.Tree.GetRoot().DescendantNodes().Select(n => n switch {
            BaseTypeDeclarationSyntax t => t.Identifier.Text, DelegateDeclarationSyntax d => d.Identifier.Text, MethodDeclarationSyntax m => m.Identifier.Text, PropertyDeclarationSyntax p => p.Identifier.Text,
            VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax } f => f.Identifier.Text, EventDeclarationSyntax e => e.Identifier.Text, EnumMemberDeclarationSyntax e => e.Identifier.Text,
            ParameterSyntax { Parent.Parent: RecordDeclarationSyntax } r => r.Identifier.Text, _ => string.Empty })).ToHashSet();
        return seen.Own.AsParallel().AsOrdered().SelectMany(o => {
            var model = seen.All.GetSemanticModel(o.Tree);
            var uses = new List<Use>();
            foreach(var name in o.Tree.GetRoot().DescendantNodes(n => n is not UsingDirectiveSyntax).OfType<SimpleNameSyntax>()) {
                if(!ours.Contains(name.Identifier.Text)) continue;
                var info = model.GetSymbolInfo(name);
                var used = (info.Symbol ?? info.CandidateSymbols.FirstOrDefault())?.OriginalDefinition;
                if(used is not (INamedTypeSymbol or IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: not MethodKind.LocalFunction }) || used.Locations is not [{ SourceTree: { } home }, ..] || !paths.TryGetValue(home, out var at)) continue;
                var type = used as INamedTypeSymbol ?? used.ContainingType;
                // (Dalamud's services belong to nobody here, and "Plugin." in front of a name says nothing the name doesn't)
                if(type == null || Counter.IsService(used) || SymbolEqualityComparer.Default.Equals(used, plugin) && name.Parent is MemberAccessExpressionSyntax { Expression: var left } && left == name
                    || SymbolEqualityComparer.Default.Equals(used, plugin) && name.Parent is QualifiedNameSyntax { Left: var first } && first == name) continue;
                var outer = Counter.Outermost(type);
                // (a tuple's names stand in our source, the tuple itself doesn't)
                if(!outer.Locations[0].IsInSource) continue;
                var to = SymbolEqualityComparer.Default.Equals(outer, plugin) ? SymbolEqualityComparer.Default.Equals(used, plugin) ? "Plugin" : at : outer.Name;
                if(Counter.OwnerOf(name, o.Path) is { Length: > 0 } from && from != to) uses.Add(new(from, to, o.Path, Counter.LineOf(name), name.Identifier.Text));
            }
            return uses;
        }).ToList();
    }

    private static bool Class(string owner) => !owner.EndsWith(".cs");

    /// <summary>What counts against a limit: only classes. A file that's still a part of Plugin is told in the report, it has nothing to keep yet.</summary>
    public IEnumerable<Place> Places(IReadOnlyList<Use> uses) =>
        Pairs(uses.Where(u => Class(u.From) && Of(u.From) > 0 && Of(u.To) > Of(u.From))).Select(g => new Place(Up, g.Key.From, g.First().Path, g.First().Line, Says(g)))
            .Concat(CirclesIn(uses).Select(c => new Place(Circles, c.One.Key.From, c.One.First().Path, c.One.First().Line, $"{Says(c.One)}, and back {Says(c.Other)}")));

    private static IEnumerable<IGrouping<(string From, string To), Use>> Pairs(IEnumerable<Use> uses) => uses.GroupBy(u => (u.From, u.To)).OrderBy(g => g.Key);
    private string Says(IGrouping<(string From, string To), Use> g) => $"{g.Key.From} ({Of(g.Key.From)}) names {g.Key.To} ({Of(g.Key.To)}): {string.Join(", ", g.Select(u => u.What).Distinct().Take(6))}";

    private IEnumerable<(IGrouping<(string From, string To), Use> One, IGrouping<(string From, string To), Use> Other)> CirclesIn(IReadOnlyList<Use> uses) {
        var within = Within(uses).ToDictionary(g => g.Key);
        return within.Where(w => string.CompareOrdinal(w.Key.From, w.Key.To) < 0 && within.ContainsKey((w.Key.To, w.Key.From))).Select(w => (w.Value, within[(w.Key.To, w.Key.From)]));
    }

    private IEnumerable<IGrouping<(string From, string To), Use>> Within(IReadOnlyList<Use> uses) => Pairs(uses.Where(u => Class(u.From) && Class(u.To) && Of(u.From) == Features && Of(u.To) == Features));

    public void Report(IReadOnlyList<Use> uses) {
        foreach(var number in Places(uses).GroupBy(p => p.Number)) {
            Console.WriteLine($"\n{number.Key}: {number.Count()}");
            foreach(var p in number) Console.WriteLine($"  {p.What}  {p.Path}:{p.Line}");
        }
        Console.WriteLine("\nfeatures that name features (allowed)");
        foreach(var g in Within(uses).GroupBy(g => g.Key.From)) Console.WriteLine($"  {g.Key}: {string.Join(" ", g.Select(p => p.Key.To))}");
        var later = Pairs(uses.Where(u => !Class(u.From) && Of(u.From) > 0 && Of(u.To) > Of(u.From))).ToList();
        Console.WriteLine($"\nfiles of Plugin's that name a layer above the one they'll have: {later.Count} pairs, from {later.Select(l => l.Key.From).Distinct().Count()} files (\"report <file>\" shows them)");
    }

    public bool ReportOf(IReadOnlyList<Use> uses, IReadOnlySet<string> owners) {
        foreach(var owner in owners.Where(o => Of(o) > 0).Order()) Console.WriteLine($"\n{owner}: layer {Of(owner)}{(Class(owner) ? "" : ", not yet out of Plugin")}");
        var up = Pairs(uses.Where(u => owners.Contains(u.From) && Of(u.From) > 0 && Of(u.To) > Of(u.From))).ToList();
        Console.WriteLine($"\nnames a higher layer: {up.Count}");
        foreach(var g in up) Console.WriteLine($"  {Says(g)}  {g.First().Path}:{g.First().Line}");
        Console.WriteLine($"\nnames: {string.Join(" ", uses.Where(u => owners.Contains(u.From) && !owners.Contains(u.To)).Select(u => u.To).Distinct().Order())}");
        Console.WriteLine($"\nnamed by: {string.Join(" ", uses.Where(u => owners.Contains(u.To) && !owners.Contains(u.From)).Select(u => u.From).Distinct().Order())}");
        return owners.Any(o => Of(o) > 0);
    }
}
