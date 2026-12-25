using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GrabbySlappy {
    /// <summary>(Stands in for the plugin's: StandardMovement.cs only writes down in it what's to be put back.)</summary>
    internal sealed class Settings {
        public bool LegacyWasOn;
    }
}

namespace GrabbySlappy.Tests {
    // Legacy movement is switched to standard while there's a reason, and comes back. First source/StandardMovement.cs by itself, then what the
    // built GrabbySlappy.dll goes by, outside the game.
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
            Alone();
            Reasons();
            Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
            return failed;
        }

        // ---- by itself

        /// <summary>A game with the one setting, sixty frames a second.</summary>
        private sealed class Game {
            public uint? Mode = StandardMovement.Legacy;
            public readonly Settings Settings = new();
            public readonly List<uint> Set = new();
            public int Saves;
            public double Now = 100;
            private readonly StandardMovement movement;
            public Game() => movement = new(Settings, () => Saves++, () => Mode, mode => { Set.Add(mode); Mode = mode; }, _ => { });

            public Game For(double seconds, StandardWhy why = StandardWhy.None) {
                for(var till = Now + seconds; Now < till; Now += 1 / 60.0) movement.Tick(Now, why);
                return this;
            }
            public void GiveBack() => movement.GiveBack();
            public string Is => $"mode {Mode}, to be put back {Settings.LegacyWasOn}, set {string.Join(",", Set)}, saved {Saves}";
        }

        private static void Alone() {
            var g = new Game().For(10);
            Check("no reason: nothing's touched", g is { Mode: 1, Settings.LegacyWasOn: false, Set.Count: 0, Saves: 0 }, g.Is);
            g.For(10, StandardWhy.Following);
            Check("a reason: standard, once, and written down", g is { Mode: 0, Settings.LegacyWasOn: true, Set.Count: 1, Saves: 1 }, g.Is);
            g.For(10, StandardWhy.Carrying | StandardWhy.Phone);
            Check("one reason after another: stays, however long", g is { Mode: 0, Set.Count: 1 }, g.Is);
            for(var i = 0; i < 10; i++) g.For(1).For(0.1, StandardWhy.Following);
            Check("a second without one, again and again: stays", g is { Mode: 0, Set.Count: 1 }, g.Is);
            g.For(1);
            Check("a second without one: not back yet", g is { Mode: 0, Settings.LegacyWasOn: true }, g.Is);
            g.For(5);
            Check("none any more: legacy again, once", g is { Mode: 1, Settings.LegacyWasOn: false, Set.Count: 2, Saves: 2 }, g.Is);

            g = new Game { Mode = 0 }.For(5, StandardWhy.Fight).For(5);
            Check("standard is your own choice: never touched", g is { Mode: 0, Settings.LegacyWasOn: false, Set.Count: 0, Saves: 0 }, g.Is);

            g = new Game().For(5, StandardWhy.Phone);
            g.GiveBack();
            Check("turned off: back at once", g is { Mode: 1, Settings.LegacyWasOn: false }, g.Is);
            g.GiveBack();
            Check("...and only once", g.Set.Count == 2, g.Is);
        }

        // ---- the built one

        /// <summary>All that needs it counts, whatever else is going on (it was two callers, each knowing some of it).</summary>
        private static void Reasons() {
            var h = Headless.Start();
            string Now() => h.Call("get_StandardWhyNow")!.ToString()!;
            Check("built: no reason", Now() == "None", Now());
            h["phoneUp"] = true;
            Check("...the phone out", Now() == "Phone", Now());
            h["fightOn"] = true;
            h["followingPair"] = true;
            Check("...following and in a fight with it", Now() == "Following, Phone, Fight", Now());
            h["phoneUp"] = h["fightOn"] = h["followingPair"] = false;
            h.Put("carries", Headless.New("CarryOne", ("On", true)));
            Check("...carrying alone", Now() == "Carrying", Now());
        }
    }
}
