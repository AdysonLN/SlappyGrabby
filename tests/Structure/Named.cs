using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>What the suites look up in the built plugin by its name: it has to be there still, or a suite stops in the middle, or says nothing.
/// Read from the suites' text: "fightOn|fight.on" is well if one of them leads somewhere. Which class a plain name is meant of isn't known, so
/// one that another class has too is found there. Names that aren't meant to be in it stand in othernames.txt.</summary>
internal static class Named {
    // (which of a call's arguments is the name. Those of Headless.cs, and .NET's own)
    private static readonly Dictionary<string, int> Asks = new() {
        ["Call"] = 0, ["Get"] = 0, ["Its"] = 0, ["Put"] = 0, ["Setting"] = 0, ["Kind"] = 0, ["New"] = 0, ["GetField"] = 0, ["GetMethod"] = 0, ["GetNestedType"] = 0, ["GetType"] = 0,
        ["Field"] = 1, ["Known"] = 1, ["Set"] = 1, ["HandValue"] = 1,
    };
    // (Headless looks for these in the plugin and the classes it lists as Homes, not everywhere)
    private static readonly HashSet<string> FromPlugin = ["Call", "Get", "Its", "Put", "[]"];
    private static readonly Regex Name = new(@"^[A-Za-z_]\w*([.+|][A-Za-z_]\w*)*$");

    public static List<(string Path, string Text)> Suites(string root) => Directory.GetFiles(Path.Combine(root, "tests"), "*.cs", SearchOption.AllDirectories)
        .Select(f => (Path: Path.GetRelativePath(Path.Combine(root, "tests"), f).Replace('\\', '/'), File: f))
        .Where(f => !f.Path.StartsWith("Structure/") && !f.Path.Contains("/obj/") && !f.Path.Contains("/bin/")).OrderBy(f => f.Path).Select(f => (f.Path, File.ReadAllText(f.File))).ToList();

    public static List<(string What, bool Ok, object? Saw)> Against(Seen seen, IReadOnlyList<(string Path, string Text)> suites, IEnumerable<string> others) {
        var types = new List<INamedTypeSymbol>();
        void Take(INamespaceOrTypeSymbol of) { foreach(var one in of.GetMembers().OfType<INamespaceOrTypeSymbol>()) { if(one is INamedTypeSymbol type) types.Add(type); Take(one); } }
        Take(seen.All.Assembly.GlobalNamespace);
        var byName = types.SelectMany(t => t.GetMembers().Concat(Handed(t))).Concat(types).ToLookup(m => m.Name);
        var trees = suites.Select(s => (s.Path, Root: CSharpSyntaxTree.ParseText(s.Text).GetRoot())).ToList();
        var homes = trees.SelectMany(t => t.Root.DescendantNodes().OfType<PropertyDeclarationSyntax>()).Where(p => p.Identifier.Text == "Homes").SelectMany(p => p.DescendantNodes().OfType<LiteralExpressionSyntax>()).Select(l => l.Token.ValueText).Append("Settings").ToHashSet();
        var said = new List<(string, bool, object?)>();
        var known = others.Select(l => l.Trim()).Where(l => l is not ("" or ['#', ..])).ToHashSet();
        var needed = new HashSet<string>();
        int asked = 0;
        foreach(var (path, root) in trees)
            foreach(var node in root.DescendantNodes()) {
                var (how, args) = node switch {
                    InvocationExpressionSyntax call => (call.Expression switch { IdentifierNameSyntax n => n.Identifier.Text, MemberAccessExpressionSyntax m => m.Name.Identifier.Text, MemberBindingExpressionSyntax b => b.Name.Identifier.Text, _ => "" }, call.ArgumentList.Arguments),
                    ElementAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "h" or "H" } } at when at.ArgumentList.Arguments.Count == 1 && at.Parent is AssignmentExpressionSyntax to && to.Left == at => ("[]", at.ArgumentList.Arguments),
                    _ => ("", default) };
                if(how == "" || how != "[]" && !Asks.ContainsKey(how) || args.ElementAtOrDefault(how == "[]" ? 0 : Asks[how])?.Expression is not LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal) continue;
                // (typeof: a suite can only name types of its own or of a library so)
                if((how.StartsWith("Get") ? node : args[0]).DescendantNodes().Any(n => n is TypeOfExpressionSyntax)) continue;
                var name = literal.Token.ValueText;
                if(how == "GetType") { if(!name.StartsWith("GrabbySlappy.")) continue; name = name["GrabbySlappy.".Length..]; }
                if(!Name.IsMatch(name)) continue;
                asked++;
                // (a suite's own helper of that name asks somebody else)
                var fromPlugin = FromPlugin.Contains(how) && node is not InvocationExpressionSyntax { Expression: IdentifierNameSyntax };
                if(name.Split('|').Any(way => Leads(way.Split('.', '+'), fromPlugin))) continue;
                needed.Add(name);
                if(!known.Contains(name)) said.Add(("a suite looks for a name the plugin hasn't got: was it renamed or moved into a class, write the new way (\"holds.slots\", or beside the old one, \"slots|holds.slots\"). Isn't it meant to be there, write it into othernames.txt (docs/refactor/testing.md, section 4)", false, $"{path}:{Counter.LineOf(node)} {name}"));
            }
        foreach(var gone in known.Except(needed).Order()) said.Add(("in othernames.txt, but no suite needs it there: take it off", false, gone));
        said.Add(("what the suites look up by name is there", said.Count == 0, $"{asked} looked up, {known.Count} not meant to be"));
        return said;

        bool Leads(string[] way, bool fromPlugin) {
            var at = byName[way[0]].Where(m => !fromPlugin || m is INamedTypeSymbol || homes.Contains(m.ContainingType.Name)).ToList();
            foreach(var part in way.Skip(1)) at = at.SelectMany(m => Within(m, part)).ToList();
            return at.Count > 0;
        }
        static IEnumerable<ISymbol> Within(ISymbol of, string part) {
            var type = of as ITypeSymbol ?? (of as IFieldSymbol)?.Type ?? (of as IPropertySymbol)?.Type ?? (of as IParameterSymbol)?.Type;
            for(var t = type; t != null; t = t.BaseType) foreach(var m in t.GetMembers(part).Concat(Handed(t).Where(p => p.Name == part))) yield return m;
        }
        // (what a primary constructor is handed is kept under its name)
        static IEnumerable<ISymbol> Handed(ITypeSymbol type) => type is INamedTypeSymbol named ? named.InstanceConstructors.Where(c => c.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax)).SelectMany(c => c.Parameters) : [];
    }
}
