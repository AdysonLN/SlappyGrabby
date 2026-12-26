using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

/// <summary>What you do for the shot: a hand sign of the hand the phone leaves free, and whose face is shown - the sign's own, the one you wear or
/// one of the game's. Gone with the phone.</summary>
/// <param name="shown">A sign that's in the lists.</param>
/// <param name="handsFree">Your hands do nothing else: one being moved about is let go of, one of the old signs lowered.</param>
internal sealed class PhoneFaces(Settings mine, WornFace worn, HeldFaces held, Func<Gesture, bool> shown, Action save, Action handsFree) {
    private volatile SignChoice sign = new();

    /// <summary>The game's own faces are what's picked from.</summary>
    internal bool Vanilla { get; private set; }

    /// <summary>The sign, made by the free hand.</summary>
    internal SignChoice Sign {
        get {
            var choice = sign;
            var free = mine.PhoneRightHand ? 1 : 2;
            return choice.Sides == free ? choice : choice with { Sides = free };
        }
    }

    /// <summary>...kept so: the phone has changed hands.</summary>
    internal SignChoice Settled() {
        var choice = Sign;
        if(choice.Sides != sign.Sides) sign = choice;
        return choice;
    }

    /// <summary>One that was up as the phone came out goes on, if one hand can make it.</summary>
    internal void TakeUp(SignChoice raised) {
        if(raised is { Kind: not Gesture.None, Duo: null } && PhoneGesture(raised.Kind) && shown(raised.Kind))
            sign = sign with { Kind = raised.Kind, Animate = raised.Animate, Face = raised.Face, Tongue = raised.Tongue };
    }

    /// <summary>The phone's put away.</summary>
    internal void Forget() {
        Vanilla = false;
        sign = new();
    }

    /// <summary>One hand can make it, and it's one for them.</summary>
    internal bool Offered(nint actor, Gesture kind) => PhoneGesture(kind) && shown(kind) && SignAllowed(actor, kind);

    internal void Pick(Gesture kind) {
        handsFree();
        sign = Sign with { Kind = kind };
        if(kind != Gesture.None && sign.Face) { held.Stop(); Vanilla = false; }
    }

    /// <summary>The same sign, made otherwise.</summary>
    internal void Make(SignChoice how) {
        var face = how.Face && !sign.Face;
        sign = how;
        if(face) { held.Stop(); Vanilla = false; }
    }

    /// <summary>The next / last hand sign there is for you (after the last: none, then round again).</summary>
    internal void CycleSign(int step) {
        var actor = SelfActor()?.Address ?? 0;
        var kinds = new List<Gesture> { Gesture.None };
        for(int i = 1; i < GestureNames.Length; ++i)
            if(Offered(actor, (Gesture)i)) kinds.Add((Gesture)i);
        var at = kinds.IndexOf(Sign.Kind);
        Pick(kinds[((at < 0 ? 0 : at) + step + kinds.Count) % kinds.Count]);
    }

    /// <summary>The sign's own face off, so yours is seen.</summary>
    internal void Unlink() {
        if(sign.Kind != Gesture.None && sign.Face) sign = sign with { Face = false };
    }

    /// <summary>The one you wear is shown: not the sign's own, nor one of the game's.</summary>
    internal void ShowYours() {
        Unlink();
        held.Stop();
        Vanilla = false;
    }

    /// <summary>One of the lists' put on you for the shot.</summary>
    internal void Wear(FacePick pick) {
        if(pick.Saved == null) worn.Uncombine();   // (combined, only the eyes would change, and not a word why)
        worn.Wear(pick);
        ShowYours();
        save();
    }

    /// <summary>The next / last face, in the list's order (after the last: none, then round again).</summary>
    internal void CycleFace(int step) {
        var picks = worn.Picks();
        var at = picks.IndexOf(worn.Pick());
        Wear(picks[((at < 0 ? 0 : at) + step + picks.Count) % picks.Count]);
    }

    /// <summary>The game's own faces to pick from, or yours.</summary>
    internal void ChooseVanilla(bool on) {
        Vanilla = on;
        if(!on) held.Stop();
    }

    internal void WearVanilla(ushort id) {
        Unlink();
        held.Wear(id);
    }
}

