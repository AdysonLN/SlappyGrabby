using System;
using System.Linq;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

/// <summary>The Penumbra collections assigned to actor presets' names: each written down when assigned, and taken back when its actor goes.</summary>
/// <param name="clock">Seconds.</param>
internal sealed class ActorNameCollections(Settings settings, Action save, ActorPenumbra penumbra, Func<double> clock) {
    private double takeBackOwnNext;

    /// <summary>Whether there is anything to take back.</summary>
    internal bool Any => settings.ActorAssignments.Count > 0;

    /// <summary>A collection assigned to a named actor's name - what was there written down first, to give back.</summary>
    internal bool Assign(int index, string name, ushort world, Guid collection) {
        try {
            // (tied to another character, the assignment would be theirs - yours, at worst)
            if(!penumbra.IsOwn(index)) return false;
            var (known, now) = penumbra.AssignedTo(index);
            if(!known) return false;
            var before = settings.ActorAssignments.FirstOrDefault(a => a.World == world && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
            // (ours still there, from before: what it gives back stays what the user had)
            var record = new ActorAssignment { Name = name, World = world, Previous = before != null && before.Assigned == now ? before.Previous : now, Assigned = collection };
            if(before != null) settings.ActorAssignments.Remove(before);
            settings.ActorAssignments.Add(record);
            save();
            var code = penumbra.Assign(index, collection);
            if(code is 0 or 1) return true;
            settings.ActorAssignments.Remove(record);
            if(before != null && before.Assigned == now) settings.ActorAssignments.Add(before);
            save();
            Log.Warning($"[actor] Penumbra didn't assign the collection to \"{new Someone(name, "an actor")}\" ({code})");
        } catch(Exception ex) { Log.Warning($"[actor] Penumbra couldn't assign the collection: {ex}"); }
        return false;
    }

    /// <summary>What a name had before given back to it, through the character at this index (called by that name). The
    /// record goes only once that's done - or when the user has assigned something else since, which stays.</summary>
    private void GiveBack(int index, ActorAssignment record) {
        var (known, now) = penumbra.AssignedTo(index);
        if(!known) return;
        if(now == record.Assigned) {
            var code = penumbra.Assign(index, record.Previous);
            if(code == 2 && record.Previous != null) code = penumbra.Assign(index, null);   // (that collection deleted since)
            if(code is not (0 or 1)) { Log.Warning($"[actor] \"{new Someone(record.Name, "an actor")}\" couldn't be given its collection back ({code})"); return; }
        }
        settings.ActorAssignments.Remove(record);
        save();
    }

    /// <summary>Every assignment no other character's name holds (ours, Plappy's, Instant Edit's), taken back - through an
    /// actor of ours about to go, or just made: Penumbra finds a name only by a character called that, so it takes each
    /// name (and world) for a moment. Its own name is the caller's to put back.</summary>
    /// <param name="rename">Gives the character at an address a name of its own. False: it couldn't.</param>
    internal unsafe void TakeBack(ActorOne through, Func<nint, string, bool> rename) {
        if(through.Name.Length == 0 || settings.ActorAssignments.Count == 0) return;   // (no name of its own: a copy of yours, tied to you)
        if(!through.Own.There) return;
        var obj = ObjectAt(through.Address);
        if(obj == null) return;
        foreach(var record in settings.ActorAssignments.ToArray()) {
            try {
                if(Objects.Any(o => o.Address != through.Address && string.Equals(o.Name.TextValue, record.Name, StringComparison.OrdinalIgnoreCase))) continue;
                if(!rename(through.Address, record.Name)) continue;
                ((CharacterStruct*)obj)->HomeWorld = record.World;
                if(penumbra.IsOwn(obj->ObjectIndex)) GiveBack(obj->ObjectIndex, record);
            } catch(Exception ex) { Log.Warning($"[actor] Penumbra couldn't take an assignment back: {ex}"); }
        }
    }

    /// <summary>A record for your own name (an alt called as a preset, logged into since): given back through yourself.</summary>
    internal void TakeBackOwn() {
        if(settings.ActorAssignments.Count == 0 || clock() < takeBackOwnNext) return;
        takeBackOwnNext = clock() + 5;
        if(Objects.LocalPlayer is not { } self) return;
        var record = settings.ActorAssignments.FirstOrDefault(a => a.World == self.HomeWorld.RowId && string.Equals(a.Name, self.Name.TextValue, StringComparison.OrdinalIgnoreCase));
        if(record == null) return;
        try { GiveBack(self.ObjectIndex, record); }
        catch(Exception ex) { Log.Warning($"[actor] Penumbra couldn't take an assignment back: {ex}"); }
    }
}
