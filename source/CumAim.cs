using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Aimed: the heart's Cum has a second button - click it, then click where it's to go (on someone's skin, yours, the
// floor): you come, and every shot's thrown to land there. On your screen only - nothing of the aim is sent.
public sealed partial class Plugin {
    internal bool cumAiming;
    private bool cumAimMouseWas = true;
    private Vector3 cumAimAt, cumAimLocal;
    private nint cumAimActor;
    private double cumAimUntil = -1;
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> cumAimSkin = new();

    internal void CumAimBegin() { cumAiming = true; cumAimMouseWas = true; }

    /// <summary>Picking where it goes: the skin under the mouse - or the floor. A click: you come, aimed there. True: the mouse is this's.</summary>
    private bool UpdateCumAim() {
        if(!cumAiming) { cumAimMouseWas = true; return false; }
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var pressed = down && !cumAimMouseWas;
        cumAimMouseWas = down;
        if(SelfActor() is not { } self || KeyDown(VirtualKey.ESCAPE) || (GetAsyncKeyState(0x02) & 0x8000) != 0 || ClimaxOn) { cumAiming = false; return false; }
        var me = self.Address;
        var draw = ImGui.GetForegroundDrawList();
        var mouse = ImGui.GetMousePos();
        const string hint = "Click where to aim (Esc: cancel)";
        draw.AddText(mouse + new Vector2(19, 9), 0xE0000000, hint);
        draw.AddText(mouse + new Vector2(18, 8), 0xFFFFFFFF, hint);
        draw.AddCircle(mouse, 9 * UiScale, 0xFFFFFFFF, 24, 1.5f);
        draw.AddLine(mouse - new Vector2(13 * UiScale, 0), mouse + new Vector2(13 * UiScale, 0), 0xFFFFFFFF, 1.2f);
        draw.AddLine(mouse - new Vector2(0, 13 * UiScale), mouse + new Vector2(0, 13 * UiScale), 0xFFFFFFFF, 1.2f);
        if(ImGui.GetIO().WantCaptureMouse) return true;
        // (the skin under the mouse - the nearest of it to the camera: whoever it could land on, and you)
        var found = false;
        var hit = Vector3.Zero;
        nint onActor = 0;
        var local = Vector3.Zero;
        if(CameraPosition(out var camera)) {
            var best = float.MaxValue;
            var within = 12f * UiScale;
            var bodies = new List<nint>(ShotTargets());
            if(!bodies.Contains(me)) bodies.Add(me);
            foreach(var body in bodies) {
                if(body == 0 || !ObjectAlive(body) || !Root(body, out var rootAt, out var rootTurn, out var rootScale)) continue;
                if(Vector3.Distance(rootAt, camera) > 12f) continue;
                RequestSkin(body);
                if(!skins.TryGetValue(body, out var cloud) || !cloud.Done || !SkinNow(body, cloud, cumAimSkin)) continue;
                foreach(var p in cumAimSkin) {
                    var world = rootAt + Vector3.Transform(p.Model * rootScale, rootTurn);
                    var far = Vector3.Distance(world, camera);
                    if(far >= best || !GameGui.WorldToScreen(world, out var screen) || Vector2.Distance(screen, mouse) > within) continue;
                    best = far; hit = world; onActor = body; local = p.Model; found = true;
                }
            }
        }
        if(!found && GameGui.ScreenToWorld(mouse, out var floor, 30f)) { hit = floor; found = true; }
        if(!found) return true;
        if(GameGui.WorldToScreen(hit, out var dot)) { draw.AddCircleFilled(dot, 4 * UiScale, 0xE0FFFFFF); draw.AddCircle(dot, 4 * UiScale, 0xC0000000, 16, 1.5f); }
        if(pressed) {
            cumAimAt = hit;
            cumAimActor = onActor;
            cumAimLocal = local;
            var now = clock.Elapsed.TotalSeconds;
            cumAimUntil = now + TitsBuildFor + ClimaxLength + 1.5;
            cumAiming = false;
            SoloClimax(me, now);
        }
        return true;
    }

    /// <summary>(The bone update) a shot of yours, aimed: thrown from the tip to land where you clicked - which way, and
    /// how fast (faster than asked, if it wouldn't get there). False: not aimed - as the tip points.</summary>
    private bool CumAimWay(nint from, nint me, Vector3 tip, ref float speed, out Vector3 way) {
        way = default;
        if((from != 0 && from != me) || clock.Elapsed.TotalSeconds > cumAimUntil) return false;
        var target = cumAimAt;
        if(cumAimActor != 0 && ObjectAlive(cumAimActor) && Root(cumAimActor, out var rootAt, out var rootTurn, out var rootScale))
            target = rootAt + Vector3.Transform(cumAimLocal * rootScale, rootTurn);
        var to = target - tip;
        if(!float.IsFinite(to.X + to.Y + to.Z)) return false;
        var flat = new Vector3(to.X, 0, to.Z);
        float d = flat.Length(), h = to.Y;
        const float g = 9.8f;
        if(d < 0.02f) { way = SafeNormal(to, Vector3.UnitY); return true; }
        var v = MathF.Max(speed, 0.3f);
        var least = g * (h + MathF.Sqrt(h * h + d * d)) * 1.03f;   // (the least it takes to get there at all)
        if(v * v < least) v = MathF.Sqrt(MathF.Max(least, 0.01f));
        var under = v * v * v * v - g * (g * d * d + 2f * h * v * v);
        var tan = (v * v - MathF.Sqrt(MathF.Max(under, 0f))) / (g * d);   // (the flatter of the two arcs)
        way = SafeNormal(flat / d + Vector3.UnitY * tan, flat / d);
        speed = v;
        return float.IsFinite(way.X + way.Y + way.Z);
    }
}
