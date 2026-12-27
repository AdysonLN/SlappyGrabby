using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using static GrabbySlappy.StrokeSettings;

namespace GrabbySlappy;

internal static partial class StrokeSettings {
    // (how far a hand DPS's hand can be moved and turned - by its handle, its sliders, or a pair's sent: a lot further than
    // it was (10 cm, 5 for fingering, a quarter turn) - an older version still holds a pair's to its own. The elbow: as far
    // as the wheel turns a hold's, and a pair takes it)
    internal const float HandEditReach = 0.3f, HandEditTurn = 180f, HandEditThick = 0.1f, HandEditElbow = 150f;
}

// Hand DPS edit mode (the DPS window's Hands: Edit): a handle on each of your hands that's stroking, tapping or fingering.
// Drag it with the left button: the hand moved - the same offsets the sliders set (they're still there, for the last bit),
// so pairs see it as before. Stroking: across and along the shaft's sides, the wheel its thickness. Fingering: her left,
// up her, her front. Tapping: their left, up, in front - the right button held and dragged turns it (Shift: rolls).
// Ctrl held: the other hand's set the same, mirrored.
internal sealed partial class HandDpsEdit(Settings mine, Holds holds, HandPoser handPoser, MouseOwner mouseOwner, HandleScreen handleScreen,
    Action Save, HandDpsEdit.Section DpsSection) {
    internal delegate bool Section(Settings config, int index, string label, bool lit, Vector4? litColour, bool isNew = false);
    private bool handDpsEditOn = false;
    private bool handEditDirty;

    /// <summary>(Each frame, after the sign handles) the handles on your hands in a hand DPS - and the drags on them.</summary>
    internal void DrawDpsHandGizmos() {
        // (on wherever the box was ticked - the DPS window or the options: not tied to either being open)
        if(!handDpsEditOn || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) {
            EndHandDrag();
            return;
        }
        var io = ImGui.GetIO();
        var scale = UiScale;
        var radius = 22f * scale;
        var anyHeld = false;
        var body = HandBody(me.Address);
        foreach(var (key, going) in holds.Dps) {
            // (your own hands: the key's whose hands - the shaft or pussy is the other's, From)
            if(key.On != me.Address || key.Side is not (0 or 1) || going.Hold.Releasing) continue;
            var side = key.Side;
            var handle = new MouseOwner.Handle(MouseOwner.Kind.HandDps, key.On, side);
            var hold = going.Hold;
            if(!ModelPoint(me.Address, body, $"j_te_{SideName[side]}", out var wristModel)) continue;
            var world = rootAt + Vector3.Transform(wristModel * rootScale, rootTurn);
            var modeNow = hold.Pat ? 2 : hold.Finger ? 1 : 0;
            // (the elbow's handle: dragged round the arm's line - shoulder to wrist - the elbow swung round it)
            if(ModelPoint(me.Address, body, $"j_ude_a_{SideName[side]}", out var shoulderModel) && ModelPoint(me.Address, body, $"j_ude_b_{SideName[side]}", out var elbowModel))
                anyHeld |= ElbowHandle(handle with { Of = "elbow" }, modeNow, rootAt + Vector3.Transform(shoulderModel * rootScale, rootTurn),
                    rootAt + Vector3.Transform(elbowModel * rootScale, rootTurn), world, io, scale);
            if(!GameGui.WorldToScreen(world, out var screen)) continue;
            var mode = modeNow;
            if(!handPoser.HandEditAxes(hold, going.From, mode, rootTurn, out var a, out var b, out var c)) continue;

            ImGui.SetNextWindowPos(screen - new Vector2(radius), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse;
            var held = false;
            var hovered = false;
            if(ImGui.Begin($"##dpshandgizmo{side}", flags) && mouseOwner.Allows(handle)) {
                ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
                hovered = ImGui.IsItemHovered();
                if(ImGui.IsItemActivated()) mouseOwner.TryTake(handle, right: !ImGui.IsMouseClicked(ImGuiMouseButton.Left));
                held = ImGui.IsItemActive() && mouseOwner.Owns(handle);
                if(hovered || held) {
                    mouseOwner.BlockGrab();
                    PluginTip.Text(mode switch {
                        0 => "Drag: move round the shaft  -  wheel: thicker / thinner  -  Ctrl: the other hand mirrored",
                        1 => "Drag: move the fingers  -  wheel: nearer / further  -  Ctrl: the other hand mirrored",
                        _ => "Left drag: move  -  right drag: turn (Shift: roll)  -  wheel: nearer / further  -  Ctrl: the other hand mirrored"
                    });
                }
                var set = HandStrokeOf(side, mine);
                if(held && io.MouseDelta != Vector2.Zero) {
                    if(mouseOwner.Right) {
                        if(mode == 2) TurnPat(set, io.MouseDelta, io.KeyShift);
                    } else if(handleScreen.ScreenMove(world, io.MouseDelta, out var move)) MoveHandEdit(set, mode, move, a, b, c);
                    if(io.KeyCtrl) MirrorHandEdit(set, HandStrokeOf(1 - side, mine), mode);
                    handEditDirty = true;
                } else if(hovered && io.MouseWheel != 0) {
                    if(mode == 0) set.Thick = Math.Clamp(set.Thick + io.MouseWheel * 0.002f, -0.02f, HandEditThick);
                    else if(CameraPosition(out var camera) && (world - camera).LengthSquared() > 1e-6f)
                        MoveHandEdit(set, mode, Vector3.Normalize(world - camera) * (io.MouseWheel * 0.005f), a, b, c);
                    if(io.KeyCtrl) MirrorHandEdit(set, HandStrokeOf(1 - side, mine), mode);
                    handEditDirty = true;
                    EndHandDrag();
                }
            }
            ImGui.End();
            ImGui.PopStyleVar();
            anyHeld |= held;
            var draw = ImGui.GetForegroundDrawList();
            draw.AddCircleFilled(screen, radius, held ? 0x7040D8FFu : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(screen, radius, held || hovered ? 0xFF40D8FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
        if(!anyHeld) EndHandDrag();
    }

    /// <summary>An elbow's handle: dragged, the elbow swung round the line from the shoulder to the wrist - the hand stays.</summary>
    private bool ElbowHandle(MouseOwner.Handle handle, int mode, Vector3 shoulder, Vector3 elbow, Vector3 wrist, ImGuiIOPtr io, float scale) {
        if(!GameGui.WorldToScreen(elbow, out var screen)) return false;
        var radius = 17f * scale;
        var side = handle.Side;
        ImGui.SetNextWindowPos(screen - new Vector2(radius), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                    ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse;
        var held = false;
        var hovered = false;
        if(ImGui.Begin($"##dpselbowgizmo{side}", flags) && mouseOwner.Allows(handle)) {
            ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            hovered = ImGui.IsItemHovered();
            if(ImGui.IsItemActivated()) mouseOwner.TryTake(handle, right: !ImGui.IsMouseClicked(ImGuiMouseButton.Left));
            held = ImGui.IsItemActive() && mouseOwner.Owns(handle);
            if(hovered || held) {
                mouseOwner.BlockGrab();
                PluginTip.Text("Drag: swing the elbow round  -  Ctrl: the other arm mirrored");
            }
            if(held && io.MouseDelta != Vector2.Zero && handleScreen.ScreenMove(elbow, io.MouseDelta, out var move)) {
                var axis = wrist - shoulder;
                var center = shoulder + axis * (axis.LengthSquared() > 1e-8f ? Vector3.Dot(elbow - shoulder, axis) / axis.LengthSquared() : 0f);
                var arm = elbow - center;
                if(axis.LengthSquared() > 1e-8f && arm.LengthSquared() > 1e-6f) {
                    // (round the arm's line: how far the drag goes along the elbow's way round it, as an angle)
                    var way = Vector3.Normalize(Vector3.Cross(Vector3.Normalize(axis), arm));
                    var degrees = Vector3.Dot(move, way) / arm.Length() * 180f / MathF.PI;
                    var set = HandStrokeOf(side, mine);
                    var turned = degrees * (side == 0 ? -1f : 1f);   // (as Hands.cs turns it: the left hand the other way)
                    switch(mode) {
                        case 0: set.ElbowStroke = Math.Clamp(set.ElbowStroke + turned, -HandEditElbow, HandEditElbow); break;
                        case 1: set.ElbowFinger = Math.Clamp(set.ElbowFinger + turned, -HandEditElbow, HandEditElbow); break;
                        default: set.ElbowPat = Math.Clamp(set.ElbowPat + turned, -HandEditElbow, HandEditElbow); break;
                    }
                    if(io.KeyCtrl) {
                        var other = HandStrokeOf(1 - side, mine);
                        other.ElbowStroke = set.ElbowStroke; other.ElbowFinger = set.ElbowFinger; other.ElbowPat = set.ElbowPat;
                    }
                    handEditDirty = true;
                }
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        var draw = ImGui.GetForegroundDrawList();
        draw.AddCircleFilled(screen, radius, held ? 0x70FFB040u : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
        draw.AddCircle(screen, radius, held || hovered ? 0xFFFFB040u : 0xE0FFFFFFu, 0, 2.5f * scale);
        return held;
    }

    private void EndHandDrag() {
        mouseOwner.End(MouseOwner.Kind.HandDps);
        if(!handEditDirty) return;
        handEditDirty = false;
        Save();
    }
}

internal sealed unsafe partial class HandPoser {
    /// <summary>The world's way for each of the offsets the hand's doing now: a metre of each (a, b, c) - stroking: the
    /// shaft's left, up (c: none); fingering: her left, up her, her front; tapping: their left, up, in front.</summary>
    internal bool HandEditAxes(HandHold hold, nint on, int mode, Quaternion rootTurn, out Vector3 a, out Vector3 b, out Vector3 c) {
        a = b = c = Vector3.Zero;
        switch(mode) {
            case 0: {
                // (the shaft's own sides, as the grip uses them - its left, its up)
                if(hold.Grip.ShaftDirWorld.LengthSquared() < 1e-6f) return false;
                var z = SafeNormal(Vector3.Transform(hold.Grip.ShaftDirWorld, Quaternion.Inverse(rootTurn)), Vector3.UnitZ);
                ShaftFrame(hold, rootTurn, z, out var x, out var y);
                var size = MathF.Max(hold.Grip.ShaftScale, 0.3f);
                a = Vector3.Transform(x, rootTurn) * size;
                b = Vector3.Transform(y, rootTurn) * size;
                return true;
            }
            case 1: {
                // (her hips' way round: left - her +Z there, up her - her -X, her front - her -Y; as the fingering's moved)
                var pose = Pose(on, out _);
                if(pose == null || !Root(on, out _, out var herTurn, out _)) return false;
                var kosi = BoneIndex(HandBody(on), pose, "j_kosi");
                if(kosi < 0 || !Read(pose, kosi, out _, out var kosiTurn)) return false;
                var turn = herTurn * kosiTurn;
                a = Vector3.Transform(Vector3.UnitZ, turn);
                b = Vector3.Transform(-Vector3.UnitX, turn);
                c = Vector3.Transform(-Vector3.UnitY, turn);
                return true;
            }
            default: {
                // (their front and up where the hand taps: across them, up them, out in front)
                var front = hold.Part.OutwardWorld;
                var up = hold.Part.UpWorld;
                if(front.LengthSquared() < 1e-6f || up.LengthSquared() < 1e-6f) return false;
                front = Vector3.Normalize(front);
                up = SafeNormal(up - front * Vector3.Dot(up, front), Vector3.UnitY);
                a = SafeNormal(Vector3.Cross(up, front), Vector3.UnitX);
                b = up;
                c = front;
                return true;
            }
        }
    }
}

internal sealed partial class HandDpsEdit {
    /// <summary>A move in the world onto the hand's offsets - each by how far the move goes its way.</summary>
    private static void MoveHandEdit(HandStroke set, int mode, Vector3 move, Vector3 a, Vector3 b, Vector3 c) {
        float Along(Vector3 way) => way.LengthSquared() < 1e-8f ? 0f : Vector3.Dot(move, way) / way.LengthSquared();
        switch(mode) {
            case 0:
                set.Left = Math.Clamp(set.Left + Along(a), -HandEditReach, HandEditReach);
                set.Up = Math.Clamp(set.Up + Along(b), -HandEditReach, HandEditReach);
                break;
            case 1:
                set.FingerLeft = Math.Clamp(set.FingerLeft + Along(a), -HandEditReach, HandEditReach);
                set.FingerHigh = Math.Clamp(set.FingerHigh + Along(b), -HandEditReach, HandEditReach);
                set.FingerForward = Math.Clamp(set.FingerForward + Along(c), -HandEditReach, HandEditReach);
                break;
            default:
                set.PatLeft = Math.Clamp(set.PatLeft + Along(a), -HandEditReach, HandEditReach);
                set.PatUp = Math.Clamp(set.PatUp + Along(b), -HandEditReach, HandEditReach);
                set.PatForward = Math.Clamp(set.PatForward + Along(c), -HandEditReach, HandEditReach);
                break;
        }
    }

    private static void TurnPat(HandStroke set, Vector2 mouse, bool roll) {
        if(roll) { set.PatRoll = Math.Clamp(set.PatRoll + mouse.X * 0.4f, -HandEditTurn, HandEditTurn); return; }
        set.PatTurn = Math.Clamp(set.PatTurn + mouse.X * 0.4f, -HandEditTurn, HandEditTurn);
        set.PatTilt = Math.Clamp(set.PatTilt + mouse.Y * 0.4f, -HandEditTurn, HandEditTurn);
    }

    /// <summary>(Ctrl held) the other hand's offsets for what this one's doing: the same, left and right the other way.</summary>
    private static void MirrorHandEdit(HandStroke from, HandStroke to, int mode) {
        switch(mode) {
            case 0:
                to.Left = -from.Left; to.Up = from.Up; to.Thick = from.Thick;
                break;
            case 1:
                to.FingerLeft = -from.FingerLeft; to.FingerHigh = from.FingerHigh; to.FingerForward = from.FingerForward;
                break;
            default:
                to.PatLeft = -from.PatLeft; to.PatUp = from.PatUp; to.PatForward = from.PatForward;
                to.PatTurn = -from.PatTurn; to.PatTilt = from.PatTilt; to.PatRoll = -from.PatRoll;
                break;
        }
    }
}
