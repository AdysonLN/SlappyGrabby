using System;
using System.Collections;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>What each clean-up takes, and what it leaves: all of it, off yourself, off an actor of yours, off a pair who cleaned themselves.</summary>
internal static unsafe class CleanCases {
    private static Headless h = null!;
    private static nint me, pal, actor;
    private static object pals = null!;
    private static int area;

    private static void Run() {
        var (you, a, b) = (Headless.Someone("Testa Probe", 0, default), Headless.Someone("Proba Secunda", 2, default), Headless.Someone("Invented Actor", 4, default));
        (me, pal, actor) = (you.Address, a.Address, b.Address);
        var id = 0x10000001u;
        foreach(var one in new[] { me, pal, actor }) { GroupCases.Drawn(one, new(id - 0x10000001u, 0, 0)); ((GameObjectStruct*)one)->EntityId = id++; }
        Headless.Around(you, a, b);
        area = 130;
        Headless.Answer("IClientState.TerritoryType", _ => Convert.ChangeType(area, typeof(IClientState).GetProperty("TerritoryType")!.PropertyType));
        try {
            h = Headless.Start();
            var place = (nint*)NativeMemory.AllocZeroed(16);
            *place = (nint)NativeMemory.AllocZeroed(0x1000);
            Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
            var camera = (Camera*)NativeMemory.AllocZeroed((nuint)sizeof(Camera));
            CameraManager.Instance()->Cameras[0] = camera;
            h["Enabled"] = true;
            pals = Headless.New("RemotePlayer", ("Uid", "TESTAPAL22"), ("Owner", pal));
            h.Put("remotes", "TESTAPAL22", pals);
            Frame();

            // kept | eyes shut | your holes' use | the shots' pieces: whose, stage/point | strands | shots due, puddles, pools of a flood, and what's going on
            const string all = "me,pal,actor,floor | me,pal,actor | 5,6 | me4/7,pal5/7,actor4/7,me6/7,-1/7,-3/7 | me,pal,actor,- | 1 1 1 flood drips string rope";
            const string none = " |  | 0,0 | -0/-1,-0/-1,-0/-1,-0/-1,-0/-1,-0/-1 |  | 0 0 0 - - - -";
            Full();
            Frame();
            Check("nothing asked: all of it stays", Said() == all, Said());
            Is("all of it", () => Clean("AskCleanAll"), none);
            Is("...another area: the same", () => area = 131, none);
            Is("...cum turned off: the same", () => h["CumOn"] = false, none);
            h["CumOn"] = true;
            Frame();
            Is("...the plugin turned off: the same", () => h["Enabled"] = false, none);
            h["Enabled"] = true;
            Frame();
            Is("yourself: what's on you and your holes, nothing else", () => Clean("AskCleanSelf"),
                "pal,actor,floor | pal,actor | 0,0 | -0/-1,pal5/7,actor4/7,-0/-1,-1/7,-3/7 | pal,actor,- | 1 1 1 flood drips string rope");
            Is("an actor of yours: what's on it", () => CleanActor(actor),
                "me,pal,floor | me,pal | 5,6 | me4/7,pal5/7,-0/-1,me6/7,-1/7,-3/7 | me,pal,- | 1 1 1 flood drips string rope");
            Is("...you, asked for as an actor: your holes as they were", () => CleanActor(me),
                "pal,actor,floor | pal,actor | 5,6 | -0/-1,pal5/7,actor4/7,-0/-1,-1/7,-3/7 | pal,actor,- | 1 1 1 flood drips string rope");
            Is("a pair who cleaned themselves: what's on them, but no strand", CleanPal,
                "me,actor,floor | me,actor | 5,6 | me4/7,-0/-1,actor4/7,me6/7,-1/7,-3/7 | me,pal,actor,- | 1 1 1 flood drips string rope");
            Is("...one who's gone: nothing", () => { Headless.Set(pals, "Owner", (nint)0); CleanPal(); }, all);
            Headless.Set(pals, "Owner", pal);
            Is("...an actor that's gone: nothing", () => CleanActor(0x7777), all);
        } finally { StandIn.Answers.TryRemove("IClientState.TerritoryType", out _); }
    }

    private static void Is(string what, Action asked, string left) {
        Full();
        asked();
        Frame();
        Check($"cleaned, {what}", Said() == left, Said());
    }

    private static void Frame() => h.Call("keptFluid.ApplyKeptCum");
    private static void Clean(string how) => h.Call("keptFluid." + how);
    private static void CleanActor(nint who) => h.Call("keptFluid.AskClean", who);
    private static void CleanPal() => h.Call("keptFluid.PairCleaned", pals);

