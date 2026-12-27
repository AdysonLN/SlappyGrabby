using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>A method that looks as if it works out how a body reaches, bends, looks or stands, and by what one can tell.</summary>
internal sealed record Solving(string Path, int Line, string Name, string Signs);

// What works out a pose belongs to APE, so that there is one arm, one back and one head for all plugins. Known by its sums, whatever it's called:
// - lengths: how far a joint is open, or where it is, from three lengths (the law of cosines: a * a + b * b - c * c, divided)
// - bone: a live bone turned (RotateSubtree) by a turn worked out in the same method, from two directions or an angle
// - toward: an angle out of an arc cosine or sine, and a turn made of it about an axis: something is turned toward something
// - tries: a loop that makes turns, or says what each way costs, and keeps the best
// - closer: a loop that turns something on from how it was, and measures how far it still is
// - halving: a loop that halves what lies between two bounds
// All but the first two only where the method names a part of a body: a glass is tipped by the same sums.
// Read from the text, without the compiler, so it can be asked of any commit and of any folder.
internal static class Solvers {
    private static readonly HashSet<string> Parts = ["elbow", "wrist", "shoulder", "knee", "hip", "hips", "ankle", "thigh", "shin", "calf", "forearm", "fore", "neck", "head", "spine", "chest", "waist", "pelvis", "foot", "feet", "hand",
        "arm", "leg", "legs", "arms", "hands", "collar", "torso", "back", "palm", "finger", "fingers", "thumb", "limb", "joint"];
    private static readonly Regex Priced = new("^(Cost|Strain)s?$", RegexOptions.IgnoreCase);
    private static readonly Regex Words = new("[A-Z]?[a-z]+|[A-Z]+(?![a-z])");

    public static List<Solving> All(IEnumerable<(string Path, SyntaxTree Tree)> files) {
        var all = new List<Solving>();
        foreach(var (path, tree) in files)
            foreach(var member in tree.GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>()) {
                if(member is BaseTypeDeclarationSyntax or BaseNamespaceDeclarationSyntax or DelegateDeclarationSyntax) continue;
                var signs = Signs(member).ToList();
                if(signs.Count > 0) all.Add(new(path, Counter.LineOf(member), NameOf(member), string.Join(", ", signs)));
            }
        return all;
    }

    /// <summary>What a reason in solvers.txt begins with when its methods belong to APE and nobody has moved them yet: no new one goes there.</summary>
    internal const string ToGo = "still to go to APE";
    private const string Instead = "How a body reaches, bends, looks or stands is worked out by APE, once for all: ask it (Ape/Ape/Posing: ArmPlacer for arms and hands, ElbowSolver, BodyReach for back, hips and legs, HeadSolver for head and eyes, HandShapes for fingers), "
        + "and if it can't do that yet, add it there and move the pin. Isn't it about a body's joints: name it in solvers.txt under what it is, with \"# why\" (docs/refactor/architecture.md, section 7, rule 16)";

    /// <summary>What was found against solvers.txt: a new one fails, one that's gone is told.</summary>
    public static List<(string What, bool Ok, object? Saw)> Against(IEnumerable<string> lines, IReadOnlyList<Solving> found) {
        var said = new List<(string, bool, object?)>();
        var listed = Listed.Read(lines, said);
        foreach(var one in found.Where(f => !listed.Any(e => e.Name == f.Name))) said.Add(($"a solver in the plugin. {Instead}", false, $"{one.Path}:{one.Line} {one.Name} (by its {one.Signs})"));
        said.Add(("solvers in the plugin", said.Count == 0, string.Join(", ", listed.GroupBy(e => e.Reason).Select(g => $"{g.Count(e => found.Any(f => f.Name == e.Name))} {g.Key}"))));
        if(listed.Count(e => !found.Any(f => f.Name == e.Name)) is var gone && gone > 0) said.Add(("solvers.txt", true, $"{gone} of its lines are gone from source, below its limit: take them off with \"lower\""));
        return said;
    }

    public static List<string> Lowered(IEnumerable<string> lines, IReadOnlyList<Solving> found) => Listed.Lowered(lines, e => found.Any(f => f.Name == e.Name) ? 1 : 0);

