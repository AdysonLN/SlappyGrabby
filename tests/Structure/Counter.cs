using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GrabbySlappy.Tests;

/// <summary>Source as the compiler sees it: its own files (their paths from the source folder on), and all of it together.</summary>
internal sealed record Seen(CSharpCompilation All, IReadOnlyList<(string Path, SyntaxTree Tree)> Own);

/// <summary>One number, and which files it comes from.</summary>
internal sealed record Counted(string Name, IReadOnlyDictionary<string, int> Files) {
    public int Total => Files.Values.Sum();
}

// The numbers that may only fall:
// - Plugin fields: what the class Plugin keeps, static or not, properties and events that keep something included, consts not
// - Plugin fields used in other files: those of them another file than their own names
// - partial files: files with a part of the class Plugin, without source/Forward; those are the next one
// - HookFromAddress: hooks made, by any of Dalamud's HookFrom... Only their owner makes them
// - Task.Run: only Background.cs begins one
// - characters made or deleted: the game's calls for it, CreateBattleCharacter and DeleteObjectByIndex
// - things in the world made or destroyed: the same for what has no character to it (a loose model, a light): Create, CleanupRender and
//   Dtor of the game's Graphics.Scene
// - casts of an address: a number, void* or byte* cast to a pointer to one of the game's own structs (FFXIVClientStructs)
// - uses of old.: what a class taken out of Plugin still asks of it, under whatever name it has it
// - static members of Plugin used outside it: what it asks of the class itself, each time it's named: a field, a property, a method, a const. By the
//   name alone too (Globals.cs lets every file). Types that stand in Plugin aren't counted
internal static class Counter {
    public static Seen Source(string root) {
        var dir = Path.Combine(root, "source");
        // (asks for the compiler's command line, without running it: the same files, references and switches as the build's)
        using var build = Program.Start(root, "dotnet", "msbuild", Path.Combine(dir, "GrabbySlappy.csproj"), "-t:Compile", "-p:Configuration=Debug", "-p:ProvideCommandLineArgs=true",
            "-p:SkipCompilerExecution=true", "-p:BuildProjectReferences=false", "-p:NonExistentFile=__force__", "-getItem:CscCommandLineArgs");
        var said = build.StandardOutput.ReadToEnd();
        build.WaitForExit();
        if(build.ExitCode != 0) throw new StructureException($"{said}\nno command line for source: build it in Debug first");
        var line = JsonDocument.Parse(said).RootElement.GetProperty("Items").GetProperty("CscCommandLineArgs").EnumerateArray().Select(e => e.GetProperty("Identity").GetString()!).ToArray();
        if(line.Length == 0) throw new StructureException("an empty command line for source");
        var parsed = CSharpCommandLineParser.Default.Parse(line, dir, null);
        var trees = parsed.SourceFiles.Select(f => (Path: Path.GetRelativePath(dir, f.Path).Replace('\\', '/'), Tree: CSharpSyntaxTree.ParseText(File.ReadAllText(f.Path), parsed.ParseOptions, f.Path))).ToList();
        var missing = parsed.MetadataReferences.Select(r => Path.GetFullPath(r.Reference, dir)).Where(r => !File.Exists(r)).ToList();
        if(missing.Count > 0) throw new StructureException($"build source in Debug first, not there: {string.Join(", ", missing)}");
        var all = CSharpCompilation.Create("counted", trees.Select(t => t.Tree), parsed.MetadataReferences.Select(r => MetadataReference.CreateFromFile(Path.GetFullPath(r.Reference, dir))), parsed.CompilationOptions);
        // (what the compiler can't make out isn't counted, so the numbers would be too low)
        var errors = all.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        if(errors.Count > 0) throw new StructureException($"{errors.Count} errors in source, the first: {errors[0]}");
        return new(all, trees.Where(t => !t.Path.StartsWith("obj/") && !t.Path.StartsWith("../")).ToList());
    }

