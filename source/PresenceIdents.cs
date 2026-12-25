using System.Collections.Generic;

namespace GrabbySlappy;

// Who somebody is: the players around, by their character hash (what pairs call each other by).
internal static partial class Presence {
    internal static readonly Dictionary<nint, (string Name, uint World, string Ident, byte[] Raw)> identCache = new();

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
