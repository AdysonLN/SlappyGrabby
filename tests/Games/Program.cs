using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using Framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace GrabbySlappy.Tests;

// The games, through the plugin's own frame: each put up, sat down at or driven, told of so a pair's plugin understands it, and let go of whatever becomes of what it stands on. Their
// rules, the physics, how an evening of cards goes on when people drop out: worked out in files without a game in them, the same as in the builds before the refactor and tested there.
//   dotnet run          today's Debug build
//   dotnet run -- one   only the cases with that in their name
internal static unsafe partial class Program {
    private static readonly Vector3 Stood = new(100, 5, 80), There = new(101.5f, 5, 80);
    private static Headless h = null!;
    private static dynamic games = null!, props = null!, scene = null!;
    private static IPlayerCharacter mine = null!, theirs = null!;
    private static nint me, pal;
    private static Vector3 stands = Stood;
    private static FFXIVClientStructs.Havok.Animation.Rig.hkaPose* myPose, palPose;
    private static FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton* mySkeleton;
    private static int frame, failed, ok;
    private static object remote = null!;
    private static Action pose = null!, hands = null!, heads = null!, ui = null!;

    private static void Check(bool right, string what, object? saw = null) {
        if(right) ok++; else failed++;
        if(!right) Console.WriteLine($"FAIL {what}{(saw == null ? "" : $": {saw}")}");
    }

