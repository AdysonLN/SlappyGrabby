using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using Framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace GrabbySlappy.Tests;

// Which props there are and what becomes of them: taken in a hand, put away, lent, in a pack, too many, their owner gone, all of them gone
// while one's poured, over to the next zone, whose have a model, one that fails - and where they're drawn. The built dll outside the game
// (tests/Contracts/Headless.cs), two made-up people. props.txt was written by the build before Props was taken out of Plugin (cf820e4d).
//   dotnet run            today's Debug build
//   dotnet run -- write   props.txt anew: only for a new case, never to make this pass
//   dotnet run -- times   how long a frame with eight of them takes, and what it leaves for the garbage collector
internal static unsafe class Program {
    private static readonly Vector3 Stood = new(100, 5, 80), There = new(101.5f, 5, 80);
    private static readonly List<string> seen = new();
    private static Headless h = null!;
    private static IPlayerCharacter mine = null!, theirs = null!;
    private static nint me, pal;
    private static FFXIVClientStructs.Havok.Animation.Rig.hkaPose* myPose, palPose;
    private static readonly HashSet<ConditionFlag> on = new();
    private static int frame, failed;
    private static TimeSpan now;                           // (the plugin's clock: a sixtieth of a second on with each frame)

    private static void Check(bool right, string what, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(args is ["times", var other] ? other : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args);   // (Dalamud's types are there only from here on)
    }

    private static int Run(string[] args) {
        Start();
        if(args is ["times", ..]) { Times(); return 0; }
        // (all of it twice, and the second time's looked at: how a hand has each thing is worked out beside the frames, and known by then)
        for(var pass = 1; pass <= 2; pass++) {
            seen.Clear();
            Clock(TimeSpan.FromSeconds(pass * 100000));
            frame = pass * 100000;
            foreach(var part in new Action[] { Hands, PutDown, Lent, Packs, Many, OwnerGone, Poured, Zones, Room, Fails }) part();
        }
        if(args is ["write"]) File.WriteAllLines(Path.Combine(Headless.Meta("Here"), "props.txt"), seen);
        var were = File.ReadAllLines(Path.Combine(Headless.Meta("Here"), "props.txt"));
        Check(were.Select(Case).SequenceEqual(seen.Select(Case)), "the cases are those of props.txt");
        foreach(var part in seen.Zip(were).GroupBy(p => Case(p.First).Split(',')[0])) {
            var off = part.Where(p => !Same(p.First, p.Second)).Select(p => $"\n       now {p.First}\n       was {p.Second}").ToList();
            Check(off.Count == 0, $"{part.Key}: as it was, {part.Count()} times", string.Concat(off.Take(4)));
        }
        Garbage();
        BodyChanges();
        Waiting();
        ArmRates();
        SharedRoom();
        BallsAtPeople();
        PairHit();
        DartRounds();
        Baskets();
        BallAgain();
        OffersGone();
        BurntGone();
        LeftBehind();
        TestPropsGone();
        TestPropPlaces();
        typeof(Program).GetMethod(nameof(DyeRows), Headless.Any)!.MakeGenericMethod(Headless.Dll.GetType("SlappyProps.PropRig", true)!).Invoke(null, null);
        // (the one failure is made)
        foreach(var e in h.Errors.Where(e => e.Contains("props]") && !e.Contains("one's put away"))) Check(false, e[..Math.Min(e.Length, 1500)]);
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static string Case(string line) => line[..line.IndexOf(": ", StringComparison.Ordinal)];
    /// <summary>Word by word; a number by about. What's in a hand moves a little, by the time of the day (the same on every screen).</summary>
    private static bool Same(string a, string b) {
        var by = Case(b).EndsWith(Held) ? .15 : 1e-3;
        var (now, was) = (a.Split(' '), b.Split(' '));
        return now.Length == was.Length && now.Zip(was).All(p => p.First == p.Second || double.TryParse(p.First, CultureInfo.InvariantCulture, out var x) && double.TryParse(p.Second, CultureInfo.InvariantCulture, out var y) && Math.Abs(x - y) < by);
    }
    private const string Held = " (in a hand)";
    private static void See(string what, string saw) => seen.Add($"{what}: {saw}");

    // ---- by name, wherever it is

    private static object? Of(object on, string name) => (Headless.Field(on.GetType(), name) ?? throw new MissingFieldException(on.GetType().Name, name)).GetValue(on);
    /// <summary>A method of the plugin's, or of a part of it: "props.Equip". What isn't given is as it is by default.</summary>
    private static (object? Gave, object?[] With) Do(string name, params object?[] args) {
        var dot = name.LastIndexOf('.');
        var on = dot < 0 ? h.Plugin : h.Get(name[..dot])!;
        var method = on.GetType().GetMethods(Headless.Any).Where(m => m.Name == name[(dot + 1)..] && m.GetParameters().Length >= args.Length && m.GetParameters().Skip(args.Length).All(p => p.HasDefaultValue)).MinBy(m => m.GetParameters().Length) ?? throw new MissingMethodException(name);
        object?[] with = [.. args, .. method.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)];
        try { return (method.Invoke(method.IsStatic ? null : on, with), with); }
        catch(TargetInvocationException ex) { throw new InvalidOperationException($"{name}: {ex.InnerException}", ex.InnerException); }
    }

    private static object[] Items => ((IDictionary)h.Get("props.items")!).Values.Cast<object>().OrderBy(Id).ToArray();
    private static object Scene => h.Get("props.scene")!;
    private static IDictionary Arms => (IDictionary)h.Get("propHands.rpArms")!;
    private static IDictionary Loose => (IDictionary)Of(h.Get("looseModels")!, "loose")!;
    private static object P(object item) => Of(item, "P")!;
    private static float Over(object item) => (float)Of(Of(item, "Way")!, "Over")!;
    private static long Id(object item) => (long)Of(P(item), "Id")!;
    private static float Weight(nint who, int side) => Arms[Activator.CreateInstance(typeof(ValueTuple<nint, int>), who, side)!] is { } arm ? (float)Of(arm, "Weight")! : -1;
    /// <summary>Asked of the scene.</summary>
    private static T Tell<T>(string what, params object?[] with) {
        var method = Scene.GetType().GetMethods().Single(m => m.Name == what && m.GetParameters().Length == with.Length);
        return (T)method.Invoke(Scene, with.Zip(method.GetParameters(), (w, p) => p.ParameterType.IsEnum ? Enum.ToObject(p.ParameterType, w!) : w is nint n ? (long)n : w).ToArray())!;
    }

