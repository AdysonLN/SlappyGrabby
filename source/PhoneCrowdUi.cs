using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

// The people around, dropped down from the phone's bar: who's listed (NPCs, players, how near), and each one's look at the
// camera, hand sign and face. It stays open while you move the camera about - the bar's button shuts it.
public sealed partial class Plugin {
    private bool crowdOpen;
    private CrowdOne? crowdPosing;      // (whose sign or face is open under their row)
    private bool crowdPosingFace;
    private float crowdRowsTall;        // (the rows, as they came out last frame)

    /// <summary>Over its button, above the aim key's note and the capture button (no room there: under the bar).</summary>
    private void DrawCrowdList(Vector2 bar, Vector2 barSize, float top, ImGuiViewportPtr viewport, float pad, float height, float photoTop, bool zoomUnder) {
        if(!crowdOpen) return;
        var scale = UiScale;
        var gap = 5 * scale;
        var row = MathF.Ceiling(height * .9f);
        var slider = MathF.Ceiling(height * .62f);
        var wide = MathF.Round(MathF.Min(MathF.Max(330 * scale, 21 * ImGui.GetFontSize()), viewport.Size.X - 2 * gap));
        var x = MathF.Round(Math.Clamp(crowdButtonAt - wide / 2, viewport.Pos.X + gap, viewport.Pos.X + viewport.Size.X - gap - wide));
        if(photoTop < top) top = photoTop;
        if(phoneCam == 0 && aimNoteTop < top) top = aimNoteTop;
        var fixedTall = 2 * pad + height + slider + 3 * gap;
        var under = bar.Y + barSize.Y + gap + (zoomUnder ? PhoneZoomTall(pad, height) + gap : 0);
        var over = top - gap - viewport.Pos.Y;
        var below = viewport.Pos.Y + viewport.Size.Y - under;
        var least = fixedTall + 3 * (row + gap);
        var above = over >= least || over >= below;
        var room = MathF.Max(row, (above ? over : below) - fixedTall);
        var rows = MathF.Min(MathF.Max(crowdRowsTall, row), MathF.Min(room, 9 * (row + gap)));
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
            if(PhoneButton("NPC", half, config.PhoneCrowdNpc)) { config.PhoneCrowdNpc = !config.PhoneCrowdNpc; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("List NPCs.");
            ImGui.SameLine();
            if(PhoneButton("PC", half, config.PhoneCrowdPc)) { config.PhoneCrowdPc = !config.PhoneCrowdPc; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("List players.");
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(gap, MathF.Max(1, (slider - ImGui.GetFontSize()) / 2)));
            ImGui.SetNextItemWidth(across);
            var within = Math.Clamp(config.PhoneCrowdWithin, CrowdLeast, CrowdFurthest);
            if(ImGui.SliderFloat("##phonecrowdwithin", ref within, CrowdLeast, CrowdFurthest, "Within %.0f m", ImGuiSliderFlags.NoInput)) {
                config.PhoneCrowdWithin = MathF.Round(within);
                crowdLookedFor = default;   // (seen at once)
            }
            if(ImGui.IsItemDeactivatedAfterEdit()) changed = true;
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.PhoneCrowdWithin = CrowdUsual; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How near you they have to be. Right-click for 8 m.");
            ImGui.PopStyleVar();
            if(changed) { Save(); crowdLookedFor = default; }
            var line = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddLine(line, line + new Vector2(across, 0), 0x33FFFFFF);
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + gap);
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(gap, MathF.Max(1, (row - ImGui.GetFontSize()) / 2)));
            ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 8 * scale);
            if(ImGui.BeginChild("##crowdrows", new Vector2(across, ImGui.GetContentRegionAvail().Y))) {
                var from = ImGui.GetCursorPosY();
                if(crowdShown.Count == 0) {
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextDisabled(config.PhoneCrowdNpc || config.PhoneCrowdPc ? "No one this near." : "Turn on NPC or PC.");
                }
                CrowdOne? pointed = null;
                foreach(var one in crowdShown.ToArray()) if(CrowdRow(one, row, gap)) pointed = one;
                crowdRowsTall = ImGui.GetCursorPosY() - from;
                if(pointed != null) PointOut(pointed);
            }
            ImGui.EndChild();
            ImGui.PopStyleVar(2);
        }
        ImGui.End();
        ImGui.PopStyleColor(6);
    }

    /// <summary>One of them: their name, Look - and once they do, a sign and a face. True: the mouse is on their row.</summary>
    private bool CrowdRow(CrowdOne one, float row, float gap) {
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
            var posing = crowdPosing == one;
            ImGui.SameLine();
            if(PhoneIcon(one.Sign.Kind != Gesture.None ? SignIcon(one.Sign.Kind) : FontAwesomeIcon.HandPeace, "crowdsign", row, one.Sign.Kind != Gesture.None || posing && !crowdPosingFace)) CrowdOpen(one, false);
            if(ImGui.IsItemHovered()) PluginTip.Text(one.Sign.Kind != Gesture.None ? "Hand sign: " + GestureNames[(int)one.Sign.Kind] : "Hand sign");
            ImGui.SameLine();
            if(PhoneIcon(CrowdFace(one) is { } shown ? FavoriteIcon(shown) : FontAwesomeIcon.Smile, "crowdface", row, CrowdFace(one) != null || posing && crowdPosingFace)) CrowdOpen(one, true);
            if(ImGui.IsItemHovered()) PluginTip.Text(CrowdFace(one) is { } worn ? "Face: " + worn.Name : "Face");
        }
        ImGui.SameLine();
        if(PhoneButton("Look", new Vector2(lookWide, row), looks)) { one.Look = !looks; ShareCrowd(); }
        if(ImGui.IsItemHovered()) PluginTip.Text(looks ? "Looking at the camera. Click to let them go." : "Have them look at the camera.");
        if(crowdPosing == one && one.Look) { if(crowdPosingFace) CrowdFaceRow(one, row, gap); else CrowdSignRow(one, row, gap); }
        var end = ImGui.GetCursorScreenPos();
        ImGui.PopID();
        return ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) &&
            ImGui.IsMouseHoveringRect(start, new Vector2(start.X + across, end.Y - gap));
    }

    private void CrowdOpen(CrowdOne one, bool face) {
        var shut = crowdPosing == one && crowdPosingFace == face;
        EndSignDrag();
        crowdPosing = shut ? null : one;
        crowdPosingFace = face;
    }

    private void PickCrowdSign(CrowdOne one, Gesture kind) {
        EndSignDrag();
        one.Sign = one.Sign with { Kind = kind };
    }

    private void CrowdSignRow(CrowdOne one, float row, float gap) {
        var kinds = new List<Gesture> { Gesture.None };
        for(var i = 1; i < GestureNames.Length; i++)
            if(GestureNames[i].Length != 0 && SignShown((Gesture)i) && SignAllowed(one.Who, (Gesture)i)) kinds.Add((Gesture)i);
        var sign = one.Sign;
        var at = Math.Max(0, kinds.IndexOf(sign.Kind));
        ImGui.Indent(2 * gap);
        var box = ImGui.GetContentRegionAvail().X - 3 * row - gap;
        if(PickArrow(true, "back", row)) PickCrowdSign(one, kinds[(at + kinds.Count - 1) % kinds.Count]);
        ImGui.SameLine(0, 0);
        PushPickStyle();
        if(BeginPick("##crowdsigns", sign.Kind != Gesture.None ? SignIcon(sign.Kind) : FontAwesomeIcon.HandPeace, sign.Kind == Gesture.None ? "No sign" : GestureNames[(int)sign.Kind],
            box, sign.Kind != Gesture.None)) {
            if(SignOptions(ref sign, one.Edits.ContainsKey((sign.Kind, 0)) || one.Edits.ContainsKey((sign.Kind, 1)))) {
                one.Edits.TryRemove((sign.Kind, 0), out _);
                one.Edits.TryRemove((sign.Kind, 1), out _);
            }
            if(sign != one.Sign) one.Sign = sign;
            if(PickSignList(sign.Kind, kinds.Contains) is { } picked) PickCrowdSign(one, picked);
            ImGui.EndCombo();
        } else if(ImGui.IsItemHovered() && sign.Kind != Gesture.None) PluginTip.Text("Drag the circles on their hand and elbow to move them.");
        PopPickStyle();
        ImGui.SameLine(0, 0);
        if(PickArrow(false, "next", row)) PickCrowdSign(one, kinds[(at + 1) % kinds.Count]);
        sign = one.Sign;
        ImGui.SameLine();
        ImGui.BeginDisabled(sign.Kind == Gesture.None || PairedSign(sign.Kind));
        // (theirs as you see them: 1 their left, 2 their right, 3 both)
        if(PhoneButton((sign.ActiveSides switch { 1 => "L", 2 => "R", _ => "LR" }) + "##hand", new Vector2(row))) { EndSignDrag(); one.Sign = sign with { Sides = sign.Sides switch { 2 => 1, 1 => 3, _ => 2 } }; }
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Their hand: right, left or both.");
        ImGui.Unindent(2 * gap);
    }

    private void CrowdFaceRow(CrowdOne one, float row, float gap) {
        const string own = "Their own face";
        var faces = FacePicks(one.Small);
        var worn = CrowdFace(one);
        var now = worn == null ? new FacePick(0) : one.Picked;
        var at = Math.Max(0, faces.IndexOf(now));
        void Wear(FacePick pick) {
            var none = pick.Saved == null && pick.Id == 0;
            var strong = ClampIdleStrength(mainConfig.IdleFaceStrength);
            one.Picked = pick;
            one.Worn = none ? null : pick.Saved?.Copy() ?? new IdleFacePreset {
                Name = IdleLookFor(pick.Id)?.Style.Name ?? string.Empty, Face = pick.Id, Linked = true, Strength = strong, MouthStrength = strong, CheekStrength = strong, Tongue = pick.Id == 220
            };
            if(one.Sign.Face != none) one.Sign = one.Sign with { Face = none };   // (a face of their own: not the sign's)
        }
        ImGui.Indent(2 * gap);
        var box = ImGui.GetContentRegionAvail().X - 2 * row;
        if(PickArrow(true, "back", row)) Wear(faces[(at + faces.Count - 1) % faces.Count]);
        ImGui.SameLine(0, 0);
        PushPickStyle();
        if(BeginPick("##crowdfaces", worn != null ? FavoriteIcon(worn) : FontAwesomeIcon.Smile, worn?.Name ?? own, box, worn != null)) {
            if(PickFaceList(now, own, one.Small) is { } picked) Wear(picked);
            CrowdFaceTuning(one);
            ImGui.EndCombo();
        }
        PopPickStyle();
        ImGui.SameLine(0, 0);
        if(PickArrow(false, "next", row)) Wear(faces[(at + 1) % faces.Count]);
        ImGui.Unindent(2 * gap);
    }

    /// <summary>Which of them it is: an arrow over their head.</summary>
    private unsafe void PointOut(CrowdOne one) {
        if(!ObjectAlive(one.Who) || !Root(one.Who, out var rootAt, out var rootTurn, out var rootScale)) return;
        var pose = Pose(one.Who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Read(pose, BoneIndex(one.Body, pose, "j_kao"), out var head, out _)) return;
        var world = rootAt + Vector3.Transform((head + Vector3.UnitY * .3f) * rootScale, rootTurn);
        if(!GameGui.WorldToScreen(world, out var tip)) return;
        var s = 9 * UiScale;
        var draw = ImGui.GetBackgroundDrawList();
        Vector2 a = tip + new Vector2(-s, -1.3f * s), b = tip + new Vector2(s, -1.3f * s);
        draw.AddTriangleFilled(a, b, tip, ImGui.GetColorU32(new Vector4(.7f, .55f, 1, 1)));
        draw.AddTriangle(a, b, tip, 0xC0000000, 1.5f * UiScale);
    }
}
