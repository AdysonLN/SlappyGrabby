using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

internal static partial class Look {
    // (a text field on the sync card: a darker ground and an edge - the card is the theme's field colour, a plain field
    // doesn't show on it)
    internal static void CardFieldBegin() {
        ImGui.PushStyleColor(ImGuiCol.FrameBg, ImGui.GetColorU32(ImGuiCol.WindowBg));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
    }

    internal static void CardFieldEnd() { ImGui.PopStyleVar(); ImGui.PopStyleColor(); }

    internal static float IconButtonWidth(FontAwesomeIcon icon) {
        float width;
        using(SharpFonts.Icon()) width = ImGui.CalcTextSize(icon.ToIconString()).X;
        return width + ImGui.GetStyle().FramePadding.X * 2;
    }

    // All lists share the same three controls: settings, sound and pause.
    internal static float PairButtonWidth() => MathF.Ceiling(ImGui.GetFrameHeight() * 1.25f);

    internal static float PairButtonsWidth() =>
        3 * PairButtonWidth() + 2 * ImGui.GetStyle().ItemSpacing.X;

    internal static bool PairButton(string id, FontAwesomeIcon icon, Vector4? tint = null, float width = 0) {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width > 0 ? width : PairButtonWidth(), ImGui.GetFrameHeight());
        var clicked = ImGui.InvisibleButton("##" + id, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if(hovered || ImGui.IsItemActive()) {
            var bg = ImGui.IsItemActive() ? ChromeActive : ChromeHover;
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), 4 * UiScale);
        }
        IconText(draw, at + size / 2, icon, tint ?? (hovered ? White : new Vector4(0.82f, 0.82f, 0.84f, 1f)), 0.92f);
        return clicked;
    }

    internal static bool PairPauseButton(bool paused) =>
        PairButton("pause", paused ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause, paused ? Amber : null);

    internal static bool BeginPairsTable(string id, bool direct) {
        const ImGuiTableFlags flags = ImGuiTableFlags.SizingFixedFit;
        if(!ImGui.BeginTable(id, direct ? 4 : 3, flags, new Vector2(ImGui.GetContentRegionAvail().X, 0))) return false;
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
        if(direct) ImGui.TableSetupColumn("Code", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("WWWWW-WWWWW").X * 0.85f);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, PairStatusWidth());
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, PairButtonsWidth());
        return true;
    }

    /// <summary>A small button with an icon (FontAwesome) on it - tinted, if a colour's given.</summary>
    internal static bool IconButton(string id, Dalamud.Interface.FontAwesomeIcon icon, Vector4? tint = null, float width = 0) {
        using var iconFont = SharpFonts.Icon();
        if(tint is { } colour) ImGui.PushStyleColor(ImGuiCol.Text, colour);
        try { return ImGui.Button($"{icon.ToIconString()}##{id}", new Vector2(width, 0)); }
        finally { if(tint != null) ImGui.PopStyleColor(); }
    }

    internal static float PairLabelInset => ImGui.GetFrameHeight() + 7 * UiScale;

    internal static void EmptyPairList(string text) {
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + PairLabelInset);
        ImGui.TextDisabled(text);
    }

    // Reserve room for both indicators so intermittent sounds never shift the controls.
    internal static float PairStatusWidth() => 3 * ImGui.GetFrameHeight();

    internal static void PairStatus(bool paused, bool online) {
        var at = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var x = at.X + PairStatusWidth() + ImGui.GetStyle().CellPadding.X * 0.5f;
        ImGui.GetWindowDrawList().AddLine(new Vector2(x, at.Y + height * 0.15f), new Vector2(x, at.Y + height * 0.85f),
            ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.2f)), UiScale);
        ImGui.AlignTextToFramePadding();
        var icon = paused ? FontAwesomeIcon.Pause : FontAwesomeIcon.User;
        var color = paused ? Amber : online ? Good : new Vector4(0.58f, 0.58f, 0.58f, 1f);
        PairGlyph(icon, color);
        if(ImGui.IsItemHovered()) PluginTip.Text(paused ? "Paused" : online ? "Online" : "Offline");
    }

    internal static void PairGlyph(FontAwesomeIcon icon, Vector4 color) {
        using(SharpFonts.Icon()) ImGui.TextColored(color, icon.ToIconString());
    }

    internal static void BeginPairRow(float width) {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        var padding = ImGui.GetStyle().CellPadding;
        var top = ImGui.GetCursorScreenPos() - padding;
        var bottom = top + new Vector2(width, ImGui.GetFrameHeight() + 2 * padding.Y);
        if(ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(top, bottom, false))
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.085f)));
    }

    internal static bool PairName(string name, float labelX) {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(MathF.Max(1f, ImGui.GetContentRegionAvail().X), ImGui.GetFrameHeight());
        var clicked = ImGui.InvisibleButton("##name", size);
        // Keep the entire cell clickable, including the space underneath the group icon.
        at.X = labelX;
        var color = name.Length == 0 ? ImGuiCol.TextDisabled : ImGuiCol.Text;
        ImGui.GetWindowDrawList().AddText(at + new Vector2(0, (size.Y - ImGui.GetTextLineHeight()) / 2),
            ImGui.GetColorU32(color), name.Length == 0 ? "Add note" : name);
        return clicked;
    }

    internal static void PairCode(string uid) {
        var code = FormatUid(uid);
        var at = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var textSize = ImGui.CalcTextSize(code) * 0.85f;
        var copied = ImGui.InvisibleButton("##copycode", new Vector2(textSize.X, height));
        if(copied) ImGui.SetClipboardText(code);
        var hovered = ImGui.IsItemHovered();
        BigText(ImGui.GetWindowDrawList(), at + new Vector2(0, (height - textSize.Y) / 2), code,
            hovered ? Sky : new Vector4(0.72f, 0.73f, 0.76f, 1f), 0.85f);
        if(copied) PluginTip.Text("Copied!");
        else if(hovered) PluginTip.Action("Copy sync code");
    }
}

