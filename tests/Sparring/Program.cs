using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy {
    /// <summary>(Stands in for the plugin's: what FightSparring.cs takes from the fight.)</summary>
    internal static class FightRules {
        internal const int FightMaxHp = 100;
        internal const float FightCritChance = 0.15f, FightCritTimes = 1.5f, FightBlockTimes = 0.4f, FightStaggerTime = 2f;
        internal const double FightReviveWait = 5, FightUpTime = 0.9;
        internal static readonly (int Damage, float Stagger)[] FightMoves = { (4, 0f), (9, 0f), (18, 0.2f), (26, 0.25f) };
        internal sealed class FightSide {
            public bool In, Block, Stagger, Down, DownMirror;
            public int Hp = FightMaxHp, AttackCount = -1, AttackKind, DownPose;
            public double AttackAt = -100, DownAt = -100, UpAt = -100, FlinchAt = -100, HeadAt = -100;
            public float BlockWeight, FlinchSize;
        }
    }
}

namespace GrabbySlappy.Tests {
    // The one of your own you fight: an actor, or the test copy. First source/FightSparring.cs by itself, then the fight around it as the built
    // GrabbySlappy.dll has it, outside the game.
    //   dotnet run            today's Debug build
    //   dotnet run -- <dll>   another one
    internal static class Program {
        private const nint Actor = 0x1000, Another = 0x2000;
        private static int failed;

        private static void Check(string what, bool right, object? saw = null) {
            Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
            if(!right) failed++;
        }

        private static int Main(string[] args) {
            Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
            Beaten();
            LeftOrGone();
            Copy();
            Swings();
            Built();
            Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
            return failed;
        }

        // ---- by itself

        /// <summary>Always this roll: 0.5 - no critical hit, no stagger; the copy punches.</summary>
        private sealed class Always(double roll) : Random {
            public override double NextDouble() => roll;
            public override int Next(int most) => 0;
        }
        private static readonly Random Even = new Always(0.5);

        private static FightSparring Started(bool copy = false) { var s = new FightSparring(); s.Start(Actor, copy, 100); return s; }
        private static FightSparring.Hit Beat(FightSparring s, double now) { FightSparring.Hit hit = default; while(!s.Down) hit = s.Take(3, now, Even); return hit; }

        private static void Beaten() {
            var s = new FightSparring();
            Check("nobody yet: nothing to pose", !s.Busy(0) && !s.Fighting && s.Who == 0);
            s = Started();
            Check("an actor in the fight: fresh", s is { Fighting: true, Down: false, Who: Actor, IsCopy: false, Side.Hp: 100 } && s.Busy(100));
            var hit = s.Take(1, 101, Even);
            Check("a kick: 9 off", hit == new FightSparring.Hit(9, false, false, false, false) && s.Side.Hp == 91, hit);
            hit = s.Take(3, 101, new Always(0));
            Check("a heavy kick, critical: half as much again, and it staggers", hit == new FightSparring.Hit(39, true, false, true, false), hit);
            Check("...for 2 s", s.Tick(102.9, false, Even) == -1 && s.Side.Stagger && s.Tick(103.1, false, Even) == -1 && !s.Side.Stagger);
            s.Swing(0, 104);
            hit = Beat(s, 104);
            Check("beaten: out of the fight, lying there", hit.Beaten && s is { Fighting: false, Down: true } && s.Busy(104) && !s.Lands(200, out _), hit);
            s.Leave(104);
            s.Tick(108.9, false, Even);
            Check("the fight won with that: it still lies there", s.Down);
            s.Tick(109, false, Even);
            Check("5 s later it gets up, fresh, whether there's a fight or not", s is { Down: false, Fighting: false, Side.Hp: 100 } && s.Side.UpAt == 109 && s.Busy(109.8));
            Check("...and is left alone once it's up", !s.Busy(110));

            s = Started();
            Beat(s, 101);
            s.Start(Actor, false, 102);
            Check("again while it lies there: up off the floor, not snapped up", s is { Fighting: true, Down: false, Side.UpAt: 102 });
            s.Tick(106, false, Even);
            Check("...and not once more when it would have got up", s.Side.UpAt == 102);
            s.Leave(107);
            s.Start(Another, false, 107);
            Check("another one after it: nothing of the first's on it", s is { Who: Another, Side.UpAt: -100, Side.HeadAt: -100 });
        }

