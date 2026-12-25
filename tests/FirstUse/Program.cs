using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime;
using System.Threading;

namespace GrabbySlappy.Tests;

// The first save after a load: what it needs is made ready by the warm-up (source/Warm.cs), not by it.
// Methods compiled are counted, not time: the times are only told.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static class Program {
    private static int failed;

    private static void Check(string what, bool right, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        FirstSave();   // (first: whatever is made into text before it would have it ready too)
        FirstSyncFile();
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }

    /// <summary>How much of it was compiled on this thread, and how long it all took.</summary>
    private static (long Methods, double Compiling, double Ms) Cost(Action what) {
        var (methods, compiling, from) = (JitInfo.GetCompiledMethodCount(true), JitInfo.GetCompilationTime(true), Stopwatch.GetTimestamp());
        what();
        return (JitInfo.GetCompiledMethodCount(true) - methods, (JitInfo.GetCompilationTime(true) - compiling).TotalMilliseconds, Stopwatch.GetElapsedTime(from).TotalMilliseconds);
    }

    private static void Beside(Action what) {
        var thread = new Thread(() => what());
        thread.Start();
        thread.Join();
    }

    private static void FirstSave() {
        var file = Path.Combine(Path.GetTempPath(), $"slappy-first-use-{Environment.ProcessId}.json");
        // (with one of what new settings have none of: their types are only met in somebody's own)
        File.WriteAllText(file, "{\"Version\":51,\"AutoPairPrefs\":[{}],\"SyncPairs\":[{}],\"DpsPresets\":[{}],\"CharacterSyncs\":{\"1\":{\"Pairs\":[{}]}}}");
        try {
            var type = Headless.Dll.GetType("GrabbySlappy.SettingsStore", true)!;
            var store = type.GetConstructors(Headless.Any)[0].Invoke([file, null, null, null]);
            var mine = Headless.Field(type, "Mine")!.GetValue(store);
            var textOf = type.GetMethod("TextOf", Headless.Any)!;
            if(type.GetMethod("Warm", Headless.Any) is { } warm) Beside(() => warm.Invoke(store, null));
            string first = string.Empty, second = string.Empty;
            var one = Cost(() => first = (string)textOf.Invoke(null, [mine])!);
            var two = Cost(() => second = (string)textOf.Invoke(null, [mine])!);
            Console.WriteLine($"    the first save's text: {one.Methods} methods compiled in {one.Compiling:0.0} of {one.Ms:0.0} ms; the second's: {two.Methods} in {two.Compiling:0.0} of {two.Ms:0.0} ms");
            Check("the first save after a load compiles next to nothing", one.Methods <= 20, $"{one.Methods} methods");
            Check("...and its text is the same as any other's", first == second && first.Contains("AutoPairPref"));
        } finally { File.Delete(file); }
    }

    /// <summary>With every save, too: this character's codes and pairs.</summary>
    private static void FirstSyncFile() {
        var it = Headless.Start();
        it["warmStop"] = false;
        if(Headless.PluginType.GetMethod("WarmSaving", Headless.Any) != null) Beside(() => it.Call("WarmSaving"));
        it["warmStop"] = true;
        (it["syncFileFor"], it["SyncOwner"], it["SyncKey"]) = (5, 5, "made up");
        object? file = null;
        var (methods, compiling, ms) = Cost(() => file = it.Call("SyncFileNow"));
        Console.WriteLine($"    the first sync file's text: {methods} methods compiled in {compiling:0.0} of {ms:0.0} ms");
        Check("the character's sync file beside it compiles next to nothing", file != null && methods <= 20, $"{methods} methods");
    }
}
