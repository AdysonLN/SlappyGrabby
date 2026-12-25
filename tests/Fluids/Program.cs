using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace GrabbySlappy.Tests;

// What's checked is in the files beside this one: every class called ...Cases, its Run.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static class Program {
    private static int failed;
    internal static string Source => Path.Combine(Headless.Meta("Here"), "..", "..", "source");

    internal static void Check(string what, bool right, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    /// <summary>Asked again till it's so (what's done on another thread): ten seconds at most.</summary>
    internal static bool Soon(Func<bool> so) => SpinWait.SpinUntil(so, 10_000);

    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Source, "bin", "Debug", "GrabbySlappy.dll"));
        foreach(var cases in typeof(Program).Assembly.GetTypes().Where(t => t.Name.EndsWith("Cases")).OrderBy(t => t.Name)) {
            try { cases.GetMethod("Run", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null); }
            catch(TargetInvocationException ex) { Check(cases.Name, false, ex.InnerException); }
        }
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }
}
