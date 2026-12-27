using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using static GrabbySlappy.DevRows;

namespace GrabbySlappy;

/// <summary>The dev window's Leash tab.</summary>
internal sealed class LeashDevPage(Settings config, LeashYanks leashYanks, LeashSpotRows spots, LeashSkinTuner skins) {
    private string yankFind = "landing";

    internal bool Draw() {
        var changed = false;
        ImGui.SetNextItemWidth(Width);
        changed |= spots.Draw();
        ImGui.Spacing();
        changed |= UiToggle("Leash sounds", ref config.SoundLeash);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Width * 0.7f);
        changed |= Percent("Volume##sound", ref config.SoundVolume, 0f, 2f, "On top of the game's own sound effects volume.");
        ImGui.Spacing();
        ImGui.SetNextItemWidth(Width);
        changed |= Percent("Leash size", ref config.LeashSize, 0.5f, 2f, "The whole leash - chain, clip and handle - bigger or smaller (longer or shorter too).");
        ImGui.SetNextItemWidth(Width);
        changed |= Percent("Chain thickness", ref config.LeashThickness, 0.3f, 3f, "The chain's links thicker or thinner (the same length).");
        ImGui.TextDisabled($"Leash length now: {1.314f * config.LeashSize:0.00} m");
        ImGui.Spacing();
        changed |= UiToggle("Leashes window", ref config.LeashWindow);
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Show leash assignments on clipping or with /slappy leashes.", ("Move players", "Drag"));
        changed |= UiToggle("Yanks", ref config.LeashYank);
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "A yank pulls them toward your hand. While walking, they also step toward you.", ("Yank leashed player", "LMB"));
        if(config.LeashYank) {
            ImGui.Indent();
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Jerked over", ref config.LeashYankBend, 0f, 70f, "%.0f deg");
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Pulled a step", ref config.LeashYankStep, 0f, 1f, "%.2f m");
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Your arm jerks back", ref config.LeashYankArm, 0f, 60f, "%.0f deg");
            changed |= UiToggle("Stagger animation", ref config.LeashYankAnimOn);
            if(ImGui.IsItemHovered()) PluginTip.Text("They play one of the game's own animations as they're yanked - the hard landing stagger (normal/damage), unless another's picked below.");
            if(config.LeashYankAnimOn) {
                ImGui.SameLine();
                ImGui.TextDisabled(leashYanks.YankAnimName());
                ImGui.SetNextItemWidth(Width);
                ImGui.InputText("Find an animation##yankfind", ref yankFind, 64);
                if(ImGui.IsItemHovered()) PluginTip.Text("Part of an animation's name (e.g. landing, damage, stagger, knock) - Try plays it on the first one\non your leash (else your target, else you); Use makes it the yank's.");
                if(yankFind.Length >= 2) {
                    // (EndChild always - even when the box is scrolled out of sight and BeginChild says no: skipped, it
                    // broke the window - it jumped back to the top, with an error, every frame)
                    if(ImGui.BeginChild("##yankanims", new Vector2(0, 150 * UiScale), true))
                        foreach(var (id, key) in leashYanks.FindAnimations(yankFind, 60)) {
                            if(ImGui.SmallButton($"Try##t{id}")) leashYanks.TryAnimation(id);
                            ImGui.SameLine();
                            if(ImGui.SmallButton($"Use##u{id}")) { config.LeashYankAnim = key; changed = true; }
                            ImGui.SameLine();
                            ImGui.TextUnformatted($"{key} ({id})");
                        }
                    ImGui.EndChild();
                }
                if(config.LeashYankAnim != "normal/damage" && ImGui.SmallButton("Back to normal/damage")) { config.LeashYankAnim = "normal/damage"; changed = true; }
            }
            ImGui.Unindent();
        }
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Clip on within", ref config.LeashReach, 0.6f, 4f, "%.2f m");
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Maximum distance for attaching a leash, including with the assigned key.", ("Attach leash", "Ctrl / Alt + LMB"));
        changed |= UiToggle("Tall ones bend down to the leash", ref config.LeashBend);
        if(ImGui.IsItemHovered()) PluginTip.Text("Someone taller than the one clipping a leash on them bends down toward the hand reaching for\ntheir throat (more the taller they are) - and straightens up again once it's on.");
        if(config.LeashBend) {
            ImGui.Indent();
            changed |= UiToggle("Whatever their heights", ref config.LeashBendAlways);
            if(ImGui.IsItemHovered()) PluginTip.Text("To try it out: they bend the whole way even if they're not taller.");
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Bend at most", ref config.LeashBendMax, 0f, 80f, "%.0f deg");
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("All the way once taller by", ref config.LeashBendRange, 0.05f, 1.2f, "%.2f m");
            if(ImGui.IsItemHovered()) PluginTip.Text("Their neck this much higher than the holder's: the full bend (less: less).");
            ImGui.SetNextItemWidth(Width);
            changed |= Percent("Head back up", ref config.LeashBendHead, 0f, 1f, "How much of the bend the head turns back up - looking at them, not the floor.");
            ImGui.SetNextItemWidth(Width);
            changed |= Percent("Arms keep hanging", ref config.LeashBendArmsHang, 0f, 1f, "100%: the arms hang as they were while the body bends (the shoulders go with it);\n0%: the arms swing along with the body.");
            ImGui.Unindent();
        }
        if(ImGui.CollapsingHeader("Carrying a free leash (the pose)")) {
            if(config.CarryPalmRoll is not { Length: 2 }) config.CarryPalmRoll = new[] { 77f, -16f };
            if(config.CarryWristUp is not { Length: 2 }) config.CarryWristUp = new[] { -53f, 0f };
            if(config.CarryWristIn is not { Length: 2 }) config.CarryWristIn = new[] { -29f, -22f };
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Upper arms out", ref config.CarryUpperOut, -30f, 60f, "%.1f deg");
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Upper arms forward", ref config.CarryUpperForward, -30f, 80f, "%.1f deg");
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Forearms in", ref config.CarryForeIn, -40f, 60f, "%.1f deg");
            if(ImGui.IsItemHovered()) PluginTip.Text("The forearms turned in toward each other (negative: out).");
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Forearms up", ref config.CarryForeUp, -40f, 70f, "%.1f deg");
            for(var hand = 0; hand < 2; hand++) {
                ImGui.TextDisabled(hand == 0 ? "The handle hand (right)" : "The clip hand (left)");
                ImGui.SetNextItemWidth(Width);
                changed |= ImGui.SliderFloat($"Palm turned up##roll{hand}", ref config.CarryPalmRoll[hand], -90f, 180f, "%.0f deg");
                if(ImGui.IsItemHovered()) PluginTip.Text("0: the palm faces the other hand; 90: up; -90: down; 180: out.");
                ImGui.SetNextItemWidth(Width);
                changed |= ImGui.SliderFloat($"Wrist bent up##up{hand}", ref config.CarryWristUp[hand], -70f, 70f, "%.0f deg");
                ImGui.SetNextItemWidth(Width);
                changed |= ImGui.SliderFloat($"Wrist bent in##in{hand}", ref config.CarryWristIn[hand], -60f, 60f, "%.0f deg");
            }
            if(ImGui.Button("Reset##carry")) {
                config.CarryUpperOut = 21.2f; config.CarryUpperForward = 15.6f; config.CarryForeIn = 8.4f; config.CarryForeUp = 6.2f;
                config.CarryPalmRoll = new[] { 77f, -16f }; config.CarryWristUp = new[] { -53f, 0f }; config.CarryWristIn = new[] { -29f, -22f };
                changed = true;
            }
        }
        ImGui.Spacing();
        if(ImGui.CollapsingHeader("Leash skins (the metal's look)")) changed |= skins.Draw();
        if(ImGui.CollapsingHeader("Leash types (where they go)")) {
            void Slider(string label, ref float value, float min, float max, string format = "%.3f m") { ImGui.SetNextItemWidth(Width); changed |= ImGui.SliderFloat(label, ref value, min, max, format); }
            ImGui.TextDisabled("Plug");
            Slider("Back from the hip joints##plug", ref config.LeashPlugBack, -0.05f, 0.2f);
            Slider("Down##plug", ref config.LeashPlugDown, -0.1f, 0.15f);
            Slider("Tipped up##plug", ref config.LeashPlugTilt, -1f, 2f, "%.2f");
            ImGui.TextDisabled("Nipple chain");
            Slider("Out from the tip##nip", ref config.LeashNippleOut, -0.03f, 0.1f);
            Slider("Down##nip", ref config.LeashNippleDown, -0.05f, 0.05f);
            Slider("Out of the skin (a picked spot)##nip", ref config.LeashNippleSkinOut, -0.02f, 0.05f, "%.3f");
            ImGui.TextDisabled("Handcuffs (from the hips)");
            Slider("Behind: back##cuff", ref config.LeashCuffBackOut, 0f, 0.35f);
            Slider("Behind: up##cuff", ref config.LeashCuffBackUp, -0.2f, 0.3f);
            Slider("In front: out##cuff", ref config.LeashCuffFrontOut, 0f, 0.45f);
            Slider("In front: up##cuff", ref config.LeashCuffFrontUp, -0.2f, 0.4f);
            ImGui.TextDisabled("Penis ring");
            Slider("Along the shaft##ring", ref config.LeashRingAlong, 0f, 1f, "%.2f");
            Slider("Ring size##ring", ref config.LeashRingSize, 0.3f, 3f, "%.2fx");
            ImGui.TextDisabled("Clipped to the crotch (chastity)");
            Slider("Out in front##crotch", ref config.LeashCrotchOut, -0.05f, 0.12f);
            Slider("Down##crotch", ref config.LeashCrotchDown, -0.08f, 0.08f);
            ImGui.TextDisabled("On a minion");
            Slider("Out of its skin##minion", ref config.LeashMinionOut, -0.02f, 0.05f, "%.3f");
            changed |= UiToggle("Kneel down to clip it on (when it's low)##minion", ref config.LeashKneel);
            if(config.LeashKneel) Slider("...when this far below your hand##minion", ref config.LeashKneelBelow, 0.1f, 1.2f);
            ImGui.TextDisabled("Crash test");
            changed |= UiToggle("Leash stand-in: a different, plain minion (none of our files)##vanilla", ref config.LeashVanillaTest);
            if(ImGui.IsItemHovered()) PluginTip.Text("For testing only: a new leash comes out as some other plain minion (no rope, not the Wind-Up Leviathan) -\nif the hot spring crash still happens with this, our leash files aren't the cause.");
            ImGui.TextDisabled("Retractable");
            Slider("Cord goes out to##ret", ref config.LeashRetractMax, 0.5f, 8f, "%.1f m");
            Slider("Reel size##ret", ref config.LeashReelSize, 0.3f, 3f, "%.2fx");
        }
        ImGui.Spacing();
        ImGui.TextUnformatted("The handle in the hand");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Loop length", ref config.LeashHandleLength, 0.3f, 1.5f, "x%.2f");
        if(ImGui.IsItemHovered()) PluginTip.Text($"The hand loop shorter / longer (now {21.5f * config.LeashHandleLength:0} cm).");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Loop width", ref config.LeashHandleWidth, 0.5f, 3f, "x%.2f");
        if(ImGui.IsItemHovered()) PluginTip.Text($"The hand loop narrower / wider (now {8.5f * config.LeashHandleWidth:0.0} cm across).");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Strap width", ref config.LeashHandleThick, 0.5f, 6f, "x%.1f");
        if(ImGui.IsItemHovered()) PluginTip.Text("The hand loop's strap made thicker across (the model's is a thin flat band).");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Handle twist", ref config.LeashHandleTwist, -90f, 90f, "%.0f deg");
        if(ImGui.IsItemHovered()) PluginTip.Text("The handle turned about its own length in the fist.");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("In the fist: out from the palm", ref config.LeashGripOut, -0.03f, 0.06f, "%.3f m");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("In the fist: toward the fingertips", ref config.LeashGripAlong, -0.05f, 0.06f, "%.3f m");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("In the fist: toward the thumb", ref config.LeashGripSide, -0.05f, 0.05f, "%.3f m");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Fingers curled on", ref config.LeashGripCurl, -20f, 70f, "%.0f deg");
        if(ImGui.IsItemHovered()) PluginTip.Text("How much tighter than the usual grip the fingers close round the strap.");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Thumb curled on", ref config.LeashThumbCurl, -60f, 80f, "%.0f deg");
        if(ImGui.IsItemHovered()) PluginTip.Text("The thumb bent on in over the fingers (negative: further out).");
        ImGui.Spacing();
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Keeps off the body", ref config.LeashClearance, 0f, 0.5f, "%.3f m");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Clip forward", ref config.LeashClipForward, -0.05f, 0.2f, "%.3f m");
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Clip down", ref config.LeashClipDown, -0.1f, 0.15f, "%.3f m");
        changed |= UiToggle("Ring slides round the collar", ref config.LeashRingSlides);
        if(ImGui.IsItemHovered()) PluginTip.Text("The clip slides round the neck toward the hand pulling - walked in front of you, it's at the\nback of the neck, so the chain doesn't run back through them. Off: always at the throat.");
        if(config.LeashRingSlides) {
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Clip back", ref config.LeashClipBack, 0f, 0.2f, "%.3f m");
            if(ImGui.IsItemHovered()) PluginTip.Text("Slid round to the back of the neck: how far behind the neck bone the ring sits.");
        }
        return changed;
    }
}

