using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using ClientObjects = FFXIVClientStructs.FFXIV.Client.Game.Object.ClientObjectManager;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy.Tests;

// Penumbra, Glamourer or Customize+ started again while an actor or a copy is out: what it had of ours is given to it once more, and only once.
// The built plugin outside the game, those three made up: what they're asked is written down.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static class Program {
    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        Restarts.Run();
        Console.WriteLine(Restarts.Failed == 0 ? "all right" : $"{Restarts.Failed} failed");
        return Restarts.Failed;
    }
}

/// <summary>(A class of its own: the game's types are only known once Headless has loaded them.)</summary>
internal static class Restarts {
    internal static int Failed;
    private static readonly nint[] inSlot = new nint[240];
    [UnmanagedCallersOnly] private static nint ByIndex(nint manager, ushort index) => index < inSlot.Length ? inSlot[index] : 0;

    [UnmanagedCallersOnly] private static nint Nothing() => 0;
    private static void Game(Type of, string what, nint answer) => ((InteropGenerator.Runtime.Address)of.GetNestedType("Addresses", Headless.Any)!.GetField(what, Headless.Any)!.GetValue(null)!).Value = answer;

    private static readonly List<string> asked = new();
    private static readonly List<Action> penumbraStarts = new();
    private static readonly List<IDalamudPluginInterface.ActivePluginsChangedDelegate> pluginsChange = new();
    private static readonly Guid Old = new(0x10000000, 0, 0, new byte[8]), OldSizes = new(0x50000000, 0, 0, new byte[8]);
    private static readonly List<Dalamud.Game.ClientState.Objects.Types.IGameObject> copies = new();
    private static int made;
    private static bool penumbraThere, others;   // (others: it has somebody else's collection)
    private static Guid New(int n) => new(0x20000000 + n, 0, 0, new byte[8]);

    private static object? Answer(string name, object?[] with) {
        if(name.StartsWith("Penumbra.") && !penumbraThere) throw new InvalidOperationException("no Penumbra");
        string said;
        object? answer = 0;
        switch(name) {
            case "Penumbra.CreateTemporaryCollection.V6": (said, answer) = ("collection", (0, New(++made))); break;
            case "Penumbra.DeleteTemporaryCollection.V5": said = "delete"; break;
            case "Penumbra.AddTemporaryMod.V5": said = (string)with[0]! == "SlappyActor" ? "mod" : "animations"; break;
            case "Penumbra.RemoveTemporaryMod.V5": said = "animations off"; break;
            case "Penumbra.AssignTemporaryCollection.V5": said = $"assigned {with[1]}"; break;
            case "Penumbra.RedrawObject.V5": said = $"redraw {with[0]}"; break;
            case "Penumbra.SetCutsceneParentIndex.V5": said = $"{with[0]} is {with[1]}"; break;
            case "Penumbra.GetCollectionForObject.V5": return (true, false, (others ? OldSizes : made == 0 ? Old : New(made), ""));   // (asked, nothing given)
            case "Glamourer.ApplyState": said = $"look {with[0]}"; break;
            case "CustomizePlus.Profile.SetTemporaryProfileOnCharacter": (said, answer) = ($"sizes {with[1]}", (0, (Guid?)New(100))); break;
            case "CustomizePlus.Profile.GetActiveProfileIdOnCharacter": return (0, (Guid?)null);
            default: return null;
        }
        asked.Add(said);
        return answer;
    }

    private static object Gate(MethodInfo method, string name) => StandIn.Make(method.ReturnType, new Dictionary<string, StandIn.Answer> {
        ["InvokeFunc"] = (call, with) => Answer(name, with) ?? (call.ReturnType.IsValueType ? Activator.CreateInstance(call.ReturnType) : null),
        ["InvokeAction"] = (_, with) => Answer(name, with),
        ["Subscribe"] = (_, with) => { if(name == "Penumbra.Initialized") penumbraStarts.Add((Action)with[0]!); return null; },
        ["Unsubscribe"] = (_, with) => { if(name == "Penumbra.Initialized") penumbraStarts.Remove((Action)with[0]!); return null; },
    });

