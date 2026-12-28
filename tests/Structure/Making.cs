using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>A constructor gives each field its value once, and hands on none that has no value yet. (What a function handed over asks later
/// isn't looked at, nor what a method called there does.)</summary>
internal static class Making {
    public static List<(string What, bool Ok, object? Saw)> Against(Seen seen) {
        var said = new List<(string, bool, object?)>();
        int looked = 0;
        foreach(var (path, tree) in seen.Own) {
            var model = seen.All.GetSemanticModel(tree);
            foreach(var made in tree.GetRoot().DescendantNodes().OfType<ConstructorDeclarationSyntax>().Where(c => c.Body != null && !c.Modifiers.Any(SyntaxKind.StaticKeyword))) {
                looked++;
                var type = model.GetDeclaredSymbol(made)!.ContainingType;
                var nodes = made.Body!.DescendantNodes(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)).ToList();
                // (by itself or as "this."; another one's of the same class isn't its own)
                ISymbol? Own(ExpressionSyntax e) => e is IdentifierNameSyntax or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax }
                    && model.GetSymbolInfo(e).Symbol is IFieldSymbol or IPropertySymbol && model.GetSymbolInfo(e).Symbol is { IsStatic: false } s && SymbolEqualityComparer.Default.Equals(s.ContainingType, type) ? s : null;
                var given = new Dictionary<ISymbol, AssignmentExpressionSyntax>(SymbolEqualityComparer.Default);
                foreach(var set in nodes.OfType<AssignmentExpressionSyntax>().Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && Always(a, made.Body))) {
                    if(Own(set.Left) is not { } field) continue;
                    // (worked out from what it had: meant)
                    if(!given.TryAdd(field, set) && !set.Right.DescendantNodesAndSelf().OfType<ExpressionSyntax>().Any(e => SymbolEqualityComparer.Default.Equals(Own(e), field))) said.Add(("a field given a value twice in a constructor: what was made with the first one keeps that. Give it once, before anything is made with it (docs/architecture/core.md, How the plugin is made)", false, $"{path}:{Counter.LineOf(set)} {field.Name}, first in line {Counter.LineOf(given[field])}"));
                }
                foreach(var name in nodes.OfType<IdentifierNameSyntax>()) {
                    var whole = name.Parent is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } own ? own : (ExpressionSyntax)name;
                    if(whole.Parent is AssignmentExpressionSyntax to && to.Left == whole || whole.Parent is ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.OutKeyword } || name.Ancestors().Any(a => a is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } })) continue;
                    if(Own(whole) is { } field && given.TryGetValue(field, out var first) && name.SpanStart < first.Span.End && !HasOne(field))
                        said.Add(("a field used in a constructor before it has a value: give it that further up, or hand over a function that asks for it later (docs/architecture/core.md, How the plugin is made)", false, $"{path}:{Counter.LineOf(name)} {field.Name}, given one in line {Counter.LineOf(first)}"));
                }
            }
        }
        said.Add(("constructors give each field one value, before it's used", said.Count == 0, $"{looked} constructors"));
        return said;
    }

    // (not in an if, a loop or a catch: there it may be another value on purpose)
    private static bool Always(SyntaxNode node, BlockSyntax body) => node.Ancestors().TakeWhile(a => a != body).All(a => a is BlockSyntax or ExpressionStatementSyntax or UnsafeStatementSyntax or TryStatementSyntax or AssignmentExpressionSyntax or ArgumentSyntax or ArgumentListSyntax or InvocationExpressionSyntax);

    private static bool HasOne(ISymbol field) => field.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is VariableDeclaratorSyntax { Initializer: not null } or PropertyDeclarationSyntax { Initializer: not null } or PropertyDeclarationSyntax { ExpressionBody: not null });
}