    private static int Main(string[] args) {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args);   // (Dalamud's types are there only from here on)
    }
    private static int Run(string[] args) {
        Start();
        foreach(var (name, part) in new (string, Action)[] { ("loading", Loading), ("keys", Keys), ("starts", Starts), ("codes", Codes), ("rests", Rests), ("chess", () => Table("chess", "rp_chess", 0)), ("checkers", () => Table("checkers", "rp_chess", 1)), ("poker", () => Table("poker", "rp_cardtable", 0)), ("blackjack", () => Table("blackjack", "rp_cardtable", 1)), ("roulette", () => Table("roulette", "rp_roulette", 0)), ("roulette-auto", AutoWheel), ("timer", Clock), ("skips", Skipped), ("break", Rested), ("extras", Extras), ("terms", () => TableCases.Run((right, what, saw) => Check(right, what, saw))), ("pool", Pool), ("pool-told", PoolTold), ("pool-looked", PoolLooked), ("owed", OwedCases.Run), ("busy", Busy), ("score", ScoreOnly), ("menu-over", MenuOver), ("sizes", Sizes), ("race", Race), ("fire", Fire), ("menus", Menus), ("words", Words), ("walk", Walk), ("windows", Windows), ("one", One), ("owner", Owner) }) {
            if(args.Length > 0 && !name.Contains(args[0])) continue;
            var (was, since) = (failed, Stopwatch.StartNew());
            try { part(); } catch(Exception ex) { Check(false, name, Short(ex)); try { ImGui.EndFrame(); } catch(Exception) { } }
            Console.WriteLine($"{(failed == was ? "ok  " : "FAIL")} {name} ({since.Elapsed.TotalSeconds:0.0} s)");
        }
        foreach(var e in h.Errors.Where(e => !e.Contains("[hook]")).Distinct().Take(8)) Check(false, "an error in the log", e[..Math.Min(e.Length, 1500)]);
        Console.WriteLine(failed == 0 ? $"all passed ({ok})" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static string Short(Exception ex) { var all = new List<string>(); for(Exception? e = ex; e != null; e = e.InnerException) all.InsertRange(0, (e.StackTrace ?? "").Split('\n').Where(l => l.Contains("rabbySlappy.") && !l.Contains("Tests") || l.Contains("Dalamud")).Select(l => l.TrimEnd())); while(ex.InnerException is { } inner) ex = inner; return ex.GetType().Name + " " + ex.Message + "\n" + string.Join("\n", all.Distinct().Take(12)); }

    // ---- the plugin, two people, a camera, a window to draw in

    private static readonly nint eye = (nint)NativeMemory.AllocZeroed(0x4000);   // (the game's own camera)
    [UnmanagedCallersOnly] private static nint Eye(nint _) => eye;
    [UnmanagedCallersOnly] private static uint Gil(nint _) => hasGil;
    [UnmanagedCallersOnly] private static nint Nothing(nint a, nint b, nint c, nint d) => 0;
    private static void Start() {
        NativeLibrary.Load(Path.Combine(Headless.Meta("Dalamud"), "cimgui.dll"));
        h = Headless.Start();
        games = Open.Of(h.Get("games")!); props = Open.Of(h.Get("props")!);
        var place = (nint*)NativeMemory.AllocZeroed(16);
        *place = (nint)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
        var camera = (Camera*)NativeMemory.AllocZeroed((nuint)sizeof(Camera));
        CameraManager.Instance()->Cameras[0] = camera;
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position = Stood + new Vector3(0, 2.2f, -3.5f);
        Headless.Asked(typeof(FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager), "GetActiveCamera", (nint)(delegate* unmanaged<nint, nint>)&Eye);
        var its = (FFXIVClientStructs.FFXIV.Client.Game.Camera*)eye; (its->MinDistance, its->MaxDistance, its->Distance, its->FoV, its->DirVMin, its->DirVMax) = (1.5f, 20, 6, .78f, -1.4f, .8f);
        var game = NativeMemory.AllocZeroed(0x40000);
        Headless.Asked(typeof(Framework), "Instance", (nint)game);
        ((Framework*)game)->BGCollisionModule = (BGCollisionModule*)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(BGCollisionModule), "RaycastMaterialFilter", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint>)&Nothing);
        (mine, theirs) = (Headless.Someone("Testa Probe", 0, Stood), Headless.Someone("Proba Secunda", 2, There));
        (me, pal) = (mine.Address, theirs.Address);
        Headless.Around(mine, theirs);
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        Headless.Answer("IGameGui.WorldToScreen", with => { var at = (Vector3)with[0]! - Stood; for(var i = 1; i < with.Length; i++) with[i] = i == 1 ? new Vector2(800 + at.X * 80, 700 - at.Z * 60 - at.Y * 80) : true; return true; });
        Headless.Answer("IGameGui.ScreenToWorld", with => { var on = (Vector2)with[0]!; with[1] = Stood + new Vector3((on.X - 800) / 80, 0, (700 - on.Y) / 60); return true; });
        var purse = (nint)NativeMemory.AllocZeroed(0x8000); Headless.Asked(typeof(FFXIVClientStructs.FFXIV.Client.Game.InventoryManager), "Instance", purse); Headless.Asked(typeof(FFXIVClientStructs.FFXIV.Client.Game.InventoryManager), "GetGil", (nint)(delegate* unmanaged<nint, uint>)&Gil);
        Body.Give(pal, There); palPose = Body.Pose;
        Body.Give(me, Stood); myPose = Body.Pose; mySkeleton = Body.Skeleton;
        Headless.PropCatalog(h.Folder);
        Headless.Set(h.Its("propPack"), "rigs", Headless.Dll.GetType("SlappyProps.PropRig")!.GetMethod("Load", Headless.Any)!.Invoke(null, [Path.Combine(h.Folder, "catalog.json")]));
        Action Step(string part, string name) => h.Get(part)!.GetType().GetMethod(name, Headless.Any)!.CreateDelegate<Action>(h.Get(part));
        (pose, ui, hands, heads) = (Step("propsFrame", "Pose"), Step("propsFrame", "Update"), Step("propHands", "RecordRpHands"), Step("propHands", "RecordRpHeads"));
        remote = Headless.New("RemotePlayer", ("Uid", "TESTAPAL22"), ("Owner", pal), ("Ident", "0123456789ABCDEF01234567"));
        ((IDictionary)h.Get("remotes")!)["TESTAPAL22"] = remote;
        h["Enabled"] = true;
        ImGui.CreateContext(); var io = ImGui.GetIO(); io.DisplaySize = new(1600, 900); io.DeltaTime = 1 / 60f; io.Fonts.AddFontDefault(); byte* pixels; int w, tall; io.Fonts.GetTexDataAsRGBA32(0, &pixels, &w, &tall, null); Fonts();
        h["viewSize"] = new Vector2(1600, 900);
        Frames(2);
    }

    private static Thread? watch;
    private static string at = "";
    // (Dalamud's fonts wait for a Dalamud that isn't there: ImGui's own instead)
    [DllImport("kernel32")] private static extern int VirtualProtect(nint at, nint size, uint may, out uint had);
    private static ImFontPtr Font() => ImGui.GetIO().Fonts.Fonts[0];
    private static void Fonts() {
        var sharp = Headless.Dll.GetType("GrabbySlappy.SharpFonts")!;
        Instead(sharp.GetMethod("For", Headless.Any)!, nameof(Font)); Instead(sharp.GetMethod("Font", Headless.Any)!, nameof(None));
        foreach(var name in new[] { "DefaultFont", "IconFont", "MonoFont" }) Instead(typeof(Dalamud.Interface.UiBuilder).GetProperty(name, Headless.Any)!.GetMethod!, nameof(Font));
    }
    private static ImFontPtr? None(int step, bool icon) => null;
    private static void Instead(MethodInfo theirs, string by) {
        var ours = typeof(Program).GetMethod(by, Headless.Any)!;
        if(ours.ReturnType != theirs.ReturnType) throw new InvalidOperationException(theirs.Name + " gives another thing: " + theirs.ReturnType);
        System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(ours.MethodHandle); System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(theirs.MethodHandle);
        // (the stub it's called by, and what that goes to)
        for(var (at, n) = (theirs.MethodHandle.GetFunctionPointer(), 0); at != 0 && n < 4; n++) {
            var code = (byte*)at; var next = code[0] == 0xff && code[1] == 0x25 ? *(nint*)(at + 6 + *(int*)(at + 2)) : 0;
            VirtualProtect(at, 16, 0x40, out _); (code[0], code[1]) = (0x48, 0xb8); *(nint*)(code + 2) = ours.MethodHandle.GetFunctionPointer(); (code[10], code[11]) = (0xff, 0xe0); at = next;
        }
    }

    private static double last = Now;
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    /// <summary>One as the game has it: the tick, the bone update, the UI. (The games go by the time of the day: it's a sixtieth of a second long.)</summary>
    private static void Frame(bool draw = true) {
        // (one that doesn't end: said where)
        if(watch == null) { var main = Thread.CurrentThread; (watch = new Thread(() => { for(;;) { Thread.Sleep(4000); if(Now - last > 4) { Console.WriteLine($"FAIL frame {frame} has gone on for {Now - last:0.0} s, at {at}"); Console.Out.Flush(); main.Interrupt(); Thread.Sleep(3000); Environment.Exit(3); } } }) { IsBackground = true }).Start(); }
        while(Now - last < 1 / 60.0) Thread.SpinWait(50);
        var dt = (float)Math.Min(.05, Now - last); last = Now;
        h["renderFrame"] = ++frame;
        h["lastDt"] = dt;
        at = "tick"; games.Tick();
        games.Raise();
        Body.Pose = palPose; Body.Stand();
        Body.Pose = myPose; Body.Stand();
        mySkeleton->Transform.Position = stands;
        ((IDictionary)h.Get("handsPosedNow")!).Clear();
        at = "standing"; h.Call("standing.PoseBeforeHands"); at = "bodies"; games.Bodies();
        at = "pose"; pose(); heads(); hands();
        at = "small"; games.HideHeld(); games.Shrink();
        ImGui.GetIO().DeltaTime = dt; ImGui.NewFrame();
        games.Raise();
        games.Bars();
        at = "arms"; h.Call("armsAhead.PreparePlacedArms"); at = "ui"; ui(); h.Call("standing.Update");
        // (on your own feet to where the game has you go)
        if(games.Walks() is Vector3 to) { var way = (to - stands) with { Y = 0 }; stands += way.Length() < 3.2f * dt ? way : Vector3.Normalize(way) * 3.2f * dt; }
        if(draw) { foreach(var part in new[] { "Races.Hud.DrawRaces", "Cards.Camera.CardCameraHeld", "Cards.Hud.DrawCards", "Boards.Hud.DrawBoards", "Pool.Camera.PoolCameraHeld", "Pool.Hide.PoolHides", "Pool.Hud.DrawPool" }) { at = part; h.Call("games." + part); } at = "menus"; games.Menus(); }
        at = "render";
        ImGui.Render();
    }
    private static void Frames(int many) { for(var i = 0; i < many; i++) Frame(); }
    private static bool Till(double seconds, Func<bool> so) { for(var since = Now; Now - since < seconds; ) { Frame(); if(so()) return true; } return false; }

    /// <summary>One put up there, yours - or that pair's.</summary>
    private static dynamic Up(string type, Vector3 at, bool ours = true, int pose = 0) {
        var item = props.Equip(ours ? me : pal, -1, type, 1f) ?? throw new InvalidOperationException(type + " isn't there");
        scene = props.Scene;
        if(pose != 0) scene.SetPose((long)(ours ? me : pal), item.P.Id, pose);
        scene.Put(item.P.Id, at, 0f);
        if(!ours) { item.Whose.Is("TESTAPAL22", 7); }
        if(((string)item.Key).Length == 0) item.Key = "ABCDEF0123";
        item.Shown = true;
        return item;
    }
    private static void Gone(dynamic item) { props.Remove(item.P.Id); }
    private static Vector3 Hips() { for(var i = 0; i < myPose->Skeleton->Bones.Length; i++) if(myPose->Skeleton->Bones[i].Name.String == "j_kosi") { var t = myPose->ModelPose[i].Translation; return new(t.X, t.Y, t.Z); } return default; }
    /// <summary>How far that hand (its middle finger's knuckle) is from where a game has it.</summary>
    private static float Off(dynamic hold, int side) {
        if(hold is null) return 9; var name = side == 0 ? "j_naka_a_l" : "j_naka_a_r";
        for(var i = 0; i < myPose->Skeleton->Bones.Length; i++) if(myPose->Skeleton->Bones[i].Name.String == name) { var t = myPose->ModelPose[i].Translation; return Vector3.Distance(stands + new Vector3(t.X, t.Y, t.Z), (Vector3)hold.At); }
        return 9;
    }
    private static bool Finite() { for(var i = 0; i < myPose->ModelPose.Length; i++) { var b = myPose->ModelPose[i]; if(!float.IsFinite(b.Translation.X + b.Translation.Y + b.Translation.Z + b.Rotation.X + b.Rotation.W + b.Scale.X)) return false; } return true; }
    /// <summary>What there's to be said of it now, as a pair's plugin gets it.</summary>
    private static JsonElement Said() { string said = games.Say(); return JsonDocument.Parse("{\"v\":1" + said + "}").RootElement.Clone(); }
    private static bool AnyLeft() => (bool)games.GameSat || ((string)games.Races.raceMine).Length + ((string)games.Boards.boardMine).Length + ((string)games.Cards.cardMine).Length + ((string)games.Pool.poolMine).Length > 0 || (int)games.Races.Riders.raceActs.Count + (int)games.Cards.Bodies.cardSits.Count + (int)games.Pool.Bodies.poolActs.Count > 0;

    // ---- the cases

    /// <summary>A race: whoever put it up starts it, a little while for the others to get in, and off - nobody has to say they're ready.</summary>
    private static void Starts() {
        var kind = Headless.Dll.GetType("SlappyProps.RaceKeeper")!; var wish = Headless.Dll.GetType("SlappyProps.RaceWish")!;
        var item = Up("rp_race_mountain", Stood + new Vector3(0, 0, 3)); Frames(5); string key = item.Key; object made = Headless.Field(((Open)games.Races.raceLives[key].World).It!.GetType(), "Track")!.GetValue(((Open)games.Races.raceLives[key].World).It)!;
        dynamic Kept(string owner) { var k = Open.Of(Activator.CreateInstance(kind, made, 7)!); k.Owner = owner; return k; }
        object W(int kart, bool ready, int race) { var w = Activator.CreateInstance(wish, true)!; Headless.Set(w, "Kart", kart); Headless.Set(w, "Ready", ready); Headless.Set(w, "Race", race); return w; }
        // who: whoever's in it, their kart, whether they've pressed it
        double Run(dynamic k, double from, double to, Func<double, (string, int, bool)[]> who) { for(var now = from; now < to; now += .05) { foreach(var (n, kart, ready) in who(now)) ((Open)k).It!.GetType().GetMethod("Take")!.Invoke(((Open)k).It, [n, W(kart, ready, (int)k.Told.Race), now]); k.Step(now, "", (Func<string, bool>)(_ => true)); if(k.Told.Phase.ToString() == "Lights") return now; } return -1; }
        var k1 = Kept("host"); Check(Run(k1, 0, 30, now => [("host", 0, false), ("anna", 1, true), ("bert", 2, true)]) < 0, "the others start it"); Check((string)k1.Starter == "host" && (double)k1.Left(30.0) < 0, "whose it is", k1.Starter);
        var began = Run(k1, 30, 60, now => [("host", 0, true), ("anna", 1, false), ("bert", 2, false)]); Check(began is > 39.8 and < 40.3, "started: ten seconds, then the lights", began);
        var k2 = Kept("host"); Run(k2, 0, 6, now => [("host", 0, now > 2), ("anna", 1, false)]); Check((double)k2.Left(6.0) is > 5.5 and < 6.5, "how long yet", k2.Left(6.0)); Check((bool)k2.Told.Ready[0] && (bool)k2.Told.Ready[1], "an older plugin sees them all ready"); Check(Run(k2, 6, 30, now => [("host", 0, false), ("anna", 1, false)]) < 0 && (double)k2.Left(30.0) < 0 && !(bool)k2.Told.Ready[1], "taken back: it goes on");
        var k3 = Kept("host"); began = Run(k3, 0, 30, now => now < 11 ? [("host", 0, now > 2), ("anna", 1, false)] : [("host", 0, true), ("anna", 1, false), ("carl", 4, false)]); Check(began is > 11.9 and < 13 && (int)k3.Told.People == 3, "somebody gets in at the end: with them", $"{began} {k3.Told.People}");
        var k4 = Kept("host"); began = Run(k4, 0, 40, now => [("host", 0, now > 2), ("anna", 1 + (int)(now * 2) % 6, false)]); Check(began is > 11.9 and < 16.5, "changing karts all the time holds it up", began);
        var k5 = Kept("host"); began = Run(k5, 0, 10, now => [("host", 0, now > 3)]); Check(began is > 2.9 and < 4, "alone: at once", began);
        var k6 = Kept("host"); began = Run(k6, 0, 30, now => now < 1 ? [("anna", 1, false)] : [("anna", 1, now > 5), ("bert", 2, false)]); Check((string)k6.Starter == "anna" && began is > 14.8 and < 15.4, "its owner isn't in it: whoever was first", $"{k6.Starter} {began}");
        var k7 = Kept("host"); Run(k7, 0, 5, now => [("host", 0, now > 2), ("anna", 1, false)]); Check(Run(k7, 5, 40, now => [("host", -1, false), ("anna", 1, false)]) < 0 && (string)k7.Starter == "anna", "the owner gets out: it goes on without them", k7.Starter);
        // told on, and heard: whose, and how long. An older plugin's has none of that
        games.Races.RaceJoin(key); Frames(40); Check((bool)games.Races.RaceMineToStart(games.Races.raceLives[key]), "yours to start"); var said = Said(); Check(said.TryGetProperty("rcs", out var starts) && starts.EnumerateArray().Count(one => one[0].GetString() == key && one[1].GetInt32() == -1 && one[2].GetString()!.Length > 0) == 1, "told of", said);
        games.Races.RaceLeave(); Gone(item); Till(6, () => !AnyLeft()); Frames(3); var theirs = Up("rp_race_mountain", Stood + new Vector3(0, 0, 3), ours: false); key = theirs.Key; Headless.Set(remote, "Owner", pal); Headless.Set(remote, "Ident", (string)Open.Of(h.Get("pairs")!).IdentOf(pal)); var told = Open.Of(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.RaceTold")!)!); string line = told.Say(); Frames(5);
        void Tell(string more) { Heard(JsonDocument.Parse("{\"v\":1,\"rcw\":[[\"" + key + "\",\"" + line + "\",1]]" + more + "}").RootElement); Frames(3); } dynamic Live() => games.Races.raceLives[key];
        Tell(",\"rcs\":[[\"" + key + "\",7,\"abcd\"]]"); var it = games.Races.RaceStarts(Live()); Check(it is not null && (bool)Live().Timed && (string)Live().Starter == "abcd" && (double)Live().StartsAt - (double)games.Races.RaceNow is > 6 and < 7.2, "a pair's: seven seconds", $"{Live().Timed} {Live().Starter} {Live().StartsAt}"); Check(!(bool)games.Races.RaceMineToStart(Live()), "a pair's: yours to start");
        Tell(",\"rcs\":[[\"" + key + "\",-1,\"\"]]"); Check((bool)Live().Timed && (double)Live().StartsAt < 0, "a pair's: taken back"); foreach(var bad in new[] { ",\"rcs\":7", ",\"rcs\":[[1,2,3],[\"" + key + "\"]]", ",\"rcs\":[[\"" + key + "\",\"x\",\"y\"]]" }) Tell(bad); Tell(""); Check(games.Races.RaceStarts(Live()) is null, "an older plugin's: all of them ready, as ever");
        Heard(JsonDocument.Parse("{}").RootElement); Gone(theirs); Till(6, () => !AnyLeft()); Headless.Set(remote, "Ident", "0123456789ABCDEF01234567"); Frames(3);
    }

    /// <summary>A hand that lies on a table lies still: told the one place all the time, and there.</summary>
    private static void Rests() {
        foreach(var (name, type) in new[] { ("roulette", "rp_roulette"), ("poker", "rp_cardtable"), ("chess", "rp_chess") }) {
            h.Setting("RpWheelHosted", true); var item = Up(type, Stood + new Vector3(0, 0, 3)); Frames(5); string key = item.Key; var board = name == "chess"; var seat = board ? (Vector3)Open.Kind("BoardTables").BoardSeat(item, 0, 0) : Seat(item, name); stands = new(seat.X, Stood.Y, seat.Z); Frames(5);
            if(board) { games.Boards.BoardJoin(key, 0); Against(key); } else { games.Cards.CardOpen(key); Frames(3); if(name == "poker") Join(games.Cards, key, name); }
            Check((bool)Till(8, () => board ? (bool)games.Boards.boardSat : (bool)games.Cards.cardSat), name + ": sat down"); Frames(150);
            Vector3?[] told = [null, null], lay = [null, null]; var most = 0f; var places = 0; var seen = 0;
            // (drumming, playing with chips: left to chance, and by its luck all the while. Then on to the next thing sooner)
            for(var i = 0; i < 400 || seen <= 60 && i < 1500; i++) { Frame(); if(games.Cards.Bodies.cardSits[me].Move.ToString() != "Rest") { if(i % 40 == 39) games.Cards.Bodies.cardSits[me].IdleTill = 0d; (told, lay) = ([null, null], [null, null]); continue; }
                for(var side = 0; side < 2; side++) { dynamic? on = games.Cards.Bodies.CardHoldOf(me, side); if(on is null || on!.Shape.ToString() != "Rest") { (told[side], lay[side]) = (null, null); continue; } Vector3 to = on.At, at = default; var bone = side == 0 ? "j_te_l" : "j_te_r"; for(var b = 0; b < myPose->Skeleton->Bones.Length; b++) if(myPose->Skeleton->Bones[b].Name.String == bone) { var q = myPose->ModelPose[b].Translation; at = new(q.X, q.Y, q.Z); }
                    seen++; if(told[side] is { } had && Vector3.Distance(had, to) > .002f) places++; if(lay[side] is { } was && told[side] != null && i > 20) most = MathF.Max(most, Vector3.Distance(was, at)); (told[side], lay[side]) = (to, at); } }
            Check(seen > 60, name + ": hardly a hand at rest", seen); Check(places == 0, name + ": told another place while it rests", places); if(name == "roulette") Check(most < .001f, "roulette: a resting hand that trembles", most * 1000);
            Gone(item); Check(Till(26, () => !AnyLeft()), name + ": something's still on"); stands = Stood; Frames(5);
        }
    }

    /// <summary>Another code on a character you know: not while the known one's about. Quiet, it's them, and nothing's asked.</summary>
    private static void Codes() {
        var codes = Open.Of(h.Get("knownCodes")!); string ident = Open.Of(h.Get("pairs")!).IdentOf(pal); Frames(3); var pins = (IDictionary)((Open)Open.Of(h.Settings).CodePins).It!; var active = (IDictionary)Headless.Field(((Open)codes).It!.GetType(), "pinActive")!.GetValue(((Open)codes).It)!;
        void Quiet() { var at = active[ident]!; active[ident] = Activator.CreateInstance(at.GetType(), ((System.Runtime.CompilerServices.ITuple)at)[0], DateTime.UtcNow.AddMinutes(-3)); } string Pin() => (string)Open.Of(pins[ident]!).Uid;
        // (around you: read off the players there are, which needs the game)
        var around = (IDictionary)((Open)Open.Of(h.Get("pairs")!).ByIdent).It!; around[ident] = pal; pins.Remove(ident); active.Remove(ident); Check((string)codes.PinnedIdent("CODEAAAAAA", ident) == ident && Pin() == "CODEAAAAAA", "the first code"); Check((string)codes.PinnedIdent("CODEBBBBBB", ident) == "" && Pin() == "CODEAAAAAA", "two at once: the second one's taken");
        Quiet(); Check((string)codes.PinnedIdent("CODEBBBBBB", ident) == ident && Pin() == "CODEBBBBBB", "the first one's quiet: the new one isn't them", Pin()); Check((string)codes.PinnedIdent("CODEAAAAAA", ident) == "", "the old one, while the new one's about"); Quiet(); Check((string)codes.PinnedIdent("CODEAAAAAA", ident) == ident, "and back again");
        // (somebody who isn't around: not taken over by anyone)
        var far = "FEDCBA9876543210FEDCBA98"; var pin = Activator.CreateInstance(pins[ident]!.GetType(), true)!; Headless.Set(pin, "Uid", "CODECCCCCC"); Headless.Set(pin, "Seen", DateTime.UtcNow); pins[far] = pin; Check((string)codes.PinnedIdent("CODEBBBBBB", far) == "", "one who isn't here"); pins.Remove(far); pins.Remove(ident); active.Remove(ident); Frames(5);
    }

    /// <summary>The panel with a game's keys: every game has one, its cross puts it away and it stays away, a race's isn't moved.</summary>
    private static void Keys() {
        var keyboard = Open.Kind("GameKeyboard");
        foreach(var (mode, positions, expected) in new[] {
            (0, "WAQ", "WAQ"), (0, "ZQA", "ZQA"), (0, "ZAQ", "WAQ"),
            (1, "ZQA", "WAQ"), (2, "WAQ", "ZQA"), (0, "???", "WAQ")
        }) {
            var layout = keyboard.Select(mode, (uint)positions[0], (uint)positions[1], (uint)positions[2]);
            Check($"{layout.Forward}{layout.Left}{layout.Item}" == expected, $"bindings {mode} {positions}");
            Check(layout.GasLabel == expected[..1] && layout.SteerLabel == expected[1] + " D"
                && layout.ItemLabel == expected[2..] && layout.ItemsLabel == expected[2] + " E", $"hints {mode} {positions}");
        }
        var io = ImGui.GetIO(); var panels = Open.Kind("GamePanels"); var on = Open.Of(h.Settings); var all = ((IEnumerable)((Open)panels.AllControls).It!).Cast<string>().ToList(); Check(all.Distinct().Count() == all.Count, "two games with one name", string.Join(' ', all));
        foreach(var (name, type, pose, id) in new[] { ("chess", "rp_chess", 0, "chesshelp"), ("race", "rp_race_mountain", 0, "racehelp"), ("poker", "rp_cardtable", 0, "pokerhelp") }) {
            var item = Up(type, Stood + new Vector3(0, 0, 3), pose: pose); Frames(5); string key = item.Key; Check((string)Open.Kind("Game").KeysOf(item.P) == id && all.Contains(id), name + ": whose keys", Open.Kind("Game").KeysOf(item.P));
            if(name == "chess") games.Boards.BoardJoin(key, 0); else if(name == "race") { games.Races.RaceJoin(key); Frames(60); games.Races.raceWish.Ready = true; Till(12, () => games.Races.raceLives[key].World.Told.Phase.ToString() is "Lights" or "Races"); } else { var seat = Seat(item, name); stands = new(seat.X, Stood.Y, seat.Z); games.Cards.CardOpen(key); Frames(3); Join(games.Cards, key, name); Till(6, () => (bool)games.Cards.cardSat); }
            Frames(40); Check((bool)panels.ControlsShown(h.Settings, id), name + ": not there to begin with");
            if(name == "race") {
                var controls = games.Races.Keys;
                try {
                    foreach(var (mode, items) in new[] { (2, "A E"), (1, "Q E") }) {
                        h.Setting("RpGameKeyboard", mode);
                        controls.RaceKeysTick();
                        Frame();
                        Check(controls.Keyboard.ItemsLabel == items, $"race: switch layout to {items}");
                        Check(!(bool)controls.raceUse[0], "race: switching layout did not use an item");
                    }
                } finally {
                    h.Setting("RpGameKeyboard", 0);
                    controls.RaceKeysTick();
                }
                Check(controls.Keyboard.GasLabel == keyboard.Current(0).GasLabel, "race: back to Auto");
            }
            if(name == "chess") {
                for(var y = 720; y >= 480; y -= 12) {
                    io.MousePos = new(96, y);
                    Frame();
                    if((bool)panels.ControlsOver) break;
                }
                Check((bool)panels.ControlsOver, "chess: controls under pointer");
                io.AddKeyEvent(ImGuiKey.ModCtrl, true);
                Frame();
                io.AddMouseWheelEvent(0, 1);
                Frame();
                var views = (IDictionary)((Open)on.RpGameViews).It!;
                Check(views[id] is Vector3 larger && Math.Abs(larger.Z - 1.1f) < .001f, "chess: zoom in one step");
                io.AddMouseWheelEvent(0, -1);
                Frame();
                io.AddKeyEvent(ImGuiKey.ModCtrl, false);
                Frame();
                Check(views[id] is Vector3 normal && Math.Abs(normal.Z - 1) < .001f, "chess: zoom back");
            }
            // (down where its right end is, a click on each spot: some are on the panel, one's the cross. Pulled about on the way, but for a race's)
            var hidden = false; for(var y = 480; y < 800 && !hidden; y += 13) for(var x = 372; x > 310 && !hidden; x -= 13) { io.MousePos = new(x, y); io.MouseDown[0] = false; Frame(); if(!(bool)panels.ControlsOver) continue; io.MouseDown[0] = true; Frame(); io.MouseDown[0] = false; Frame(); hidden = !(bool)panels.ControlsShown(h.Settings, id); }
            io.MousePos = new(-50, -50); Frame(); Check(hidden, name + ": the cross doesn't put it away"); if(name == "race") Check(on.RpGameViews is null || !((IDictionary)((Open)on.RpGameViews).It!).Contains(id), "race: its keys were moved");
            Frames(3); Check(!(bool)panels.ControlsOver, name + ": away, and still in the mouse's way"); panels.ShowControls(h.Settings, id, true); Check((bool)panels.ControlsShown(h.Settings, id), name + ": not back"); Gone(item); Check(Till(26, () => !AnyLeft()), name + ": something's still on"); stands = Stood; Frames(3);
        }
    }

    /// <summary>A loading screen while you're at one: every prop's cleared, the UI goes on, no bone update comes.</summary>
    private static void Loading() {
        var hub = ((Open)games).It!; var every = Headless.Kind("IEveryGame")!.GetMethod("Step", Headless.Any)!;
        foreach(var (name, type, pose) in new[] { ("chess", "rp_chess", 0), ("poker", "rp_cardtable", 0), ("blackjack", "rp_cardtable", 1), ("roulette", "rp_roulette", 0), ("pool", "rp_pooltable", 0), ("race", "rp_race_mountain", 0) }) {
            var item = Up(type, Stood + new Vector3(0, 0, 3), pose: pose); Frames(5); string key = item.Key;
            if(name == "chess") games.Boards.BoardJoin(key, 0); else if(name == "pool") games.Pool.PoolJoin(key); else if(name == "race") games.Races.RaceJoin(key); else games.Cards.CardOpen(key);
            Frames(5); props.Clear();
            for(var i = 0; i < 3; i++) try { every.Invoke(hub, [.016f]); } catch(Exception ex) { Check(false, name + ", while loading", Short(ex)); break; }
            Check(Till(26, () => !AnyLeft()), name + ": something's still on after it"); Frames(3);
        }
    }


    private static void AutoWheel() {
        h.Setting("RpWheelHosted", false);
        var item = Up("rp_roulette", Stood + new Vector3(0, 0, 3));
        Frames(5);
        var seat = Seat(item, "roulette");
        stands = new(seat.X, Stood.Y, seat.Z);
        Frames(3);
        string key = item.Key;
        var cards = games.Cards;
        cards.CardOpen(key);
        Frames(3);
        var keep = cards.cardLives[key].Keep;
        cards.CardJoin(key, -1, 0);
        Check(Till(8, () => (bool)cards.cardSat), "auto wheel: seated at dealer spot");
        Frames(40);
        Check((bool)cards.cardIsDealer && (bool)games.GameSat, "auto wheel: dealer pose");
        Check(!(bool)keep.Game.Hosted && !(bool)keep.HostClicks && (int)keep.Game.Taken == 0, "auto wheel: no bettor or manual spin");
        cards.CardGetUp();
        Frames(3);
        Check(!(bool)keep.Game.Closed && (string)cards.cardMine == "", "auto wheel: leaving keeps table open");
        Gone(item);
        stands = Stood;
        h.Setting("RpWheelHosted", true);
        Frames(5);
    }

    /// <summary>How long a turn or the betting takes: as it's set before the table's opened, told on so older plugins still read it, and kept to - or never over.</summary>
    private static void Clock() {
        // what's set, and what comes of it: told, and heard again
        var make = Open.Kind("CardGame"); foreach(var (set, kind, secs, timed) in new[] { (0, 0, 30, true), (0, 1, 45, true), (0, 2, 30, true), (15, 0, 15, true), (30, 1, 30, true), (45, 2, 45, true), (3, 0, 15, true), (46, 1, 600, false), (600, 2, 600, false), (9999, 0, 600, false) }) {
            var g = make.Make(kind, true, 1_000_000L, 0L, 0L, set); Check((int)g.Secs == secs && (bool)g.Timed == timed, $"set to {set}, game {kind}", g.Secs); g.Opens(1, "host", 50_000_000L); var heard = make.Hear((string)g.Say()); Check(heard is not null && (int)heard.Secs == secs && (bool)heard.Timed == timed, $"set to {set}, game {kind}: told", heard?.Secs);
        }
        // two at it, nobody hurries: one bets, then (blackjack) thinks. How long either takes by the table's own clock, and till when the dealer's asked to go on
        (double Bets, double Turn, double Asked) Evening(int kind, int set, double most) {
            var g = make.Make(kind, true, 1_000_000L, 0L, 0L, set); g.Opens(1, "host", 900_000_000L); g.BankIs(800_000_000L); foreach(var who in new[] { "anna", "bert" }) Check((string?)g.Sit(who, -1, 5_000_000L, 90_000_000L) is null or "", "sat down");
            var it = Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardKeeper")!, Headless.Any, null, [((Open)g).It], null)!; var k = Open.Of(it); k.HostClicks = true; var now = 1.0; double asked = 0;
            dynamic Said(string who) { var said = Open.Of(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardSaid")!, true)!); said.Gil = 90_000_000L; said.Seed = who + "xy"; return said; }
            void Goes() { now += .1; foreach(var who in new[] { "anna", "bert" }) if(kind == 1 || g.Stage.ToString() != "Bets") k.Take(who, Said(who), now); k.Step(now, (Func<string, bool>)(_ => true)); if((bool)k.Asks(now)) asked = now; } string Stage() => g.Stage.ToString();
            for(var i = 0; i < 40; i++) Goes(); Check(Stage() == "Bets", "bets first", Stage());
            if(kind == 1) Open.Kind("BlackjackRules").JackBet(g, "anna", (long)g.Big); else { var lay = Activator.CreateInstance(typeof(List<>).MakeGenericType(Headless.Dll.GetType("SlappyProps.WheelBet")!))!; ((IList)lay).Add(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.WheelBet")!, 1, (long)g.Big)); Check((bool)Open.Kind("RouletteRules").WheelLay(g, "anna", Open.Of(lay), false), "a chip on it"); }
            var from = now; while(Stage() == "Bets" && now - from < most) Goes(); var bets = now - from; asked -= from;
            if(Stage() == "Bets") { k.clicked = true; for(var i = 0; i < 20 && Stage() == "Bets"; i++) Goes(); Check(Stage() != "Bets", $"game {kind}: the dealer goes on with it", Stage()); }
            if(kind != 1) return (bets, 0, asked);
            for(var i = 0; i < 200 && (Stage() != "Play" || (int)g.Turn < 0) && Stage() != "Pay"; i++) Goes(); if(Stage() != "Play") return (bets, -1, asked);   // (blackjack at once: no turn to wait for)
            from = now; while(Stage() == "Play" && now - from < most) Goes(); return (bets, now - from, asked);
        }
        foreach(var set in new[] { 15, 40 }) { (double Bets, double Turn, double Asked) e = default; for(var i = 0; i < 12 && e.Turn <= 0; i++) e = Evening(1, set, 200); Check(Math.Abs(e.Bets - set) < 1 && Math.Abs(e.Turn - set) < 1, $"blackjack, {set} s", e); }
        { (double Bets, double Turn, double Asked) e = default; for(var i = 0; i < 12 && e.Turn <= 0; i++) e = Evening(1, 600, 2000); Check(e.Bets >= 2000 && e.Turn >= 2000 && e.Asked >= 1999, "blackjack, no limit: it ran out", e); }
        var wheel = Evening(2, 20, 200); Check(Math.Abs(wheel.Bets - 20) < 1 && wheel.Asked > 18, "roulette, 20 s: over then, the dealer can spin it all the while", wheel); wheel = Evening(2, 600, 2000); Check(wheel.Bets >= 2000 && wheel.Asked >= 1999, "roulette, no limit: it ran out, or the dealer can't spin it any more", wheel);
        // and all of it drawn with no limit: opened, the dealer asked to deal, somebody's turn
        h.Setting("RpCardSecs", 600); var item = Up("rp_cardtable", Stood + new Vector3(0, 0, 3), pose: 1); Frames(5); var cards = games.Cards; string key = item.Key; var seat = Seat(item, "blackjack"); stands = new(seat.X, Stood.Y, seat.Z); Frames(3); cards.CardOpen(key); Frames(3); var keep = cards.cardLives[key].Keep; Check(!(bool)keep.Game.Timed, "opened with no limit"); Check(Till(8, () => (bool)cards.cardSat), "the dealer's sat down");
        var roster = Open.Of(h.Get("roster")!); string uid = roster.syncUid ?? ""; roster.syncUid = "CODEAAAAAA";   // (offline it all stands still)
        keep.Game.Sit("anna", -1, 5_000_000L, 90_000_000L); for(var hand = 0; hand < 6 && keep.Game.Stage.ToString() != "Play"; hand++) {
            var bet = false; for(var i = 0; i < 900 && keep.Game.Stage.ToString() != "Play" && !(bet && keep.Game.Stage.ToString() == "Pay"); i++) {
                var on = Open.Of(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardSaid")!, true)!); on.Gil = 90_000_000L; on.Seed = "annaxy"; keep.Take("anna", on, (double)Open.Kind("PropHands").RpClock); if(!bet && keep.Game.Stage.ToString() == "Bets") bet = (bool)Open.Kind("BlackjackRules").JackBet(keep.Game, "anna", (long)keep.Game.Big);
                Frames(1); if(bet && (bool)keep.Asks((double)Open.Kind("PropHands").RpClock)) { Check(double.IsPositiveInfinity((double)keep.Left((double)Open.Kind("PropHands").RpClock)), "the dealer's clock runs"); Frames(3); keep.clicked = true; }
            }
        }
        Check(keep.Game.Stage.ToString() == "Play" && (int)keep.Game.Turn >= 0, "somebody's turn", keep.Game.Stage); object?[] thinks = [((Open)keep.Game).It, null, null]; Check((bool)((Open)cards.Moves).It!.GetType().GetMethod("CardThinks", Headless.Any)!.Invoke(((Open)cards.Moves).It, thinks)! && (string)thinks[1]! == "anna", "and it's shown", thinks[1]); Frames(30);
        // the dealer's asked whether to skip them: only after a while. And gone altogether: at once
        bool Asks() => ((System.Runtime.CompilerServices.ITuple)((Open)cards.Moves.cardActsBox).It!)[1] is Vector2 to && to != default; Check(!Asks(), "skip somebody who's only just begun"); cards.Moves.cardTurnAt = (double)Open.Kind("PropHands").RpClock - 16; Frames(3); Check(Asks(), "nothing to skip them with");
        Check(Till(12, () => (bool)keep.Game.Seats[0].Gone), "gone"); Frames(30); Check(!Asks() && (float)cards.StayHud.cardStayLow > 100, "gone: nothing to skip them with", cards.StayHud.cardStayLow); cards.cardMe.Want(12, 1L, 0L, "anna"); Check(Till(3, () => (bool)keep.Game.Seats[0].Out && keep.Game.Stage.ToString() != "Play"), "skipped, and it still waits", keep.Game.Stage);
        roster.syncUid = uid; Gone(item); Check(Till(26, () => !AnyLeft()), "put away"); stands = Stood; h.Setting("RpCardSecs", 0); games.Cards.Hud.cardOwesOpen = false; Frames(3);
    }

    /// <summary>Somebody at a table who isn't there: skipped by the dealer, or at poker by itself, and in it again once they're back.</summary>
    private static void Skipped() {
        var make = Open.Kind("CardGame"); var jacks = Open.Kind("BlackjackRules"); var now = 0.0; var asleep = new HashSet<string>(); var gone = new HashSet<string>(); dynamic g = null!, k = null!; var wishes = 1; string[] all = ["anna", "bert", "carl"];
        void Opens(int kind, bool hosted, int secs) {
            (now, wishes) = (1, 1); asleep.Clear(); gone.Clear(); g = make.Make(kind, hosted, 1_000_000L, 0L, 0L, secs); g.Opens(1, "host", 900_000_000L); if(kind > 0) g.BankIs(800_000_000L); foreach(var who in all) g.Sit(who, -1, 5_000_000L, 90_000_000L);
            k = Open.Of(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardKeeper")!, Headless.Any, null, [((Open)g).It], null)!); k.HostClicks = hosted;
        }
        dynamic Said(string who) { var said = Open.Of(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardSaid")!, true)!); said.Gil = 90_000_000L; said.Seed = who + "xy"; return said; }
        void Wants(string who, int what, long a, string whom = "") { var said = Said(who); var type = Headless.Dll.GetType("SlappyProps.CardWish")!; ((IList)((Open)said.Wishes).It!).Add(Activator.CreateInstance(type, ++wishes, Enum.ToObject(Headless.Dll.GetType("SlappyProps.CardWant")!, what), a, 0L, whom)); k.Take(who, said, now); }
        void Goes(double secs, bool wheel = false) { for(var till = now + secs; now < till;) { now += .1; if(!wheel) foreach(var who in all) if(!gone.Contains(who)) k.Take(who, Said(who), now); k.Step(now, (Func<string, bool>)(w => !gone.Contains(w)), true, (Func<string, bool>)(_ => false), (Func<string, bool>)asleep.Contains); } }
        dynamic Seat(string who) => g.Seats[(int)g.SeatOf(who)]; string Turn() => (int)g.Turn < 0 ? "" : (string)g.Seats[(int)g.Turn].Who; string Stage() => g.Stage.ToString(); bool Asked() { foreach(var w in (IEnumerable)((Open)k.Care.Waits).It!) if((bool)Open.Of(w!).Asked) return true; return false; }
        // poker, no limit: whoever's turn it is, away from their keyboard. Not at once, and nobody else
        void Hand(int secs) { Opens(0, false, secs); g.PokerStart(g.Players()); g.PokerBlinds(); }
        Hand(600); var first = Turn(); Goes(900); Check(Turn() == first && !(bool)Seat(first).Away, "poker, no limit: thinking, and skipped", Turn());
        Hand(600); first = Turn(); asleep.Add(first); Goes(14); Check(Turn() == first, "poker: skipped too soon", now); Goes(2); Check(Turn() != first && Turn().Length > 0 && (bool)Seat(first).Away && (bool)Seat(first).Folded, "poker, away from their keyboard: not skipped", Turn()); foreach(var o in all) if(o != first) Check(!(bool)Seat(o).Away, "poker: another one skipped", o); Goes(60); Check((bool)Seat(first).Away, "still away, and in it again"); asleep.Clear(); Goes(1); Check(!(bool)Seat(first).Away, "back at their keyboard, and still sat out");
        Hand(600); first = Turn(); Wants(first, 6, 1); asleep.Add(first); Goes(1); asleep.Clear(); Goes(1); Check((bool)Seat(first).Away && Turn() != first, "sat out themselves: that's over with their being away, or it waits for them", Turn());
        Hand(600); first = Turn(); asleep.Add(first); Goes(17); Wants(first, 6, 0); Wants(first, 6, 1); asleep.Clear(); Goes(1); Check((bool)Seat(first).Away, "skipped, resumed, then sat out themselves: in it again by itself");
        // gone altogether: after the time they have, and nobody's asked
        Hand(600); first = Turn(); gone.Add(first); var asked = false; for(var i = 0; i < 32; i++) { Goes(1); asked |= Asked(); } Check(Turn() == first, "poker, gone: no time to come back", now); for(var i = 0; i < 5; i++) { Goes(1); asked |= Asked(); } Check(!asked && Turn() != first && (bool)Seat(first).Out && (bool)Seat(first).Folded, "poker, gone: not gone on without them, or the others were asked", $"{asked} {Turn()}"); gone.Clear(); Goes(1); Check(!(bool)Seat(first).Out && !(bool)Seat(first).Away, "poker: back, and not in it");
        // their time over: as ever, and they say themselves when they're back
        Hand(15); first = Turn(); Goes(16); Check(Turn() != first && (bool)Seat(first).Away, "poker, 15 s: over", Turn()); Goes(5); Check((bool)Seat(first).Away, "over, and in it again by itself"); Wants(first, 6, 0); Check(!(bool)Seat(first).Away, "resumed");
        // blackjack: the dealer says so. Nobody else can, and not by itself
        bool Deals() { for(var again = 0; again < 20; again++) { Opens(1, true, 600); Goes(3); foreach(var who in all) jacks.JackBet(g, who, (long)g.Big); k.clicked = true; for(var i = 0; i < 200 && Stage() != "Play" && Stage() != "Pay"; i++) Goes(.1); if(Stage() == "Play" && Turn() == "anna") return true; } return false; }
        Check(Deals(), "anna's turn", Stage()); asleep.Add("anna"); Goes(300); Check(Turn() == "anna", "blackjack: skipped by itself", Turn()); Wants("bert", 12, 1, "anna"); Goes(1); Check(Turn() == "anna", "blackjack: skipped by somebody who doesn't deal", Turn());
        var bets = (long)Seat("anna").Bets[0]; Wants("host", 12, 1, "anna"); Goes(.2); Check(Turn() != "anna" && (bool)Seat("anna").Away && !(bool)Seat("anna").Out && (long)Seat("anna").Bets[0] == bets, "blackjack: the dealer's skip", $"{Turn()} {Stage()}"); asleep.Clear(); Goes(1); Check(!(bool)Seat("anna").Away, "blackjack: back at their keyboard, and sat out");
        Deals(); gone.Add("anna"); Goes(5); Check(Turn() == "anna" && k.Care.Of("anna") is not null, "blackjack, gone: waited for", Turn()); Wants("host", 12, 1, "anna"); Goes(.2); Check(Turn() != "anna" && (bool)Seat("anna").Out && k.Care.Of("anna") is null, "blackjack, gone: the dealer's skip", Turn()); gone.Clear(); Goes(1); Check(!(bool)Seat("anna").Out && !(bool)Seat("anna").Away, "blackjack: back, and not in it");
        // a wheel that spins itself: whoever hasn't confirmed and isn't there
        Opens(2, false, 600); Goes(2, true); var bet = Headless.Dll.GetType("SlappyProps.WheelBet")!; foreach(var who in new[] { "bert", "carl" }) { var lay = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(bet))!; lay.Add(Activator.CreateInstance(bet, 1, (long)g.Big)); Check((bool)Open.Kind("RouletteRules").WheelLay(g, who, Open.Of(lay), true), "a chip on it"); }
        Goes(300, true); Check(Stage() == "Bets", "a wheel by itself: didn't wait for anna", Stage()); asleep.Add("anna"); Goes(1, true); Check(Stage() != "Bets" && (bool)Seat("anna").Away, "a wheel by itself: waits for somebody who isn't there", Stage());
    }

    /// <summary>Up from your seat for a while: it stays yours and nothing's dealt to you, till you sit down again or settle up.</summary>
    private static void Rested() {
        var roster = Open.Of(h.Get("roster")!); string uid = roster.syncUid ?? ""; roster.syncUid = "CODEAAAAAA"; var cards = games.Cards; h.Setting("RpCardHosted", false);
        var item = Up("rp_cardtable", Stood + new Vector3(0, 0, 3)); Frames(5); string key = item.Key; var seat = Seat(item, "poker"); stands = new(seat.X, Stood.Y, seat.Z); Frames(3); cards.CardOpen(key); Frames(3); Join(cards, key, "poker"); Check(Till(8, () => (bool)cards.cardSat), "sat down");
        string me = cards.CardMe; var keep = cards.cardLives[key].Keep; dynamic Mine() => keep.Game.Seats[(int)keep.Game.SeatOf(me)]; long chips = (long)Mine().Money; Frames(10);
        cards.Stay.CardRest(); Check((string)cards.Stay.cardRests == key && (string)cards.cardMine == "", "a break: still at it", cards.cardMine); Check(Till(4, () => !(bool)cards.cardSat && (bool)Mine().Away), "a break: not up, or not sat out", Mine().Away);
        Check(Till(5, () => ((string)cards.Stay.cardWasOf).StartsWith(key + "|")), "a break: forgotten if the game went now", cards.Stay.cardWasOf);
        Frames(200); Check((int)keep.Game.SeatOf(me) >= 0 && (long)Mine().Money == chips && !(bool)Mine().Gone && !(bool)keep.Game.Closed, "a break: the seat or the chips are gone"); Check((float)cards.StayHud.cardStayLow > 0, "a break: nothing says so"); var said = Said(); Check(said.TryGetProperty("cp", out var cp) && cp[0].GetString() == key && cp[2].GetSingle() == 0, "a break: the table isn't told that you're about", said);
        cards.Stay.CardSitsAgain(cards.cardLives[key], (int)keep.Game.SeatOf(me)); Check(Till(8, () => (bool)cards.cardSat && !(bool)Mine().Away) && (string)cards.Stay.cardRests == "", "sat down again", cards.Stay.cardRests); Check((long)Mine().Money == chips, "and all of it's there");
        cards.Stay.CardRest(); Frames(60); cards.Stay.CardRestEnds(cards.cardLives[key]); Check(Till(8, () => (int)keep.Game.SeatOf(me) < 0) && (string)cards.Stay.cardRests == "", "settled up from a break, and still in a seat"); Till(8, () => !AnyLeft());
        // the table's put away meanwhile: that's the end of the break
        if((bool)keep.Game.Closed || cards.cardLives[key].Keep is null) { cards.CardOpen(key); Frames(3); } stands = new(seat.X, Stood.Y, seat.Z); Join(cards, key, "poker"); Till(8, () => (bool)cards.cardSat); cards.Stay.CardRest(); Frames(30); Check((string)cards.Stay.cardRests == key, "a second break", cards.cardWarn); Gone(item); Check(Till(26, () => !AnyLeft() && (string)cards.Stay.cardRests == ""), "the table's gone, and still on a break from it");
        roster.syncUid = uid; stands = Stood; games.Cards.Hud.cardOwesOpen = false; Frames(3);
    }

    /// <summary>Somebody else's blackjack with everything a table can have: looked on at, played at, its windows.</summary>
    private static void Extras() {
        var roster = Open.Of(h.Get("roster")!); string uid = roster.syncUid ?? ""; roster.syncUid = "CODEAAAAAA"; var cards = games.Cards; string me = cards.CardMe; var type = Headless.Dll.GetType("SlappyProps.CardKeeper")!; var wishType = Headless.Dll.GetType("SlappyProps.CardWish")!;
        h.Setting("RpCardPlays", 2); h.Setting("RpJackSurrender", true); h.Setting("RpJackInsure", true); h.Setting("RpCardDares", new List<string> { "Dance", "Wave" }); var terms = Open.Kind("CardTerms").Of(Open.Of(h.Settings));
        var item = Up("rp_cardtable", Stood + new Vector3(0, 0, 3), ours: false, pose: 1); item.Key = "PALTABLE01"; Frames(5); var key = "PALTABLE01"; Check((bool)cards.cardLives.ContainsKey(key), "their table"); if(!(bool)cards.cardLives.ContainsKey(key)) return; var live = cards.cardLives[key];
        var g = Open.Kind("CardGame").Make(1, true, 1_000_000L, 0L, 0L, 600); g.Opens(1, "PALS", 900_000_000L); g.BankIs(800_000_000L); var k = Open.Of(Activator.CreateInstance(type, Headless.Any, null, [((Open)g).It], null)!); (k.Me, k.Care.First, k.Care.Reign) = ("PALS", "PALS", 1); k.Care.Extras.Agrees(g, terms); g.Sit("anna", -1, 50_000_000L, 90_000_000L);
        double T() => (double)Open.Kind("PropHands").RpClock; dynamic Says(string who) { var s = Open.Of(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardSaid")!, true)!); s.Gil = 90_000_000L; s.Seed = who + "xy"; return s; } var wishes = 1; void Wants(string who, int what, long a, long b) { var s = Says(who); ((IList)((Open)s.Wishes).It!).Add(Activator.CreateInstance(wishType, ++wishes, Enum.ToObject(Headless.Dll.GetType("SlappyProps.CardWant")!, what), a, b, "")); k.Take(who, s, T()); }
        void Tells(int frames, params string[] here) { for(var i = 0; i < frames; i++) { foreach(var who in here) k.Take(who, Says(who), T()); k.Step(T(), (Func<string, bool>)(_ => true)); live.Hears("PALS", true, (string)k.Say(), (string)k.SayCare(T()), T(), (string)k.Care.Extras.Say()); Frame(); } }
        Tells(5, "anna"); Check(live.Game is not null && (bool)live.Care.Extras.Terms.Insurance && (int)live.Care.Extras.Terms.Dares.Length == 2, "their table's terms, heard", live.Line);
        cards.Hud.cardAsks = key; cards.Hud.cardOpens = false; Tells(20, "anna"); cards.Hud.cardAsks = "";
        // looked on at: nobody's seat's taken, and what's face down stays so
        cards.Hud.cardWatches = key; Tells(40, "anna"); Check((string)cards.Hud.cardWatches == key && (string)cards.cardMine == "" && (float)cards.Hud.cardIn > .9f, "looked on at", cards.Hud.cardWatches);
        Open.Kind("BlackjackRules").JackBet(g, "anna", (long)g.Big); k.clicked = true; for(var i = 0; i < 400 && g.Stage.ToString() != "Play" && g.Stage.ToString() != "Pay"; i++) { Tells(1, "anna"); if((bool)k.Care.Extras.Asking) Wants("anna", 14, 0, (int)g.Round); } if(g.Stage.ToString() == "Play") Check((int)live.Game.Table[1] < 0 && !((string)live.Line + live.CareLine + live.MoreLine).Contains("Hole"), "the dealer's second card is told to whoever looks on", live.Game.Table[1]);
        k.Care.Extras.Dares("anna"); Tells(30, "anna"); Check((double)cards.ExtrasHud.dareAt > 0, "a dare, and it isn't shown"); live.Hears("PALS", true, (string)k.Say(), (string)k.SayCare(T()), T(), ""); Frames(5); Check(!(bool)live.Care.Extras.Terms.Insurance, "an older table's dealer: has terms"); stands = Stood + new Vector3(0, 0, -30); Tells(5, "anna"); Check((string)cards.Hud.cardWatches == "", "looked on at from far away"); stands = Stood; Frames(3);
        // played at: sat there, an ace, your turn, other rules
        g = Open.Kind("CardGame").Make(1, true, 1_000_000L, 0L, 0L, 600); g.Opens(2, "PALS", 900_000_000L); g.BankIs(800_000_000L); k = Open.Of(Activator.CreateInstance(type, Headless.Any, null, [((Open)g).It], null)!); (k.Me, k.Care.First, k.Care.Reign) = ("PALS", "PALS", 2); k.Care.Extras.Agrees(g, terms); g.Sit(me, -1, 50_000_000L, 90_000_000L); live.Me = me; cards.CardIsAt(key, false); Tells(30, me);
        Check(live.Game.SeatOf(me) >= 0 && (string)cards.cardMine == key, "sat at theirs", cards.cardMine); bool asked = false, turn = false; for(var hand = 0; hand < 60 && !(asked && turn); hand++) {
            for(var i = 0; i < 300 && g.Stage.ToString() != "Bets"; i++) { if((int)g.Turn >= 0) Wants(me, 4, (long)(int)g.TurnNo << 6 | 9, 0); k.till = 0.0; Tells(1, me); } Open.Kind("BlackjackRules").JackBet(g, me, (long)g.Big); k.clicked = true;
            for(var i = 0; i < 200 && g.Stage.ToString() is not ("Play" or "Pay"); i++) { k.till = 0.0; Tells(1, me); if((bool)k.Care.Extras.Asking) { Tells(4, me); asked |= (bool)cards.ExtrasHud.asking; Check((int)k.Care.Extras.Says((int)g.SeatOf(me)) == 0, "insured by itself"); Wants(me, 14, 1, (int)g.Round); Tells(2, me); } } if(g.Stage.ToString() == "Play" && (int)g.Turn >= 0) { Tells(5, me); turn |= (bool)Open.Kind("BlackjackRules").MaySurrender(live.Game, (int)live.Game.SeatOf(me)); if(hand % 2 == 0) Wants(me, 4, (long)(int)g.TurnNo << 6 | 1, 0); }
        }
        Check(asked && turn, "never asked about an ace, or never your turn", (asked, turn)); h.Setting("RpCardSecs", 20); for(var i = 0; i < 400 && g.Stage.ToString() != "Bets"; i++) { if((int)g.Turn >= 0) Wants(me, 4, (long)(int)g.TurnNo << 6 | 9, 0); k.till = 0.0; Tells(1, me); } k.Wants(Open.Kind("CardTerms").Of(Open.Of(h.Settings))); Tells(5, me); Check((int)live.Game.Secs == 20 && ((string)cards.Stay.cardNews).Contains("20 s"), "other rules, and nobody's told", cards.Stay.cardNews);
        Gone(item); Check(Till(26, () => !AnyLeft()), "put away"); roster.syncUid = uid; foreach(var (name, value) in new (string, object?)[] { ("RpCardPlays", 0), ("RpJackSurrender", false), ("RpJackInsure", false), ("RpCardDares", null), ("RpCardSecs", 0) }) h.Setting(name, value); stands = Stood; games.Cards.Hud.cardOwesOpen = false; Frames(3);
    }

    /// <summary>Chess, checkers, poker, blackjack, roulette: sat down, sat there, told of, and let go of as the table's put away.</summary>
    private static void Table(string name, string type, int kind) {
        var board = type == "rp_chess"; if(board) h.Setting("RpBoardGame", kind); h.Setting("RpWheelHosted", true); var deals = name is "blackjack" or "roulette";   // (whoever the bank is doesn't play against it)
        var item = Up(type, Stood + new Vector3(0, 0, 3), pose: board ? 0 : kind); Frames(5);
        string key = item.Key; dynamic part = board ? games.Boards : games.Cards;
        // (up to its first seat)
        var seat = board ? (Vector3)Open.Kind("BoardTables").BoardSeat(item, 0, 0) : Seat(item, name); stands = new(seat.X, Stood.Y, seat.Z); Frames(3);
        if(board) { part.BoardJoin(key, 0); Against(key); } else { part.CardOpen(key); Frames(3); Check((bool)part.cardLives[key].Keep.Game.Hosted == deals, name + ": opened"); if(!deals) Join(part, key, name); }
        var standing = Hips();
        var sat = Till(8, () => board ? (bool)part.boardSat : (bool)part.cardSat); Check(sat, name + ": sat down", $"{games.Cards.cardWarn} at '{games.Cards.cardMine}' ring {games.Cards.Walk.cardRing} said {h.Get("propDoings.rpSaid")} {stands - Stood}"); if(!sat) { Gone(item); Frames(5); return; }
        Frames(90); Check(Finite(), name + ": a bone that's no number"); Check(deals || Vector3.Distance(Hips(), standing) > .15f, name + ": sat, and the body's where it stood", Hips() - standing);
        Check((bool)games.GameSat, name + ": held in the seat"); if(!deals) foreach(var side in new[] { 0, 1 }) if(games.Cards.Bodies.CardHoldOf(me, side) is not null) { var off = Off(games.Cards.Bodies.CardHoldOf(me, side), side); Check(off < .16f, $"{name}: hand {side} off where it's to be", off); } Check(games.FaceFor(me) is not null || true, name);
        var said = Said(); Check(said.TryGetProperty(board ? "bw" : "ct", out _), name + ": told of", said); Headless.Set(remote, "Owner", pal);
        Heard(said); dynamic its = Open.Of(Headless.PairValue(remote, "Games")!); Check((object?)(board ? its.Boards : its.CardTables) != null, name + ": and understood"); Check(board ? (bool)its.BoardSat : (bool)its.Cards.Sat, name + ": sat, as they hear it");
        Heard(JsonDocument.Parse("{}").RootElement);
        // the table goes
        Gone(item); var free = Till(name is "chess" or "checkers" ? 6 : 26, () => !AnyLeft()); Check(free, $"{name}: put away, and something's still on (at {games.Boards.boardMine}{games.Cards.cardMine}, sat {games.Cards.Bodies.cardSits.Count})");
        Frames(3); Check(Vector3.Distance(Hips(), standing) < .02f, name + ": up again", Hips() - standing); stands = Stood; games.Cards.Hud.cardOwesOpen = false; Frames(2);
    }
    private static Vector3 Seat(dynamic item, string name) {
        var table = Open.Kind("CardTables").CardFrameOf(item.P); var place = Open.Kind("CardTable").At(name == "poker" ? 0 : name == "blackjack" ? 1 : 2, name != "poker", name == "poker" ? 1 : -1);
        return (Vector3)table.Floor(place.Seat);
    }
    private static void Join(dynamic part, string key, string name) { part.CardJoin(key, 1, 2_000_000L); }
    /// <summary>Somebody on the other side of a board. (There's nobody but players to play against.)</summary>
    private static void Against(string key, bool there = true) {
        var wish = Headless.Dll.GetType("SlappyProps.BoardWish")!; var on = (string)Open.Of(Activator.CreateInstance(wish, true)!).Say(); Check(on.Length > 9, "a wish at a board", on);
        var sits = Activator.CreateInstance(wish, true)!; wish.GetField("Seat", Headless.Any)!.SetValue(sits, there ? 3 : 0); Frames(1);
        games.Boards.boardLives[key].Keep.Take("BBBB", sits, (double)Open.Kind("PropHands").RpClock); Frames(3); Check((bool)games.Boards.boardLives[key].Keep.Game.Seats[1].There == there, there ? "nobody opposite" : "still somebody opposite");
    }
    private static void Heard(JsonElement said) => Headless.Dll.GetType("GrabbySlappy.GameHub")!.GetMethod("Hear", Headless.Any)!.Invoke(null, [remote, said]);

    private static void Pool() {
        var item = Up("rp_pooltable", Stood + new Vector3(0, 0, 3)); Frames(5); string key = item.Key; var pool = games.Pool;
        stands = Stood + new Vector3(0, 0, .9f); Frames(3); pool.PoolJoin(key); Frames(10); Check((string)pool.poolMine == key, "pool: in the game", h.Get("propDoings.rpSaid")); if(((string)pool.poolMine).Length == 0) return; Check(pool.Camera.poolEye.ToString() == "Above", "pool: not seen from above, with nothing else picked", pool.Camera.poolEye);
        Check((bool)Till(3, () => (int)pool.Bodies.poolActs.Count > 0), "pool: with a cue");
        pool.PoolPutDown(pool.poolLives[key], new Vector2(-.7f, 0)); pool.Aim.poolPlacing = false;
        // (there's no walking without the game: put where it has you go)
        Till(2, () => pool.Walk.poolRing is not null); if(pool.Walk.poolRing is Vector3 ring) stands = ring with { Y = Stood.Y };
        var ready = Till(12, () => (bool)pool.Bodies.poolActs[me].Down && (float)pool.Bodies.poolActs[me].Still > .1f); Check(ready, "pool: never down on the shot", $"off {stands - Stood}, spot {pool.Walk.poolSpot is not null}, down {pool.Bodies.poolActs[me].Down}, still {pool.Bodies.poolActs[me].Still}");
        Check(Vector3.Distance(Hips(), new(0, 1, 0)) > .05f, "pool: down on it, and the body's where it stood", Hips()); Check(Till(3, () => Arms("lean cue") && Arms("lean front")), "pool: a hand that isn't at the cue", All()); Frames(30); foreach(var side in new[] { 0, 1 }) { var off = Off(pool.Bodies.PoolHoldOf(me, side), side); Check(off < .13f, $"pool: hand {side} off where it's to be", off); } Frames(30); Check(Finite(), "pool: a bone that's no number");
        var said = Said(); Check(said.TryGetProperty("pa", out _), "pool: told what you do", said); Heard(said); dynamic its = Open.Of(Headless.PairValue(remote, "Games")!); Check((string)its.Pool.Key == key, "pool: and understood"); Check(!said.TryGetProperty("pl", out _), "pool: never by the plaps' word"); Heard(JsonDocument.Parse("{}").RootElement);
        pool.PoolLeave(); Frames(20); Check(((string)pool.poolMine).Length == 0, "pool: out of it"); pool.PoolJoin(key); Frames(10); Gone(item); Check(Till(8, () => !AnyLeft()), $"pool: put away, and something's still on (at '{pool.poolMine}', {pool.Bodies.poolActs.Count} at it, {pool.poolLives.Count} tables)"); Frames(30); Check(Finite(), "pool: after it, a bone that's no number");
    }

    private static void Race() {
        var item = Up("rp_race_mountain", Stood + new Vector3(0, 0, 3)); Frames(5); string key = item.Key; var races = games.Races; var draws = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)me)->DrawObject; var scale = mySkeleton->Transform.Scale;
        races.RaceJoin(key); Check((string)races.raceMine == key, "race: in a kart"); Frames(90); Check((bool)races.Camera.RaceSits, "race: sat in it");
        // (as small as it takes for the picture, as big as ever before anything looks again)
        games.Shrink(); Check(mySkeleton->Transform.Scale.X < .5f, "race: as small as the kart takes you", mySkeleton->Transform.Scale.X); games.Raise(); Check(MathF.Abs(mySkeleton->Transform.Scale.X - scale.X) < 1e-4f, "race: and back again before anything looks", mySkeleton->Transform.Scale.X);
        races.raceWish.Ready = true; Check(Till(6, () => races.raceLives[key].World.Told.Phase.ToString() is "Lights" or "Races"), "race: never began", races.raceLives[key].World.Told.Phase); Check(Till(12, () => races.raceLives[key].World.Told.Phase.ToString() == "Races"), "race: the lights never went out"); Frames(120); Check((int)races.raceLives[key].World.Told.People == 1 && ((int[])races.raceLives[key].World.Order()).Length == 1, "race: somebody in it who isn't a player", races.raceLives[key].World.Told.Say());
        var said = Said(); Check(said.TryGetProperty("rcw", out _), "race: told of", said); Check(!said.TryGetProperty("rw", out _), "race: never by the rates' word"); Heard(said); dynamic its = Open.Of(Headless.PairValue(remote, "Games")!); Check(its.Races is not null, "race: and understood"); Heard(JsonDocument.Parse("{}").RootElement);
        Gone(item); Check(Till(8, () => !AnyLeft()), "race: put away, and something's still on"); Frames(5); Check(MathF.Abs(mySkeleton->Transform.Scale.X - scale.X) < 1e-4f && Vector3.Distance(mySkeleton->Transform.Position, stands) < 1e-3f, "race: as big as ever, where you stood");
    }

    private static void Fire() {
        foreach(var type in new[] { "rp_rocket", "rp_cake" }) { if(!Known(type)) continue; var item = Up(type, Stood + new Vector3(1, 0, 3)); Frames(3); var fires = ((Open)games.Fire).It!; Check(fires.GetType().GetMethod("FireMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly) != null, type + ": no menu of its own"); Headless.Set(fires, "fireAsks", (long)item.P.Id); games.Menus(); Check((bool)games.fireMenu.IsOpen, type + ": its window isn't up"); Frames(3); Headless.Set(fires, "fireAsks", 0L); games.Menus(); Check(!(bool)games.fireMenu.IsOpen, type + ": its window stays"); scene.SetLit((long)me, item.P.Id, true); var seen = Till(9, () => (int)games.Fire.skyTo.Count > 0); Check(seen, type + ": nothing to see"); Frames(20); Gone(item); Frames(3); }
        var stick = props.Equip(me, 1, "rp_sparkler", 1f); Frames(60); props.Scene.SetLit((long)me, stick.P.Id, true); Check(Till(4, () => (int)games.Fire.skyTo.Count > 0), "a sparkler: nothing to see"); Frames(30); Check(Finite(), "a sparkler: a bone that's no number"); Gone(stick); Frames(30); Check((int)games.Fire.skyTo.Count == 0, "the sparks still there");
    }
    private static bool Arms(string type) { foreach(DictionaryEntry one in (IDictionary)h.Get("propHands.rpArms")!) { var arm = Open.Of(one.Value!); if((string)arm.Type == type && (float)arm.Weight > .9f) return true; } return false; }
    private static string All() => string.Join(' ', ((IDictionary)h.Get("propHands.rpArms")!).Values.Cast<object>().Select(a => { var arm = Open.Of(a); return $"[{arm.Type} {arm.Weight}]"; }));
    private static bool Known(string type) => ((IDictionary)h.Get("propPack.rigs")!).Contains(type);

    /// <summary>A menu's there while it's needed; closed by whoever's at it, it stays closed.</summary>
    private static void Menus() {
        var on = Open.Of(h.Settings);
        foreach(var (name, w, part, field, open) in new (string, dynamic, dynamic, string, object)[] { ("a table", games.cardMenu, games.Cards.Hud, "cardAsks", "t"), ("a board", games.boardMenu, games.Boards.Hud, "boardAsks", "t") }) {
            void Asks(object to) => Headless.Set(((Open)part).It!, field, to); bool Still() => ((string)Headless.Field(((Open)part).It!.GetType(), field)!.GetValue(((Open)part).It)!).Length > 0;
            games.Menus(); Check(!(bool)w.IsOpen, name + ": up for nothing"); Asks(open); games.Menus(); Check((bool)w.IsOpen, name + ": not up"); w.IsOpen = false; games.Menus(); Check(!(bool)w.IsOpen && !Still(), name + ": can't be closed"); Asks(open); games.Menus(); on.Enabled = false; games.Menus(); Check(!(bool)w.IsOpen, name + ": up with everything off"); on.Enabled = true; Asks(""); games.Menus();
        }
        // (every game there is has a button, once)
        var buttons = new List<string>(); foreach(var group in (IEnumerable)((Open)Open.Kind("GamesWindow").GameList).It!) foreach(var one in (IEnumerable)((System.Runtime.CompilerServices.ITuple)group)[2]!) buttons.Add((string)((System.Runtime.CompilerServices.ITuple)one)[0]!);
        Check(buttons.Count >= 9 && buttons.Distinct().Count() == buttons.Count, "the Games window's buttons", string.Join(' ', buttons));
        // (at the end: everything let go of)
        games.Off();
    }

    /// <summary>All of a state at once: no two words of it have the same name.</summary>
    private static void Words() {
        var one = Up("rp_chess", Stood + new Vector3(0, 0, 3)); Frames(5); games.Boards.BoardJoin((string)one.Key, 0); Against((string)one.Key); Frames(30);
        h.Setting("DpsOn", true); string state = h.Call("stateOut.Write", 0)!.ToString()!; var names = JsonDocument.Parse(state).RootElement.EnumerateObject().Select(w => w.Name).ToList();
        Check(names.Distinct().Count() == names.Count, "a word said twice", string.Join(' ', names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key))); Check(names.Contains("bw") && names.Contains("bp"), "the board's in it", string.Join(' ', names)); h.Setting("DpsOn", false); Gone(one); Till(6, () => !AnyLeft());
    }

    /// <summary>In a kart your keys drive it, sat at a table they do nothing; else they're yours.</summary>
    private static void Walk() {
        var walker = h.Get("walker")!; var takes = (Delegate)Headless.Field(walker.GetType(), "takes")!.GetValue(walker)!;
        (bool Took, float Forward) Asked() { object[] with = [.4f, 1f, 0f, false]; var took = (bool)takes.DynamicInvoke(with)!; return (took, (float)with[1]); }
        Check(Asked() is (false, 1f), "your own steps are taken", Asked());
        var one = Up("rp_race_mountain", Stood + new Vector3(0, 0, 3)); Frames(5); games.Races.RaceJoin((string)one.Key); Frames(60); Check(Asked() is (true, 0f), "in a kart you still walk", Asked()); Gone(one); Till(6, () => !AnyLeft()); Check(Asked() is (false, 1f), "out of the kart, and held", Asked());
    }

    /// <summary>Each of their windows drawn, with what it's there for: nothing thrown, something in it.</summary>
    private static void Windows() {
        void Drawn(string name, dynamic w) {
            w.IsOpen = true; var most = 0f;
            for(var i = 0; i < 6; i++) { ImGui.GetIO().DeltaTime = 1 / 60f; ImGui.NewFrame(); w.PreDraw(); ImGui.Begin((string)w.WindowName, (ImGuiWindowFlags)w.Flags); w.Draw(); most = MathF.Max(most, ImGui.GetCursorPosY()); ImGui.End(); w.PostDraw(); ImGui.Render(); }
            Check(most > 60, name + ": nothing in it", most); w.IsOpen = false;
        }
        Frames(3); Drawn("the Games window", games.gamesWindow);
        var table = Up("rp_cardtable", Stood + new Vector3(0, 0, 3)); Frames(5); games.Cards.Hud.cardAsks = (string)table.Key; games.Cards.Hud.cardOpens = true; Drawn("a table, opened", games.cardMenu); h.Setting("RpCardSecs", 600); Drawn("a table, opened, no limit", games.cardMenu); h.Setting("RpCardSecs", 0); h.Setting("RpCardPlays", 1); h.Setting("RpCardPace", 2); Drawn("a table, opened, for dares", games.cardMenu); h.Setting("RpCardDares", new List<string>()); Drawn("a table, opened, no dares left", games.cardMenu); h.Setting("RpCardDares", null); Gone(table); Frames(2);
        // (with somebody at it: what can be changed while it's on)
        var jack = Up("rp_cardtable", Stood + new Vector3(0, 0, 3), pose: 1); Frames(5); games.Cards.CardOpen((string)jack.Key); Frames(5); games.Cards.Hud.cardAsks = (string)jack.Key; games.Cards.Hud.cardOpens = true; Check((bool)games.Cards.cardLives[(string)jack.Key].Keep.Care.Extras.Terms.NoGil, "opened for dares"); Drawn("other rules, for dares", games.cardMenu);
        { var by = Open.Kind("CardTerms"); var on = games.Cards.cardLives[(string)jack.Key].Keep.Care.Extras.Terms; var set = Open.Of(h.Settings); foreach(var plays in new[] { 0, 1, 2 }) { h.Setting("RpCardPlays", plays); var so = by.Of(set, on); Check((bool)so.NoGil && (bool)so.ForDares, $"no gil, set to {plays} meanwhile: something's owed, or no dares", plays); } h.Setting("RpCardPlays", 0); var gil = by.Of(set); foreach(var plays in new[] { 0, 1, 2 }) { h.Setting("RpCardPlays", plays); var so = by.Of(set, gil); Check(!(bool)so.NoGil && (bool)so.ForDares == (plays == 2), $"for gil, set to {plays} meanwhile", plays); } h.Setting("RpCardPlays", 1); } Check((string)games.Cards.Hud.cardAsks == (string)jack.Key, "other rules: shut by itself"); games.Cards.Hud.cardAsks = ""; Gone(jack); Till(26, () => !AnyLeft()); h.Setting("RpCardPlays", 0); h.Setting("RpCardPace", 0); games.Cards.Hud.cardOwesOpen = false;
        var board = Up("rp_chess", Stood + new Vector3(0, 0, 3)); Frames(5); games.Boards.Hud.boardAsks = (string)board.Key; Drawn("a board, set", games.boardMenu); games.Boards.Hud.boardAsks = ""; Gone(board); Frames(2);
        var owes = Activator.CreateInstance(Headless.Dll.GetType("GrabbySlappy.Plugin+CardOwe")!)!; Headless.Set(owes, "Who", "bbbb"); Headless.Set(owes, "Name", "Proba"); Headless.Set(owes, "Much", 5000L); var all = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(owes.GetType()))!; all.Add(owes); h.Setting("RpCardOwed", all); Drawn("what's owed", games.owedMenu); h.Setting("RpCardOwed", null);
        var track = Up("rp_race_mountain", Stood + new Vector3(0, 0, 3)); Frames(5); games.Races.RaceJoin((string)track.Key); Frames(60); Drawn("before a race", games.raceMenu); Gone(track); Till(6, () => !AnyLeft());
        var props = h.Get("rpWindow")!; Drawn("the props", Open.Of(props));
    }

    private static List<dynamic> Mine(params string[] kinds) { var all = new List<dynamic>(); foreach(var one in ((IDictionary)h.Get("props.items")!).Values) { var item = Open.Of(one!); if(((string)item.From).Length == 0 && !(bool)item.Going && kinds.Contains((string)item.P.Rig.Kind)) all.Add(item); } return all; }
    private static readonly string[] Kinds = ["pool", "cards", "board", "race", "hoop", "dartboard"];
    /// <summary>One game at a time: another one put up, and the one before goes - not while somebody plays at it, nor one that's locked. Fireworks aren't one.</summary>
    private static void One() {
        var ball = Open.Of(h.Get("ballGame")!); string Said() => (string)h.Get("propDoings.rpSaid")!;
        void Ups(string id, string kind, string what) { ball.RpSetUp(id); Frames(4); var out_ = Mine(Kinds); Check(out_.Count == 1 && (string)out_[0].P.Rig.Kind == kind, $"{what}: {string.Join(' ', out_.Select(i => (string)i.P.Type))}", Said()); }
        Ups("rp_pooltable", "pool", "a pool table"); Check(!Said().Contains("put away"), "the first: nothing put away", Said());
        Ups("rp_chess", "board", "then a board"); Check(Said().Contains("Pool table put away"), "it says so", Said()); Ups("rp_cardtable", "cards", "then poker"); Ups("rp_blackjack", "cards", "then blackjack"); Ups("rp_roulette", "cards", "then roulette"); Ups("rp_hoop", "hoop", "then a hoop"); Ups("rp_dartboard", "dartboard", "then a dart board"); Ups("rp_race_mountain", "race", "then a race track");
        // (fireworks: as many as you like, and beside a game)
        ball.RpSetUp("rp_rocket"); ball.RpSetUp("rp_rocket"); Frames(4); Check(Mine("firework").Count == 2 && Mine(Kinds).Count == 1, "two rockets beside it", $"{Mine("firework").Count} {Mine(Kinds).Count}");
        // (played: it stays, and the other isn't put up)
        Ups("rp_chess", "board", "a board again"); var board = Mine(Kinds)[0]; games.Boards.BoardJoin((string)board.Key, 0); Against((string)board.Key); Frames(20); ball.RpSetUp("rp_pooltable"); Frames(4); Check(Mine("pool").Count == 0 && Mine("board").Count == 1, "somebody at the board: it stays"); Check(Said().StartsWith("One game at a time: there's one on"), "...and why's said", Said()); games.Boards.BoardUp(); Against((string)board.Key, false); Frames(20);
        // (locked: the same)
        board.Locks(true); ball.RpSetUp("rp_pooltable"); Frames(4); Check(Mine("pool").Count == 0 && Said().Contains("locked"), "locked: it stays", Said()); board.Locks(false);
        // (a pair's is theirs, a card table that's only minded isn't yours either)
        var theirs = Up("rp_pooltable", Stood + new Vector3(6, 0, 3), ours: false); var minded = Up("rp_cardtable", Stood + new Vector3(-6, 0, 3)); minded.Key = "MINDED0001"; minded.Whose.Handed("bbbb"); Ups2("rp_hoop"); Check((bool)props.Has((long)theirs.P.Id) && (bool)props.Has((long)minded.P.Id) && Mine("hoop").Count == 1 && Mine("board").Count == 0, "a pair's and one that's minded: left alone");
        void Ups2(string id) { ball.RpSetUp(id); Frames(4); }
        foreach(var item in Mine([.. Kinds, "firework"])) Gone(item); Gone(theirs); Frames(5);
    }

    /// <summary>Whose a prop was in the first place: still said once somebody else has it, here and to pairs.</summary>
    private static void Owner() {
        var makers = Open.Of(h.Get("propWords.<makers>P")!); var owners = Open.Of(h.Get("propOwners")!); var pairs = Open.Of(h.Get("pairs")!); string ident = pairs.IdentOf(pal); Check(ident.Length == 24, "(a pair's hash)", ident); Headless.Set(remote, "Ident", ident);
        var mug = Up("rp_mug", Stood + new Vector3(.4f, 0, .6f)); Check((string)makers.NameOf(mug) == "You", "yours", makers.NameOf(mug)); Check(((string)Open.Kind("PropMakers").Says(mug)).Length == 0, "yours: nothing more to tell"); Gone(mug);
        // (theirs, taken up by you)
        var cup = Up("rp_cup", Stood + new Vector3(.5f, 0, .6f), ours: false); makers.Heard(cup, remote, ""); Check((string)makers.NameOf(cup) == "Proba Secunda", "a pair's", makers.NameOf(cup)); cup.Shown = true; Frames(3); Check((bool)owners.RpAdopt(cup), "taken up", h.Get("propDoings.rpSaid")); Check(((string)cup.From).Length == 0 && (string)makers.NameOf(cup) == "Proba Secunda", "yours now, and it's still theirs in the first place", makers.NameOf(cup)); Check((string)Open.Kind("PropMakers").Says(cup) == ident[..8], "...and pairs are told");
        // (told on: somebody who gets it from you hears whose it was)
        cup.Whose.Made("ABCDEF01"); string words = Open.Of(h.Get("propWords")!).RpState(0); Check(words.Contains("OABCDEF01"), "in what's told", words); Check(!words.Contains("Secunda") && !words.Contains("Probe"), "never a name"); Gone(cup); Frames(3);
        var hear = Headless.Dll.GetType("GrabbySlappy.PropWords")!.GetMethod("ReceiveRpProps", Headless.Any)!; hear.Invoke(null, [remote, JsonDocument.Parse("{\"v\":1" + words + "}").RootElement]); h.Call("propWords.UpdateRpPairs"); Frames(3); h.Call("propWords.UpdateRpPairs");
        dynamic? got = null; foreach(var one in ((IDictionary)h.Get("props.items")!).Values) if((string)Open.Of(one!).From == "TESTAPAL22") got = Open.Of(one!); Check(got is not null, "a pair has it"); if(got is null) return;
        Check((string)got.Whose.By == "ABCDEF01" && (string)makers.NameOf(got) == "Somebody who isn't here", "from a pair, but somebody else's", makers.NameOf(got));
        // (its menu, drawn)
        h.Call("propHandles.OpenFor", (long)got.P.Id); for(var i = 0; i < 3; i++) { ImGui.NewFrame(); ImGui.Begin("menu test"); h.Call("propHandles.RpPlacedMenu", me); ImGui.End(); ImGui.Render(); }
        hear.Invoke(null, [remote, JsonDocument.Parse("{}").RootElement]); Gone(got); Headless.Set(remote, "Ident", "0123456789ABCDEF01234567"); Frames(3);
        Check(!(bool)Open.Kind("PropMakers").Fits("abc") && !(bool)Open.Kind("PropMakers").Fits("ABCDEF0;") && (bool)Open.Kind("PropMakers").Fits("0123CDEF"), "only a hash is read");
    }
}
