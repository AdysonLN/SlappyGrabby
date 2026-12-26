using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Whose body cum is kept on: known by a number that stays theirs while the body comes and goes, and where that body is now.</summary>
/// <param name="testCopy">Your test copy. 0: there's none.</param>
internal sealed class KeptOwners(Func<nint> testCopy) {
    internal const uint KeptCloneOwner = uint.MaxValue;
    private const uint KeptNoIdOwner = 0xF1000000;

    internal volatile uint[] keptOwnersWanted = Array.Empty<uint>();          // (bone update → UI: whose bodies to look up)
    internal volatile Dictionary<uint, nint> keptOwnerAt = new();             // (UI → bone update: where they are)
    private nint testClone => testCopy();
    internal bool TestCopyHere => testClone != 0;

    /// <summary>The owner a body's kept by: the test copy one of its own, anyone else their game id. 0: nobody there (any more).</summary>
    internal unsafe uint KeptOwnerOf(nint actor) {
        if(actor == 0) return 0;
        if(actor == testClone) return KeptCloneOwner;
        var body = ObjectAt(actor);
        if(body == null) return 0;
        var id = body->EntityId;
        // (a posed actor - GPose's, another plugin's: no game id of its own (all of them the same one) - by its place among
        // the objects)
        return id is 0 or 0xE0000000 ? KeptNoIdOwner | body->ObjectIndex : id;
    }

    /// <summary>A body that's the same one in any outfit: one with a game id of its own. A posed actor (GPose's, another
    /// plugin's) or the test clone is kept by where it stands among the objects, and someone else may stand there next -
    /// its kept cum isn't moved onto a new reading, only shown while the reading has as many points as before.</summary>
    internal unsafe bool KeptOwnBody(nint actor) {
        if(actor == 0 || actor == testClone) return false;
        var body = ObjectAt(actor);
        return body != null && body->EntityId is not (0 or 0xE0000000);
    }

    /// <summary>(UI, every frame) whose bodies the kept cum's on: looked up, their skin read - the bone update reads where they are.</summary>
    internal void UpdateKeptOwners() {
        var wanted = keptOwnersWanted;
        if(wanted.Length == 0) { if(keptOwnerAt.Count > 0) keptOwnerAt = new(); return; }
        var found = new Dictionary<uint, nint>();
        foreach(var id in wanted) if(id == KeptCloneOwner && testClone != 0) found[id] = testClone;
        foreach(var obj in Objects) {
            if(obj.EntityId == 0 || obj.EntityId == 0xE0000000) {
                // (no game id: looked for by its place among the objects)
                var byPlace = KeptNoIdOwner | obj.ObjectIndex;
                if(obj.Address != testClone && Array.IndexOf(wanted, byPlace) >= 0 && !found.ContainsKey(byPlace)) found[byPlace] = obj.Address;
                continue;
            }
            if(Array.IndexOf(wanted, obj.EntityId) >= 0 && !found.ContainsKey(obj.EntityId)) found[obj.EntityId] = obj.Address;
        }
        foreach(var address in found.Values) RequestSkin(address);
        keptOwnerAt = found;
    }

    /// <summary>Drawn as a Lalafell right now (not just not drawn for a moment, with a Lalafell's settings under another look).</summary>
    internal static bool KeptLeftOut(nint actor) => DrawOf(actor) != 0 && DrawnLalafell(actor);
}
