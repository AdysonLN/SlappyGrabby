using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>Draws interactive screen handles for sliding resting hands, swinging elbows, and positioning feet when leaning.</summary>
internal sealed class LeanHandles(Settings config, Leans leans, LeanPicker picker, StandingBody standing, PropHands propHands,
    MouseOwner mouseOwner, Grabbing grabbing, HandleGhost handleGhost, LegHandles legHandles, Keys keys, Func<float> uiScale, Grabbing.ShowTip showTip) {
    /// <summary>(The UI, with the other handles) your feet and knees, while you're stood at something.</summary>
    internal unsafe void DrawLegHandles() {
        if(leans.Self is not { } me || !(standing.On(me.Address) || standing.There(me.Address))) { legHandles.LegsBack(); return; }
        // (the grab key held, the mouse on a hand that lies there: lit, it can be taken hold of)
        if(leans.LeanSide() < 0 && picker.HandToLight is >= 0 and var on && handleGhost.HandleReady(me.Address, on, PosePart.Hand)) handleGhost.LightHandle(me.Address, on, PosePart.Hand, 0, true, false);
        // (the grab key held: it's a grab that's meant)
        if(GameGui.GameUiHidden || !config.UseHands || leans.LeanSide() >= 0 || grabbing.GrabPressed || keys.Down(config.Key) && !legHandles.FootDragged() || !standing.Known(me.Address)) {
            legHandles.EndDrag();
            return;
        }
        if(standing.On(me.Address)) {
            var pose = Pose(me.Address, out _);
            if(pose == null || pose->ModelInSync == 0 || !Root(me.Address, out _, out _, out _)) return;
            for(var side = 0; side < 2; side++) LeanHandHandles(me.Address, side);
        }
        for(var side = 0; side < 2; side++) {
            if(standing.LegForHandle(me.Address, side) is { } leg) legHandles.Draw(me.Address, side, leg);
        }
    }

    /// <summary>A hand of yours on something, and its elbow: the hand slid along what it's on, the elbow swung about it.</summary>
    private void LeanHandHandles(nint who, int side) {
        if(leans.At(who, side) is not { Going: false } lean || propHands.RpArmOf(who, side) is not { } arm || renderFrame - arm.Joints.Frame > 3 || legHandles.FootDragged()) return;
        if(mouseOwner.Dragging == null && lean.Bar == 0) LeanHandHandle(who, side, lean, arm);
        if(leans.LeanSide() >= 0) return;
        if(grabbing.ElbowHandle("lean", who, side, arm.Joints with { Swing = lean.Elbow != 0 ? lean.Elbow : lean.Swing, Room = null }, lean.Elbow, false, out var swing)) lean.PutElbow(swing);
    }

    private void LeanHandHandle(nint who, int side, LeanHand lean, in RpArmView arm) {
        if(mouseOwner.BlocksGrab) return;
        var world = arm.WristWorld + arm.FingersWorld * (.5f * arm.HandLength * arm.WorldScale);
        if(!GameGui.WorldToScreen(world, out var at)) return;
        var io = ImGui.GetIO();
        var scale = uiScale();
        var radius = 20 * scale;
        var off = Vector2.Distance(io.MousePos, at) - radius;
        var lit = handleGhost.HandleReady(who, side, PosePart.Hand) && handleGhost.MouseOffHand(who, side, io.MousePos, out off);
        var circle = !lit || !handleGhost.HandleSeen(who, side, PosePart.Hand);
        var over = off <= 3 * scale;
        if(off > 50 * scale) return;
        if(lit) {
            handleGhost.LightHandle(who, side, PosePart.Hand, off, over, false);
            if(!over && !circle) return;
        }
        ImGui.SetNextWindowPos((lit && over ? io.MousePos : at) - new Vector2(radius), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var hovered = false;
        if(ImGui.Begin($"##leanhand{side}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            hovered = ImGui.IsItemHovered();
            if(hovered) {
                mouseOwner.BlockGrab();
                showTip("Hand", "It stays on what it's touching.", ("Slide", "LMB + drag"), ("Turn while sliding", "Wheel"), ("Take it off", "RMB"));
                if(ImGui.IsMouseClicked(ImGuiMouseButton.Right)) lean.LetGo();
                // (from here on by UpdateLeans, as with the grab key: as it lies, by as much as the mouse goes)
                else if(ImGui.IsMouseClicked(ImGuiMouseButton.Left) && mouseOwner.TryTake(new(MouseOwner.Kind.Lean, who, side))) picker.LeanGlideFrom(lean.At);
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        if(circle) {
            var draw = ImGui.GetForegroundDrawList();
            draw.AddCircleFilled(at, radius, hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(at, radius, hovered ? 0xFF40B0FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
    }
}
