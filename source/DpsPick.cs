using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

/// <summary>Clicking a spot on a body, and showing where it is and which way in.</summary>
internal sealed class DpsPick(Scene scene, HoleSpots holeSpots, Func<nint, string> actorName,
    Func<nint, SkinCloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)>, bool> skinPoints, Action save, Action<nint> rebuildStyle) {
    /// <summary>(The settings) which spots' markers to show: the ones whose settings are open there - told every frame
    /// they are, used the frame after.</summary>
    private int dpsShowMask;

    // setting a spot up
    private int dpsPicking = -1;
    private nint dpsPickActor;          // (GPose: whose spot's being clicked...)
    private Settings? dpsPickSettings;  // (...and into whose settings)
    private bool dpsMouseWas;
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> dpsScratch = new();

    internal bool Picking(int which) => dpsPicking == which;
    internal void Cancel() => dpsPicking = -1;
    internal void Toggle(int which, nint actor, Settings settings) {
        dpsPicking = Picking(which) ? -1 : which;
        dpsPickActor = actor;
        dpsPickSettings = settings;
    }

    internal void Show(int which) => dpsShowMask |= 1 << which;

    internal int TakeMarkers(bool small) {
        // (your spots' markers: only while their settings are open in the DPS tab - or one's being clicked)
        var show = small ? 0 : dpsShowMask | (dpsPicking is >= 0 and <= 2 ? 1 << dpsPicking : 0);
        dpsShowMask = 0;
        return show;
    }

    /// <summary>Setting one of your spots up: the dot under the mouse on your own body, a click keeps it. True: the
    /// mouse is this's (no grab starts under it).</summary>
    internal unsafe bool UpdateDpsPick(Settings mainConfig) {
        if(dpsPicking is < 0 or > 2 || (SelfLalafell && !Client.IsGPosing)) { dpsPicking = -1; dpsMouseWas = true; return false; }
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var pressed = down && !dpsMouseWas;
        dpsMouseWas = down;
        // (whose: yours - in GPose, the actor picked when it was asked for, into its own settings there; out of it, an
        // actor of your own picked the same way)
        var gpose = Client.IsGPosing || (scene.IsActor(dpsPickActor) && dpsPickSettings != null);
        var whoAt = gpose ? dpsPickActor : Objects.LocalPlayer?.Address ?? 0;
        if(whoAt == 0 || !ObjectAlive(whoAt) || (gpose && (dpsPickSettings == null || DrawnLalafell(whoAt))) || KeyDown(VirtualKey.ESCAPE)) { dpsPicking = -1; return false; }
        var spots = gpose ? dpsPickSettings! : mainConfig;
        var which = dpsPicking;
        var io = ImGui.GetIO();
        var draw = ImGui.GetForegroundDrawList();
        var mouse = ImGui.GetMousePos();
        var hint = gpose && whoAt != (SelfActor()?.Address ?? 0) ? $"Click the {DpsNames[which]} on {actorName(whoAt)} (Esc to cancel)" : $"Click your {DpsNames[which]} on your character (Esc to cancel)";
        draw.AddText(mouse + new Vector2(18, 8) + new Vector2(1, 1), 0xE0000000, hint);
        draw.AddText(mouse + new Vector2(18, 8), 0xFFFFFFFF, hint);
        if(io.WantCaptureMouse) return true;   // (over a window: its own)
        var pose = Pose(whoAt, out _);
        if(pose == null || !Root(whoAt, out var rootAt, out var rootTurn, out var rootScale) || !CameraPosition(out var camera)) return true;
        if(!Read(pose, BoneIndex(HandBody(whoAt), pose, DpsBone(which)), out var boneAt, out var boneTurn)) return true;
        Vector3 ToWorld(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        (Vector3 Model, Vector3 Normal)? pick = null;
        // the skin under the mouse - of the layer nearest the camera, the point nearest the mouse
        RequestSkin(whoAt);
        if(Skin(whoAt) is { } cloud && skinPoints(whoAt, cloud, dpsScratch)) {
            var wide = 26 * UiScale;
            var nearest = float.MaxValue;
            var candidates = new List<(int Index, float Depth, float Distance)>();
            for(var i = 0; i < dpsScratch.Count; i++) {
                var world = ToWorld(dpsScratch[i].Model);
                if(!GameGui.WorldToScreen(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide) continue;
                var depth = Vector3.Distance(camera, world);
                nearest = MathF.Min(nearest, depth);
                candidates.Add((i, depth, distance));
            }
            var best = float.MaxValue;
            foreach(var c in candidates)
                if(c.Depth <= nearest + 0.035f && c.Distance < best) { best = c.Distance; pick = (dpsScratch[c.Index].Model, dpsScratch[c.Index].Normal); }
        }
        // the mouth (no body skin there): on the front of the face, where the mouse is over it
        if(pick == null && which == 2) {
            var centre = boneAt + Vector3.UnitZ * 0.085f;
            var spot = centre;
            for(var pass = 0; pass < 3; pass++) {
                const float step = 0.03f;
                if(!GameGui.WorldToScreen(ToWorld(spot), out var s0) || !GameGui.WorldToScreen(ToWorld(spot + Vector3.UnitX * step), out var sx) ||
                   !GameGui.WorldToScreen(ToWorld(spot + Vector3.UnitY * step), out var sy)) { spot = centre; break; }
                Vector2 ax = (sx - s0) / step, ay = (sy - s0) / step, need = mouse - s0;
                var det = ax.X * ay.Y - ax.Y * ay.X;
                if(MathF.Abs(det) < 1e-3f) break;
                spot += Vector3.UnitX * ((need.X * ay.Y - need.Y * ay.X) / det) + Vector3.UnitY * ((ax.X * need.Y - ax.Y * need.X) / det);
            }
            if(Vector3.Distance(spot, centre) < 0.14f) pick = (spot, Vector3.UnitZ);
        }
        if(pick is not { } hit) return true;
        if(GameGui.WorldToScreen(ToWorld(hit.Model), out var dot)) {
            draw.AddCircleFilled(dot, 5 * UiScale, 0xE0FFFFFF);
            draw.AddCircle(dot, 5 * UiScale, 0xC0000000, 16, 1.5f);
        }
        if(pressed) {
            // kept against its bone: the place, and the way in (into the skin there)
            var undo = Quaternion.Inverse(boneTurn);
            var hole = HoleIn(spots, which);
            hole.At = Vector3.Transform(hit.Model - boneAt, undo);
            hole.Way = SafeNormal(Vector3.Transform(-hit.Normal, undo), -Vector3.UnitZ);
            hole.Set = true;
            save();
            dpsPicking = -1;
            if(gpose && spots != mainConfig && dpsPickActor != 0) rebuildStyle(dpsPickActor);
            Say(gpose && whoAt != (SelfActor()?.Address ?? 0) ? $"[Slappy & Grabby] {actorName(whoAt)}'s {DpsNames[which]} position set ({(Client.IsGPosing ? "GPose only" : "until actor is removed")})." : $"[Slappy & Grabby] Your {DpsNames[which]} position is set.");
        }
        return true;
    }

    /// <summary>Your spots shown on you: a dot each, and a line the way in.</summary>
    internal void DrawDpsMarkers(nint self, int which, Settings spots) {
        if(self == 0) return;
        var draw = ImGui.GetForegroundDrawList();
        for(var i = 0; i < 3; i++)
            if((which & (1 << i)) != 0 && HoleIn(spots, i) is { Set: true } hole) DrawDpsMarker(draw, self, i, hole);
    }

    private static readonly uint[] DpsMarkerColours = { 0xFFB080FF, 0xFF60C0FF, 0xFFFFC060, 0xFF80FFB0 };   // (the last: the breasts')

    /// <summary>One spot shown on someone.</summary>
    internal void DrawDpsMarker(ImDrawListPtr draw, nint who, int which, DpsHole hole) {
        if(!holeSpots.World(who, which, hole, out var at, out _, out var mid, out var inside)) return;
        var colour = DpsMarkerColours[Math.Min(which, 3)];
        // (each point on its own: in front of the camera is enough - zoomed in close, one off the edge of the screen
        // or behind the camera leaves the others drawn)
        bool Seen(Vector3 world, out Vector2 screen) => GameGui.WorldToScreen(world, out screen, out _) && float.IsFinite(screen.X + screen.Y);
        var aSeen = Seen(at, out var a);
        var mSeen = Seen(mid, out var m);
        var bSeen = Seen(inside, out var b);
        // (the spot, the line in by the point between - a small dot - and, a ring, where inside the body it heads for)
        if(aSeen && mSeen) draw.AddLine(a, m, colour, 2f);
        if(mSeen && bSeen) draw.AddLine(m, b, colour, 2f);
        if(mSeen) { draw.AddCircleFilled(m, 4.5f * UiScale, colour); draw.AddCircle(m, 4.5f * UiScale, 0xFF000000, 12, 1.5f); }
        if(bSeen) draw.AddCircle(b, 5 * UiScale, colour, 16, 2f);
        if(aSeen) draw.AddCircleFilled(a, 4 * UiScale, colour);
        // (named: the start - the opening; the middle - as deep as it goes; the end - where it heads for)
        void Name(Vector2 p, string text) { draw.AddText(p + new Vector2(8, -7) + new Vector2(1, 1), 0xE0000000, text); draw.AddText(p + new Vector2(8, -7), colour, text); }
        if(aSeen) Name(a, $"{DpsNames[which]}: start");
        if(mSeen) Name(m, "middle");
        if(bSeen) Name(b, "end");
    }
}