/// <summary>Display status of a pair row in the sync list: online, offline, or paused.</summary>
internal enum PairState { Online, Offline, Paused }
/// <summary>Snapshot of one direct or auto pair displayed as a row in the pair list view.</summary>
internal readonly record struct PairRow(string Ident, string Name, nint Address, PairState Status, SyncPair? Direct = null, bool CustomPermissions = false) {
    internal string AudioKey => Direct?.Uid ?? Ident;
}

/// <summary>Draws the searchable, resizable pair list with online, direct, and configured sections in the main window.</summary>
internal sealed class PairListView(Settings config, PairRoster pairRoster, PairList pairList, AutoPairs autoPairs,
    PairSounds pairSounds, ServerLink serverLink, Dictionary<string, nint> byIdent, PairSettingsMenu menu, PairAudioUi audio) {
    private sealed class PairSections {
        public bool Visible = true, Direct, Configured;
    }

    private readonly PairSections pairSections = new();
    private readonly PairSections searchSections = new();

    private float pairContentHeight;
    private readonly PairListSizing pairSizing = new();

    private sealed class PairListSizing {
        private float height, minimum, maximum = float.MaxValue;
        private float windowHeight, requested;
        private bool dirty;

        internal bool BeginFrame(float actual, bool dragging) {
            // Only a change to the window itself is a resize. Folding a card, zooming
            // or reordering sections changes the measured content later in the frame.
            requested = dragging && height > 0 && MathF.Abs(actual - windowHeight) >= 1
                ? MathF.Max(1, height + actual - windowHeight) : 0;
            height = 0;
            // Persist only after the mouse is released, never on every resize frame.
            if(!dirty || dragging) return false;
            dirty = false;
            return true;
        }

        internal float Viewport(Settings settings, float row, float content) {
            minimum = MathF.Ceiling(3 * row);
            if(requested > 0) {
                settings.PairListRows = MathF.Max(minimum, requested) / row;
                dirty = true;
            }
            var preferred = settings.PairListRows > 0 && float.IsFinite(settings.PairListRows)
                ? settings.PairListRows * row
                : content > 0 ? MathF.Min(content,10 * row) : 10 * row;
            height = Math.Clamp(MathF.Round(preferred),minimum,MathF.Max(minimum,maximum));
            return height;
        }

        internal (float Min, float Max) Measure(float total, float screen) {
            windowHeight = MathF.Round(MathF.Min(total,screen));
            if(height == 0) {
                maximum = float.MaxValue;
                return (windowHeight,windowHeight);
            }
            var fixedHeight = total - height;
            maximum = MathF.Floor(screen - fixedHeight);
            return (MathF.Min(screen,MathF.Round(fixedHeight + minimum)),screen);
        }

    }

    internal bool BeginFrame(float actual, bool dragging) => pairSizing.BeginFrame(actual, dragging);
    internal (float Min, float Max) Measure(float total, float screen) => pairSizing.Measure(total, screen);

    internal bool DrawPairViewport(string pairSearch, bool searchChanged) {
        // Keep the search field outside the one scrollable area shared by all groups.
        var style = ImGui.GetStyle();
        var row = ImGui.GetFrameHeight() + 2 * style.CellPadding.Y;
        var height = pairSizing.Viewport(config,row,pairContentHeight);
        // (all of it fits: nothing to scroll - else the wheel nudged the first group up under the search field)
        var fits = pairContentHeight > 0 && pairContentHeight <= height;
        var flags = ImGui.GetIO().KeyCtrl || fits ? ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.None;
        if(fits) flags |= ImGuiWindowFlags.NoScrollbar;
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, style.ScrollbarSize * 0.75f);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, Look.ChromeHover with { W = 0.55f });
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabHovered, Look.ChromeHover);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabActive, Look.ChromeActive);
        var visible = ImGui.BeginChild("##pairlists", new Vector2(0, height), false, flags);
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar();
        try {
            if(!visible) return false;
            if(searchChanged || fits) ImGui.SetScrollY(0);
            // Measure once, including table padding and the current fold state, for the next frame.
            var start = ImGui.GetCursorPosY();
            var changed = DrawPairLists(pairSearch.Trim(), searchChanged);
            pairContentHeight = MathF.Ceiling(MathF.Max(ImGui.GetFrameHeight(), ImGui.GetCursorPosY() - start));
            return changed;
        } finally { ImGui.EndChild(); }
    }

    private readonly List<PairRow> visiblePairs = new(), configuredPairs = new();
    private readonly List<SyncPair> directRows = new();
    private readonly HashSet<string> listedIdents = new();
    private readonly HashSet<string> directUids = new();

    // Code pins and saved preferences identify a character, but only live Slappy presence
    // qualifies a nearby actor for Visible and its bulk audio controls.
    private void CollectPairRows(string find) {
        visiblePairs.Clear();
        configuredPairs.Clear();
        listedIdents.Clear();
        directUids.Clear();
        var now = DateTime.UtcNow;
        foreach(var pair in config.SyncPairs) {
            directUids.Add(pair.Uid);
            if(!pairRoster.Peers.TryGetValue(pair.Uid,out var peer) || !peer.Online || peer.Ident.Length == 0 ||
               !byIdent.TryGetValue(peer.Ident,out var address) || address == 0 || !listedIdents.Add(peer.Ident)) continue;
            var name = autoPairs.NearbyName(peer.Ident,address,pair.Note);
            if(find.Length == 0 || DirectMatch(pair,find,name))
                visiblePairs.Add(new(peer.Ident,name,address,pair.Paused ? PairState.Paused : PairState.Online,pair));
        }

        var autoNames = pairSounds.AutoNames;
        foreach(var uid in pairRoster.AutoUids) {
            if(!pairRoster.AutoOnly(uid) || !pairRoster.Peers.TryGetValue(uid,out var peer) || !peer.Online || peer.Ident.Length == 0) continue;
            AddAuto(peer.Ident,pairList.AutoPrefFor(peer.Ident),true);
        }
        foreach(var pref in config.AutoPairPrefs) AddAuto(pref.Ident,pref,false);
        foreach(var ident in autoNames.Keys) AddAuto(ident,null,false);

        void AddAuto(string ident,AutoPairPref? pref,bool online) {
            if(!listedIdents.Add(ident)) return;
            if(config.CodePins.TryGetValue(ident,out var pin) && directUids.Contains(pin.Uid) &&
                (now-pin.Seen).TotalDays < KnownCodes.PinDays) return;
            var paused = pref?.Paused == true;
            var custom = pref != null && pairList.AutoPrefSet(pref);
            var configured = paused || custom || pairSounds.Override(ident).HasValue;
            if(!online && !configured) return;
            byIdent.TryGetValue(ident,out var address);
            var fallback = pref?.Name is { Length: > 0 } saved ? saved : autoNames.GetValueOrDefault(ident,"someone");
            var name = autoPairs.NearbyName(ident,address,fallback);
            if(find.Length != 0 && !name.Contains(find,StringComparison.OrdinalIgnoreCase)) return;
            var row = new PairRow(ident,name,address,paused ? PairState.Paused : online ? PairState.Online : PairState.Offline,CustomPermissions: custom);
            if(online && address != 0) visiblePairs.Add(row);
            if(configured) configuredPairs.Add(row);
        }
        static int Compare(PairRow a, PairRow b) => a.Status != b.Status ? (int)a.Status - (int)b.Status :
            string.Compare(a.Name,b.Name,StringComparison.OrdinalIgnoreCase);
        visiblePairs.Sort(Compare);
        configuredPairs.Sort(Compare);
    }

    internal static bool DirectMatch(SyncPair pair,string find,string name) =>
        name.Contains(find,StringComparison.OrdinalIgnoreCase) || pair.Note.Contains(find,StringComparison.OrdinalIgnoreCase) ||
        pair.Uid.Contains(find,StringComparison.OrdinalIgnoreCase) || FormatUid(pair.Uid).Contains(find,StringComparison.OrdinalIgnoreCase);

    private bool DrawPairLists(string find, bool searchChanged) {
        var filtering = find.Length > 0;
        var sections = filtering ? searchSections : pairSections;
        if(filtering && searchChanged) sections.Direct = sections.Visible = sections.Configured = true;
        CollectPairRows(find);
        var changed = false;
        if((!filtering || visiblePairs.Count > 0) && PairHeader("Visible", FontAwesomeIcon.Eye,
            visiblePairs.Count(r => r.Status == PairState.Online), visiblePairs.Count, ref sections.Visible, false, ref changed)) {
            if(visiblePairs.Count == 0) Look.EmptyPairList("No visible pairs");
            else changed |= DrawPairRows("##visiblePairs",visiblePairs);
        }

        // Stable partition without rearranging the saved list or moving a row during a click.
        var direct = directRows;
        direct.Clear();
        foreach(var pair in config.SyncPairs)
            if(!pair.Paused && (!filtering || DirectMatch(pair,find,DirectName(pair)))) direct.Add(pair);
        foreach(var pair in config.SyncPairs)
            if(pair.Paused && (!filtering || DirectMatch(pair,find,DirectName(pair)))) direct.Add(pair);
        if(filtering && direct.Count == 0 && visiblePairs.Count == 0 && configuredPairs.Count == 0)
            Look.EmptyPairList("No matching pairs");
        if((!filtering || direct.Count > 0) && PairHeader("Direct Pairs", FontAwesomeIcon.UserFriends,
            direct.Count(DirectOnline), direct.Count, ref sections.Direct, true, ref changed)) {
            if(direct.Count == 0) Look.EmptyPairList("No direct pairs");
            else changed |= DirectPairsTable(direct);
        }
        if((!filtering || configuredPairs.Count > 0) && PairHeader("Configured Auto-Pairs", FontAwesomeIcon.UserCog,
            configuredPairs.Count(r => r.Status == PairState.Online), configuredPairs.Count, ref sections.Configured, null, ref changed)) {
            if(configuredPairs.Count == 0) Look.EmptyPairList("No configured pairs");
            else changed |= DrawPairRows("##autoconfigured",configuredPairs);
        }
        return changed;
    }

    private bool DrawPairRows(string id,List<PairRow> rows) {
        var changed = false;
        var width = ImGui.GetContentRegionAvail().X;
        var labelX = ImGui.GetCursorScreenPos().X + Look.PairLabelInset;
        if(!Look.BeginPairsTable(id, false)) return false;
        string? reset = null;
        SyncPair? remove = null;
        foreach(var (ident,name,address,status,direct,custom) in rows) {
            ImGui.PushID(ident);
            Look.BeginPairRow(width);
            if(Look.PairName(name, labelX) && address != 0) TargetPair(address);
            if(ImGui.IsItemHovered() && address != 0) PluginTip.Action("Target player");
            if(direct != null) {
                changed |= DirectPairControls(direct,ref remove);
                ImGui.PopID();
                continue;
            }
            var paused = status == PairState.Paused;
            ImGui.TableNextColumn();
            Look.PairStatus(paused, status == PairState.Online);
            var muted = audio.PairIndicators(ident, null, ref changed, name);
            ImGui.TableNextColumn();
            var configured = paused || custom || pairSounds.Override(ident).HasValue;
            changed |= menu.Draw(ident, null, out var forget, name, configured);
            if(forget) reset = ident;
            changed |= audio.PairSpeaker(ident, muted, name);
            ImGui.SameLine();
            if(Look.PairPauseButton(paused)) {
                serverLink.SetAutoPaused(pairList.AutoPrefMake(ident, name), !paused);
                changed = true;
            }
            if(ImGui.IsItemHovered()) PluginTip.Action(paused ? "Resume sync" : "Pause sync");
            ImGui.PopID();
        }
        ImGui.EndTable();
        if(remove != null) { serverLink.RemoveDirectPair(remove); changed = true; }
        if(reset != null) { serverLink.ResetAutoPair(reset); changed = true; }
        if(changed) pairSounds.Refresh();
        return changed;
    }

    private static void TargetPair(nint address) {
        foreach(var obj in Objects) if(obj.Address == address) { Targets.Target = obj; break; }
    }

    private bool DirectOnline(SyncPair pair) =>
        !pair.Paused && pairRoster.Peers.TryGetValue(pair.Uid, out var peer) && peer.Online;

    // Reuse the identity index, never scan the object table for each row.
    private string DirectName(SyncPair pair) =>
        pairRoster.Peers.TryGetValue(pair.Uid, out var peer) && byIdent.TryGetValue(peer.Ident, out var address) ? Presence.NameAt(address, peer.Ident) ?? string.Empty : string.Empty;

    private string pairNoteDraft = string.Empty;

    private bool DirectPairName(SyncPair pair, float labelX) {
        var name = DirectName(pair);
        var display = name.Length > 0 ? name : pair.Note;
        Look.PairName(display, labelX);
        if(ImGui.IsItemHovered()) {
            if(ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) {
                pairNoteDraft = pair.Note;
                ImGui.OpenPopup("##editnote");
            } else {
                var detail = name.Length > 0 && pair.Note.Length > 0 && name != pair.Note ? pair.Note : null;
                PluginTip.Show(display.Length > 0 ? display : null, detail, ("Edit note", "Double LMB"));
            }
        }
        if(!PluginTip.BeginPopup("##editnote")) return false;
        ImGui.TextDisabled($"Note for {FormatUid(pair.Uid)}");
        if(ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(16 * ImGui.GetFontSize());
        var enter = ImGui.InputTextWithHint("##note", "Name or note", ref pairNoteDraft, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        var save = ImGui.Button("Save") || enter;
        ImGui.SameLine();
        if(ImGui.Button("Cancel") || save) ImGui.CloseCurrentPopup();
        PluginTip.EndPopup();
        return save && PairList.SetPairNote(pair, pairNoteDraft);
    }

    private bool DirectPairControls(SyncPair pair, ref SyncPair? remove) {
        var changed = false;
        ImGui.TableNextColumn();
        Look.PairStatus(pair.Paused, DirectOnline(pair));
        var muted = audio.PairIndicators(pair.Uid, pair, ref changed);
        ImGui.TableNextColumn();
        changed |= menu.Draw(pair.Uid, pair, out var unpair);
        if(unpair) remove = pair;
        changed |= audio.PairSpeaker(pair.Uid, muted);
        ImGui.SameLine();
        if(Look.PairPauseButton(pair.Paused)) {
            serverLink.SetDirectPaused(pair, !pair.Paused);
            changed = true;
        }
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Pausing stops sync in both directions and keeps the pair.", (pair.Paused ? "Resume" : "Pause", "LMB"));
        return changed;
    }

    private bool DirectPairsTable(List<SyncPair> pairs) {
        var width = ImGui.GetContentRegionAvail().X;
        var changed = false;
        var labelX = ImGui.GetCursorScreenPos().X + Look.PairLabelInset;
        if(!Look.BeginPairsTable("##pairs", true)) return false;
        SyncPair? remove = null;
        foreach(var pair in pairs) {
            ImGui.PushID(pair.Uid);
            Look.BeginPairRow(width);
            changed |= DirectPairName(pair, labelX);
            ImGui.TableNextColumn();
            Look.PairCode(pair.Uid);
            changed |= DirectPairControls(pair, ref remove);
            ImGui.PopID();
        }
        ImGui.EndTable();
        if(remove != null) serverLink.RemoveDirectPair(remove);
        return changed || remove != null;
    }

    private bool PairHeader(string label, FontAwesomeIcon icon, int online, int total, ref bool open, bool? direct, ref bool changed) {
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetFrameHeight() + 4 * UiScale;
        var button = Look.PairButtonWidth();
        var size = new Vector2(width, height);
        var draw = ImGui.GetWindowDrawList();
        var over = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(at, at + size);
        var bg = over ? new Vector4(0.23f, 0.24f, 0.26f, 0.95f) : new Vector4(0.075f, 0.08f, 0.09f, 0.77f);
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), 5 * UiScale);
        var center = at + new Vector2(height / 2);
        Look.IconText(draw, center, icon, Look.Sky, 0.9f);
        var text = at + new Vector2(Look.PairLabelInset, (height - ImGui.GetTextLineHeight()) / 2);
        draw.AddText(text, ImGui.GetColorU32(ImGuiCol.Text), label);
        text.X += ImGui.CalcTextSize(label).X + 10 * UiScale;
        Look.BigText(draw, text + new Vector2(0, ImGui.GetTextLineHeight() * 0.06f),
            $"{online}/{total}", new Vector4(0.72f, 0.73f, 0.76f, 1f), 0.88f);

        ImGui.PushID(label);
        var body = width - (direct.HasValue ? 2 : 1) * button;
        if(ImGui.InvisibleButton("##group", new Vector2(body, height))) open = !open;
        if(direct is bool isDirect) {
            var muted = isDirect ? pairSounds.DirectMuted : audio.VisibleMuted(visiblePairs);
            ImGui.SetCursorScreenPos(at + new Vector2(body, (height - ImGui.GetFrameHeight()) / 2));
            ImGui.BeginDisabled(!isDirect && total == 0);
            if(PairAudioUi.Speaker(isDirect ? "directSound" : "visibleSound", muted)) {
                if(isDirect) {
                    pairSounds.DirectMuted = !muted;
                    pairSounds.Refresh();
                } else audio.SetVisibleMuted(visiblePairs, !muted);
                changed = true;
            }
            ImGui.EndDisabled();
            if(ImGui.IsItemHovered())
                PluginTip.Show(isDirect ? "Direct pairs" : "Visible pairs", isDirect ? "Personal sound settings take priority." :
                    "Changes individual sound settings for the players in this list only. Search filters apply.",
                    (muted ? "Unmute group" : "Mute group", "LMB"));
        }
        ImGui.SetCursorScreenPos(at + new Vector2(width - button, 0));
        if(ImGui.InvisibleButton("##fold", new Vector2(button, height))) open = !open;
        Look.IconText(draw, at + new Vector2(width - button / 2, height / 2),
            open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, over ? Look.White : Look.Muted, 0.75f);
        ImGui.PopID();
        return open;
    }
}
