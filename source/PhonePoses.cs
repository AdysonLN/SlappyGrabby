using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private volatile SignChoice phoneSign = new();
    private bool phoneVanilla;

    private SignChoice PhoneSignChoice() {
        var choice = phoneSign;
        var free = config.PhoneRightHand ? 1 : 2;
        return choice.Sides == free ? choice : choice with { Sides = free };
    }

    private void UnlinkPhoneFace() {
        if(phoneSign.Kind != Gesture.None && phoneSign.Face) phoneSign = phoneSign with { Face = false };
    }

    private void PickPhoneSign(SignChoice choice, Gesture kind) {
        EndSignDrag();
        mySign = 0;
        phoneSign = choice with { Kind = kind };
        if(kind != Gesture.None && choice.Face) { heldFaces.Stop(); phoneVanilla = false; }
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

    /// <summary>The next / last face, in the list's order (after the last: none, then round again).</summary>
    private void CyclePhoneFace(int step) {
        var picks = FacePicks();
        var at = picks.IndexOf(MyFacePick());
        WearPhoneFace(picks[((at < 0 ? 0 : at) + step + picks.Count) % picks.Count]);
    }

    /// <summary>One of them put on you for the shot.</summary>
    private void WearPhoneFace(FacePick pick) {
        if(pick.Saved is { } fav) WearFavorite(fav);
        else {
            // (combined: off with it - only the eyes would change, and not a word why)
            if(mainConfig.IdleFaceCombine) {
                var tongue = TongueStyleOn(mainConfig);
                mainConfig.IdleFaceCombine = false;
                if(tongue && !TongueStyleOn(mainConfig)) mainConfig.IdleFaceTongue = false;   // (the mouth's tongue goes with the mouth)
            }
            WearIdleFace(pick.Id);
        }
        // (your own pick: shown - not the sign's own face, nor a vanilla one)
        UnlinkPhoneFace();
        heldFaces.Stop();
        phoneVanilla = false;
        Save();
    }

    private void DrawPhonePoses(float height, float unit) {
        var choice = PhoneSignChoice();
        if(choice.Sides != phoneSign.Sides) phoneSign = choice;
        var active = choice.Kind != Gesture.None;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var boxes = MathF.Floor((ImGui.GetContentRegionAvail().X - 4 * height - gap) / 2);   // (the two lists', each with its arrows: half the room there is)
        if(PickArrow(true, "signBack", height)) { CyclePhoneSign(choice, -1); choice = PhoneSignChoice(); }
        if(ImGui.IsItemHovered()) PluginTip.Text("Previous hand sign");
        ImGui.SameLine(0, 0);
        PushPickStyle();
        if(BeginPick("##phoneSign", active ? SignIcon(choice.Kind) : Dalamud.Interface.FontAwesomeIcon.HandPeace, active ? GestureNames[(int)choice.Kind] : "Hand signs",
            boxes, active)) {
            var was = choice;
            var moved = active && (config.SignEdits.ContainsKey(SignEditKey(choice.Kind, 0, true)) || config.SignEdits.ContainsKey(SignEditKey(choice.Kind, 1, true)));
            if(SignOptions(ref choice, moved)) ResetSignEdit(choice.Kind, phone: true);
            if(choice != was) {
                phoneSign = choice;
                if(choice.Face && !was.Face) { heldFaces.Stop(); phoneVanilla = false; }
            }
            var actor = SelfActor()?.Address ?? 0;
            if(PickSignList(choice.Kind, kind => PhoneGesture(kind) && SignShown(kind) && SignAllowed(actor, kind)) is { } picked) {
                PickPhoneSign(choice, picked);
                choice = PhoneSignChoice();
            }
            ImGui.EndCombo();
        } else if(ImGui.IsItemHovered()) PluginTip.Text("Hand signs");
        PopPickStyle();
        ImGui.SameLine(0, 0);
        if(PickArrow(false, "signNext", height)) CyclePhoneSign(choice, 1);
        if(ImGui.IsItemHovered()) PluginTip.Text("Next hand sign");
        ImGui.SameLine();
        if(PickArrow(true, "faceBack", height)) CyclePhoneFace(-1);
        if(ImGui.IsItemHovered()) PluginTip.Text("Previous expression");
        ImGui.SameLine(0, 0);
        var face = MyFacePick();
        var faceName = face.Saved?.Name ?? IdleLookFor(face.Id)?.Style.Name;
        if(droolPick is { OnPhone: true }) droolPickShown = renderFrame;   // (being picked: the list's shut meanwhile)
        PushPickStyle();
        if(BeginPick("##phoneFaces", face.Saved is { } saved ? FavoriteIcon(saved) : IdleLookFor(face.Id)?.Icon ?? Dalamud.Interface.FontAwesomeIcon.Smile,
            faceName ?? "Faces", boxes, faceName != null)) {
            if(PhoneButton("Combine and save...", new Vector2(PickWide, height))) { idleFaceWindow.IsOpen = true; ImGui.CloseCurrentPopup(); }
            if(PickFaceList(face, "No face") is { } worn) WearPhoneFace(worn);
            MyFaceTuning();
            ImGui.EndCombo();
        } else {
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) idleFaceWindow.Toggle();
            if(ImGui.IsItemHovered()) PluginTip.Show("Faces", null, ("Pick one", "LMB"), ("Face window", "RMB"));
        }
        PopPickStyle();
        ImGui.SameLine(0, 0);
        if(PickArrow(false, "faceNext", height)) CyclePhoneFace(1);
        if(ImGui.IsItemHovered()) PluginTip.Text("Next expression");
    }

    private bool DrawPhoneFaceChoice() {
        if(ImGui.RadioButton("Expressions", !phoneVanilla)) {
            phoneVanilla = false;
            heldFaces.Stop();
        }
        ImGui.SameLine();
        if(ImGui.RadioButton("Vanilla", phoneVanilla)) phoneVanilla = true;
        ImGui.Separator();
        if(!phoneVanilla) return false;
        var faces = heldFaces.All();
        if(ImGui.Button("Clear")) heldFaces.Stop();
        ImGui.SameLine();
        ImGui.BeginDisabled(heldFaces.Mine == 0);
        if(ImGui.Button("Replay")) heldFaces.Wear(heldFaces.Mine);
        ImGui.EndDisabled();
        if(ImGui.BeginChild("##phoneVanilla", ImGui.GetContentRegionAvail())) {
            for(int i = 0; i < faces.Count; ++i) {
                var (id, name) = faces[i];
                if(!ImGui.Selectable($"{name}##vanilla{id}", id == heldFaces.Mine)) continue;
                UnlinkPhoneFace();
                heldFaces.Wear(id);
            }
        }
        ImGui.EndChild();
        return true;
    }
}
