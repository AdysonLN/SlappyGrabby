using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Whose look a liquid has, and which stand-ins it's on (source/CumStyle.cs, CumLooks.cs, FluidSlots.cs).</summary>
internal static class LookCases {
    private const int Pairs = 9;
    private static Headless h = null!;
    /// <summary>You, then your pairs.</summary>
    private static nint[] who = [];

    private static void Run() {
        var people = Enumerable.Range(0, Pairs + 1).Select(i => Headless.Someone(i == 0 ? "Testa Probe" : $"Proba {(char)('A' + i)}", i * 2, new(100 + i, 5, 80))).ToArray();
        Headless.Around(people);
        who = people.Select(p => p.Address).ToArray();
        h = Headless.Start();
        var remotes = Enumerable.Range(1, Pairs).SelectMany(i => new object?[] { $"TESTAPAL{i}", Headless.New("RemotePlayer", ("Uid", $"TESTAPAL{i}"), ("Owner", who[i])) }).ToArray();
        h.Put("remotes", remotes);
        Numbers();
        Whose();
    }

    /// <summary>That pair's own way of coming, as sent.</summary>
    private static void Theirs(int pair, float amount, Vector3 colour, bool splats = false) =>
        Headless.Set(((System.Collections.IDictionary)h.Get("remotes")!)[$"TESTAPAL{pair}"]!, "CumStyle", Headless.New("CumStyle", ("Amount", amount), ("Color", colour), ("Splats", splats)));
    private static string Look(nint from) => (string)h.Call("fluidLooks.LookOf", from)!;
    private static float Most(params nint[] coming) => (float)h.Call("fluidLooks.AmountMost", coming.ToList())!;

    private static void Whose() {
        (h["CumColor"], h["CumSplats"], h["CumAmount"]) = (new Vector3(1, .5f, 0), false, 1f);
        Theirs(1, 2.5f, new(0, 0, 1), splats: true);
        Theirs(2, .5f, new(0, 1, 0));
        Check("your look: as you've set it, whoever nobody is said to be you", Look(who[0]) == "cumshot/silver|ff8000" && Look(0) == Look(who[0]), Look(who[0]));
        Check("...a pair's: as they've set it", Look(who[1]) == "cumsplat/silver|0000ff" && Look(who[2]) == "cumshot/silver|00ff00", $"{Look(who[1])} {Look(who[2])}");
        Check("...a pair's who sent none: yours", Look(who[3]) == Look(who[0]), Look(who[3]));
        Check("how much there may be: yours while nobody else comes", Most() == 1);
        Check("...with others the most any of you wants", Most(who[2]) == 1 && Most(who[2], who[1]) == 2.5f && Most(who[3]) == 1, $"{Most(who[2])} {Most(who[2], who[1])}");
        h["CumAmount"] = 9f;
        Check("...and never more than three times as much", Most(who[1]) == 3);
        h["CumAmount"] = 1f;
        h.Put("otherClimaxes", Headless.New("OtherClimax", ("Actor", who[1])));
        Check("...asked with those coming now", (int)Headless.PluginType.GetProperty("ShotPiecesUsed", Headless.Any)!.GetValue(h.Plugin)! == 80 && (int)Headless.PluginType.GetProperty("StrandsUsed", Headless.Any)!.GetValue(h.Plugin)! == 15);
        h.Put("otherClimaxes");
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
