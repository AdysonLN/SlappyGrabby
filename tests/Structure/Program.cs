using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace GrabbySlappy.Tests;

// How source is built up, held by numbers, and whether a move was only a move. No game needed.
//   dotnet run --project tests/Structure                      its own checks, then source against limits.txt: fails when a number is above its limit,
//                                                             against layers.txt: when a class has no layer in it,
//                                                             against byaddress.txt: when something's kept by an address and nobody drops it,
//                                                             every constructor: when it gives a field a value twice, or uses one that has none yet,
//                                                             the other suites: when one looks for a name that source hasn't got (othernames.txt: it isn't meant to),
//                                                             against shape.txt: when a new file or class is too big, spread over files or named otherwise, or an old one grew,
//                                                             against solvers.txt: when a method works out how a body reaches, bends, looks or stands, which is APE's,
//                                                             against docs/architecture/classes.md: when that isn't what "map" would write,
//                                                             and the pages on the architecture: when one names or links to what isn't there any more
//   dotnet run --project tests/Structure -- plain             the same without a build, Dalamud or the submodules, but for two numbers that need the game's types
//   dotnet run --project tests/Structure -- map               writes docs/architecture/classes.md: every class with its layer, its file and what it's for. No build needed
//   dotnet run --project tests/Structure -- since <commit>    what was changed in the lists and in what's promised others since the branch left that commit: fails when a
//                                                             number rose, an exception came without a reason or something promised is gone, and no commit says why (Since.cs)
//   dotnet run --project tests/Structure -- lower             writes the numbers that fell into limits.txt and shape.txt, and takes off what's gone from shape.txt and solvers.txt
//   dotnet run --project tests/Structure -- report            the numbers file by file and class by class, who names whom, the longest methods and files
//   dotnet run --project tests/Structure -- report <name>     one class's, or one file's, and where: what's left to do there
//   dotnet run --project tests/Structure -- keyed             what's kept by an address, and which of it is dropped with who was there
//   dotnet run --project tests/Structure -- solvers [<commit or folder>]    every method that looks like a solver, and by what: here, then, or in a folder (APE's own)
//   dotnet run --project tests/Structure -- moved             what isn't committed, against the last commit
//   dotnet run --project tests/Structure -- moved <commit>    that commit, against the one before it
//   dotnet run --project tests/Structure -- moved <a> <b>     b against a
// moved ends with 0 when it has nothing to show, 1 when it has, 2 when it couldn't compare.
internal static class Program {
    private static int failed;

