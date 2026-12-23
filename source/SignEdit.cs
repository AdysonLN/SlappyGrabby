using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Hand sign edit mode: two handles on each raised sign hand. The hand's - drag it with the left button to move the hand,
// hold the right button and drag to turn it (Shift: roll), the wheel over it to bring it nearer or further. The elbow's -
// drag it to swing the elbow round (the arm's way to the hand). Ctrl held: the other hand gets the same, mirrored.
// Kept per sign and per hand (Settings.SignEdits), on top of the sign's own place and its animation: a move (arm lengths),
// a turn round the wrist - and, on ones made before the arm went by itself (HandPlaceArm.cs), the elbow's pull -, all in the body's frame. Pairs are sent the one for the sign that's up ("hsga").
public sealed partial class Plugin {
    private readonly record struct SignEditData(Vector3 Move, Quaternion Turn, Vector3 Elbow, float Swing = 0) {   // (Swing: the elbow's, ElbowHandle.cs)
        public static readonly SignEditData None = new(Vector3.Zero, Quaternion.Identity, Vector3.Zero);
        public bool Nothing => Move == Vector3.Zero && Swing == 0 && Elbow.LengthSquared() < 1e-8f && Turn.X * Turn.X + Turn.Y * Turn.Y + Turn.Z * Turn.Z < 1e-10f;
        // (the other hand's: across the body's middle - x the other way, the turn mirrored with it)
        public SignEditData Mirrored => new(new(-Move.X, Move.Y, Move.Z), new(Turn.X, -Turn.Y, -Turn.Z, Turn.W), new(-Elbow.X, Elbow.Y, Elbow.Z), Swing);
    }

    private int signGizmoDrag = -1;        // (which hand's is in hand)
    private bool signGizmoFresh;           // (...just taken: not moved yet)
    private nint signGizmoDragOf;          // (...whose)
    private CrowdOne? signGizmoOf;         // (the handles being drawn are someone else's in your shot: theirs is the edit)
    private bool signGizmoTurning;
    private bool signGizmoBusy;            // (a handle under the mouse or in hand: no grabbing through it)
    private bool signEditDirty;

    private static string SignEditKey(Gesture kind, int side, bool phone = false) => (phone ? "phone:" : "") + $"{(int)kind}:{side}";

    private static SignEditData? SignEditRead(float[]? e) {
        if(e == null || e.Length is not (7 or 10 or 11)) return null;
        return SignEditClamp(new(new Vector3(e[0], e[1], e[2]), new Quaternion(e[3], e[4], e[5], e[6]), e.Length >= 10 ? new Vector3(e[7], e[8], e[9]) : Vector3.Zero, e.Length == 11 ? e[10] : 0));
    }