        private static void LeftOrGone() {
            var s = Started();
            s.Take(1, 101, Even);
            s.Swing(0, 102);
            s.Leave(101);
            Check("you leave: it's out, standing, and your last swing goes nowhere", s is { Fighting: false, Down: false } && !s.Busy(101) && !s.Lands(200, out _));
            foreach(var down in new[] { false, true }) {
                s = Started();
                s.Swing(0, 102);
                if(down) Beat(s, 101);
                s.Gone();
                Check($"taken away {(down ? "lying there" : "in the middle")}: nothing left for who's at its address next", s is { Who: 0, Fighting: false, Down: false } && !s.Busy(101) && !s.Lands(200, out _));
                s.Start(Actor, false, 103);
                Check("...a new one there starts fresh", s is { Fighting: true, Side: { Hp: 100, UpAt: -100 } });
            }
        }

        private static void Copy() {
            var s = Started(copy: true);
            Check("the copy: nothing for 2 s", s.Tick(101.9, false, Even) == -1);
            Check("...then it punches", s.Tick(102, false, Even) == 0 && s.Side is { AttackAt: 102, AttackCount: 1 });
            Check("...not right again", s.Tick(102.1, false, Even) == -1);
            Check("...and not one who's down", s.Tick(110, true, Even) == -1);
            Check("...or it blocks", s.Tick(110, false, new Always(0.1)) == -1 && s.Side.Block);
            var hit = s.Take(1, 110, Even);
            Check("blocked: much less", hit is { Taken: 4, Blocked: true }, hit);
            s.HitsBack = false;
            Check("not hitting back: it doesn't, nor blocks", s.Tick(120, false, Even) == -1 && !s.Side.Block);
            s.HitsBack = true;
            Beat(s, 120);
            Check("knocked out it stays in the fight", s is { Fighting: true, Down: true } && s.Tick(126.9, false, Even) == -1 && s.Down);
            s.Tick(127, false, Even);
            Check("...and gets up to fight on after 7 s", s is { Fighting: true, Down: false, Side.Hp: 100 });
            Beat(s, 130);
            s.Leave(131);
            Check("the fight over: up at once", s is { Fighting: false, Down: false, Side.UpAt: 131 });
            s = Started();
            var swung = 0;
            for(var now = 100.0; now < 160; now += 0.1) if(s.Tick(now, false, Even) >= 0) swung++;
            Check("an actor never swings back", swung == 0 && s.Side.AttackCount == 0, swung);
        }

        private static void Swings() {
            var s = Started();
            s.Swing(2, 101);
            s.Swing(1, 100.5);
            Check("a swing isn't there before its time", !s.Lands(100.4, out _));
            Check("...then once", s.Lands(100.5, out var kind) && kind == 1 && !s.Lands(100.5, out _));
            for(var i = 0; i < 40; i++) s.Swing(0, 102);
            var all = 0;
            while(s.Lands(103, out _)) all++;
            Check("no more than 16 on their way", all == 16, all);
        }

        // ---- the built one