    private static object? Take(nint who, int side, string type, float fill = 1, bool test = false) {
        var (item, with) = Do("props.Equip", who, side, type, fill, null, test ? (nint)Convert.ToInt64(h.Call("propBench.RpTestFree")) : 0);
        why = (string)with[4]!;
        return item;
    }
    private static string why = "";
    private static object Taken(nint who, int side, string type, float fill = 1) => Take(who, side, type, fill) ?? throw new InvalidOperationException($"{type}: {why}");
    /// <summary>A pair's, as it's told of.</summary>
    private static object Theirs(int side, string type, long number) {
        var item = Taken(pal, side, type);
        Headless.Set(item, "From", "TESTAPAL22");
        Headless.Set(item, "Theirs", number);
        return item;
    }
    private static object Down(object item, Vector3 at) { Tell<object>("Put", Id(item), at, .4f); return item; }

    /// <summary>All there is of them, in a line.</summary>
    private static string All() {
        var first = Items.Length > 0 ? Items.Min(Id) : 0;
        string One(object i) {
            var p = P(i);
            var where = Of(p, "Side") is { } side ? side.ToString()! : (bool)Of(p, "Mouth")! ? "lips" : Of(p, "Pack") != null ? "pack" : "down";
            return $"[{Id(i) - first} {Of(p, "Type")} {((long)Of(p, "Owner")! == me ? "mine" : "theirs")} {where}{((bool)Of(i, "Lent")! ? " lent" : "")}{((bool)Of(i, "Going")! ? " going" : "")}{((bool)Of(i, "Test")! ? " test" : "")}{((bool)Of(i, "Near")! ? "" : " far")}{((bool)Of(i, "Hidden")! ? " hidden" : "")} slot {Of(i, "Slot")}]";
        }
        var arms = string.Join(' ', new[] { (me, 0), (me, 1), (pal, 0), (pal, 1) }.Where(a => Weight(a.Item1, a.Item2) >= 0).Select(a => $"{(a.Item1 == me ? "my" : "their")}{a.Item2}{(Weight(a.Item1, a.Item2) >= 1 ? "up" : Weight(a.Item1, a.Item2) > 0 ? "way" : "0")}"));
        return $"{string.Join(' ', Items.Select(One))} arms ({arms}) in the scene {((IDictionary)Of(Scene, "items")!).Count} colours {((IDictionary)Of(h.Get("drinkColour")!, "known")!).Count} placing {(long)h.Get("placedProps.rpPlacing")! != 0}";
    }
    private static string N(params float[] v) => string.Join(' ', v.Select(f => f.ToString("0.0000", CultureInfo.InvariantCulture)));
    /// <summary>Where one's drawn, by whoever has it.</summary>
    private static string Drawn(object item) {
        var (at, turn) = ((Vector3)Of(item, "DrawnAt")! - Stood, (Quaternion)Of(item, "DrawnTurn")!);
        if(turn.W < 0) turn = -turn;
        return $"{N(at.X, at.Y, at.Z, turn.X, turn.Y, turn.Z, turn.W, (float)Of(item, "There")!, Over(item))} shown {Of(item, "Shown")}";
    }
    private static string Bones(nint model, params int[] which) {
        var pose = PropModel.PoseOf(model);
        return string.Join(" | ", which.Select(i => { var b = pose->ModelPose[22 + i]; return N(b.Translation.X, b.Translation.Y, b.Translation.Z, b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W, b.Scale.X); }));
    }
    private static nint Model(object item, int ours) {
        var model = PropModel.Make(ours);
        var type = (string)Of(item, "Look")!;
        Loose[Activator.CreateInstance(typeof(ValueTuple<nint, nint>), (nint)(long)Of(P(item), "Owner")!, Of(item, "Slot"))!] =
            Headless.New("LooseModels+Loose", ("Look", type), ("Now", Headless.New("LooseModels+LooseModel", ("Model", model), ("Look", type))));
        return model;
    }

    // ---- frames

    private static readonly FieldInfo time = typeof(Stopwatch).GetField("_elapsed", Headless.Any)!;
    private static Action pose = null!, hands = null!, heads = null!, ui = null!;
    private static Action Step(string name) {
        var dot = name.LastIndexOf('.');
        var on = dot < 0 ? h.Plugin : h.Get(name[..dot])!;
        return on.GetType().GetMethod(name[(dot + 1)..], Headless.Any)!.CreateDelegate<Action>(on);
    }
    private static void Clock(TimeSpan to) => time.SetValue(h.Get("clock"), (now = to).Ticks * (Stopwatch.Frequency / TimeSpan.TicksPerSecond));
    private static void Ready() {
        h["renderFrame"] = ++frame;
        h["lastDt"] = 1 / 60f;
        Clock(now + TimeSpan.FromSeconds(1 / 60.0));
        if(palPose != null) { Body.Pose = palPose; Body.Stand(); }
        Body.Pose = myPose;
        Body.Stand();
        ((IDictionary)h.Get("handsPosedNow")!).Clear();
    }
    private static void Pose() {
        Ready();
        pose();
        heads();
        hands();
    }
    // (the UI gets the arms ready too: none is posed before its skeleton is known)
    private static void Frames(int many) { for(var i = 0; i < many; i++) { Pose(); h.Call("armsAhead.PreparePlacedArms"); ui(); } }
    /// <summary>Until it's so - how a hand has it is worked out beside the frames.</summary>
    private static void Till(string what, Func<bool> so) {
        var since = Stopwatch.StartNew();
        while(!so()) {
            if(since.Elapsed.TotalSeconds > 30) { Check(false, $"never: {what}", All()); return; }
            Frames(1);
            Thread.Sleep(1);
        }
    }
    private static void Clear() { Do("props.Clear"); ((IDictionary)Loose).Clear(); }

    [UnmanagedCallersOnly] private static nint Nothing(nint a, nint b, nint c, nint d) => 0;

