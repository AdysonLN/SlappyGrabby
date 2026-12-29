using System;
using System.Numerics;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

/// <summary>Wires game object tables and client slots into Presence and provides safe native actor address lookups.</summary>
internal static class PresenceGame {
    /// <summary>Where Presence looks: the game's own list, read as it is that moment (Dalamud's is only for its main thread) - the slots
    /// characters of plugins' and GPose's are made in, all of them: one of ours let go of is there till it's taken away - and our loose models,
    /// there as long as they're drawn.</summary>
    internal static unsafe void PresenceStart() {
        static nint InTable(int place) => (nint)FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager.Instance()->Objects.IndexSorted[place].Value;
        static nint InSlot(int slot) {
            var com = FFXIVClientStructs.FFXIV.Client.Game.Object.ClientObjectManager.Instance();
            return com == null || com->BattleCharas[slot].ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.None ? 0 : (nint)com->GetObjectByIndex((ushort)slot);
        }
        static bool? Loose(nint address) => LooseModels.IsLooseBody(address) ? ((GameObjectStruct*)address)->DrawObject != null : null;
        // (every phase: in one go)
        static void Everybody(nint[] who, uint[] ids) {
            var list = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager.Instance()->Objects.IndexSorted;
            for(var i = 0; i < Presence.ListSize; i++) {
                var obj = list[i].Value;
                (who[i], ids[i]) = ((nint)obj, obj == null ? 0 : obj->EntityId);
            }
            var com = FFXIVClientStructs.FFXIV.Client.Game.Object.ClientObjectManager.Instance();
            for(var i = 0; i < OwnObjects.MadeSlots; i++) {
                var obj = com == null || com->BattleCharas[i].ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.None ? null : com->GetObjectByIndex((ushort)i);
                (who[Presence.ListSize + i], ids[Presence.ListSize + i]) = ((nint)obj, obj == null ? 0 : obj->EntityId);
            }
        }
        static string Called(nint address) { var obj = ObjectAt(address); return obj == null ? string.Empty : $"{obj->ObjectKind} \"{obj->NameString}\""; }
        Presence.Use(InTable, Presence.ListSize, InSlot, OwnObjects.MadeSlots, Loose, line => Log.Warning($"{new Instead(line, "[presence] a line with names in it")}"));
        Presence.Watch(Everybody, () => Client.IsLoggedIn ? Client.TerritoryType : 0u, () => LoggingOn, () => Environment.TickCount64, Called, line => Log.Error($"{new Instead(line, "[presence] a line with names in it")}"));
    }

    /// <summary>Where in the game's list it is right now. -1: nowhere.</summary>
    internal static int ObjectPlace(nint address) => Presence.Place(address);

    internal static bool ObjectAlive(nint address) => Presence.Has(address);

    /// <summary>Whoever's at an address kept from before - null: gone since, not to be read, or only a loose model's body. (Somebody else may be there by now.)</summary>
    internal static unsafe GameObjectStruct* ObjectAt(nint address, [System.Runtime.CompilerServices.CallerMemberName] string reader = "") =>
        Presence.Has(address, reader) && !LooseModels.Refuses(address, reader) ? (GameObjectStruct*)address : null;

    /// <summary>The same of a character: somebody with a mode, animations, a mount.</summary>
    internal static unsafe CharacterStruct* CharacterAt(nint address, [System.Runtime.CompilerServices.CallerMemberName] string reader = "") => Presence.Has(address, reader) ? (CharacterStruct*)address : null;

    internal static unsafe Vector3 ActorAt(nint actor) => (Vector3)((GameObjectStruct*)actor)->Position;

    /// <summary>A player on a mount.</summary>
    internal static unsafe bool Mounted(nint actor) {
        if(actor == 0) return false;
        var who = (CharacterStruct*)actor;
        return who->GameObject.ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc && who->Mount.MountId != 0;
    }

    /// <summary>You on a mount.</summary>
    internal static unsafe bool SelfRiding() =>
        Objects.LocalPlayer is { } me && ((CharacterStruct*)me.Address)->Mount.MountId != 0;
}
