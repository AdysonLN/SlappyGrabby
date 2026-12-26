using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Hooking;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy.Tests;

// Others' real characters held in place on your screen (source/HeldPlayers.cs): what the game says of them is kept aside, what we say goes
// through, and let go of they're where the server has them. The game's set position and set rotation are two lines here.
internal static unsafe class HeldInPlace {
    private const nint SetAt = 0x1100, SetTurn = 0x1200;
    private static readonly HashSet<nint> there = new(), led = new();
    private static readonly Dictionary<nint, Vector3> says = new();
    private static readonly List<string> told = new();
    private static double now;

    private static void At(GameObjectStruct* obj, float x, float y, float z) => obj->Position = new Vector3(x, y, z);
    private static void Turned(GameObjectStruct* obj, float value) => obj->Rotation = value;

    private static Hook<HeldPlayers.SetPositionDelegate>? Position => Plugin.Interop.On<HeldPlayers.SetPositionDelegate>(SetAt).LastOrDefault();
    private static Hook<HeldPlayers.SetRotationDelegate>? Rotation => Plugin.Interop.On<HeldPlayers.SetRotationDelegate>(SetTurn).LastOrDefault();
    private static bool BothOn => Position is { On: true } && Rotation is { On: true };
    private static bool BothOff => Position is not { On: true } && Rotation is not { On: true };

    /// <summary>The game places and turns somebody, as the server says: through ours, while they're on.</summary>
    private static void Server(nint who, Vector3 to, float turn) {
        var obj = (GameObjectStruct*)who;
        if(Position is { On: true } p) p.Detour(obj, to.X, to.Y, to.Z); else At(obj, to.X, to.Y, to.Z);
        if(Rotation is { On: true } r) r.Detour(obj, turn); else Turned(obj, turn);
    }

    private static nint Somebody(Vector3 at, float turn) {
        var who = (nint)NativeMemory.AllocZeroed((nuint)sizeof(GameObjectStruct));   // (never freed: a handful)
        At((GameObjectStruct*)who, at.X, at.Y, at.Z);
        Turned((GameObjectStruct*)who, turn);
        there.Add(who);
        led.Add(who);
        return who;
    }

    private static bool Is(nint who, Vector3 at, float turn) => (Vector3)((GameObjectStruct*)who)->Position == at && ((GameObjectStruct*)who)->Rotation == turn;
    private static string Saw(nint who) => $"{(Vector3)((GameObjectStruct*)who)->Position}, turned {((GameObjectStruct*)who)->Rotation}";

