using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

// Whether a move was only a move: each method, field, property and type by its name, before and after, wherever it is
// now. Where it stands, spaces and line ends don't count; comments do. Two things a class taken out of Plugin can't do
// without are only named, not shown: another access keyword (private to internal), and "old." in front of what's still
// Plugin's. A type whose full name changed is always shown, even word for word the same: the settings file holds
// some by namespace and nesting.
// It doesn't see: usings and what else stands outside of a type, and the order of fields, which matters where one is
// made from another.
internal static class Moved {
    internal sealed record Result(List<string> Lines, int Shown);

    /// <param name="Text">as written, comments with it, without spaces</param>
    /// <param name="Open">the same without its access keyword</param>
    /// <param name="Bare">and without "old."</param>
    /// <param name="Full">a type's name with its namespace and the types around it, nothing for the others</param>
    private sealed record Member(string Name, string Type, string Full, string Signature, string At, string Text, string Open, string Bare, string[] Written) {
        public string Place => $"{Type}.{Name}{Signature}";
        public string Shown => Type.Length == 0 ? Name : $"{Type}.{Name}";
    }

    public static Dictionary<string, string> At(string root, string commit) {
        using var git = Program.Start(root, "git", "archive", "--format=tar", commit, "source");
        var files = new Dictionary<string, string>();
        try {
            using var tar = new TarReader(git.StandardOutput.BaseStream, leaveOpen: true);
            while(tar.GetNextEntry() is { } entry) if(entry.Name.EndsWith(".cs") && entry.DataStream is { } data) files[entry.Name] = Read(data);
        } catch(EndOfStreamException) { }   // (git had nothing to give: its exit code says so)
        git.StandardOutput.BaseStream.CopyTo(Stream.Null);
        git.WaitForExit();
        if(git.ExitCode != 0 || files.Count == 0) throw new StructureException($"no source at {commit}");
        return files;
    }

    public static Dictionary<string, string> OnDisk(string root) => InFolder(Path.Combine(root, "source"), "source/");