        private static void Built() {
            var h = Headless.Start();
            IGameObject me = Headless.Someone("Testa Probe", 0, default), stranger = Headless.Someone("Invented Passer", 6, default),
                one = Headless.Someone("Slappy Actor", 240, default), two = Headless.Someone("Slappy Doll", 241, default);
            Headless.Around(me, stranger, one, two);
            Headless.Answer("IObjectTable.LocalPlayer", _ => me);
            IGameObject? target = null;
            Headless.Answer("ITargetManager.Target", _ => target);
            var said = new List<string>();
            foreach(var print in new[] { "IChatGui.Print", "IChatGui.PrintError" }) Headless.Answer(print, args => { said.Add(string.Join(" ", args)); return null; });

            var sparring = h.Get("fightSparring")!;
            object? Of(string name) => sparring.GetType().GetProperty(name)!.GetValue(sparring);
            nint Who() => (nint)Of("Who")!;
            bool Fighting() => (bool)Of("Fighting")!;
            void Actors(params IGameObject[] now) {
                h.Put("actors", now.Select(a => Headless.New("ActorOne", ("Address", a.Address), ("Drawn", true))).ToArray());
                h.Call("ActorsChanged");
            }
            void Fight(IGameObject? at) { target = at; said.Clear(); h.Call("FightCommand", ""); }

            if(h.Its("fight") != h.Plugin) {
                h.Put("fightStruckAt", "old", 96.0, "recent", 96.1);
                h.Put("fightGone", "old", 70.0, "recent", 70.1);
                h.Call("UpdateFight", 100.0, false);
                var hits = (IDictionary)h.Get("fightStruckAt")!;
                var gone = (IDictionary)h.Get("fightGone")!;
                Check("only hits less than 4 s ago are kept", hits.Count == 1 && hits.Contains("recent"));
                Check("only departures less than 30 s ago are kept", gone.Count == 1 && gone.Contains("recent"));
            }
            {
                var denied = (IDictionary)h.Get("fightDenied")!;
                void Deny(string uid) => h.Call("DenyConsent", Enum.Parse(Headless.Kind("ConsentKind")!, "Fight"), uid);
                Deny("first");
                Deny("second");
                Check("two told no: neither's asked for again for now", (bool)h.Call("FightToldNo", "first")! && (bool)h.Call("FightToldNo", "second")!);
                denied["first"] = DateTime.UtcNow.AddSeconds(-1);
                Deny("third");
                Check("a no that's run out isn't kept", denied.Count == 2 && !denied.Contains("first"), denied.Count);
                h.Call("ConsentsForget");
                Check("logged out: none is", denied.Count == 0, denied.Count);
            }
            {
                var was = (bool[])h.Get("fightKeyWas")!;
                Array.Clear(was);
                Headless.Set(h.Get("fightMe")!, "Down", true);
                h["keys.typingNow"] = true;
                h.Call("FightKeysTick");
                Check("typing: a fight key counts as down till it's let go of, no press as the typing ends", was.All(w => w), string.Join(",", was));
                h["keys.typingNow"] = false;
                Headless.Set(h.Get("fightMe")!, "Down", false);
            }

            Actors(one, two);
            Fight(stranger);
            Check("built, a stranger targeted: no fight", !(bool)h.Get("fightOn")! && Who() == 0);
            Fight(one);
            Check("an actor targeted: a fight at once, nobody asked", (bool)h.Get("fightOn")! && Fighting() && Who() == one.Address && ((IDictionary)h.Get("fightInvited")!).Count == 0, string.Join("; ", said));
            Fight(two);
            Check("a second one: refused, and said so", Who() == one.Address && said.Count == 1 && said[0].Contains("one at a time"), string.Join("; ", said));
            var text = new StringBuilder();
            if(h.Its("fight").GetType().GetMethod("FightState", Headless.Any)!.ReturnType == typeof(string)) text.Append(h.Call("FightState"));
            else h.Call("FightState", text);
            var sent = text.ToString();
            Check("nobody's told who it is", sent.Contains("\"m\":[]"), sent);
            Actors(two);
            Check("taken away in the middle: it's out, there and then", Who() == 0 && !Fighting());
            Actors(one, two);
            Check("...and a new one at its address isn't in it", Who() == 0 && !Fighting());
            h.Call("FightEnd", "");

            foreach(var (what, field, value, none) in new[] {
                ("carried", "carries|carrying.carries", Headless.New("CarryOne", ("Target", one.Address), ("On", true)), Array.Empty<object>()),
                ("in a DPS", "myDps|dps.myDps", Headless.New("MyDps", ("Target", one.Address)), Array.Empty<object>()),
            }) {
                h.Put(field, value);
                Fight(one);
                Check($"{what}: refused, and said so", Who() == 0 && !(bool)h.Get("fightOn")! && said.Count == 1, string.Join("; ", said));
                h.Put(field, none);
            }
            Fight(one);
            Check("neither any more: a fight", Fighting());
            h.Call("ActorsRemoveAll");
            Check("all actors gone (off, logged out): it too", Who() == 0 && !Fighting());
        }
    }
}
