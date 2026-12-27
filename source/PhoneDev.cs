using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using static GrabbySlappy.DevRows;

namespace GrabbySlappy;

/// <summary>The dev window's Phone tab.</summary>
internal sealed class PhoneDevPage(Settings config, PhoneDevPage.PhoneNow phone) {
    /// <param name="Mode">0 selfie, 1 back camera, 2 "look at me"</param>
    internal readonly record struct PhoneNow(Func<bool> Out, Action Toggle, Func<int> Mode, Action<int> SetMode);

    private int phoneEditMode = 2, phoneEditFollows = -1;   // (which mode's settings are shown: follows the mode you switch to)
    private static readonly string[] editNames = { "Selfie", "Back", "Me", "Others see", "Toy remote" };
    private PhonePose EditPose(int m) => m switch { 0 => config.PhoneSelfie, 1 => config.PhoneBack, 3 => config.PhoneSeen, 4 => config.PhoneRemote, _ => config.PhoneMe };
    private void SetEditPose(int m, PhonePose to) {
        if(m == 0) config.PhoneSelfie = to; else if(m == 1) config.PhoneBack = to; else if(m == 3) config.PhoneSeen = to; else if(m == 4) config.PhoneRemote = to; else config.PhoneMe = to;
    }
    private static readonly Settings PhoneDefaults = new();   // (the shared phone settings' defaults - for the sliders' resets)