    public static Dictionary<string, string> InFolder(string folder, string before = "") {
        var files = new Dictionary<string, string>();
        foreach(var path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)) {
            var name = before + Path.GetRelativePath(folder, path).Replace('\\', '/');
            if(name.StartsWith(before + "obj/") || name.StartsWith(before + "bin/")) continue;
            using var file = File.OpenRead(path);
            files[name] = Read(file);
        }
        return files;
    }

    private static string Read(Stream from) {
        using var reader = new StreamReader(from);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    public static Result Compare(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after) {
        List<Member> was = Members(before), now = Members(after);
        HashSet<string> placesWas = was.Select(m => m.Place).ToHashSet(), placesNow = now.Select(m => m.Place).ToHashSet();
        ILookup<string, Member> wasByName = was.ToLookup(m => m.Name), nowByName = now.ToLookup(m => m.Name);
        List<string> lines = new(), access = new(), old = new();
        int stayed = 0, moved = 0, shown = 0;
        foreach(var name in was.Concat(now).Select(m => m.Name).Distinct().Order(StringComparer.Ordinal).ToList()) {
            List<Member> left = wasByName[name].ToList(), right = nowByName[name].ToList();
            void Pair(Func<Member, Member, bool> fits, Action<Member, Member> then) {
                foreach(var a in left.ToArray()) {
                    if(right.FindIndex(b => fits(a, b)) is var at && at < 0) continue;
                    var b = right[at];
                    left.Remove(a);
                    right.RemoveAt(at);
                    then(a, b);
                }
            }
            void Whereto(Member a, Member b) {
                if(a.Full != b.Full) {
                    shown++;
                    lines.Add($"another full name  {a.Full}  {a.At}  is now {b.Full}  {b.At}");
                }
                // (the two classes both have one of this name, and had before: whoever calls it gets the other's now)
                else if(a.Place != b.Place && placesNow.Contains(a.Place) && placesWas.Contains(b.Place)) {
                    shown++;
                    lines.Add($"changed places  {a.Shown}  {a.At}  is now {b.Shown}  {b.At}");
                }
            }
            Pair((a, b) => a.Place == b.Place && a.Text == b.Text, (a, b) => { if(FileOf(a) == FileOf(b)) stayed++; else moved++; Whereto(a, b); });
            Pair((a, b) => a.Text == b.Text, (a, b) => { moved++; Whereto(a, b); });
            Pair((a, b) => a.Place == b.Place && a.Open == b.Open, (a, b) => { access.Add(b.Shown); Whereto(a, b); });
            Pair((a, b) => a.Open == b.Open, (a, b) => { access.Add(b.Shown); Whereto(a, b); });
            Pair((a, b) => a.Bare == b.Bare, (a, b) => { old.Add(b.Shown); Whereto(a, b); });
            void Changed(Member a, Member b) {
                shown++;
                lines.Add($"changed  {a.Shown}  {a.At}{(a.Shown == b.Shown ? "" : $"  is now {b.Shown}")}  {b.At}");
                lines.AddRange(Difference(a.Written, b.Written).Select(l => "    " + l));
                if(a.Full != b.Full) lines.Add($"    another full name: {a.Full} is now {b.Full}");
            }
            Pair((a, b) => a.Place == b.Place, Changed);
            Pair((a, b) => a.Type == b.Type, Changed);
            Pair((_, _) => true, Changed);
            foreach(var a in left) { shown++; lines.Add($"gone  {a.Shown}  {a.At}  ({a.Written.Length} lines)"); }
            foreach(var b in right) { shown++; lines.Add($"new  {b.Shown}  {b.At}  ({b.Written.Length} lines)"); }
        }
        void Only(string what, List<string> names) {
            if(names.Count > 0) lines.Add($"only {what}: {names.Count}  ({string.Join(", ", names.Take(20))}{(names.Count > 20 ? " and more" : "")})");
        }
        Only("the access keyword", access);
        Only("\"old.\", or that and the access keyword", old);
        lines.Add($"{shown} shown. Word for word as they were: {stayed} in their file, {moved} in another file or class");
        return new(lines, shown);
    }

    private static string FileOf(Member m) => m.At[..m.At.LastIndexOf(':')];

    private static List<Member> Members(IReadOnlyDictionary<string, string> files) {
        var members = new List<Member>();
        var parts = new HashSet<(string, string)>();
        foreach(var (path, text) in files.OrderBy(f => f.Key, StringComparer.Ordinal)) {
            var tree = CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview), path);
            void Into(SyntaxList<MemberDeclarationSyntax> list, string space, string type) {
                foreach(var m in list) {
                    if(m is BaseNamespaceDeclarationSyntax n) { Into(n.Members, $"{space}{n.Name}.", type); continue; }
                    var member = Of(m, space, type, path);
                    // (a class in parts says the same first line in each)
                    if(m is not TypeDeclarationSyntax t || !t.Modifiers.Any(SyntaxKind.PartialKeyword) || parts.Add((member.Full, member.Text))) members.Add(member);
                    if(m is TypeDeclarationSyntax inner) Into(inner.Members, space, member.Shown);
                }
            }
            Into(tree.GetCompilationUnitRoot().Members, "", "");
        }
        return members;
    }

    private static Member Of(MemberDeclarationSyntax m, string space, string type, string path) {
        var (name, signature) = m switch {
            MethodDeclarationSyntax x => (x.Identifier.Text, Types(x.ParameterList)),
            ConstructorDeclarationSyntax x => (x.Identifier.Text + (x.Modifiers.Any(SyntaxKind.StaticKeyword) ? " (static constructor)" : " (constructor)"), Types(x.ParameterList)),
            DestructorDeclarationSyntax x => ("~" + x.Identifier.Text, ""),
            OperatorDeclarationSyntax x => ("operator " + x.OperatorToken.Text, Types(x.ParameterList)),
            ConversionOperatorDeclarationSyntax x => ("operator " + x.Type, Types(x.ParameterList)),
            IndexerDeclarationSyntax x => ("this[]", Types(x.ParameterList)),
            PropertyDeclarationSyntax x => (x.Identifier.Text, ""),
            EventDeclarationSyntax x => (x.Identifier.Text, ""),
            BaseFieldDeclarationSyntax x => (string.Join(", ", x.Declaration.Variables.Select(v => v.Identifier.Text)), ""),
            TypeDeclarationSyntax x => (x.Identifier.Text + (x.TypeParameterList is { } p ? $"<{p.Parameters.Count}>" : ""), ""),
            BaseTypeDeclarationSyntax x => (x.Identifier.Text, ""),
            DelegateDeclarationSyntax x => (x.Identifier.Text, ""),
            _ => (m.Kind().ToString(), ""),
        };
        var mayOld = !Counter.InPlugin(m);
        List<string> text = new(), open = new(), bare = new();
        // (a type: only what it says of itself, its members come on their own)
        var tokens = m is TypeDeclarationSyntax t ? m.ChildNodesAndTokens().Where(c => c.AsNode() is not MemberDeclarationSyntax || !t.Members.Contains((MemberDeclarationSyntax)c.AsNode()!)).SelectMany(c => c.AsNode()?.DescendantTokens() ?? [c.AsToken()]) : m.DescendantTokens();
        foreach(var token in tokens) {
            foreach(var said in Said(token.LeadingTrivia)) { text.Add(said); open.Add(said); bare.Add(said); }
            var word = token.Text;
            text.Add(word);
            var access = token.Parent == m && token.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.PrivateKeyword or SyntaxKind.ProtectedKeyword or SyntaxKind.InternalKeyword;
            if(!access) open.Add(word);
            if(!access && !(mayOld && IsOld(token))) bare.Add(word);
            foreach(var said in Said(token.TrailingTrivia)) { text.Add(said); open.Add(said); bare.Add(said); }
        }
        var line = m.SyntaxTree.GetLineSpan(m.Span).StartLinePosition.Line + 1;
        var written = m is TypeDeclarationSyntax ? [string.Join(' ', text)] : m.ToFullString().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        var full = m is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax ? space + (type.Length == 0 ? name : $"{type}.{name}") : "";
        return new(name, type, full, signature, $"{path}:{line}", string.Join('\n', text), string.Join('\n', open), string.Join('\n', bare), written);
    }

    private static string Types(BaseParameterListSyntax list) => $"({string.Join(", ", list.Parameters.Select(p => $"{p.Modifiers} {p.Type}".Trim()))})";

    private static bool IsOld(SyntaxToken token) => token.Parent switch {
        IdentifierNameSyntax { Identifier.Text: "old", Parent: MemberAccessExpressionSyntax of } name => of.Expression == name,
        MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "old" } } of => token == of.OperatorToken,
        _ => false,
    };

    /// <summary>The comments, and what stands between #if and #endif.</summary>
    private static IEnumerable<string> Said(SyntaxTriviaList trivia) =>
        trivia.Where(t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia)).Select(t => Regex.Replace(t.ToFullString(), @"\s+", " ").Trim());

    /// <summary>The lines that differ, "-" as they were and "+" as they are.</summary>
    private static IEnumerable<string> Difference(string[] a, string[] b) {
        var common = new int[a.Length + 1, b.Length + 1];
        for(int i = a.Length - 1; i >= 0; i--) for(int j = b.Length - 1; j >= 0; j--) common[i, j] = a[i] == b[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
        for(int i = 0, j = 0; i < a.Length || j < b.Length;) {
            if(i < a.Length && j < b.Length && a[i] == b[j]) { i++; j++; }
            else if(j >= b.Length || (i < a.Length && common[i + 1, j] >= common[i, j + 1])) yield return "- " + a[i++];
            else yield return "+ " + b[j++];
        }
    }
}
