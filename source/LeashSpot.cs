using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace GrabbySlappy;

// Where a leash is clipped on a player: anywhere on their skin, as on a minion. Ctrl held over someone on your leash (a
// chain / leather / thin / retractable one): a little dot on their skin under the mouse - click, or hold and drag it
// about: the clip goes there. Ctrl + the mouse wheel then: the clip further out of the skin / in closer. Kept as a spot
// on the skin (its rest-pose place), so it stays on it as they move - and the others in sync see it there too.
public sealed partial class Plugin {
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> spotScratch = new();
    private readonly List<SkinVertex> spotWhich = new();
    private LeashLine? spotDragging;
    private bool spotMouseWas;
    private bool spotWheelHover;   // (this frame: Ctrl over one whose clip has a spot of its own - the wheel's the clip's)

    /// <summary>Ctrl over a player on your leash: the dot on their skin under the mouse - a click / drag puts the clip
    /// there; the wheel (once it has a spot of its own) moves it out of the skin / in closer. True: the mouse is this's.</summary>
    private unsafe bool UpdateLeashSpot() {
        spotWheelHover = false;
        var down = GameInFront() && (GetAsyncKeyState(0x01) & 0x8000) != 0;   // (a click in another window isn't one here)
        var pressed = down && !spotMouseWas;
        spotMouseWas = down;
        var lines = new List<LeashLine>();
        // (GPose: the ones put between two there - not your own from outside it)
        if(Client.IsGPosing) { foreach(var (_, line) in poseLeashes) if(ThroatType(TypePart(line.Skin)) && ObjectAlive(line.Actor)) lines.Add(line); }
        else foreach(var line in leashLines) if(ThroatType(TypePart(line.Skin)) && !IsCompanion(line.Actor) && ObjectAlive(line.Actor)) lines.Add(line);
        var io = ImGui.GetIO();
        var ctrl = io.KeyCtrl || (GetAsyncKeyState(0x11) & 0x8000) != 0;
        // (let go, Ctrl up, or the leash gone: the clip stays where it was put)
        if(spotDragging != null && (!down || !ctrl || !lines.Contains(spotDragging))) {
            if(lines.Contains(spotDragging) && spotDragging.SpotRest is { } placed && leashPoints.LeashSpotNow(spotDragging.Actor, placed, spotDragging.SpotOut, out var clipAt, out _))
                soundPlayer.Play("clip_click", clipAt, 0.6f, 0.75f);
            spotDragging = null;
            return down;   // (the button still down: not a grab starting under it)
        }
        if(lines.Count == 0 || !ctrl || keys.Typing || Objects.LocalPlayer is null) return false;
        if(io.WantCaptureMouse && !grabOverlayUp) return false;   // (over a window - not our own see-through one, up while Ctrl's held)
        if(!CameraPosition(out var camera)) return false;
        var mouse = ImGui.GetMousePos();
        var wide = 30 * UiScale;
        // Ctrl + the wheel anywhere over one whose clip has a spot of its own: the clip further out of the skin / in
        // closer - and how far out it is now, by the mouse (without a spot, the wheel's still the leash's length)
        foreach(var line in lines) {
            if(line.SpotRest == null || BodyUnderMouse(line.Actor, mouse) > 1.6f) continue;
            spotWheelHover = true;   // (the camera's zoom kept by the leash's wheel code)
            if(io.MouseWheel == 0) cameraZoom.Keep();
            if(io.MouseWheel != 0) {
                line.SpotOut = Math.Clamp(line.SpotOut + MathF.Sign(io.MouseWheel) * 0.01f, -0.3f, 0.3f);
                cameraZoom.Turned();
            }
            var label = $"{NameOf(line.Actor)}'s clip: {line.SpotOut * 100:0} cm out  (Ctrl + wheel)";
            var labelAt = mouse + new Vector2(16, -18) * UiScale;
            ImGui.GetForegroundDrawList().AddText(labelAt + new Vector2(1, 1), 0xE0000000, label);
            ImGui.GetForegroundDrawList().AddText(labelAt, 0xFFFFFFFF, label);
            if(io.MouseWheel != 0) return true;
            break;
        }
        // their skin points near the mouse - of the front layer (not the far side), the nearest the mouse
        var candidates = new List<(LeashLine Line, SkinVertex V, Vector3 World, float Depth, float Distance)>();
        var nearest = float.MaxValue;
        foreach(var line in lines) {
            if(spotDragging != null && line != spotDragging) continue;   // (dragging: only on theirs)
            if(BodyUnderMouse(line.Actor, mouse) > 1.6f) continue;
            RequestSkin(line.Actor);
            if(Skin(line.Actor) is not { } cloud || !Root(line.Actor, out var at, out var turn, out var scale)) continue;
            if(!SkinPointsNow(line.Actor, cloud, spotScratch, which: spotWhich, keep: v => v.Kind != ZoneKind.Hand)) continue;
            for(var i = 0; i < spotScratch.Count; i++) {
                var world = at + Vector3.Transform(spotScratch[i].Model * scale, turn);
                if(!GameGui.WorldToScreen(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide) continue;
                var depth = Vector3.Distance(camera, world);
                nearest = MathF.Min(nearest, depth);
                candidates.Add((line, spotWhich[i], world, depth, distance));
            }
        }
        (LeashLine Line, SkinVertex V, Vector3 World)? pick = null;
        var best = float.MaxValue;
        foreach(var c in candidates)
            if(c.Depth <= nearest + 0.035f && c.Distance < best) { best = c.Distance; pick = (c.Line, c.V, c.World); }
        if(pick is not { } hit) return spotDragging != null;
        if(pressed) spotDragging = hit.Line;
        if(spotDragging == hit.Line) {
            hit.Line.SpotRest = hit.V.WireRest;   // (dragged: the clip follows the dot)
            hit.Line.Crotch = false;
        }
        if(GameGui.WorldToScreen(hit.World, out var dot)) {
            var draw = ImGui.GetForegroundDrawList();
            var r = 4.5f * UiScale;
            draw.AddCircleFilled(dot, r, 0xE0FFFFFF);
            draw.AddCircle(dot, r, 0xC0000000, 16, 1.5f);
        }
        return pressed || spotDragging != null;
    }
}