    internal static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static string[] List(string name) => File.ReadAllLines(Path.Combine(Here(), name));

    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private static int Main(string[] args) {
        var limits = Path.Combine(Here(), "limits.txt");
        var root = Path.GetFullPath(Path.Combine(Here(), "..", ".."));
        var map = Path.Combine(root, "docs", "architecture", "classes.md");
        try {
            var layers = Layers.Read(File.ReadAllLines(Path.Combine(Here(), "layers.txt")));
            switch(args) {
                case [] or ["plain"]:
                    Samples.Run();
                    var source = args.Length == 0 ? Counter.Source(root) : Counter.Plain(root);
                    void Say(IEnumerable<(string What, bool Ok, object? Saw)> said) { foreach(var (what, ok, saw) in said) Check(what, ok, saw); }
                    Say(layers.Against(source));
                    var counts = Counter.Count(source, layers).ToDictionary(c => c.Name, c => c.Total);
                    var over = failed;
                    foreach(var (what, ok, saw) in Counter.Against(File.ReadAllLines(limits), counts)) if(args.Length == 0 || !Counter.NeedGame.Contains(what)) Check(what, ok, saw);
                    if(failed > over) Console.WriteLine("     (where a number comes from: \"dotnet run --project tests/Structure -- report <your class or file>\", after a Debug build)");
                    Say(Keyed.Against(List("byaddress.txt"), Keyed.All(source)));
                    Say(Making.Against(source));
                    Say(Named.Against(source, Named.Suites(root), List("othernames.txt")));
                    Say(Shape.Against(List("shape.txt"), Shapes(source.Own, layers)));
                    Say(Solvers.Against(List("solvers.txt"), Solvers.All(source.Own)));
                    // (the written pages are no longer in the repository: the map only where there is one)
                    if(File.Exists(map)) Say([Map.Against(File.ReadAllLines(map), Map.Written(layers, Map.Classes(source.Own)))]);
                    string? Page(string path) => Path.Combine(root, path) is var full && File.Exists(full) ? File.ReadAllText(full) : Directory.Exists(full) ? "" : null;
                    Say(Pages.Against(Pages.All(root).Select(p => (p, Page(p)!)), Pages.Words(root), Pages.Members(source.Own.Select(f => f.Tree)), Page));
                    if(args.Length > 0) Console.WriteLine($"     (not counted without the game's types: {string.Join(", ", Counter.NeedGame)})");
                    Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
                    return failed == 0 ? 0 : 1;
                case ["lower"]:
                    var built = Counter.Source(root);
                    Write(limits, Counter.Lowered(File.ReadAllLines(limits), Counter.Count(built, layers).ToDictionary(c => c.Name, c => c.Total)));
                    Write(Path.Combine(Here(), "shape.txt"), Shape.Lowered(List("shape.txt"), Shapes(built.Own, layers)));
                    Write(Path.Combine(Here(), "solvers.txt"), Solvers.Lowered(List("solvers.txt"), Solvers.All(built.Own)));
                    return 0;
                case ["map"]:
                    Directory.CreateDirectory(Path.GetDirectoryName(map)!);
                    Write(map, Map.Written(layers, Map.Classes(Counter.Trees(Moved.OnDisk(root)))));
                    return 0;
                case ["since", var commit]:
                    foreach(var (what, ok, saw) in Since.Against(root, commit)) Check(what, ok, saw);
                    return failed == 0 ? 0 : 1;
                case ["report"]:
                    Counter.Report(Counter.Source(root), layers);
                    return 0;
                case ["report", var name]:
                    if(Counter.ReportOf(Counter.Source(root), layers, name)) return 0;
                    Console.Error.WriteLine($"nothing is counted of {name}, and layers.txt doesn't know it");
                    return 2;
                case ["keyed"]:
                    foreach(var k in Keyed.All(Counter.Source(root))) Console.WriteLine($"{(k.Made ? "dropped" : "       ")} {k.Path}:{k.Line} {k.Name} {k.Type}");
                    return 0;
                case ["solvers"]: return Shows(Solvers.All(Counter.Trees(Moved.OnDisk(root))));
                case ["solvers", var where]: return Shows(Solvers.All(Counter.Trees(Directory.Exists(where) ? Moved.InFolder(where) : Moved.At(root, where))));
                case ["moved"]: return Moves(root, "HEAD", null);
                case ["moved", var commit]: return Moves(root, commit + "~1", commit);
                case ["moved", var a, var b]: return Moves(root, a, b);
                default:
                    Console.Error.WriteLine("nothing, plain, map, since <commit>, lower, report, report <name>, keyed, solvers, solvers <commit or folder>, moved, moved <commit> or moved <a> <b>");
                    return 2;
            }
        } catch(StructureException e) {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
    }

    private static List<Shaped> Shapes(IReadOnlyList<(string Path, Microsoft.CodeAnalysis.SyntaxTree Tree)> files, Layers layers) => [.. Shape.All(files, layers.Plain), .. Map.Unsaid(files)];

    /// <summary>A file's lines, ending as they did: git has them as Windows does or as the others do, by how it's set up.</summary>
    private static void Write(string path, IReadOnlyList<string> lines) {
        var end = File.Exists(path) && !File.ReadAllText(path).Contains("\r\n") ? "\n" : Environment.NewLine;
        File.WriteAllText(path, string.Concat(lines.Select(l => l + end)));
    }

    private static int Shows(List<Solving> found) {
        foreach(var one in found) Console.WriteLine($"{one.Name}  {one.Signs}  {one.Path}:{one.Line}");
        return 0;
    }

    private static int Moves(string root, string before, string? after) {
        Dictionary<string, string> was = Moved.At(root, before), now = after == null ? Moved.OnDisk(root) : Moved.At(root, after);
        Console.WriteLine($"{after ?? "the files as they are"} against {before}");
        // (nothing to compare isn't "only moved")
        if(was.Count == now.Count && was.All(f => now.TryGetValue(f.Key, out var text) && text == f.Value)) throw new StructureException("no difference in source at all: is that the right commit?");
        var report = Moved.Compare(was, now);
        foreach(var line in report.Lines) Console.WriteLine(line);
        return report.Shown == 0 ? 0 : 1;
    }

    internal static Process Start(string root, string program, params string[] args) {
        var start = new ProcessStartInfo(program) { WorkingDirectory = root, RedirectStandardOutput = true, UseShellExecute = false };
        foreach(var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new StructureException($"{program} didn't start");
    }
}

internal sealed class StructureException(string message) : Exception(message);
