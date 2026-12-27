using System;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Hand sign edit mode: two handles on each raised sign hand. The hand's - drag it with the left button to move the hand,
// hold the right button and drag to turn it (Shift: roll), the wheel over it to bring it nearer or further. The elbow's -
// drag it to swing the elbow round (the arm's way to the hand). Ctrl held: the other hand gets the same, mirrored.
// Kept per sign and per hand (Settings.SignEdits), on top of the sign's own place and its animation: a move (arm lengths),
// a turn round the wrist - and, on ones made before the arm went by itself (HandPlaceArm.cs), the elbow's pull -, all in the body's frame. Pairs are sent the one for the sign that's up ("hsga").
internal readonly record struct SignEditData(Vector3 Move, Quaternion Turn, Vector3 Elbow, float Swing = 0) {   // (Swing: the elbow's, ElbowHandle.cs)
    public static readonly SignEditData None = new(Vector3.Zero, Quaternion.Identity, Vector3.Zero);
    public bool Nothing => Move == Vector3.Zero && Swing == 0 && Elbow.LengthSquared() < 1e-8f && Turn.X * Turn.X + Turn.Y * Turn.Y + Turn.Z * Turn.Z < 1e-10f;
    // (the other hand's: across the body's middle - x the other way, the turn mirrored with it)
    public SignEditData Mirrored => new(new(-Move.X, Move.Y, Move.Z), new(Turn.X, -Turn.Y, -Turn.Z, Turn.W), new(-Elbow.X, Elbow.Y, Elbow.Z), Swing);
}

// Both hands write to the same place. Someone in the shot keeps their own edits only for that shot.
internal readonly record struct SignEditTarget(nint Who, Gesture Kind, bool Phone, CrowdOne? Crowd);

/// <summary>Loads, saves, mirrors, and smooths per-sign hand position, rotation, and elbow swing overrides for you, crowd, and pairs.</summary>
internal sealed class SignEdits(Settings config, Holds holds, PhoneCrowd phoneCrowd, MouseOwner mouseOwner, Func<nint, RemotePlayer?> RemoteFor, Action Save) {
    private bool signEditDirty;

    /// <summary>The edit on your sign hand: your own, else the sign's default one.</summary>
    private float[]? MySignEdit(Gesture kind, int side, bool phone) {
        var key = SignEditKey(kind, side, phone);
        return config.SignEdits.TryGetValue(key, out var own) ? own : SignEditDefaults.TryGetValue(key, out var usual) ? usual : null;
    }

    /// <summary>The edit on this sign hand: yours from your settings, a pair's as they sent it.</summary>
    internal SignEditData? Of(nint actor, SignArm arm, bool onPhone) {
        if(arm.Choice.Duo != null) return null;
        if(holds.ActingNow.Self is { } me && me.Address == actor)
            return SignEditRead(MySignEdit(arm.Choice.Kind, arm.Side, onPhone));
        if(phoneCrowd.Of(actor) is { } one && one.Sign.Kind == arm.Choice.Kind) {
            arm.BeginEdit(inShot: true);   // (someone in your shot: as you've moved it - eased out of as it's lowered, below)
            return arm.ShowEdit(CrowdEdit(one, arm.Choice.Kind, arm.Side));
        }
        // (a pair's: eased toward what they last sent - it comes a few times a second while they drag a handle, and
        // taken as it came the hand jumped from one to the next)
        SignEditData? said = RemoteFor(actor) is { } remote && remote.Signs.RaisedSign?.Kind == arm.Choice.Kind && remote.Signs.SignEdit[arm.Side] is { } t
            // (the elbow's pull with an angle is only for an older plugin: here the angle)
            ? new SignEditData(t.Move, t.Turn, remote.Signs.SignSwing[arm.Side] != 0 ? UsualSignEdit(arm.Placed, arm.Choice.Kind, arm.Side, remote.Phone.PhoneUp).Elbow : t.Elbow, remote.Signs.SignSwing[arm.Side]) : null;
        if(arm.EditFrame == renderFrame) return arm.EditShown;
        var first = arm.EditFrame < 0;
        arm.BeginEdit();
        if(first || (said == null && arm.EditShown == null)) return arm.ShowEdit(said);
        // (followed twice over: it neither jumps nor sets off with a jerk each time they say something - RpSync.cs)
        var seen = arm.EditMotion();
        seen.AimAt(said ?? SignEditData.None);
        seen.Step(lastDt);
        var shown = seen.Shown;
        // (there, and nothing said any more: none again)
        if(said == null && shown.Swing == 0 && shown.Move.LengthSquared() < 1e-8f && shown.Elbow.LengthSquared() < 1e-8f && MathF.Abs(shown.Turn.W) > .99999f) return arm.ShowEdit(null);
        return arm.ShowEdit(shown);
    }