    public static List<Counted> Count(Seen seen) {
        var plugin = seen.All.GetTypeByMetadataName("GrabbySlappy.Plugin") ?? throw new StructureException("no class GrabbySlappy.Plugin");
        // (an automatic property's field isn't written anywhere: the property stands for it)
        var kept = new HashSet<ISymbol>(plugin.GetMembers().Select(ISymbol? (m) => m switch {
            IFieldSymbol { IsConst: false } f => f.AssociatedSymbol ?? f,
            IEventSymbol { AddMethod.IsImplicitlyDeclared: true } e => e,
            _ => null,
        }).OfType<ISymbol>(), SymbolEqualityComparer.Default);
        var paths = seen.Own.ToDictionary(o => o.Tree, o => o.Path);
        string HomeOf(ISymbol s) => s.Locations[0].SourceTree is { } tree && paths.TryGetValue(tree, out var path) ? path : "(made by the compiler)";
        var names = kept.Select(k => k.Name).ToHashSet();
        var statics = plugin.GetMembers().Where(m => m.IsStatic && m is not INamedTypeSymbol).Select(m => m.Name).ToHashSet();
        var shared = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        Dictionary<string, int> parts = new(), forwards = new(), hooks = new(), tasks = new(), characters = new(), things = new(), casts = new(), old = new(), asked = new();

        foreach(var (path, tree) in seen.Own) {
            var model = seen.All.GetSemanticModel(tree);
            bool part = false;
            foreach(var node in tree.GetRoot().DescendantNodes()) {
                switch(node) {
                    case ClassDeclarationSyntax c when !part && SymbolEqualityComparer.Default.Equals(model.GetDeclaredSymbol(c), plugin): part = true; break;
                    case CastExpressionSyntax { Type: PointerTypeSyntax } cast when AddressCast(model, cast): Add(casts, path); break;
                    case MemberAccessExpressionSyntax member when AsksPlugin(model, member.Expression, plugin): Add(old, path); break;
                    case ConditionalAccessExpressionSyntax member when AsksPlugin(model, member.Expression, plugin): Add(old, path); break;
                    case SimpleNameSyntax name:
                        var text = name.Identifier.Text;
                        if(text.StartsWith("HookFrom")) Add(hooks, path);
                        if(text is "CreateBattleCharacter" or "DeleteObjectByIndex") Add(characters, path);
                        if(text is "Create" or "CleanupRender" or "Dtor" && model.GetSymbolInfo(name) is var thing && ((thing.Symbol ?? thing.CandidateSymbols.FirstOrDefault())?.ContainingNamespace?.ToDisplayString().EndsWith("Graphics.Scene") ?? false)) Add(things, path);
                        if(text == "Run" && model.GetSymbolInfo(name) is var run && (run.Symbol ?? run.CandidateSymbols.FirstOrDefault())?.ContainingType?.ToDisplayString() == "System.Threading.Tasks.Task") Add(tasks, path);
                        if(statics.Contains(text) && !InPlugin(name) && model.GetSymbolInfo(name) is var its && (its.Symbol ?? its.CandidateSymbols.FirstOrDefault()) is { IsStatic: true } and not INamedTypeSymbol and var known
                            && SymbolEqualityComparer.Default.Equals(known.ContainingType, plugin)) Add(asked, path);
                        if(!names.Contains(text)) break;
                        var info = model.GetSymbolInfo(name);
                        if((info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) is { } used && kept.Contains(used) && HomeOf(used) != path) shared.Add(used);
                        break;
                }
            }
            if(part) Add(path.StartsWith("Forward/") ? forwards : parts, path);
        }
        Dictionary<string, int> ByHome(IEnumerable<ISymbol> symbols) => symbols.GroupBy(HomeOf).ToDictionary(g => g.Key, g => g.Count());
        return [
            new("Plugin fields", ByHome(kept)),
            new("Plugin fields used in other files", ByHome(shared)),
            new("partial files", parts),
            new("partial files in Forward", forwards),
            new("HookFromAddress", hooks),
            new("HookFromAddress outside GameHooks.cs", hooks.Where(h => h.Key != "GameHooks.cs").ToDictionary()),
            new("Task.Run", tasks),
            new("Task.Run outside Background.cs", tasks.Where(t => t.Key != "Background.cs").ToDictionary()),
            new("characters made or deleted outside OwnObjectsGame.cs", characters.Where(c => c.Key != "OwnObjectsGame.cs").ToDictionary()),
            new("things in the world made or destroyed outside OwnObjectsGame.cs", things.Where(t => t.Key != "OwnObjectsGame.cs").ToDictionary()),
            new("casts of an address", casts),
            new("uses of old.", old),
            new("static members of Plugin used outside it", asked),
        ];
    }

    private static void Add(Dictionary<string, int> to, string path) => to[path] = to.GetValueOrDefault(path) + 1;

