using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using static GrabbySlappy.DevRows;

namespace GrabbySlappy;

/// <summary>The dev window's Signs tab.</summary>
internal sealed class SignsDevPage(Settings config, Signs signs, SignSelection signSelection) {
    private int signEdit = 1, signEditFollows = -1;
    private string signLoadSaid = string.Empty;

    /// <summary>The hand signs: where each is held (pairs see it so too), and trying shapes from a Blender export.</summary>
    internal bool Draw() {
        var changed = false;
        void Slider(string label, ref float value, float def, float min, float max, string format, string tip) {
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat(label, ref value, min, max, format);
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            ImGui.SameLine();
            var same = MathF.Abs(value - def) < 1e-5f;
            ImGui.BeginDisabled(same);
            if(ImGui.SmallButton("Reset##" + label)) { value = def; changed = true; }
            ImGui.EndDisabled();
        }
        if(signSelection.PhoneSign is not 0 and var sign && sign != signEditFollows) signEditFollows = signEdit = sign;
        ImGui.TextWrapped("Signs are made from the phone's bar, with the hand not holding the phone. Settings for:");
        for(var i = 0; i < SignKeys.Length; i++) {
            if(i % 4 != 0) ImGui.SameLine();
            if(ImGui.RadioButton(SignLabels[i] + "##signedit", signEdit == i + 1)) signEdit = i + 1;
        }
        var p = signs.MySignPlace(signEdit);
        var d = SignDefault(signEdit);
        ImGui.Spacing();
        if(signEdit == FlexSign) {
            Slider("Upper arm out##sg", ref p.Side, d.Side, 0f, 1.5f, "x%.2f", "Where the fist is: out to the side, as much of the upper arm's length.");
            Slider("Fist up##sg", ref p.Up, d.Up, -0.5f, 1.5f, "x%.2f", "Up from the shoulder, as much of the forearm's length.");
            Slider("Forward##sg", ref p.Dist, d.Dist, -0.4f, 0.6f, "%.3f m", "Forward (+) or back (-) from the shoulder.");
            Slider("Fist turned##sg", ref p.Turn, d.Turn, -180f, 180f, "%.0f deg", "The fist turned round its own length.");
            Slider("Fist tipped in##sg", ref p.Tilt, d.Tilt, -90f, 90f, "%.0f deg", "The fist tipped in toward your head (+) or out.");
            Slider("Bicep bulge##sg", ref p.Bulge, d.Bulge, 0f, 1f, "%.2f", "How much the upper arm grows round (0: none).");
            Slider("Upper arm twisted (alone)##sgf", ref p.UpperTwist, d.UpperTwist, -180f, 180f, "%.0f deg", "The upper arm twisted round its own length - only it (its skin): the elbow, forearm and fist don't move.");
            Slider("Forearm twisted##sgf", ref p.ForeTwist, d.ForeTwist, -180f, 180f, "%.0f deg", "The forearm twisted round its own length, the fist turning with it - the elbow and upper arm don't move.");
        } else {
            Slider("Out toward the camera##sg", ref p.Dist, d.Dist, -0.2f, 1f, "%.3f m", "How far out from your face toward the phone (its camera) the hand is.");
            Slider("To the side##sg", ref p.Side, d.Side, -0.6f, 0.6f, "%.3f m", "To the sign hand's side (+) or across your face (-).");
            Slider("Up##sg", ref p.Up, d.Up, -0.6f, 0.6f, "%.3f m", "Up (+) or down (-) from your face.");
            Slider("Turned round the fingers##sg", ref p.Turn, d.Turn, -180f, 180f, "%.0f deg", "0: the palm to the camera, 180: the back of the hand; in between: a side toward it.");
            Slider("Tipped to the side##sg", ref p.Tilt, d.Tilt, -90f, 90f, "%.0f deg", "The fingers tipped outward (+) or inward from straight up.");
            Slider("Upper arm twisted (alone)##sg", ref p.UpperTwist, d.UpperTwist, -180f, 180f, "%.0f deg", "The upper arm twisted round its own length - only it (its skin): the elbow, forearm and hand don't move.");
            Slider("Forearm twisted##sg", ref p.ForeTwist, d.ForeTwist, -180f, 180f, "%.0f deg", "The forearm twisted round its own length, the hand (and fingers) turning with it - the elbow and upper arm don't move.");
        }
        if(changed) signs.SetMySignPlace(signEdit, p);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextWrapped("Shapes from Blender (the Hand Signs add-on's JSON) - only on your screen till they're built in:");
        ImGui.SetNextItemWidth(Width * 1.6f);
        changed |= ImGui.InputText("##signfile", ref config.SignFile, 400);
        ImGui.SameLine();
        if(ImGui.Button("Load##signfile")) signLoadSaid = signs.LoadSignShapes(config.SignFile.Trim().Trim('"'));
        ImGui.SameLine();
        if(ImGui.Button("Built-in##signfile")) { signs.BuiltInSigns(); signLoadSaid = "Back to the built-in shapes."; }
        if(signLoadSaid.Length > 0) ImGui.TextDisabled(signLoadSaid);
        if(ImGui.Button("Copy placements##signs")) {
            var text = new System.Text.StringBuilder();
            for(var i = 0; i < SignKeys.Length; i++) {
                var q = signs.MySignPlace(i + 1);
                text.Append(System.FormattableString.Invariant($"[{SignKeys[i]}] dist {q.Dist:0.###} side {q.Side:0.###} up {q.Up:0.###} turn {q.Turn:0.#} tilt {q.Tilt:0.#} bulge {q.Bulge:0.###} twist {q.UpperTwist:0.#}/{q.ForeTwist:0.#}\n"));
            }
            ImGui.SetClipboardText(text.ToString());
        }
        if(ImGui.IsItemHovered()) PluginTip.Text("Copies every sign's placement - paste them to me to make them the defaults.");
        return changed;
    }
}