    internal static void Run(Action<string, bool, object?> check) {
        void Check(string what, bool ok, object? saw = null) => check(what, ok, saw);
        Game.More[SetAt] = new HeldPlayers.SetPositionDelegate(At);
        Game.More[SetTurn] = new HeldPlayers.SetRotationDelegate(Turned);
        GameObjectStruct.Addresses.SetPosition.Value = SetAt;
        GameObjectStruct.Addresses.SetRotation.Value = SetTurn;
        // (there are only those in this set: everybody at a place of their own)
        Presence.Use(_ => 0, 0, _ => 0, 0, who => there.Contains(who), told.Add);
        Presence.Begin("the test");
        var held = new HeldPlayers(() => now, who => says.TryGetValue(who, out var at) ? at : null, led.Contains, told.Add);
        Vector3 start = new(1, 2, 3), server = new(4, 5, 6), ours = new(7, 8, 9), said = new(10, 11, 12);

        nint who = Somebody(start, .5f), other = Somebody(start, .5f);
        Check("nobody held: no hooks", BothOff && Plugin.Interop.On<HeldPlayers.SetPositionDelegate>(SetAt).Any() == false);
        Plugin.Interop.Fails = "no room";
        Check("they can't be hooked: not held", !held.HoldReal(who) && !held.Holds(who));
        Plugin.Interop.Fails = null;
        Plugin.Log.Errors.Clear();
        now = 5;
        Plugin.Interop.Then = hook => { if(hook is Hook<HeldPlayers.SetRotationDelegate> turn) turn.EnableFails = true; };
        Check("only one of the two can be: neither is left on, not held", !held.HoldReal(who) && !held.Holds(who) && BothOff && Position != null);
        Plugin.Interop.Then = null;
        Plugin.Log.Errors.Clear();
        now = 100;

        Check("held: both hooks on", held.HoldReal(who) && held.Holds(who) && !held.Holds(other) && BothOn);
        Check("...where the server has them is where they were", held.ServerSpot(who) == start && held.TrueSpot(who) == start && held.ServerSpot(other) == null && held.TrueSpot(other) == null);
        Server(who, server, 1);
        Check("the server moves them: they stay, it's kept aside", Is(who, start, .5f) && held.ServerSpot(who) == server, Saw(who));
        Server(other, server, 1);
        Check("...somebody else goes where it says", Is(other, server, 1), Saw(other));
        using(held.Placing()) Server(who, ours, 2);
        Check("we place them: they go there, and the server's is still known", Is(who, ours, 2) && held.ServerSpot(who) == server, Saw(who));
        Server(who, server, 1);
        Check("...after that the server's is kept aside again", Is(who, ours, 2), Saw(who));
        var threw = false;
        try { using(held.Placing()) throw new InvalidOperationException(); } catch(InvalidOperationException) { threw = true; }
        Server(who, server, 1);
        Check("...also when placing them failed", threw && Is(who, ours, 2), Saw(who));
        ((GameObjectStruct*)who)->Rotation = 3;
        held.HoldHeldFacing();
        Check("turned by the game past its own function: turned back before drawing", Is(who, ours, 2), Saw(who));
        says[who] = said;
        Check("they say where they are: that's it, not what the server had", held.TrueSpot(who) == said && held.ServerSpot(who) == server);
        says.Clear();
        held.TidyHeld();
        Check("still led: still held", held.Holds(who));

        held.HoldReal(other);
        led.Remove(who);
        held.TidyHeld();
        Check("no longer led: let go of, where and how the server has them", !held.Holds(who) && Is(who, server, 1), Saw(who));
        Check("...somebody else still held: the hooks stay on", held.Holds(other) && BothOn);
        Server(who, start, .5f);
        Check("...the server moves them again", Is(who, start, .5f), Saw(who));
        there.Remove(other);
        Server(other, ours, 2);
        held.HoldHeldFacing();
        held.TidyHeld();
        Check("one who's gone: forgotten, nothing written there any more", !held.Holds(other) && Is(other, server, 1), Saw(other));
        Check("nobody held any more: both hooks off, still there", BothOff && Position is { Gone: false } && Rotation is { Gone: false });

        led.Add(who);
        Check("held again: on again, the same hooks", held.HoldReal(who) && BothOn && Plugin.Interop.On<HeldPlayers.SetPositionDelegate>(SetAt).Count(h => !h.Gone) == 1);
        using(held.Placing()) Server(who, ours, 2);
        says[who] = said;
        held.LetGoAllHeld();
        Check("turned off: put where they say they are", !held.Holds(who) && Is(who, said, .5f) && BothOff, Saw(who));
        says.Clear();
        held.HoldReal(who);
        Server(who, server, 1);
        held.DisposeHoldHooks();
        Check("unloaded while held: put back first, then the hooks given back", !held.Holds(who) && Is(who, server, 1) && Position is { Gone: true } && Rotation is { Gone: true }, Saw(who));
        Check("nothing went wrong, nobody came from another thread", Plugin.Log.Errors.Count == 0 && !told.Any(t => t.StartsWith("[presence]")), string.Join(" / ", Plugin.Log.Errors.Concat(told.Where(t => t.StartsWith("[presence]")))));
    }
}
