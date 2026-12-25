using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy;

// Who somebody is: you, and the players around by their character hash (what pairs call each other by).
internal static partial class Presence {
    /// <summary>You - in GPose the character there that's yours: the puppet, else the first with your name. Looked for once a phase.</summary>
    /// <param name="puppet">Who your hands are in GPose, 0: nobody else.</param>
    internal static IGameObject? You(nint puppet) {
        var self = Objects.LocalPlayer;
        if(self == null || !Client.IsGPosing) return self;
        var asked = (AsOf, puppet, self.Address);
        if(asked == youAsked) {
            if(you == 0) return null;
            if(Place(you) is >= 0 and var place && Objects[place] is { } still && still.Address == you) return still;
        }
        var found = InGpose(self, puppet);
        (youAsked, you) = (asked, found?.Address ?? 0);
        return found;
    }
    private static (int, nint, nint) youAsked;
    private static nint you;

    private static IGameObject? InGpose(IGameObject self, nint puppet) {
        if(puppet != 0) foreach(var obj in Objects) if(obj.Address == puppet && obj is ICharacter) return obj;
        var name = self.Name.TextValue;
        foreach(var obj in Objects)
            if(obj.ObjectIndex >= 200 && obj is ICharacter && obj.Name.TextValue == name) return obj;
        return null;
    }

    private const int MostIdents = 400;
    private static readonly Dictionary<nint, (string Name, uint World, string Ident, byte[] Raw)> idents = new();

    /// <summary>A player's name and hash. (The name as the game gives it - where pc.Name gets it too: only read as text, and hashed, when that's
    /// changed, not for everyone every frame.)</summary>
    internal static unsafe (string Name, string Ident) IdentOf(IPlayerCharacter pc) {
        var raw = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)pc.Address)->GetName().AsSpan();
        var world = pc.HomeWorld.RowId;
        if(!idents.TryGetValue(pc.Address, out var known) || known.World != world || !raw.SequenceEqual(known.Raw)) {
            if(idents.Count >= MostIdents) foreach(var address in idents.Keys) if(!Has(address)) idents.Remove(address);
            var name = pc.Name.TextValue;
            idents[pc.Address] = known = (name, world, CharacterIdent(name, world), raw.ToArray());
        }
        return (known.Name, known.Ident);
    }

    /// <summary>The name of the player last seen at an address - with <paramref name="ident"/>: if it was that one. Nothing's read there.</summary>
    internal static string? NameAt(nint address, string? ident = null) =>
        idents.TryGetValue(address, out var known) && (ident == null || known.Ident == ident) ? known.Name : null;
    // (your own: asked for every frame - worked out once per character, not hashed each time)
    private static nint myIdentFor;
    private static uint myIdentEntity;
    private static string myIdent = string.Empty;
    internal static string MyIdent() {
        if(Objects.LocalPlayer is not { } me) return string.Empty;
        if(me.Address == myIdentFor && me.EntityId == myIdentEntity && myIdent.Length > 0) return myIdent;
        myIdent = CharacterIdent(me.Name.TextValue, me.HomeWorld.RowId);
        myIdentFor = me.Address;
        myIdentEntity = me.EntityId;
        return myIdent;
    }
}