    /// <summary>An edit set on one hand - and, Ctrl held, on the other, mirrored (a two-handed sign's: DragPair).</summary>
    internal void Set(SignEditTarget target, int side, SignEditData edit, bool mirror) {
        if(SignEditClamp(edit) is not { } e) return;
        if(target.Crowd is { } one) {
            one.Edit(target.Kind, side, e);
            if(mirror) one.Edit(target.Kind, 1 - side, e.Mirrored);
            return;
        }
        Store(side, e);
        if(mirror) Store(1 - side, e.Mirrored);
        signEditDirty = true;

        void Store(int s, SignEditData d) =>
            config.SignEdits[SignEditKey(target.Kind, s, target.Phone)] = SignEditKept(d);
    }

    /// <summary>Someone in your shot: where you've put that hand of theirs, else where the sign has it.</summary>
    private static SignEditData? CrowdEdit(CrowdOne one, Gesture kind, int side) =>
        one.EditOf(kind, side) is { } own ? own : SignEditDefaults.TryGetValue(SignEditKey(kind, side), out var usual) ? SignEditRead(usual) : null;

    internal void Reset(Gesture kind, bool phone = false) {
        var gone = config.SignEdits.Remove(SignEditKey(kind, 0, phone)) | config.SignEdits.Remove(SignEditKey(kind, 1, phone));
        if(gone) Save();
    }

    /// <summary>The edit a sign comes with (SignTables.cs).</summary>
    internal static SignEditData UsualSignEdit(PlacedHand placed, Gesture kind, int side, bool phone) {
        var key = SignEditKey(kind, side, phone);
        if(placed.UsualOf == key) return placed.Usual;
        placed.UsualOf = key;
        return placed.Usual = SignEditDefaults.TryGetValue(key, out var usual) && SignEditRead(usual) is { } e ? e : SignEditData.None;
    }

    internal bool Has(Gesture kind, bool phone = false) => config.SignEdits.ContainsKey(SignEditKey(kind, 0, phone)) || config.SignEdits.ContainsKey(SignEditKey(kind, 1, phone));

    // ---------------------------------------------------------------- sync

    internal string State(SignChoice sign, bool onPhone, SignArm? left, SignArm? right) {
        if(sign.Kind == Gesture.None) return string.Empty;
        return SignEditText(Said(0, left), Said(1, right));

        SignEditData? Said(int side, SignArm? arm) {
            if((sign.ActiveSides & (1 << side)) == 0 || SignEditRead(MySignEdit(sign.Kind, side, onPhone)) is not { } e) return null;
            // (where it really is: a pair with an older plugin puts it there as said)
            if(arm != null) {
                e = e with { Move = arm.Placed.Taken(e.Move) };
                if(e.Swing != 0) e = e with { Elbow = ElbowPull(arm.Joints.Way) };
            }
            return e;
        }
    }

    internal static void ReceiveSignEdit(RemotePlayer remote, JsonElement d) {
        (remote.Signs.SignSwing[0], remote.Signs.SignSwing[1]) = ReceiveSwing(d, "hsgw");
        (remote.Signs.SignEdit[0], remote.Signs.SignEdit[1]) = ReadSignEdits(d);
    }

    internal void SignOver() {
        mouseOwner.End(MouseOwner.Kind.Sign);
        SavePending();
    }

    internal bool SavePending() {
        if(!signEditDirty) return false;
        signEditDirty = false;
        Save();
        return true;
    }
}

