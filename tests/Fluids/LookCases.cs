using System;
using System.Collections.Generic;
using System.Linq;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Whose look a liquid has, and which stand-ins it's on (source/CumStyle.cs, CumLooks.cs, FluidSlots.cs).</summary>
internal static class LookCases {
    private static Headless h = null!;

    private static void Run() {
        Headless.Around(Headless.Someone("Testa Probe", 0, new(100, 5, 80)));
        h = Headless.Start();
        Numbers();
    }

    /// <summary>The stand-ins' numbers, as they were at 59338f06: kept in the made ones' keys.</summary>
    private static void Numbers() {
        var of = Headless.Dll.GetType("GrabbySlappy.FluidSlots", true)!;
        var named = of.GetFields(Headless.Any).ToDictionary(f => f.Name, f => f.GetValue(null) switch { nint[] some => string.Join(" ", some), var one => $"{one}" });
        var were = new Dictionary<string, string> {
            ["Drip"] = "7", ["Shots"] = "8 9", ["Kept"] = "20 21 22 23 24 25", ["FloodStreams"] = "34 35", ["FloodPool"] = "36", ["StringDrip"] = "37", ["PullRope"] = "38",
            ["OthersShots"] = "39 40 41 42 43 44", ["Squirt"] = "45", ["Milk"] = "46", ["Drool"] = "47",
        };
        Check("each liquid's stand-ins have the numbers they had", were.Count == named.Count && were.All(w => named.GetValueOrDefault(w.Key) == w.Value), string.Join(", ", named));
        nint[] Those(Func<nint, bool> which) => Enumerable.Range(-2, 300).Select(n => (nint)n).Where(which).ToArray();
        var all = were.Values.SelectMany(w => w.Split(' ')).Select(nint.Parse).ToArray();
        Check("...no two the same", all.Distinct().Count() == all.Length);
        bool Asks(string what, nint slot) => (bool)of.GetMethod(what, Headless.Any)!.Invoke(null, [slot])!;
        Check("...each known for a liquid's, no other number is", Those(n => Asks("Any", n)).SequenceEqual(all.Order()));
        Check("...what's kept, the flood and the strings: lying there", string.Join(" ", Those(n => Asks("Lying", n))) == "20 21 22 23 24 25 34 35 36 37");
        // (the phone 1, the test toy 2, the selfie stick 3, the remote's toys 50 to 53, toys in the hands 56 and 57, the props' from 100 on)
        nint[] others = [1, 2, 3, 50, 51, 52, 53, 56, 57, .. Enumerable.Range(100, 64).Select(n => (nint)n), 170, .. Enumerable.Range(200, 24).Select(n => (nint)n)];
        Check("a stand-in that's a thing, not a leash on somebody: these and the others'", Those(n => (bool)h.Call("PropStandInSlot", n)!).SequenceEqual(all.Concat(others).Order()));
    }
}
