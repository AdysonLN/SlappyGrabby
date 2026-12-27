using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace GrabbySlappy;

/// <summary>Of the skin near the mouse, the nearest point on the front layer across all the bodies.</summary>
internal sealed class SkinSpotPicker(CreatureSkins creatures, SkinSpotPicker.Points skinPoints) {
    internal delegate bool Points(nint actor, SkinCloud cloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> output,
        ZoneKind? only = null, ZoneKind? also = null, List<SkinVertex>? which = null, Func<SkinVertex, bool>? keep = null);

    internal enum Part { Body, Clamps, Minion }
    internal readonly record struct Hit(nint Actor, LeashLine? Line, Vector2 Dot, Vector3 Rest, SkinCloud? Cloud, SkinVertex? Vertex);
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> points = new();
    private readonly List<SkinVertex> which = new();
    private readonly List<(Vector3 World, Vector3 Normal, int Index)> minion = new();
    private readonly List<(Hit Hit, float Depth, float Distance)> candidates = new();
    private Vector2 mouse;
    private Vector3 camera;
    private float radius, layer, nearest;

    internal Hit? Pick(Part part, List<(nint Actor, LeashLine? Line)> targets, LeashLine? dragging, Vector2 mouse, Vector3 camera, float scale) {
        Begin(part, mouse, camera, scale);
        foreach(var (actor, line) in targets) {
            if(part == Part.Minion) {
                if(creatures.CreatureSkin(actor) is not { } pet || !creatures.CreaturePointsNow(actor, pet, minion)) continue;
                foreach(var (world, _, index) in minion) Offer(actor, line, world, pet.Points[index].Spot, null, null);
                continue;
            }
            // A body clip searches only its own line. Clamps and minions can be hidden behind another line.
            if(part == Part.Body && dragging != null && line != dragging) continue;
            if(part == Part.Body || line == null) {
                if(BodyUnderMouse(actor, mouse) > (part == Part.Body ? 1.6f : 1.5f)) continue;
            }
            RequestSkin(actor);
            if(Skin(actor) is not { } cloud || !Root(actor, out var at, out var turn, out var size)) continue;
            if(!skinPoints(actor, cloud, points, only: part == Part.Clamps ? ZoneKind.Breasts : null, which: which,
                keep: part == Part.Body ? static v => v.Kind != ZoneKind.Hand : null)) continue;
            for(var i = 0; i < points.Count; i++) {
                var world = at + Vector3.Transform(points[i].Model * size, turn);
                Offer(actor, line, world, which[i].Rest, cloud, which[i]);
            }
            which.Clear();
        }
        return Best(dragging);
    }

    private void Begin(Part part, Vector2 mouse, Vector3 camera, float scale) {
        this.mouse = mouse;
        this.camera = camera;
        radius = (part == Part.Clamps ? 40 : 30) * scale;
        layer = part == Part.Minion ? 0.03f : 0.035f;
        nearest = float.MaxValue;
        candidates.Clear();
    }

    private void Offer(nint actor, LeashLine? line, Vector3 world, Vector3 rest, SkinCloud? cloud, SkinVertex? vertex) {
        if(!GameGui.WorldToScreen(world, out var dot)) return;
        var distance = Vector2.Distance(mouse, dot);
        if(distance >= radius) return;
        var depth = Vector3.Distance(camera, world);
        nearest = MathF.Min(nearest, depth);
        candidates.Add((new(actor, line, dot, rest, cloud, vertex), depth, distance));
    }

    private Hit? Best(LeashLine? dragging) {
        Hit? pick = null;
        var best = float.MaxValue;
        foreach(var c in candidates)
            if(c.Depth <= nearest + layer && c.Distance < best) { best = c.Distance; pick = c.Hit; }
        candidates.Clear();   // (don't keep a skin past the pick)
        return dragging == null || pick?.Line == dragging ? pick : null;
    }
}

// Where a leash is clipped on a player: anywhere on their skin, as on a minion. Ctrl held over someone on your leash (a
// chain / leather / thin / retractable one): a little dot on their skin under the mouse - click, or hold and drag it
// about: the clip goes there. Ctrl + the mouse wheel then: the clip further out of the skin / in closer. Kept as a spot
// on the skin (its rest-pose place), so it stays on it as they move - and the others in sync see it there too.
internal sealed partial class LeashMouse {
    private readonly List<LeashLine> spotLines = new();
    private readonly List<(nint Actor, LeashLine? Line)> spotTargets = new();
    private LeashLine? spotDragging;
    private bool spotWheelHover;   // (this frame: Ctrl over one whose clip has a spot of its own - the wheel's the clip's)

    private List<(nint Actor, LeashLine? Line)> SpotTargets() {
        spotTargets.Clear();
        foreach(var line in spotLines) spotTargets.Add((line.Actor, line));
        return spotTargets;
    }

    private static void DrawClipDot(Vector2 dot) {
        var draw = ImGui.GetForegroundDrawList();
        var r = 4.5f * UiScale;
        draw.AddCircleFilled(dot, r, 0xE0FFFFFF);
        draw.AddCircle(dot, r, 0xC0000000, 16, 1.5f);
    }

    /// <summary>Ctrl over a player on your leash: the dot on their skin under the mouse - a click / drag puts the clip
    /// there; the wheel (once it has a spot of its own) moves it out of the skin / in closer. True: the mouse is this's.</summary>
    private unsafe bool UpdateLeashSpot(bool grabOverlayUp) {
        spotWheelHover = false;
        var lines = spotLines;
        lines.Clear();
        // (GPose: the ones put between two there - not your own from outside it)
        if(Client.IsGPosing) { foreach(var (_, line) in leashes.Posed) if(Leashes.ThroatType(TypePart(line.Skin)) && ObjectAlive(line.Actor)) lines.Add(line); }
        else foreach(var line in leashes.Mine) if(Leashes.ThroatType(TypePart(line.Skin)) && !IsCompanion(line.Actor) && ObjectAlive(line.Actor)) lines.Add(line);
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
        // Ctrl + the wheel anywhere over one whose clip has a spot of its own: the clip further out of the skin / in
        // closer - and how far out it is now, by the mouse (without a spot, the wheel's still the leash's length)
        foreach(var line in lines) {
            if(line.SpotRest == null || BodyUnderMouse(line.Actor, mouse) > 1.6f) continue;
            spotWheelHover = true;   // (the camera's zoom kept by the leash's wheel code)
            if(io.MouseWheel == 0) cameraZoom.Keep();
            if(io.MouseWheel != 0) {
                Leashes.WheelClip(line, io.MouseWheel);
                cameraZoom.Turned();
            }
            var label = $"{NameOf(line.Actor)}'s clip: {line.SpotOut * 100:0} cm out  (Ctrl + wheel)";
            var labelAt = mouse + new Vector2(16, -18) * UiScale;
            ImGui.GetForegroundDrawList().AddText(labelAt + new Vector2(1, 1), 0xE0000000, label);
            ImGui.GetForegroundDrawList().AddText(labelAt, 0xFFFFFFFF, label);
            if(io.MouseWheel != 0) return true;
            break;
        }
        var pick = spots.Pick(SkinSpotPicker.Part.Body, SpotTargets(), spotDragging, mouse, camera, UiScale);
        if(pick is not { Line: { } on } hit) return spotDragging != null;
        if(pressed) spotDragging = on;
        if(spotDragging == on) Leashes.PlaceClip(on, hit.Rest);   // (dragged: the clip follows the dot)
        DrawClipDot(hit.Dot);
        return pressed || spotDragging != null;
    }
}
