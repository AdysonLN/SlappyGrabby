using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy {
    /// <summary>(Stands in for the plugin's: StandardMovement.cs only writes down in it what's to be put back.)</summary>
    internal sealed class Settings {
        public bool LegacyWasOn;
        public List<ulong> LegacyWasOnOf = new();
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
            Closed();
            Characters();
            Built();
            Reasons();
            PendingJump();
            LeaderOffset();
            FightKeys();
            Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
            return failed;
        }

        // ---- by itself

        /// <summary>A game with the one setting, sixty frames a second. A character logging in brings their own.</summary>
        private sealed class Game {
            public uint? Mode = StandardMovement.Legacy;
            public ulong Who = 1;
            public bool Deaf;   // (what's set isn't taken)
            public readonly Settings Settings;
            public readonly List<uint> Set = new();
            public int Saves;
            public double Now = 100;
            private readonly StandardMovement movement;
            public Game(Settings? kept = null) {
                Settings = kept ?? new();
                movement = new(Settings, () => Saves++, () => Who, () => Mode, mode => { Set.Add(mode); if(!Deaf) Mode = mode; }, _ => { });
            }

            public Game For(double seconds, StandardWhy why = StandardWhy.None) {
                for(var till = Now + seconds; Now < till; Now += 1 / 60.0) movement.Tick(Now, why);
                return this;
            }
            public void GiveBack() => movement.GiveBack();
            public string Is => $"mode {Mode}, to be put back {Settings.LegacyWasOn} [{string.Join(",", Settings.LegacyWasOnOf)}], set {string.Join(",", Set)}, saved {Saves}";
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

        /// <summary>The game closed, or you logged out, with it on standard: back once you're there, not before (#48).</summary>
        private static void Closed() {
            var kept = new Game().For(5, StandardWhy.Following).Settings;
            var g = new Game(kept) { Who = 0, Mode = 1 }.For(60);
            Check("the title screen: nothing's done, and it's still written down", g is { Set.Count: 0, Saves: 0, Settings.LegacyWasOn: true }, g.Is);
            (g.Who, g.Mode) = (1, 0);
            g.For(1);
            Check("just logged in: not at once", g.Set.Count == 0, g.Is);
            g.For(5);
            Check("...then legacy again", g is { Mode: 1, Settings.LegacyWasOn: false, Settings.LegacyWasOnOf.Count: 0, Saves: 1 }, g.Is);

            g = new Game { Deaf = true };
            g.For(1, StandardWhy.Phone);
            g.Mode = 0;
            g.For(10);
            Check("the game doesn't take it: tried again, still written down", g is { Mode: 0, Settings.LegacyWasOn: true, Set.Count: > 3 }, g.Is);
            g.GiveBack();
            Check("...turned off then: the same", g.Settings.LegacyWasOn, g.Is);
            g.Deaf = false;
            g.For(5);
            Check("...once it does: done", g is { Mode: 1, Settings.LegacyWasOn: false }, g.Is);

            g = new Game().For(1, StandardWhy.Phone).For(1.6);
            g.Mode = 0;
            g.For(5);
            Check("standard again right after it was put back (your settings came in late): once more", g is { Mode: 1, Settings.LegacyWasOn: false }, g.Is);

            g = new Game().For(1, StandardWhy.Phone);
            g.Who = 0;
            g.GiveBack();
            Check("turned off between areas: not yet", g is { Mode: 0, Settings.LegacyWasOn: true }, g.Is);
            g.Who = 1;
            g.For(5);
            Check("...once you're there", g is { Mode: 1, Settings.LegacyWasOn: false }, g.Is);

            g = new Game().For(1, StandardWhy.Following);
            g.Mode = 1;
            g.For(5, StandardWhy.Following);
            Check("set to legacy by yourself meanwhile: left alone", g is { Mode: 1, Set.Count: 1 }, g.Is);
            g.For(5);
            Check("...and nothing's left to put back", g is { Mode: 1, Set.Count: 1, Settings.LegacyWasOn: false }, g.Is);
        }

        private static void Characters() {
            var g = new Game().For(1, StandardWhy.Following);
            (g.Who, g.Mode) = (0, 0);
            g.For(5);
            g.Who = 2;
            g.For(30);
            Check("another character, on standard by choice: theirs isn't touched", g is { Mode: 0, Set.Count: 1, Settings.LegacyWasOn: true }, g.Is);
            g.Mode = 1;
            g.For(1, StandardWhy.Fight);
            Check("...one on legacy: written down beside the first", g.Mode == 0 && g.Settings.LegacyWasOnOf.SequenceEqual([1ul, 2ul]), g.Is);
            g.For(5);
            Check("...and put back, the first one's kept", g is { Mode: 1, Settings.LegacyWasOn: true } && g.Settings.LegacyWasOnOf.SequenceEqual([1ul]), g.Is);
            (g.Who, g.Mode) = (1, 0);
            g.For(5);
            Check("the first one again: put back too", g is { Mode: 1, Settings.LegacyWasOn: false, Settings.LegacyWasOnOf.Count: 0 }, g.Is);

            g = new Game(new Settings { LegacyWasOn = true }) { Mode = 0 }.For(5);
            Check("written down by an older version, without whose: put back", g is { Mode: 1, Settings.LegacyWasOn: false }, g.Is);
            g = new Game(new Settings { LegacyWasOn = false, LegacyWasOnOf = { 1 } }) { Mode = 0 }.For(5);
            Check("...put back by an older version, which left whose: not again", g is { Mode: 0, Set.Count: 0 }, g.Is);
        }

        // ---- the built one

        /// <summary>At the title screen nothing is put back, whatever is still to be.</summary>
        private static void Built() {
            Headless.Around();
            Headless.Answer("IClientState.IsLoggedIn", _ => false);
            var h = Headless.Start();
            h["LegacyWasOn"] = true;
            foreach(var call in new[] { "walker.LegacyMovementOff", "walker.LegacyMovementBack" }) h.Call(call);
            Check("built, nobody logged in: still written down", (bool)Headless.Field(Headless.SettingsType, "LegacyWasOn")!.GetValue(h.Settings)!);
        }

        /// <summary>All that needs it counts, whatever else is going on (it was two callers, each knowing some of it).</summary>
        private static void Reasons() {
            var h = Headless.Start();
            string Now() => h.Call("following.StandardWhyNow", h.Call("phone.get_IsOut"), h.Call("fight.get_Active"))!.ToString()!;
            Check("built: no reason", Now() == "None", Now());
            h["phoneUse"] = "Mine";
            Check("...the phone out", Now() == "Phone", Now());
            h["fightOn"] = true;
            h["followingPair|following.followingPair"] = true;
            Check("...following and in a fight with it", Now() == "Following, Phone, Fight", Now());
            h["phoneUse"] = "Away";
            h["fightOn"] = h["followingPair|following.followingPair"] = false;
            h.Put("carries|carrying.carries", Headless.New("CarryOne", ("On", true)));
            Check("...carrying alone", Now() == "Carrying", Now());
        }

        private static void PendingJump() {
            var h = Headless.Start();
            h["walker.softJump"] = true;
            h["walker.softJumpAt"] = DateTime.UtcNow.AddMilliseconds(200);
            h.Call("walker.End");
            Check("turned off: no hop waiting when you walk again", h.Get("walker.softJump") is false && h.Get("walker.softJumpAt") == null);
        }

        private static void LeaderOffset() {
            var h = Headless.Start();
            const string offset = "following.leaderOffset.";
            h[offset + "lastWritten"] = Vector3.UnitZ;
            h[offset + "writtenFacing"] = MathF.PI / 2;
            void Read(float seen, float step) => h.Call(offset + "LearnLeader", Vector3.UnitX * seen, step);
            Read(0.2f, 0);
            Read(1, 0.02f);
            Read(1, 0);
            Read(1, 0);
            Check("readings on either limit don't count for the leader", h.Get(offset + "mode") is 0);
            Read(1, 0);
            Check("three clear readings show the offset turns with the leader", h.Get(offset + "mode") is 2);
        }

        /// <summary>1 to 5 and F are the fight's only once somebody's in it.</summary>
        private static void FightKeys() {
            var h = Headless.Start();
            bool Taken() => (bool)h.Call("get_FightTakesKeys")!;
            Check("no fight: the keys are the game's", !Taken());
            h.Call("FightStart");
            h.Put("fightInvited", "HERS", 0.0);
            Check("somebody asked, nobody in it yet: still the game's", !Taken());
            h.Put("fightGroup", "HERS", Headless.New("FightMember"));
            Check("one in it: the fight's", Taken());
            h.Call("FightEnd", "");
            Check("over: the game's again", !Taken());
            h.Call("FightStart");
            Headless.Set(Headless.Field(h.Get("fightSparring")!.GetType(), "Side")!.GetValue(h.Get("fightSparring"))!, "In", true);
            Check("an actor of yours or the test copy: the fight's", Taken());
            h.Call("FightEnd", "");
            Headless.Set(h.Get("fightMe")!, "Down", true);
            Check("knocked out: the fight's, till you're up", Taken());
        }
    }
}