/// <summary>On the phone's bar: your sign and your face, each a list between two arrows.</summary>
/// <param name="resetHand">The hand of that sign back where it was before you moved it.</param>
internal sealed class PhonePoseBar(Settings mine, PhoneFaces faces, WornFace worn, HeldFaces held, PickList lists, DroolPicking drool, Window faceWindow, Action<Gesture> resetHand, Action save) {
    internal void Draw(float height) {
        var choice = faces.Settled();
        var active = choice.Kind != Gesture.None;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var boxes = MathF.Floor((ImGui.GetContentRegionAvail().X - 4 * height - gap) / 2);   // (the two lists', each with its arrows: half the room there is)
        if(PickList.Arrow(true, "signBack", height)) { faces.CycleSign(-1); choice = faces.Sign; }
        if(ImGui.IsItemHovered()) PluginTip.Text("Previous hand sign");
        ImGui.SameLine(0, 0);
        PickList.PushStyle();
        if(PickList.Begin("##phoneSign", active ? SignIcon(choice.Kind) : FontAwesomeIcon.HandPeace, active ? GestureNames[(int)choice.Kind] : "Hand signs",
            boxes, active)) {
            var was = choice;
            var moved = active && (mine.SignEdits.ContainsKey(SignEditKey(choice.Kind, 0, true)) || mine.SignEdits.ContainsKey(SignEditKey(choice.Kind, 1, true)));
            if(PickList.SignOptions(ref choice, moved)) resetHand(choice.Kind);
            if(choice != was) faces.Make(choice);
            var actor = SelfActor()?.Address ?? 0;
            if(lists.Signs(choice.Kind, kind => faces.Offered(actor, kind)) is { } picked) faces.Pick(picked);
            ImGui.EndCombo();
        } else if(ImGui.IsItemHovered()) PluginTip.Text("Hand signs");
        PickList.PopStyle();
        ImGui.SameLine(0, 0);
        if(PickList.Arrow(false, "signNext", height)) faces.CycleSign(1);
        if(ImGui.IsItemHovered()) PluginTip.Text("Next hand sign");
        ImGui.SameLine();
        if(PickList.Arrow(true, "faceBack", height)) faces.CycleFace(-1);
        if(ImGui.IsItemHovered()) PluginTip.Text("Previous expression");
        ImGui.SameLine(0, 0);
        var face = worn.Pick();
        var faceName = face.Saved?.Name ?? IdleLookFor(face.Id)?.Style.Name;
        drool.Keep();   // (its spot being picked: the list's shut meanwhile)
        PickList.PushStyle();
        if(PickList.Begin("##phoneFaces", face.Saved is { } saved ? FavoriteIcon(saved) : IdleLookFor(face.Id)?.Icon ?? FontAwesomeIcon.Smile,
            faceName ?? "Faces", boxes, faceName != null)) {
            if(PhoneButton("Combine and save...", new Vector2(PickList.Wide, height))) { faceWindow.IsOpen = true; ImGui.CloseCurrentPopup(); }
            if(lists.Faces(worn.Picks(), face, "No face") is { } picked) faces.Wear(picked);
            Tuning();
            ImGui.EndCombo();
        } else {
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) faceWindow.Toggle();
            if(ImGui.IsItemHovered()) PluginTip.Show("Faces", null, ("Pick one", "LMB"), ("Face window", "RMB"));
        }
        PickList.PopStyle();
        ImGui.SameLine(0, 0);
        if(PickList.Arrow(false, "faceNext", height)) faces.CycleFace(1);
        if(ImGui.IsItemHovered()) PluginTip.Text("Next expression");
    }

    /// <summary>How the one you wear is set, under the faces.</summary>
    private void Tuning() {
        var p = worn.Capture(string.Empty);
        var who = SelfActor()?.Address ?? 0;
        if(PickList.FaceTuning(p, worn.Some, false, out var done, out var pick, out var drop, drool.On())) {
            worn.Set(p);
            faces.Unlink();
        }
        if(drop) {
            drool.Drop();
            if(p.Tongue) mine.FaceTongueRest = SettingsDefaults.FaceTongueRest; else mine.FaceLipRest = SettingsDefaults.FaceLipRest;
            done = true;
        }
        if(pick) drool.Pick(who, p.Tongue, null);
        if(done) save();
    }

    /// <summary>(The Face window, the phone out) your expressions or the game's own. True: the game's, and here they are.</summary>
    internal bool FaceChoice() {
        if(ImGui.RadioButton("Expressions", !faces.Vanilla)) faces.ChooseVanilla(false);
        ImGui.SameLine();
        if(ImGui.RadioButton("Vanilla", faces.Vanilla)) faces.ChooseVanilla(true);
        ImGui.Separator();
        if(!faces.Vanilla) return false;
        var all = held.All();
        if(ImGui.Button("Clear")) held.Stop();
        ImGui.SameLine();
        ImGui.BeginDisabled(held.Mine == 0);
        if(ImGui.Button("Replay")) held.Wear(held.Mine);
        ImGui.EndDisabled();
        if(ImGui.BeginChild("##phoneVanilla", ImGui.GetContentRegionAvail())) {
            for(int i = 0; i < all.Count; ++i) {
                var (id, name) = all[i];
                if(ImGui.Selectable($"{name}##vanilla{id}", id == held.Mine)) faces.WearVanilla(id);
            }
        }
        ImGui.EndChild();
        return true;
    }
}