/// <summary>Dev UI table for tuning the six leashed-follower spot angles, distances, body scaling, and walking modes.</summary>
internal sealed class LeashSpotRows(Settings config, Leashes leashes, LeashMouse leashMouse, Func<nint, string> NameOf) {
    /// <summary>The six spots the leashed walk at: drawn round you, each one's angle and distance.</summary>
    internal bool Draw() {
        var changed = false;
        if(config.LeashSpotAngle is not { Length: 6 }) { config.LeashSpotAngle = new[] { 28f, 76f, 109f, 38f, 75f, 110f }; changed = true; }
        if(config.LeashSpotDistance is not { Length: 6 }) { config.LeashSpotDistance = new[] { 1.15f, 1.36f, 1.72f, 1.44f, 1.65f, 1.74f }; changed = true; }
        if(config.LeashFrontAngle is not { Length: 6 }) { config.LeashFrontAngle = new[] { 20f, 46f, 70f, 20f, 46f, 70f }; changed = true; }
        if(config.LeashFrontDistance is not { Length: 6 }) { config.LeashFrontDistance = new[] { 1.45f, 1.20f, 1.58f, 1.45f, 1.20f, 1.58f }; changed = true; }
        ImGui.TextUnformatted("Mode:");
        ImGui.SameLine();
        changed |= ImGui.RadioButton("Pulled behind", ref config.LeashMode, 0);
        ImGui.SameLine();
        changed |= ImGui.RadioButton("Walked in front", ref config.LeashMode, 1);
        ImGui.SameLine();
        changed |= ImGui.RadioButton("Free Mode", ref config.LeashMode, 2);
        if(ImGui.IsItemHovered()) PluginTip.Text("/slappy cpose switches between these. Each mode has its own spots - the ones below are the mode picked here.");
        var front = config.LeashMode == 1;
        var angles = front ? config.LeashFrontAngle : config.LeashSpotAngle;
        var distances = front ? config.LeashFrontDistance : config.LeashSpotDistance;
        if(front) {
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Arms forward", ref config.LeashFrontArm, 0f, 70f, "%.0f deg");
            if(ImGui.IsItemHovered()) PluginTip.Text("Walking them in front: the arms holding leashes swung forward at the shoulder.");
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Forearms up", ref config.LeashFrontForearm, 0f, 70f, "%.0f deg");
            if(ImGui.IsItemHovered()) PluginTip.Text("...and the forearms bent on up that much more at the elbow.");
        }
        changed |= UiToggle("Show the spots", ref config.LeashShowSpots);
        if(ImGui.IsItemHovered()) PluginTip.Text("The six spots drawn on the ground round you: blue the left hand's, orange the right's,\nbright where someone's on that leash (a white line to where they really are).");
        ImGui.SameLine();
        changed |= UiToggle("Put them there now", ref config.LeashPlaceNow);
        if(ImGui.IsItemHovered()) PluginTip.Text("The leashed walk straight onto their spots and stay on them, standing too, facing your way -\nto see how it looks while you set it up. Off: they're only pulled there as you walk.");
        changed |= UiToggle("Sized to the leashed one", ref config.LeashScaleByBody);
        if(ImGui.IsItemHovered()) PluginTip.Text("The leash bigger / smaller with the one on it (race and height - their neck's height standing),\nand their spots that much nearer / further too.");
        if(config.LeashScaleByBody) {
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Made for a neck at", ref config.LeashBodyHeight, 0.8f, 2f, "%.2f m");
            if(ImGui.IsItemHovered()) PluginTip.Text("Someone whose neck is this high gets the leash at its plain size (and the spots as set).");
            foreach(var line in leashes.Mine)
                ImGui.TextDisabled($"  {NameOf(line.Actor)}: {leashes.LeashBodyScaleKnown(line.Actor) * 100:0}%");
        }
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Keep apart", ref config.LeashKeepApart, 0.2f, 1.2f, "%.2f m");
        if(ImGui.IsItemHovered()) PluginTip.Text("How close two leashed ones (or one and you) can stand - the rings' size.");
        ImGui.TextDisabled(front ? "Angle: round from straight ahead of you, toward that hand's side (negative: past the front).\nDistance: how far out in front they're walked."
            : "Angle: round from right behind you, toward that hand's side (negative: past behind).\nDistance: closer than it they stay put, further you pull them.");
        leashMouse.HoverSpot(-1);
        var hovered = -1;
        if(ImGui.BeginTable("##leashspots", 3, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.RowBg)) {
            ImGui.TableSetupColumn("Spot", ImGuiTableColumnFlags.WidthFixed, 40);
            ImGui.TableSetupColumn("Angle");
            ImGui.TableSetupColumn("Distance");
            ImGui.TableHeadersRow();
            for(var i = 0; i < 6; i++) {
                var side = i / 3;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(side == 0 ? new Vector4(0.35f, 0.75f, 1f, 1f) : new Vector4(1f, 0.55f, 0.35f, 1f), $"{(side == 0 ? "L" : "R")}{i % 3 + 1}");
                var rowHovered = ImGui.IsItemHovered();
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1);
                changed |= ImGui.SliderFloat($"##angle{i}", ref angles[i], -90f, 180f, "%.0f deg");
                rowHovered |= ImGui.IsItemHovered() || ImGui.IsItemActive();
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1);
                changed |= ImGui.SliderFloat($"##distance{i}", ref distances[i], 0.3f, 2.5f, "%.2f m");
                rowHovered |= ImGui.IsItemHovered() || ImGui.IsItemActive();
                if(rowHovered) hovered = i;
            }
            ImGui.EndTable();
        }
        leashMouse.HoverSpot(hovered);
        var chain = 1.314f * config.LeashSize;
        for(var i = 0; i < 6; i++)
            if(distances[i] > chain + 0.25f) {
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.3f, 1f), $"Some spots are further than the chain reaches ({chain:0.00} m) - it'll stretch.");
                break;
            }
        if(ImGui.Button("Left onto right")) {
            for(var i = 0; i < 3; i++) { angles[3 + i] = angles[i]; distances[3 + i] = distances[i]; }
            changed = true;
        }
        if(ImGui.IsItemHovered()) PluginTip.Text("The right hand's spots made the mirror of the left's.");
        ImGui.SameLine();
        if(ImGui.Button("Right onto left")) {
            for(var i = 0; i < 3; i++) { angles[i] = angles[3 + i]; distances[i] = distances[3 + i]; }
            changed = true;
        }
        ImGui.SameLine();
        if(ImGui.Button("Reset##spots")) {
            if(front) {
                config.LeashFrontAngle = new[] { 20f, 46f, 70f, 20f, 46f, 70f };
                config.LeashFrontDistance = new[] { 1.45f, 1.20f, 1.58f, 1.45f, 1.20f, 1.58f };
            } else {
                config.LeashSpotAngle = new[] { 28f, 76f, 109f, 38f, 75f, 110f };
                config.LeashSpotDistance = new[] { 1.15f, 1.36f, 1.72f, 1.44f, 1.65f, 1.74f };
            }
            changed = true;
        }
        if(ImGui.Button("Copy the numbers")) {
            static string List(float[] v, string f) => string.Join(", ", Array.ConvertAll(v, x => x.ToString(f, System.Globalization.CultureInfo.InvariantCulture) + "f"));
            ImGui.SetClipboardText($"LeashSpotAngle = {{ {List(config.LeashSpotAngle, "0")} }};\nLeashSpotDistance = {{ {List(config.LeashSpotDistance, "0.00")} }};\nLeashFrontAngle = {{ {List(config.LeashFrontAngle, "0")} }};\nLeashFrontDistance = {{ {List(config.LeashFrontDistance, "0.00")} }};\nLeashKeepApart = {config.LeashKeepApart.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}f;");
        }
        if(ImGui.IsItemHovered()) PluginTip.Text("To the clipboard - paste them to me to make them the defaults.");
        return changed;
    }
}

