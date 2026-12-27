using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy {
    /// <summary>(Stand in for the plugin's: what a click keeps, SlapQueue.cs.)</summary>
    internal readonly record struct Target(nint Actor);
    internal sealed class HandHold;
    internal readonly record struct SurfaceHit;
}

namespace GrabbySlappy.Tests {

// Slaps: first source/SlapQueue.cs by itself, then the clicks around it as the built GrabbySlappy.dll has them, outside the game: nobody has a skeleton here, so no hand reaches and each one's done without.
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
        ByItself();
        NotWanted();
        OnItsWay();
        SpringPulls();
        ActorPulls();
        Slid();
        SpringSlap();
        InTurn();
        Dropped();
        Rolled();
        Arms();
        Chest();
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }

    // ---- by itself

    private static SlapQueue.Click Of(int side, double at, bool both = false) => new(new(0x1000), both ? new(0x1000) : null, side, -1, default, false, 0, at, null, null);

    private static void ByItself() {
        const int left = 1, right = 2;
        var q = new SlapQueue();
        Check("nothing on its way: at once", !q.Waits(Of(Left, 1), 0, 1) && q.Waiting(Left) == null);
        var first = Of(Left, 1);
        Check("the left's still swinging: a left click waits", q.Waits(first, left, 1) && q.Waiting(Left) == first);
        Check("...a right one goes at once", !q.Waits(Of(Right, 1), left, 1));
        Check("...a second left one is dropped, the first kept", q.Waits(Of(Left, 1.1), left, 1.1) && q.Waiting(Left) == first);
        Check("...it stays till the hand has landed", q.Next(Left, left, true, 1.2) == null && q.Next(Left, left | right, true, 1.2) == null && q.Waiting(Left) == first);
        Check("...then goes, once, whatever the right does", q.Next(Left, right, true, 1.3) == first && q.Next(Left, 0, true, 1.3) == null);
        q.Waits(Of(Left, 1), left, 1);
        Check("0.6 s and it still hasn't: dropped", q.Next(Left, left, true, 1.59) == null && q.Waiting(Left) != null && q.Next(Left, 0, true, 1.61) == null && q.Waiting(Left) == null);
        q.Waits(Of(Left, 1), left, 1);
        Check("not meant any more: dropped, at once", q.Next(Left, left, false, 1.1) == null && q.Waiting(Left) == null);
        q.Waits(Of(Left, 1), left, 1);
        q.Waits(Of(Right, 1), right, 1);
        Check("one waiting for each hand", q.Waiting(Left) != null && q.Waiting(Right) != null);
        q.Clear();
        Check("everything let go of: none", q.Waiting(Left) == null && q.Waiting(Right) == null);
        q.Handless(Of(Left, 2), 2);
        Check("without a hand: that side's next one 0.28 s later, the other's at once", q.Waits(Of(Left, 2.1), 0, 2.1) && !q.Waits(Of(Right, 2.1), 0, 2.1) &&
            q.Next(Left, 0, true, 2.27) == null && q.Next(Left, 0, true, 2.29) != null);
        var group = Of(Left, 3, both: true);
        Check("a group slap waits for both hands", q.Waits(group, right, 3) && q.Next(Left, right, true, 3.1) == null && q.Next(Left, left, true, 3.1) == null && q.Next(Left, 0, true, 3.2) == group);
        q.Handless(group, 4);
        Check("...and keeps both", q.Waits(Of(Right, 4.1), 0, 4.1) && q.Waits(Of(Left, 4.1), 0, 4.1));
    }

    // ---- the built one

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
        var hook = Headless.Field(h.Get("renderOrder")!.GetType(), "renderHook")!;
        hook.SetValue(h.Get("renderOrder"), RuntimeHelpers.GetUninitializedObject(hook.FieldType));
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
    private static void Hands(object? left, object? right) { var hands = (Array)h.Get(Headless.OwnHands)!; hands.SetValue(left, 0); hands.SetValue(right, 1); }
    private static bool Going(int side) => (bool)Headless.Field(((Array)h.Get(Headless.OwnHands)!).GetValue(side)!.GetType(), "Releasing")!.GetValue(((Array)h.Get(Headless.OwnHands)!).GetValue(side))!;
    private static int Slaps => (int)Headless.Field(Headless.SettingsType, "StatSlapsGiven")!.GetValue(h.Settings)!;

    /// <summary>A click let go of at that moment.</summary>
    private static void Click(int side, object on, double now) { h["grabbing.press"] = Press(side, on, at: now); h.Call("grabbing.Release", now); }

    /// <summary>A click is only a slap if it still may be one as the button comes up.</summary>
    private static void NotWanted() {
        Fresh();
        Click(Left, On(other), 1);
        Check("a click: a slap", Slaps == 1 && h.Get("grabbing.press") == null, Slaps);
        var denies = Headless.PairValue(pair, "TouchDenies")!;
        var mine = Headless.PluginType.GetMethod("MyIdent", Headless.Any)!.Invoke(null, null);
        denies.GetType().GetMethod("Add")!.Invoke(denies, [mine]);
        Click(Left, On(other), 2);
        Check("their Touch off for you with the button down: none", Slaps == 1 && h.Get("grabbing.press") == null, Slaps);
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
        h["grabbing.press"] = Press(Left, On(other), grabbing: true, hands: true, at: 1);
        h.Call("handModes.ReleaseHands", false, false);
        Check("the left let go of: the right's slap still lands", Going(Left) && !Going(Right));
        h.Call("handModes.ReleaseHands", false, true);
        Check("everything let go of: that too", Going(Right));
        // (a slap lands on what the other hand has hold of, and that hand goes on to something else)
        Fresh();
        var spring = h.Call("springs.Of", h.Call("BodyFor", other.Address), Zone("Butt"))!;
        bool Held() => (bool)Headless.Field(spring.GetType(), "Held")!.GetValue(spring)!;
        spring.GetType().GetMethod("Grab", Headless.Any)!.Invoke(spring, [1f, 1f]);
        var letGo = Headless.Kind("HandHold")!.GetMethod("LetPartGo", Headless.Any)!;
        letGo.Invoke(Hold(Right, slap: true, landed: true), [false]);
        Check("a slap over: the part the other hand holds stays held", Held());
        letGo.Invoke(Hold(Left, slap: false), [false]);
        Check("...let go of by the hand that has it: not any more", !Held());
    }

    private static void SpringPulls() {
        Fresh();
        var zone = Zone("Breasts");
        var spring = h.Call("springs.Of", h.Call("BodyFor", me.Address), zone)!;
        object Hand(string kind) => Headless.New("HandHold", ("Actor", me.Address), ("Zone", zone), (kind, true));
        void Pull() => spring.GetType().GetMethod("Hold", Headless.Any)!.Invoke(spring, [-Vector3.UnitY, Vector3.UnitX, -.03f]);
        object Read(string name) => Headless.Field(spring.GetType(), name)!.GetValue(spring)!;
        bool Held() => (bool)Read("Held") && (Vector3)Read("OffsetTarget") == -Vector3.UnitY;
        bool Free() => !(bool)Read("Held") && (Vector3)Read("OffsetTarget") == default && (Vector3)Read("TurnTarget") == default && (float)Read("BulgeTarget") == 0;

        Hands(Hand("Titjob"), null);
        Pull();
        h.Call("springs.Step");
        Check("a titjob keeps its pull", Held());
        h.Call("LetGoOfEverything|letGo.Now", "test");
        Check("let go of everything: the breast is free at once", Free());
        Hands(Hand("Titjob"), null);
        Pull();
        h.Call("tits.UpdateTitsHands");
        Check("the titjob's own end lets go too", Free());

        Hands(Hand("Fondle"), null);
        Pull();
        h.Setting("PhoneRightHand", false);
        h.Call("FreePhoneHand");
        h.Call("springs.Step");
        Check("the phone takes a hand from Grab Tits: the pull goes", Going(Left) && Free());

        Hands(Hand("Test"), null);
        Pull();
        h.Call("holds.IntoGpose");
        h.Call("springs.Step");
        Check("a test hold kept for after GPose stays pulled", Held());
        h.Call("holds.OutOfGpose");
        h.Call("holds.LeaveTarget", other.Address);
        Hands(null, null);
        h.Call("springs.Step");
        Check("another GPose actor's hand keeps the pull too", Held());
        h.Call("holds.ForgetOther", other.Address);
        h.Call("springs.Step");
        Check("the last hand gone: free", Free());

        Headless.HandItems(pair).SetValue(Hand("Fondle"), Left);
        Pull();
        h.Call("springs.Step");
        Check("a pair's hand still on it: held", Held());
        Headless.Around(me);
        h.Call("springs.Step");
        Check("the pair gone, even before the hand is dropped: free", Free());

        var grab = Press(Left, Headless.New("Target", ("Actor", me.Address), ("Zone", h.Call("PartnerZone", zone))), grabbing: true);
        Headless.Set(grab, "Pair", On(me, "Breasts"));
        h["grabbing.press"] = grab;
        Pull();
        h.Call("springs.Step");
        Check("the other half of a mouse grab stays pulled without a hand", Held());
        h.Call("LetGoOfEverything|letGo.Now", "test");
        Check("let go of everything ends the mouse grab too", Free() && h.Get("grabbing.press") == null);
    }

    /// <summary>What an actor pulls with the mouse, no hand on it: its press is put by while the bones are posed.</summary>
    private static void ActorPulls() {
        Fresh();
        object Spring(string kind) => h.Call("springs.Of", h.Call("BodyFor", other.Address), Zone(kind))!;
        object? Read(object spring, string name) => Headless.Field(spring.GetType(), name)!.GetValue(spring);
        void PutBy(object? grab) { h["grabbing.press"] = grab; h.Call("grabbing.SwapPress"); }

        var breast = Spring("Breasts");
        void Pull() => breast.GetType().GetMethod("Hold", Headless.Any)!.Invoke(breast, [-Vector3.UnitY, Vector3.UnitX, -.03f]);
        bool Held() => (bool)Read(breast, "Held")!;
        PutBy(Press(Left, On(other, "Breasts"), grabbing: true));
        Pull();
        h.Call("springs.Step");
        Check("an actor's mouse pull stays without a hand", Held());
        h.Call("grabbing.SwapPress");
        h.Call("springs.Step");
        Check("...as the mouse works for it, too", Held());
        PutBy(Press(Left, On(me), grabbing: true));
        h["grabbing.press"] = Press(Left, On(other, "Breasts"), grabbing: true);
        h.Call("springs.Step");
        Check("...and yours with an actor's put by", Held());
        h["grabbing.press"] = null;
        PutBy(null);
        h.Call("springs.Step");
        Check("...let go of: free", !Held());

        var tail = Spring("Tail");
        var part = (other.Address, (string)Read(Read(tail, "Zone")!, "Name")!);
        var drags = (IDictionary)h.Get("looseChains.looseDrag")!;
        bool Dragged() {
            var reach = h.Get("looseChains")!.GetType().GetMethod("UpdateReach", Headless.Any)!;
            var takes = reach.GetParameters();
            h.Call("looseChains.UpdateReach", other.Address, tail, Activator.CreateInstance(takes[2].ParameterType, true), Activator.CreateInstance(takes[3].ParameterType),
                Activator.CreateInstance(takes[4].ParameterType), null, 1f, 1f / 60, null);
            return drags.Count > 0;
        }
        void Drag() => h.Call("looseChains.Drag", part, .5f, Vector3.UnitY, false);
        PutBy(Press(Left, On(other, "Tail"), grabbing: true));
        Drag();
        Check("a tail an actor drags with the mouse stays dragged", Dragged());
        h.Call("grabbing.SwapPress");
        Check("...yours as well", Dragged());
        h["grabbing.press"] = null;
        Check("...let go of: not any more", !Dragged());

        PutBy(Press(Left, On(other, "Breasts"), grabbing: true));
        Pull();
        h.Call("grabbing.EndGrab");
        Check("grabs ended: an actor's without a hand too", !Held() && h.Get("grabbing.otherPress") == null);
        PutBy(Press(Left, On(other, "Breasts"), grabbing: true, hands: true));
        h.Call("grabbing.EndGrab");
        Check("...with its hand: that lets go with its button", h.Get("grabbing.otherPress") != null);
    }

    /// <summary>A hand slid along something by its button: whatever ends that, it comes off - unless it's locked.</summary>
    private static void Slid() {
        Fresh();
        var lean = Enum.Parse(Headless.Kind("MouseOwner+Kind")!, "Lean");
        var leans = (IDictionary)h.Get("leans.resting")!;
        h["leans.leanMe"] = me.Address;
        bool? ComesOff(Action ends, bool byHand = true, IGameObject? whose = null) {
            var who = (whose ?? me).Address;
            var hand = Headless.New("LeanHand");
            leans.Clear();
            leans[(who, Left)] = hand;
            var handle = Headless.New("MouseOwner+Handle", ("Kind", lean), ("Who", who), ("Side", Left));
            var taken = (bool)(byHand ? h.Call("mouseOwner.TryTakeByHand", handle, Left) : h.Call("mouseOwner.TryTake", handle, false))!;
            ends();
            if(!taken || (int)h.Call("mouseOwner.Side", lean)! != -1) { h.Call("mouseOwner.Clear"); return null; }   // (not taken, or not over)
            return (bool)Headless.Field(hand.GetType(), "Going")!.GetValue(hand)!;
        }
        void Up() => h.Call("grabbing.MapHandButtons", false, false, false);
        Check("a slid hand comes off as its button comes up", ComesOff(Up) == true);
        Check("...as the mouse is taken from it", ComesOff(() => h.Get("mouseOwner")!.GetType().GetMethod("End", Headless.Any, [lean.GetType()])!.Invoke(h.Get("mouseOwner"), [lean])) == true);
        Check("...as everything of the character's is cleared", ComesOff(() => h.Call("mouseOwner.Clear")) == true);
        Check("...as whose it is goes", ComesOff(() => h.Call("mouseOwner.Gone", me.Address)) == true);
        Check("slid by its handle it stays", ComesOff(() => h.Call("mouseOwner.Buttons", false, false), byHand: false) == false);
        Check("an actor's stays where it was put", ComesOff(() => h.Call("mouseOwner.Clear"), whose: other) == false);
        var goesOn = false;
        ComesOff(() => {
            h.Call("leanFrame.UpdateLeans");
            goesOn = (int)h.Call("mouseOwner.Side", lean)! == Left;
            h.Call("mouseOwner.Clear");
        }, whose: other);
        Check("...and is slid on in the next frame", goesOn);
        h["handModes.handLock"] = true;
        Check("with the hand lock it stays", ComesOff(Up) == false);
    }

    private sealed class EvenSlap : Random {
        public override float NextSingle() => .5f;
        public override int Next(int maxValue) => 0;
    }

    private static void SpringSlap() {
        Fresh();
        var spring = h.Call("springs.Of", h.Call("BodyFor", me.Address), Zone("Breasts"))!;
        void Act(string name, params object[] args) => spring.GetType().GetMethod(name, Headless.Any)!.Invoke(spring, args);
        object Read(string name) => Headless.Field(spring.GetType(), name)!.GetValue(spring)!;
        Act("Hold", .02f * Vector3.UnitX, .1f * Vector3.UnitY, -.03f);
        Act("Step", 1f / 60, 1f);
        Act("LetGo", false);
        Act("Step", 1f / 60, 1f);
        // The swing and twist both add to the turn already under way.
        Headless.Kind("GrabRules")!.GetMethod("Slap", Headless.Any)!.Invoke(null,
            [spring, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, 1f, 1f, new EvenSlap()]);
        Act("Step", 1f / 60, 1f);
        var got = new Vector3(((Vector3)Read("Offset")).X, ((Vector3)Read("Turn")).Y, (float)Read("Bulge"));
        Check("held, let go and slapped: push, turn and squash", Vector3.Distance(got, new(.01913371f, .05103421f, -.01179932f)) < 1e-6f, got);
    }

    private static void Tick(double now) => h.Call("grabbing.SlapsWaitingTick", now);
    private static object? Waiting(int side) { var q = h.Get("grabbing.slaps")!; return q.GetType().GetMethod("Waiting")!.Invoke(q, [side]); }

    private static void InTurn() {
        Fresh();
        Click(Left, On(other), 1);
        Click(Right, On(other), 1.05);
        Check("left and right right after each other: both", Slaps == 2, Slaps);
        Click(Left, On(other), 1.1);
        Click(Left, On(other), 1.15);
        Check("the left again before it could: it waits", Slaps == 2 && Waiting(Left) != null, Slaps);
        Tick(1.2);
        Check("...not yet", Slaps == 2, Slaps);
        Tick(1.3);
        Tick(1.7);
        Check("...then it goes, one of the two", Slaps == 3 && Waiting(Left) == null, Slaps);
        Hands(null, Hold(Right, slap: true));
        Click(Right, On(other), 3);
        Click(Left, On(other), 3);
        Check("the right hand on its way: its click waits, the left's goes", Slaps == 4 && Waiting(Right) != null, Slaps);
        Hands(null, Hold(Right, slap: true, landed: true));
        Tick(3.2);
        Check("...landed: it goes, that hand still on its way home", Slaps == 5, Slaps);
        // (no hand of yours reaches anybody here)
        var brief = Headless.New("SlapQueue+Click", ("Target", On(other)), ("Side", Left), ("Vertex", -1), ("Brief", true));
        h.Call("grabbing.SlapNow", brief, 9.0);
        Check("a short touch no hand can slap: nothing", Slaps == 5, Slaps);
    }

    /// <summary>What a waiting click is dropped for.</summary>
    private static void Dropped() {
        void Case(string what, Action then, bool goes = false) {
            Fresh();
            Click(Left, On(other), 1);
            Click(Left, On(other), 1.05);
            var waited = Slaps == 1 && Waiting(Left) != null;
            then();
            Tick(1.3);
            Check($"waiting, and {what}: {(goes ? "it goes" : "dropped")}", waited && Slaps == (goes ? 2 : 1) && Waiting(Left) == null, $"{waited}, {Slaps}");
        }
        Case("nothing changes", () => { }, goes: true);
        Case("their Touch goes off for you", () => {
            var denies = Headless.PairValue(pair, "TouchDenies")!;
            denies.GetType().GetMethod("Add")!.Invoke(denies, [Headless.PluginType.GetMethod("MyIdent", Headless.Any)!.Invoke(null, null)]);
        });
        Case("they're gone", () => Headless.Around(me));
        Case("combat begins", () => fighting = true);
        Case("GPose, not wanted there", () => { h.Setting("InGpose", false); Headless.Answer("IClientState.IsGPosing", _ => true); });
        Headless.Answer("IClientState.IsGPosing", _ => false);
        Case("the plugin's off", () => h.Setting("Enabled", false));
        Case("everything's let go of", () => h.Call("LetGoOfEverything|letGo.Now", "test"));
        Case("that hand's grabbing", () => h["grabbing.press"] = Press(Left, On(other), grabbing: true));
        Case("the other hand's grabbing", () => h["grabbing.press"] = Press(Right, On(other), grabbing: true), goes: true);
        Case("that hand has taken hold of something", () => Hands(Hold(Left, slap: false), null));
        Case("the other hand has", () => Hands(null, Hold(Right, slap: false)), goes: true);
        Case("the phone's in that hand", () => { h["phoneUp"] = true; h.Setting("PhoneRightHand", false); });
    }

    private static void Clicked(int side) { var c = (bool[])h.Get("grabbing.handClicked")!; (c[Left], c[Right]) = (side == Left, side == Right); }

    private static void Rolled() {
        Fresh();
        bool Is(object press, double now) => (bool)h.Call("grabbing.SlapRolled", press, now)!;
        Clicked(Right);
        Check("the other button within half a second of this press: a slap of its own", Is(Press(Left, On(other), at: 1), 1.1) && Is(Press(Left, On(other), grabbing: true, hands: true, at: 1), 1.49));
        Check("...later: this one's elbow, as ever", !Is(Press(Left, On(other), grabbing: true, hands: true, at: 1), 1.51));
        Check("...its own button: no", !Is(Press(Right, On(other), at: 1), 1.1));
        Clicked(-1);
        Check("...none: no", !Is(Press(Left, On(other), at: 1), 1.1));
        var grab = Press(Left, On(other), grabbing: true, hands: true, at: 1);
        h["grabbing.press"] = grab;
        h.Call("grabbing.SlapOther", grab, On(other), -1, Activator.CreateInstance(Headless.Dll.GetType("GrabbySlappy.SurfaceHit", true)!), 1.2);
        Check("the other hand slaps, this one's grab goes on", Slaps == 1 && h.Get("grabbing.press") == grab, Slaps);
        Click(Left, On(other), 1.25);
        Check("...with that hand's own wait, not this one's", Slaps == 2, Slaps);
    }

    // ---- how far the body turns with a slap (SlapSwing.cs), at 60 frames a second

    /// <summary>One hand's slap, the other hand there from <paramref name="from"/> to <paramref name="to"/> (s): the body's turn each frame (degrees), the
    /// last one the hit's. <paramref name="dropped"/>: as it was, the turn there only while the other hand isn't.</summary>
    private static float[] Turns(double from, double to, bool dropped = false) {
        var of = Headless.Dll.GetType("GrabbySlappy.SlapSwing", true)!;
        var kind = Headless.Field(of, "SlapNormal")!.GetValue(null)!;
        var takes = (float)kind.GetType().GetProperty("Takes")!.GetValue(kind)!;
        var swing = Activator.CreateInstance(of, Headless.Any, null, [kind, null], null)!;
        var step = of.GetMethod("Step", Headless.Any)!;
        var before = of.GetMethod("Before", Headless.Any)!;
        var turn = of.GetMethod("Turn", Headless.Any)!;
        var all = new System.Collections.Generic.List<float> { 0 };
        const float dt = 1 / 60f;
        for(var t = dt; ; t += dt) {
            var (weight, hit) = ((float, bool))step.Invoke(swing, [dt, false])!;
            if(hit != (t >= takes)) throw new InvalidOperationException($"Unexpected slap timing at {t} s");
            var (_, _, _, _, body) = ((float, float, float, float, float))before.Invoke(swing, null)!;
            var by = hit ? 0 : body * weight;
            var alone = t < from || t >= to;
            all.Add((dropped ? alone ? by : 0 : (float)turn.Invoke(swing, [by, alone])!) * 180 / MathF.PI);
            if(hit) return all.ToArray();
        }
    }

    private static void Chest() {
        static float Step(float[] turns) => turns.Zip(turns.Skip(1), (a, b) => MathF.Abs(b - a)).Max();
        var one = Turns(9, 9);
        var (most, step) = (one.Max(), Step(one));
        Check("one hand's slap: the chest 4 to 6 degrees round, back by the hit", most is > 4 and < 6 && one[^1] == 0 && one.SequenceEqual(Turns(9, 9, dropped: true)), most);
        Check("...no more than 1 degree a frame", step < 1, step);
        foreach(var at in new[] { .10, .17, .25, .33 }) {
            var two = Turns(at, 9);
            var had = one[(int)Math.Ceiling(at * 60 - .001) - 1];
            Check($"the other hand sets off {at:0.00} s after: no step larger than one hand's own", Step(two) <= step + 1e-3f, Step(two));
            Check("...no further round than it was, back by the hit", two.Skip((int)(at * 60) + 1).Max() <= had + 1e-3f && two[^1] == 0, had);
        }
        Check("(dropped at once, as it was: over 3 degrees in a frame)", Step(Turns(.17, 9, dropped: true)) > 3 && Step(Turns(.25, 9, dropped: true)) > 3);
        Check("both at once: it stays", Turns(0, 9).All(t => t == 0));
        Check("the other hand there before, gone halfway: no turn from nowhere", Turns(0, .2).All(t => t == 0) && Step(Turns(0, .2, dropped: true)) > 3);
    }

    /// <summary>Both ways of picking go by this.</summary>
    private static void Arms() {
        Fresh();
        int Gone(int pick) => (int)h.Call("grabbing.ArmsNotThere", pick)!;
        Check("nothing in hand: both arms there", Gone(-1) == 0 && Gone(Left) == 0);
        Hands(Hold(Left, slap: false), null);
        Check("a hand holding: not there to its own button only", Gone(Left) == 1 && Gone(Right) == 0 && Gone(-1) == 0);
        Hands(null, Hold(Right, slap: true));
        Check("one that's slapping: there to neither", Gone(Left) == 2 && Gone(Right) == 2 && Gone(-1) == 2);
        Hands(Hold(Left, slap: false), null);
        var now = ((System.Diagnostics.Stopwatch)h.Get("clock")!).Elapsed.TotalSeconds;
        h["grabbing.press"] = Press(Left, On(other), grabbing: true, hands: true, at: now);
        Clicked(Right);
        Check("a grab only just begun, the other button: that arm isn't either", Gone(Right) == 1);
        h["grabbing.press"] = Press(Left, On(other), grabbing: true, hands: true, at: now - 5);
        Check("...held for longer: the other hand can take it", Gone(Right) == 0);
    }
}
}