internal sealed partial class SignHandles(Signs signs, SignEdits edits, SignSelection signSelection, SignsWindow signsWindow, PairEmotes pairEmotes,
    Phone phone, PhoneFaces phoneFaces, PhoneCrowd phoneCrowd, Holds holds, MouseOwner mouseOwner, Grabbing grabbing, HandleGhost handleGhost, HandleScreen handleScreen) {
    /// <summary>(Each frame, before the clicks are looked at) the handles on your raised sign hands - and the drags on them.</summary>
    internal void Draw() {
        var choice = phone.IsOut ? phoneFaces.Sign : signSelection.Mine;
        var editing = phone.IsOut ? !GameGui.GameUiHidden : signsWindow.IsOpen && !pairEmotes.DuoOn;
        if(!editing || holds.ActingNow.Self is not { } me) { edits.SignOver(); return; }
        // (yours - and those of whoever's sign is open in the list of people around)
        var held = choice.Kind != Gesture.None && DrawFor(me.Address, choice, null);
        if(phone.IsOut && phoneCrowd is { Posing: { } one, PosingFace: false } && one.Sign.Kind != Gesture.None && phoneCrowd.Of(one.Who) == one)
            held |= DrawFor(one.Who, one.Sign, one);
        if(!held) edits.SignOver();
    }

    /// <summary>One character's handles. True: one of them's in hand.</summary>
    private bool DrawFor(nint who, SignChoice choice, CrowdOne? crowd) {
        if(!Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var target = new SignEditTarget(who, choice.Kind, phone.IsOut, crowd);
        var io = ImGui.GetIO();
        var scale = UiScale;
        var anyHeld = false;
        for(var side = 0; side < 2; side++) {
            if((choice.ActiveSides & (1 << side)) == 0 || signs.ArmForEdit(who, side, choice.Kind) is not { } arm || renderFrame - arm.GizmoFrame > 3) continue;
            var frame = Quaternion.Normalize(rootTurn * arm.GizmoHeading);
            var edit = edits.Of(who, arm, target.Phone) ?? SignEditData.None;
            var hand = rootAt + Vector3.Transform(arm.GizmoAt * rootScale, rootTurn);
            anyHeld |= Handle(side, hand, 22f * scale, 0xFF40D8FF);

            bool Handle(int s, Vector3 world, float radius, uint lit) {
                if(!GameGui.WorldToScreen(world, out var screen) && !handleScreen.PhoneHandleProjection(world, out screen, out _, out _)) return false;
                if(phone.SelfieUp) {
                    // Allow recovery of a wrist beyond a tight crop.
                    var viewport = ImGui.GetMainViewport();
                    var edge = new Vector2(radius + 4 * scale);
                    screen = Vector2.Clamp(screen, viewport.Pos + edge, viewport.Pos + viewport.Size - edge);
                }
                var handle = new MouseOwner.Handle(MouseOwner.Kind.Sign, who, s);
                var mine = mouseOwner.Owns(handle);
                // (the hand itself lit, the preview on - else a circle; either only while the mouse is near)
                var off = Vector2.Distance(io.MousePos, screen) - radius;
                var ownHand = handleGhost.HandleReady(who, s, PosePart.Hand) && handleGhost.MouseOffHand(who, s, io.MousePos, out off);
                var circle = !ownHand || !handleGhost.HandleSeen(who, s, PosePart.Hand);
                if(!mine && off > 50 * scale) return false;
                if(ownHand) {
                    handleGhost.LightHandle(who, s, PosePart.Hand, off, off <= 3 * scale, mine);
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
                if(ImGui.Begin($"##signgizmo{s}{(crowd == null ? "" : "o")}", flags) && (mine || mouseOwner.Dragging == null)) {
                    ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
                    hovered = ImGui.IsItemHovered();
                    if(ImGui.IsItemActivated() && mouseOwner.TryTake(handle, right: !ImGui.IsMouseClicked(ImGuiMouseButton.Left))) mine = true;
                    held = ImGui.IsItemActive() && mine;
                    if(hovered || held) {
                        mouseOwner.BlockGrab();
                        PluginTip.Show("Hand", "The arm follows.", ("Move", "LMB + drag"), ("Rotate", "RMB + drag"),
                            ("Roll", "Shift + RMB"), ("Depth", "Wheel"), (PairedSign(arm.Choice.Kind) ? "Both hands together" : "Mirror other hand", "Ctrl"));
                    }
                    if(held && io.MouseDelta != Vector2.Zero) {
                        // (taken from where the hand really is, and the arm going by itself from now on)
                        var first = mouseOwner.TakeFirstMove(handle);
                        edit = edit with { Move = first ? arm.Placed.Taken(edit.Move) : edit.Move, Elbow = arm.Placed.Usual.Elbow };
                        DragSignHand(target, arm, world, frame, rootTurn, rootScale, io.MouseDelta, mouseOwner.Right, io.KeyShift, io.KeyCtrl, edit, first);
                    } else if(hovered && io.MouseWheel != 0)
                        PushSignHand(target, arm, world, rootTurn, rootScale, io.MouseWheel, io.KeyCtrl, edit with { Move = arm.Placed.Taken(edit.Move), Elbow = arm.Placed.Usual.Elbow });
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
            if((choice.ActiveSides & (1 << side)) == 0 || signs.ArmForEdit(who, side, choice.Kind) is not { } arm) continue;
            var edit = edits.Of(who, arm, target.Phone) ?? SignEditData.None;
            var other = choice.ActiveSides == 3 ? signs.ArmForEdit(who, 1 - side, choice.Kind) : null;
            if(grabbing.ElbowHandle(crowd == null ? "sign" : "crowd", who, side, arm.Joints, edit.Swing, other != null, out var swing)) {
                edits.Set(target, side, edit with { Swing = swing, Elbow = arm.Placed.Usual.Elbow }, false);
                if(other != null && io.KeyCtrl)
                    edits.Set(target, 1 - side, (edits.Of(who, other, target.Phone) ?? SignEditData.None) with { Swing = swing, Elbow = other.Placed.Usual.Elbow }, false);
            }
            anyHeld |= mouseOwner.Owns(MouseOwner.Kind.Elbow, who, side);
        }
        return anyHeld;
    }

    private static Vector3 InBody(SignArm arm, Vector3 worldMove, Quaternion rootTurn, Vector3 rootScale) {
        var model = Vector3.Transform(worldMove, Quaternion.Inverse(rootTurn)) / rootScale;
        return Vector3.Transform(model, Quaternion.Inverse(arm.GizmoHeading)) / arm.GizmoLength;
    }

    private static bool ScaleOk(SignArm arm, Vector3 rootScale) => arm.GizmoLength > 0.001f && rootScale.X > 0.001f && rootScale.Y > 0.001f && rootScale.Z > 0.001f;

    private void DragSignHand(SignEditTarget target, SignArm arm, Vector3 world, Quaternion frame, Quaternion rootTurn, Vector3 rootScale, Vector2 mouse, bool turning, bool roll, bool mirror,
        SignEditData edit, bool first) {
        if(!ScaleOk(arm, rootScale)) return;
        if(!turning) {
            if(handleScreen.ScreenMove(world, mouse, out var move) && !(mirror && DragPair(target, arm, edit, InBody(arm, move, rootTurn, rootScale) * arm.GizmoLength, Quaternion.Identity, first)))
                edits.Set(target, arm.Side, edit with { Move = edit.Move + InBody(arm, move, rootTurn, rootScale) }, mirror);
            return;
        }
        // (a turn: across - round the body's up, down - round the screen's across; Shift - round the line of sight)
        if(!handleScreen.ScreenWays(world, out var right, out var down)) return;
        var camRight = Vector3.Normalize(right);
        var sight = Vector3.Normalize(Vector3.Cross(right, down));
        var up = Vector3.Transform(Vector3.UnitY, frame);
        var degrees = MathF.PI / 180 * 0.45f;
        var turn = roll
            ? Quaternion.CreateFromAxisAngle(sight, mouse.X * degrees)
            : Quaternion.CreateFromAxisAngle(up, mouse.X * degrees) * Quaternion.CreateFromAxisAngle(camRight, mouse.Y * degrees);
        // (in the body's frame: the same turn as seen in the world)
        var inBody = Quaternion.Inverse(frame) * turn * frame;
        if(mirror && DragPair(target, arm, edit, Vector3.Zero, Quaternion.Normalize(inBody), first)) return;
        edits.Set(target, arm.Side, edit with { Turn = Quaternion.Normalize(inBody * edit.Turn) }, mirror);
    }

    private void PushSignHand(SignEditTarget target, SignArm arm, Vector3 world, Quaternion rootTurn, Vector3 rootScale, float wheel, bool mirror, SignEditData edit) {
        if(!ScaleOk(arm, rootScale) || !CameraPosition(out var camera)) return;
        var away = world - camera;
        if(away.LengthSquared() < 1e-6f) return;
        var by = InBody(arm, Vector3.Normalize(away) * (wheel * 0.02f), rootTurn, rootScale);
        if(!(mirror && DragPair(target, arm, edit, by * arm.GizmoLength, Quaternion.Identity, true))) edits.Set(target, arm.Side, edit with { Move = edit.Move + by }, mirror);
        edits.SignOver();   // (a wheel step: saved at once)
    }
}
