using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private Vector2? phoneFrameRequest;
    private Vector2 phoneFramePan;
    private float phoneViewDistance = 1;
    private bool phoneLockDistance = true;

    // Keep an orthonormal image plane, including steep shots where the
    // projection of the vertical axis is very short.
    private static (Vector3 Right, Vector3 Up) PhoneAxes(Vector3 view, Vector3 vertical) {
        var right = Vector3.Cross(view, vertical);
        if(right.LengthSquared() < 1e-8f)
            right = Vector3.Cross(view, MathF.Abs(view.Z) < .9f ? Vector3.UnitZ : Vector3.UnitX);
        right = SafeNormal(right, Vector3.UnitX);
        return (right, SafeNormal(Vector3.Cross(right, view), vertical));
    }

    private static float SelfieLensDistance(float reach, float scale, float toward, float distance) =>
        Math.Clamp((MathF.Max(reach, .36f * scale) - toward * scale) * distance, .23f * scale, 3f);

    // Work in arm lengths in a mirrored chest frame. Keep the arm forward
    // and on its own side, even when the camera is inside the reach sphere.
    private static Vector3 SelfieWrist(Vector3 shoulder, Vector3 lens, Vector3 back, Vector3 vertical,
        float side, float reach, float fov, float aspect, Vector3 lateral, Vector3 forward, out Vector3 outside) {
        var (right, up) = PhoneAxes(-back, vertical);
        var slope = MathF.Tan(.5f * fov);
        var edge = Vector3.Normalize(right * side + back * (slope * aspect));
        var bottom = Vector3.Normalize(-up + back * slope);
        var towards = (lens - shoulder) / reach;
        // A bottom exit at a steep angle can take the hand behind the shoulder.
        // Favour the phone side as the shot gets steeper, with no side swaps.
        var steep = MathF.Abs(Vector3.Dot(back, Vector3.Cross(forward, lateral)));
        var lower = SmoothStep(Math.Clamp((Vector3.Dot(towards, edge - bottom) - .03f) * 4, 0, 1))
            * (1 - SmoothStep(Math.Clamp((steep - .2f) * 2, 0, 1)));
        var normal = Vector3.Normalize(Vector3.Lerp(edge, bottom, lower));
        outside = normal;
        var away = Vector3.Normalize(Vector3.Lerp(right * side, -up, lower));
        var target = towards + .39f * away - .09f * back;
        // When the lens is close to the shoulder, leave space alongside
        // the entire line of sight to the shoulder, not just at the wrist.
        var distance = towards.Length();
        var bias = lateral + .42f * forward;
        var slide = SafeNormal(bias - towards * (Vector3.Dot(bias, towards) / MathF.Max(.001f, distance * distance)), lateral);
        var clearance = .36f / MathF.Max(.45f, distance);
        var near = SmoothStep(Math.Clamp((.92f - distance) / .27f, 0, 1));
        // Project onto the view boundary and the physically reachable region.
        // Leave the forward and lateral constraints in force on every pass.
        Vector3 Fit(Vector3 v, Vector3 plane) {
            for(int i = 0; i < 7; i++) {
                v += plane * MathF.Max(0, .24f - Vector3.Dot(v - towards, plane));
                v += slide * (near * MathF.Max(0, clearance - Vector3.Dot(slide, v)));
                v += slide * MathF.Max(0, .34f - Vector3.Distance(v, towards));
                v += lateral * MathF.Max(0, .16f - Vector3.Dot(v, lateral));
                v += forward * MathF.Max(0, .34f - Vector3.Dot(v, forward));
                // Leave the elbow room to bend around a close lens.
                v *= MathF.Min(1, (.975f - .1f * near) / v.Length());
            }
            return v.LengthSquared() < .65f * .65f ? Vector3.Normalize(v) * .65f : v;
        }
        target = Fit(target, normal);
        // If a wide shot exposes the grip, try a nearby exit. Score the
        // change from the original hold as well as the visible portion.
        var margin = Vector3.Dot(target - towards, normal);
        if(margin < .13f) {
            var best = target;
            var bestCost = (.13f - margin) * (.13f - margin);
            var winner = normal;
            void TryEdge(Vector3 plane) {
                var other = Fit(target, plane);
                var gap = MathF.Max(0, .13f - Vector3.Dot(other - towards, plane));
                var cost = gap * gap + .028f * Vector3.DistanceSquared(other, target);
                if(cost >= bestCost || Vector3.DistanceSquared(other, towards) < .07f) return;
                best = other;
                winner = plane;
                bestCost = cost;
            }
            TryEdge(edge);
            TryEdge(bottom);
            TryEdge(Vector3.Normalize(up + back * slope));
            TryEdge(Vector3.Normalize(-right * side + back * (slope * aspect)));
            target = best;
            outside = winner;
        }
        // Aiming can leave the entire arm inside the frame. Pick the edge
        // that needs the least extra reach without dragging the hand back.
        var wrist = shoulder + reach * target;
        var plane = outside;
        float Extra(Vector3 n) {
            var gap = .145f * reach - Vector3.Dot(wrist - lens, n);
            if(gap <= 0) return 0;
            var shift = SelfieGripShift(n, lateral, forward, gap);
            return shift == Vector3.Zero ? float.MaxValue : shift.LengthSquared();
        }
        var extra = Extra(plane);
        if(extra > .0001f * reach * reach) {
            void Consider(Vector3 n) {
                var test = Extra(n);
                if(test < extra) { extra = test; plane = n; }
            }
            Consider(edge);
            Consider(bottom);
            Consider(Vector3.Normalize(up + back * slope));
            Consider(Vector3.Normalize(-right * side + back * (slope * aspect)));
            outside = plane;
        }
        return wrist;
    }

    private static Vector3 SelfieElbow(Vector3 shoulder, Vector3 wrist, Vector3 lens,
        Vector3 lateral, Vector3 forward, Vector3 up, float reach, float upperFraction = .5f) {
        var axis = SafeNormal(wrist - shoulder, forward);
        var away = (shoulder - lens) / reach;
        away -= axis * Vector3.Dot(axis, away);
        var clear = SmoothStep(Math.Clamp((.55f - away.Length()) * 4, 0, 1));
        var pole = lateral * 1.35f + forward * .35f - up * .78f + away * clear * 2;
        pole -= axis * Vector3.Dot(pole, axis);
        // Keep the elbow outside the ribcage on a low shot. Limit the
        // inward bend in the plane perpendicular to the upper-arm reach.
        var outAxis = lateral - axis * Vector3.Dot(lateral, axis);
        var len = outAxis.LengthSquared();
        if(len > .01f) pole += outAxis * (MathF.Max(0, .08f - Vector3.Dot(pole, lateral)) / len);
        pole = SafeNormal(pole, lateral);
        // Check the whole forearm, especially when looking up along it.
        // Swivel around the reach axis, keeping the wrist stationary.
        var upper = upperFraction * reach;
        var fore = reach - upper;
        var d = Vector3.Distance(wrist, shoulder);
        var along = (upper * upper + d * d - fore * fore) / MathF.Max(.0001f, 2 * d);
        var middle = shoulder + axis * along;
        var radius = MathF.Sqrt(MathF.Max(0, upper * upper - along * along));
        var best = pole;
        var cost = float.MaxValue;
        for(int i = 0; i <= 24; i++) {
            var angle = ((i + 1) / 2) * (i % 2 == 0 ? 1 : -1) * (MathF.PI / 12);
            var bend = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(axis, angle));
            var elbow = middle + radius * bend;
            if(Vector3.Dot(elbow - shoulder, lateral) < .02f * reach ||
                Vector3.Dot(elbow - shoulder, forward) < -.08f * reach) continue;
            var segment = wrist - elbow;
            var closest = elbow + segment * Math.Clamp(Vector3.Dot(lens - elbow, segment) /
                MathF.Max(1e-8f, segment.LengthSquared()), 0, 1);
            var shortfall = MathF.Max(0, .28f - Vector3.Distance(closest, lens) / reach);
            var score = shortfall * shortfall * 5000 + angle * angle;
            if(score < cost) { cost = score; best = bend; }
            if(shortfall == 0) break;
        }
        return best;
    }

    private static Vector3 SelfieGripShift(Vector3 outside, Vector3 lateral, Vector3 forward, float gap) {
        var direction = outside - lateral * MathF.Min(0, Vector3.Dot(outside, lateral))
            - forward * MathF.Min(0, Vector3.Dot(outside, forward));
        var projection = Vector3.Dot(direction, outside);
        // Avoid extending through the body if the chosen plane faces back.
        return projection > .16f ? direction * (gap / projection) : Vector3.Zero;
    }

    // The animation may already have turned the face to look at a target.
    // Drive the neck from the torso independently of that head animation.
    private float selfieNeckYaw;
    private long selfieNeckYawAt;

    private Quaternion SelfieNeckTurn(Vector3 ray, Quaternion chest, Quaternion neck, PhonePose p) {
        var local = SafeNormal(Vector3.Transform(ray, Quaternion.Inverse(chest)), Vector3.UnitZ);
        var flat = MathF.Sqrt(local.X * local.X + local.Z * local.Z);
        var pitch = MathF.Atan2(local.Y, flat);
        // The lens nearly straight above (or below, or behind with little to either side): which side it's on has no
        // steady answer - the chest's sway took it across and the neck swung from one side to the other. The turn to
        // the side fades out there, and is eased.
        static float Ease(float a, float b, float x) { var t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
        var side = MathF.Atan2(local.X, MathF.Max(local.Z, 0) + .001f);
        var sure = Ease(.12f, .45f, flat) * Ease(0, .3f, MathF.Abs(local.X) + MathF.Max(local.Z, 0));
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var dt = selfieNeckYawAt == 0 ? 1f : (float)((now - selfieNeckYawAt) / (double)System.Diagnostics.Stopwatch.Frequency);
        selfieNeckYawAt = now;
        selfieNeckYaw += (side * sure - selfieNeckYaw) * (dt > .5f ? 1 : 1 - MathF.Exp(-dt * 9));
        var yaw = selfieNeckYaw;
        var follow = Math.Clamp(p.NeckShare, 0, 1);
        const float degree = MathF.PI / 180;
        var twist = Math.Clamp(yaw * follow * 1.45f, -44 * degree, 44 * degree);
        var nod = Math.Clamp(pitch * follow * 1.36f, -32 * degree, 30 * degree);
        // A pure yaw spins a nearly vertical neck around its own axis. Add
        // a lateral bend toward the lens and a small forward inclination.
        var lean = -MathF.Sin(yaw) * follow * 25 * degree;
        var inclination = MathF.Abs(MathF.Sin(yaw)) * follow * 9 * degree;
        var want = chest * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, lean)
            * Quaternion.CreateFromYawPitchRoll(twist, inclination - nod, 0);
        var delta = Quaternion.Normalize(want * Quaternion.Inverse(neck));
        var angle = 2 * MathF.Acos(Math.Clamp(MathF.Abs(delta.W), 0, 1));
        var limit = Math.Clamp(p.LookMost, 0, 55) * degree;
        return Quaternion.Slerp(Quaternion.Identity, delta, MathF.Min(Math.Clamp(follow * 3, 0, 1), limit / MathF.Max(.0001f, angle)));
    }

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

    private Vector2 PhoneAngles() {
        var way = phoneCam == 0 ? GameCameraWay : GameCameraLook;
        return new(WrapAngle(MathF.Atan2(way.X, way.Z) - myBodyYaw), MathF.Asin(Math.Clamp(way.Y, -1, 1)));
    }

    // Requests are consumed once, so subsequent mouse movement stays native.
    private unsafe void ApplyPhoneFrame() {
        if(phoneFrameRequest is not { } target || !phoneCamHeld || !myBodyYawKnown || !gameCameraKnown) return;
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        if(camera == null || camera->DirVMin > camera->DirVMax) return;
        phoneFrameRequest = null;
        selfieAiming = selfieAimReturning = selfieTurnStarted = false;
        selfieAimYaw = selfieAimPitch = 0;
        var current = PhoneAngles();
        camera->DirH = WrapAngle(camera->DirH + cameraTurnSign * WrapAngle(target.X - current.X));
        camera->DirV = Math.Clamp(phoneCam == 0 ? -target.Y : target.Y, camera->DirVMin, camera->DirVMax);
    }

    /// <summary>The camera back as the phone comes out: facing you level, at arm's length (the stick away), 1x, not panned.</summary>
    private void ResetPhoneFraming() {
        phoneFrameRequest = Vector2.Zero;
        phoneFramePan = default;
        phoneViewDistance = 1;
        selfieFar = 1;
        if(config.PhoneStick) { config.PhoneStick = false; selfieStickDirty = true; }
        phoneLockDistance = true;
        phoneFovNow = Math.Clamp(config.PhoneFovStart, PhoneFovLow, PhoneFovHigh);
    }

    private void DrawPhoneFraming() {
        if(!ImGui.BeginPopup("##phoneFrame")) return;
        var selfie = phoneCam == 0;
        var limit = selfie ? SelfieMostDown : 75 * MathF.PI / 180;
        var upper = selfie ? SelfieMostUp : 75 * MathF.PI / 180;
        var angle = PhoneAngles();
        const float degree = MathF.PI / 180;
        ImGui.TextColored(SettingsWindow.Teal, selfie ? "Selfie framing" : "Rear camera");
        var size = new Vector2(ImGui.GetFontSize() * 5.4f, ImGui.GetFrameHeight());
        if(ImGui.Button(selfie ? "Low" : "Down", size)) phoneFrameRequest = new(0, -MathF.Min(limit, 55 * degree));
        ImGui.SameLine();
        if(ImGui.Button("Level", size)) phoneFrameRequest = Vector2.Zero;
        ImGui.SameLine();
        if(ImGui.Button(selfie ? "High" : "Up", size)) phoneFrameRequest = new(0, MathF.Min(upper, 55 * degree));
        ImGui.PushItemWidth(size.X * 2.1f);
        var yaw = angle.X / degree;
        var pitch = angle.Y / degree;
        var moved = false;
        if(selfie) {
            var left = config.PhoneRightHand ? SelfieMostRight : SelfieMostLeft;
            var right = config.PhoneRightHand ? SelfieMostLeft : SelfieMostRight;
            moved = ImGui.SliderFloat("Orbit", ref yaw, -right / degree, left / degree, "%.0f deg");
        }
        moved |= ImGui.SliderFloat(selfie ? "Elevation" : "Pitch", ref pitch, -limit / degree, upper / degree, "%.0f deg");
        if(moved) phoneFrameRequest = new(yaw * degree, pitch * degree);
        if(selfie) {
            // (one distance, the wheel's too: the arm bent to stretched, then - past its reach - the stick short to long)
            var distance = SelfieDistance;
            var said = SelfieStickOn ? FormattableString.Invariant($"Stick {SelfieStickLength:0.00} m") : $"Arm {MathF.Round(distance * 100):0}%%";
            if(ImGui.SliderFloat("Distance", ref distance, 0, 2, said, ImGuiSliderFlags.NoInput)) SelfieDistance = distance;
            if(ImGui.IsItemDeactivatedAfterEdit() && selfieStickDirty) { selfieStickDirty = false; Save(); }
            ImGui.Checkbox("Keep distance while orbiting", ref phoneLockDistance);
            var pose = config.PhoneSelfie;
            if(ImGui.Checkbox("Look at lens", ref pose.Look)) Save();
            ImGui.SameLine();
            if(ImGui.Checkbox("Eyes", ref pose.Eyes)) Save();
            ImGui.SliderFloat("Neck follow", ref pose.NeckShare, 0, 1, "%.2f");
            if(ImGui.IsItemDeactivatedAfterEdit()) Save();
        }
        ImGui.SliderFloat("Horizontal", ref phoneFramePan.X, -.28f, .28f, "%.2f m");
        ImGui.SliderFloat("Vertical", ref phoneFramePan.Y, -.45f, .3f, "%.2f m");
        var fov = phoneFovNow / degree;
        if(ImGui.SliderFloat("View angle", ref fov, PhoneFovLow / degree, PhoneFovHigh / degree, "%.0f deg"))
            phoneFovNow = fov * degree;
        ImGui.PopItemWidth();
        if(ImGui.Button("Reset framing")) ResetPhoneFraming();
        ImGui.SameLine();
        if(ImGui.Button("Done")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }
}
