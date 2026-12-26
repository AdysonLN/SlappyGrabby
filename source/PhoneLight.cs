using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using SceneLight = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Light;   // (made and taken away by OwnObjects)
using RenderShape = FFXIVClientStructs.FFXIV.Client.Graphics.Render.LightShape;

namespace GrabbySlappy;

// The phone's light: a light only you see (made on your own game, nothing sent), on the phone while its camera's up -
// your face lit in a selfie like a phone screen / ring light (Back: like its flash, lighting what's in front). Made with
// the game's own light maker (FFXIVClientStructs' Light.Create and its named fields), set up as Brio sets up the lights
// it spawns (GPL-3);
// moved with the phone every frame; removed when the camera's down ("Me" or put away - between areas and in gpose too)
// and when the plugin unloads.
public sealed partial class Plugin {
    private readonly Retry phoneLightRest = new();
    private nint phoneLight;
    private bool PhoneLit => phoneLight != 0;

    /// <summary>(UI, every frame the phone's camera is up) The light out in front of the lens, toward what it looks at.</summary>
    private unsafe void PlacePhoneLight(Vector3 toward) {
        if(!config.PhoneLight || !CameraAt(out var lens)) { RemovePhoneLight(); return; }
        if(phoneLight == 0 && !MakePhoneLight()) return;
        try {
            if(!OwnObjects.LightThere(phoneLight)) { phoneLight = 0; return; }   // (the game cleared it)
            var light = (SceneLight*)phoneLight;
            var scale = MathF.Max(myBodyScale, 0.1f);
            // (a little out from the lens toward the face - the phone's screen; not on the hand holding it)
            var at = lens + SafeNormal(toward, Vector3.UnitZ) * Math.Clamp(config.PhoneLightOut, 0f, 0.5f) * scale;
            if(!float.IsFinite(at.X) || !float.IsFinite(at.Y) || !float.IsFinite(at.Z)) return;
            light->Position = at;
            var render = light->RenderLight;
            if(render != null) {
                var colour = config.PhoneLightColour * MathF.Max(config.PhoneLightBrightness, 0f) * 4f;
                *(Vector4*)((byte*)render + 0x28) = new Vector4(colour, 1f);   // (its colour x brightness: ClientStructs' own field there isn't public)
                render->Range = Math.Clamp(config.PhoneLightRange, 0.1f, 10f) * scale;
            }
            light->UpdateRender();
            light->UpdateCulling();
            light->UpdateMaterials();
        } catch(Exception ex) {
            RemovePhoneLight();   // (not left standing there: the next try makes another)
            PhoneLightFailed("an error", ex);
        }
    }

    private void PhoneLightFailed(string what, Exception? ex = null) => Log.Warning($"[phone] light: {new OurText(what)} {ex} - left out for {phoneLightRest.Failed(clock.Elapsed.TotalSeconds):0} s");

    internal static unsafe bool CameraAt(out Vector3 at) {
        at = default;
        var manager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager.Instance();
        if(manager == null || manager->CurrentCamera == null) return false;
        at = (Vector3)((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)manager->CurrentCamera)->Position;
        return float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z);
    }

    private unsafe bool MakePhoneLight() {
        // (unloading: nothing would take it away any more)
        if(ownObjects.AllGoing || phoneLightRest.Rests(clock.Elapsed.TotalSeconds)) return false;
        try {
            phoneLight = ownObjects.MakeLight(RenderShape.PointLight);
            var light = (SceneLight*)phoneLight;
            if(light == null) { PhoneLightFailed("the game made none"); return false; }
            var render = light->RenderLight;
            if(render != null) {
                render->LightShape = RenderShape.PointLight;
                *(nint*)&render->Transform = (nint)(&light->Position);
                render->LightFlags = FFXIVClientStructs.FFXIV.Client.Graphics.Render.LightFlags.SpecularHighlights;   // (no shadows of its own)
                render->FalloffType = (FFXIVClientStructs.FFXIV.Client.Graphics.Render.LightFalloffType)1;
                render->FalloffFactor = 1f;
                render->ShadowPlaneNear = 0.01f;
                render->ShadowPlaneFar = 17f;
                render->CharacterShadowRange = 0f;
            }
            Log.Debug("[phone] light on");
            return true;
        } catch(Exception ex) {
            RemovePhoneLight();
            PhoneLightFailed("an error", ex);
            return false;
        }
    }

    /// <summary>Out in the next tick, gone a moment later - never in the middle of a frame that may be drawn with it.</summary>
    private void RemovePhoneLight() {
        if(phoneLight == 0) return;
        ownObjects.LetGoOfLight(phoneLight);
        phoneLight = 0;
        Log.Debug("[phone] light off");
    }
}
