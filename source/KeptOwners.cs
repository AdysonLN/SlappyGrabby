using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy;

/// <summary>Whose body cum is kept on: known by a number that stays theirs while the body comes and goes, and where that body is now.</summary>
/// <param name="testCopy">Your test copy. 0: there's none.</param>
internal sealed class KeptOwners(Func<nint> testCopy) {
    private const uint KeptCloneOwner = uint.MaxValue;
    private const uint KeptNoIdOwner = 0xF1000000;

    private volatile uint[] keptOwnersWanted = Array.Empty<uint>();          // (bone update → UI: whose bodies to look up)
    private volatile Dictionary<uint, nint> keptOwnerAt = new();             // (UI → bone update: where they are)
    private nint testClone => testCopy();
    internal bool TestCopyHere => testClone != 0;
    /// <summary>The group of what's on it.</summary>
    internal static string TestCopyGroup => KeptGroup.On(KeptCloneOwner);
    /// <summary>Whose bodies are around, and where.</summary>
    internal Dictionary<uint, nint> At => keptOwnerAt;

    /// <summary>(The bone update) whoever's gone since the UI looked them up: not around - nothing after this asks again.</summary>
    internal void DropGone() {
        foreach(var body in keptOwnerAt.Values)
            if(!Presence.Has(body)) { keptOwnerAt = keptOwnerAt.Where(o => Presence.Has(o.Value)).ToDictionary(o => o.Key, o => o.Value); return; }
    }

    /// <summary>(The bone update) whose bodies to look up from now on: those something's on.</summary>
    internal void Want(Dictionary<string, KeptGroup>.ValueCollection groups) {
        using var lent = Spare.List(out List<uint> owners);
        foreach(var g in groups) if(g.Owner != 0) owners.Add(g.Owner);
        var asked = owners.Count == keptOwnersWanted.Length;
        foreach(var owner in owners) asked &= Array.IndexOf(keptOwnersWanted, owner) >= 0;
        if(!asked) keptOwnersWanted = owners.ToArray();
    }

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
        using var lent = Spare.Map(out Dictionary<uint, nint> found);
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
        keptOwnerAt = Spare.Same(keptOwnerAt, found);
    }

    /// <summary>Drawn as a Lalafell right now (not just not drawn for a moment, with a Lalafell's settings under another look).</summary>
    internal static bool KeptLeftOut(nint actor) => DrawOf(actor) != 0 && DrawnLalafell(actor);
}
