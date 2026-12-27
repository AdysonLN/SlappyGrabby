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

/// <summary>One thing that counts: for which number, whose it is (a class, or a file of Plugin), and where.</summary>
internal sealed record Place(string Number, string Owner, string Path, int Line, string What);

/// <summary>One number, and which files it comes from.</summary>
internal sealed record Counted(string Name, IReadOnlyList<Place> Places) {
    public int Total => Places.Count;
    public Dictionary<string, int> Files => Places.GroupBy(p => p.Path).ToDictionary(g => g.Key, g => g.Count());
}

// The numbers that may only fall:
// - Plugin fields: what the class Plugin keeps, static or not, properties and events that keep something included, consts not
// - Plugin fields used in other files: those of them another file than their own names
// - partial files: files with a part of the class Plugin, without source/Forward; those are the next one
// - HookFromAddress: hooks made, by any of Dalamud's HookFrom... Only their owner makes them
// - Task.Run: only Background.cs begins one. The same for work that queues itself on the thread pool: what's counted in and out there does (Enter)
// - characters made or deleted: the game's calls for it, CreateBattleCharacter and DeleteObjectByIndex
// - things in the world made or destroyed: the same for what has no character to it (a loose model, a light): Create, CleanupRender and
//   Dtor of the game's Graphics.Scene
// - casts of an address: a number, void* or byte* cast to a pointer to one of the game's own structs (FFXIVClientStructs)
// - uses of old.: what a class taken out of Plugin still asks of it, under whatever name it has it
// - static members of Plugin used outside it: what it asks of the class itself, each time it's named: a field, a property, a method, a const. By the
//   name alone too (Globals.cs lets every file). Types that stand in Plugin aren't counted, nor are Dalamud's services ([PluginService])
// - uses of Plugin by the classes in it: what a window (or another class that stands in Plugin) asks of the plugin it was handed, mostly as "plugin."
// - fields that aren't private: of a class out of Plugin that keeps something, properties others can set too; what's made once for all (static
//   readonly) and set only while it's made (init) not. Plain data is on a list in layers.txt
// - fields used by another class: those of them another class than their own names
// - the game's structs in windows: lines with one, with a pointer or with "unsafe", in the files and classes of layer 5 and in every window
// - methods over 300 lines
// - functions handed to a constructor beyond three: for each constructor those above
// - ThreadStatic <field>: each by its name, so a new one has to be written down
// - classes that name a higher layer, circles of two within the features: Layers.cs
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

    /// <summary>Files by their text alone: no build, no references. Read as the Debug build does.</summary>
    public static List<(string Path, SyntaxTree Tree)> Trees(IReadOnlyDictionary<string, string> files) {
        var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview).WithPreprocessorSymbols("DEBUG", "TRACE");
        return files.OrderBy(f => f.Key).Select(f => (f.Key.StartsWith("source/") ? f.Key["source/".Length..] : f.Key, CSharpSyntaxTree.ParseText(f.Value, options, f.Key))).ToList();
    }

    /// <summary>Source without a build, on .NET alone. Dalamud's, the game's and APE's types stay unknown, but nothing that's counted hangs on them,
    /// except what NeedGame names.</summary>
    public static Seen Plain(string root) {
        var trees = Trees(Moved.OnDisk(root));
        var net = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        return new(CSharpCompilation.Create("counted", trees.Select(t => t.Tree), net, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable)), trees);
    }

    internal const string OneThread = "ThreadStatic ";
    internal const int LongMethod = 300, Handed = 3;

    /// <summary>Each number, and what to do instead when it rises, and where that is written.</summary>
    private static readonly Dictionary<string, (string Instead, string Section)> Numbers = new() {
        ["Plugin fields"] = ("Keep it, private, in the class it belongs to: Plugin only makes the classes and hands them to each other.", "docs/ARCHITECTURE.md, rule 1"),
        ["Plugin fields used in other files"] = ("Hand the class that needs it what it needs when it's made.", "docs/ARCHITECTURE.md, rule 1"),
        ["partial files"] = ("Don't write another part of Plugin: write a class of its own, and make it in Plugin.cs.", "docs/ARCHITECTURE.md, rule 1"),
        ["partial files in Forward"] = ("Ask the class itself: Forward is to be empty.", "docs/ARCHITECTURE.md, rule 1"),
        ["HookFromAddress"] = ("Ask GameHooks for the hook: it makes them all and gives them back.", "docs/architecture/core.md, Hooks"),
        ["HookFromAddress outside GameHooks.cs"] = ("Ask GameHooks for the hook: it makes them all and gives them back.", "docs/architecture/core.md, Hooks"),
        ["Task.Run"] = ("Use Background.Run, or Background.Surely for what has to be done before unloading.", "docs/architecture/core.md, Background work"),
        ["Task.Run outside Background.cs"] = ("Use Background.Run, or Background.Surely for what has to be done before unloading.", "docs/architecture/core.md, Background work"),
        ["work queued outside Background.cs"] = ("Use Background.Run, or Background.Surely for what has to be done before unloading.", "docs/architecture/core.md, Background work"),
        ["characters made or deleted outside OwnObjectsGame.cs"] = ("Ask OwnObjects: it ends what it made late enough, and only while it's ours.", "docs/architecture/core.md, Our own objects in the world"),
        ["things in the world made or destroyed outside OwnObjectsGame.cs"] = ("Ask OwnObjects: it ends what it made late enough, and only while it's ours.", "docs/architecture/core.md, Our own objects in the world"),
        ["casts of an address"] = ("Ask Skeletons, Presence or a class that has the getter already: an address may be somebody else's by now.", "docs/ARCHITECTURE.md, rule 16"),
        ["uses of old."] = ("Hand the class what it needs when it's made, not the whole plugin.", "docs/ARCHITECTURE.md, rule 1"),
        ["static members of Plugin used outside it"] = ("Put it into the class it belongs to and name that one.", "docs/ARCHITECTURE.md, rule 1"),
        ["uses of Plugin by the classes in it"] = ("Take the class out of Plugin, and hand it only what it shows.", "docs/ARCHITECTURE.md, rule 1"),
        ["fields that aren't private"] = ("Make it private, and give the class a method that does what's needed. Does the class only hold something for others: name it as plain data in layers.txt.", "docs/ARCHITECTURE.md, rule 4"),
        ["fields used by another class"] = ("Ask the class to do it instead of reaching into its field.", "docs/ARCHITECTURE.md, rule 4"),
        ["the game's structs in windows"] = ("Let a class of layer 3 or 4 read the game, and show what it says.", "docs/ARCHITECTURE.md, The layers"),
        ["methods over 300 lines"] = ("Cut it into methods, each named after what it does.", "docs/ARCHITECTURE.md, rule 3"),
        ["functions handed to a constructor beyond three"] = ("Hand over the class that does it. Is that one in a higher layer, a small record of functions.", "docs/ARCHITECTURE.md, Where does my code go?"),
        [Layers.Up] = ("A class names its own layer and the lower ones only: hand it what it needs from above when it's made, or write it into the layer it belongs to.", "docs/ARCHITECTURE.md, rule 2"),
        [Layers.Circles] = ("Only one of the two may know the other: what both need goes into a third class, or is handed over in Plugin.cs.", "docs/ARCHITECTURE.md, rule 2"),
    };
    private static string Instead(string number) => Numbers.TryGetValue(number, out var known) ? $"{known.Instead} ({known.Section})"
        : "Keep it in a local, or hand it over. Does it have to be one for each thread, write it into limits.txt in a commit that says why (docs/ARCHITECTURE.md, rule 20)";
    /// <summary>What can't be counted without the game's own types.</summary>
    public static readonly IReadOnlySet<string> NeedGame = new HashSet<string> { "casts of an address", "the game's structs in windows" };

    public static List<Counted> Count(Seen seen, Layers layers) {
        var plugin = PluginOf(seen);
        var kept = new HashSet<ISymbol>(plugin.GetMembers().Select(Keeps).OfType<ISymbol>(), SymbolEqualityComparer.Default);
        var asked = new Asked(seen, layers, plugin, seen.Own.ToDictionary(o => o.Tree, o => o.Path), kept, kept.Select(k => k.Name).ToHashSet(),
            plugin.GetMembers().Where(m => m.IsStatic && m is not INamedTypeSymbol && !IsService(m)).Select(m => m.Name).ToHashSet());
        var places = seen.Own.AsParallel().AsOrdered().SelectMany(o => In(asked, o.Path, o.Tree)).ToList();
        // (a field is counted once, however often it's named)
        var once = places.ToLookup(p => p.Number is "Plugin fields used in other files" or "fields used by another class");
        places = [.. once[false], .. once[true].DistinctBy(p => (p.Number, p.What))];
        places.AddRange(layers.Places(Layers.Uses(seen)));
        var by = places.ToLookup(p => p.Number);
        return Numbers.Keys.Concat(by.Select(g => g.Key).Where(n => n.StartsWith(OneThread)).Order()).Select(n => new Counted(n, by[n].ToList())).ToList();
    }

    internal static INamedTypeSymbol PluginOf(Seen seen) => seen.All.GetTypeByMetadataName("GrabbySlappy.Plugin") ?? throw new StructureException("no class GrabbySlappy.Plugin");
    internal static int LineOf(SyntaxNode node) => node.SyntaxTree.GetLineSpan(node.Span).StartLinePosition.Line + 1;

    /// <summary>Whose a place in source is: the outermost class around it, or the file while that's Plugin. Empty: nobody's (a using).</summary>
    internal static string OwnerOf(SyntaxNode node, string path) => node.AncestorsAndSelf().LastOrDefault(n => n is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax) switch {
        BaseTypeDeclarationSyntax { Identifier.Text: "Plugin" } => path,
        BaseTypeDeclarationSyntax type => type.Identifier.Text,
        DelegateDeclarationSyntax type => type.Identifier.Text,
        _ => string.Empty,
    };

    // (an automatic property's field isn't written anywhere: the property stands for it)
    private static ISymbol? Keeps(ISymbol member) => member switch {
        IFieldSymbol { IsConst: false } f => f.AssociatedSymbol ?? (f.IsImplicitlyDeclared ? null : f),
        IEventSymbol { AddMethod.IsImplicitlyDeclared: true } e => e,
        _ => null,
    };

    private static bool Private(ISymbol symbol) => symbol.DeclaredAccessibility is Accessibility.Private or Accessibility.NotApplicable;

    /// <summary>Kept by a class out of Plugin, and open to others: a field, or a property they can set.</summary>
    private static bool Open(ISymbol symbol, INamedTypeSymbol plugin, Layers layers) {
        if(symbol.ContainingType is not { TypeKind: TypeKind.Class } type || Outermost(type).Equals(plugin, SymbolEqualityComparer.Default) || Private(symbol) || layers.Plain.Contains(FullName(type)) || Hidden(type)) return false;
        return symbol switch {
            IFieldSymbol f => !f.IsConst && !f.IsImplicitlyDeclared && !(f.IsStatic && f.IsReadOnly),
            IPropertySymbol { SetMethod: { IsInitOnly: false } set } p => !Private(set) && type.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, p)),
            _ => false,
        };
    }

    // (inside a private class only the one around it sees them)
    private static bool Hidden(INamedTypeSymbol type) => type.ContainingType is { } outer && (Private(type) || Hidden(outer));

    internal static INamedTypeSymbol Outermost(INamedTypeSymbol type) { while(type.ContainingType is { } outer) type = outer; return type; }
    internal static string FullName(INamedTypeSymbol type) => type.ContainingType is { } outer ? $"{FullName(outer)}.{type.Name}" : type.Name;

    /// <summary>What every file is asked with: Plugin, what it keeps, and the names of that and of its statics.</summary>
    private sealed record Asked(Seen Seen, Layers Layers, INamedTypeSymbol Plugin, IReadOnlyDictionary<SyntaxTree, string> Paths, HashSet<ISymbol> Kept, HashSet<string> Names, HashSet<string> Statics);

    private static List<Place> In(Asked asked, string path, SyntaxTree tree) {
        var (seen, layers, plugin, paths, kept, names, statics) = asked;
        var model = seen.All.GetSemanticModel(tree);
        var places = new List<Place>();
        void Add(string number, SyntaxNode node, string? what = null) => places.Add(new(number, OwnerOf(node, path), path, LineOf(node), what ?? node.ToString()));
        // (where it stands, not where it's named)
        void AddField(string number, ISymbol field) {
            var at = field.Locations[0];
            if(at.SourceTree != null && paths.TryGetValue(at.SourceTree, out var home)) places.Add(new(number, OwnerOf(at.SourceTree.GetRoot().FindNode(at.SourceSpan), home), home, at.GetLineSpan().StartLinePosition.Line + 1, $"{FullName(field.ContainingType)}.{field.Name}"));
        }
        var windows = new Dictionary<SyntaxNode, bool>();
        bool InWindow(SyntaxNode node) => layers.Of(OwnerOf(node, path)) == Layers.Edges || node.Ancestors().OfType<ClassDeclarationSyntax>().Any(c => {
            if(windows.TryGetValue(c, out var known)) return known;
            for(var type = model.GetDeclaredSymbol(c); type != null; type = type.BaseType) if(type.Name == "Window") return windows[c] = true;
            return windows[c] = false;
        });
        var structs = new HashSet<int>();
        void Struct(SyntaxNode node) { if(InWindow(node) && structs.Add(LineOf(node))) Add("the game's structs in windows", node); }
        void Declared(ISymbol? symbol, SyntaxNode node) {
            if(symbol == null) return;
            if(SymbolEqualityComparer.Default.Equals(symbol.ContainingType, plugin) && kept.Contains(symbol)) Add("Plugin fields", node, symbol.Name);
            if(Open(symbol, plugin, layers)) Add("fields that aren't private", node, $"{FullName(symbol.ContainingType)}.{symbol.Name}");
            if(symbol is IFieldSymbol && symbol.GetAttributes().Any(a => a.AttributeClass?.Name == "ThreadStaticAttribute")) Add($"{OneThread}{FullName(symbol.ContainingType)}.{symbol.Name}", node, symbol.Name);
        }
        bool part = false;
        foreach(var node in tree.GetRoot().DescendantNodes()) {
            switch(node) {
                case VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax }: Declared(model.GetDeclaredSymbol(node), node); break;
                case PropertyDeclarationSyntax: Declared(model.GetDeclaredSymbol(node), node); break;
            }
            if(node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax && Lines(node) > LongMethod) Add("methods over 300 lines", node, $"{MethodName(node)}, {Lines(node)} lines");
            if(node is ParameterListSyntax { Parent: ConstructorDeclarationSyntax or TypeDeclarationSyntax } list)
                foreach(var one in list.Parameters.Where(p => p.Type != null && model.GetTypeInfo(p.Type).Type is { TypeKind: TypeKind.Delegate }).Skip(Handed)) Add("functions handed to a constructor beyond three", one);
            if(node is PointerTypeSyntax or UnsafeStatementSyntax || node is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression }
                || node is MemberDeclarationSyntax { Modifiers: var modifiers } and not ClassDeclarationSyntax { Identifier.Text: "Plugin" } && modifiers.Any(SyntaxKind.UnsafeKeyword)) Struct(node);
            switch(node) {
                case ClassDeclarationSyntax c when !part && SymbolEqualityComparer.Default.Equals(model.GetDeclaredSymbol(c), plugin): part = true; Add(path.StartsWith("Forward/") ? "partial files in Forward" : "partial files", node, path); break;
                case CastExpressionSyntax { Type: PointerTypeSyntax } cast when AddressCast(model, cast): Add("casts of an address", node); break;
                case MemberAccessExpressionSyntax member when AsksPlugin(model, member.Expression, plugin): Add(FromIn(member.Expression) ? "uses of Plugin by the classes in it" : "uses of old.", node); break;
                case ConditionalAccessExpressionSyntax member when AsksPlugin(model, member.Expression, plugin): Add(FromIn(member.Expression) ? "uses of Plugin by the classes in it" : "uses of old.", node); break;
                case SimpleNameSyntax name:
                    var text = name.Identifier.Text;
                    if(text.StartsWith("HookFrom")) { Add("HookFromAddress", node); if(path != "GameHooks.cs") Add("HookFromAddress outside GameHooks.cs", node); }
                    if(text is "CreateBattleCharacter" or "DeleteObjectByIndex" && path != "OwnObjectsGame.cs") Add("characters made or deleted outside OwnObjectsGame.cs", node);
                    if(name.Parent is UsingDirectiveSyntax || name.Ancestors().Any(a => a is UsingDirectiveSyntax)) break;
                    var info = model.GetSymbolInfo(name);
                    var used = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                    if(used == null) break;
                    if(text is "Create" or "CleanupRender" or "Dtor" && path != "OwnObjectsGame.cs" && (used.ContainingNamespace?.ToDisplayString().EndsWith("Graphics.Scene") ?? false)) Add("things in the world made or destroyed outside OwnObjectsGame.cs", node);
                    if(text == "Run" && used.ContainingType?.ToDisplayString() == "System.Threading.Tasks.Task") { Add("Task.Run", node); if(path != "Background.cs") Add("Task.Run outside Background.cs", node); }
                    if(text is "QueueUserWorkItem" or "UnsafeQueueUserWorkItem" && path != "Background.cs" && used.ContainingType?.ToDisplayString() == "System.Threading.ThreadPool") Add("work queued outside Background.cs", node);
                    if(used is INamedTypeSymbol or IFieldSymbol or IPropertySymbol or IMethodSymbol && used.ContainingAssembly?.Name == "FFXIVClientStructs") Struct(node);
                    if(statics.Contains(text) && used is { IsStatic: true } and not INamedTypeSymbol && SymbolEqualityComparer.Default.Equals(used.ContainingType, plugin) && !InPlugin(name)) Add("static members of Plugin used outside it", node);
                    if(names.Contains(text) && kept.Contains(used) && used.Locations[0].SourceTree != tree) AddField("Plugin fields used in other files", used);
                    if(used is IFieldSymbol or IPropertySymbol && used.OriginalDefinition is var open && Open(open, plugin, layers) && open.Locations[0].IsInSource
                        && OwnerOf(name, path) is var here && here != Outermost(open.ContainingType).Name) AddField("fields used by another class", open);
                    break;
            }
        }
        return places;
    }

    internal static bool IsService(ISymbol member) => member.GetAttributes().Any(a => a.AttributeClass?.Name == "PluginServiceAttribute");

    internal static int Lines(SyntaxNode node) => node.SyntaxTree.GetLineSpan(node.Span) is var span ? span.EndLinePosition.Line - span.StartLinePosition.Line + 1 : 0;
    private static string MethodName(SyntaxNode node) => node switch {
        MethodDeclarationSyntax m => m.Identifier.Text, LocalFunctionStatementSyntax l => l.Identifier.Text + " (local)", ConstructorDeclarationSyntax c => c.Identifier.Text + " (constructor)", _ => node.Kind().ToString(),
    };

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

    private static bool AsksPlugin(SemanticModel model, ExpressionSyntax asked, INamedTypeSymbol plugin) {
        while(asked is ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax) asked = asked is ParenthesizedExpressionSyntax p ? p.Expression : ((PostfixUnaryExpressionSyntax)asked).Operand;
        // (Plugin's own code asking itself isn't asking)
        if(asked is ThisExpressionSyntax || (asked is not IdentifierNameSyntax { Identifier.Text: "old" } && InPlugin(asked) && !FromIn(asked))) return false;
        return model.GetSymbolInfo(asked).Symbol is not INamedTypeSymbol && SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(asked).Type, plugin);
    }

    // (a class that stands in Plugin asks it: that's its own number, until it's taken out. As "old" it counts with those that are out already)
    private static bool FromIn(ExpressionSyntax asked) => asked is not IdentifierNameSyntax { Identifier.Text: "old" } && InPlugin(asked) && asked.Ancestors().OfType<BaseTypeDeclarationSyntax>().Count() > 1;

    internal static bool InPlugin(SyntaxNode node) => node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().LastOrDefault()?.Identifier.Text == "Plugin";

    internal static (string Name, int Limit)? LimitIn(string line) {
        if(line.TrimStart().StartsWith('#') || line.LastIndexOf(':') is var at && at < 0) return null;
        return int.TryParse(line[(at + 1)..], out var limit) ? (line[..at].Trim(), limit) : throw new StructureException($"not a limit: {line}");
    }

    public static IEnumerable<(string What, bool Ok, string Saw)> Against(IEnumerable<string> lines, IReadOnlyDictionary<string, int> counts) {
        var limits = lines.Select(LimitIn).OfType<(string Name, int Limit)>().ToDictionary(l => l.Name, l => l.Limit);
        foreach(var (name, count) in counts)
            yield return !limits.TryGetValue(name, out var limit) ? (name, false, $"{count}, but limits.txt has no number for it. {(name.StartsWith(OneThread) ? Instead(name) : "Write it in")}")
                : (name, count <= limit, count > limit ? $"{count}, {count - limit} more than the {limit} it may have. {Instead(name)}" : count < limit ? $"{count}, below its limit of {limit}: write it down with \"lower\"" : $"{count}");
        foreach(var name in limits.Keys.Where(n => !counts.ContainsKey(n)))
            yield return name.StartsWith(OneThread) ? (name, true, "gone, below its limit: take it off with \"lower\"") : (name, false, "in limits.txt, but nothing counts it: correct the name, or take the line off");
    }

    public static List<string> Lowered(IEnumerable<string> lines, IReadOnlyDictionary<string, int> counts) =>
        lines.Where(line => !(LimitIn(line) is { } gone && gone.Name.StartsWith(OneThread) && !counts.ContainsKey(gone.Name)))
            .Select(line => LimitIn(line) is { } l && counts.TryGetValue(l.Name, out var count) && count < l.Limit ? $"{l.Name}: {count}" : line).ToList();

    public static void Report(Seen seen, Layers layers) {
        Console.WriteLine($"{seen.Own.Count} files, {seen.Own.Sum(o => o.Tree.GetText().Lines.Count)} lines");
        var counts = Count(seen, layers);
        foreach(var counted in counts) {
            var files = counted.Files;
            Console.WriteLine($"\n{counted.Name}: {counted.Total} in {files.Count} files");
            foreach(var (path, count) in files.OrderByDescending(f => f.Value).ThenBy(f => f.Key).Take(20)) Console.WriteLine($"  {count,5}  {path}");
        }
        Console.WriteLine("\nby class, or by file while it's a part of Plugin (\"report <name>\" shows where)");
        foreach(var owner in counts.SelectMany(c => c.Places).GroupBy(p => p.Owner).OrderBy(g => g.Key))
            Console.WriteLine($"  {owner.Key}: {string.Join(", ", owner.GroupBy(p => p.Number).Select(g => $"{g.Key} {g.Count()}"))}");
        layers.Report(Layers.Uses(seen));
        var methods = seen.Own.SelectMany(o => o.Tree.GetRoot().DescendantNodes().Where(n => n is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax)
            .Select(n => (Name: MethodName(n), At: $"{o.Path}:{LineOf(n)}", Lines: Lines(n)))).OrderByDescending(m => m.Lines).ToList();
        Console.WriteLine($"\n{methods.Count} methods, {methods.Count(m => m.Lines > 100)} over 100 lines, {methods.Count(m => m.Lines > 200)} over 200, {methods.Count(m => m.Lines > LongMethod)} over {LongMethod}");
        foreach(var m in methods.Take(40)) Console.WriteLine($"  {m.Lines,5}  {m.Name}  {m.At}");
        Console.WriteLine("\nlongest files");
        foreach(var (path, tree) in seen.Own.OrderByDescending(o => o.Tree.GetText().Lines.Count).Take(10)) Console.WriteLine($"  {tree.GetText().Lines.Count,5}  {path}");
    }

    /// <summary>All of one class, or of one file with everything in it.</summary>
    public static bool ReportOf(Seen seen, Layers layers, string name) {
        var owners = seen.Own.Where(o => o.Path == name || o.Path == name + ".cs").SelectMany(o => o.Tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Select(t => OwnerOf(t, o.Path))).Append(name).ToHashSet();
        var mine = Count(seen, layers).Select(c => (c.Name, Places: c.Places.Where(p => owners.Contains(p.Owner)).ToList())).Where(c => c.Places.Count > 0).ToList();
        foreach(var (number, places) in mine) {
            Console.WriteLine($"\n{number}: {places.Count}");
            foreach(var p in places) Console.WriteLine($"  {p.Path}:{p.Line}  {p.What.Split('\n')[0].Trim()}");
        }
        return layers.ReportOf(Layers.Uses(seen), owners) || mine.Count > 0;
    }
}
