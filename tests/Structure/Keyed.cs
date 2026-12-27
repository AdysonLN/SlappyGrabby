using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>What's kept by an address: a dictionary or a set with one in its key, or a type of ours that keeps something so.</summary>
/// <param name="Made">Made with ByAddress, for good: dropped once whoever was there has gone.</param>
internal sealed record KeptBy(string Path, int Line, string Name, string Type, bool Made);

/// <summary>Every field kept by an address is made with ByAddress (source/ByAddress.cs), or named in byaddress.txt under a reason.</summary>
internal static class Keyed {
    public static List<KeptBy> All(Seen seen) {
        var all = new List<KeptBy>();
        foreach(var (path, tree) in seen.Own) {
            var model = seen.All.GetSemanticModel(tree);
            foreach(var node in tree.GetRoot().DescendantNodes()) {
                var (symbol, made) = node switch {
                    VariableDeclaratorSyntax { Parent.Parent: FieldDeclarationSyntax } f => (model.GetDeclaredSymbol(f), f.Initializer?.Value),
                    // (only one that keeps it itself: it has a field)
                    PropertyDeclarationSyntax { ExpressionBody: null } p when p.AccessorList!.Accessors.All(a => a.Body == null && a.ExpressionBody == null) => (model.GetDeclaredSymbol(p), p.Initializer?.Value),
                    _ => ((ISymbol?)null, (ExpressionSyntax?)null) };
                var type = (symbol as IFieldSymbol)?.Type ?? (symbol as IPropertySymbol)?.Type;
                while(type is IArrayTypeSymbol many) type = many.ElementType;
                if(symbol == null || type is not INamedTypeSymbol { IsGenericType: true } kept || !ByKey(kept) || !HasAddress(kept.TypeArguments[0])) continue;
                // (another put in its place later wouldn't be)
                var by = symbol is IFieldSymbol { IsReadOnly: true } or IPropertySymbol { SetMethod: null } && made is InvocationExpressionSyntax call && model.GetSymbolInfo(call).Symbol is IMethodSymbol { ContainingType: { Name: "ByAddress", ContainingNamespace.Name: "GrabbySlappy" } };
                all.Add(new(path, tree.GetLineSpan(node.Span).StartLinePosition.Line + 1, $"{symbol.ContainingType.Name}.{symbol.Name}", kept.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), by));
            }
        }
        return all;
    }

    // (a list or a queue isn't looked in by an address; a class of ours might be, whatever it's called)
    private static bool ByKey(INamedTypeSymbol type) => type.Name.EndsWith("Dictionary") || type.Name.EndsWith("Set") || type.TypeKind == TypeKind.Class && Ours(type);
    private static bool Ours(ISymbol type) => type.ContainingNamespace.ToDisplayString().StartsWith("GrabbySlappy");

    private static bool HasAddress(ITypeSymbol key) => key.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr
        || key is INamedTypeSymbol { IsTupleType: true } tuple && tuple.TupleElements.Any(e => HasAddress(e.Type))
        || key is INamedTypeSymbol { IsValueType: true, EnumUnderlyingType: null } own && Ours(own) && own.GetMembers().OfType<IFieldSymbol>().Any(f => !f.IsStatic && HasAddress(f.Type));

    /// <summary>The fields against the list: a reason, ending in ":", and under it, further in, the fields it's for.</summary>
    public static List<(string What, bool Ok, object? Saw)> Against(IEnumerable<string> lines, IReadOnlyList<KeptBy> fields) {
        var said = new List<(string, bool, object?)>();
        var listed = new HashSet<string>();
        string? reason = null;
        foreach(var line in lines) {
            if(line.Trim() is "" or ['#', ..]) continue;
            if(!char.IsWhiteSpace(line[0])) {
                reason = line.EndsWith(':') && line.Length > 10 ? line : null;
                if(reason == null) said.Add(("a reason ends in \":\", and the fields it's for stand under it, further in", false, line));
                continue;
            }
            var name = line.Trim();
            if(reason == null) said.Add(("a field under no reason: put it under the one that's true of it, or write a new one", false, name));
            if(!listed.Add(name)) { said.Add(("a field listed twice: take one of them off", false, name)); continue; }
            var there = fields.Where(f => f.Name == name).ToList();
            if(there.Count == 0) said.Add(("listed, but nothing's kept by address there: take it off the list", false, name));
            else if(there.All(f => f.Made)) said.Add(("listed, but made with ByAddress: take it off the list", false, name));
        }
        foreach(var f in fields.Where(f => !f.Made && !listed.Contains(f.Name)))
            said.Add(("kept by an address, and nobody drops it once they've gone: make it with ByAddress.Map or ByAddress.Set, or say why not in byaddress.txt (docs/architecture/core.md, What is kept by address)", false, $"{f.Path}:{f.Line} {f.Name}"));
        said.Add(("what's kept by an address", said.Count == 0, $"{fields.Count(f => f.Made)} dropped with who was there, {listed.Count} listed with a reason"));
        return said;
    }
}
