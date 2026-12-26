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
//                                                             and the other suites: when one looks for a name that source hasn't got (othernames.txt: it isn't meant to)
//   dotnet run --project tests/Structure -- lower             writes the numbers that fell into limits.txt
//   dotnet run --project tests/Structure -- report            the numbers file by file and class by class, who names whom, the longest methods and files
//   dotnet run --project tests/Structure -- report <name>     one class's, or one file's, and where: what's left to do there
//   dotnet run --project tests/Structure -- keyed             what's kept by an address, and which of it is dropped with who was there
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

    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private static int Main(string[] args) {
        var limits = Path.Combine(Here(), "limits.txt");
        var root = Path.GetFullPath(Path.Combine(Here(), "..", ".."));
        try {
            var layers = Layers.Read(File.ReadAllLines(Path.Combine(Here(), "layers.txt")));
            switch(args) {
                case []:
                    Samples.Run();
                    var source = Counter.Source(root);
                    foreach(var (what, ok, saw) in layers.Against(source)) Check(what, ok, saw);
                    var counts = Counter.Count(source, layers).ToDictionary(c => c.Name, c => c.Total);
                    foreach(var (what, ok, saw) in Counter.Against(File.ReadAllLines(limits), counts)) Check(what, ok, saw);
                    foreach(var (what, ok, saw) in Keyed.Against(File.ReadAllLines(Path.Combine(Here(), "byaddress.txt")), Keyed.All(source))) Check(what, ok, saw);
                    foreach(var (what, ok, saw) in Making.Against(source)) Check(what, ok, saw);
                    foreach(var (what, ok, saw) in Named.Against(source, Named.Suites(root), File.ReadAllLines(Path.Combine(Here(), "othernames.txt")))) Check(what, ok, saw);
                    Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
                    return failed == 0 ? 0 : 1;
                case ["lower"]:
                    File.WriteAllLines(limits, Counter.Lowered(File.ReadAllLines(limits), Counter.Count(Counter.Source(root), layers).ToDictionary(c => c.Name, c => c.Total)));
                    return 0;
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
                case ["moved"]: return Moves(root, "HEAD", null);
                case ["moved", var commit]: return Moves(root, commit + "~1", commit);
                case ["moved", var a, var b]: return Moves(root, a, b);
                default:
                    Console.Error.WriteLine("nothing, lower, report, report <name>, keyed, moved, moved <commit> or moved <a> <b>");
                    return 2;
            }
        } catch(StructureException e) {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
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
