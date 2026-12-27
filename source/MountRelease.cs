using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// On a mount, hand holding and leashes end - for good, not "for now": you on a mount let go of every other player's hand
// and take every leash you hold off; one you hold by the hand (or have on your leash) getting on a mount is let go of /
// unclipped too. (Their own plugin lets go of theirs the same way - each side ends its own.)
internal sealed partial class Leading {
    internal static unsafe bool Mounted(nint actor) {
        if(actor == 0) return false;
        var obj = (GameObjectStruct*)actor;
        return obj->ObjectKind == ObjectKind.Pc && ((CharacterStruct*)actor)->Mount.MountId != 0;
    }

    /// <summary>(UI thread, every frame - UpdateLead) hand holding and leashes ended for whoever's on a mount.</summary>
    private void LetGoOnMounts(nint self) {
        var selfMounted = Mounted(self);
        using var lentEnded = Spare.List(out List<string> ended);
        // (the real one behind a copy of them)
        nint Real(nint actor) => companions.RealOf(actor) is var original and not 0 ? original : actor;
        // (dragging someone by the tail: over too - TailDrag.cs)
        if(grip.Tail() is { } dragging && (selfMounted || Mounted(Real(dragging.Real)))) {
            ended.Add(dragging.Name);
            grip.TailDragStop(string.Empty);
        }

        foreach(var h in hands) {
            if(h is not { Releasing: false } || h.Actor == self || ZoneDef.All[h.Zone].Kind != ZoneKind.Hand) continue;
            var real = Real(h.Actor);
            if(!selfMounted && !Mounted(real)) continue;
            h.LetGo(HandRelease.HandsParted);
            LetGo(h.Actor, real);
            ended.Add(people.Pairs.NameOf(real));
        }
        using var lentLines = Spare.List(leashes.Mine, out var lines);
        foreach(var line in lines) {
            if(IsCompanion(line.Actor)) { if(!selfMounted) continue; }
            else if(!selfMounted && !Mounted(Real(line.Actor))) continue;
            ended.Add(people.Pairs.NameOf(line.Actor));
            leashes.TakeOff(line, quiet: true);
        }
        if(ended.Count == 0) return;
        using var lentNames = Spare.Set(out HashSet<string> unique);
        unique.UnionWith(ended);
        var names = string.Join(", ", unique);
        Say(selfMounted
            ? $"[Slappy & Grabby] You got on a mount - let go of {names}."
            : $"[Slappy & Grabby] {names} got on a mount - let go.");
        Log.Trace("mount", $"let go on a mount ({(selfMounted ? "you" : "them")}): {string.Join(", ", ended)}");
    }
}
