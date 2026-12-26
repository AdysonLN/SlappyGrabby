using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

// The lists of hand signs and faces on the phone - yours, and those of the people around: a search, an icon by each, your
// saved faces first.
public sealed partial class Plugin {
    private static readonly (string Name, Gesture First, Gesture Last)[] SignGroups = {
        ("One hand", Gesture.Wave, Gesture.MiddleFinger), ("Two hands", Gesture.Heart, Gesture.Prayer), ("Suggestive", Gesture.InAndOut, Gesture.LipV),
        ("Everyday", Gesture.Salute, Gesture.ThumbsDown), ("Expressive", Gesture.FingerHeart, Gesture.PinkyPromise), ("Poses", Gesture.CrossedArms, Gesture.CheekHook),
    };

    private string pickSearch = string.Empty;
    private bool pickEnter;             // (Enter in the search: the first one found)
    private bool pickHeadingDue;        // (a group's name: only once there's one of it to show)
    private string pickHeading = string.Empty;

    internal static void PushPickStyle() {
        ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(.07f, .07f, .11f, .98f));
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(.43f, .29f, .68f, 1));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(.28f, .25f, .39f, 1));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(.36f, .24f, .56f, 1));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
    }
    internal static void PopPickStyle() => ImGui.PopStyleColor(5);

    /// <summary>The next / last arrow at a list's end: one piece with its box.</summary>
    internal static bool PickArrow(bool left, string id, float size) {
        var pressed = ImGui.InvisibleButton("##arrow" + id, new Vector2(size));
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, max, ImGui.GetColorU32(ImGui.IsItemActive() ? ImGuiCol.ButtonActive : ImGui.IsItemHovered() ? ImGuiCol.ButtonHovered : ImGuiCol.Button),
            ImGui.GetStyle().FrameRounding, left ? ImDrawFlags.RoundCornersLeft : ImDrawFlags.RoundCornersRight);
        SharpFonts.PushIcon();
        var glyph = (left ? FontAwesomeIcon.ChevronLeft : FontAwesomeIcon.ChevronRight).ToIconString();
        draw.AddText((min + max - ImGui.CalcTextSize(glyph)) / 2, ImGui.GetColorU32(ImGuiCol.Text), glyph);
        ImGui.PopFont();
        return pressed;
    }

    /// <summary>A list's own box, shut - between its two arrows: the icon and name of what's picked. (True: it's open - EndCombo when done.)</summary>
    internal static bool BeginPick(string id, FontAwesomeIcon icon, string name, float wide, bool lit) {
        var glyph = icon.ToIconString();
        var px = ImGui.GetFontSize();
        var room = 1.35f * px;
        var font = SharpFonts.For(px, true);
        var size = Measure(font, px, glyph);
        var pad = ImGui.GetStyle().FramePadding;
        var at = ImGui.GetCursorScreenPos();
        var tall = ImGui.GetFrameHeight();
        var draw = ImGui.GetWindowDrawList();   // (the box's own window: open, the list is the one being drawn)
        ImGui.SetNextItemWidth(wide);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(2 * pad.X + room, pad.Y));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 0f);
        var open = ImGui.BeginCombo(id, name, ImGuiComboFlags.HeightLargest | ImGuiComboFlags.NoArrowButton);
        ImGui.PopStyleVar(2);
        draw.AddText(font, px, at + new Vector2(pad.X + (room - size.X) / 2, (tall - size.Y) / 2), ImGui.GetColorU32(lit ? new Vector4(.78f, .62f, 1, 1) : new Vector4(.96f, .95f, 1, 1)), glyph);
        // (a list, not just a name: a small mark at its end)
        var mark = at + new Vector2(wide - pad.X - .4f * px, tall / 2);
        draw.AddTriangleFilled(mark + new Vector2(-.24f, -.12f) * px, mark + new Vector2(.24f, -.12f) * px, mark + new Vector2(0, .16f) * px, 0x88FFFFFF);
        return open;
    }

    /// <summary>Over the signs: how the one that's up is done. True: put its hand back where it was.</summary>
    internal static bool SignOptions(ref SignChoice sign, bool moved) {
        var wide = PickWide;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var tall = MathF.Ceiling(1.6f * ImGui.GetFontSize());
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(gap, (tall - ImGui.GetFontSize()) / 2));
        var half = new Vector2((wide - gap) / 2, tall);
        if(PhoneButton("Animate", half, sign.Animate)) sign = sign with { Animate = !sign.Animate };
        ImGui.SameLine();
        if(PhoneButton("Matching face", half, sign.Face)) sign = sign with { Face = !sign.Face };
        if(ImGui.IsItemHovered()) PluginTip.Text("Wear the expression that comes with each sign.");
        if(SuggestiveSign(sign.Kind) && sign.Face && PhoneButton("Tongue", new Vector2(wide, tall), sign.Tongue)) sign = sign with { Tongue = !sign.Tongue };
        ImGui.BeginDisabled(!moved);
        var back = PhoneButton("Reset hand position", new Vector2(wide, tall));
        ImGui.EndDisabled();
        ImGui.PopStyleVar();
        return back;
    }

    /// <summary>The search over a list.</summary>
    private void PickSearch(float wide) {
        if(ImGui.IsWindowAppearing()) { pickSearch = string.Empty; ImGui.SetKeyboardFocusHere(); }
        ImGui.SetNextItemWidth(wide);
        pickEnter = ImGui.InputTextWithHint("##picksearch", "Search...", ref pickSearch, 64, ImGuiInputTextFlags.EnterReturnsTrue) && pickSearch.Trim().Length > 0;
        pickHeadingDue = false;
    }

    private void PickHeading(string name) { pickHeading = name; pickHeadingDue = true; }

    /// <summary>A line of a list, if the search has it. True: picked.</summary>
    private bool PickRow(string id, FontAwesomeIcon icon, string name, bool on, bool dev = false) {
        var query = pickSearch.Trim();
        if(query.Length > 0 && !name.Contains(query, StringComparison.OrdinalIgnoreCase)) return false;
        if(pickHeadingDue) {
            pickHeadingDue = false;
            ImGui.Spacing();
            ImGui.TextDisabled(pickHeading);
        }
        var em = ImGui.GetFontSize();
        var tall = MathF.Ceiling(1.55f * em);
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.Selectable("##pick" + id, on, ImGuiSelectableFlags.None, new Vector2(0, tall));
        if(on && ImGui.IsWindowAppearing()) ImGui.SetScrollHereY();
        var colour = ImGui.GetColorU32(dev ? new Vector4(1, .42f, .42f, 1) : new Vector4(.96f, .95f, 1, 1));
        var draw = ImGui.GetWindowDrawList();
        SharpFonts.PushIcon();
        var glyph = icon.ToIconString();
        var size = ImGui.CalcTextSize(glyph);
        draw.AddText(at + new Vector2(em - size.X / 2, (tall - size.Y) / 2), colour, glyph);
        ImGui.PopFont();
        draw.AddText(at + new Vector2(2.15f * em, (tall - em) / 2), colour, name);
        if(!pickEnter) return pressed;
        pickEnter = false;
        return true;
    }

    internal static bool BeginPickRows(float wide, float lines) => ImGui.BeginChild("##pickrows", new Vector2(wide, MathF.Min(lines * ImGui.GetFontSize(), .45f * ImGui.GetMainViewport().Size.Y)));

    private static float PickWide => MathF.Max(17 * ImGui.GetFontSize(), ImGui.GetContentRegionAvail().X);

    /// <summary>The signs (in an open popup), searched. Not null: the one picked - and the list shut.</summary>
    private Gesture? PickSignList(Gesture now, Func<Gesture, bool> offered) {
        var wide = PickWide;
        PickSearch(wide);
        Gesture? picked = null;
        if(BeginPickRows(wide, 24)) {
            if(PickRow("none", FontAwesomeIcon.Ban, "No sign", now == Gesture.None)) picked = Gesture.None;
            foreach(var (name, first, last) in SignGroups) {
                PickHeading(name);
                for(var kind = first; kind <= last; kind++)
                    if(GestureNames[(int)kind].Length != 0 && offered(kind) && PickRow(((int)kind).ToString(), SignIcon(kind), GestureNames[(int)kind], kind == now, DevOnlySign(kind))) picked = kind;
            }
            pickHeadingDue = false;
        }
        ImGui.EndChild();
        if(picked != null) ImGui.CloseCurrentPopup();
        return picked;
    }

    /// <summary>The faces (in an open popup), searched, the saved ones first. Not null: the one picked -
    /// the list stays open, to see it and to set it (FaceTuning).</summary>
    private FacePick? PickFaceList(FacePick now, string none, bool everyday = false) {
        var wide = PickWide;
        PickSearch(wide);
        FacePick? picked = null;
        if(BeginPickRows(wide, 18)) {
            var group = -1;
            var line = 0;
            foreach(var pick in FacePicks(everyday)) {
                var its = pick.Saved != null ? 3 : pick.Id == 0 ? -1 : FaceGroup(pick.Id);
                if(its != group) PickHeading((group = its) switch { 3 => "Favorites", 2 => "Expressions", 1 => "Everyday", _ => "More expressions" });
                var look = IdleLookFor(pick.Id);
                if(PickRow("f" + line++, pick.Saved is { } fav ? FavoriteIcon(fav) : look?.Icon ?? FontAwesomeIcon.Meh, pick.Saved?.Name ?? look?.Style.Name ?? none, pick == now)) picked = pick;
            }
            pickHeadingDue = false;
        }
        ImGui.EndChild();
        return picked;
    }

    /// <summary>Under the faces: how strong each part of it is, the tongue and the drool. True: something's been changed -
    /// Done: and let go of.</summary>
    private bool FaceTuning(IdleFacePreset p, bool any, bool plain, out bool done, out bool pickSpot, out bool dropSpot, bool picking) {
        var changed = false;
        var let = false;
        pickSpot = dropSpot = false;
        var wide = PickWide;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var em = ImGui.GetFontSize();
        var tall = MathF.Ceiling(1.6f * em);
        var line = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(line, line + new Vector2(wide, 0), 0x33FFFFFF);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + gap);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, new Vector4(.54f, .4f, .8f, 1));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, new Vector4(.7f, .55f, 1, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(.16f, .15f, .23f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(.2f, .18f, .29f, 1));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(gap, (tall - em) / 2));
        ImGui.BeginDisabled(!any);
        bool Slider(string name, ref float value, float least, float most, float usual, string format, float times, float indent) {
            if(indent > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + indent);
            ImGui.SetNextItemWidth(wide - indent);
            var shown = value * times;
            var moved = ImGui.SliderFloat("##tune" + name, ref shown, least * times, most * times, name + "  " + format, ImGuiSliderFlags.AlwaysClamp);
            if(moved) value = Math.Clamp(shown / times, least, most);
            let |= ImGui.IsItemDeactivatedAfterEdit();
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { value = usual; moved = let = true; }
            changed |= moved;
            return moved;
        }
        // (chained: one for the whole face)
        if(PhoneIcon(p.Linked ? FontAwesomeIcon.Link : FontAwesomeIcon.Unlink, "chain", tall, p.Linked)) {
            p.Linked = !p.Linked;
            if(p.Linked) p.MouthStrength = p.CheekStrength = p.Strength;
            changed = let = true;
        }
        if(ImGui.IsItemHovered()) PluginTip.Text(p.Linked ? "Set the upper face, mouth and cheeks apart." : "One strength for the whole face.");
        ImGui.SameLine();
        var aside = tall + gap;
        void Percent(string name, ref float value, float least, float usual, float indent) => Slider(name, ref value, least, MaxIdleStrength, usual, "%.0f%%", 100, indent);
        wide -= aside;
        if(p.Linked) {
            Percent("Face", ref p.Strength, MinIdleStrength, SettingsDefaults.IdleFaceStrength, 0);
            p.MouthStrength = p.CheekStrength = p.Strength;
        } else {
            Percent("Upper face", ref p.Strength, MinIdleStrength, SettingsDefaults.IdleFaceStrength, 0);
            wide += aside;
            Percent("Mouth", ref p.MouthStrength, 0, SettingsDefaults.IdleMouthStrength, aside);
            Percent("Cheeks", ref p.CheekStrength, 0, SettingsDefaults.IdleCheekStrength, aside);
            wide -= aside;
        }
        wide += aside;
        if(!plain) {
            var half = new Vector2((wide - gap) / 2, tall);
            if(PhoneButton("Tongue", half, p.Tongue)) { p.Tongue = !p.Tongue; changed = let = true; }
            ImGui.SameLine();
            if(PhoneButton("Drool", half, p.Drool)) { p.Drool = !p.Drool; changed = let = true; }
            if(p.Tongue) {
                Slider("Tongue tilt", ref p.TongueLift, -TongueLiftMost, TongueLiftMost, 0, "%+.0f\u00b0", 1, 0);
                Slider("Tongue side", ref p.TongueSide, -TongueLiftMost, TongueLiftMost, 0, "%+.0f\u00b0", 1, 0);
            }
            if(p.Drool) {
                if(PhoneButton(picking ? "Cancel" : p.Tongue ? "Pick drool spot (tongue)" : "Pick drool spot (lip)", new Vector2(wide - aside, tall), picking)) pickSpot = true;
                if(ImGui.IsItemHovered()) PluginTip.Text("Then click on the face where it should drip from.");
                ImGui.SameLine();
                if(PhoneIcon(FontAwesomeIcon.Undo, "spot", tall)) dropSpot = true;
                if(ImGui.IsItemHovered()) PluginTip.Text("Back to the usual spot.");
            }
        }
        ImGui.EndDisabled();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(4);
        done = let;
        return changed;
    }

    /// <summary>...yours.</summary>
    private void MyFaceTuning() {
        var c = mainConfig;
        var p = CaptureFace(string.Empty);
        var who = SelfActor()?.Address ?? 0;
        var any = IdleLookFor(c.IdleFace) != null || (c.IdleFaceCombine && IdleLookFor(c.IdleFaceMouth) != null);
        if(FaceTuning(p, any, false, out var done, out var pick, out var drop, droolPick != null)) {
            ApplyFace(p);
            UnlinkPhoneFace();
        }
        if(drop) {
            droolPick = null;
            if(p.Tongue) c.FaceTongueRest = SettingsDefaults.FaceTongueRest; else c.FaceLipRest = SettingsDefaults.FaceLipRest;
            done = true;
        }
        if(pick) PickDroolSpot(who, p.Tongue, null);
        if(done) Save();
    }

    /// <summary>...someone else's in your shot.</summary>
    private void CrowdFaceTuning(CrowdOne one) {
        var had = CrowdFace(one);
        var p = (had ?? new IdleFacePreset { Linked = true, Strength = SettingsDefaults.IdleFaceStrength }).Copy();
        if(FaceTuning(p, had != null, one.Small, out _, out var pick, out var drop, droolPick != null) && had != null) one.Worn = p;
        if(drop) { droolPick = null; if(p.Tongue) one.TongueRest = default; else one.LipRest = default; }
        if(pick) PickDroolSpot(one.Who, p.Tongue, one);
    }
}
