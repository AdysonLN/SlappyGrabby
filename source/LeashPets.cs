using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace GrabbySlappy;

// Leashing minions: a chain / thin chain / leather / retractable leash put on anywhere on a minion's body - as the nipple
// chain's clamps: Ctrl over a minion in reach while carrying one of those, a dot on its skin under the mouse; click, it's
// clipped on there (hold and drag on it after to move it). The spot is a point of the minion's own model, so it moves
// with whatever bone moves that part of it. The minion isn't walked about - it goes where it goes (yours follows you).
// (Their models aren't people's: read on their own - CreatureSkins.cs.)
internal sealed partial class Leashes {
    private (nint Actor, Vector3 Spot)? minionPicked;   // (carrying a leash: the spot picked on the minion it's being clipped on)
    internal void PickMinion((nint Actor, Vector3 Spot)? spot) => minionPicked = spot;
}

internal sealed partial class LeashMouse {
    private LeashLine? minionDragging;
    private bool minionMouseWas;

    private readonly List<(Vector3 World, Vector3 Normal, int Index)> creatureScratch = new();

    /// <summary>Ctrl over a minion: carrying a chain / leather / retractable leash - one in reach, the dot where it'd
    /// go, a click clips it on there; one already on your leash - click / drag to move it. True: the mouse is this's.</summary>
    private unsafe bool UpdateMinionSpot(bool grabOverlayUp) {
        var down = GameInFront() && (GetAsyncKeyState(0x01) & 0x8000) != 0;   // (a click in another window isn't one here)
        var pressed = down && !minionMouseWas;
        minionMouseWas = down;
        var lines = new List<LeashLine>();
        foreach(var line in leashes.Mine) if(IsCompanion(line.Actor) && ObjectAlive(line.Actor)) lines.Add(line);
        var carried = leashes.Carrying && Leashes.ThroatType(TypePart(leashes.CarrySkin)) && (leashes.Reaching == 0 || leashes.ReachClipped);
        var io = ImGui.GetIO();
        var ctrl = io.KeyCtrl || (GetAsyncKeyState(0x11) & 0x8000) != 0;
        if(minionDragging != null && (!down || !ctrl || !lines.Contains(minionDragging))) {
            if(lines.Contains(minionDragging) && minionDragging.MinionRest is { } placed && leashPoints.MinionSpotNow(minionDragging.Actor, placed, out var at, out _, leashes.MyTune))
                soundPlayer.Play("clip_click", at, 0.6f, 0.75f);
            minionDragging = null;
            return down;
        }
        if((lines.Count == 0 && !carried) || !ctrl || keys.Typing || Client.IsGPosing || Objects.LocalPlayer is not { } self) return false;
        if(io.WantCaptureMouse && !grabOverlayUp) return false;
        if(!CameraPosition(out var camera)) return false;
        var mouse = ImGui.GetMousePos();
        var who = new List<(nint Actor, LeashLine? Line)>();
        foreach(var line in lines) who.Add((line.Actor, line));
        if(carried && minionDragging == null)
            foreach(var obj in Objects) {
                if(!IsCompanion(obj.Address) || !MyMinion(self.Address, obj.Address) || leashes.LeashLineOf(obj.Address) != null) continue;   // (only your own minion)
                if(Horizontal(obj.Position - self.Position).Length() > config.LeashReach + 0.5f) continue;
                who.Add((obj.Address, null));
            }
        var wide = 30 * UiScale;
        (nint Actor, LeashLine? Line, CreatureCloud Cloud, int Index, Vector3 World)? pick = null;
        var nearest = float.MaxValue;
        var candidates = new List<(nint Actor, LeashLine? Line, CreatureCloud Cloud, int Index, Vector3 World, float Depth, float Distance)>();
        foreach(var (actor, line) in who) {
            if(creatures.CreatureSkin(actor) is not { } cloud || !creatures.CreaturePointsNow(actor, cloud, creatureScratch)) continue;
            foreach(var (world, _, index) in creatureScratch) {
                if(!GameGui.WorldToScreen(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide) continue;
                var depth = Vector3.Distance(camera, world);
                nearest = MathF.Min(nearest, depth);
                candidates.Add((actor, line, cloud, index, world, depth, distance));
            }
        }
        var best = float.MaxValue;
        foreach(var c in candidates)
            if(c.Depth <= nearest + 0.03f && c.Distance < best) { best = c.Distance; pick = (c.Actor, c.Line, c.Cloud, c.Index, c.World); }
        if(minionDragging != null && pick is { } other && other.Line != minionDragging) pick = null;
        if(pick is not { } hit) return minionDragging != null;
        var spot = hit.Cloud.Points[hit.Index].Spot;
        if(hit.Line != null) {
            if(pressed) minionDragging = hit.Line;
            if(minionDragging == hit.Line) Leashes.PlaceMinionClip(hit.Line, spot);
        } else if(pressed) {
            leashes.PickMinion((hit.Actor, spot));
            leashReach.StartLeashReach(hit.Actor);
            if(leashes.Reaching != hit.Actor) leashes.PickMinion(null);
            return true;
        }
        if(GameGui.WorldToScreen(hit.World, out var dot)) {
            var draw = ImGui.GetForegroundDrawList();
            var r = 4.5f * UiScale;
            draw.AddCircleFilled(dot, r, 0xE0FFFFFF);
            draw.AddCircle(dot, r, 0xC0000000, 16, 1.5f);
        }
        return pressed || minionDragging != null;
    }
}
