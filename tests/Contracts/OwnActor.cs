using System;
using System.Collections;
using System.Collections.Generic;

namespace GrabbySlappy.Tests;

/// <summary>Your leash on an actor of yours: on without a question, and pairs are told no more than with an NPC on it. A stranger's still left alone, a pair still asked.</summary>
internal static class OwnActor {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var me = Headless.Someone("Testa Probe", 0, default);
        var pal = Headless.Someone("Proba Secunda", 2, default);
        var stranger = Headless.Someone("Invented Passer", 6, default);
        var actor = Headless.Someone("Slappy Actor", 240, default);
        var copy = Headless.Someone("Testa Probe", 241, default);
        Headless.Around(me, pal, stranger, actor, copy);
        Headless.Set(((IDictionary)h.Get("remotes")!)[Wire.PalUid]!, "Owner", pal.Address);
        h["scene.actorAddresses"] = new[] { actor.Address };
        h.TestCopy = copy.Address;
        void Is(string what, object? now, object wanted) { if(!Equals(now, wanted)) wrong.Add($"{what}: {now}"); }
        object? Agreed(nint who) => h.Call("LeashAcceptedBy", Headless.New("LeashLine", ("Actor", who)));
        // (an NPC on it: nobody named, only how your leashes are)
        h.Put("leashLines|leashes.leashLines", Headless.New("LeashLine", ("Actor", Headless.Someone("Invented Vendor", 230, default).Address), ("Slot", 0)));
        var npc = Said();
        h.Put("leashLines|leashes.leashLines");
        foreach(var (who, name, own) in new[] { (actor, "an actor", true), (copy, "the test copy", true), (stranger, "a stranger", false) }) {
            Is($"{name} can be clicked", h.Call("Leashable", who), own);
            Is($"{name} has agreed", Agreed(who.Address), own);
            h.Call("AttachLeash|leashCommands.AttachLeash", who.Address, -1, null, false);
            Is($"{name} is on it", h.Call("LeashLineOf|leashes.LeashLineOf", who.Address) != null, own);
        }
        Is("a pair not asked yet has agreed", Agreed(pal.Address), false);
        if(!npc.Contains("\"ll\":[]")) wrong.Add($"an NPC on it is told of: {npc}");
        Is("told with them on it", Said(), npc);
        // (no actor any more: whoever's there now isn't one)
        h["scene.actorAddresses"] = Array.Empty<nint>();
        Is("one that's no actor any more has agreed", Agreed(actor.Address), false);
        check("your leash goes on your own actors, and nobody's told", wrong, "so it does");

        wrong.Clear();
        var one = Headless.New("ActorOne", ("Address", actor.Address));
        var lips = Headless.Field(one.GetType(), "Lips")!.GetValue(one)!;
        (h["kissControls.myLips.Spot|myLips.Spot"], h["kissControls.myLips.Locked|myLips.Locked"], h["KissToggle"]) = ((pal.Address, 1234), true, true);
        var kiss = (string)h.Call("kissControls.KissState|KissState")!;
        Headless.Set(lips, "Spot", (me.Address, -2));
        Headless.Set(lips, "Locked", true);
        h.Call("kissControls.KissKeyPress|KissKeyPress", lips, true);
        Is("the actor let go", Headless.Field(lips.GetType(), "Spot")!.GetValue(lips) == null, true);
        Is("your kiss is still locked", h.Get("kissControls.myLips.Locked|myLips.Locked"), true);
        Is("your kiss was sent", kiss.Contains("\"ks\":["), true);
        Is("your kiss is still sent", h.Call("kissControls.KissState|KissState"), kiss);
        check("the kiss key for an actor leaves your own kiss alone", wrong, "so it does");

        string Said() => h.Call("stateOut.Write", 0)!.ToString()!;
    }
}