    private static void Case(string what, Action<Headless> set, Action<Headless> happens, params string[] expected) {
        copies.Clear(); asked.Clear(); penumbraStarts.Clear(); pluginsChange.Clear(); Array.Clear(inSlot);
        (made, penumbraThere, others) = (0, true, false);
        Headless.Around(Headless.Someone("Testa Probe", 0, new(100, 5, 80)));
        var h = Headless.Start();
        string saw;
        try {
            set(h);
            for(var i = 0; i < 5; i++) Frame(h);
            asked.Clear();
            happens(h);
            for(var i = 0; i < 20; i++) Frame(h);
            saw = string.Join(", ", asked);
        } catch(Exception ex) { saw = (ex.InnerException ?? ex).ToString(); }
        var right = saw == string.Join(", ", expected);
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right ? "" : $": {(saw.Length == 0 ? "nothing asked" : saw)}")}");
        if(!right) Failed++;
    }

    /// <summary>The steps of a frame that have to do with it, long enough after the last for whatever's waited for.</summary>
    private static void Frame(Headless h) {
        foreach(var actor in (System.Collections.IEnumerable)h.Get("actors")!)
            if(Headless.Field(actor.GetType(), "Look")!.GetValue(actor) is { } look) Headless.Set(look, "Since", -10.0);
        h.Call("UpdateLeashActors");
        h.Call("UpdateActors");
    }

    private static unsafe nint In(ushort slot, ushort index, string name) {
        var its = Headless.Someone(name, index, new(100, 5, 80));
        copies.Add(its);
        var one = its.Address;
        ((GameObject*)one)->ObjectIndex = index;
        ((GameObject*)one)->DrawObject = (DrawObject*)one;
        return inSlot[slot] = one;
    }

    private static object Actor(Headless h, int stage = 3, bool collection = true, bool named = true, bool look = true, ushort anim = 0) {
        var read = Headless.New("McdfLook");
        Headless.Set(read, "Glamourer", "state");
        Headless.Set(read, "CustomizePlus", "sizes");
        var reading = typeof(System.Threading.Tasks.Task).GetMethod("FromResult")!.MakeGenericMethod(read.GetType()).Invoke(null, [read]);
        var its = Headless.New("ActorLook", ("Stage", stage), ("Checks", 2), ("Reading", reading), ("Read", read), ("Collection", collection ? Old : Guid.Empty), ("Sizes", OldSizes));
        var actor = Headless.New("ActorOne", ("Index", 10), ("Address", In(10, 210, "Slappy Actor")), ("Name", named ? "Slappy Actor" : ""), ("Drawn", true), ("Anim", anim));
        if(look) Headless.Set(actor, "Look", its);
        h.Put("actors", actor);
        return actor;
    }

    private static void PenumbraStarts(Headless _) { foreach(var told in penumbraStarts.ToArray()) told(); }

    private static void Plugin(PluginListInvalidationKind kind, string name) {
        var change = StandIn.Make<IActivePluginsChangedEventArgs>(new Dictionary<string, StandIn.Answer> { ["Kind"] = (_, _) => kind, ["AffectedInternalNames"] = (_, _) => new[] { name } });
        foreach(var told in pluginsChange.ToArray()) told(change);
    }

    internal static unsafe void Run() {
        Headless.AnswersSlots = true;
        Game(typeof(ClientObjects), "GetObjectByIndex", (nint)(delegate* unmanaged<nint, ushort, nint>)&ByIndex);
        Game(typeof(FFXIVClientStructs.FFXIV.Client.Game.Character.TimelineContainer).GetField("TimelineSequencer")!.FieldType, "PlayTimeline", (nint)(delegate* unmanaged<nint>)&Nothing);
        StandIn.Answers["IDalamudPluginInterface.GetIpcSubscriber"] = (method, args) => Gate(method, (string)args[0]!);
        Headless.Answer("IDalamudPluginInterface.ActivePluginsChanged", args => { pluginsChange.Add((IDalamudPluginInterface.ActivePluginsChangedDelegate)args[0]!); return null; });
        Headless.Answer("IDalamudPluginInterface.remove_ActivePluginsChanged", args => { pluginsChange.Remove((IDalamudPluginInterface.ActivePluginsChangedDelegate)args[0]!); return null; });

        string[] mods = ["collection", "mod", "assigned 210"], looked = ["look state", "look state", "look state"];   // (put on, and looked at again twice)
        Case("nothing started again: nobody's asked for anything", h => Actor(h), _ => { });
        Case("Penumbra started again: the actor has a collection and its mods again, is drawn again once, then what it wears", h => Actor(h), PenumbraStarts, ["delete", .. mods, "redraw 210", .. looked]);
        Case("...in the middle of its look being put on: the same, its sizes left as they are", h => Actor(h), h => { Headless.Set(Of(h), "Stage", 2); PenumbraStarts(h); }, ["delete", .. mods, "redraw 210", .. looked]);
        Case("...made while Penumbra wasn't there: its mods now", h => Actor(h, collection: false), PenumbraStarts, [.. mods, "redraw 210", .. looked]);
        Case("...given another collection by somebody, which is gone too: its own", h => { var actor = Actor(h); Headless.Set(Headless.Field(actor.GetType(), "Look")!.GetValue(actor)!, "OthersCollection", true); }, PenumbraStarts, ["delete", .. mods, "redraw 210", .. looked]);
        Case("...it has no name of its own, so no look: left alone", h => Actor(h, named: false), PenumbraStarts);
        Case("...locked into your animation: your files lent to it again, before it's drawn", h => {
            var actor = Actor(h, anim: 7);
            ((Dictionary<string, string>)Headless.Field(actor.GetType(), "AnimLent")!.GetValue(actor)!)["a.pap"] = @"C:\a.pap";
            Headless.Set(actor, "AnimsLent", true);
        }, PenumbraStarts, ["delete", .. mods, "animations", "redraw 210", .. looked]);
        Case("...and what it loads is listened to still", h => Actor(h, anim: 7), h => {
            PenumbraStarts(h);
            Frame(h);
            asked.Clear();
            var animations = h.Get("actorAnimations")!;
            if(((nint[])Headless.Field(animations.GetType(), "animWatched")!.GetValue(animations)!).SequenceEqual([inSlot[10]])) asked.Add("listened to");
            Headless.Set(Of(h), "Stage", 3);
            Headless.Set(Of(h), "Checks", 2);
        }, "listened to");
        Case("...no actor out then, one made after: nothing left over for it", h => { }, h => { PenumbraStarts(h); Frame(h); Actor(h); });

        Case("Glamourer started again: what it wears, not its mods or sizes", h => Actor(h), _ => Plugin(PluginListInvalidationKind.Loaded, "Glamourer"), looked[1..]);
        Case("...given another collection by somebody since: left on it", h => { Actor(h); others = true; }, _ => Plugin(PluginListInvalidationKind.Loaded, "Glamourer"), looked[1..]);
        Case("...right after Penumbra, its look not made sure of yet: both looks at it still come, its own mods given back at the first", h => Actor(h),
            h => { Headless.Set(Of(h), "Checks", 0); others = true; Plugin(PluginListInvalidationKind.Loaded, "Glamourer"); }, looked[0], "assigned 210", "redraw 210", looked[1], looked[2]);
        Case("Customize+ started again: its sizes, new ones", h => Actor(h), _ => Plugin(PluginListInvalidationKind.Loaded, "CustomizePlus"), "look state", "sizes sizes", "look state");
        Case("...updated: the same", h => Actor(h), _ => Plugin(PluginListInvalidationKind.Update, "CustomizePlus"), "look state", "sizes sizes", "look state");
        Case("...unloaded: not asked", h => Actor(h), _ => { Plugin(PluginListInvalidationKind.Unloaded, "Glamourer"); Plugin(PluginListInvalidationKind.Unloaded, "CustomizePlus"); });
        Case("another plugin started: not asked", h => Actor(h), _ => Plugin(PluginListInvalidationKind.Loaded, "Somebody"));
        Case("all three at once: each once", h => Actor(h), h => { PenumbraStarts(h); Plugin(PluginListInvalidationKind.Loaded, "Glamourer"); Plugin(PluginListInvalidationKind.Loaded, "CustomizePlus"); },
            ["delete", .. mods, "redraw 210", "look state", "sizes sizes", .. looked[1..]]);

        Case("Penumbra started again with copies out: told whose each is, those that follow somebody's look only", h => {
            Headless.Set(Actor(h, look: false, named: false), "Own", Own(h, 10, inSlot[10]));
            h["testCopy"] = Own(h, 11, In(11, 211, "Testa Copy"));
            var pair = Headless.Someone("Altera Quinta", 4, new(100, 5, 80));
            ((GameObject*)pair.Address)->ObjectIndex = 4;
            ((GameObject*)pair.Address)->EntityId = 0x1004;
            h.Put("npcClones", Clone(h, 12, pair.Address, true), Clone(h, 13, pair.Address, false), Clone(h, 14, 0x10, true));
            Headless.Around([Headless.Someone("Testa Probe", 0, new(100, 5, 80)), pair, .. copies]);
        }, PenumbraStarts, "211 is 0", "210 is 0", "212 is 4");
        Case("unloaded: nobody's listened to any more", h => { }, h => {
            asked.Add($"{penumbraStarts.Count} and {pluginsChange.Count}");
            Headless.Dll.GetType("GrabbySlappy.PluginStarts", true)!.GetMethod("Unlisten", Headless.Any)!.Invoke(null, null);
            asked.Add($"{penumbraStarts.Count} and {pluginsChange.Count}");
        }, "1 and 1", "0 and 0");
    }

    private static object Of(Headless h) { foreach(var actor in (System.Collections.IEnumerable)h.Get("actors")!) return Headless.Field(actor.GetType(), "Look")!.GetValue(actor)!; throw new Exception("no actor"); }
    /// <summary>One of ours in that slot, as the plugin's own owner gives it out: only those are known to be there.</summary>
    private static object Own(Headless h, ushort slot, nint address) {
        var own = Headless.Field(h.Get("ownObjects")!.GetType(), "characters")!.GetValue(h.Get("ownObjects"))!;
        return own.GetType().GetMethod("Made", Headless.Any)!.Invoke(own, [slot, address])!;
    }
    private static object Clone(Headless h, ushort slot, nint original, bool pair) => Headless.New("NpcClone", ("Own", Own(h, slot, In(slot, (ushort)(200 + slot), "Copia"))), ("Original", original), ("EntityId", 0x1004u), ("Pair", pair));
}
