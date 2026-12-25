using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy.Tests;

// Slaps as the built GrabbySlappy.dll has them, outside the game: nobody has a skeleton here, so no hand reaches and each one's done without.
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
        NotWanted();
        OnItsWay();
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }

    private const int Left = 0, Right = 1;
    private static Headless h = null!;
    private static IGameObject me = null!, other = null!;
    private static object pair = null!;
    private static bool fighting;

    /// <summary>You and somebody to slap, everything on.</summary>
    private static unsafe void Fresh() {
        h = Headless.Start();
        // (no camera)
        var camera = typeof(FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager).GetNestedType("Addresses", Headless.Any)!.GetField("Instance", Headless.Any)!.GetValue(null)!;
        ((InteropGenerator.Runtime.Address)camera).Value = (nint)NativeMemory.AllocZeroed(0x100);
        (me, other) = (Headless.Someone("Testa Probe", 0, default), Headless.Someone("Invented Other", 2, default));
        Headless.Around(me, other);
        fighting = false;
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        Headless.Answer("ICondition.Item", args => fighting && (ConditionFlag)args[0]! == ConditionFlag.InCombat);
        h.Setting("Enabled", true);
        // (a bone update that runs, as far as anyone asks)
        var hook = Headless.Field(Headless.PluginType, "renderHook")!;
        var of = hook.FieldType.GetGenericArguments();
        var real = hook.FieldType.Assembly.GetTypes().First(t => t is { IsAbstract: false, IsGenericTypeDefinition: true, BaseType: { IsGenericType: true } b } && b.GetGenericTypeDefinition() == hook.FieldType.GetGenericTypeDefinition());
        hook.SetValue(h.Plugin, RuntimeHelpers.GetUninitializedObject(real.MakeGenericType(of)));
        pair = Headless.New("RemotePlayer", ("Uid", "PAIR1"), ("Owner", other.Address));
        ((IDictionary)h.Get("remotes")!).Add("PAIR1", pair);
    }

    private static int Zone(string kind) => Array.FindIndex(((IEnumerable)Headless.Field(Headless.Dll.GetType("GrabbySlappy.ZoneDef", true)!, "All")!.GetValue(null)!).Cast<object>().ToArray(),
        z => (Headless.Field(z.GetType(), "Kind") is { } f ? f.GetValue(z) : z.GetType().GetProperty("Kind")!.GetValue(z))!.ToString() == kind);
    private static object On(IGameObject who, string kind = "Butt") => Headless.New("Target", ("Actor", who.Address), ("Zone", Zone(kind)), ("Size", 1f));
    private static object Press(int side, object on, bool grabbing = false, bool hands = false, double at = 0) =>
        Headless.New("Press", ("Target", on), ("Button", side), ("StartTime", at), ("Grabbing", grabbing), ("Hands", hands));
    private static object Hold(int side, bool slap, bool landed = false, float weight = .2f) =>
        Headless.New("HandHold", ("Side", side), ("Actor", other.Address), ("Zone", Zone("Butt")), ("Slap", slap), ("SlapHit", landed), ("Weight", weight));
    private static void Hands(object? left, object? right) { var hands = (Array)h.Get("handsOwn")!; hands.SetValue(left, 0); hands.SetValue(right, 1); }
    private static bool Going(int side) => (bool)Headless.Field(((Array)h.Get("handsOwn")!).GetValue(side)!.GetType(), "Releasing")!.GetValue(((Array)h.Get("handsOwn")!).GetValue(side))!;
    private static int Slaps => (int)Headless.Field(Headless.SettingsType, "StatSlapsGiven")!.GetValue(h.Settings)!;

    /// <summary>A click let go of at that moment.</summary>
    private static void Click(int side, object on, double now) { h["press"] = Press(side, on, at: now); h.Call("Release", now); }

    /// <summary>A click is only a slap if it still may be one as the button comes up.</summary>
    private static void NotWanted() {
        Fresh();
        Click(Left, On(other), 1);
        Check("a click: a slap", Slaps == 1 && h.Get("press") == null, Slaps);
        var denies = pair.GetType().GetField("TouchDenies", Headless.Any)!.GetValue(pair)!;
        var mine = Headless.PluginType.GetMethod("MyIdent", Headless.Any)!.Invoke(null, null);
        denies.GetType().GetMethod("Add")!.Invoke(denies, [mine]);
        Click(Left, On(other), 2);
        Check("their Touch off for you with the button down: none", Slaps == 1 && h.Get("press") == null, Slaps);
        denies.GetType().GetMethod("Clear")!.Invoke(denies, null);
        Headless.Set(pair, "HairOff", true);
        Click(Left, On(other, "Hair"), 3);
        Check("their hair not to be touched: none", Slaps == 1, Slaps);
        fighting = true;
        Click(Left, On(other), 4);
        Check("combat begins with the button down: none", Slaps == 1, Slaps);
        fighting = false;
        Headless.Around(me);
        Click(Left, On(other), 5);
        Check("they're gone: none", Slaps == 1, Slaps);
        Headless.Around(me, other);
        Click(Left, On(other), 6);
        Check("back, and none of that: a slap", Slaps == 2, Slaps);
    }

    /// <summary>One hand let go of: what the other's doing goes on.</summary>
    private static void OnItsWay() {
        Fresh();
        Hands(Hold(Left, slap: false), Hold(Right, slap: true));
        h["press"] = Press(Left, On(other), grabbing: true, hands: true, at: 1);
        h.Call("ReleaseHands", false, false);
        Check("the left let go of: the right's slap still lands", Going(Left) && !Going(Right));
        h.Call("ReleaseHands", false, true);
        Check("everything let go of: that too", Going(Right));
    }
}