    /// <summary>The selfie phone: each mode (Selfie, Back, Me) has its own settings - the one you're in is shown (or
    /// pick one). The camera's own settings (Selfie) and the phone's size are shared.</summary>
    internal bool Draw() {
        var changed = false;
        // (each slider: its own reset - back to its default for the mode shown / the shared one)
        void Slider(string label, ref float value, float def, float min, float max, string format, string tip) {
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat(label, ref value, min, max, format);
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            ImGui.SameLine();
            var same = MathF.Abs(value - def) < 1e-5f;
            ImGui.BeginDisabled(same);
            if(ImGui.SmallButton("Reset##" + label)) { value = def; changed = true; }
            ImGui.EndDisabled();
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                PluginTip.Text(same ? "Already the default." : $"Back to the default: {def.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}");
        }
        bool Section(string title, Vector4 colour, bool open = true) {
            ImGui.PushStyleColor(ImGuiCol.Header, colour);
            ImGui.PushStyleColor(ImGuiCol.HeaderHovered, colour * 1.15f);
            ImGui.PushStyleColor(ImGuiCol.HeaderActive, colour * 1.3f);
            var shown = ImGui.CollapsingHeader(title, open ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None);
            ImGui.PopStyleColor(3);
            return shown;
        }
        var cameraColour = new Vector4(0.75f, 0.42f, 0.10f, 1f);
        var modeColour = new Vector4(0.20f, 0.45f, 0.70f, 1f);
        var otherColour = new Vector4(0.30f, 0.30f, 0.38f, 1f);
        string[] names = { "Selfie", "Back", "Me" };
        if(ImGui.Button(phone.Out() ? "Put the phone away" : "Phone out")) phone.Toggle();
        if(phone.Out()) {
            for(var m = 0; m < 3; m++) {
                ImGui.SameLine();
                if(ImGui.Button(names[m] + "##phmode")) phone.SetMode(m);
            }
        }
        changed |= UiToggle("Show 1:1 frame##phg", ref config.PhoneGuideSquare);
        if(ImGui.IsItemHovered()) PluginTip.Text("Debug: the biggest square that fits, centred (with thirds) - what a 1:1 crop keeps.");
        ImGui.SameLine();
        changed |= UiToggle("Show 16:9 frame##phg", ref config.PhoneGuideWide);
        if(ImGui.IsItemHovered()) PluginTip.Text("Debug: the biggest 16:9 frame that fits, centred (with thirds) - what a 16:9 crop keeps.");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Phone size (every mode)##ph", ref config.PhoneSize, 0.4f, 3f, "x%.2f");
        changed |= UiToggle("Keep phone hand out of shot (your screen only)##phh", ref config.PhoneHideHand);
        if(ImGui.IsItemHovered()) PluginTip.Text("Move the wrist clear of the lens in Selfie and Back. Other people see the normal grip.");
        ImGui.Spacing();

        // ---- which mode's settings: the one you're in (switching mode switches these), or pick one
        if(phone.Out() && phone.Mode() != phoneEditFollows) { phoneEditFollows = phone.Mode(); phoneEditMode = Math.Clamp(phone.Mode(), 0, 2); }
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Settings for:");
        for(var m = 0; m < 5; m++) {
            ImGui.SameLine();
            if(ImGui.RadioButton(editNames[m] + "##phedit", phoneEditMode == m)) phoneEditMode = m;
        }
        var p = EditPose(phoneEditMode);
        var dp = phoneEditMode switch { 0 => PhonePose.SelfieDefault(), 1 => PhonePose.BackDefault(), 3 => PhonePose.SeenDefault(), 4 => PhonePose.RemoteDefault(), _ => PhonePose.MeDefault() };
        var name = editNames[phoneEditMode];
        ImGui.TextDisabled(phoneEditMode switch {
            2 => "How you and your pairs see the phone in Me before a selfie.",
            3 => "How pairs see you hold it while you take a selfie - and in \"Me\" after one (you see it so too). Your own selfie screen stays as Selfie.",
            1 => "Back uses its own grip and looks out through the rear lens.",
            4 => "While the phone's out for the toy remote (/slappy remote): held as you'd use it - pairs see it so too.",
            _ => "Only on your screen, while you're in Selfie - pairs see you as \"Others see\".",
        });
        if(phoneEditMode != 1) ImGui.TextDisabled("Copy into this mode from:");
        for(var m = 0; m < 5; m++) {
            if(m == phoneEditMode || phoneEditMode == 1 || m == 1) continue;
            ImGui.SameLine();
            if(ImGui.SmallButton(editNames[m] + "##phcopy")) {
                var from = EditPose(m).Copy();
                from.ShiftX = p.ShiftX; from.ShiftY = p.ShiftY; from.ShiftZ = p.ShiftZ;   // (the shift stays - it's only "Others see"'s)
                SetEditPose(phoneEditMode, from);
                p = from;
                changed = true;
            }
            if(ImGui.IsItemHovered()) PluginTip.Text($"Every {name} setting below made the same as {editNames[m]}'s.");
        }
        ImGui.Spacing();

        // ---- the phone camera's zoom (Selfie and Back - shared)
        if(phoneEditMode is 0 or 1 && Section("PHONE CAMERA ZOOM (shared)###phfov", cameraColour)) {
            ImGui.TextWrapped("Field of view, in radians like the game and Cammy (the game's own: 0.78; 0.69 zoomed in). The mouse wheel zooms 0.087 (5 degrees) a notch, between the least and most:");
            Slider("Starting##phfov", ref config.PhoneFovStart, PhoneDefaults.PhoneFovStart, 0.05f, 2.5f, "%.2f", "The phone camera's view each time it comes out. Smaller: zoomed in. The game's own: 0.78.");
            Slider("Least (zoomed in all the way)##phfov", ref config.PhoneFovLeast, PhoneDefaults.PhoneFovLeast, 0.05f, 2.5f, "%.2f", "How far the wheel can zoom in.");
            Slider("Most (zoomed out all the way)##phfov", ref config.PhoneFovMost, PhoneDefaults.PhoneFovMost, 0.05f, 2.5f, "%.2f", "How far the wheel can zoom out. Keep it well under 3.14 - past that the game can lag or crash in some weather.");
        }

        // ---- where it's held: each mode its own way
        if(phoneEditMode == 0) {
            if(Section("SELFIE CAMERA - where the camera is (shared)###phcam", cameraColour)) {
                ImGui.TextWrapped("How far you can swing the phone (dragging the mouse) - the camera stays inside:");
                Slider("To your left (the phone hand's side)##phl", ref config.PhoneSelfieLeft, PhoneDefaults.PhoneSelfieLeft, 0f, 200f, "%.0f deg", "How far round to your left (the side the phone's in) the phone (and camera) can go.");
                Slider("To your right##phl", ref config.PhoneSelfieRight, PhoneDefaults.PhoneSelfieRight, 0f, 200f, "%.0f deg", "How far round to your right (across your face) the phone (and camera) can go.");
                Slider("Up (above your face)##phl", ref config.PhoneSelfieUp, PhoneDefaults.PhoneSelfieUp, 0f, 89f, "%.0f deg", "How high above your face the phone (and camera) can go.");
                Slider("Down (below your face)##phl", ref config.PhoneSelfieDown, PhoneDefaults.PhoneSelfieDown, 0f, 89f, "%.0f deg", "How low below your face the phone (and camera) can go. Big (60-80): down by your belly, looking up.");
                ImGui.TextWrapped("Camera only - the arm and phone stay put:");
                Slider("Camera off the phone: toward your face##phc", ref config.PhoneCamToward, PhoneDefaults.PhoneCamToward, -0.8f, 0.8f, "%.3f m", "The selfie camera moved off the phone toward your face (+) or back behind the phone (-). The arm doesn't move.");
                Slider("Camera off the phone: up##phc", ref config.PhoneCamUp, PhoneDefaults.PhoneCamUp, -0.8f, 0.8f, "%.3f m", "The selfie camera moved up (+) or down (-) from the phone. The arm doesn't move.");
                Slider("Camera off the phone: right in the shot##phc", ref config.PhoneCamSide, PhoneDefaults.PhoneCamSide, -0.8f, 0.8f, "%.3f m", "The selfie camera moved to the right (+) or left (-) of the phone, as you see it. The arm doesn't move.");
                Slider("Camera straight up##phc", ref config.PhoneCamHeight, PhoneDefaults.PhoneCamHeight, -0.5f, 0.5f, "%.3f m", "The selfie / back camera moved straight up (+) or down (-) - level with the ground, whichever way the phone's held. Times your character's size.");
                // your race / body as drawn: its own nudge on top (the others kept - each set while drawn as that race)
                var raceKey = Objects.LocalPlayer is { } meNow ? PhoneCamera.DrawnRaceKey(meNow.Address) : null;
                if(raceKey != null) {
                    ImGui.TextWrapped($"This race / body ({raceKey}) only - on top of the above:");
                    var nudge = config.PhoneCamRace.TryGetValue(raceKey, out var had) ? had : Vector2.Zero;
                    float nx = nudge.X, ny = nudge.Y;
                    Slider($"{raceKey}: camera up##phrace", ref ny, 0f, -0.5f, 0.5f, "%.3f m", "Straight up (+) or down (-), only when you're drawn as this race / body. Times your size.");
                    Slider($"{raceKey}: camera right in the shot##phrace", ref nx, 0f, -0.5f, 0.5f, "%.3f m", "To the right (+) or left (-) in the shot (mirrored with the other hand), only for this race / body. Times your size.");
                    if(nx != nudge.X || ny != nudge.Y) {
                        if(MathF.Abs(nx) < 1e-5f && MathF.Abs(ny) < 1e-5f) config.PhoneCamRace.Remove(raceKey);
                        else config.PhoneCamRace[raceKey] = new Vector2(nx, ny);
                        changed = true;
                    }
                }
                if(config.PhoneCamRace.Count > 0) {
                    ImGui.TextDisabled("Set: " + string.Join(", ", System.Linq.Enumerable.Select(config.PhoneCamRace,
                        kv => System.FormattableString.Invariant($"{kv.Key} {kv.Value.Y:+0.000;-0.000} up {kv.Value.X:+0.000;-0.000} right"))));
                    if(ImGui.SmallButton("Copy race camera values")) ImGui.SetClipboardText("[race camera] " + string.Join("; ", System.Linq.Enumerable.Select(config.PhoneCamRace,
                        kv => System.FormattableString.Invariant($"{kv.Key}: up {kv.Value.Y:0.###} right {kv.Value.X:0.###}"))));
                }
                Slider("Sat down: camera lower by##phc", ref config.PhoneSitDown, PhoneDefaults.PhoneSitDown, -0.5f, 0.8f, "%.3f m", "While sat (/sit on a chair, /groundsit): the selfie / back camera brought down this much (- : up). Eased in as you sit.");
            }
            if(Section("SELFIE - where the phone's held###phselfie", modeColour)) {
                ImGui.TextWrapped("The phone goes round as your arm does (round your shoulder), looking back at your face. Drag the mouse to swing it (the wheel zooms the camera):");
                Slider("Arm stretched##phs", ref p.ArmStretch, dp.ArmStretch, 0.3f, 1.05f, "x%.2f", "How straight the arm holding the phone is (1: fully out). Less: the phone held closer.");
                Slider("Swings round: up from the head##phs", ref p.HoldUp, dp.HoldUp, -0.4f, 0.4f, "%.3f m", "The point the phone circles round when you drag, and that the camera looks at - about your eyes.");
                Slider("Swings round: forward##phs", ref p.HoldForward, dp.HoldForward, -0.4f, 0.4f, "%.3f m", "The point the phone circles round when you drag, and that the camera looks at - about your eyes.");
            }
        } else if(phoneEditMode == 1) {
            if(Section("BACK - where the camera is###phback", modeColour)) {
                ImGui.TextWrapped("The rear lens follows the held phone. Use Frame on the phone bar to aim and zoom.");
                Slider("Out in front of your face##phb", ref p.BackOut, dp.BackOut, .16f, .66f, "%.2f m", "How far forward the hand reaches.");
                Slider("Up / down##phb", ref p.HoldUp, dp.HoldUp, -0.5f, 0.5f, "%.3f m", "The back camera moved up (+) or down (-) from your face.");
            }
        } else if(phoneEditMode == 3) {
            if(Section("OTHERS SEE - where the phone's held###phseen", modeColour)) {
                ImGui.TextWrapped("Where your selfie has the phone (swung with the mouse), brought in / out and moved - for pairs, and for you in \"Me\" after a selfie:");
                Slider("Arm stretched##phw", ref p.ArmStretch, dp.ArmStretch, 0.3f, 1.05f, "x%.2f", "How straight the arm is (1: fully out) - the phone brought in toward your face or out from it, the way your selfie has it. As Selfie's: out as far as in your selfie.");
                Slider("Moved to the side (+ your left)##phw", ref p.ShiftX, dp.ShiftX, -0.6f, 0.6f, "%.3f m", "The phone moved to your side. + is your left (the phone hand's side; mirrored in the right hand).");
                Slider("Moved up##phw", ref p.ShiftY, dp.ShiftY, -0.6f, 0.6f, "%.3f m", "The phone moved up (+) or down (-).");
                Slider("Moved in front##phw", ref p.ShiftZ, dp.ShiftZ, -0.6f, 0.6f, "%.3f m", "The phone moved out in front (+) or back toward you (-).");
            }
        } else {
            if(Section("ME - where the phone's held (pairs see this)###phme", modeColour)) {
                Slider("Phone to the side (+ your left)##phm", ref p.MeX, dp.MeX, -0.8f, 0.8f, "%.3f m", "The phone to your side (from your head). + is your left (the phone hand's side).");
                Slider("Phone up##phm", ref p.MeY, dp.MeY, -0.8f, 0.8f, "%.3f m", "The phone up from your head.");
                Slider("Phone in front##phm", ref p.MeZ, dp.MeZ, 0f, 1f, "%.3f m", "The phone out in front of your face.");
                Slider("How far out##phm", ref p.Distance, dp.Distance, 0.3f, 1.5f, "x%.2f", "Brings it closer (arm bent) or further out (arm straight) - keeps the angle.");
                Slider("Your face: up from the head##phm", ref p.HoldUp, dp.HoldUp, -0.4f, 0.4f, "%.3f m", "Where your face is (what \"How far out\" brings it toward, what the screen faces).");
                Slider("Your face: forward##phm", ref p.HoldForward, dp.HoldForward, -0.4f, 0.4f, "%.3f m", "Where your face is (what \"How far out\" brings it toward, what the screen faces).");
            }
        }
        ImGui.Spacing();

        if(Section($"{name}: the phone in the hand###phhand", otherColour)) {
            Slider("Out from the palm##ph", ref p.PalmOut, dp.PalmOut, -0.1f, 0.2f, "%.3f m", "The phone's back off the palm's skin.");
            Slider("Up the fingers##ph", ref p.Along, dp.Along, -0.2f, 0.2f, "%.3f m", "The phone slid up / down the fingers.");
            Slider("Across (toward the thumb)##ph", ref p.Across, dp.Across, -0.2f, 0.2f, "%.3f m", "The phone slid across the palm.");
            Slider("Tipped back / forward##ph", ref p.Pitch, dp.Pitch, -180f, 180f, "%.0f deg", "The phone's own tilt in the hand.");
            Slider("Turned on its long way##ph", ref p.Yaw, dp.Yaw, -180f, 180f, "%.0f deg", "The phone's own turn in the hand.");
            Slider("Spun on the screen##ph", ref p.Roll, dp.Roll, -180f, 180f, "%.0f deg", "The phone spun flat in the hand.");
        }
        if(Section($"{name}: the hand and arm###pharm", otherColour)) {
            Slider("Hand tipped back / forward##ph", ref p.HandTilt, dp.HandTilt, -180f, 180f, "%.0f deg", "The whole hand (and phone) tipped.");
            Slider("Hand turned##ph", ref p.HandRoll, dp.HandRoll, -180f, 180f, "%.0f deg", "The whole hand (and phone) turned on the screen's axis.");
            Slider("Wrist behind the palm##ph", ref p.WristBack, dp.WristBack, -0.1f, 0.3f, "%.3f m", "Zero uses the rig's measured palm and pivots around the case.");
            Slider("Shoulder goes with it##ph", ref p.ShoulderShare, dp.ShoulderShare, 0f, 1f, "%.2f", "How much the shoulder (collarbone) turns toward where the hand's going - up, forward, across.");
            Slider("Shoulder turns at most##ph", ref p.ShoulderMost, dp.ShoulderMost, 0f, 60f, "%.0f deg", "How far the shoulder turns at most.");
            Slider("Elbow out##ph", ref p.ElbowOut, dp.ElbowOut, -5f, 5f, "%.2f", "Which way the elbow bends: out to the side.");
            Slider("Elbow down##ph", ref p.ElbowDown, dp.ElbowDown, -5f, 5f, "%.2f", "Which way the elbow bends: down.");
            Slider("Elbow back##ph", ref p.ElbowBack, dp.ElbowBack, -5f, 5f, "%.2f", "Which way the elbow bends: back.");
            Slider("Fingers bent##ph", ref p.FingerBend, dp.FingerBend, 0f, 6f, "x%.2f", "How much the fingers wrap the phone.");
            Slider("Thumb bent##ph", ref p.ThumbBend, dp.ThumbBend, 0f, 6f, "x%.2f", "How much the thumb bends.");
            Slider("Thumb across##ph", ref p.ThumbAcross, dp.ThumbAcross, -3f, 3f, "%.2f", "The thumb moved across the phone.");
        }
        if(Section($"{name}: wrist and twists (the arm stays)###phwrist", otherColour)) {
            ImGui.TextWrapped("Each turns only its own part - the wrist ones and the forearm twist turn the hand (fingers and phone with it), the upper arm twist only that bone; the rest of the arm doesn't move:");
            Slider("Wrist bent back / forward##ph", ref p.WristBend, dp.WristBend, -180f, 180f, "%.0f deg", "The hand bent at the wrist, back (toward the back of the hand) or forward (toward the palm). The arm stays.");
            Slider("Wrist to the side##ph", ref p.WristSide, dp.WristSide, -180f, 180f, "%.0f deg", "The hand bent sideways at the wrist (toward the thumb or the little finger). The arm stays.");
            Slider("Forearm twisted##ph", ref p.ForeTwist, dp.ForeTwist, -180f, 180f, "%.0f deg", "The forearm twisted round its own length, the hand (fingers, phone) turning with it - the elbow and upper arm don't move, the wrist stays where it is.");
            Slider("Upper arm twisted (alone)##ph", ref p.UpperTwist, dp.UpperTwist, -180f, 180f, "%.0f deg", "The upper arm twisted round its own length - only it (its skin): the shoulder, elbow, forearm, hand and phone don't move.");
            Slider("Wrist twisted##ph", ref p.WristTwist, dp.WristTwist, -180f, 180f, "%.0f deg", "The hand twisted round its own length (palm turned up / down). The arm stays.");
        }
        if(Section($"{name}: head and eyes###phlook", otherColour, false)) {
            changed |= UiToggle("Head turns to look at the phone##ph", ref p.Look);
            Slider("Chest's share##ph", ref p.ChestShare, dp.ChestShare, 0f, 1f, "%.2f", "How much the upper body twists toward the phone.");
            Slider("Neck's share##ph", ref p.NeckShare, dp.NeckShare, 0f, 1f, "%.2f", "How much of the turn the neck takes (the head does the rest).");
            Slider("Head turns at most##ph", ref p.LookMost, dp.LookMost, 0f, 180f, "%.0f deg", "How far the head turns at most.");
            Slider("Where your eyes are: up##ph", ref p.EyesUp, dp.EyesUp, -0.3f, 0.3f, "%.3f m", "Where on your head the eyes are (from the head bone) - what's aimed at the phone / camera.");
            Slider("Where your eyes are: forward##ph", ref p.EyesForward, dp.EyesForward, -0.3f, 0.3f, "%.3f m", "Where on your head the eyes are (from the head bone) - what's aimed at the phone / camera.");
            changed |= UiToggle("Eyes look at it too##ph", ref p.Eyes);
            Slider("Eyes turn at most##ph", ref p.EyesMost, dp.EyesMost, 0f, 58f, "%.0f deg", "How far the eyes turn at most.");
            ImGui.TextDisabled("In Selfie the eyes look right at the camera (at the phone otherwise).");
        }
        ImGui.Spacing();
        if(ImGui.Button($"Reset {name}##phone")) {
            SetEditPose(phoneEditMode, dp);
            changed = true;
        }
        if(ImGui.IsItemHovered()) PluginTip.Text($"Every {name} setting back to its default (the other modes as they are).");
        ImGui.SameLine();
        if(ImGui.Button("Copy values##phone")) {
            var c = config;
            var colour = c.PhoneCaseColor ?? new Vector3(1f, 0.74545455f, 0.9884299f);
            string Pose(string label, PhonePose q) =>
                System.FormattableString.Invariant($"[{label}] palmOut {q.PalmOut:0.###} along {q.Along:0.###} across {q.Across:0.###} pitch {q.Pitch:0.#} yaw {q.Yaw:0.#} roll {q.Roll:0.#} ") +
                System.FormattableString.Invariant($"handTilt {q.HandTilt:0.#} handRoll {q.HandRoll:0.#} wrist {q.WristBack:0.###} elbow {q.ElbowOut:0.##}/{q.ElbowDown:0.##}/{q.ElbowBack:0.##} wristTurn {q.WristBend:0.#}/{q.WristSide:0.#}/{q.WristTwist:0.#} armTwist {q.UpperTwist:0.#}/{q.ForeTwist:0.#} fingers {q.FingerBend:0.##} thumb {q.ThumbBend:0.##}/{q.ThumbAcross:0.##} ") +
                System.FormattableString.Invariant($"shoulder {q.ShoulderShare:0.##}/{q.ShoulderMost:0} me {q.MeX:0.###}/{q.MeY:0.###}/{q.MeZ:0.###} shift {q.ShiftX:0.###}/{q.ShiftY:0.###}/{q.ShiftZ:0.###} far {q.Distance:0.##} held {q.HoldUp:0.###}/{q.HoldForward:0.###} stretch {q.ArmStretch:0.##} reach {q.Reach:0.###} backOut {q.BackOut:0.###} ") +
                System.FormattableString.Invariant($"look {(q.Look ? 1 : 0)} chest {q.ChestShare:0.##} neck {q.NeckShare:0.##} most {q.LookMost:0} eyesAt {q.EyesUp:0.###}/{q.EyesForward:0.###} eyes {(q.Eyes ? 1 : 0)} eyesMost {q.EyesMost:0}\n");
            ImGui.SetClipboardText(
                Pose("Selfie", c.PhoneSelfie) + Pose("Back", c.PhoneBack) + Pose("Me", c.PhoneMe) + Pose("Seen", c.PhoneSeen) + Pose("Remote", c.PhoneRemote) +
                System.FormattableString.Invariant($"[shared] size {c.PhoneSize:0.###} cam {c.PhoneCamToward:0.###}/{c.PhoneCamUp:0.###}/{c.PhoneCamSide:0.###} height {c.PhoneCamHeight:0.###} limits L{c.PhoneSelfieLeft:0}/R{c.PhoneSelfieRight:0}/U{c.PhoneSelfieUp:0}/D{c.PhoneSelfieDown:0} lowFar {c.PhoneSelfieLowFar:0.##} hideHand {(c.PhoneHideHand ? 1 : 0)} ") +
                System.FormattableString.Invariant($"zoom {c.PhoneFovStart:0.###}/{c.PhoneFovLeast:0.###}/{c.PhoneFovMost:0.###} sitDown {c.PhoneSitDown:0.###} case {colour.X:0.###}/{colour.Y:0.###}/{colour.Z:0.###}"));
        }
        if(ImGui.IsItemHovered()) PluginTip.Text("Copies every phone setting - all five sets - paste them to me to make them the defaults.");
        return changed;
    }
}