    /// <summary>Some of everything there is, on everybody.</summary>
    private static void Full() {
        foreach(var which in new[] { "keptFluid.store.groups", "keptFluid.store.order", "cumEyes.eyeCovers" }) h.Put(which);
        foreach(var who in new[] { me, pal, actor }) {
            Keep($"b{((GameObjectStruct*)who)->EntityId}", ((GameObjectStruct*)who)->EntityId);
            ((IDictionary)h.Get("cumEyes.eyeCovers")!)[who] = Headless.New("CumEyes+EyeCover");
        }
        Keep("f0,0", 0);
        var used = (Array)h.Get("pullOutRope.holeUsed")!;
        for(var i = 0; i < 2; i++) used.SetValue(Convert.ChangeType(5 + i, used.GetType().GetElementType()!), i);
        var pieces = (Array)h.Get("shots.shotPieces")!;
        var on = new (nint On, int Stage)[] { (me, 4), (pal, 5), (actor, 4), (me, 6), (0, 1), (0, 3) };
        for(var i = 0; i < on.Length; i++) {
            var p = pieces.GetValue(i)!;
            foreach(var (field, value) in new (string, object)[] { ("OnActor", on[i].On), ("Stage", on[i].Stage), ("OnVertex", 7) }) Headless.Set(p, field, value);
        }
        for(var i = 0; i < 4; i++) {
            var s = ((Array)h.Get("shots.cumStrands")!).GetValue(i)!;
            Headless.Set(s, "On", true);
            Headless.Set(End(s), "State", i < 3 ? 2 : 1);
            Headless.Set(End(s), "Actor", i switch { 0 => me, 1 => pal, 2 => actor, _ => (nint)0 });
        }
        h.Put("shots.shotsDue", new object[] { new object[] { 1.0, 1f, 1f, 1f, 1f, (nint)0, Vector3.One } });
        h.Put("puddles.dripPools", 0, Headless.New("DripPool", ("Blob", Headless.New("KeptBlob"))));
        h.Put("flood.floodPools", Headless.New("Flood+FloodPool"));
        h.Put("strings.runs", (nint)0, Headless.New("Strings+Run", ("Spot", 1)));
        h.Call("drips.DripTestStart", 1);
        (h["flood.floodHole"], h["pullOutRope.pullHole"]) = (1, 1);
    }

    private static void Keep(string key, uint owner) {
        h.Call("keptFluid.Keep", key, owner, Vector3.Zero, Headless.New("KeptBlob"));
    }

    private static object End(object strand) => ((Array)Headless.Field(strand.GetType(), "P")!.GetValue(strand)!).GetValue(4)!;
    private static T Of<T>(object one, string what) => (T)Headless.Field(one.GetType(), what)!.GetValue(one)!;
    private static string Name(nint who) => who == me ? "me" : who == pal ? "pal" : who == actor ? "actor" : "-";
    private static string Name(uint owner) => owner == 0 ? "floor" : Name(new[] { me, pal, actor }.First(w => ((GameObjectStruct*)w)->EntityId == owner));

    private static string Said() {
        int Many(string what) => ((ICollection)h.Get(what)!).Count;
        string Going(string what, bool on) => on ? what : "-";
        var groups = ((IDictionary)h.Get("keptFluid.store.groups")!).Values.Cast<object>().Select(g => (uint)g.GetType().GetProperty("Owner", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(g)!).OrderBy(o => o == 0 ? uint.MaxValue : o).ToArray();
        var ordered = Many("keptFluid.store.order") == groups.Length ? "" : $" ({Many("keptFluid.store.order")} in order)";
        var eyes = new[] { me, pal, actor }.Where(w => ((IDictionary)h.Get("cumEyes.eyeCovers")!)[w] is { } c && Of<double>(c, "Until") != 0).Select(Name);
        var pieces = ((Array)h.Get("shots.shotPieces")!).Cast<object>().Take(6).Select(p => $"{Name(Of<nint>(p, "OnActor"))}{Of<int>(p, "Stage")}/{Of<int>(p, "OnVertex")}");
        var strands = ((Array)h.Get("shots.cumStrands")!).Cast<object>().Take(4).Where(s => Of<bool>(s, "On")).Select(s => Name(Of<nint>(End(s), "Actor")));
        return $"{string.Join(",", groups.Select(Name))}{ordered} | {string.Join(",", eyes)} | {string.Join(",", ((Array)h.Get("pullOutRope.holeUsed")!).Cast<object>())} | {string.Join(",", pieces)} | {string.Join(",", strands)}"
            + $" | {Many("shots.shotsDue")} {Many("puddles.dripPools")} {Many("flood.floodPools")} {Going("flood", (int)h.Get("flood.floodHole")! >= 0)} {Going("drips", Many("drips.runs") > 0)}"
            + $" {Going("string", Many("strings.runs") > 0)} {Going("rope", (int)h.Get("pullOutRope.pullHole")! >= 0)}";
    }
}