    private static void Start() {
        h = Headless.Start();
        ((Stopwatch)h.Get("clock")!).Reset();
        // (the game's camera: what it's asked for is where that's kept)
        var place = (nint*)NativeMemory.AllocZeroed(16);
        *place = (nint)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
        var camera = (Camera*)NativeMemory.AllocZeroed((nuint)sizeof(Camera));
        CameraManager.Instance()->Cameras[0] = camera;
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position = Stood + new Vector3(0, 2.2f, -3.5f);
        // (nothing there to come up against)
        var game = NativeMemory.AllocZeroed(0x40000);
        Headless.Asked(typeof(Framework), "Instance", (nint)game);
        ((Framework*)game)->BGCollisionModule = (BGCollisionModule*)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(BGCollisionModule), "RaycastMaterialFilter", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint>)&Nothing);
        (mine, theirs) = (Headless.Someone("Testa Probe", 0, Stood), Headless.Someone("Proba Secunda", 2, There));
        (me, pal) = (mine.Address, theirs.Address);
        Headless.Around(mine, theirs);
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        Headless.Answer("ICondition.Item", args => on.Contains((ConditionFlag)args[0]!));
        Body.Give(pal, There);
        palPose = Body.Pose;
        Body.Give(me, Stood);
        myPose = Body.Pose;
        using(var zip = ZipFile.OpenRead(Path.Combine(Path.GetDirectoryName(Headless.Dll.Location)!, "GrabbySlappy.RpProps.zip"))) zip.GetEntry("catalog.json")!.ExtractToFile(Path.Combine(h.Folder, "catalog.json"), true);
        Headless.Set(h.Its("propPack"), "rigs", Headless.Dll.GetType("SlappyProps.PropRig")!.GetMethod("Load", Headless.Any)!.Invoke(null, [Path.Combine(h.Folder, "catalog.json")]));
        pose = Step("propsFrame.Pose");
        ui = Step("propsFrame.Update");
        (hands, heads) = (Step("propHands.RecordRpHands"), Step("propHands.RecordRpHeads"));
        var remote = Headless.New("RemotePlayer", ("Uid", "TESTAPAL22"), ("Owner", pal));
        ((IDictionary)h.Get("remotes")!)["TESTAPAL22"] = remote;
    }

    // ---- the cases

    private static void Hands() {
        See("in the hands, before they're loaded", Loading());
        var wine = Taken(me, 0, "rp_wine");
        See("in the hands, one", $"{All()} '{Of(wine, "Look")}' {Of(P(wine), "Size")}");
        Till("a glass in the right hand", () => Weight(me, 0) >= 1 && (float)Of(wine, "There")! >= 1);
        Frames(60);
        See("in the hands, a glass held" + Held, $"{All()} {Drawn(wine)}");
        var model = Model(wine, 248);
        Frames(3);
        See("in the hands, its bones" + Held, Bones(model, 0, 1, 2));
        Taken(me, 0, "rp_cup");
        See("in the hands, another taken in the same", All());
        Taken(me, 1, "rp_cigarette");
        Till("both up", () => Weight(me, 0) >= 1 && Weight(me, 1) >= 1);
        Frames(60);
        See("in the hands, both" + Held, $"{All()} {Drawn(Items[0])} {Drawn(Items[1])}");
        See("in the hands, asked for", $"{Of(P(Do("props.Held", me, 0).Gave!), "Type")} {Of(P(Do("props.Has", me, 1).Gave!), "Type")} {Do("props.Held", pal, 0).Gave == null} count {Do("props.CountOf", me).Gave} {Do("props.CountOf", pal).Gave}");
        h["placedProps.rpPlacing"] = Id(Items[0]);
        Do("props.LetGo", Id(Items[0]));
        See("in the hands, let go", $"{All()} had {Do("props.Has", me, 0).Gave != null} held {Do("props.Held", me, 0).Gave != null}");
        Till("gone with its hand", () => Items.Length == 1);
        See("in the hands, gone", All());
        h["placedProps.rpPlacing"] = Id(Items[0]);
        Do("props.PutAway", me);
        See("in the hands, all put away", All());
        Till("all gone", () => Items.Length == 0 && Arms.Count == 0);
        See("in the hands, none", All());
        Taken(me, 0, "rp_lighter");
        Do("props.Remove", Id(Items[0]));
        See("in the hands, taken away at once", All());
        Clear();
    }

    private static string Loading() {
        var rigs = h.Get("propPack.rigs");
        Headless.Set(h.Its("propPack"), "rigs", null);
        Take(me, 0, "rp_wine");
        var said = why;
        Headless.Set(h.Its("propPack"), "rigs", rigs);
        Take(me, 0, "rp_none_such");
        return $"'{said}' '{why}'";
    }

    private static void PutDown() {
        var glass = Down(Taken(me, -1, "rp_martini", .6f), Stood + new Vector3(.4f, .8f, .5f));
        Down(Taken(me, -1, "rp_ashtray"), Stood + new Vector3(-.4f, .8f, .5f));
        var model = Model(glass, 248);
        Frames(30);
        See("put down, there", $"{All()} {Drawn(glass)} {Drawn(Items[1])}");
        See("put down, its bones", Bones(model, 0, 1, 2, 15, 16, 40));
        // (left alone after a while: put there again as it was, whatever the game's done to its bones)
        Frames(420);
        var calm = (int)Of(glass, "Calm")! > 60;
        var was = Bones(model, 0, 1, 2, 15, 16, 40);
        for(var i = 0; i < 40; i++) PropModel.PoseOf(model)->ModelPose.Data[22 + i].Translation.X += 1;
        Frames(1);
        See("put down, left alone", $"{calm} {was == Bones(model, 0, 1, 2, 15, 16, 40)} {was}");
        Down(glass, Stood + new Vector3(.6f, .8f, .5f));
        Frames(30);
        See("put down, slid along", $"{(int)Of(glass, "Calm")! < 60} {Drawn(glass)} {Bones(model, 0, 1)}");
        Tell<bool>("PickUp", me, Id(glass), 1);
        Till("in the hand", () => Of(P(glass), "Side") is { } side && Weight(me, side.ToString() == "Right" ? 0 : 1) >= 1 && Over(glass) >= 1);
        Frames(60);
        See("put down, taken up" + Held, $"{All()} {Drawn(glass)}");
        // (turned over: it all runs out)
        Down(glass, Stood + new Vector3(.4f, .8f, .5f));
        Frames(30);
        Tell<bool>("Lie", Id(glass), Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.Pose")!, Stood + new Vector3(.4f, .8f, .5f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2)), Stood + new Vector3(.4f, .8f, .5f));
        Frames(120);
        See("put down, turned over", $"{Of(P(glass), "Fill")} {Of(glass, "Dropped")} {Drawn(glass)}");
        Clear();
    }

    // (kept waiting through however many frames the arm takes)
    private static void WaitForModels(object one, string use, object with) =>
        Do("propWaits.Models", Id(one), Enum.Parse(Headless.Dll.GetType("SlappyProps.Use")!, use), Id(with), 1e9);
    private static void CancelWait(string kind) => Do("propWaits.Cancel", Enum.Parse(Headless.Kind("PropWait")!, kind));

    private static void Lent() {
        var lighter = Taken(me, 1, "rp_lighter");
        Headless.Set(lighter, "Lent", true);
        var smoke = Taken(me, 0, "rp_cigarette");
        WaitForModels(smoke, "LightUp", lighter);
        Till("both up", () => Weight(me, 0) >= 1 && Weight(me, 1) >= 1);
        See("lent, as long as something waits for it", All());
        CancelWait("Lighter");
        ui();
        See("lent, nothing does any more", All());
        Till("gone", () => Items.Length == 1);
        See("lent, gone", All());
        // (one that's lent for a drink: gone behind their back, the hand stays)
        var kept = Taken(me, 1, "rp_whiskey");
        Headless.Set(kept, "Lent", true);
        Headless.Set(P(kept), "Kept", true);
        WaitForModels(smoke, "LightUp", kept);
        Till("up", () => Weight(me, 1) >= 1 && (float)Of(kept, "There")! >= 1);
        CancelWait("Lighter");
        ui();
        See("lent, for a drink", $"{All()} {(float)Of(kept, "PutBy")! >= 0}");
        Frames(4);
        See("lent, on its way", $"{All()} {N((float)Of(kept, "There")!)}");
        Frames(12);
        See("lent, put by", $"{Items.Length}");
        Clear();
    }

    private static void Packs() {
        Do("propDoings.RpTakeOne", me, 0);
        See("a pack, brought", All());
        WaitForModels(Items[1], "TakeOne", Items[0]);
        Frames(20);
        See("a pack, one still in it", $"{Of(P(Items.Single(i => (string)Of(P(i), "Type")! != "rp_pack")), "Pack") != null} {Items.Length}");
        CancelWait("Pack");
        ui();
        See("a pack, never taken out", $"{Items.Length} {(Items.Length > 0 ? Of(P(Items[0]), "Type") : "")}");
        Till("the pack too", () => Items.Length == 0);
        See("a pack, both gone", $"{Items.Length} {Arms.Count}");
        Clear();
    }

    private static void Many() {
        for(var i = 0; i < 40; i++) Down(Taken(me, -1, "rp_dart"), Stood + new Vector3(.1f * i - 2, 0, 1));
        See("forty, there", $"{Items.Length} {Do("props.CountOf", me).Gave} slots {Items.Min(i => (nint)Of(i, "Slot")!)} {Items.Max(i => (nint)Of(i, "Slot")!)}");
        See("forty, one more", $"{Take(me, 0, "rp_wine") != null} '{why}'");
        See("forty, a pair's", $"{Take(pal, 0, "rp_wine") != null} '{why}' slot {Of(Items[^1], "Slot")}");
        See("forty, one to try with", $"{Take(me, -1, "rp_wine", test: true) != null} '{why}' test {Of(Items[^1], "Test")} slot {(nint)Of(Items[^1], "Slot")! >= 1000} {Do("props.CountOf", me).Gave} {Do("props.Tests").Gave}");
        Do("props.Remove", Id(Items[7]));
        See("forty, one gone", $"{Take(me, 0, "rp_wine") != null} '{why}' slot {Of(Items[^1], "Slot")}");
        // (all of them taken: every place there is)
        Clear();
    }

    private static void OwnerGone() {
        var wine = Theirs(0, "rp_wine", 1);
        Down(Theirs(-1, "rp_martini", 2), There + new Vector3(0, .8f, .6f));
        Taken(me, 0, "rp_cup");
        Till("both hold theirs", () => Weight(pal, 0) >= 1 && Weight(me, 0) >= 1);
        Frames(30);
        See("their owner gone, before" + Held, $"{All()} {Drawn(wine)}");
        Headless.Around(mine);
        Pose();
        See("their owner gone, a frame on", All());
        ui();
        See("their owner gone, and the UI's", All());
        Headless.Around(mine, theirs);
        Theirs(0, "rp_wine", 3);
        Headless.Around(mine);
        ui();
        See("their owner gone, seen by the UI first", All());
        Pose();
        See("their owner gone, the arms after", All());
        Headless.Around(mine, theirs);
        // (you, not theirs: yours are kept for when you're there again)
        Headless.Around(theirs);
        ui();
        See("their owner gone, you", $"{All()} kept {((IList?)h.Get("propsFrame.kept.mine"))?.Count}");
        Headless.Around(mine, theirs);
        h["propsFrame.kept.mine"] = null;
        Clear();
    }

    private static void Poured() {
        var bottle = Down(Taken(me, -1, "rp_whiskey"), Stood + new Vector3(-.3f, .8f, .6f));
        var glass = Taken(me, 1, "rp_rocks", .2f);
        var from = Taken(me, 0, "rp_sake");
        Till("both up", () => Weight(me, 0) >= 1 && Weight(me, 1) >= 1);
        Frames(30);
        var use = Headless.Dll.GetType("SlappyProps.Use")!;
        var request = Headless.Dll.GetType("SlappyProps.Request")!.GetConstructors().MaxBy(c => c.GetParameters().Length)!;
        var asks = request.Invoke(request.GetParameters().Select(p => p.Name switch { "Actor" => (long)me, "Item" => Id(from), "Action" => Enum.Parse(use, "Pour"), "Target" => Id(glass),
            _ => p.HasDefaultValue ? p.DefaultValue is null && p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : p.DefaultValue : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null }).ToArray());
        See("cleared, a pour begun", $"{Tell<bool>("Start", asks)} '{Of(Scene, "Reason")}'");
        var had = (float)Of(P(glass), "Fill")!;
        Till("it pours", () => (float)Of(P(glass), "Fill")! > had);
        See("cleared, while it's poured", $"{Of(P(from), "Busy")} {Items.Length} {(string)Of(P(bottle), "Type")!}");
        h["placedProps.rpPlacing"] = Id(bottle);
        Do("props.Clear");
        See("cleared, all gone", $"{All()} effects {(bool)Do("propEffects.get_Any").Gave!} heads {((ICollection)Of(Of(h.Get("propFaces")!, "Heads")!, "backs")!).Count}");
        Frames(3);
        Taken(me, 0, "rp_wine");
        Till("one taken after", () => Weight(me, 0) >= 1);
        See("cleared, one taken after", All());
        Clear();
    }

    private static void Zones() {
        var wine = Taken(me, 0, "rp_wine", .7f);
        Tell<object>("SetColour", Id(wine), new Vector3(.1f, .4f, .2f));
        Tell<object>("SetStrength", Id(wine), .3f, .02f);
        var smoke = Taken(me, 1, "rp_cigarette");
        Tell<bool>("SetLit", me, Id(smoke), true);
        Do("propDoings.AutoSet", smoke, true);
        Down(Taken(me, -1, "rp_dart"), Stood + Vector3.UnitZ);
        Till("both up", () => Weight(me, 0) >= 1 && Weight(me, 1) >= 1);
        string Kept(object i) => $"{Of(P(i), "Type")} {Of(P(i), "Side")} {N((float)Of(P(i), "Fill")!, (float)Of(P(i), "Strength")!, (float)Of(P(i), "Wakes")!)} {Of(P(i), "Liquid")} lit {Of(P(i), "Lit")} by itself {Do("propDoings.Auto", i).Gave} ice {Of(P(i), "IceOn")}";
        on.Add(ConditionFlag.BetweenAreas);
        ui();
        See("between zones, gone", All());
        ui();
        on.Clear();
        on.Add(ConditionFlag.BetweenAreas51);
        ui();
        See("between zones, still", All());
        on.Clear();
        ui();
        See("between zones, there again", $"{All()} {string.Join(" / ", Items.Select(Kept))}");
        // (turned off: nothing's kept)
        h.Setting("Enabled", false);
        ui();
        See("between zones, turned off", All());
        h.Setting("Enabled", true);
        ui();
        See("between zones, on again", All());
        // (put away on the way: not there again either)
        Taken(me, 0, "rp_cup");
        on.Add(ConditionFlag.BetweenAreas);
        ui();
        Do("propDoings.PutPropsAway", true);
        on.Clear();
        ui();
        See("between zones, put away on the way", All());
        Clear();
    }

    private static void Room() {
        var room = Headless.Dll.GetType("GrabbySlappy.PropRoom")!.GetMethod("Left", Headless.Any)!;
        See("room for models, left", string.Join(' ', new[] { (3, 5, true), (3, 5, false), (0, 1, true), (40, 0, true) }.Select(c => room.Invoke(null, [c.Item1, c.Item2, c.Item3]))));
        // (stand-ins only: few of them)
        h.Setting("RpLoose", false);
        Taken(me, 0, "rp_wine");
        for(var i = 0; i < 5; i++) Down(Taken(me, -1, "rp_dart"), Stood + new Vector3(0, 0, 1 + i));
        for(var i = 0; i < 5; i++) Down(Theirs(-1, "rp_dart", 10 + i), There + new Vector3(0, 0, .5f + i));
        Down(Taken(me, -1, "rp_dart"), Stood + new Vector3(0, 0, 9));
        string Near() => string.Concat(Items.Select(i => (bool)Of(i, "Near")! ? 'y' : 'n'));
        ui();
        See("room for models, all but what's too far", Near());
        const string Most = "propsFrame.Room.most";
        foreach(var most in new[] { 9, 7, 6, 3, 1, 0, 11 }) { h[Most] = most; h["propsFrame.Room.fullAt"] = Environment.TickCount64; ui(); See($"room for models, {most}", Near()); }
        // (none for one of yours: as many as there are)
        h["propsFrame.Room.fullAt"] = 0L;
        Do("propsFrame.Room.None", me);
        See("room for models, none free for one of yours", $"{h.Get(Most)}");
        Do("propsFrame.Room.None", pal);
        See("room for models, not twice at once", $"{h.Get(Most)}");
        ui();
        See("room for models, then", Near());
        h.Setting("RpLoose", true);
        h[Most] = 40;
        Clear();
    }

    private static void Fails() {
        var wine = Theirs(0, "rp_wine", 1);
        Theirs(1, "rp_cup", 2);
        var cup = Taken(me, 0, "rp_cup");
        Till("both hold theirs", () => Weight(pal, 0) >= 1 && Weight(pal, 1) >= 1 && Weight(me, 0) >= 1);
        var way = Of(wine, "Way");
        Headless.Set(wine, "Way", null);
        Pose();
        See("one that fails, theirs gone and yours not", All());
        See("one that fails, none of theirs for a while", $"{Take(pal, 0, "rp_wine") != null} '{why}' yours {Take(me, 1, "rp_lighter") != null} '{why}'");
        Till("the lighter up", () => Weight(me, 1) >= 1);
        See("one that fails, goes on" + Held, $"{All()} {Drawn(cup)}");
        Headless.Set(cup, "Way", null);
        Pose();
        See("one that fails, yours", $"{All()} '{h.Get("propDoings.rpSaid")}'");
        Clear();
    }

    /// <summary>Only the scene and the UI advance, so the models turn up just when we give them.</summary>
    private static void Waiting() {
        Clock(TimeSpan.FromSeconds(Math.Ceiling(now.TotalSeconds)));
        var puff = Enum.Parse(Headless.Dll.GetType("SlappyProps.Use")!, "Puff");
        static void After(double seconds) {
            Clock(now + TimeSpan.FromSeconds(seconds));
            Tell<object?>("Tick", now.TotalSeconds);
            ui();
        }
        static (string? Action, long Target) Doing(object item) =>
            Tell<ITuple?>("Doing", Id(item)) is { } job ? (job[0]?.ToString(), (long)job[2]!) : default;

        Do("propDoings.RpTakeOne", me, 0);
        if(Items is not [var pack, var one]) { Check(false, "pack, a cigarette in it", All()); Clear(); return; }
        Model(pack, 248);
        After(.5);
        Check(Items.Length == 2 && Of(P(one), "Pack") == P(pack) && Doing(one).Action == null, "pack, waits for the cigarette too");
        Model(one, 248);
        ui();
        Check(Doing(one) == ("TakeOne", Id(pack)), "pack, both there");
        Clear();

        Do("propDoings.RpTakeOne", me, 0);
        Do("propDoings.RpClearHand", me, 1);
        Check(Items is [var left] && Of(P(left), "Pack") == null && Do("propDoings.LeanWanted", me, 1).Gave is false, "phone takes the pack's hand, no wait left");
        Clear();

        var cigar = Taken(me, 0, "rp_cigar");
        Do("propDoings.RpUseIt", cigar, puff, 0);
        if(Items is not [_, var cutter]) { Check(false, "cigar, a cutter lent", All()); Clear(); return; }
        Model(cutter, 248);
        After(3);
        Check(Items.Contains(cutter) && Doing(cigar).Action == null, "cigar, still waiting at three seconds");
        After(.5);
        Check(Doing(cigar) == ("Snip", Id(cutter)), "cigar, cut even without its model");
        After(3);
        Check(Items.Length == 1 && (bool)Of(P(cigar), "Cut")! && Do("propDoings.LeanWanted", me, 1).Gave is true, "cigar, cutter gone but the hand is still wanted");
        ui();
        if(Items is not [_, var lighter]) { Check(false, "cigar, a lighter after the cutter", All()); Clear(); return; }
        Model(lighter, 248);
        After(.25);
        Check(Items.Contains(lighter) && Doing(cigar).Action == null, "lighter, waits a quarter second");
        After(.25);
        Check(Doing(cigar) == ("LightUp", Id(lighter)), "lighter, its model alone is enough");
        After(2.5);
        Check((bool)Of(P(cigar), "Lit")! && Doing(cigar).Action == "LightUp", "cigar, lit but the lighter's still up");
        After(5);
        Check(Doing(cigar).Action == "Puff" && !Items.Contains(lighter), "cigar, puff once the lighter shuts");
        Clear();

        var smoke = Taken(me, 0, "rp_cigarette");
        Do("propDoings.RpUseIt", smoke, puff, 0);
        After(3);
        Check(Doing(smoke).Action == null, "lighter, still waiting without a model");
        After(.5);
        Check(Doing(smoke).Action == "LightUp", "lighter, starts after three seconds");
        After(2.5);
        Do("propDoings.RpStopIt", smoke);
        After(5);
        Check((bool)Of(P(smoke), "Lit")! && Doing(smoke).Action == null, "stopped after lighting, no puff");
        Clear();
    }

    private static void BodyChanges() {
        var type = Headless.Kind("RpBodyIs")!;
        var same = type.GetMethod("SameAs", Headless.Any)!;
        object Measure(ushort race = 1, int bones = 100, Vector3 head = default, Vector3 hand = default) =>
            Activator.CreateInstance(type, race, bones, head, hand)!;
        var was = Measure();
        bool Kept(object now) => (bool)same.Invoke(was, [now])!;

        Check(Kept(Measure(head: new(.00099f, 0, 0), hand: new(0, -.00099f, 0))), "props, both rests moved less than a millimetre");
        Check(!Kept(Measure(head: new(0, 0, .001f))), "props, head moved a millimetre");
        Check(!Kept(Measure(hand: new(.0008f, .0008f, 0))), "props, hand moved over a millimetre diagonally");
        Check(!Kept(Measure(race: 2)), "props, another race");
        Check(!Kept(Measure(bones: 101)), "props, another bone count");
    }

    /// <summary>How fast a hand goes up or down, one frame on. An arm without this frame's bones gets its weight but isn't posed.</summary>
    private static void ArmRates() {
        var pack = P(Taken(me, -1, "rp_pack"));
        var item = Taken(me, 0, "rp_cigarette");
        var p = P(item);
        Arms.Clear();
        const float dt = .05f;
        h["lastDt"] = dt;
        void Rate(string what, float from, float to, float weight = .5f, string last = "") {
            var arm = Headless.New("RpArm", ("Weight", weight), ("Rising", from), ("Type", last));
            Arms[(me, 0)] = arm;
            Do("propHands.RpPoseArms", Scene, h.Get("propsFrame.Sight"), new List<nint>());
            var (speed, up) = ((float)Of(arm, "Rising")!, (float)Of(arm, "Weight")!);
            Check(MathF.Abs(speed - to) < 1e-5f && MathF.Abs(up - (weight + dt * to)) < 1e-5f, $"arm, {what}, {from} to {to}", N(speed, up));
        }
        void With(string what, float from, float to, params string[] flags) {
            foreach(var flag in flags) Headless.Set(p, flag, true);
            Rate(what, from, to);
            foreach(var flag in flags) Headless.Set(p, flag, false);
        }

        Rate("holding", 1, 1.55f);
        Rate("turned round on the way down", -1, -.35f);
        var held = (Array)h.Get(Headless.OwnHands)!;
        held.SetValue(Headless.New("HandHold"), 0);
        Rate("out of the way of a grab", -3, -7);
        held.SetValue(null, 0);
        With("busy", 2, 2.6f, "Busy");
        With("at the lips", 1, 1.25f, "Busy", "Mouth", "AtLips");
        With("pack brought up", 2, 2.4f, "Brought", "Busy");
        With("pack leaving", -1, -1.35f, "Brought", "Busy", "Leaving");
        With("pack finished", -1, -1.35f, "Brought");
        Headless.Set(p, "Pack", pack);
        Rate("still in the pack", -1, -1.6f);
        With("reaching into it", 1, 1.2f, "Reaching");
        Headless.Set(p, "Pack", null);
        Headless.Set(p, "Goal", Of(p, "Grip"));
        Rate("pulled up to the hand", 1, 1.2f);
        Headless.Set(p, "Goal", null);
        Headless.Set(item, "Going", true);
        Rate("put away", -1, -1.6f);
        h.Put("phoneBodies.holders|phoneWeight", me, 1f);
        Rate("phone taking over", -2, -4);
        Rate("phone while rising", 1, -1.4f);
        h.Put("phoneBodies.holders|phoneWeight");
        Headless.Set(item, "Going", false);

        var key = new object[] { (long)me, Of(p, "Side")! };
        Headless.Set(p, "Side", null);
        Rate("empty", -1, -1.5f);
        Rate("after a cap", -1, -1.05f, last: "cap");
        Rate("after a crown", -1, -1.05f, last: "crown");
        foreach(var (how, rate) in new[] { ("lid", 1.35f), ("cap", 1.25f), ("crown", 1.25f), ("tab", 1.6f) }) {
            var cap = Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.PropScene+CapHand")!)!;
            Headless.Set(cap, "Item", Id(item));
            Headless.Set(cap, "How", how);
            h.Put("props.scene.caps", key, cap);
            Rate(how, 1, rate);
        }
        h.Put("props.scene.caps");
        h.Put("props.scene.assists", key, Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.Assist")!));
        Rate("round a flame", 1.5f, 1.75f);
        h.Put("props.scene.assists");

        foreach(var (since, rate) in new[] { (.459f, 2f), (.46f, -1.9f) }) {
            h.Put("throwing.rpSwings", Headless.New("Throwing+RpSwing", ("Who", me), ("Let", true), ("Since", since), ("P", p)));
            Rate($"after a throw, {since} s", MathF.CopySign(1.5f, rate), rate);
        }
        h.Put("throwing.rpSwings");
        var lean = Headless.New("LeanHand");
        h.Put("leans.resting|leans", (me, 0), lean);
        var body = Headless.New("StandingBody+LeanBody", ("ToGo", .21f));
        h.Put("standing.leanBodies", me, body);
        Rate("still walking up to lean", 0, -.4f, .29f);
        Rate("hand already up", 1.5f, 1.9f, .30f);
        Headless.Set(body, "ToGo", .20f);
        Rate("near enough to lean", 1.5f, 1.9f, .29f);
        Headless.Set(lean, "Going", true);
        Rate("lean let go", -1.5f, -1.9f);
        Clear();
    }

    private static void SharedRoom() {
        var due = Environment.TickCount64 + 1000;
        (nint, bool, bool) Next() => ((nint, bool, bool))Do("propHands.RpNextRoom", due).Gave!;
        Taken(me, 0, "rp_dumbbell");
        Theirs(0, "rp_towel", 1);
        var ball = Taken(me, 1, "rp_basketball");
        Check(Next() == (me, true, false), "room, the ball in the other hand needs the limbs");
        Down(ball, Stood);
        Check(Next() == (me, false, false), "room, neither a ball put down nor somebody else's towel counts");
        Tell<object>("Wear", Id(Taken(me, 1, "rp_towel")), 1);
        Check(Next() == (me, true, true), "room, a towel on the shoulder needs the limbs and torso");
        Clear();
    }

    private static void BallsAtPeople() {
        nint Aim() => (nint)((ITuple)Do("throwing.RpPersonUnder", me, Stood + Vector3.UnitY * 1.1f, Vector3.UnitX, 4f).Gave!)[0]!;
        Ready();
        Taken(me, 0, "rp_basketball");
        Check(Aim() == 0, "a ball isn't aimed at somebody who's no pair of yours, nor passed to them");
        Check(string.Join(' ', Enum.GetNames(Headless.Kind("BallGame+RpAt")!)) == "Spot Hoop Board", "a ball's for the floor, a hoop or a wall: for nobody to catch");
        var said = Do("propWords.RpReadMore", "rTESTPAL0").Gave!;
        Check(said.Equals(Do("propWords.RpReadMore", "").Gave), "an older plugin says who's to catch it: nobody does");
        Clear();
    }

    private static void PairHit() {
        var item = Theirs(0, "rp_can_cola", 1);
        var pair = Headless.New("SyncPair", ("Uid", Of(item, "From")), ("TouchOk", true), ("ThrowOk", false));
        var pairs = (IList)Of(h.Settings, "SyncPairs")!;
        pairs.Add(pair);
        var here = (IDictionary)h.Get("byIdent")!;
        here["TESTME"] = me;
        var hit = Of(Do("propWords.RpReadMore", "yoAlWGeIPcPTESTME").Gave!, "Hits");
        ITuple Heard() => (ITuple)Do("tumbling.RpHitsWhom", item, hit).Gave!;
        var no = Heard();
        Headless.Set(pair, "TouchOk", false);
        Headless.Set(pair, "ThrowOk", true);
        var yes = Heard();
        Check((nint)no[0]! == 0 && no[1] == null && (nint)yes[0]! == me && yes[1] != null, "a pair's throw hits you only with their Thrown items tick on, whatever Touch says");
        here.Remove("TESTME");
        pairs.Remove(pair);
        Clear();
    }

    private static void DartRounds() {
        bool Another() {
            if(Do("ballGame.RpDartNext", me, 0, "").Gave is not { } dart) return false;
            Do("props.Remove", Id(dart));
            return true;
        }
        void Score(object dart, int points) => Do("ballGame.RpRound", dart, Stood, points);
        var presence = Headless.Kind("Presence")!;
        void Phase() => presence.GetMethod("Begin", Headless.Any)!.Invoke(null, ["the tick"]);

        Check(Another() && Another(), "two darts thrown, a third ready");
        Clear();
        Phase();
        Check(Another() && Another(), "cleared after two, the next round still has three darts");

        var ours = Taken(me, -1, "rp_dart"); var other = Theirs(-1, "rp_dart", 1);
        Score(ours, 20); Score(other, 50); Score(ours, 0);
        Check(!Another(), "the third left the hand, no fourth while it flies");
        Headless.Around(mine);
        presence.GetMethod("Leave", Headless.Any)!.Invoke(null, [Enum.Parse(Headless.Kind("LeftWhy")!, "Zone"), ""]);
        Headless.Around(mine, theirs);
        var rounds = (IDictionary)h.Get("ballGame.rpRounds")!;
        Check(rounds.Count == 1 && rounds.Contains(me), "one player left, only their round is gone");

        Score(other, 50);
        Headless.Around(mine); Phase();
        Headless.Around(mine, theirs); Phase();
        Do("ballGame.RpRoundsHere");
        Check(rounds.Count == 1 && rounds.Contains(me), "the next player at the same address starts without the old score");
        Score(ours, 7);
        var shouts = (IList)h.Get("ballGame.rpShouts")!;
        Check(rounds.Count == 0 && shouts.Count > 0 && Of(shouts[^1]!, "Says") is "Total 27", "a miss counts towards the three, with no points");
        Clear();

        var board = Down(Taken(me, -1, "rp_dartboard"), Stood + Vector3.UnitZ * 6);
        var thrown = Taken(me, 0, "rp_dart");
        var bull = (Vector3)Do("ballGame.RpBullOf", P(board)).Gave!;
        var goal = Headless.New("BallGame+RpGoal", ("What", Enum.Parse(Headless.Kind("BallGame+RpAt")!, "Board")), ("At", bull), ("Item", Id(board)));
        Do("ballGame.RpHowFast", thrown, Stood, bull, goal, 0f, null);
        Do("ballGame.RpDartIn", Down(thrown, Stood));
        Check(shouts.Count > 0 && Of(shouts[^1]!, "Says") is "Missed", "aimed at a board, even a wide miss counts");
        Do("ballGame.RpDartIn", Down(thrown, There));
        Score(thrown, 8); Score(thrown, 9);
        Check(rounds.Count == 0 && shouts.Count > 0 && Of(shouts[^1]!, "Says") is "Total 17", "dropping the same dart far from the board costs no extra throw");
        Clear();
    }

    private static void Baskets() {
        var shouts = (IList)h.Get("ballGame.rpShouts")!;
        Func<string> Game() {
            var hoop = Down(Taken(me, -1, "rp_hoop"), Stood);
            var ball = Taken(me, 0, "rp_basketball");
            var rim = (Vector3)Do("ballGame.RpRimOf", P(hoop)).Gave!;
            var shot = Activator.CreateInstance(Headless.Kind("Tumbling+RpShot")!, ball, rim + Vector3.UnitX * 4, rim, false)!;
            return () => {
                Do("ballGame.RpScored", Scene, hoop, shot, rim + Vector3.UnitY);
                return (string)Of(shouts[^1]!, "Says")!;
            };
        }
        var score = Game();
        Check(score() == "2 points" && score() == "2 in a row", "two baskets in the same game count together");
        Clear();
        score = Game();
        Check(score() == "2 points", "clearing the props ends the streak");
        foreach(var item in Items) Do("props.Remove", Id(item));
        Do("throwing.UpdateRpTumble");
        score = Game();
        Check(score() == "2 points", "putting the last prop away ends the streak even with nothing flying");
        Do("ballGame.RpRoundsLeft", Enum.Parse(Headless.Kind("LeftWhy")!, "Zone"));
        Check(score() == "2 points", "the streak stays behind with the hoop");
        Clear();
    }

    private static void BallAgain() {
        var hoop = Down(Taken(me, -1, "rp_hoop"), Stood);
        Headless.Set(hoop, "Shown", true);
        var rim = (Vector3)Do("ballGame.RpRimOf", P(hoop)).Gave!;
        var ball = Theirs(-1, "rp_basketball", 1);
        Headless.Set(ball, "Key", "basketball");
        Headless.Set(Do("propMessages.HeardOf", Id(ball)).Gave!, "tells", Headless.New("RpMoreSaid", ("Via", "in")));
        var shouts = (IList)h.Get("ballGame.rpShouts")!;
        int ThroughTwice() {
            Down(ball, There);
            Do("tumbling.RpRunSet");
            var flight = ((IDictionary)h.Get("tumbling.rpRun.Things")!)[Id(ball)]!;
            Do("tumbling.rpRun.Throw", flight, rim + Vector3.UnitY, Quaternion.Identity, -Vector3.UnitY, Vector3.Zero, (nint)0);
            void At(Vector3 at) { Headless.Set(flight, "At", at); Do("ballGame.RpGameStep", Scene); }
            shouts.Clear();
            for(var i = 0; i < 2; i++) { At(rim + Vector3.UnitY); At(rim - Vector3.UnitY); }
            At(Stood + Vector3.UnitY * 1.2f);
            return shouts.Count;
        }
        Check(ThroughTwice() == 1, "a pair's ball scores once through the same hoop on one throw");
        Do("tumbling.RpTumbleGone", Id(ball));
        Do("ballGame.RpGameStep", Scene);
        Check(Of(ball, "From") is not "" && ThroughTwice() == 1, "come to rest and thrown again, it can score in that hoop again");
        Clear();
    }

    private static void OffersGone() {
        var gone = Id(Theirs(0, "rp_wine", 1));
        var left = Id(Theirs(1, "rp_cup", 2));
        // (answered, with the buttons still fading when the prop goes)
        var exchanges = (IDictionary)h.Get("props.Exchanges.exchanges")!;
        foreach(var id in new[] { gone, left }) {
            Do("props.Exchanges.FirstAnswer", id);
            Do("props.Exchanges.Fade", id, true, true, .05f);
        }
        Do("props.Remove", gone);
        Check(exchanges.Count == 1 && exchanges[left] is { } one && Of(one, "Answered") is true && Of(one, "Lips") is true && Of(one, "Visible") is float visible && visible > 0, "offers, only the other glass stays");
        Clear();
        Check(exchanges.Count == 0, "offers, all gone without another frame");
    }

    private static void BurntGone() {
        var gone = Taken(me, 0, "rp_burn_cigarette");
        var left = Taken(me, 1, "rp_burn_cigarette");
        Headless.Set(P(gone), "Fill", 0f);
        Headless.Set(P(left), "Fill", 0f);
        h.Setting("RpTossSpent", true);
        ui();
        h.Setting("RpTossSpent", false);
        var timers = (IDictionary)h.Get("throwing.rpBurntAt")!;
        Check(timers.Contains(Id(gone)) && timers.Contains(Id(left)), "both burnt out, waiting to be tossed");
        Do("props.Remove", Id(gone));
        Check(timers.Count == 1 && timers.Contains(Id(left)), "only the other cigarette still waits");
        Clear();
        Check(timers.Count == 0, "both gone, no timer left without another frame");
    }

    private static void LeftBehind() {
        var glass = Taken(me, -1, "rp_wine");
        void Away(float metres, float seconds) {
            Down(glass, Stood + Vector3.UnitX * metres);
            Do("placedProps.RpPlacedLeft", seconds);
        }
        Away(60, 1);
        Away(61, 15);
        Check(Items.Length == 1, "left behind, fifteen seconds start beyond 60 m");
        Away(58, 1);
        Away(120, 14);
        Away(59, 1);
        Check(Items.Length == 1, "left behind, back at 58 m starts the count anew");
        Away(59, .1f);
        Check(Items.Length == 0, "left behind, at 59 m the count goes on");
        glass = Taken(me, -1, "rp_wine");
        Away(121, .1f);
        Check(Items.Length == 0, "left behind, gone at once past 120 m");
        Clear();
    }

    private static void TestPropsGone() {
        var tested = (Func<bool>)h.Get("looseModels.<looks>P.Tested")!;
        Do("propBench.RpPropTest", "1 basketball");
        Do("propBench.UpdateRpTest");
        Check(h.Get("propBench.rpTestOut") is 1 && !tested(), "prop test, no floor found, no need to count skeletons every tick");
        Check(Take(me, -1, "rp_wine", test: true) != null && tested(), "prop test, count every tick while one is out");
        Do("propBench.RpPropTest", "clear");
        Check(!tested(), "prop test, cleared");
        Check(Take(me, 0, "rp_wine", test: true) != null && tested(), "prop test, one taken in hand");
        Do("propsFrame.Room.Step");
        Check(!tested() && Items.Length == 1, "prop test, the one picked up is an ordinary prop now");
        Clear();
    }

    private static void TestPropPlaces() {
        var index = Headless.Kind("PropBench")!.GetMethod("RpTestIndex", Headless.Any)!.CreateDelegate<Func<int, int, int>>();
        foreach(var many in new[] { 7919, 10000 }) {
            var places = Enumerable.Range(0, many);
            Check(places.Select(n => index(n, many)).Order().SequenceEqual(places), $"prop test, each of {many} places used once");
        }
    }

    // (the table is a span, so the call needs a delegate with the plugin's own rig type)
    private delegate void DyeTable<T>(Span<byte> table, T rig, string dyes, bool solid);
    private static void DyeRows<T>() where T : class, new() {
        var dye = Headless.Kind("DrinkColour")!.GetMethod("RpDyeTable", Headless.Any)!.CreateDelegate<DyeTable<T>>();
        var rig = new T();
        Headless.Set(rig, "Tints", new float[][] { [], [0], [0, 0, 1], null!, [1, 0, 1, 0] });
        var table = new byte[2048];
        dye(table, rig, "ff0000000000000000000000", false);
        Check(BitConverter.ToHalf(table, 0) == (Half)0 && BitConverter.ToHalf(table, 64) == (Half)1, "dyes, a bad row leaves the next one to be painted");
    }

    // ---- how long it takes

    /// <summary>A frame with eight of them, six put down, two held: the middle one, the one in a hundred (ms), what the middle one leaves (bytes).</summary>
    private static (string Of, double Ms, double Worst, long Bytes)[] Eight(int many) {
        Clock(now + TimeSpan.FromHours(1));                // (what went wrong is long past)
        foreach(var type in new[] { "rp_martini", "rp_ashtray", "rp_cigarette", "rp_dart", "rp_whiskey", "rp_cup" }) Model(Down(Taken(me, -1, type), Stood + new Vector3(Items.Length * .2f - .6f, .8f, .5f)), 248);
        Model(Taken(me, 0, "rp_wine"), 248);
        Model(Taken(me, 1, "rp_cup"), 248);
        Till("both up", () => Weight(me, 0) >= 1 && Weight(me, 1) >= 1);
        Frames(500);
        var (took, left) = (new List<double>[] { new(), new() }, new List<long>[] { new(), new() });
        for(var i = 0; i < many; i++) {
            Ready();
            foreach(var (n, step) in new[] { (0, pose), (1, ui) }) {
                var (bytes, w) = (GC.GetAllocatedBytesForCurrentThread(), Stopwatch.StartNew());
                step();
                took[n].Add(w.Elapsed.TotalMilliseconds);
                left[n].Add(GC.GetAllocatedBytesForCurrentThread() - bytes);
                if(n == 0) { heads(); hands(); }
            }
        }
        Clear();
        return new[] { "the bone update's", "the UI's" }.Select((of, n) => (of, took[n].Order().ElementAt(many / 2), took[n].Order().ElementAt(many * 99 / 100), left[n].Order().ElementAt(many / 2))).ToArray();
    }

    private static void Garbage() {
        // (with the stand-ins for Dalamud's own bytes: they don't change)
        foreach(var ((of, _, _, bytes), most) in Eight(200).Zip([15500L, 4000L])) Check(bytes <= most, $"eight props, {of}: no more than {most} bytes a frame left for the garbage collector", bytes);
    }

    private static void Times() {
        foreach(var (of, ms, worst, bytes) in Eight(2000)) Console.WriteLine($"{of}, eight props (two held): median {ms:0.000} ms, p99 {worst:0.000} ms, {bytes} bytes");
    }
}
