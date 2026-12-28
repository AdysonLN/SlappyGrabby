using System;
using System.Numerics;
using SceneLight = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Light;   // (made and taken away by OwnObjects)
using RenderShape = FFXIVClientStructs.FFXIV.Client.Graphics.Render.LightShape;

namespace GrabbySlappy;

// The phone's light: a light only you see (made on your own game, nothing sent), on the phone while its camera's up -
// your face lit in a selfie like a phone screen / ring light (Back: like its flash, lighting what's in front). Made with
// the game's own light maker (FFXIVClientStructs' Light.Create and its named fields), set up as Brio sets up the lights
// it spawns (GPL-3);
// moved with the phone every frame; removed when the camera's down ("Me" or put away - between areas and in gpose too)
// and when the plugin unloads.
internal sealed class PhoneLight(Settings config, OwnObjects ownObjects) {
    private readonly Retry rest = new();
    private nint made;
    internal bool Lit => made != 0;
    /// <summary>It couldn't be made: left out for a while.</summary>
    internal bool Rests => rest.Rests(clock.Elapsed.TotalSeconds);

    /// <summary>(UI, every frame the phone's camera is up) The light out in front of the lens, toward what it looks at.</summary>
    /// <param name="size">Yours.</param>
    internal unsafe void Place(Vector3 toward, float size) {
        if(!config.PhoneLight || !CameraPosition(out var lens)) { Off(); return; }
        if(made == 0 && !Make()) return;
        try {
            if(!OwnObjects.LightThere(made)) { made = 0; return; }   // (the game cleared it)
            var light = (SceneLight*)made;
            var scale = MathF.Max(size, 0.1f);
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
            Off();   // (not left standing there: the next try makes another)
            Failed("an error", ex);
        }
    }

    private void Failed(string what, Exception? ex = null) => Log.Warning($"[phone] light: {new OurText(what)} {ex} - left out for {rest.Failed(clock.Elapsed.TotalSeconds):0} s");

    private unsafe bool Make() {
        // (unloading: nothing would take it away any more)
        if(ownObjects.AllGoing || Rests) return false;
        try {
            made = ownObjects.MakeLight(RenderShape.PointLight);
            var light = (SceneLight*)made;
            if(light == null) { Failed("the game made none"); return false; }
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
            Off();
            Failed("an error", ex);
            return false;
        }
    }

    /// <summary>Out in the next tick, gone a moment later - never in the middle of a frame that may be drawn with it.</summary>
    internal void Off() {
        if(made == 0) return;
        ownObjects.LetGoOfLight(made);
        made = 0;
        Log.Debug("[phone] light off");
    }
}
