using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

/// <summary>Adds right-click player context menu entries and opens a window to edit one pair's permissions and mute state.</summary>
internal sealed class PairPermissionsWindow(Settings config, PairRoster pairRoster, PairList pairList, PairSounds pairSounds,
    Consents consents, PairSettingsMenu menu, Func<ServerLink> link, Action Save)
    : Window("Permissions###SlappyPairPermissions", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings) {
    // Keep only stable keys across menu clicks. A different target or a recycled
    // object address must never redirect an edit to another character.
    internal sealed record PairTarget(ulong Owner, string Name, string Ident, string Uid, bool Direct) {
        public string AudioKey => Direct ? Uid : Ident;
    }

    private bool ResolvePair(PairTarget target, out SyncPair? direct, out AutoPairPref? auto) {
        direct = null;
        auto = null;
        if(!config.Enabled || !config.SyncEnabled || config.SyncOwner != target.Owner ||
           LocalCharacterId() != target.Owner || !config.CodePins.TryGetValue(target.Ident, out var pin) ||
           pin.Uid != target.Uid || (DateTime.UtcNow - pin.Seen).TotalDays >= KnownCodes.PinDays) return false;

        pairRoster.Peers.TryGetValue(target.Uid, out var peer);
        if(peer != null && peer.Ident.Length > 0 && peer.Ident != target.Ident) return false;
        direct = config.SyncPairs.FirstOrDefault(p => p.Uid == target.Uid);
        if(direct != null) return target.Direct;
        if(target.Direct || !config.AutoPair) return false;
        auto = pairList.AutoPrefFor(target.Ident);
        // Pausing an auto pair removes its presence, but retains the preference.
        return auto?.Paused == true || (peer?.Ident == target.Ident && pairRoster.AutoOnly(target.Uid));
    }

    internal void OnPairMenuOpened(IMenuOpenedArgs args) {
        if(args.Target is not MenuTargetDefault player || player.TargetName is not { Length: > 0 } name ||
           player.TargetHomeWorld.RowId == 0 || config.SyncOwner == 0) return;
        var ident = CharacterIdent(name, player.TargetHomeWorld.RowId);
        if(ident == Presence.MyIdent() || !config.CodePins.TryGetValue(ident, out var pin) ||
           !ValidSyncUid(pin.Uid) || pin.Uid == pairRoster.Uid) return;
        var target = new PairTarget(config.SyncOwner, name, ident, pin.Uid, config.SyncPairs.Any(p => p.Uid == pin.Uid));
        if(!ResolvePair(target, out var direct, out var auto)) return;
        var paused = direct?.Paused ?? auto?.Paused ?? false;
        args.AddMenuItem(new() {
            Name = paused ? "Slappy - Resume" : "Slappy - Pause",
            PrefixChar = 'S',
            OnClicked = _ => {
                if(!ResolvePair(target, out var pair, out var pref) ||
                   (pair?.Paused ?? pref?.Paused ?? false) != paused) return;
                if(pair != null) link().SetDirectPaused(pair, !paused);
                else link().SetAutoPaused(pairList.AutoPrefMake(ident, name), !paused);
                Save();
            }
        });
        args.AddMenuItem(new() {
            Name = "Slappy - Change Permissions",
            PrefixChar = 'S',
            OnClicked = _ => OpenFor(target)
        });
    }

    private PairChoices ReadTargetChoices(PairTarget target, SyncPair? pair, AutoPairPref? pref) {
        // (saving any edit writes the whole draft, including the ticks you didn't touch)
        var choices = consents.ReadChoices(pair, pref == null ? null : pairList.AutoPrefAs(pref, target.Uid));
        choices.Muted = pairSounds.Override(target.AudioKey);
        return choices;
    }

    private void ApplyChoices(PairTarget target, SyncPair? pair, PairChoices value) {
        if(pair != null || consents.ReadChoices(null, pairList.AutoPrefShown(target.Ident)) != (value with { Muted = null })) {
            var pref = consents.SetPermissions(pair, target.Ident, target.Name, value);
            if(pair != null) link().SetDirectPaused(pair, value.Paused);
            else if(pref != null) link().SetAutoPaused(pref, value.Paused);
        }
        pairSounds.SetOverride(target.AudioKey, value.Muted, target.Direct ? null : target.Name);
        pairSounds.Refresh();
        Save();
    }

    private PairTarget? target;
    private PairChoices saved, draft;
    private string title = string.Empty;

    private void OpenFor(PairTarget selected) {
        if(!ResolvePair(selected, out var pair, out var pref)) return;
        target = selected;
        saved = draft = ReadTargetChoices(selected, pair, pref);
        title = $"Permissions - {selected.Name} - {FormatUid(selected.Uid)}";
        WindowName = title + "###SlappyPairPermissions";
        IsOpen = true;
        BringToFront();
    }

    // Reserve space inside the checkbox so the icon, label and box share one hit area.
    private static void Option(string label, ref bool value) {
        Look.PermissionCheck(label, Look.PermissionIcon(label), ref value);
        ConsentTip(label);
    }

    private static float ActionWidth(string label) =>
        ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(label).X + 2 * ImGui.GetStyle().FramePadding.X;

    private static bool ActionButton(string id, string label, FontAwesomeIcon icon, float width) {
        var at = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var clicked = ImGui.Button(id, new Vector2(width, height));
        var draw = ImGui.GetWindowDrawList();
        var style = ImGui.GetStyle();
        var color = style.Colors[(int)ImGuiCol.Text];
        at.X += style.FramePadding.X;
        Look.IconText(draw, at + new Vector2(height / 2), icon, color, 0.8f);
        draw.AddText(at + new Vector2(height + style.ItemInnerSpacing.X, style.FramePadding.Y),
            ImGui.GetColorU32(color), label);
        return clicked;
    }

    public override void Draw() {
        if(target == null || !ResolvePair(target, out var pair, out var pref)) {
            IsOpen = false;
            return;
        }
        var current = ReadTargetChoices(target, pair, pref);
        if(saved == draft) saved = draft = current;
        var conflict = current != saved;
        var saveWidth = ActionWidth("Save");
        var revertWidth = ActionWidth("Revert");
        var resetWidth = ActionWidth("Reset to Default");
        var groupWidth = revertWidth + resetWidth + ImGui.GetStyle().ItemSpacing.X;
        var footerWidth = saveWidth + 2 * ImGui.GetStyle().ItemSpacing.X + groupWidth;
        ImGui.Dummy(new Vector2(MathF.Max(footerWidth, ImGui.CalcTextSize(title).X + 2 * ImGui.GetFrameHeight()), 0));
        ImGui.TextColored(Look.Teal, target.Direct ? "Direct pair" : "Auto-pair");
        ImGui.SameLine();
        ImGui.TextDisabled("Hover over a permission for details.");
        ImGui.Separator();
        Look.PermissionCheck("Pause Sync", FontAwesomeIcon.Pause, ref draft.Paused);
        if(ImGui.IsItemHovered()) PluginTip.Text("Pause synchronization with this pair without removing them.");
        var configured = (draft with { Muted = null, Paused = false }) != consents.ReadChoices(null, null);
        var muted = draft.Muted ?? pairSounds.Inherited(target.Direct, configured);
        if(Look.PermissionCheck("Mute Sounds", FontAwesomeIcon.VolumeMute, ref muted)) draft.Muted = muted;
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) draft.Muted = null;
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Only affects what you hear.", (muted ? "Unmute" : "Mute", "LMB"), ("Restore default", "RMB"));
        ImGui.Spacing();
        ImGui.TextUnformatted("Allow without asking");
        Option("Hands", ref draft.Hands);
        Option("Leash", ref draft.Leash);
        Option("Carry", ref draft.Carry);
        Look.PermissionCheck("Always allow 18+ carry and leashes", FontAwesomeIcon.Link, ref draft.Lewd);
        ConsentTip("18+");
        Option("Kiss", ref draft.Kiss);
        Option("Undress", ref draft.Undress);
        Option("DPS", ref draft.Dps);
        ImGui.Separator();
        Option("Touch", ref draft.Touch);
        Option("Thrown items", ref draft.Throws);
        Option("18+ fluids", ref draft.Fluids);
        ImGui.Separator();
        menu.PairEmoteOverride(ref draft.PairEmotes, footerWidth);
        menu.AnimSyncOverride(target.Uid, ref draft.AnimSync, footerWidth);
        ImGui.Separator();
        if(conflict) ImGui.TextColored(Look.Coral, "Settings changed. Revert to load the latest values.");
        ImGui.BeginDisabled(conflict || draft == saved);
        if(ActionButton("##Save", "Save", FontAwesomeIcon.Save, saveWidth)) {
            ApplyChoices(target, pair, draft);
            saved = draft;
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        var space = ImGui.GetContentRegionAvail().X - groupWidth;
        if(space > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + space);
        if(ActionButton("##Revert", "Revert", FontAwesomeIcon.Reply, revertWidth)) saved = draft = current;
        ImGui.SameLine();
        if(ActionButton("##Reset to Default", "Reset to Default", FontAwesomeIcon.Undo, resetWidth)) {
            var paused = draft.Paused;
            draft = consents.ReadChoices(null, null);
            draft.Paused = paused;
        }
    }
}
