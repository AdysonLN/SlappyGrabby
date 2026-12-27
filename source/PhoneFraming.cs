using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// The offset is from the head. Only your own selfie has a live lens, in the world's axes.
internal readonly record struct PhoneShot(Vector3 Offset, (Vector3 Eye, Vector3 Way, Vector3 Up, float Fov)? Lens = null, float Aspect = 0);

internal sealed partial class Phone {
    private Vector2? phoneFrameRequest;
    private Vector2 phoneFramePan;
    private float phoneViewDistance = 1;
    private bool phoneLockDistance = true;

    private (Vector3 Eye, Vector3 Way, Vector3 Up, float Fov)? SelfieLens() =>
        SelfieUp && phoneCamera.OnPhone && CameraPosition(out var eye) && CameraOrbit(out var way, out _)
            ? (eye, way, config.PhoneFlipCamera ? myPhoneUp : Vector3.UnitY, phoneFovNow) : null;

    /// <summary>What the hand shows a sign to. No phone: straight out in front.</summary>
    internal PhoneShot ShotFor(nint actor, bool withLens) {
        var ahead = new Vector3(0, 0, .6f);
        if(SelfActor()?.Address != actor)
            return new(RemoteFor(actor) is { Phone.PhoneUp: true } r && float.IsFinite(r.Phone.PhoneOffsetShown.X) ? r.Phone.PhoneOffsetShown : ahead);
        if(!IsOut) return new(ahead);
        var offset = SelfieUp && myArmKnown && float.IsFinite(myLiveOffset.X) ? myLiveOffset : phoneOffset;
        return withLens && SelfieLens() is { } lens ? new(offset, lens, MathF.Min(phoneShape.Aspect, phoneShape.Screen)) : new(offset);
    }

    /// <summary>The lens of the phone you hold up, while what you see is its picture. Null: it isn't.</summary>
    internal HandleLens? LensNow() {
        if(SelfieLens() is not { } lens) return null;
        var view = ImGui.GetMainViewport();
        var (across, up) = PhoneAxes(-lens.Way, lens.Up);
        return new(lens.Eye, lens.Way, across, up, lens.Fov, view.Pos, view.Size);
    }

    internal static float SelfieLensDistance(float reach, float scale, float toward, float distance) =>
        Math.Clamp((MathF.Max(reach, .36f * scale) - toward * scale) * distance, .23f * scale, 3f);

    internal Vector2 Angles() {
        var way = phoneCam == 0 ? GameCameraWay : GameCameraLook;
        return new(WrapPi(MathF.Atan2(way.X, way.Z) - myBodyYaw), MathF.Asin(Math.Clamp(way.Y, -1, 1)));
    }

    // Requests are consumed once, so subsequent mouse movement stays native.
    private void ApplyPhoneFrame() {
        if(phoneFrameRequest is not { } target || !myBodyYawKnown || !GameCameraKnown) return;
        if(!phoneCamera.Turn(phoneCamera.TurnSign * WrapPi(target.X - Angles().X), phoneCam == 0 ? -target.Y : target.Y)) return;
        phoneFrameRequest = null;
        selfieAiming = selfieAimReturning = selfieTurnStarted = false;
        selfieAimYaw = selfieAimPitch = 0;
        selfieRound = target.X;
    }

    /// <summary>The camera back as the phone comes out: facing you level, at arm's length (the stick away), 1x, not panned.</summary>
    internal void ResetFraming() {
        phoneFrameRequest = Vector2.Zero;
        phoneFramePan = default;
        phoneViewDistance = 1;
        selfieFar = 1;
        if(config.PhoneStick) { config.PhoneStick = false; selfieStickDirty = true; }
        phoneLockDistance = true;
        phoneFovNow = Math.Clamp(config.PhoneFovStart, FovLow, FovHigh);
    }

    internal float OrbitYaw(float yaw) => phoneCam == 0 && !SelfieAimed ? selfieRound : yaw;
    internal void FrameAt(float yaw, float pitch) => phoneFrameRequest = new(yaw, pitch);
    internal bool DistanceLocked => phoneLockDistance;
    internal void LockDistance(bool locked) => phoneLockDistance = locked;
    internal Vector2 Pan => phoneFramePan;
    internal void PanTo(Vector2 pan) => phoneFramePan = pan;
    internal void ViewAngle(float fov) => phoneFovNow = fov;
}