/// <summary>Dev UI controls for live-editing metallic and leather PBR material parameters of leash skins.</summary>
internal sealed class LeashSkinTuner(Settings config, StandInLooks standInLooks, PropModels propModels) {
    private string tuneSkin = "steel";

    /// <summary>A skin's look tuned - put on the leashes with it as soon as a slider's let go.</summary>
    internal bool Draw() {
        var changed = false;
        ImGui.SetNextItemWidth(Width);
        if(ImGui.BeginCombo("Skin##tuneskin", LeashSkinName(tuneSkin))) {
            foreach(var (id, name, _) in LeashSkins) if(id != LeashSkinClassic && ImGui.Selectable(name, id == tuneSkin)) tuneSkin = id;
            ImGui.EndCombo();
        }
        var look = standInLooks.Look(tuneSkin).Copy();
        var edited = false;
        var apply = false;
        void Done() { if(ImGui.IsItemDeactivatedAfterEdit()) apply = true; }
        ImGui.SetNextItemWidth(Width);
        edited |= ImGui.ColorEdit3("Metal colour", ref look.Metal); Done();
        ImGui.SetNextItemWidth(Width);
        edited |= ImGui.SliderFloat("Metal roughness", ref look.MetalRough, 0.02f, 1f, "%.2f"); Done();
        if(ImGui.IsItemHovered()) PluginTip.Text("Low: a sharp mirror shine; high: soft, brushed.");
        ImGui.SetNextItemWidth(Width);
        edited |= ImGui.SliderFloat("Metalness", ref look.Metalness, 0f, 1f, "%.2f"); Done();
        if(ImGui.IsItemHovered()) PluginTip.Text("1: all metal (its colour from reflections - darker where there's little to reflect);\nlower: some of its own colour lit too (brighter, less like metal).");
        ImGui.SetNextItemWidth(Width);
        edited |= ImGui.SliderFloat("Shine", ref look.Shine, 0f, 4f, "%.2f"); Done();
        if(ImGui.IsItemHovered()) PluginTip.Text("How bright its highlights are.");
        ImGui.SetNextItemWidth(Width);
        edited |= ImGui.SliderFloat("Glow", ref look.Glow, 0f, 0.5f, "%.3f"); Done();
        if(ImGui.IsItemHovered()) PluginTip.Text("A little light of its own (its colour) - lifts it out of the dark.");
        ImGui.SetNextItemWidth(Width);
        edited |= ImGui.ColorEdit3("Leather colour", ref look.Leather); Done();
        ImGui.SetNextItemWidth(Width);
        edited |= ImGui.SliderFloat("Leather roughness", ref look.LeatherRough, 0.02f, 1f, "%.2f"); Done();
        if(edited) {
            config.LeashSkinLooks ??= new();
            config.LeashSkinLooks[tuneSkin] = look;
            changed = true;
        }
        if(apply) propModels.SkinTuned(tuneSkin);
        if(ImGui.Button("Back as it comes##skinreset")) {
            config.LeashSkinLooks?.Remove(tuneSkin);
            propModels.SkinTuned(tuneSkin);
            changed = true;
        }
        ImGui.SameLine();
        if(ImGui.Button("Copy the numbers##skincopy")) {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            string F(float v) => v.ToString("0.###", ci) + "f";
            string V(Vector3 v) => $"new({F(v.X)}, {F(v.Y)}, {F(v.Z)})";
            ImGui.SetClipboardText($"\"{tuneSkin}\" => new() {{ Metal = {V(look.Metal)}, MetalRough = {F(look.MetalRough)}, Metalness = {F(look.Metalness)}, Shine = {F(look.Shine)}, Glow = {F(look.Glow)}, Leather = {V(look.Leather)}, LeatherRough = {F(look.LeatherRough)} }},");
        }
        ImGui.TextDisabled("Have a leash out in this skin to see it change.");
        return changed;
    }
}
