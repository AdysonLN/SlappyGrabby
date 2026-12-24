using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SlappyProps;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// A camera's flash: a model of its own, a stand-in as the props are. (Smoke, bubbles, a pour: RpSmoke.cs, RpPour.cs.)
public sealed partial class Plugin {
    private readonly Dictionary<(nint Who, nint Slot), RpItem> rpEffectStands = new();
    private readonly Part[] rpEffectParts = new Part[16];

    /// <summary>(The bone update) what the scene has going, shown.</summary>
    private unsafe void RpEffects(PropScene scene) {
        var stands = new Dictionary<(nint Who, nint Slot), Effect>();
        foreach(var effect in scene.Effects) {
            var owner = scene.Props.TryGetValue(effect.Key.Item, out var prop) ? (nint)prop.Owner : 0;
            if(owner == 0) continue;
            if(effect.Key.Channel == "mesh") stands[(owner, RpFlashSlot)] = effect;
        }
        foreach(var item in rpItems.Values) {
            var who = (nint)item.P.Owner;
            if(LeashActorOf(who, RpFlashSlot) != 0) rpEffectStands.TryAdd((who, RpFlashSlot), new RpItem { P = null! });
        }
        foreach(var (key, stand) in rpEffectStands.ToArray()) {
            if(!ObjectAlive(key.Who)) { rpEffectStands.Remove(key); continue; }
            RpMesh(key.Who, key.Slot, "rp_flash", stand, stands.TryGetValue(key, out var effect) ? effect : null);
        }
    }

    private unsafe void RpMesh(nint holder, nint slot, string type, RpItem stand, Effect? effect) {
        var actor = LeashActorOf(holder, slot);
        if(actor == 0) return;
        var draw = ((GameObjectStruct*)actor)->DrawObject;
        if(effect is { } e && rpRigs is { } rigs && rigs.TryGetValue(type, out var rig)) {
            if(rig.Sample(rpEffectParts, e.AgeSeconds) && RpPutBones(stand, actor, rig, rpEffectParts, e.Cue.Position, e.Cue.Turn, e.Cue.Scale)) return;
        }
        if(draw != null && draw->IsVisible) draw->IsVisible = false;
    }

    private void RpEffectsClear() {
        rpEffectStands.Clear();
        RpSmokeClear();
    }

    /// <summary>(Unloading) nothing of theirs left behind.</summary>
    private void RpDispose() => RpClear();
}
