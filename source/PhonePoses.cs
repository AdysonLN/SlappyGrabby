using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private volatile SignChoice phoneSign = new();
    private bool phoneVanilla;

    private static bool PhoneGesture(Gesture kind) =>
        (int)kind > 0 && (int)kind < GestureNames.Length && GestureNames[(int)kind].Length != 0 && !PairedSign(kind);

    private SignChoice PhoneSignChoice() {
        var choice = phoneSign;
        var free = config.PhoneRightHand ? 1 : 2;
        return choice.Sides == free ? choice : choice with { Sides = free };
    }

    private void UnlinkPhoneFace() {
        if(phoneSign.Kind != Gesture.None && phoneSign.Face) phoneSign = phoneSign with { Face = false };
    }

    // (the face worn as the phone came out - none too: back on as it's put away)
    private (int Face, int Mouth, bool Combine, bool Tongue)? faceBeforePhone;

    private void KeepFaceForPhone() =>
        faceBeforePhone = (config.IdleFace, config.IdleFaceMouth, config.IdleFaceCombine, config.IdleFaceTongue);

    private void RestoreFaceAfterPhone() {
        if(faceBeforePhone is not { } was) return;
        faceBeforePhone = null;
        if(config.IdleFace == was.Face && config.IdleFaceMouth == was.Mouth && config.IdleFaceCombine == was.Combine) return;
        config.IdleFace = was.Face; config.IdleFaceMouth = was.Mouth;
        config.IdleFaceCombine = was.Combine; config.IdleFaceTongue = was.Tongue;
        if(IdleLookFor(config.IdleFace) == null && !(config.IdleFaceCombine && IdleLookFor(config.IdleFaceMouth) != null)) droolPick = null;
        Save();
    }

    private void PickPhoneSign(SignChoice choice, Gesture kind) {
        EndSignDrag();
        mySign = 0;
        phoneSign = choice with { Kind = kind };
        if(kind != Gesture.None && choice.Face) { StopFace(); phoneVanilla = false; }
    }

    /// <summary>The next / last hand sign there is for you (after the last: none, then round again).</summary>
    private void CyclePhoneSign(SignChoice choice, int step) {
        var actor = SelfActor()?.Address ?? 0;
        var kinds = new System.Collections.Generic.List<Gesture> { Gesture.None };
        for(int i = 1; i < GestureNames.Length; ++i)
            if(PhoneGesture((Gesture)i) && SignShown((Gesture)i) && SignAllowed(actor, (Gesture)i)) kinds.Add((Gesture)i);
        var at = kinds.IndexOf(choice.Kind);
        PickPhoneSign(choice, kinds[((at < 0 ? 0 : at) + step + kinds.Count) % kinds.Count]);
    }

    /// <summary>An expression put on (0: none) - the tongue out with one that's the tongue out, back in after it.</summary>
    private void WearIdleFace(int id) {
        var tongueWas = TongueStyleOn(config);
        config.IdleFace = id;
        var tongueNow = TongueStyleOn(config);
        if(tongueNow && !tongueWas) config.IdleFaceTongue = true;
        else if(tongueWas && !tongueNow) config.IdleFaceTongue = false;
        if(IdleLookFor(config.IdleFace) == null && !(config.IdleFaceCombine && IdleLookFor(config.IdleFaceMouth) != null)) droolPick = null;
    }

    // ---- by name: /slappy face <name>, /slappy sign | emote | pose <name>

    private static string NameKey(string name) {
        var key = new System.Text.StringBuilder(name.Length);
        foreach(var c in name) if(char.IsLetterOrDigit(c)) key.Append(char.ToLowerInvariant(c));
        return key.ToString();
    }

    private void FaceByName(string name) {
        var key = NameKey(name);
        if(key is "none" or "off" or "clear") { WearIdleFace(0); Save(); Say("[Slappy & Grabby] face: none."); return; }
        var found = 0;
        foreach(var (id, look) in IdleLooks.Value) {
            var own = NameKey(look.Style.Name);
            if(own == key) { found = id; break; }
            if(found == 0 && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = id;
        }
        if(found == 0) { Say($"[Slappy & Grabby] no face called \"{name}\" - /slappy faces lists them."); return; }
        WearIdleFace(found);
        if(phoneUp) { UnlinkPhoneFace(); StopFace(); phoneVanilla = false; }
        Save();
        Say($"[Slappy & Grabby] face: {IdleLooks.Value[found].Style.Name}.");
    }

    private void SignByName(string name) {
        var key = NameKey(name);
        if(key is "none" or "off" or "clear" or "stop") { if(phoneUp) PickPhoneSign(PhoneSignChoice(), Gesture.None); else LowerSign(); return; }
        var actor = SelfActor()?.Address ?? 0;
        var found = Gesture.None;
        for(var i = 1; i < GestureNames.Length; i++) {
            var kind = (Gesture)i;
            if(GestureNames[i].Length == 0 || !SignShown(kind) || !SignAllowed(actor, kind)) continue;
            var own = NameKey(GestureNames[i]);
            if(own == key) { found = kind; break; }
            if(found == Gesture.None && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = kind;
        }
        if(found == Gesture.None) { Say($"[Slappy & Grabby] no sign called \"{name}\" - /slappy signs lists them."); return; }
        if(phoneUp) {
            // (the phone's out: its free hand's - the two-handed ones wait till it's away)
            if(!PhoneGesture(found)) { Say($"[Slappy & Grabby] {GestureNames[(int)found]} takes both hands - put the phone away first."); return; }
            PickPhoneSign(PhoneSignChoice(), found);
        } else {
            duoState = null;
            characterSign = characterSign with { Kind = found, Height = 0, Width = 0, Reach = 0, Tilt = 0 };
        }
        Say($"[Slappy & Grabby] sign: {GestureNames[(int)found]}.");
    }

    /// <summary>The next / last expression, in the Faces window's order (after the last: none, then round again).
    /// Combined: that's off with it - only the eyes would change, and not a word why.</summary>
    private void CyclePhoneFace(int step) {
        var ids = new System.Collections.Generic.List<int> { 0 };
        for(var group = 2; group >= 0; group--)
            foreach(var id in IdleLooks.Value.Keys)
                if(group == (id >= 200 ? 2 : id >= 100 || id == 4 ? 1 : 0)) ids.Add(id);
        if(config.IdleFaceCombine) {
            var tongue = TongueStyleOn(config);
            config.IdleFaceCombine = false;
            if(tongue && !TongueStyleOn(config)) config.IdleFaceTongue = false;   // (the mouth's tongue goes with the mouth)
        }
        var at = ids.IndexOf(config.IdleFace);
        WearIdleFace(ids[((at < 0 ? 0 : at) + step + ids.Count) % ids.Count]);
        // (your own pick: shown - not the sign's own face, nor a vanilla one)
        UnlinkPhoneFace();
        StopFace();
        phoneVanilla = false;
        Save();
    }

    private void DrawPhonePoses(float height, float unit) {
        var choice = PhoneSignChoice();
        if(choice.Sides != phoneSign.Sides) phoneSign = choice;
        var active = choice.Kind != Gesture.None;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        if(PhoneIcon(Dalamud.Interface.FontAwesomeIcon.ChevronLeft, "signBack", height)) { CyclePhoneSign(choice, -1); choice = PhoneSignChoice(); }
        if(ImGui.IsItemHovered()) PluginTip.Text("Previous hand sign");
        ImGui.SameLine();
        // (the peace sign on the list's own box, its name after it)
        var glyph = Dalamud.Interface.FontAwesomeIcon.HandPeace.ToIconString();
        SharpFonts.PushIcon();
        var glyphWidth = ImGui.CalcTextSize(glyph).X;
        ImGui.PopFont();
        var pad = ImGui.GetStyle().FramePadding;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - height * 6 - gap * 6);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(pad.X * 2 + glyphWidth, pad.Y));
        var listAt = ImGui.GetCursorScreenPos();
        var open = ImGui.BeginCombo("##phoneSign", GestureNames[(int)choice.Kind].Length != 0 && active ? GestureNames[(int)choice.Kind] : "Hand signs", ImGuiComboFlags.HeightLarge);
        ImGui.PopStyleVar();
        var listHovered = ImGui.IsItemHovered();
        SharpFonts.PushIcon();
        ImGui.GetWindowDrawList().AddText(listAt + pad, ImGui.GetColorU32(active ? new Vector4(.78f, .62f, 1, 1) : new Vector4(.96f, .95f, 1, 1)), glyph);
        ImGui.PopFont();
        if(open) {
            var animate = choice.Animate;
            if(ImGui.Checkbox("Animate", ref animate)) phoneSign = choice = choice with { Animate = animate };
            if(SuggestiveSign(choice.Kind) && choice.Face) {
                var tongue = choice.Tongue;
                if(ImGui.Checkbox("Tongue", ref tongue)) phoneSign = choice = choice with { Tongue = tongue };
            }
            ImGui.Separator();
            var actor = SelfActor()?.Address ?? 0;
            for(int i = 0; i < GestureNames.Length; ++i) {
                var kind = (Gesture)i;
                if(i != 0 && (!PhoneGesture(kind) || !SignShown(kind) || !SignAllowed(actor, kind))) continue;
                var devOnly = DevOnlySign(kind);
                if(devOnly) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1, .42f, .42f, 1));
                if(ImGui.Selectable(i == 0 ? "No sign" : GestureNames[i], choice.Kind == kind)) PickPhoneSign(choice, kind);
                if(devOnly) ImGui.PopStyleColor();
            }
            ImGui.EndCombo();
        } else if(listHovered) PluginTip.Text("Hand signs");
        ImGui.SameLine();
        if(PhoneIcon(Dalamud.Interface.FontAwesomeIcon.ChevronRight, "signNext", height)) { CyclePhoneSign(choice, 1); choice = PhoneSignChoice(); }
        if(ImGui.IsItemHovered()) PluginTip.Text("Next hand sign");
        active = choice.Kind != Gesture.None;
        ImGui.SameLine();
        ImGui.BeginDisabled(!active);
        if(PhoneIcon(Dalamud.Interface.FontAwesomeIcon.Undo, "reset", height)) ResetSignEdit(choice.Kind, phone: true);
        if(ImGui.IsItemHovered()) PluginTip.Text("Reset this sign's hand placement on both sides.");
        ImGui.EndDisabled();
        ImGui.SameLine();
        if(PhoneIcon(choice.Face ? Dalamud.Interface.FontAwesomeIcon.Link : Dalamud.Interface.FontAwesomeIcon.Unlink,
            "match", height, choice.Face)) {
            phoneSign = choice with { Face = !choice.Face };
            if(!choice.Face) { StopFace(); phoneVanilla = false; }
        }
        if(ImGui.IsItemHovered()) PluginTip.Text(choice.Face ? "Matching face on. Click to use your own expression." : "Use the expression that comes with each sign.");
        ImGui.SameLine();
        if(PhoneIcon(Dalamud.Interface.FontAwesomeIcon.ChevronLeft, "faceBack", height)) CyclePhoneFace(-1);
        if(ImGui.IsItemHovered()) PluginTip.Text("Previous expression");
        ImGui.SameLine();
        if(PhoneIcon(Dalamud.Interface.FontAwesomeIcon.Smile, "faces", height, idleFaceWindow.IsOpen)) idleFaceWindow.Toggle();
        if(ImGui.IsItemHovered()) PluginTip.Text(IdleLookFor(config.IdleFace) is { } look ? "Faces: " + look.Style.Name : "Faces");
        ImGui.SameLine();
        if(PhoneIcon(Dalamud.Interface.FontAwesomeIcon.ChevronRight, "faceNext", height)) CyclePhoneFace(1);
        if(ImGui.IsItemHovered()) PluginTip.Text("Next expression");
    }

    private bool DrawPhoneFaceChoice() {
        if(ImGui.RadioButton("Expressions", !phoneVanilla)) {
            phoneVanilla = false;
            StopFace();
        }
        ImGui.SameLine();
        if(ImGui.RadioButton("Vanilla", phoneVanilla)) phoneVanilla = true;
        ImGui.Separator();
        if(!phoneVanilla) return false;
        var faces = Faces();
        if(ImGui.Button("Clear")) StopFace();
        ImGui.SameLine();
        ImGui.BeginDisabled(myFace == 0);
        if(ImGui.Button("Replay")) myFacePlays++;
        ImGui.EndDisabled();
        if(ImGui.BeginChild("##phoneVanilla", ImGui.GetContentRegionAvail())) {
            for(int i = 0; i < faces.Count; ++i) {
                var (id, name) = faces[i];
                if(!ImGui.Selectable($"{name}##vanilla{id}", id == myFace)) continue;
                faceAt = i;
                UnlinkPhoneFace();
                myFace = id;
                myFacePlays++;
            }
        }
        ImGui.EndChild();
        return true;
    }
}
