using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>The lists as source/Frame.cs makes them (MakeFrameLists), and what runs them (Frames.cs), read from their text: the plugin can't run without the game.</summary>
internal sealed class Order {
    internal sealed record Step(string Name, string Run, string? Failed);
    internal sealed record Steps_(string Name, bool Rests, IReadOnlyList<Step> Steps);

    private readonly SyntaxNode[] roots;
    internal readonly IReadOnlyList<Steps_> Lists;

    internal Order(params string[] texts) {
        roots = texts.Select(text => CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview)).GetRoot()).ToArray();
        var made = Node("MakeFrameLists").DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Single(o => o.Type.ToString() == "FrameLists");
        Lists = made.ArgumentList!.Arguments.Select(list => {
            var parts = ((InvocationExpressionSyntax)list.Expression).ArgumentList.Arguments;
            return new Steps_(list.NameColon!.Name.ToString(), parts[1].ToString() == "true", parts.Skip(2).Select(p => {
                var step = ((BaseObjectCreationExpressionSyntax)p.Expression).ArgumentList!.Arguments;
                var name = step[0].Expression is LiteralExpressionSyntax literal ? literal.Token.ValueText : Const(step[0].ToString().Split('.')[^1]);
                return new Step(name, Plain(step[1]), step.Count > 2 ? Plain(step[2]) : null);
            }).ToList());
        }).ToList();
    }

    internal IEnumerable<string> Lines() {
        yield return "# What we do in a frame, in order: list | step | what it runs | what cleans up when that threw.";
        yield return "# Written by \"dotnet run --project tests/FrameSteps -- write\", only when the order is meant to change.";
        foreach(var list in Lists) foreach(var step in list.Steps) yield return $"{list.Name} | {step.Name} | {step.Run}{(step.Failed == null ? "" : $" | {step.Failed}")}";
    }

    internal string Const(string name) => roots.SelectMany(r => r.DescendantNodes()).OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.Text == name).Initializer!.Value is LiteralExpressionSyntax text
        ? text.Token.ValueText : throw new InvalidOperationException($"{name} is no plain text");

    internal string Method(string name) => Plain(Node(name));

    /// <summary>In OnRender: the first original is what the early return gives back; the other stands on its own in a try without a catch.</summary>
    internal bool OriginalAlwaysRuns(out string why) {
        var calls = Node("OnRender").DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => (i.Expression is PostfixUnaryExpressionSyntax known ? known.Operand : i.Expression) is MemberAccessExpressionSyntax { Name.Identifier.Text: "Original" }).ToList();
        why = $"{calls.Count} calls of it";
        if(calls.Count != 2) return false;
        why = "the early way out doesn't return it";
        if(calls[0].Parent is not ReturnStatementSyntax { Parent: IfStatementSyntax }) return false;
        why = "the other isn't a statement of its own right in the try";
        if(calls[1].FirstAncestorOrSelf<StatementSyntax>() is not LocalDeclarationStatementSyntax { Parent: BlockSyntax { Parent: TryStatementSyntax guard } block } call || guard.Parent?.Parent is not MethodDeclarationSyntax) return false;
        why = "it's inside a catch: an error of the game's would be swallowed";
        if(guard.Catches.Count > 0) return false;
        // (before it, nothing that could leave)
        why = "something before it can return or throw";
        return !block.Statements.TakeWhile(s => s != call).Any(s => s.DescendantNodesAndSelf().Any(n => n is ReturnStatementSyntax or ThrowStatementSyntax or ThrowExpressionSyntax));
    }

    private MethodDeclarationSyntax Node(string name) => roots.SelectMany(r => r.DescendantNodes()).OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == name);

    // (without comments and line breaks)
    private static string Plain(SyntaxNode node) => string.Join(' ', node.DescendantTokens().Select(t => t.Text)).Replace(" ( ", "(").Replace("( ", "(").Replace(" )", ")").Replace(" . ", ".").Replace(" ;", ";").Replace(" ,", ",").Replace(" ?.", "?.");
}