    private static bool AddressCast(SemanticModel model, CastExpressionSyntax cast) {
        if(model.GetTypeInfo(cast.Type).Type is not IPointerTypeSymbol to) return false;
        ITypeSymbol pointed = to;
        while(pointed is IPointerTypeSymbol deeper) pointed = deeper.PointedAtType;
        if(pointed.ContainingAssembly?.Name != "FFXIVClientStructs") return false;
        return model.GetTypeInfo(cast.Expression).Type switch {
            IPointerTypeSymbol from => from.PointedAtType.SpecialType is SpecialType.System_Void or SpecialType.System_Byte,
            { } from => from.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr or SpecialType.System_Int64 or SpecialType.System_UInt64,
            null => false,
        };
    }

    // (inside Plugin its windows hold it as "plugin": they're still a part of it, so those don't count until they're taken out)
    private static bool AsksPlugin(SemanticModel model, ExpressionSyntax asked, INamedTypeSymbol plugin) {
        while(asked is ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax) asked = asked is ParenthesizedExpressionSyntax p ? p.Expression : ((PostfixUnaryExpressionSyntax)asked).Operand;
        if(asked is ThisExpressionSyntax || (asked is not IdentifierNameSyntax { Identifier.Text: "old" } && InPlugin(asked))) return false;
        return model.GetSymbolInfo(asked).Symbol is not INamedTypeSymbol && SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(asked).Type, plugin);
    }

    internal static bool InPlugin(SyntaxNode node) => node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().LastOrDefault()?.Identifier.Text == "Plugin";

    private static (string Name, int Limit)? LimitIn(string line) {
        if(line.TrimStart().StartsWith('#') || line.LastIndexOf(':') is var at && at < 0) return null;
        return int.TryParse(line[(at + 1)..], out var limit) ? (line[..at].Trim(), limit) : throw new StructureException($"not a limit: {line}");
    }

    public static IEnumerable<(string What, bool Ok, string Saw)> Against(IEnumerable<string> lines, IReadOnlyDictionary<string, int> counts) {
        var limits = lines.Select(LimitIn).OfType<(string Name, int Limit)>().ToDictionary(l => l.Name, l => l.Limit);
        foreach(var (name, count) in counts)
            yield return !limits.TryGetValue(name, out var limit) ? (name, false, $"{count}, but limits.txt has no number for it")
                : (name, count <= limit, count > limit ? $"{count}, {count - limit} more than the {limit} it may have" : count < limit ? $"{count}, below its limit of {limit}: write it down with \"lower\"" : $"{count}");
        foreach(var name in limits.Keys.Where(n => !counts.ContainsKey(n))) yield return (name, false, "in limits.txt, but nothing counts it");
    }

    public static List<string> Lowered(IEnumerable<string> lines, IReadOnlyDictionary<string, int> counts) =>
        lines.Select(line => LimitIn(line) is { } l && counts.TryGetValue(l.Name, out var count) && count < l.Limit ? $"{l.Name}: {count}" : line).ToList();

    public static void Report(Seen seen) {
        Console.WriteLine($"{seen.Own.Count} files, {seen.Own.Sum(o => o.Tree.GetText().Lines.Count)} lines");
        foreach(var counted in Count(seen)) {
            Console.WriteLine($"\n{counted.Name}: {counted.Total} in {counted.Files.Count} files");
            foreach(var (path, count) in counted.Files.OrderByDescending(f => f.Value).ThenBy(f => f.Key).Take(20)) Console.WriteLine($"  {count,5}  {path}");
        }
        var methods = seen.Own.SelectMany(o => o.Tree.GetRoot().DescendantNodes().Where(n => n is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax).Select(n => {
            var span = o.Tree.GetLineSpan(n.Span);
            var name = n switch { MethodDeclarationSyntax m => m.Identifier.Text, LocalFunctionStatementSyntax l => l.Identifier.Text + " (local)", ConstructorDeclarationSyntax c => c.Identifier.Text + " (constructor)", _ => n.Kind().ToString() };
            return (Name: name, At: $"{o.Path}:{span.StartLinePosition.Line + 1}", Lines: span.EndLinePosition.Line - span.StartLinePosition.Line + 1);
        })).OrderByDescending(m => m.Lines).ToList();
        Console.WriteLine($"\n{methods.Count} methods, {methods.Count(m => m.Lines > 100)} over 100 lines, {methods.Count(m => m.Lines > 200)} over 200, {methods.Count(m => m.Lines > 300)} over 300");
        foreach(var m in methods.Take(40)) Console.WriteLine($"  {m.Lines,5}  {m.Name}  {m.At}");
        Console.WriteLine("\nlongest files");
        foreach(var (path, tree) in seen.Own.OrderByDescending(o => o.Tree.GetText().Lines.Count).Take(10)) Console.WriteLine($"  {tree.GetText().Lines.Count,5}  {path}");
    }
}
