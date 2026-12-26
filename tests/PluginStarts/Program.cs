using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using ClientObjects = FFXIVClientStructs.FFXIV.Client.Game.Object.ClientObjectManager;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy.Tests;

// Penumbra, Glamourer or Customize+ started again while an actor or a copy is out: what it had of ours is given to it once more, and only once.
// And an actor's look and animation put on it and taken off again: nothing's left in any of them.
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
    [UnmanagedCallersOnly] private static void Delete(nint manager, ushort index, byte _) => inSlot[index] = 0;
    private static void Game(Type of, string what, nint answer) => ((InteropGenerator.Runtime.Address)of.GetNestedType("Addresses", Headless.Any)!.GetField(what, Headless.Any)!.GetValue(null)!).Value = answer;

    private static readonly List<string> asked = new();
    private static readonly List<Action> penumbraStarts = new();
    private static readonly List<IDalamudPluginInterface.ActivePluginsChangedDelegate> pluginsChange = new();
    private static readonly List<Action<nint, string, string>> loads = new();   // (told of each file somebody loads)
    private static readonly Guid Old = new(0x10000000, 0, 0, new byte[8]), OldSizes = new(0x50000000, 0, 0, new byte[8]);
    private static readonly List<Dalamud.Game.ClientState.Objects.Types.IGameObject> copies = new();
    private static int made;
    private static bool penumbraThere, others, sizesUnsaid;   // (others: it has somebody else's collection. Unsaid: Customize+ doesn't say whose sizes are whose)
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
            case "Glamourer.DeletePlayerState": said = $"forget {with[0]}"; break;
            case "CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId": said = "sizes off"; break;
            case "CustomizePlus.Profile.GetActiveProfileIdOnCharacter" when sizesUnsaid: throw new InvalidOperationException("not that version");
            case "CustomizePlus.Profile.GetActiveProfileIdOnCharacter": return (0, (Guid?)null);
            default: return null;
        }
        asked.Add(said);
        return answer;
    }

    private const string Loading = "Penumbra.GameObjectResourcePathResolved";
    private static object Gate(MethodInfo method, string name) => StandIn.Make(method.ReturnType, new Dictionary<string, StandIn.Answer> {
        ["InvokeFunc"] = (call, with) => Answer(name, with) ?? (call.ReturnType.IsValueType ? Activator.CreateInstance(call.ReturnType) : null),
        ["InvokeAction"] = (_, with) => Answer(name, with),
        ["Subscribe"] = (_, with) => { if(name == "Penumbra.Initialized") penumbraStarts.Add((Action)with[0]!); if(name == Loading) loads.Add((Action<nint, string, string>)with[0]!); return null; },
        ["Unsubscribe"] = (_, with) => { if(name == "Penumbra.Initialized") penumbraStarts.Remove((Action)with[0]!); if(name == Loading) loads.Remove((Action<nint, string, string>)with[0]!); return null; },
    });

    private static void Case(string what, Action<Headless> set, Action<Headless> happens, params string[] expected) {
        copies.Clear(); asked.Clear(); penumbraStarts.Clear(); pluginsChange.Clear(); loads.Clear(); Array.Clear(inSlot);
        (made, penumbraThere, others, sizesUnsaid) = (0, true, false, false);
        Headless.Around(Me = Headless.Someone("Testa Probe", 0, new(100, 5, 80)));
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
        h.Call("UpdateStandIns");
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
        Game(typeof(ClientObjects), "DeleteObjectByIndex", (nint)(delegate* unmanaged<nint, ushort, byte, void>)&Delete);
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
            if(((nint[])Headless.Field(animations.GetType(), "listened")!.GetValue(animations)!).SequenceEqual([inSlot[10]])) asked.Add("listened to");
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
            Headless.Set(h.Get("copyForTests")!, "character", Own(h, 11, In(11, 211, "Testa Copy")));
            var pair = Headless.Someone("Altera Quinta", 4, new(100, 5, 80));
            ((GameObject*)pair.Address)->ObjectIndex = 4;
            ((GameObject*)pair.Address)->EntityId = 0x1004;
            h.Put("npcClones|companions.npcClones", Clone(h, 12, pair.Address, true), Clone(h, 13, pair.Address, false), Clone(h, 14, 0x10, true));
            Headless.Around([Headless.Someone("Testa Probe", 0, new(100, 5, 80)), pair, .. copies]);
        }, PenumbraStarts, "211 is 0", "210 is 0", "212 is 4");
        Case("unloaded: nobody's listened to any more", h => { }, h => {
            asked.Add($"{penumbraStarts.Count} and {pluginsChange.Count}");
            Headless.Dll.GetType("GrabbySlappy.PluginStarts", true)!.GetMethod("Unlisten", Headless.Any)!.Invoke(null, null);
            asked.Add($"{penumbraStarts.Count} and {pluginsChange.Count}");
        }, "1 and 1", "0 and 0");

        // ---- a look put on and taken off
        string[] put = [.. mods, "redraw 210", "look state", "sizes sizes", .. looked[1..]], off = ["sizes off", "delete"];
        Case("a look put on an actor: its mods, what it wears, its sizes", h => Actor(h, look: false), h => Looks(h, "Put", One(h), Read()), put);
        Case("...another over it: the first taken off before", h => Actor(h, look: false), h => {
            Looks(h, "Put", One(h), Read());
            for(var i = 0; i < 10; i++) Frame(h);
            Looks(h, "Put", One(h), Read());
        }, [.. put, .. off, .. put]);
        Case("...taken off, and once more: nothing left to take", h => Actor(h), h => { var one = One(h); Looks(h, "Off", one); Looks(h, "Off", one); asked.Add(Left(one)); }, [.. off, "forget Slappy Actor", "nothing left"]);
        Case("...off with none on: nobody's asked", h => Actor(h, look: false), h => { Looks(h, "Off", One(h)); asked.Add(Left(One(h))); }, "nothing left");
        Case("...Customize+ not saying whose sizes are whose after it took them: taken off with the look all the same", h => { sizesUnsaid = true; Actor(h, look: false); }, h => {
            Looks(h, "Put", One(h), Read());
            for(var i = 0; i < 10; i++) Frame(h);
            Looks(h, "Off", One(h));
        }, [.. put, .. off, "forget Slappy Actor"]);
        Case("an actor sent away: its look with it, and what Glamourer kept for its name", h => Actor(h), h => h.Call("ActorRemove", inSlot[10]), [.. off, "forget Slappy Actor"]);
        Case("...all of them, turned off", h => Actor(h), h => h.Call("ActorsRemoveAll"), [.. off, "forget Slappy Actor"]);

        Case("...gone by itself, another zone: the same", h => Actor(h), _ => inSlot[10] = 0, [.. off, "forget Slappy Actor"]);

        // ---- your animation
        Case("your animation set twice: your mods' files lent once over the other; let go twice: taken back once", Lender, h => {
            var one = One(h);
            foreach(var what in new[] { "Copy", "Copy", "Free", "Free" }) {
                if(what == "Copy") Animations(h, what, one, Me.Address); else Animations(h, what, one);
                asked.Add($"{what} {Listened(h)}");
            }
            asked.Add(Left(one, "AnimsLent", "Anim"));
        }, "animations", "Copy 1", "animations off", "animations", "Copy 1", "animations off", "Free 0", "Free 0", "nothing left");
        Case("...let go with none set: nobody's asked", Lender, h => { Animations(h, "Free", One(h)); asked.Add(Left(One(h), "AnimsLent", "Anim")); }, "nothing left");
        Case("...the actor sent away in it: not listened to any more, what was lent goes with its collection", Lender, h => {
            Animations(h, "Copy", One(h), Me.Address);
            h.Call("ActorRemove", inSlot[10]);
            asked.Add($"{Listened(h)}");
        }, ["animations", .. off, "forget Slappy Actor", "0"]);
        Case("...a clone made again in it: lent to its new collection too", Lender, h => { Animations(h, "Copy", One(h), Me.Address); PenumbraStarts(h); }, ["animations", "delete", .. mods, "animations", "redraw 210", .. looked]);
        Case("unloaded: what's loaded isn't listened to any more", h => { }, h => { asked.Add($"{loads.Count}"); Animations(h, "Off"); Animations(h, "Off"); asked.Add($"{loads.Count}"); }, "1", "0");

        // ---- one that isn't there
        Case("no Penumbra: said once, whoever wants something of it, and again once it's started", h => { penumbraThere = false; Actor(h, stage: 1, collection: false); }, h => {
            var said = 0;
            Headless.Answer("IPluginLog.Warning", with => { if(with[0] is string line && line.StartsWith("[actor] Penumbra: ")) said++; return null; });
            var logging = Headless.Field(Headless.PluginType, "LoggingOn")!;
            logging.SetValue(null, true);
            try {
                Looks(h, "PenumbraStarted");
                for(var i = 0; i < 3; i++) { Looks(h, "Put", One(h), Read()); Frame(h); }
                asked.Add($"{said}");
                Looks(h, "PenumbraStarted");
                Frame(h);
                asked.Add($"{said}");
            } finally { logging.SetValue(null, false); }
        }, "sizes off", "1", "2", "look state", "sizes sizes", "look state", "look state");
    }

    private static IPlayerCharacter Me = null!;
    private static object One(Headless h) => ((System.Collections.IEnumerable)h.Get("actors")!).Cast<object>().Single();
    private static object Read() {
        var read = Headless.New("McdfLook");
        Headless.Set(read, "Glamourer", "state");
        Headless.Set(read, "CustomizePlus", "sizes");
        return read;
    }
    private static object? On(object its, string what, object?[] with) =>
        its.GetType().GetMethods(Headless.Any).Single(m => m.Name == what && m.GetParameters() is var p && p.Length == with.Length && p.Zip(with).All(x => x.First.ParameterType.IsInstanceOfType(x.Second))).Invoke(its, with);
    private static void Looks(Headless h, string what, params object?[] with) => On(h.Get("actorLooks")!, what, with);
    private static void Animations(Headless h, string what, params object?[] with) => On(h.Get("actorAnimations")!, what, with);
    private static int Listened(Headless h) { var its = h.Get("actorAnimations")!; return ((nint[])Headless.Field(its.GetType(), "listened")!.GetValue(its)!).Length; }
    /// <summary>What an actor still has of these: its look, if none are named.</summary>
    private static string Left(object actor, params string[] of) =>
        (of.Length == 0 ? ["Look"] : of).Where(name => Headless.Field(actor.GetType(), name)!.GetValue(actor) is not (null or false or (ushort)0)).ToArray() is { Length: > 0 } left ? string.Join(" ", left) : "nothing left";
    /// <summary>An actor with a look, and you in an animation of a mod of yours, loaded since the plugin started.</summary>
    private static unsafe void Lender(Headless h) {
        Actor(h);
        Headless.Around([Me, .. copies]);
        h.Call("UpdateActors");
        ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)Me.Address)->Timeline.BaseOverride = 7;
        foreach(var told in loads.ToArray()) told(Me.Address, "chara/human/c0101/a.pap", @"C:\a.pap");
    }

    private static object Of(Headless h) { foreach(var actor in (System.Collections.IEnumerable)h.Get("actors")!) return Headless.Field(actor.GetType(), "Look")!.GetValue(actor)!; throw new Exception("no actor"); }
    /// <summary>One of ours in that slot, as the plugin's own owner gives it out: only those are known to be there.</summary>
    private static object Own(Headless h, ushort slot, nint address) {
        var own = Headless.Field(h.Get("ownObjects")!.GetType(), "characters")!.GetValue(h.Get("ownObjects"))!;
        return own.GetType().GetMethod("Made", Headless.Any)!.Invoke(own, [slot, address])!;
    }
    private static object Clone(Headless h, ushort slot, nint original, bool pair) => Headless.New("NpcClone", ("Own", Own(h, slot, In(slot, (ushort)(200 + slot), "Copia"))), ("Original", original), ("EntityId", 0x1004u), ("Pair", pair));
}
