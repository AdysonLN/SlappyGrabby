using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace GrabbySlappy.Tests;

// Passing out: how it comes on and is over again (source/RpSleepy.cs), who's out and what's refused for it, what ends as you go down, how they lie
// (source/RpPassOut.cs). The built GrabbySlappy.dll outside the game (tests/Contracts/Headless.cs), on people made up in tests/Leaning/Figure.cs.
//   dotnet run            today's Debug build; how they lie against lying.txt, which is from before it was a class of its own
//   dotnet run -- write   writes lying.txt: only when they're meant to lie otherwise
//   dotnet run -- show [<dll>]   how they lie (in another build), all bones to the bit: two builds that say the same pose the same
internal static class Program {
    private static int failed;
    private static Headless h = null!;
    private static readonly IPlayerCharacter Me = Headless.Someone("Testa Probe", 0, default), Pal = Headless.Someone("Proba Secunda", 2, default);
    private const float Dt = 1 / 30f, Falls = 3, Rises = 5;

    private static int Main(string[] args) {
        Headless.Load(args is ["show", var other] ? other : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(string[] args) {
        Figure.Answers();
        var file = Path.Combine(Headless.Meta("Here"), "lying.txt");
        var lying = Lying(args is ["show", ..]);
        if(args is ["show", ..]) { foreach(var line in lying) Console.WriteLine(line); return 0; }
        if(args is ["write"]) { File.WriteAllLines(file, lying); return 0; }
        var was = File.ReadAllLines(file);
        foreach(var (before, now) in was.Zip(lying)) Check(now.Split(" | ")[0], Near(before, now), $"{now}, and was {before}");
        Check("as many as are written down", was.Length == lying.Count, $"{lying.Count}, {was.Length} in lying.txt");
        Sleeps();
        Refused();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string saw = "") {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || saw == "" ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    /// <summary>The same words, and no number off by more than the last place: another processor may round otherwise.</summary>
    private static bool Near(string a, string b) {
        string[] x = a.Split(' ', ','), y = b.Split(' ', ',');
        return x.Length == y.Length && x.Zip(y).All(p => p.First == p.Second || (float.TryParse(p.First, CultureInfo.InvariantCulture, out var m) &&
            float.TryParse(p.Second, CultureInfo.InvariantCulture, out var n) && MathF.Abs(m - n) < .0015f));
    }

    /// <summary>What has it: the class, or Plugin in a build from before that.</summary>
    private static object Its => h.Its("passedOut");
    private static object? Do(string names, params object?[] args) => names.Split('|').Select(n => Its.GetType().GetMethod(n, Headless.Any)).First(m => m != null)!.Invoke(Its, args);
    private static object? Has(string names) => names.Split('|').Select(n => Headless.Field(Its.GetType(), n)).First(f => f != null)!.GetValue(Its);
    private static void Put(string names, object? value) => names.Split('|').Select(n => Headless.Field(Its.GetType(), n)).First(f => f != null)!.SetValue(Its, value);

    // ---------------------------------------------------------------- how they lie

    private static readonly string[] Ways = ["Back", "Side", "Face", "Knees", "Wall", "Chair", "Table", "HighTable", "LowBar", "Bar", "HighBar"];

    /// <summary>Each of the ways, gone down all the way: nothing of the clock is in them then. (Lying there, they breathe by it.)</summary>
    private static List<string> Lying(bool show) {
        var said = new List<string>();
        foreach(var way in Ways) foreach(var mirror in new[] { false, true }) {
            h = Headless.Start();
            Headless.Around(Me, Pal);
            var here = new Vector3(10, 2, 5);
            var size = mirror ? .9f : 1.08f;
            var one = new Figure(Me, here, size, 30);
            Put("mine|outMine", Headless.New("OutBody", ("Stage", 1), ("Way", Array.IndexOf(Ways, way)), ("Mirror", mirror), ("At", (double)-1000), ("Shift", new Vector2(0, .1f))));
            h["lastDt"] = Dt;
            // (as if gone down long ago; and shown with nobody having had a drink)
            Its.GetType().GetFields(Headless.Any).First(f => f.Name is "shown" or "outBodies").GetValue(Its)!.GetType().GetProperty("Item")!.SetValue(Has("shown|outBodies"), Has("mine|outMine"), [Me.Address]);
            using var bits = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for(var frame = 0; frame < 3; frame++) {
                Headless.Dll.GetType("GrabbySlappy.Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
                h.Call("BoneUpdate");
                if(frame < 2) one.Stand();   // (the last: the game hasn't posed them again)
                Do("Pose|OutBodies");
                one.Into(bits);
            }
            string N(float v) => FormattableString.Invariant($"{MathF.Round(v, 3) + 0f:0.000}");
            string At(string bone) => one.At(bone) - here is var v ? $"{N(v.X)},{N(v.Y)},{N(v.Z)}" : "";
            said.Add($"{way}{(mirror ? ", the other way round" : "")} | {string.Join(" ", new[] { "n_hara", "j_sebo_c", "j_kao", "j_te_l", "j_te_r", "j_asi_b_l", "j_asi_d_l", "j_asi_d_r" }.Select(At))}" + (show ? $" bits {Convert.ToHexString(bits.GetHashAndReset())[..16]}" : ""));
        }
        return said;
    }

    // ---------------------------------------------------------------- how it comes on

    /// <summary>Somebody awake, and time going by.</summary>
    private sealed class Sleeper {
        private readonly object it = Headless.New("RpSleepy");
        private readonly Action<float, float, bool, bool, bool, float, float, float> step;
        private readonly Func<object> now;
        internal float Time;
        internal int Waves;
        internal Sleeper() {
            var of = it.GetType();
            step = of.GetMethod("Step", Headless.Any)!.CreateDelegate<Action<float, float, bool, bool, bool, float, float, float>>(it);
            now = () => of.GetProperty("Now", Headless.Any)!.GetValue(it)!;
        }
        internal string Now => now().ToString()!;
        internal float Of(string what) => (float)it.GetType().GetProperty(what, Headless.Any)!.GetValue(it)!;
        internal bool GetUp() => (bool)it.GetType().GetMethod("GetUp", Headless.Any)!.Invoke(it, null)!;
        internal void Clear() => it.GetType().GetMethod("Clear", Headless.Any)!.Invoke(it, null);
        /// <summary>Till that's so, or so many seconds have gone by. How long it took.</summary>
        internal float Go(float most, Func<bool>? till = null, float drunk = 2, bool may = true, Func<bool>? moves = null, bool sits = false, bool shaken = false) {
            var from = Time;
            while(Time - from < most && till?.Invoke() != true) {
                var had = Of("Wave");
                step(Dt, drunk, may, moves?.Invoke() == true, sits, shaken ? Dt : 0, Falls, Rises);
                if(had == 0 && Of("Wave") > 0) Waves++;
                Time += Dt;
            }
            return Time - from;
        }
        /// <summary>Drunk till they lie there.</summary>
        internal Sleeper Out() { Go(300, () => Now == "Out"); return this; }
    }

    private static void Sleeps() {
        var s = new Sleeper();
        s.Go(600, drunk: 1.6f);
        Check("less drunk than \"Gone\": never", s is { Now: "Awake", Waves: 0 }, $"{s.Now}, {s.Waves} waves");

        s = new();
        var standing = s.Go(300, () => s.Now != "Awake");
        Check("as drunk as there is: in waves, then down", s.Now == "Going" && standing is > 24 and < 40 && s.Waves >= 2, $"{s.Now} after {standing:0.0} s and {s.Waves} waves");
        var falls = s.Go(30, () => s.Now != "Going");
        Check("down: as long as the fall takes", s.Now == "Out" && MathF.Abs(falls - Falls) < .1f, $"{s.Now} after {falls:0.0} s");
        Check("not up again before it's over", !s.GetUp() && s.Now == "Out");
        s.Go(60);
        Check("over after a minute, and still down: nobody gets up by themselves", s.Now == "Out" && s.Of("Left") == 0, $"{s.Now}, {s.Of("Left"):0.0} s left");
        Check("up once they say so", s.GetUp() && s.Now == "Waking");
        var rises = s.Go(30, () => s.Now != "Waking");
        Check("awake: as long as getting up takes", s.Now == "Awake" && MathF.Abs(rises - Rises) < .1f, $"{s.Now} after {rises:0.0} s");
        var had = s.Waves;
        s.Go(119);
        Check("left alone for two minutes then, as drunk as they still are", s.Now == "Awake" && s.Waves == had, $"{s.Now}, {s.Waves - had} waves");
        s.Go(200, () => s.Now != "Awake");
        Check("...and it comes again", s.Now == "Going", s.Now);

        var sat = new Sleeper();
        var sitting = sat.Go(300, () => sat.Now != "Awake", sits: true);
        var walks = new Sleeper();
        var walking = walks.Go(300, () => walks.Now != "Awake", moves: () => true);
        Check("sat down it comes sooner, walking about later", sitting < standing && standing < walking, $"{sitting:0.0}, {standing:0.0}, {walking:0.0} s");
        var fights = new Sleeper();
        var fought = fights.Go(300, () => fights.Now != "Awake", moves: () => fights.Of("Wave") > .1f);
        Check("a key pressed in a wave buys time", fought > standing + 1 && fights.Now == "Going", $"{fought:0.0} s, {standing:0.0} without");

        s = new Sleeper().Out();
        var shaken = s.Go(60, () => s.Of("Left") <= 0, shaken: true);
        Check("shaken: over in four seconds", shaken is > 3 and < 4.2f && s.Now == "Out", $"{shaken:0.0} s");
        Check("...and up from there", s.GetUp());

        s = new();
        s.Go(300, () => s.Now == "Going");
        s.Go(Dt * 1.5f, may: false);
        Check("a fight as they go down: up again", s.Now == "Waking", s.Now);
        s = new Sleeper().Out();
        s.Go(Dt * 1.5f, may: false);
        Check("a duty as they lie there: up", s.Now == "Waking", s.Now);
        s.Go(30, () => s.Now == "Awake", may: false);
        s.Go(300, may: false);
        Check("...and nothing comes on in there", s.Now == "Awake" && s.Of("Tired") == 0, $"{s.Now}, {s.Of("Tired")}");
        s = new();
        s.Go(18);
        var tired = s.Of("Tired");
        s.Go(4.1f, may: false);
        Check("off in between: not tired any more", tired > .5f && s.Of("Tired") == 0, $"{tired:0.00}, then {s.Of("Tired"):0.00}");
        var again = s.Go(300, () => s.Now != "Awake");
        Check("...and it begins from the start", again > standing - 6, $"{again:0.0} s, {standing:0.0} from the start");

        s = new Sleeper().Out();
        s.Clear();
        Check("cleared: awake, nothing on the screen", s.Now == "Awake" && s.Of("Tired") == 0 && s.Of("Left") == 0 && s.Of("Wave") == 0);
    }

    // ---------------------------------------------------------------- who's out, and what that means

    private const string PalUid = "TESTAPAL22";
    private static void Start() {
        Headless.Around(Me, Pal);
        h = Headless.Start();
        Hears("{\"v\":1,\"h\":[]}");
        Headless.Set(Remote, "Owner", Pal.Address);
        h["lastDt"] = Dt;
    }
    private static object Remote => ((IDictionary)h.Get("remotes")!)[PalUid]!;
    private static void Hears(string state) {
        using var message = JsonDocument.Parse("{\"t\":\"state\",\"d\":" + state + "}");
        h.Call("ReceiveState", PalUid, (nint)0, message.RootElement);
    }
    private static void Drunk() => Headless.Set(h.Get("tipsiness.mine|tipsy")!, "past", 1f);
    private static void Frame(int frames = 1) { for(var i = 0; i < frames; i++) { h.Call("BoneUpdate"); h["lastDt"] = Dt; Do("Update|UpdatePassOut"); } }
    private static string Stage => Has("sleepy") is var s ? s!.GetType().GetProperty("Now", Headless.Any)!.GetValue(s)!.ToString()! : "";
    private static bool Down(int most = 3000) { for(var i = 0; i < most && Stage == "Awake"; i++) Frame(); return Stage == "Going"; }
    private static bool Guarded(IPlayerCharacter who) => (bool)h.Call("LalaGuard", who.Address)!;
    private static bool Out(IPlayerCharacter who) => Headless.Dll.GetType("GrabbySlappy.PassedOut") is { } its ? (bool)its.GetMethod("Is", Headless.Any)!.Invoke(null, [who.Address])! : (bool)h.Call("PassedOut", who.Address)!;
    private static string Said() => (string)Do("State|PassOutState")!;

    private static void Refused() {
        Start();
        Frame();
        Check("nobody's out: nobody's guarded, nothing's said", !Guarded(Me) && !Guarded(Pal) && !Out(Me) && !Out(Pal) && Said() == "", Said());

        // ---- a pair
        Hears("{\"v\":1,\"h\":[],\"rpo\":[2,1,0,10,0.2]}");
        Frame();
        Check("a pair says so: they're out, and only they're guarded", Out(Pal) && Guarded(Pal) && !Out(Me) && !Guarded(Me));
        Check("...and nobody carries them the one way", !(bool)h.Call("CarryKindOk|carryPoser.CarryKindOk", Kind("UpsideDown"), Me.Address, Pal.Address)! && (bool)h.Call("CarryKindOk|carryPoser.CarryKindOk", 0, Me.Address, Pal.Address)!);
        Hears("{\"v\":1,\"h\":[],\"rpo\":[0,0.4]}");
        Frame();
        Check("...getting up they're out still, here", Out(Pal) && Guarded(Pal));
        Frame(900);
        Check("...and up again", !Out(Pal) && !Guarded(Pal) && MathF.Abs((float)Headless.PairValue(Remote, "OutWave")! - .4f) < 1e-4f);
        Hears("{\"v\":1,\"h\":[],\"rpo\":[2,1,0,10,0.2]}");
        Frame();
        var had = Headless.PairValue(Remote, "Out");
        Hears("{\"v\":1,\"h\":[],\"rpo\":[2,1,0,10.6,0.2]}");
        Check("said again a little late: the same one goes on", ReferenceEquals(had, Headless.PairValue(Remote, "Out")));
        Headless.Around(Me);
        Frame();
        Check("...and gone: nobody's out", !Out(Pal));

        // ---- you
        Start();
        Drunk();
        h.Put(Headless.OwnHands, Headless.New("HandHold", ("Side", 0), ("Actor", Pal.Address), ("Zone", 0)), Headless.New("HandHold", ("Side", 1), ("Actor", Pal.Address), ("Zone", 0)));
        (h["kissControls.myLips.Spot|myLips.Spot|kissMine"], h["mySign"], h["phoneUse"]) = (new object[] { Pal.Address, 1234 }, 3, "Mine");
        h.Put("carries|carrying.carries", Headless.New("CarryOne", ("To", "x"), ("Target", Pal.Address)));
        h.Put("led|leading.led", Pal.Address, Headless.New("LedOne"));
        var calling = h.Get("holdHandsKey.holdHandsMode")!;
        Headless.Set(calling, "On", true);
        h["holdHandsKey.holdHandsWith"] = Pal.Address;
        bool KeyOn() => (bool)Headless.Field(calling.GetType(), "On")!.GetValue(calling)!;
        Frame();
        var called = KeyOn() && (nint)h.Get("holdHandsKey.holdHandsWith")! == Pal.Address;
        Check("too drunk: down", Down(), Stage);
        Check("the hold hands key's off, nobody called over with it", called && !KeyOn() && (nint)h.Get("holdHandsKey.holdHandsWith")! == 0,
            $"on before {called}, after {KeyOn()} with {h.Get("holdHandsKey.holdHandsWith")}");
        Check("nothing's started by you any more, nor with anybody", Out(Me) && Guarded(Me) && Guarded(Pal) && !Out(Pal));
        Check("your hands are let go of", ((Array)h.Get(Headless.OwnHands)!).Cast<object?>().All(o => o == null || (bool)Headless.Field(o.GetType(), "Releasing")!.GetValue(o)!));
        Check("no kiss, no sign, no phone, nobody carried or led", h.Get("kissControls.myLips.Spot|myLips.Spot|kissMine") == null && (int)h.Get("mySign")! == 0 && !(bool)h.Call("phone.get_IsOut")! && ((ICollection)h.Get("carries|carrying.carries")!).Count == 0
            && ((IDictionary)h.Get("led|leading.led")!).Values.Cast<object>().All(l => (bool)Headless.Field(l.GetType(), "Releasing")!.GetValue(l)!));
        Check("pairs are told", Said().StartsWith(",\"rpo\":[1,", StringComparison.Ordinal), Said());
        Frame(300);
        Check("lying there", Stage == "Out" && Said().StartsWith(",\"rpo\":[2,", StringComparison.Ordinal), $"{Stage} {Said()}");
        Hold("Hand");
        Frame(150);
        var sleepy = Has("sleepy")!;
        Check("shaken by a pair's hand: over", (float)sleepy.GetType().GetProperty("Left", Headless.Any)!.GetValue(sleepy)! == 0);
        Check("...up when you say so, and slept some of it off", (bool)sleepy.GetType().GetMethod("GetUp", Headless.Any)!.Invoke(sleepy, null)!);
        Frame();
        Check("...pairs told", Stage == "Waking" && Said().StartsWith(",\"rpo\":[3,", StringComparison.Ordinal) && (float)h.Get("tipsiness.mine|tipsy")!.GetType().GetProperty("Drunk", Headless.Any)!.GetValue(h.Get("tipsiness.mine|tipsy"))! <= .91f, $"{Stage} {Said()}");
        Frame(900);
        Check("awake: nothing's refused", Stage == "Awake" && !Out(Me) && !Guarded(Me) && !Guarded(Pal) && Said() == "", $"{Stage} {Said()}");

        // ---- turned off, logged out, or the step failed, while out
        foreach(var (why, how) in new (string, Action)[] { ("turned off", () => h.Call("endings.TurnOffEverything")), ("logged out", () => h.Call("endings.OnLogout", 0, 0)), ("the step failed", () => Do("Clear|PassOutClear")) }) {
            Start();
            Hears("{\"v\":1,\"h\":[],\"rpo\":[2,1,0,10,0.2]}");
            Drunk();
            Down();
            var was = Out(Me) && Out(Pal);
            how();
            Check($"{why} while out: nothing's refused for it any more", was && !Out(Me) && !Out(Pal) && !Guarded(Me) && !Guarded(Pal) && Said() == "" && Stage == "Awake", $"{was} {Out(Me)} {Out(Pal)} {Stage} {Said()}");
        }

        // ---- another plugin's animation, with you in it
        Start();
        Drunk();
        void Held(params nint[] who) => (h["animationSync.animHeld"], h["animationSync.animHeldAt"]) = (who, Environment.TickCount64 + 600000);
        Held(Me.Address);
        Check("too drunk in another plugin's animation: up all the same", !Down() && !Out(Me), Stage);
        Held(Pal.Address);
        Check("...without you in it: down", Down(), Stage);
        Held(Me.Address);
        Frame();
        Check("...and up again as one begins", Stage == "Waking", Stage);

        // ---- what ends is each on its own
        Start();
        Drunk();
        var ends = (Array)Field("ends");
        var tried = 0;
        var fails = ends.GetType().GetElementType()!.GetConstructors(Headless.Any).First(c => c.GetParameters().Length == 2);
        for(var i = 0; i < ends.Length; i++) ends.SetValue(fails.Invoke(["one", (Action<nint>)(_ => { tried++; throw new InvalidOperationException("made to fail"); })]), i);
        Check("each of them fails: tried all the same, down they go, and pairs are told", Down() && tried == ends.Length && tried > 5 && Said().StartsWith(",\"rpo\":[1,", StringComparison.Ordinal), $"{tried} of {ends.Length}, {Stage} {Said()}");

        // ---- the keys (Alt+S for the chat did nothing while passed out)
        var stops = Its.GetType().GetMethod("Stops", Headless.Any)!;
        var key = stops.GetParameters()[0].ParameterType;
        bool Stops(string name, bool modified) => (bool)stops.Invoke(null, [Enum.Parse(key, name), modified])!;
        Check("passed out: S alone never gets to the game", Stops("S", false));
        Check("...Alt+S does: it's another key", !Stops("S", true));
        Check("...Space doesn't, with Alt or without: they'd jump", Stops("SPACE", false) && Stops("SPACE", true));

        // ---- every frame
        Start();
        Check("nobody out: nothing for the garbage collector", Leaves() == 0, $"{Leaves()} bytes a frame");
        Hears("{\"v\":1,\"h\":[],\"rpo\":[2,1,0,10,0.2]}");
        Check("...nor while a pair lies there", Leaves() == 0 && Out(Pal), $"{Leaves()} bytes a frame");
        Start();
        Drunk();
        h["RpPassOut"] = false;
        Check("not wanted: never", !Down(), Stage);
    }

    private static object Field(string name) => (Its.GetType().GetFields(Headless.Any).FirstOrDefault(f => f.Name == name || f.Name.Contains($"<{name}>")) ?? throw new MissingFieldException(name)).GetValue(Its)!;
    /// <summary>What a frame of it leaves, once it's going.</summary>
    private static long Leaves() {
        var update = Its.GetType().GetMethod("Update", Headless.Any)!.CreateDelegate<Action>(Its);
        for(var i = 0; i < 50; i++) update();
        // (what the game's made up answers leave isn't the plugin's)
        long from = GC.GetAllocatedBytesForCurrentThread(), made = StandIn.Bytes;
        for(var i = 0; i < 100; i++) update();
        return (GC.GetAllocatedBytesForCurrentThread() - from - (StandIn.Bytes - made)) / 100;
    }
    private static int Kind(string which) => (int)Headless.Dll.GetType("GrabbySlappy.CarryData")!.GetField(which, Headless.Any)!.GetValue(null)!;
    /// <summary>A pair's hand on you.</summary>
    private static void Hold(string kind) {
        var all = (Array)Headless.Field(Headless.Dll.GetType("GrabbySlappy.ZoneDef")!, "All")!.GetValue(null)!;
        var zone = Enumerable.Range(0, all.Length).First(i => all.GetValue(i)!.GetType().GetProperty("Kind")!.GetValue(all.GetValue(i))!.ToString() == kind);
        Headless.HandItems(Remote).SetValue(Headless.New("HandHold", ("Side", 0), ("Actor", Me.Address), ("Zone", zone)), 0);
    }
}
