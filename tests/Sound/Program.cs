global using static GrabbySlappy.SoundEngine;   // (as source/Globals.cs has them)
global using static GrabbySlappy.ClimaxTimes;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace GrabbySlappy.Tests;

//   dotnet run              the checks
//   dotnet run -- device    this PC's own output opened a few times, silent, and how long that takes
internal static class Program {
    private static int failed;

    internal static void Check(string what, bool right, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    /// <summary>Asked again till it's so (what's done on another thread): ten seconds at most.</summary>
    internal static bool Soon(Func<bool> so) => SpinWait.SpinUntil(so, 10_000);

    private static int Main(string[] args) {
        if(args is ["device"]) { Device(); return 0; }
        ReverbCases.Run();
        OutputCases.Run();
        PairCases.Run();
        MoanCases.Run();
        EarsLibrary();
        GameSoundCases.Run();
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }

    private static void EarsLibrary([CallerFilePath] string file = "") {
        var folder = Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "source", "Ears");
        var note = File.ReadAllLines(Path.Combine(folder, "SlappyEars.txt"));
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, "SlappyEars.dll"))));
        Check("SlappyEars.dll matches the hash beside its source", note is [{ Length: > 0 }, var line, _] && line == $"SHA-256 {hash}", hash);
        var source = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(folder, "SlappyEars.c"))).Replace("\r\n", "\n");
        var sourceHash = Convert.ToHexString(SHA256.HashData(Encoding.Latin1.GetBytes(source)));
        Check("SlappyEars.c hasn't changed since the dll was built", note is [_, _, var last] && last == $"SlappyEars.c SHA-256 {sourceHash}", sourceHash);

        var freed = new List<nint>();
        var dll = new EarsDll(freed.Add);
        dll.Ready(1);
        Check("ready: kept until unloading", dll.Loaded && freed.Count == 0);
        dll.Unload();
        Check("unloaded: given back", !dll.Loaded && freed is [1]);

        var late = new EarsDll(freed.Add);
        late.Unload();
        late.Ready(2);
        Check("loaded after unloading: given back at once, never shown as ready", !late.Loaded && freed is [1, 2]);
    }

    private static void Device() {
        for(var i = 0; i < 5; i++)
            foreach(var (name, way) in new (string, SoundOutput.Way)[] { ("low delay", SoundOutput.LowDelay), ("plain", SoundOutput.Plain) }) {
                var clock = Stopwatch.StartNew();
                try {
                    var output = new SoundOutput(way, string.Empty);
                    var opened = clock.Elapsed.TotalMilliseconds;
                    Thread.Sleep(200);
                    clock.Restart();
                    output.LetGo();
                    Console.WriteLine(FormattableString.Invariant($"{name}: opened in {opened:0.0} ms, let go of in {clock.Elapsed.TotalMilliseconds:0.0} ms"));
                } catch(Exception ex) { Console.WriteLine($"{name}: {ex.Message}"); }
            }
    }
}
