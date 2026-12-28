using System;
using System.Numerics;

namespace GrabbySlappy;

internal sealed partial class Walker {
    // ---- test: Shift + left-click the ground and your character walks there (the same movement input as walking with a pair)
    private readonly System.Collections.Generic.List<Vector3> clickQueue = new();
    private float clickFacing;
    private bool mouseWasDown;

    /// <summary>The click-to-move test: true while it's walking you somewhere.</summary>
    internal bool UpdateClickMove(bool enabled, out Vector3 target, out float facing) {
        target = default;
        facing = float.NaN;
        if(!enabled || !walkHook.IsOn || Objects.LocalPlayer is not { } me) { clickQueue.Clear(); return false; }
        var io = Dalamud.Bindings.ImGui.ImGui.GetIO();
        // (the game keeps clicks on the world to itself - ImGui never hears them: asked of Windows instead, for the game's window)
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var clicked = down && !mouseWasDown;
        mouseWasDown = down;
        if(clicked && (GetAsyncKeyState(0x10) & 0x8000) != 0 && GameInFront()) {
            if(!GameGui.ScreenToWorld(io.MousePos, out var hit, 200)) say("click-to-move: no ground under the mouse");
            else {
                // queued after the ones already there (LoL shift-queue): walked in order
                if(clickQueue.Count == 0) { stuckJumps = 0; clickFacing = me.Rotation; }
                clickQueue.Add(hit);
                MovedAt = default;   // (a click is yours too: go now)
                steerSaid = false;
                say($"click-to-move: point {clickQueue.Count} queued ({Vector3.Distance(hit, me.Position):0.0} m away)");
            }
        }
        if(clickQueue.Count == 0) return false;
        // a key / stick of yours: stop (the queue goes)
        if((DateTime.UtcNow - MovedAt).TotalSeconds < 0.5) { clickQueue.Clear(); say("click-to-move: you moved yourself - stopped"); return false; }
        // reached the next point: on to the one after (the last one: a little closer before stopping)
        while(clickQueue.Count > 0 && FlatDistance(clickQueue[0], me.Position) < (clickQueue.Count > 1 ? 0.6f : 0.3f)) clickQueue.RemoveAt(0);
        if(clickQueue.Count == 0) { say("click-to-move: there"); return false; }
        // the path: a ring at each point, lines between (from you)
        var draw = Dalamud.Bindings.ImGui.ImGui.GetForegroundDrawList();
        Vector2? from = GameGui.WorldToScreen(me.Position, out var mine) ? mine : null;
        foreach(var to in clickQueue) {
            Vector2? last = null;
            for(var i = 0; i <= 24; i++) {
                var a = i / 24f * MathF.Tau;
                if(GameGui.WorldToScreen(to + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 0.35f, out var p)) {
                    if(last is { } l) draw.AddLine(l, p, 0xFF40E0FF, 2);
                    last = p;
                } else last = null;
            }
            if(GameGui.WorldToScreen(to, out var at)) {
                if(from is { } f) draw.AddLine(f, at, 0x9040E0FF, 1.5f);
                from = at;
            } else from = null;
        }
        target = clickQueue[0];
        if(input.Settings().MatchFacing) facing = clickFacing;   // (test: keep facing the way you did when you clicked)
        return true;
    }
}
