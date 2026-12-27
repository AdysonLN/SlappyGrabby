using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;

namespace GrabbySlappy.Tests;

/// <summary>Who somebody is in the two logs, by address or by pair.</summary>
internal static class LogNames {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var me = Headless.Someone("Me", 0, default);
        var pal = Headless.Someone("Pal", 2, default);
        var other = Headless.Someone("Other", 4, default);
        var posed = Headless.Someone("Me", 201, default);
        var at = Headless.Someone("Vendor", 6, default).Address;
        var npc = StandIn.Make<IGameObject>(new Dictionary<string, StandIn.Answer> {
            ["Address"] = (_, _) => at, ["ObjectIndex"] = (_, _) => (ushort)6,
            ["ObjectKind"] = (_, _) => ObjectKind.EventNpc, ["Name"] = (_, _) => (SeString)"Vendor",
        });
        Headless.Around(me, pal, other, npc, posed);
        var h = Headless.Start();
        var remote = Headless.New("RemotePlayer", ("Uid", Wire.PalUid), ("Owner", pal.Address), ("BoundActor", other.Address));
        h.Put("remotes", Wire.PalUid, remote);
        h.Put("npcClones|companions.npcClones", Headless.New("NpcClone", ("Clone", (nint)11), ("Pair", true), ("Original", pal.Address)));
        h.Put("actorsShown", Headless.New("ActorOne", ("Address", (nint)12), ("Label", "Stand-in")));
        h.TestCopy = 13;

        Is((nint)0, "Someone", "nobody");
        Is(me.Address, "Me", "you");
        Is(h.TestCopy, "Someone", "the test copy");
        Is((nint)12, "Someone", "actor 1");
        Is(pal.Address, "Pal", "pair 1");
        Is((nint)11, "Pal", "pair 1");
        Is(remote, "Pal", "pair 1");
        Headless.Set(remote, "Owner", (nint)0);
        Is(remote, "Other", "pair 1");
        Is(Headless.New("RemotePlayer", ("Uid", Wire.OtherUid)), "a pair", "pair 2");
        Is(other.Address, "Other", "player 1");
        Is(npc.Address, "Vendor", "NPC 1");
        Headless.Answer("IClientState.IsGPosing", _ => true);
        try {
            Is(me.Address, "Me", "you");
            Is(posed.Address, "Me", "you");
        } finally { Headless.Answer("IClientState.IsGPosing", _ => false); }
        Headless.Around(me);
        Is(npc.Address, "Someone", "somebody gone");
        check("who the two logs know you by", wrong, "only the local one has names");

        void Is(object who, string name, string sent) {
            var one = Headless.Kind("Names")!.GetMethod("Who", Headless.Any, [who.GetType()])!.Invoke(h.Get("names"), [who])!;
            var asOf = (string)one.GetType().GetProperty("As")!.GetValue(one)!;
            if(one.ToString() != name || asOf != sent) wrong.Add($"wanted {name} / {sent}, got {one} / {asOf}");
        }
    }
}