    /// <summary>The edit on this sign hand: yours from your settings, a pair's as they sent it.</summary>
    private SignEditData? SignEditOf(nint actor, SignArm arm) {
        if(arm.Choice.Duo != null) return null;
        if(SelfActor() is { } me && me.Address == actor)
            return SignEditRead(MySignEdit(arm.Choice.Kind, arm.Side, phoneUp));
        if(CrowdOf(actor) is { } one && one.Sign.Kind == arm.Choice.Kind) {
            arm.EditFrame = renderFrame;   // (someone in your shot: as you've moved it - eased out of as it's lowered, below)
            return arm.EditShown = CrowdEdit(one, arm.Choice.Kind, arm.Side);
        }
        // (a pair's: eased toward what they last sent - it comes a few times a second while they drag a handle, and
        // taken as it came the hand jumped from one to the next)
        SignEditData? said = RemoteFor(actor) is { } remote && remote.RaisedSign?.Kind == arm.Choice.Kind && remote.SignEdit[arm.Side] is { } t
            // (the elbow's pull with an angle is only for an older plugin: here the angle)
            ? new SignEditData(t.Move, t.Turn, remote.SignSwing[arm.Side] != 0 ? UsualSignEdit(arm.Placed, arm.Choice.Kind, arm.Side, remote.PhoneUp).Elbow : t.Elbow, remote.SignSwing[arm.Side]) : null;
        if(arm.EditFrame == renderFrame) return arm.EditShown;
        var first = arm.EditFrame < 0;
        arm.EditFrame = renderFrame;
        if(first || (said == null && arm.EditShown == null)) return arm.EditShown = said;
        var from = arm.EditShown ?? SignEditData.None;
        var to = said ?? SignEditData.None;
        var k = 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9);
        var shown = new SignEditData(Vector3.Lerp(from.Move, to.Move, k), Quaternion.Normalize(Quaternion.Slerp(from.Turn, to.Turn, k)), Vector3.Lerp(from.Elbow, to.Elbow, k),
            MathF.Abs(SwingWrap(to.Swing - from.Swing)) < 1e-3f ? to.Swing : SwingBetween(from.Swing, to.Swing, k));
        // (there, and nothing said any more: none again)
        if(said == null && shown.Swing == 0 && shown.Move.LengthSquared() < 1e-8f && shown.Elbow.LengthSquared() < 1e-8f && MathF.Abs(shown.Turn.W) > .99999f) return arm.EditShown = null;
        return arm.EditShown = shown;
    }

    private static SignEditData? SignEditClamp(SignEditData e) {
        var (move, turn, elbow) = (e.Move, e.Turn, e.Elbow);
        if(!float.IsFinite(move.LengthSquared()) || !float.IsFinite(turn.LengthSquared()) || turn.LengthSquared() < 1e-6f || !float.IsFinite(elbow.LengthSquared())) return null;
        if(move.Length() > 2f) move = Vector3.Normalize(move) * 2f;   // (anywhere the arm reaches - PoseSign keeps it in reach)
        if(elbow.Length() > 3f) elbow = Vector3.Normalize(elbow) * 3f;
        return new(move, Quaternion.Normalize(turn), elbow, SwingWrap(e.Swing));
    }

    /// <summary>An edit set on one hand - and, Ctrl held, on the other, mirrored (a two-handed sign's: DragPair).</summary>
    private void SetSignEdit(Gesture kind, int side, SignEditData edit, bool mirror) {
        if(SignEditClamp(edit) is not { } e) return;
        if(signGizmoOf is { } one) {
            one.Edits[(kind, side)] = e;
            if(mirror) one.Edits[(kind, 1 - side)] = e.Mirrored;
            return;
        }
        Store(side, e);
        if(mirror) Store(1 - side, e.Mirrored);
        signEditDirty = true;

        void Store(int s, SignEditData d) =>
            config.SignEdits[SignEditKey(kind, s, phoneUp)] = SignEditKept(d);
    }

    private static float[] SignEditKept(SignEditData d) => d.Swing == 0
        ? new[] { d.Move.X, d.Move.Y, d.Move.Z, d.Turn.X, d.Turn.Y, d.Turn.Z, d.Turn.W, d.Elbow.X, d.Elbow.Y, d.Elbow.Z }
        : new[] { d.Move.X, d.Move.Y, d.Move.Z, d.Turn.X, d.Turn.Y, d.Turn.Z, d.Turn.W, d.Elbow.X, d.Elbow.Y, d.Elbow.Z, d.Swing };

    /// <summary>Someone in your shot: where you've put that hand of theirs, else where the sign has it.</summary>
    private static SignEditData? CrowdEdit(CrowdOne one, Gesture kind, int side) =>
        one.Edits.TryGetValue((kind, side), out var own) ? own : SignEditDefaults.TryGetValue(SignEditKey(kind, side), out var usual) ? SignEditRead(usual) : null;

    private void ResetSignEdit(Gesture kind, bool phone = false) {
        var gone = config.SignEdits.Remove(SignEditKey(kind, 0, phone)) | config.SignEdits.Remove(SignEditKey(kind, 1, phone));
        if(gone) Save();
    }

    /// <summary>The edit a sign comes with (SignEditDefaults.cs).</summary>
    private static SignEditData UsualSignEdit(PlacedHand placed, Gesture kind, int side, bool phone) {
        var key = SignEditKey(kind, side, phone);
        if(placed.UsualOf == key) return placed.Usual;
        placed.UsualOf = key;
        return placed.Usual = SignEditDefaults.TryGetValue(key, out var usual) && SignEditRead(usual) is { } e ? e : SignEditData.None;
    }

    private bool HasSignEdit(Gesture kind) => config.SignEdits.ContainsKey(SignEditKey(kind, 0)) || config.SignEdits.ContainsKey(SignEditKey(kind, 1));

    // ---------------------------------------------------------------- sync

    private string SignEditState(SignChoice sign) {
        if(sign.Kind == Gesture.None) return string.Empty;
        var sb = new StringBuilder();
        float left = 0, right = 0;
        for(var side = 0; side < 2; side++) {
            if((sign.ActiveSides & (1 << side)) == 0 || SignEditRead(MySignEdit(sign.Kind, side, phoneUp)) is not { } e) continue;
            // (where it really is: a pair with an older plugin puts it there as said)
            if(SelfActor() is { } me && signArms.TryGetValue((me.Address, side), out var arm) && arm.Choice.Kind == sign.Kind) {
                e = e with { Move = arm.Placed.Taken(e.Move) };
                if(e.Swing != 0) e = e with { Elbow = ElbowPull(arm.Joints.Way) };
            }
            if(side == 0) left = e.Swing; else right = e.Swing;
            sb.Append(sb.Length == 0 ? ",\"hsga\":[" : ",").Append('[').Append(side);
            foreach(var v in new[] { e.Move.X, e.Move.Y, e.Move.Z, e.Turn.X, e.Turn.Y, e.Turn.Z, e.Turn.W, e.Elbow.X, e.Elbow.Y, e.Elbow.Z })
                sb.Append(',').Append(v.ToString("0.####", CultureInfo.InvariantCulture));
            sb.Append(']');
        }
        if(sb.Length > 0) sb.Append(']');
        SwingState(sb, "hsgw", left, right);
        return sb.ToString();
    }

    private static void ReceiveSignEdit(RemotePlayer remote, JsonElement d) {
        remote.SignEdit[0] = remote.SignEdit[1] = null;
        (remote.SignSwing[0], remote.SignSwing[1]) = ReceiveSwing(d, "hsgw");
        if(!d.TryGetProperty("hsga", out var list) || list.ValueKind != JsonValueKind.Array) return;
        foreach(var a in list.EnumerateArray()) {
            if(a.ValueKind != JsonValueKind.Array || a.GetArrayLength() is not (8 or 11) || !a[0].NumInt32(out var side) || side is < 0 or > 1) continue;
            var v = new float[a.GetArrayLength() - 1];
            var ok = true;
            for(var i = 0; i < v.Length; i++) ok &= a[i + 1].NumSingle(out v[i]);
            if(ok && SignEditRead(v) is { } e) remote.SignEdit[side] = (e.Move, e.Turn, e.Elbow);
        }
    }

    // ---------------------------------------------------------------- the handles

    /// <summary>(Each frame, before the clicks are looked at) the handles on your raised sign hands - and the drags on them.</summary>
    private void DrawSignGizmos() {
        signGizmoBusy = false;
        var choice = phoneUp ? PhoneSignChoice() : characterSign;
        var editing = phoneUp ? !GameGui.GameUiHidden : signsWindow.IsOpen && duoState == null;
        if(!editing || SelfActor() is not { } me) { EndSignDrag(); return; }
        // (yours - and those of whoever's sign is open in the list of people around)
        var held = choice.Kind != Gesture.None && SignHandles(me.Address, choice);
        if(phoneUp && crowdPosing is { } one && !crowdPosingFace && one.Sign.Kind != Gesture.None && CrowdOf(one.Who) == one) {
            signGizmoOf = one;
            try { held |= SignHandles(one.Who, one.Sign); } finally { signGizmoOf = null; }
        }
        if(!held) EndSignDrag();
    }

    /// <summary>One character's handles. True: one of them's in hand.</summary>
    private bool SignHandles(nint who, SignChoice choice) {
        if(!Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var io = ImGui.GetIO();
        var scale = UiScale;
        var anyHeld = false;
        for(var side = 0; side < 2; side++) {
            if((choice.ActiveSides & (1 << side)) == 0 || !signArms.TryGetValue((who, side), out var arm) || arm.Choice.Kind != choice.Kind || renderFrame - arm.GizmoFrame > 3) continue;
            var frame = Quaternion.Normalize(rootTurn * arm.GizmoHeading);
            var edit = SignEditOf(who, arm) ?? SignEditData.None;
            var hand = rootAt + Vector3.Transform(arm.GizmoAt * rootScale, rootTurn);
            anyHeld |= Handle(side, hand, 22f * scale, 0xFF40D8FF);

            bool Handle(int s, Vector3 world, float radius, uint lit) {
                if(!GameGui.WorldToScreen(world, out var screen) && !PhoneHandleProjection(world, out screen, out _, out _)) return false;
                if(phoneUp && phoneCam == 0) {
                    // Allow recovery of a wrist beyond a tight crop.
                    var viewport = ImGui.GetMainViewport();
                    var edge = new Vector2(radius + 4 * scale);
                    screen = Vector2.Clamp(screen, viewport.Pos + edge, viewport.Pos + viewport.Size - edge);
                }
                var mine = signGizmoDragOf == who && signGizmoDrag == s;
                // (the hand itself lit, the preview on - else a circle; either only while the mouse is near)
                var off = Vector2.Distance(io.MousePos, screen) - radius;
                var ownHand = HandleReady(who, s, PosePart.Hand) && MouseOffHand(who, s, io.MousePos, out off);
                var circle = !ownHand || !HandleSeen(who, s, PosePart.Hand);
                if(!mine && off > 50 * scale) return false;
                if(ownHand) {
                    LightHandle(who, s, PosePart.Hand, off, off <= 3 * scale, mine);
                    if(!mine && off > 3 * scale && !circle) return false;
                }
                // (what takes the mouse: under it, on the hand)
                ImGui.SetNextWindowPos((ownHand && (mine || off <= 3 * scale) ? io.MousePos : screen) - new Vector2(radius), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse;
                var held = false;
                var hovered = false;
                if(ImGui.Begin($"##signgizmo{s}{(signGizmoOf == null ? "" : "o")}", flags)) {
                    ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
                    hovered = ImGui.IsItemHovered();
                    if(ImGui.IsItemActivated()) {
                        signGizmoDrag = s;
                        signGizmoFresh = true;
                        signGizmoDragOf = who;
                        signGizmoTurning = ImGui.IsMouseDown(ImGuiMouseButton.Right);
                        mine = true;
                    }
                    held = ImGui.IsItemActive() && mine;
                    if(hovered || held) {
                        signGizmoBusy = true;
                        PluginTip.Show("Hand", "The arm follows.", ("Move", "LMB + drag"), ("Rotate", "RMB + drag"),
                            ("Roll", "Shift + RMB"), ("Depth", "Wheel"), (PairedSign(arm.Choice.Kind) ? "Both hands together" : "Mirror other hand", "Ctrl"));
                    }
                    if(held && io.MouseDelta != Vector2.Zero) {
                        // (taken from where the hand really is, and the arm going by itself from now on)
                        edit = edit with { Move = signGizmoFresh ? arm.Placed.Taken(edit.Move) : edit.Move, Elbow = arm.Placed.Usual.Elbow };
                        DragSignHand(who, arm, world, frame, rootTurn, rootScale, io.MouseDelta, signGizmoTurning, io.KeyShift, io.KeyCtrl, edit, signGizmoFresh);
                        signGizmoFresh = false;
                    } else if(hovered && io.MouseWheel != 0)
                        PushSignHand(who, arm, world, rootTurn, rootScale, io.MouseWheel, io.KeyCtrl, edit with { Move = arm.Placed.Taken(edit.Move), Elbow = arm.Placed.Usual.Elbow });
                }
                ImGui.End();
                ImGui.PopStyleVar();
                if(!circle) return held;
                var draw = ImGui.GetForegroundDrawList();
                draw.AddCircleFilled(screen, radius, held ? (lit & 0x00FFFFFFu) | 0x70000000u : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
                draw.AddCircle(screen, radius, held || hovered ? lit : 0xE0FFFFFFu, 0, 2.5f * scale);
                return held;
            }
        }
        // (the elbows: once no hand's under the mouse)
        for(var side = 0; side < 2; side++) {
            if((choice.ActiveSides & (1 << side)) == 0 || !signArms.TryGetValue((who, side), out var arm) || arm.Choice.Kind != choice.Kind) continue;
            var edit = SignEditOf(who, arm) ?? SignEditData.None;
            var both = choice.ActiveSides == 3 && signArms.TryGetValue((who, 1 - side), out var other) && other.Choice.Kind == choice.Kind;
            if(ElbowHandle(signGizmoOf == null ? "sign" : "crowd", who, side, arm.Joints, edit.Swing, arm.Choice.Kind == Gesture.CrossedArms ? edit.Swing : arm.Placed.Shown.Swing, both, out var swing)) {
                SetSignEdit(choice.Kind, side, edit with { Swing = swing, Elbow = arm.Placed.Usual.Elbow }, false);
                if(both && io.KeyCtrl && signArms.TryGetValue((who, 1 - side), out var too))
                    SetSignEdit(choice.Kind, 1 - side, (SignEditOf(who, too) ?? SignEditData.None) with { Swing = swing, Elbow = too.Placed.Usual.Elbow }, false);
            }
            anyHeld |= elbowDrag is { } drag && drag.Who == who && drag.Side == side;
        }
        return anyHeld;
    }

    private void EndSignDrag() {
        signGizmoDrag = -1;
        if(!signEditDirty) return;
        signEditDirty = false;
        Save();
    }

    /// <summary>The screen's two ways at a point in the world: how many pixels a metre along each world axis moves it.</summary>
    private bool ScreenWays(Vector3 world, out Vector3 right, out Vector3 down) {
        if(PhoneHandleProjection(world, out _, out right, out down)) return true;
        right = down = default;
        if(!GameGui.WorldToScreen(world, out var at)) return false;
        const float step = 0.05f;
        var ok = GameGui.WorldToScreen(world + Vector3.UnitX * step, out var x) & GameGui.WorldToScreen(world + Vector3.UnitY * step, out var y)
                 & GameGui.WorldToScreen(world + Vector3.UnitZ * step, out var z);
        if(!ok) return false;
        right = new Vector3(x.X - at.X, y.X - at.X, z.X - at.X) / step;
        down = new Vector3(x.Y - at.Y, y.Y - at.Y, z.Y - at.Y) / step;
        return right.LengthSquared() > 1e-6f && down.LengthSquared() > 1e-6f;
    }

    /// <summary>The least move in the world that keeps a point under the mouse: in the screen's plane.</summary>
    private bool ScreenMove(Vector3 world, Vector2 mouse, out Vector3 move) {
        move = default;
        if(!ScreenWays(world, out var right, out var down)) return false;
        float a11 = Vector3.Dot(right, right), a12 = Vector3.Dot(right, down), a22 = Vector3.Dot(down, down);
        var det = a11 * a22 - a12 * a12;
        if(MathF.Abs(det) < 1e-9f) return false;
        move = (mouse.X * a22 - mouse.Y * a12) / det * right + (mouse.Y * a11 - mouse.X * a12) / det * down;
        return true;
    }

    // WorldToScreen rejects off-screen samples. Use the lens plane for
    // dragging so even a circle pinned to the edge responds at close range.
    private bool PhoneHandleProjection(Vector3 world, out Vector2 screen, out Vector3 right, out Vector3 down) {
        screen = default;
        right = down = default;
        if(!phoneUp || phoneCam != 0 || !phonePivotKnown ||
            !CameraPosition(out var eye) || !CameraOrbit(out var way, out _)) return false;
        var view = ImGui.GetMainViewport();
        var delta = world - eye;
        var depth = MathF.Max(.08f, -Vector3.Dot(delta, way));
        var (across, up) = PhoneAxes(-way, config.PhoneFlipCamera ? myPhoneUp : Vector3.UnitY);
        var pixels = view.Size.Y / (2 * depth * MathF.Tan(.5f * phoneFovNow));
        right = across * pixels;
        down = -up * pixels;
        screen = view.Pos + view.Size * .5f + new Vector2(Vector3.Dot(delta, right), Vector3.Dot(delta, down));
        return float.IsFinite(screen.X) && float.IsFinite(screen.Y);
    }

    private static Vector3 InBody(SignArm arm, Vector3 worldMove, Quaternion rootTurn, Vector3 rootScale) {
        var model = Vector3.Transform(worldMove, Quaternion.Inverse(rootTurn)) / rootScale;
        return Vector3.Transform(model, Quaternion.Inverse(arm.GizmoHeading)) / arm.GizmoLength;
    }

    private static bool ScaleOk(SignArm arm, Vector3 rootScale) => arm.GizmoLength > 0.001f && rootScale.X > 0.001f && rootScale.Y > 0.001f && rootScale.Z > 0.001f;

    private void DragSignHand(nint who, SignArm arm, Vector3 world, Quaternion frame, Quaternion rootTurn, Vector3 rootScale, Vector2 mouse, bool turning, bool roll, bool mirror,
        SignEditData edit, bool first) {
        if(!ScaleOk(arm, rootScale)) return;
        if(!turning) {
            if(ScreenMove(world, mouse, out var move) && !(mirror && DragPair(who, arm, edit, InBody(arm, move, rootTurn, rootScale) * arm.GizmoLength, Quaternion.Identity, first)))
                SetSignEdit(arm.Choice.Kind, arm.Side, edit with { Move = edit.Move + InBody(arm, move, rootTurn, rootScale) }, mirror);
            return;
        }
        // (a turn: across - round the body's up, down - round the screen's across; Shift - round the line of sight)
        if(!ScreenWays(world, out var right, out var down)) return;
        var camRight = Vector3.Normalize(right);
        var sight = Vector3.Normalize(Vector3.Cross(right, down));
        var up = Vector3.Transform(Vector3.UnitY, frame);
        var degrees = MathF.PI / 180 * 0.45f;
        var turn = roll
            ? Quaternion.CreateFromAxisAngle(sight, mouse.X * degrees)
            : Quaternion.CreateFromAxisAngle(up, mouse.X * degrees) * Quaternion.CreateFromAxisAngle(camRight, mouse.Y * degrees);
        // (in the body's frame: the same turn as seen in the world)
        var inBody = Quaternion.Inverse(frame) * turn * frame;
        if(mirror && DragPair(who, arm, edit, Vector3.Zero, Quaternion.Normalize(inBody), first)) return;
        SetSignEdit(arm.Choice.Kind, arm.Side, edit with { Turn = Quaternion.Normalize(inBody * edit.Turn) }, mirror);
    }

    private void PushSignHand(nint who, SignArm arm, Vector3 world, Quaternion rootTurn, Vector3 rootScale, float wheel, bool mirror, SignEditData edit) {
        if(!ScaleOk(arm, rootScale) || !CameraPosition(out var camera)) return;
        var away = world - camera;
        if(away.LengthSquared() < 1e-6f) return;
        var by = InBody(arm, Vector3.Normalize(away) * (wheel * 0.02f), rootTurn, rootScale);
        if(!(mirror && DragPair(who, arm, edit, by * arm.GizmoLength, Quaternion.Identity, true))) SetSignEdit(arm.Choice.Kind, arm.Side, edit with { Move = edit.Move + by }, mirror);
        EndSignDrag();   // (a wheel step: saved at once)
    }
}
