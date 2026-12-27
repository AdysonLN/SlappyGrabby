using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// The elbow of a hand that's holding something: with the grab key (or the group key) held, taken hold of and dragged round, as
// a sign's or a toy's (ElbowHandle.cs) - the hand stays. The hand's own button still held down: the other hand's button takes
// its elbow, wherever the mouse is - what's held stays as it's pulled meanwhile. The group key held: both arms, mirrored.
// An arm that's doing nothing: by its own hand's button only, the other hand's still grabs it (FreeElbow.cs).
// Drawn on our see-through window over the screen, not one of its own: that has the mouse while the keys are held.
internal sealed unsafe partial class HandPoser {
    internal required FreeArms Elbows { private get; init; }

    private const float HoldElbowEase = 14f;               // (a second: a pair's, as told 10 times a second, and yours going back)
    private const float HoldElbowSpeed = 240f;             // (...and no quicker than this, degrees a second)

    /// <summary>(Once a frame) an elbow on its way to where it's told.</summary>
    private static void EaseElbow(HandHold hold, float dt, int frame) {
        if(float.IsNaN(hold.Arm.ElbowGoal) || hold.Arm.ElbowEased == frame) return;
        hold.Arm.ElbowEased = frame;
        const float rad = MathF.PI / 180;
        var left = SwingWrap((hold.Arm.ElbowGoal - hold.Arm.ElbowTwist) * rad) / rad;
        dt = Math.Clamp(dt, 0, .1f);
        var step = Math.Clamp(left * (1 - MathF.Exp(-dt * HoldElbowEase)), -HoldElbowSpeed * dt, HoldElbowSpeed * dt);
        hold.Arm.ElbowTwist = MathF.Abs(left) < .05f ? hold.Arm.ElbowGoal : SwingWrap((hold.Arm.ElbowTwist + step) * rad) / rad;
    }
}

internal sealed partial class Grabbing {
    private Holds.Slots hands => holds.ActingNow.Hands;
    private readonly ElbowPulls holdElbowPulls = new();
    private Vector2 holdElbowMouse;                        // (the mouse a frame ago)
    private (int Side, double At, Vector2 Mouse) holdElbowTap = (-1, 0, default);
    private (nint Who, int Side, float Off, bool Over, bool Held)? holdElbowLight;

    private static void SetHoldElbow(HandHold hold, float degrees, bool glide) {
        if(glide) { hold.Arm.ElbowGoal = degrees; return; }
        hold.Arm.ElbowGoal = float.NaN;
        // (0 is "by itself": swung right back to it, a hair off)
        hold.Arm.ElbowTwist = degrees == 0 ? .01f : degrees;
    }

    /// <summary>Which elbow a click takes: the one under the mouse - else, a hand's button still held on its grab, that one's by
    /// the other button. -1: none.</summary>
    private static int ElbowTaken(int button, int over, int holding) =>
        holding < 0 ? over : button == holding ? -1 : over >= 0 ? over : holding;

    private bool HoldElbowFree(int side) => hands[side] is { Releasing: false, Slap: false, Away: false } hold && hold.Weight > .9f && renderFrame - hold.Arm.Joints.Frame <= 3;

    /// <summary>The arm to take by its elbow: one that's holding something, or one that's doing nothing (<paramref name="idle"/>).</summary>
    private bool ElbowJoints(int side, out ArmJoints arm, out bool idle) {
        idle = false;
        if(!HoldElbowFree(side)) return idle = FreeElbowSeen(side, out arm);
        const float rad = MathF.PI / 180;
        arm = hands[side]!.Arm.Joints;
        // (one on measured skin doesn't say how far it's swung: what's asked of it, put back by itself to where it could go - ArmHold.cs)
        if(arm.Room == null) arm = arm with { Swing = -hands[side]!.Arm.ElbowTwist * rad };
        return true;
    }

    /// <summary>An elbow's angle set (radians, outward) - and the other arm's too, if that's doing the same.</summary>
    private void SetElbow(int side, bool idle, float swing, bool glide, bool both) {
        if(idle) {
            SetFreeSwing(side, swing, both && FreeElbowSeen(1 - side, out _));
            return;
        }
        var degrees = swing * -180 / MathF.PI;
        SetHoldElbow(hands[side]!, degrees, glide);
        if(both && hands[1 - side] is { Releasing: false, Slap: false } other) SetHoldElbow(other, degrees, glide);
    }

    /// <summary>Is it that arm of yours the mouse is on - not something before it, or beside it?</summary>
    private bool MouseOnArm(int side, (nint Actor, int Vertex, DateTime At)? lastPick) {
        if(!config.MeshPick || lastPick is not { } pick || (DateTime.UtcNow - pick.At).TotalMilliseconds > 500) return true;
        return holds.ActingNow.Self is { } me && pick.Actor == me.Address && Skin(pick.Actor) is { } cloud && (uint)pick.Vertex < (uint)cloud.Vertices.Count &&
            ArmOrHandSide(cloud.Vertices[pick.Vertex].PartBone) == side;
    }

