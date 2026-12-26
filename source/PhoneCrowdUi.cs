using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

/// <summary>The people around, dropped down from the phone's bar: who's listed (NPCs, players, how near), and each one's look at the
/// camera, hand sign and face. It stays open while you move the camera about - the bar's button shuts it.</summary>
/// <param name="shown">A sign that's in the lists.</param>
/// <param name="endSignDrag">A hand being moved about is let go of.</param>
internal sealed class CrowdList(Settings mine, PhoneCrowd crowd, WornFace yours, PickList lists, DroolPicking drool, Func<Gesture, bool> shown, Action save, Action endSignDrag) {
    private float rowsTall;        // (the rows, as they came out last frame)

    /// <summary>Over its button (<paramref name="button"/>: its middle), above all that's over the bar (no room there: under it).</summary>
    internal void Draw(float button, Vector2 bar, Vector2 barSize, float top, ImGuiViewportPtr viewport, float pad, float height, bool zoomUnder) {
        if(!crowd.Open) return;
        var scale = UiScale;
        var gap = 5 * scale;
        var row = MathF.Ceiling(height * .9f);
        var slider = MathF.Ceiling(height * .62f);
        var wide = MathF.Round(MathF.Min(MathF.Max(330 * scale, 21 * ImGui.GetFontSize()), viewport.Size.X - 2 * gap));
        var x = MathF.Round(Math.Clamp(button - wide / 2, viewport.Pos.X + gap, viewport.Pos.X + viewport.Size.X - gap - wide));
        var fixedTall = 2 * pad + height + slider + 3 * gap;
        var under = bar.Y + barSize.Y + gap + (zoomUnder ? PhoneZoomTall(pad, height) + gap : 0);
        var over = top - gap - viewport.Pos.Y;
        var below = viewport.Pos.Y + viewport.Size.Y - under;
        var least = fixedTall + 3 * (row + gap);
        var above = over >= least || over >= below;
        var room = MathF.Max(row, (above ? over : below) - fixedTall);
        var rows = MathF.Min(MathF.Max(rowsTall, row), MathF.Min(room, 9 * (row + gap)));
        var size = new Vector2(wide, MathF.Ceiling(fixedTall + rows));
        var at = new Vector2(x, MathF.Round(above ? top - gap - size.Y : under));
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, new Vector4(.54f, .4f, .8f, 1));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, new Vector4(.7f, .55f, 1, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(.16f, .15f, .23f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(.2f, .18f, .29f, 1));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, Vector4.Zero);
        if(ImGui.Begin("##slappyphonecrowd", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav)) {
            var across = size.X - 2 * pad;
            var half = new Vector2((across - gap) / 2, height);
            var changed = false;
            if(PhoneButton("NPC", half, mine.PhoneCrowdNpc)) { mine.PhoneCrowdNpc = !mine.PhoneCrowdNpc; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("List NPCs.");
            ImGui.SameLine();
            if(PhoneButton("PC", half, mine.PhoneCrowdPc)) { mine.PhoneCrowdPc = !mine.PhoneCrowdPc; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("List players.");
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(gap, MathF.Max(1, (slider - ImGui.GetFontSize()) / 2)));
            ImGui.SetNextItemWidth(across);
            var within = Math.Clamp(mine.PhoneCrowdWithin, PhoneCrowd.Least, PhoneCrowd.Furthest);
            if(ImGui.SliderFloat("##phonecrowdwithin", ref within, PhoneCrowd.Least, PhoneCrowd.Furthest, "Within %.0f m", ImGuiSliderFlags.NoInput)) {
                mine.PhoneCrowdWithin = MathF.Round(within);
                crowd.LookAgain();   // (seen at once)
            }
            if(ImGui.IsItemDeactivatedAfterEdit()) changed = true;
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { mine.PhoneCrowdWithin = PhoneCrowd.Usual; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How near you they have to be. Right-click for 8 m.");
            ImGui.PopStyleVar();
            if(changed) { save(); crowd.LookAgain(); }
            var line = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddLine(line, line + new Vector2(across, 0), 0x33FFFFFF);
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + gap);
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(gap, MathF.Max(1, (row - ImGui.GetFontSize()) / 2)));
            ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 8 * scale);
            if(ImGui.BeginChild("##crowdrows", new Vector2(across, ImGui.GetContentRegionAvail().Y))) {
                var from = ImGui.GetCursorPosY();
                if(crowd.Near.Count == 0) {
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextDisabled(mine.PhoneCrowdNpc || mine.PhoneCrowdPc ? "No one this near." : "Turn on NPC or PC.");
                }
                CrowdOne? pointed = null;
                foreach(var one in crowd.Near) if(Row(one, row, gap)) pointed = one;
                rowsTall = ImGui.GetCursorPosY() - from;
                if(pointed != null) PointOut(pointed);
            }
            ImGui.EndChild();
            ImGui.PopStyleVar(2);
        }
        ImGui.End();
        ImGui.PopStyleColor(6);
    }

    /// <summary>One of them: their name, Look - and once they do, a sign and a face. True: the mouse is on their row.</summary>
    private bool Row(CrowdOne one, float row, float gap) {
        ImGui.PushID(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(one));
        var start = ImGui.GetCursorScreenPos();
        var across = ImGui.GetContentRegionAvail().X;
        var looks = one.Look;
        var lookWide = MathF.Ceiling(ImGui.CalcTextSize("Look").X + 4 * gap);
        var tools = looks && one.Poses ? 2 * (row + gap) : 0;
        var nameWide = across - lookWide - tools - gap;
        var name = one.Name;
        var cut = false;
        while(name.Length > 1 && ImGui.CalcTextSize(cut ? name + "..." : name).X > nameWide) { name = name[..^1]; cut = true; }
        if(cut) name = name.TrimEnd() + "...";
        ImGui.GetWindowDrawList().AddText(start + new Vector2(0, (row - ImGui.GetFontSize()) / 2),
            ImGui.GetColorU32(looks ? new Vector4(.82f, .7f, 1, 1) : new Vector4(.96f, .95f, 1, 1)), name);
        ImGui.Dummy(new Vector2(MathF.Max(1, nameWide), row));
        if(ImGui.IsItemHovered()) PluginTip.Text(FormattableString.Invariant($"{one.Name}\n{(one.Pc ? "Player" : "NPC")}, {one.Far:0.#} m away"));
        if(tools > 0) {
            var posing = crowd.Posing == one;
            ImGui.SameLine();
            if(PhoneIcon(one.Sign.Kind != Gesture.None ? SignIcon(one.Sign.Kind) : FontAwesomeIcon.HandPeace, "crowdsign", row, one.Sign.Kind != Gesture.None || posing && !crowd.PosingFace)) Pose(one, false);
            if(ImGui.IsItemHovered()) PluginTip.Text(one.Sign.Kind != Gesture.None ? "Hand sign: " + GestureNames[(int)one.Sign.Kind] : "Hand sign");
            ImGui.SameLine();
            if(PhoneIcon(one.Face is { } face ? FavoriteIcon(face) : FontAwesomeIcon.Smile, "crowdface", row, one.Face != null || posing && crowd.PosingFace)) Pose(one, true);
            if(ImGui.IsItemHovered()) PluginTip.Text(one.Face is { } worn ? "Face: " + worn.Name : "Face");
        }
        ImGui.SameLine();
        if(PhoneButton("Look", new Vector2(lookWide, row), looks)) crowd.TurnLook(one);
        if(ImGui.IsItemHovered()) PluginTip.Text(looks ? "Looking at the camera. Click to let them go." : "Have them look at the camera.");
        if(crowd.Posing == one && one.Look) { if(crowd.PosingFace) FaceRow(one, row, gap); else SignRow(one, row, gap); }
        var end = ImGui.GetCursorScreenPos();
        ImGui.PopID();
        return ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) &&
            ImGui.IsMouseHoveringRect(start, new Vector2(start.X + across, end.Y - gap));
    }

    private void Pose(CrowdOne one, bool face) {
        endSignDrag();
        crowd.Pose(one, face);
    }

    private void Raise(CrowdOne one, Gesture kind) {
        endSignDrag();
        one.Raise(kind);
    }

    private void SignRow(CrowdOne one, float row, float gap) {
        var kinds = new List<Gesture> { Gesture.None };
        for(var i = 1; i < GestureNames.Length; i++)
            if(GestureNames[i].Length != 0 && shown((Gesture)i) && SignAllowed(one.Who, (Gesture)i)) kinds.Add((Gesture)i);
        var sign = one.Sign;
        var at = Math.Max(0, kinds.IndexOf(sign.Kind));
        ImGui.Indent(2 * gap);
        var box = ImGui.GetContentRegionAvail().X - 3 * row - gap;
        if(PickList.Arrow(true, "back", row)) Raise(one, kinds[(at + kinds.Count - 1) % kinds.Count]);
        ImGui.SameLine(0, 0);
        PickList.PushStyle();
        if(PickList.Begin("##crowdsigns", sign.Kind != Gesture.None ? SignIcon(sign.Kind) : FontAwesomeIcon.HandPeace, sign.Kind == Gesture.None ? "No sign" : GestureNames[(int)sign.Kind],
            box, sign.Kind != Gesture.None)) {
            if(PickList.SignOptions(ref sign, one.Edited(sign.Kind))) one.ForgetEdits(sign.Kind);
            if(sign != one.Sign) one.Raise(sign);
            if(lists.Signs(sign.Kind, kinds.Contains) is { } picked) Raise(one, picked);
            ImGui.EndCombo();
        } else if(ImGui.IsItemHovered() && sign.Kind != Gesture.None) PluginTip.Text("Drag the circles on their hand and elbow to move them.");
        PickList.PopStyle();
        ImGui.SameLine(0, 0);
        if(PickList.Arrow(false, "next", row)) Raise(one, kinds[(at + 1) % kinds.Count]);
        sign = one.Sign;
        ImGui.SameLine();
        ImGui.BeginDisabled(sign.Kind == Gesture.None || PairedSign(sign.Kind));
        // (theirs as you see them: 1 their left, 2 their right, 3 both)
        if(PhoneButton((sign.ActiveSides switch { 1 => "L", 2 => "R", _ => "LR" }) + "##hand", new Vector2(row))) { endSignDrag(); one.Raise(sign with { Sides = sign.Sides switch { 2 => 1, 1 => 3, _ => 2 } }); }
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Their hand: right, left or both.");
        ImGui.Unindent(2 * gap);
    }

    private void FaceRow(CrowdOne one, float row, float gap) {
        const string own = "Their own face";
        var faces = yours.Picks(one.Small);
        var worn = one.Face;
        var now = worn == null ? new FacePick(0) : one.Picked;
        var at = Math.Max(0, faces.IndexOf(now));
        void Wear(FacePick pick) => one.Wear(pick, mine.IdleFaceStrength);
        ImGui.Indent(2 * gap);
        var box = ImGui.GetContentRegionAvail().X - 2 * row;
        if(PickList.Arrow(true, "back", row)) Wear(faces[(at + faces.Count - 1) % faces.Count]);
        ImGui.SameLine(0, 0);
        PickList.PushStyle();
        if(PickList.Begin("##crowdfaces", worn != null ? FavoriteIcon(worn) : FontAwesomeIcon.Smile, worn?.Name ?? own, box, worn != null)) {
            if(lists.Faces(faces, now, own) is { } picked) Wear(picked);
            Tuning(one);
            ImGui.EndCombo();
        }
        PickList.PopStyle();
        ImGui.SameLine(0, 0);
        if(PickList.Arrow(false, "next", row)) Wear(faces[(at + 1) % faces.Count]);
        ImGui.Unindent(2 * gap);
    }

    /// <summary>How theirs is set, under the faces.</summary>
    private void Tuning(CrowdOne one) {
        var had = one.Face;
        var p = (had ?? new IdleFacePreset { Linked = true, Strength = SettingsDefaults.IdleFaceStrength }).Copy();
        if(PickList.FaceTuning(p, had != null, one.Small, out _, out var pick, out var drop, drool.On()) && had != null) one.Tune(p);
        if(drop) { drool.Drop(); one.DripFrom(p.Tongue, default); }
        if(pick) drool.Pick(one.Who, p.Tongue, one);
    }

    /// <summary>Which of them it is: an arrow over their head.</summary>
    private static void PointOut(CrowdOne one) {
        if(one.AboveHead() is not { } world || !GameGui.WorldToScreen(world, out var tip)) return;
        var s = 9 * UiScale;
        var draw = ImGui.GetBackgroundDrawList();
        Vector2 a = tip + new Vector2(-s, -1.3f * s), b = tip + new Vector2(s, -1.3f * s);
        draw.AddTriangleFilled(a, b, tip, ImGui.GetColorU32(new Vector4(.7f, .55f, 1, 1)));
        draw.AddTriangle(a, b, tip, 0xC0000000, 1.5f * UiScale);
    }
}
