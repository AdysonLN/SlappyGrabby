using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using SlappyProps;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The props' effects. The camera's flash, and a breathed-out cloud: models of their own, stand-ins as the props are. Smoke, a
// pour's stream, bubbles (and a better cloud): the game's own kind of effect - made and let go of by the game's functions, a
// thing a wrong step in crashes it. So those are a switch of their own, off to begin with; and the first ones each time the
// plugin's loaded are noted down before they're made: noted still the next time, the game went with them, and they're off.
public sealed partial class Plugin {
    private readonly Dictionary<FxKey, nint> rpEffects = new();
    private readonly RpItem rpFlashStand = new() { P = null! }, rpCloudStand = new() { P = null! };
    private readonly Part[] rpEffectParts = new Part[16];
    private bool rpEffectFiles, rpEffectsBroken;
    private double rpEffectsTryingSince = -1;
    private const string RpEffectTag = "GrabbySlappy RP effects";

    private static string RpTryingFile => Path.Combine(Interface.GetPluginConfigDirectory(), "rp_effects_trying");

    /// <summary>(As the plugin loads) the native effects off again if the game went down with the first of them.</summary>
    private void RpEffectsCheck() {
        try {
            if(!File.Exists(RpTryingFile)) return;
            File.Delete(RpTryingFile);
            if(!mainConfig.RpNativeEffects) return;
            mainConfig.RpNativeEffects = false;
            Save();
            Chat.Print("[Slappy & Grabby] RP Props: smoke, pour and bubble effects are off again - the game closed right after they were first shown.");
        } catch(Exception ex) { Log.Warning($"[props] {ex.Message}"); }
    }

    /// <summary>(The bone update) what the scene has going, shown.</summary>
    private unsafe void RpEffects(PropScene scene) {
        var me = SelfActor()?.Address ?? 0;
        Effect? flash = null, cloud = null;
        var seen = new HashSet<FxKey>();
        foreach(var effect in scene.Effects) {
            var owner = scene.Props.TryGetValue(effect.Key.Item, out var prop) ? (nint)prop.Owner : 0;
            if(effect.Key.Channel == "mesh") { if(owner == me) flash = effect; continue; }
            if(config.RpNativeEffects && !rpEffectsBroken) { seen.Add(effect.Key); RpNative(effect); }
            else if(effect.Key.Channel == "exhale" && owner == me) cloud = effect;
        }
        foreach(var key in rpEffects.Keys.Where(k => !seen.Contains(k)).ToArray()) RpRelease(key);
        if(me == 0) return;
        RpMesh(me, RpFlashSlot, "rp_flash", rpFlashStand, flash, false);
        RpMesh(me, RpCloudSlot, "rp_vapor", rpCloudStand, cloud, true);
        // (gone on a while with the first of them: nothing's wrong with them)
        if(rpEffectsTryingSince >= 0 && clock.Elapsed.TotalSeconds - rpEffectsTryingSince > 6) {
            rpEffectsTryingSince = double.PositiveInfinity;
            try { File.Delete(RpTryingFile); } catch(Exception) { }
        }
    }

    private unsafe void RpMesh(nint holder, nint slot, string type, RpItem stand, Effect? effect, bool upright) {
        var actor = LeashActorOf(holder, slot);
        if(actor == 0) return;
        var draw = ((GameObjectStruct*)actor)->DrawObject;
        if(effect is { } e && rpRigs is { } rigs && rigs.TryGetValue(type, out var rig) && rig.Sample(rpEffectParts, e.AgeSeconds) &&
           RpPutBones(stand, actor, rig, rpEffectParts, e.Cue.Position, upright ? PropScene.Upright : e.Cue.Turn, e.Cue.Scale)) return;
        if(draw != null && draw->IsVisible) draw->IsVisible = false;
    }

    /// <summary>The effects' files known to the game by their own paths - nothing of the game's own replaced.</summary>
    private bool RpEffectFilesReady() {
        if(rpEffectFiles) return true;
        var root = Path.Combine(rpFolder, "vfx");
        var paths = new Dictionary<string, string>();
        foreach(var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) paths["vfx/" + Path.GetRelativePath(root, file).Replace('\\', '/')] = file;
        var added = PenumbraFunc<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5", RpEffectTag, paths, string.Empty, 99);
        if(added != 0) throw new InvalidOperationException($"Penumbra didn't take their files ({added})");
        return rpEffectFiles = true;
    }

    private unsafe void RpNative(Effect effect) {
        try {
            if(!rpEffects.TryGetValue(effect.Key, out var at)) {
                if(effect.AgeSeconds > .3f || effect.Cue.Path is not { Length: > 0 } path || rpEffects.Count >= 24 || !RpEffectFilesReady()) return;
                if(rpEffectsTryingSince < 0) {
                    File.WriteAllText(RpTryingFile, "made as the first effect is; gone once it's gone well");
                    rpEffectsTryingSince = clock.Elapsed.TotalSeconds;
                }
                var made = VfxObject.Create(path, "Client.System.Scheduler.Instance.VfxObject");
                rpEffects[effect.Key] = (nint)made;
                if(made == null) return;
                RpMoveEffect(made, effect.Cue);
                made->Update(0f, -1);   // (set going)
                return;
            }
            if(at != 0) RpMoveEffect((VfxObject*)at, effect.Cue);
        } catch(Exception ex) {
            rpEffectsBroken = true;
            Log.Warning($"[props] effects off till a reload: {ex.Message}");
        }
    }

    private static unsafe void RpMoveEffect(VfxObject* vfx, Cue cue) {
        vfx->Position = cue.Position;
        vfx->Rotation = cue.Turn;
        vfx->Scale = new Vector3(cue.Scale);
        vfx->ObjectFlags |= 2;   // (moved: taken up as it's drawn next)
    }

    private unsafe void RpRelease(FxKey key) {
        if(!rpEffects.Remove(key, out var at) || at == 0) return;
        var vfx = (VfxObject*)at;
        vfx->CleanupRender();
        vfx->Dtor(1);
    }

    private void RpEffectsClear() {
        foreach(var key in rpEffects.Keys.ToArray()) try { RpRelease(key); } catch(Exception ex) { Log.Warning($"[props] {ex.Message}"); }
        rpEffects.Clear();
    }

    /// <summary>(Unloading) nothing of theirs left behind.</summary>
    private void RpDispose() {
        RpClear();
        if(rpEffectsTryingSince >= 0) try { File.Delete(RpTryingFile); } catch(Exception) { }
        if(rpEffectFiles) try { PenumbraFunc<string, int, int>("Penumbra.RemoveTemporaryModAll.V5", RpEffectTag, 99); } catch(Exception) { }
        rpEffectFiles = false;
    }
}