    /// <summary>True: an elbow's under the mouse or in hand - the rest of the grabbing waits.</summary>
    internal bool UpdateHoldElbow(Vector2 mouse, bool group, double now, ImDrawListPtr draw, Press? press, int holding,
        ReadOnlySpan<bool> handClicked, bool grabOverlayUp, bool phoneUp, (nint Actor, int Vertex, DateTime At)? lastPick) {
        const MouseOwner.Kind kind = MouseOwner.Kind.HoldElbow;
        holdElbowLight = null;
        if(mouseOwner.Dragging is { } drag && drag != kind) return false;
        if(!config.UseHands || holds.ActingNow.Self is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) { mouseOwner.End(kind); return false; }
        Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        Vector2? Screen(Vector3 world) => GameGui.WorldToScreen(world, out var at) || handleScreen.PhoneHandleProjection(world, out at, out _, out _) ? at : null;
        var scale = uiScale();
        var radius = 17 * scale;
        var moved = mouse - holdElbowMouse;
        holdElbowMouse = mouse;
        if(mouseOwner.Side(kind) is >= 0 and var had && (!mouseOwner.Owns(kind, me.Address, had) || !ElbowJoints(had, out _, out _))) mouseOwner.End(kind);
        if(press != null && holding < 0) return false;
        int over = -1, near = -1;
        bool overIdle = false;
        float least = float.MaxValue, overAlong = 0;
        Span<Vector2> at2 = stackalloc Vector2[2];
        Span<bool> lit = stackalloc bool[2];
        for(var side = 0; side < 2; side++) {
            if(!ElbowJoints(side, out var arm, out var idle) || idle && holding >= 0) continue;
            if(!MouseOffElbow(me.Address, side, World(arm.Shoulder), World(arm.Elbow), World(arm.Wrist), mouse, radius, Screen, out at2[side], out var off, out lit[side], out var along) || off >= least) continue;
            if(idle && mouseOwner.Dragging == null && (off > 0 || !MouseOnArm(side, lastPick))) continue;
            least = off;
            near = off <= 50 * scale ? side : -1;
            over = off <= 0 && grabOverlayUp ? side : -1;
            (overIdle, overAlong) = (idle, along);
        }
        if(mouseOwner.Dragging == null)
            for(var button = 0; button < 2; button++) {
                if(!handClicked[button] || !grabOverlayUp) continue;
                if(overIdle && button != over) continue;   // (the other hand's: it grabs the arm)
                var side = ElbowTaken(button, over, holding);
                // (a grab of someone's with the arm of the button that's down - or, that not to be had, the other's: a group grab)
                if(side == holding && side >= 0 && !HoldElbowFree(side)) side = 1 - side;
                if(side < 0 || !ElbowJoints(side, out var taken, out var idle) || idle && !overIdle) continue;
                var along = side == over ? overAlong : 0;
                if(Screen(World(Vector3.Lerp(taken.Elbow, taken.Wrist, along))) is not { } takenAt) continue;
                if(holdElbowTap.Side == side && now - holdElbowTap.At < .35 && Vector2.Distance(holdElbowTap.Mouse, mouse) < 8 * scale) {
                    // (twice: back to where it goes by itself)
                    holdElbowTap.Side = -1;
                    SetElbow(side, idle, 0, true, group);
                    return true;
                }
                if(!mouseOwner.TryTakeByHand(new(kind, me.Address, side), button)) break;
                holdElbowTap = (side, now, mouse);
                holdElbowPulls.Take(taken, side, along, mouse - takenAt);
                moved = Vector2.Zero;
                if(press != null) press.Touch = null;      // (a hand on the skin: it stays there now, not after the mouse any more)
                break;
            }
        if(mouseOwner.Side(kind) is >= 0 and var mine && ElbowJoints(mine, out var held, out var free)) {
            if(press != null) press.StartMouse += moved;   // (what's held: pulled no further by this)
            if(!free && held.Room == null) holdElbowPulls.Kept(held.Swing);
            if(holdElbowPulls.Goes(moved != Vector2.Zero))
                SetElbow(mine, free, holdElbowPulls.Pulled(held, mouse, at => Screen(World(at)), EyeIn(rootAt, rootTurn, rootScale), scale, ImGui.GetIO().DeltaTime), false, group);
            holdElbowLight = (me.Address, mine, 0, true, true);
            if(!lit[mine] || !handleGhost.HandleSeen(me.Address, mine, PosePart.Elbow)) Circle(at2[mine], 2);
            return true;
        }
        if(holding >= 0 || near < 0 || !grabOverlayUp) return false;
        holdElbowLight = (me.Address, near, least, over >= 0, false);
        if(!lit[near] || !handleGhost.HandleSeen(me.Address, near, PosePart.Elbow)) Circle(at2[near], over >= 0 ? 1 : 0);
        if(over < 0) return false;
        if(overIdle) {
            showTip("Elbow", "The hand stays.", ("Swing", comboLabel(phoneUp || over == 0 ? config.LeftHandKey : config.RightHandKey) + " + drag"), ("Back to automatic", "Double-click"), ("Both arms", comboLabel(config.GroupKey)));
            return false;   // (the other hand may still take the arm)
        }
        if(HoldElbowFree(1 - over)) showTip("Elbow", "The hand stays.", ("Swing", "LMB + drag"), ("Back to automatic", "Double-click"), ("Both arms", comboLabel(config.GroupKey)));
        else showTip("Elbow", "The hand stays.", ("Swing", "LMB + drag"), ("Back to automatic", "Double-click"));
        return true;

        void Circle(Vector2 spot, int how) {
            draw.AddCircleFilled(spot, radius, how == 2 ? 0x7040B0FFu : how == 1 ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(spot, radius, how > 0 ? 0xFF40B0FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
    }

    /// <summary>(With the other handles, which come before) the band round it lit, as found the frame before.</summary>
    internal void LightHoldElbow() {
        // (Actor Hands: by now SelfActor is you again)
        if(holdElbowLight is { } light && ObjectAlive(light.Who) && handleGhost.HandleReady(light.Who, light.Side, PosePart.Elbow))
            handleGhost.LightHandle(light.Who, light.Side, PosePart.Elbow, light.Off, light.Over, light.Held);
        holdElbowLight = null;
    }
}
