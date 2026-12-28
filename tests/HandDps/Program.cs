using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy.Tests;

// A hand that's busy in a hand DPS and the mouse: the built GrabbySlappy.dll outside the game, holds put in by hand. Nobody has a skeleton here.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static class Program {
    private const int Left = 0, Right = 1;
    private static int failed;
    private static Headless h = null!;
    private static IGameObject me = null!, other = null!;
    private static object stroking = null!;

    private static void Check(string what, bool right, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        LetGo();
        Lock();
        LockInCombat();
        Taken();
        Slapped();
        OfAnActor();
        Over();
        StrokeThenPat();
        Posed();
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }

    /// <summary>You and somebody, your right hand stroking them in a hand DPS, that left hand on something.</summary>
    private static unsafe void Fresh(object? left = null) {
        h = Headless.Start();
        // (no camera)
        var camera = typeof(FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager).GetNestedType("Addresses", Headless.Any)!.GetField("Instance", Headless.Any)!.GetValue(null)!;
        ((InteropGenerator.Runtime.Address)camera).Value = (nint)NativeMemory.AllocZeroed(0x100);
        (me, other) = (Headless.Someone("Testa Probe", 0, default), Headless.Someone("Invented Other", 2, default));
        Headless.Around(me, other);
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        h.Setting("Enabled", true);
        // (a bone update that runs, as far as anyone asks)
        var hook = Headless.Field(h.Get("renderOrder")!.GetType(), "renderHook")!;
        hook.SetValue(h.Get("renderOrder"), RuntimeHelpers.GetUninitializedObject(hook.FieldType));
        stroking = Hold(Right, "Penis");
        Dps(me, Right, stroking);
        Hands(left, stroking);
    }

    private static int Zone(string kind, int nth = 0) => ((IEnumerable)Headless.Field(Headless.Dll.GetType("GrabbySlappy.ZoneDef", true)!, "All")!.GetValue(null)!).Cast<object>()
        .Select((z, i) => (Kind: (Headless.Field(z.GetType(), "Kind") is { } f ? f.GetValue(z) : z.GetType().GetProperty("Kind")!.GetValue(z))!.ToString(), i)).Where(z => z.Kind == kind).ElementAt(nth).i;
    private static object On(string kind = "Butt", int nth = 0) => Headless.New("Target", ("Actor", other.Address), ("Zone", Zone(kind, nth)), ("Size", 1f));
    private static object Hold(int side, string kind = "Butt", int nth = 0) => Headless.New("HandHold", ("Side", side), ("Actor", other.Address), ("Zone", Zone(kind, nth)), ("Weight", 1f));
    private static object Press(int side, object on, object? pair = null, bool hands = false) =>
        Headless.New("Press", ("Target", on), ("Pair", pair), ("Button", side), ("StartTime", 1.0), ("Grabbing", hands), ("Hands", hands));
    private static void Dps(IGameObject on, int side, object hold) => ((IDictionary)h.Get("handDps|holds.handDps")!).Add(ValueTuple.Create(on.Address, side), Pair(other.Address, hold));
    private static object Pair(nint from, object hold) => Activator.CreateInstance(typeof(ValueTuple<,>).MakeGenericType(typeof(nint), hold.GetType()), from, hold)!;
    private static void Hands(object? left, object? right) { var hands = (Array)h.Get(Headless.OwnHands)!; hands.SetValue(left, 0); hands.SetValue(right, 1); }
    private static object? Hand(int side) => ((Array)h.Get(Headless.OwnHands)!).GetValue(side);
    private static bool Going(object hold) => (bool)Headless.Field(hold.GetType(), "Releasing")!.GetValue(hold)!;
    private static bool Stays => Hand(Right) == stroking && !Going(stroking);
    private static int Slaps => (int)Headless.Field(Headless.SettingsType, "StatSlapsGiven")!.GetValue(h.Settings)!;

    private static void LetGo() {
        var grab = (object?)null;
        void Grabbing() { Fresh(); Hands(grab = Hold(Left), stroking); h["grabbing.press"] = Press(Left, On(), hands: true); }
        Grabbing();
        h.Call("grabbing.Release", 5.0);
        Check("a grab let go of: that hand lets go, the stroking one stays", Going(grab!) && Stays);
        Grabbing();
        h.Call("grabbing.EndGrab");
        Check("a grab cut short: the same", Going(grab!) && Stays);
        Grabbing();
        h.Call("handModes.ReleaseHands", false, true);
        Check("locked hands let go of too: the same", Going(grab!) && Stays);
        // (yours on the same shaft)
        Fresh();
        Hands(grab = Hold(Left, "Penis"), stroking);
        var slots = h.Get("holds.handsOwn");
        Check("both on the shaft: the mouse moves its own, whichever button", h.Call("holds.HandOn", slots, other.Address, Zone("Penis"), Left) == grab && h.Call("holds.HandOn", slots, other.Address, Zone("Penis"), Right) == grab);
        Hands(null, stroking);
        Check("...the stroking one alone: none, though there's a hand on it", h.Call("holds.HandOn", slots, other.Address, Zone("Penis"), Right) == null && h.Call("holds.HandOn", slots, other.Address, Zone("Penis")) == stroking);
    }

    private static void Lock() {
        Fresh();
        var grab = Hold(Left);
        Hands(grab, stroking);
        h.Call("handModes.SetLock", true);
        h.Call("handModes.ReleaseHands", false, false);
        Check("the hand lock on: both stay", !Going(grab) && Stays);
        h.Call("handModes.UnlockGrabs");
        Check("...off: the grab lets go, the stroking hand stays", Going(grab) && Stays);
    }

    private static void LockInCombat() {
        Fresh();
        var held = Hold(Left, "Hand");
        Hands(held, stroking);
        h.Setting("HandLockKey", (int)VirtualKey.L);
        Headless.Answer("IKeyState.IsVirtualKeyValid", _ => true);
        bool Frame(bool down, bool combat = false) {
            Headless.Answer("IKeyState.Item", args => down && Convert.ToInt32(args[0]) == (int)VirtualKey.L);
            Headless.Answer("ICondition.Item", args => combat && args[0] is ConditionFlag.InCombat);
            h.Call("handModes.UpdateHandLock");
            return (bool)h.Get("handModes.handLock")!;
        }
        Check("the key locks the hands", Frame(true));
        Frame(false);
        Check("pressed as combat starts: the held hand lets go and the lock stays off", !Frame(true, combat: true) && Going(held) && Stays);
        Frame(false, combat: true);
        Check("another press in combat can't lock the hands", !Frame(true, combat: true));
        Check("still held as combat ends: no new press", !Frame(true));
        Frame(false);
        Check("a fresh press locks them again", Frame(true));
        StandIn.Answers.TryRemove("ICondition.Item", out _);
        StandIn.Answers.TryRemove("IKeyState.Item", out _);
        StandIn.Answers.TryRemove("IKeyState.IsVirtualKeyValid", out _);
    }

    /// <summary>Whether these would be taken by hand, were they in reach.</summary>
    private static bool Planned(object first, object? pair, int? side) =>
        (bool)h.Call("handPlans.TryPlanHands", me, first, pair, side, -1, 1f, false, null, true, null)!;

    private static void Taken() {
        Fresh();
        Check("a press with the stroking hand's button: no hand, and it's said why", !Planned(On(), null, Right) && ((string)h.Get("handPlans.MissWhy")!).Contains("right hand's busy in a hand DPS"), h.Get("handPlans.MissWhy"));
        Check("...with the other: that hand", Planned(On(), null, Left));
        Check("...both cheeks: no hand", !Planned(On(), On(nth: 1), null));
        Check("...and the stroking hand's as it was", Stays && Hand(Left) == null);
        bool Walks(object press) => !(bool)h.Call("DpsHasHandFor|dpsHands.DpsHasHandFor", press)!;
        Check("nobody walks over for the stroking hand, nor for both", !Walks(Press(Right, On())) && !Walks(Press(Left, On(), On(nth: 1))) && Walks(Press(Left, On())));
        // (one of their hands held already: the free hand takes the other, whichever button)
        Hands(Hold(Left, "Hand"), stroking);
        Check("their other hand, which the stroking one would take: no hand, no walk", !Planned(On("Hand", 1), null, Left) && !Walks(Press(Left, On("Hand", 1))));
        Fresh();
        Headless.Set(stroking, "Releasing", true);
        Check("a stroking hand letting go already: free to be taken", Planned(On(), null, Right) && Walks(Press(Right, On())));
        // (an actor's hand in a hand DPS isn't yours)
        Fresh();
        ((IDictionary)h.Get("handDps|holds.handDps")!).Clear();
        Hands(null, null);
        Dps(other, Right, stroking);
        Check("somebody else's hand stroking: yours is free", Planned(On(), null, Right));
    }

    private static void Slapped() {
        Fresh();
        void Click(int side, double now, object? pair = null) { h["grabbing.press"] = Press(side, On(), pair); h.Call("grabbing.Release", now); }
        Click(Right, 1);
        Check("a click with the stroking hand's button: a slap at once, that hand stays", Slaps == 1 && Stays, Slaps);
        Click(Left, 3, On(nth: 1));
        Check("both cheeks: the same", Slaps == 2 && Stays && Hand(Left) == null, Slaps);
        Check("it can't be sent to slap, one the mouse put there can", !(bool)h.Call("slapBack.SlapMay", stroking)! && (bool)h.Call("slapBack.SlapMay", Hold(Left))!);
    }

    /// <summary>An actor of yours whose hands the mouse has: its right hand stroking, begun before the mouse took hold of anything with it.</summary>
    private static void OfAnActor() {
        Fresh();
        var actor = Headless.New("ActorOne", ("Address", other.Address));
        var slots = Headless.Field(actor.GetType(), "Hands")!.GetValue(actor)!;
        var its = Headless.HandItems(actor);
        var kept = Array.CreateInstance(stroking.GetType(), 2);
        kept.SetValue(stroking, Right);
        var all = (IDictionary)h.Get("gposeHands|holds.gposeHands")!;
        all[other.Address] = Headless.Fit(kept, slots.GetType());
        var grab = Hold(Left);
        object[] together = Headless.Kind("Actors") == null ? [actor] : [other.Address, slots];
        h.Call("ActorHandsTogether|holds.ActorHandsTogether", together);
        Check("an actor's stroking hand is among those the mouse has", its.GetValue(Right) == stroking && all[other.Address] == slots);
        its.SetValue(grab, Left);
        h.Call("ActorHandsTogether|holds.ActorHandsTogether", together);
        Check("...and stays there with a grab of its other one", its.GetValue(Left) == grab && its.GetValue(Right) == stroking && all[other.Address] == slots);
        h.Call("ActorHandsDrop", actor);
        Check("its hands no longer the mouse's: the grab lets go, the stroking one stays", Going(grab) && !Going(stroking));
    }

    private static void Over() {
        Fresh();
        ((IDictionary)h.Get("handDps|holds.handDps")!).Clear();
        h.Call("handModes.ReleaseHands", false, false);
        Check("the DPS over: a hand like any other", Going(stroking));
        Fresh();
        h.Call("LetGoOfEverything|letGo.Now", "test");
        Check("everything let go of: the stroking hand too", Going(stroking));
        Fresh();
        h.Call("handModes.SetLock", true);
        h.Call("LetGoOfEverything|letGo.Now", "test");
        Check("...with the hand lock on: too", Going(stroking));
    }

    private static void StrokeThenPat() {
        const int leftDps = 3, rightDps = 4;
        Fresh();
        void Count(int which, double now) {
            h.Going("Dps", "dpsNow", [new object[] { other.Address, me.Address, which, Headless.New("DpsHole") }]);
            h.Call("dpsHands.CountStrokes", me.Address, (nint)0, 0.016f, now);
        }
        var history = (IDictionary)h.Get("dpsHands.handStrokeSeen")!;
        Headless.Set(stroking, "PatMode", 1);
        Count(rightDps, 1);
        Check("the right hand's stroke is remembered", history.Contains((other.Address, me.Address, rightDps)));
        var pat = Hold(Left, "Penis");
        Headless.Set(pat, "PatMode", 2);
        Hands(pat, null);
        Count(leftDps, 1.016);
        Check("the right lets go as the left starts patting: no stroke left", (bool)Headless.HandValue(pat, "Pat")! && history.Count == 0);
    }

    /// <summary>What GPose's list puts there, as it's published for everybody (source/Scene.cs): a mouth and a hand said to be on the butthole, one said
    /// to finger, a shaft.</summary>
    private static void Posed() {
        if(Headless.Dll.GetType("GrabbySlappy.Scene") == null) return;   // (a build from before it)
        Fresh();
        Headless.Answer("IClientState.IsGPosing", _ => true);
        try {
            object?[] One(int which) => [me.Address, other.Address, which];
            h.Put("dpsPose|posedDps.dpsPose", One(2), One(3), One(4), One(0));
            h.Put("dpsPoseKinds|posedDps.dpsPoseKinds", One(2), 2, One(3), 2, One(4), 1);
            object Now() { h.Call("UpdateDps|dpsFrame.UpdateDps"); return Headless.Field(h.Get("scene")!.GetType(), "Dps")!.GetValue(h.Get("scene"))!; }
            object? Asked(object of, string what, params object[] args) => of.GetType().GetMethod(what, Headless.Any, args.Select(a => a.GetType()).ToArray())!.Invoke(of, args);
            var now = Now();
            string Which(string what) => string.Join(' ', Enumerable.Range(0, 6).Where(w => (bool)Asked(now, what, me.Address, other.Address, w)!));
            Check("a DPS posed: all of it there", string.Join(' ', Enumerable.Range(0, 6).Where(w => (bool)Asked(now, "Takes", other.Address, w)!)) == "0 2 3 4");
            Check("...a mouth and a hand on the butthole", Which("Anal") == "2 3", Which("Anal"));
            Check("...a hand that fingers", Which("Finger") == "4", Which("Finger"));
            Check("...the next frame, nothing changed: the same", ReferenceEquals(Now(), now));
            h.Put("dpsPoseKinds|posedDps.dpsPoseKinds");
            now = Now();
            Check("...nothing said of them any more: strokes, and a mouth on what's in front", Which("Anal") == "" && Which("Finger") == "" && (int)now.GetType().GetProperty("Count", Headless.Any)!.GetValue(now)! == 4);
            h.Get("scene")!.GetType().GetMethod("Over", Headless.Any)!.Invoke(h.Get("scene"), null);
            Check("...over", !(bool)Asked(Headless.Field(h.Get("scene")!.GetType(), "Dps")!.GetValue(h.Get("scene"))!, "Takes", other.Address, 0)!);
        } finally { Headless.Answer("IClientState.IsGPosing", _ => false); }
    }
}