internal sealed partial class PhonePoser {
    private static Quaternion PhoneLookTurn(Vector3 ray, Quaternion frame, PhonePose p, float share, float limit) {
        var facing = Vector3.Transform(Vector3.UnitZ, frame);
        // Rotate the eye offset with the skull. Solve from the pivot:
        // the vector to the lens has a fixed up component in head space.
        var forward = MathF.Sqrt(MathF.Max(0, ray.LengthSquared() - p.EyesUp * p.EyesUp));
        var from = SafeNormal(Vector3.Transform(new Vector3(0, p.EyesUp, MathF.Max(forward, p.EyesForward)), frame), facing);
        var to = SafeNormal(ray, from);
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(from, to), -1, 1));
        var most = Math.Clamp(MathF.Min(limit, p.LookMost), 0, 120) * MathF.PI / 180;
        var turn = FromTo(from, to);
        // Give each joint its share of the full remaining angle before
        // limiting it. Large side angles used to starve the neck.
        var fraction = MathF.Min(Math.Clamp(share, 0, 1), most / MathF.Max(angle, .0001f));
        return Quaternion.Slerp(Quaternion.Identity, turn, fraction);
    }
}

internal sealed partial class PhoneToolbar {
    private void DrawPhoneFraming() {
        if(!ImGui.BeginPopup("##phoneFrame")) return;
        var selfie = phone.Mode == 0;
        var limit = selfie ? phoneCamera.SelfieMostDown : 75 * MathF.PI / 180;
        var upper = selfie ? phoneCamera.SelfieMostUp : 75 * MathF.PI / 180;
        var angle = phone.Angles();
        const float degree = MathF.PI / 180;
        ImGui.TextColored(Look.Teal, selfie ? "Selfie framing" : "Rear camera");
        var size = new Vector2(ImGui.GetFontSize() * 5.4f, ImGui.GetFrameHeight());
        if(ImGui.Button(selfie ? "Low" : "Down", size)) phone.FrameAt(0, -MathF.Min(limit, 55 * degree));
        ImGui.SameLine();
        if(ImGui.Button("Level", size)) phone.FrameAt(0, 0);
        ImGui.SameLine();
        if(ImGui.Button(selfie ? "High" : "Up", size)) phone.FrameAt(0, MathF.Min(upper, 55 * degree));
        ImGui.PushItemWidth(size.X * 2.1f);
        var yaw = phone.OrbitYaw(angle.X) / degree;
        var pitch = angle.Y / degree;
        var moved = false;
        if(selfie) {
            var left = config.PhoneRightHand ? phone.SelfieMostRight : phone.SelfieMostLeft;
            var right = config.PhoneRightHand ? phone.SelfieMostLeft : phone.SelfieMostRight;
            moved = ImGui.SliderFloat("Orbit", ref yaw, -right / degree, left / degree, "%.0f deg");
        }
        moved |= ImGui.SliderFloat(selfie ? "Elevation" : "Pitch", ref pitch, -limit / degree, upper / degree, "%.0f deg");
        if(moved) phone.FrameAt(yaw * degree, pitch * degree);
        if(selfie) {
            // (one distance, the wheel's too: the arm bent to stretched, then - past its reach - the stick short to long)
            var distance = phone.Distance;
            var said = phone.SelfieStickOn ? FormattableString.Invariant($"Stick {phone.SelfieStickLength:0.00} m") : $"Arm {MathF.Round(distance * 100):0}%%";
            if(ImGui.SliderFloat("Distance", ref distance, 0, 2, said, ImGuiSliderFlags.NoInput)) phone.SetDistance(distance);
            if(ImGui.IsItemDeactivatedAfterEdit()) phone.SaveStickLength();
            var locked = phone.DistanceLocked;
            if(ImGui.Checkbox("Keep distance while orbiting", ref locked)) phone.LockDistance(locked);
            var pose = config.PhoneSelfie;
            if(ImGui.Checkbox("Look at lens", ref pose.Look)) Save();
            ImGui.SameLine();
            if(ImGui.Checkbox("Eyes", ref pose.Eyes)) Save();
        }
        if(!selfie) {
            ImGui.SliderFloat("Walking shake", ref config.PhoneShake, 0, 2, "%.1fx");
            if(ImGui.IsItemDeactivatedAfterEdit()) Save();
        }
        var pan = phone.Pan;
        var panned = ImGui.SliderFloat("Horizontal", ref pan.X, -.28f, .28f, "%.2f m");
        panned |= ImGui.SliderFloat("Vertical", ref pan.Y, -.45f, .3f, "%.2f m");
        if(panned) phone.PanTo(pan);
        var fov = phone.Fov / degree;
        if(ImGui.SliderFloat("View angle", ref fov, phone.FovLow / degree, phone.FovHigh / degree, "%.0f deg"))
            phone.ViewAngle(fov * degree);
        ImGui.PopItemWidth();
        if(ImGui.Button("Reset framing")) phone.ResetFraming();
        ImGui.SameLine();
        if(ImGui.Button("Done")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }
}