    private static string NameOf(MemberDeclarationSyntax member) => string.Join(".", member.Ancestors().OfType<BaseTypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text).Append(member switch {
        MethodDeclarationSyntax m => m.Identifier.Text, PropertyDeclarationSyntax p => p.Identifier.Text, BaseFieldDeclarationSyntax f => f.Declaration.Variables[0].Identifier.Text,
        ConstructorDeclarationSyntax => "(constructor)", _ => member.Kind().ToString() }));

    private static IEnumerable<string> Signs(MemberDeclarationSyntax member) {
        var nodes = member.DescendantNodes().ToList();
        if(nodes.OfType<BinaryExpressionSyntax>().Any(FromLengths)) yield return "lengths";
        if(nodes.Any(n => Called(n) == "RotateSubtree") && (nodes.Any(n => Called(n) == "FromTo") || nodes.Any(n => IsArc(n) || Called(n) == "Atan2") && nodes.Any(IsTurnMade))) yield return "bone";
        if(!(member is MethodDeclarationSyntax named && OfABody(named.Identifier)) && !nodes.OfType<SimpleNameSyntax>().Select(n => n.Identifier).Concat(nodes.OfType<ParameterSyntax>().Select(p => p.Identifier)).Concat(nodes.OfType<VariableDeclaratorSyntax>().Select(v => v.Identifier)).Any(OfABody)) yield break;
        if(nodes.Any(IsArc) && nodes.Any(IsTurnMade)) yield return "toward";
        var loops = nodes.Where(n => n is ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax or CommonForEachStatementSyntax).Select(l => l.DescendantNodes().ToList()).ToList();
        if(loops.Any(l => l.Any(n => IsTurnMade(n) || n is SimpleNameSyntax { Identifier.Text: var name } && Priced.IsMatch(name)) && KeepsBest(l))) yield return "tries";
        if(loops.Any(l => l.Any(TurnsOn) && l.Any(IsMeasured))) yield return "closer";
        if(loops.Any(l => l.OfType<VariableDeclaratorSyntax>().Any(v => Halves(v, l)) || l.OfType<AssignmentExpressionSyntax>().Any(IsHalved))) yield return "halving";
    }

    private static bool OfABody(SyntaxToken name) => Words.Matches(name.Text).Any(w => Parts.Contains(w.Value.ToLowerInvariant()));
    private static string Called(SyntaxNode node) => node is InvocationExpressionSyntax call ? call.Expression switch { MemberAccessExpressionSyntax m => m.Name.Identifier.Text, SimpleNameSyntax n => n.Identifier.Text, _ => "" } : "";
    private static bool IsArc(SyntaxNode node) => Called(node) is "Acos" or "Asin";
    private static bool IsTurnMade(SyntaxNode node) => Called(node) is "CreateFromAxisAngle" or "CreateFromYawPitchRoll" or "FromTo";
    private static bool IsMeasured(SyntaxNode node) => Called(node) is "Distance" or "DistanceSquared" or "Length" or "LengthSquared";

    private static ExpressionSyntax Bare(ExpressionSyntax e) { while(e is ParenthesizedExpressionSyntax p) e = p.Expression; return e; }

    /// <summary>Three squares or more, some taken off, and the whole divided.</summary>
    private static bool FromLengths(BinaryExpressionSyntax divided) {
        if(!divided.IsKind(SyntaxKind.DivideExpression)) return false;
        int more = 0, less = 0;
        void Count(ExpressionSyntax e, bool plus) {
            e = Bare(e);
            if(e is BinaryExpressionSyntax sum && sum.Kind() is SyntaxKind.AddExpression or SyntaxKind.SubtractExpression) { Count(sum.Left, plus); Count(sum.Right, sum.IsKind(SyntaxKind.AddExpression) == plus); }
            else if(IsSquare(e)) { if(plus) more++; else less++; }
        }
        Count(divided.Left, true);
        return more > 0 && less > 0 && more + less >= 3;
    }

    private static bool IsSquare(ExpressionSyntax e) => e is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.MultiplyExpression } by && by.Left.ToString() == by.Right.ToString()
        || Called(e) is "LengthSquared" or "DistanceSquared" || Called(e) == "Pow" && ((InvocationExpressionSyntax)e).ArgumentList.Arguments is [_, { Expression: LiteralExpressionSyntax { Token.ValueText: "2" } }];

    /// <summary>"if(cost &lt; best) best = cost", in whichever order, or past a "continue" for the others.</summary>
    private static bool KeepsBest(List<SyntaxNode> loop) => loop.OfType<BinaryExpressionSyntax>().Where(c => c.Kind() is SyntaxKind.LessThanExpression or SyntaxKind.GreaterThanExpression or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanOrEqualExpression)
        .Any(c => loop.OfType<AssignmentExpressionSyntax>().Any(set => Is(set, c.Left, c.Right) || Is(set, c.Right, c.Left)));
    private static bool Is(AssignmentExpressionSyntax set, ExpressionSyntax to, ExpressionSyntax from) => set.Left is TupleExpressionSyntax many && Bare(set.Right) is TupleExpressionSyntax values
        ? many.Arguments.Zip(values.Arguments).Any(p => p.First.ToString() == to.ToString() && p.Second.ToString() == from.ToString())
        : set.Left.ToString() == to.ToString() && set.Right.ToString() == from.ToString();

    /// <summary>A turn made on from itself: turn = by * turn, turn *= by.</summary>
    private static bool TurnsOn(SyntaxNode node) => node is AssignmentExpressionSyntax set && (set.IsKind(SyntaxKind.MultiplyAssignmentExpression) || set.IsKind(SyntaxKind.SimpleAssignmentExpression) && set.Right.DescendantNodesAndSelf().OfType<ExpressionSyntax>().Any(e => e.ToString() == set.Left.ToString()))
        && set.Right.DescendantNodesAndSelf().Any(n => IsTurnMade(n) || Called(n) is "Slerp" or "Normalize" && n.DescendantNodes().Any(w => w is IdentifierNameSyntax { Identifier.Text: "Quaternion" }));

    private static bool IsHalved(AssignmentExpressionSyntax set) => set.IsKind(SyntaxKind.MultiplyAssignmentExpression) && set.Right.ToString() is ".5f" or "0.5f" || set.IsKind(SyntaxKind.DivideAssignmentExpression) && set.Right.ToString() is "2" or "2f";

    private static bool Halves(VariableDeclaratorSyntax middle, List<SyntaxNode> loop) {
        if(middle.Initializer?.Value is not BinaryExpressionSyntax half || half.Kind() is not (SyntaxKind.DivideExpression or SyntaxKind.MultiplyExpression) || !(half.Right.ToString() is "2" or "2f" or ".5f" or "0.5f") || Bare(half.Left) is not BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } ends) return false;
        return loop.OfType<AssignmentExpressionSyntax>().Where(s => s.Right.ToString() == middle.Identifier.Text).Select(s => s.Left.ToString()).ToHashSet().IsSupersetOf([ends.Left.ToString(), ends.Right.ToString()]);
    }
}
