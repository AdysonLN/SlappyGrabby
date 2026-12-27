using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;

namespace GrabbySlappy.Tests;

// What a prop, a leash, a toy or a liquid is drawn with: which files its look has, what Penumbra's given and has taken back, when a weapon
// model's there and when a stand-in takes its place. The built dll outside the game (tests/Contracts/Headless.cs), with a made-up Penumbra.
// said.txt was written by the build before any of it was taken out of Plugin (b1b2c28b), what one poses a prop by (Posed) by the one that made it.
//   dotnet run                    today's Debug build
//   dotnet run -- <dll>           another one
//   dotnet run -- write [<dll>]   said.txt anew: only for a new case, never to make this pass
internal static class Program {
    private static readonly List<string> said = new();
    private static Headless h = null!;
    private static nint me, other;

    private static int Main(string[] args) {
        var write = args is ["write", ..];
        Headless.Load(args.Skip(write ? 1 : 0).FirstOrDefault() ?? Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(write);   // (Dalamud's types are there only from here on)
    }

    private static int Run(bool write) {
        NoPack();
        Pack();
        Penumbras();
        Chosen();
        Posed();
        Ending();
        var file = Path.Combine(Headless.Meta("Here"), "said.txt");
        if(write) File.WriteAllLines(file, said);
        var were = File.ReadAllLines(file);
        var failed = 0;
        if(!FailuresExpire()) { Console.WriteLine("FAIL loose models: how long a failure stops a prop test"); failed++; }
        if(!PlainModels()) { Console.WriteLine("FAIL plain models: toggle, loading, retry or cleanup"); failed++; }
        for(var i = 0; i < Math.Max(were.Length, said.Count); i++) {
            var (was, now) = (were.ElementAtOrDefault(i), said.ElementAtOrDefault(i));
            if(was == now) { Console.WriteLine($"ok   {now?[..Math.Min(now.Length, 150)]}"); continue; }
            Console.WriteLine($"FAIL {now}\n     was {was}");
            failed++;
        }
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---- by name, wherever it is

    private static object? Of(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on);
    /// <summary>Who may have it: what was taken out of the plugin, or the plugin itself.</summary>
    private static IEnumerable<object> Owners() {
        foreach(var part in new[] { "propModels", "propPack", "looseModels", "ownObjects" }) {
            if(Headless.Field(Headless.PluginType, part)?.GetValue(h.Plugin) is not { } its) continue;
            yield return its;
            if(part == "propModels") yield return Of(its, Headless.Field(its.GetType(), "looks") != null ? "looks" : "<looks>P")!;
        }
        yield return h.Plugin;
    }
    private static MethodInfo? Method(Type of, string name, int many) => of.GetMethods(Headless.Any).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == many);
    /// <summary>(More names with a | between: whichever there is.)</summary>
    private static object? Ask(string names, params object?[] args) {
        foreach(var name in names.Split('|')) foreach(var on in Owners())
            if(Method(on.GetType(), name, args.Length) is { } method) {
                try { return method.Invoke(on, args); }
                catch(TargetInvocationException ex) { throw new InvalidOperationException($"{name}: {ex.InnerException}", ex.InnerException); }
            }
        throw new MissingMethodException(names);
    }
    private static (object On, string Name) Where(string names) => names.Split('|').SelectMany(n => Owners().Where(o => Headless.Field(o.GetType(), n) != null).Select(o => (o, n))).First();
    private static object? Kept(string names) { var (on, name) = Where(names); return Of(on, name); }
    private static void Put(string names, object value) { var (on, name) = Where(names); Headless.Set(on, name, value); }
    /// <summary>One without the plugin in it, in whichever class.</summary>
    private static object? Plain(string name, params object?[] args) => Headless.Dll.GetTypes().Where(t => t.FullName!.StartsWith("GrabbySlappy.") && !t.Name.Contains('<')).Select(t => Method(t, name, args.Length)).First(m => m is { IsStatic: true })!.Invoke(null, args);

    /// <summary>What's worked out beside the frame: asked for till it's there.</summary>
    private static T Till<T>(Func<T> ask, Func<T, bool> there) {
        for(var end = Environment.TickCount64 + 60_000; ; Thread.Sleep(5)) {
            var one = ask();
            if(there(one) || Environment.TickCount64 > end) return one;
        }
    }

    private static void Say(string what, object? of) => said.Add(Known($"{what}: {of}"));
    // (folders are others each time)
    private static string Known(string text) => Regex.Replace(text.Replace(h.Folder, "~").Replace(Path.DirectorySeparatorChar, '/'), "looks/[0-9]+_[0-9a-f]+", "looks/#").Replace(Path.GetFileName((string?)Kept("rpFolder|folder")) is { Length: > 0 } pack ? pack : "\0", "#").Replace('\n', ' ');
    private static string Files(object? paths) => paths is IDictionary all ? string.Join(", ", all.Keys.Cast<string>().Order(StringComparer.Ordinal).Select(k => $"{k} = {all[k]}")) : "none";

    // ---- the plugin, and a Penumbra

    private static readonly SortedDictionary<string, Dictionary<string, string>> mods = new(StringComparer.Ordinal);
    private static readonly List<string> asked = new();
    private static int refuses;
    private static bool deaf;

    private static void Start(bool pack = true) {
        mods.Clear();
        asked.Clear();
        (refuses, deaf) = (0, false);
        h = Headless.Start();
        if(!pack) Headless.Answer("IDalamudPluginInterface.AssemblyLocation", _ => new FileInfo(Path.Combine(h.Folder, "nothing", "GrabbySlappy.dll")));
        Headless.Plugins(new() {
            ["CreateTemporaryCollection"] = _ => (0, new Guid(7, 0, 0, new byte[8])),
            ["AddTemporaryMod"] = _ => 0,
            ["AddTemporaryModAll"] = a => { asked.Add($"+{a[0]}"); if(refuses == 0) mods[(string)a[0]!] = (Dictionary<string, string>)a[1]!; return refuses; },
            ["RemoveTemporaryModAll"] = a => { asked.Add($"-{a[0]}"); return mods.Remove((string)a[0]!) ? 0 : 1; },
            ["ResolveDefaultPath"] = a => !deaf && mods.Values.FirstOrDefault(m => m.ContainsKey((string)a[0]!)) is { } has ? has[(string)a[0]!] : a[0],
        });
        var (you, they) = (Headless.Someone("Testa Probe", 0, new(100, 5, 80)), Headless.Someone("Invented One", 2, new(102, 5, 80)));
        (me, other) = (you.Address, they.Address);
        Headless.Around(you, they);
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        Headless.Answer("IClientState.TerritoryType", _ => 129u);
        h["standInLooks.ownModel"] = 4321u;                            // (looked for in the game's own tables else)
    }
    /// <summary>What Penumbra's been told since the last time.</summary>
    private static string Told() {
        var all = string.Join(" ", asked);
        asked.Clear();
        return all.Length == 0 ? "nothing" : all;
    }

    private static bool PackReady() => (bool)Ask("RpReady|Ready")!;

    // ---- the pack

    private static void NoPack() {
        Start(false);
        PackReady();
        Say("no pack beside the plugin", Till(() => (string)Kept("rpProblem|problem")!, p => p.Length > 0));
        Say("...not ready, and not tried again at once", $"{PackReady()} '{Kept("rpProblem|problem")}' {Kept("rpRigs|rigs") != null}");
        Say("...no type's a prop, its files are none", $"{Ask("RpType|Has", "rp_rocks")} {Ask("RpBigType|Big", "rp_rocks")} {Files(Ask("RpPaths|Paths", "rp_rocks/silver"))}");
        Headless.Answer("IDalamudPluginInterface.AssemblyLocation", _ => new FileInfo(Headless.Dll.Location));
    }

    private static void Pack() {
        Start();
        Say("the pack", $"{PackReady()} {Till(PackReady, r => r)} '{Kept("rpProblem|problem")}'");
        Say("...its smoke's pictures", ((byte[])Headless.Dll.GetType("GrabbySlappy.PictureFrames")!.GetField("smokePictures", Headless.Any)!.GetValue(null)!).Length);
        foreach(var type in new[] { "rp_rocks", "rp_cigarette", "rp_flash", "rp_can_cola", "rp_purse_baguette", "rp_smoke", "rp_nothing", "rocks", "chain", "phone", "" })
            Say($"is '{type}' a prop, and one with many bones", $"{Ask("RpType|Has", type)} {Ask("RpBigType|Big", type)}");
        Till(() => (bool)h.Call("standInLooks.Ready")!, r => r);
        foreach(var look in new[] { "rp_rocks/silver", "rp_rocks/silver|5a1020", "rp_rocks/milky", "rp_cigarette/silver", "chain/gold", "gold", "phone/silver" })
            Say($"the files of {look}", Files(Ask("RpPaths|Paths", look)));
        var pictures = (IDictionary)Plain("LoosePictures", Kept("rpFolder|folder"), Kept("rpRigs|rigs"))!;
        Say("every prop's pictures", $"{pictures.Count}, {string.Join(" ", pictures.Keys.Cast<string>().Order(StringComparer.Ordinal).Where((_, i) => i % 60 == 0).Select(k => $"{k}={pictures[k]}"))}");
        Say("a look's files on a weapon", Files(Plain("LooseFiles", Ask("RpPaths|Paths", "rp_cigarette/silver"), (ushort)1951)));
        Say("a material's names here", System.Text.Encoding.ASCII.GetString((byte[])Plain("LooseRenamed", System.Text.Encoding.ASCII.GetBytes("a/v01_m8146b0001_n.tex b/v01_m8146b0001_id.tex c/v02_m8146b0001_m.tex"))!));
    }

    // ---- what Penumbra's given

    private static object Slot(int n) => ((Array)Kept("looseSlots")!).GetValue(n)!;
    private static string Lent(object slot) => $"[{Of(slot, "Weapon")} '{Of(slot, "Look")}' {Of(slot, "File")} {Of(slot, "Material")} lent {Of(slot, "Lent")}{(((string)Of(slot, "Model")!).Length > 0 ? ", waited for" : "")}]";
    private static (bool Is, string? Why) Once(object slot, string look, nint owner, double now) {
        object?[] a = [slot, look, owner, now, null];
        return ((bool)Ask("LooseGiven|Given", a)!, (string?)a[4]);
    }
    /// <summary>Asked for as each tick does, till it's there or something's wrong.</summary>
    private static string Given(object slot, string look, nint owner, double now, Func<bool>? enough = null) {
        var (all, why) = Till(() => Once(slot, look, owner, now), r => r.Is || r.Why != null || enough?.Invoke() == true);
        return $"{all}, {why ?? "nothing wrong"} {Lent(slot)}, told {Told()}";
    }
    private static bool Ready(double now) => (bool)Ask("LooseReady|Ready", now)!;

    private static void Penumbras() {
        Start();
        Till(PackReady, r => r);
        string With(string setting, bool to) { h.Setting(setting, to); var zone = Ask("LooseZone|Zone"); h.Setting(setting, !to); return $"{zone}"; }
        Say("where they can be: on, off, props as stand-ins", $"{Ask("LooseZone|Zone")} {With("Enabled", false)} {With("RpLoose", false)}");
        Say("not known to work: to be tried", Ask("LooseMay|May", 5.0));
        Say("tried: not in this frame, but then", $"{Ready(5)} {Till(() => Ready(6), r => r)}, told {Told()}");
        Say("...what everybody has now", string.Join("; ", mods.Select(m => $"{m.Key}: {Files(m.Value)}")));
        Say("...known, not asked again", $"{Ready(7)} {Ask("LooseMay|May", 7.0)}, told {Told()}");
        Say("a leash's look on a weapon", Given(Slot(0), "gold", me, 10));
        Say("...its files there", Files(mods.GetValueOrDefault("SlappyProps1951")));
        Say("...the same again", Given(Slot(0), "gold", me, 11));
        Say("a prop's on another", Given(Slot(1), "rp_cigarette/silver", me, 12));
        Say("...its files there", Files(mods.GetValueOrDefault("SlappyProps1914")));
        Say("...every prop's pictures", mods.TryGetValue("SlappyProps", out var all) ? all.Count : "none");
        Say("another look on the first", Given(Slot(0), "leather/black|5a1020", me, 13));
        refuses = 3;
        Say("Penumbra doesn't take them", Given(Slot(3), "rp_rocks/silver", me, 15));
        (refuses, deaf) = (0, true);
        Say("...takes them, but nobody gets them yet", Given(Slot(3), "rp_rocks/silver", me, 16, () => asked.Count > 0));
        Say("...nor a while later", Given(Slot(3), "rp_rocks/silver", me, 18.5));
        deaf = false;
        Say("...and then they do", Given(Slot(3), "rp_rocks/silver", me, 19));
        // (each new one is a look less for its holder, one comes back a second. Nothing is written meanwhile: they would be done with, and a weapon given to them)
        var files = Kept("looseFiles|files")!;
        using var written = new ManualResetEventSlim();
        var ahead = h.Get("filesAhead")!;
        var writing = (System.Threading.Tasks.Task)Method(ahead.GetType(), "Surely", 1)!.Invoke(ahead, [(Action)written.Wait])!;
        var many = 0;
        for(; many < 30; many++) {
            var look = $"chain/silver|0000{many:x2}";
            Once(Slot(4), look, other, 20);
            if(!(bool)Method(files.GetType(), "Has", 1)!.Invoke(files, [look])!) break;
        }
        Say("new looks at once for one holder", many);
        written.Set();
        writing.Wait();
        asked.Clear();
        Ask("LooseBack|Back", (ushort)1951);
        Say("a weapon given back", $"told {Told()}, left {string.Join(" ", mods.Keys)}");
        // (the weapons that have it are to get it anew)
        Headless.Set(Slot(5), "Look", "gold");
        Headless.Set(Slot(6), "Look", "leather/gold|5a1020");
        Headless.Set(Slot(7), "Look", "leather/silver");
        h.Call("propModels.SkinTuned", "gold");
        Say("a skin tuned", string.Join(" ", Enumerable.Range(0, 8).Select(n => $"'{Of(Slot(n), "Look")}'")));
        Ask("LooseDoubt|Doubt", 30.0);
        Say("doubted: not tried again for ten seconds", $"{Ask("LooseMay|May", 35.0)} {Ready(35)} {Ask("LooseMay|May", 41.0)} {Till(() => Ready(41), r => r)}, told {Told()}");
        Say("Penumbra hasn't started again", Ask("LooseFilesGone|Gone", 42.0));
        mods.Clear();
        if(Owners().Select(o => (On: o, Is: Method(o.GetType(), "PenumbraStarted", 0))).FirstOrDefault(o => o.Is != null) is { Is: { } started } its) started.Invoke(its.On, null);
        else h["looseAgain"] = true;
        Say("Penumbra has started again: said once, and all of it's given anew", $"{Ask("LooseFilesGone|Gone", 43.0)} {Ask("LooseFilesGone|Gone", 43.0)} {Till(() => Ready(43), r => r)}, told {Told()}");
        Ask("LooseDoubt|Doubt", -99.0);
        deaf = true;
        Say("its default collection is none", $"{Ready(50)} {Ready(51.5)} {Ask("LooseMay|May", 52.0)} {Ready(52)} {Ask("LooseMay|May", 62.0)}, told {Told()}");
        Say("what's wrong with one that isn't loaded", Plain("LooseWrong", Headless.New("LooseModels+LooseModel", ("Look", "gold")), (byte)1));
    }

    // ---- which of the two it is

    private static object Key(nint owner, nint slot) => (owner, slot);

    private static void Chosen() {
        Start();
        IDictionary Loose() => (IDictionary)Kept("loose")!;
        IDictionary Wanted() => (IDictionary)h.Get("standIns.wants")!;
        void Want(nint owner, nint slot, string look) => Ask("WantRpModel|Want", owner, slot, look);
        string Names(object key) { var (owner, slot) = ((nint, nint))key; return $"({(owner == me ? "me" : "other")} {slot})"; }
        string Now() {
            var all = $"weapon models {string.Join(" ", Loose().Keys.Cast<object>().Select(Names))}, stand-ins {string.Join(" ", Wanted().Keys.Cast<object>().Select(Names))}";
            Wanted().Clear();
            return all;
        }
        Want(me, 100, "rp_rocks/silver");
        Want(me, 1, "gold");
        Want(other, 2000, "rp_rocks/silver");
        Say("asked for", Now());
        h.Setting("RpLoose", false);
        Want(me, 101, "rp_rocks/silver");
        Want(other, 2001, "rp_rocks/silver");
        Say("...as stand-ins: never a test prop", Now());
        h.Setting("RpLoose", true);
        h.Setting("LeashVanillaTest", true);
        Want(me, 2, "gold");
        Say("...a plain Leviathan to look at", Now());
        h.Setting("LeashVanillaTest", false);
        nint Body(nint slot) => (nint)Of(Loose()[Key(me, slot)]!, "Body")!;
        void Comes(nint slot, string? now, string wanted) {
            var one = Loose()[Key(me, slot)]!;
            Headless.Set(one, "Look", wanted);
            Headless.Set(one, "Now", now == null ? null : Headless.New("LooseModels+LooseModel", ("Model", (nint)0x1230), ("Look", now)));
        }
        string There(nint slot) => $"{((nint)Ask("LeashActorOf|Of", me, slot)! is var by && by == 0 ? "nothing" : by == Body(slot) ? "its body" : "something else")} {(nint)Ask("RpModelOf|ModelOf", me, slot)!:x} {Ask("RpIsLoose|IsLoose", me, slot)}";
        Say("on its way", $"{There(1)}, {There(100)}");
        Comes(1, "gold", "gold");
        Comes(100, "rp_rocks/silver", "rp_rocks/silver");
        Say("there: a leash has a body, a prop has none", $"{There(1)}, {There(100)}");
        Comes(1, "gold", "silver");
        Comes(100, "rp_rocks/silver", "rp_cigarette/silver");
        Say("another colour wanted: what's there stays; another prop: nothing", $"{There(1)}, {There(100)}");
        Comes(1, null, "gold");
        // (a stand-in there)
        var stand = Headless.Someone("", 240, default);
        Headless.Around(Headless.Someone("Testa Probe", 0, default), stand);
        h.Put("standIns.ours", new object[] { me, (nint)1 }, Headless.New("StandIns+StandIn", ("Index", (ushort)240), ("Address", stand.Address), ("Stage", 2)));
        Say("a stand-in there", $"{(nint)Ask("LeashActorOf|Of", me, (nint)1)! == stand.Address} {(nint)Ask("RpModelOf|ModelOf", me, (nint)1)!:x} {Ask("RpIsLoose|IsLoose", me, (nint)1)}");
        // (how many there's room for)
        string Room(bool works, bool loose, int now, int ours) {
            Put("looseWorks|works", works);
            h.Setting("RpLoose", loose);
            Put("skeletonsNow", now);
            Put("skeletonsOurs", ours);
            return $"{h.Call("propsFrame.Room.For")}";
        }
        Say("room for props", $"{Room(true, true, 200, 30)} {Room(true, true, 1500, 100)} {Room(true, true, 1990, 0)} {Room(false, true, 200, 30)} {Room(true, false, 200, 30)}");
    }

    // ---- what one poses it by

    private static nint Thing() => Headless.Someone("", 0, default).Address;   // (every call of it answers 0)
    /// <summary>A model in the world: shown, or not.</summary>
    private static bool Shown(nint model) => (bool)Plain("ModelShown", model)!;

    private static void Posed() {
        Start();
        var kind = Headless.Dll.GetType("GrabbySlappy.Posable")!;
        object By(nint model, nint standIn) => Activator.CreateInstance(kind, Headless.Any, null, [model, standIn], null)!;
        void Do(object by, string what, params object?[] args) => kind.GetMethod(what, Headless.Any)!.Invoke(by, args);
        var loose = (IDictionary)Kept("loose")!;
        var models = new[] { Thing(), Thing(), Thing() };
        for(var i = 0; i < 3; i++) {
            loose[Key(me, 100 + i)] = Headless.New("LooseModels+Loose", ("Look", "rp_rocks/silver"), ("Now", Headless.New("LooseModels+LooseModel", ("Model", models[i]), ("Look", "rp_rocks/silver"))));
            Do(By(models[i], 0), "Show", true);
        }
        string All() => string.Join(" ", models.Select(m => Shown(m) ? "shown" : "hidden"));
        Do(Ask("By", me, (nint)100)!, "Posed");
        Say("three there", All());
        // (one put somewhere, as a stand-in for it is still on its way out)
        var (stand, its) = (Thing(), Thing());
        Drawn(stand, its);
        Do(By(its, 0), "Show", true);
        Do(By(models[1], stand), "Place", Skeleton(Thing()), new System.Numerics.Vector3(1, 2, 3), 3f);
        Say("...a stand-in on its way out, and the model put there in its place", $"{(Shown(its) ? "shown" : "hidden")} {At(models[1])}");
        Ask("LooseUnposed");
        Say("...at the end of the frame: the one nobody put anywhere", All());
        Plain("LoosePosedNone");
        Ask("LooseUnposed");
        Say("...and a frame none of them is", All());
        Say("nothing there, nothing to pose", $"{kind.GetProperty("There", Headless.Any)!.GetValue(Ask("By", me, (nint)300))}");
    }
    private static unsafe void Drawn(nint actor, nint model) => ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor)->DrawObject = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)model;
    private static unsafe string At(nint model) { var its = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)model)->Object; return $"at {its.Position.X} {its.Position.Y} {its.Position.Z}, {its.Scale.X} times"; }
    private static unsafe object Skeleton(nint skeleton) => Pointer.Box((void*)skeleton, typeof(FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton*));

    // ---- a later prop test, neither look asked for again

    private static bool FailuresExpire() {
        Start();
        var now = 30d;
        Headless.Set(h.Get("looseModels")!, "<clock>P", (Func<double>)(() => now));
        Ask("LooseFails", "gold", 0d, "not loaded");
        Ask("LooseFails", "silver", 1d, "not loaded");
        Ask("UpdateLoose");
        if((int)Ask("get_LooseFailures")! != 1 || !(bool)Ask("LooseFailed", "silver")!) return false;
        now = 31;
        Ask("UpdateLoose");
        return (int)Ask("get_LooseFailures")! == 0;
    }

    // ---- one bone while it stands there

    private static bool PlainModels() {
        Start();
        h.Call("propBench.RpPropTest", "plain");
        if(!(bool)h.Get("plainModels.rpPlainTry")!) return false;
        const string look = "rp_rocks/classic_b12345678";
        var bakes = (IDictionary)h.Get("plainModels.rpBakes")!;
        var models = (IDictionary)h.Get("plainModels.rpBakedModels")!;
        var file = Path.Combine(h.Folder, "plain.mdl");
        File.WriteAllBytes(file, [1]);
        bakes[look] = Headless.New("PlainModels+RpBake", ("Look", look), ("File", file), ("Ready", true), ("UsedAt", -100d));
        // (the game has loaded the right file)
        Headless.Set(h.Get("looseModels.<looks>P")!, "Wrong", (Func<object, byte, string?>)((_, _) => null));
        var at = Thing();
        var next = Headless.New("LooseModels+LooseModel", ("Look", look), ("Model", at));
        var one = Headless.New("LooseModels+Loose", ("Next", next));
        Ask("LooseArrives", one, next, 10d);
        if(!models.Contains(at)) return false;
        Ask("LooseAway", next);
        if(models.Contains(at)) return false;
        bool Rests(string key, double now) {
            var retry = Of(bakes[key]!, "Retry")!;
            return (bool)Method(retry.GetType(), "Rests", 1)!.Invoke(retry, [now])!;
        }
        for(var i = 0; i < 6; i++) {
            var bad = $"rp_rocks/classic_b{i:x8}";
            bakes[bad] = Headless.New("PlainModels+RpBake", ("Look", bad), ("Ready", true));
            Ask("LooseFails", bad, 0d, "not loaded");
            if(!Rests(bad, 0) || Rests(bad, double.MaxValue)) return false;
        }
        if(Rests(look, 0) || ((IDictionary)Kept("looseBad")!).Count != 0) return false;
        h.Call("propBench.RpPropTest", "plain");
        h["plainModels.rpBakeTidied"] = -100d;
        h.Call("propsFrame.Update");
        return !(bool)h.Get("plainModels.rpPlainTry")! && !bakes.Contains(look) && Till(() => !File.Exists(file), gone => gone);
    }

    // ---- unloading

    private static void Ending() {
        Start();
        Till(PackReady, r => r);
        Headless.Answer("IFramework.RunOnFrameworkThread", a => { ((Action)a[0]!)(); return System.Threading.Tasks.Task.CompletedTask; });
        // (its row in the list of what's to be ended)
        void End() {
            if(Method(Headless.PluginType, "DisposeLoose", 0) is { } own) own.Invoke(h.Plugin, null);
            else Ask("End", false, (Action)(() => { }));
        }
        End();
        Say("unloading with nothing given", $"told {Told()}");
        Till(() => Ready(5), r => r);
        Given(Slot(0), "gold", me, 10);
        Given(Slot(1), "rp_cigarette/silver", me, 12);
        Told();
        End();
        Say("unloading: all of it taken back", $"told {Told()}, left {mods.Count}");
        End();
        Say("...once", $"told {Told()}");
    }
}
