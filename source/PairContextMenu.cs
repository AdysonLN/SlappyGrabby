using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin.Services;

namespace GrabbySlappy;

public sealed partial class Plugin {
    [PluginService] public static IContextMenu ContextMenu { get; private set; } = null!;
    private readonly PairPermissionsWindow pairPermissions;

    // Keep only stable keys across menu clicks. A different target or a recycled
    // object address must never redirect an edit to another character.
    internal sealed record PairTarget(ulong Owner, string Name, string Ident, string Uid, bool Direct) {
        public string AudioKey => Direct ? Uid : Ident;
    }

    private bool ResolvePair(PairTarget target, out SyncPair? direct, out AutoPairPref? auto) {
        direct = null;
        auto = null;
        if(!config.Enabled || !config.SyncEnabled || config.SyncOwner != target.Owner ||
           LocalCharacterId() != target.Owner || !mainConfig.CodePins.TryGetValue(target.Ident, out var pin) ||
           pin.Uid != target.Uid || (DateTime.UtcNow - pin.Seen).TotalDays >= PinDays) return false;

        syncPeers.TryGetValue(target.Uid, out var peer);
        if(peer != null && peer.Ident.Length > 0 && peer.Ident != target.Ident) return false;
        direct = config.SyncPairs.FirstOrDefault(p => p.Uid == target.Uid);
        if(direct != null) return target.Direct;
        if(target.Direct || !config.AutoPair) return false;
        auto = AutoPrefFor(target.Ident);
        // Pausing an auto pair removes its presence, but retains the preference.
        return auto?.Paused == true || (peer?.Ident == target.Ident && AutoOnly(target.Uid));
    }

    private void OnPairMenuOpened(IMenuOpenedArgs args) {
        if(args.Target is not MenuTargetDefault player || player.TargetName is not { Length: > 0 } name ||
           player.TargetHomeWorld.RowId == 0 || config.SyncOwner == 0) return;
        var ident = CharacterIdent(name, player.TargetHomeWorld.RowId);
        if(ident == MyIdent() || !mainConfig.CodePins.TryGetValue(ident, out var pin) ||
           !ValidSyncUid(pin.Uid) || pin.Uid == syncUid) return;
        var target = new PairTarget(config.SyncOwner, name, ident, pin.Uid, config.SyncPairs.Any(p => p.Uid == pin.Uid));
        if(!ResolvePair(target, out var direct, out var auto)) return;
        var paused = direct?.Paused ?? auto?.Paused ?? false;
        args.AddMenuItem(new() {
            Name = paused ? "Slappy - Resume" : "Slappy - Pause",
            PrefixChar = 'S',
            OnClicked = _ => {
                if(!ResolvePair(target, out var pair, out var pref) ||
                   (pair?.Paused ?? pref?.Paused ?? false) != paused) return;
                if(pair != null) SetDirectPaused(pair, !paused);
                else SetAutoPaused(AutoPrefMake(ident, name), !paused);
                Save();
            }
        });
        args.AddMenuItem(new() {
            Name = "Slappy - Change Permissions",
            PrefixChar = 'S',
            OnClicked = _ => pairPermissions.OpenFor(target)
        });
    }

    internal record struct PairChoices {
        public Settings.EmotePolicy? PairEmotes, AnimSync;
        public bool? Muted;
        public bool Paused, Hands, Leash, Carry, Lewd, Kiss, Undress, Dps, Touch;
    }

    private PairChoices ReadChoices(SyncPair? pair, AutoPairPref? pref) => new() {
        PairEmotes = pair != null ? pair.PairEmotes : pref?.PairEmotes,
        AnimSync = pair != null ? pair.AnimSync : pref?.AnimSync,
        Paused = pair?.Paused ?? pref?.Paused ?? false,
        Hands = pair?.HandsOk ?? pref?.HandsOk ?? config.DefHandsOk,
        Leash = pair?.LeashOk ?? pref?.LeashOk ?? config.DefLeashOk,
        Carry = pair?.CarryOk ?? pref?.CarryOk ?? config.DefCarryOk,
        Lewd = pair?.LewdOk ?? pref?.LewdOk ?? false,
        Kiss = pair?.KissOk ?? pref?.KissOk ?? config.DefKissOk,
        Undress = pair?.UndressOk ?? pref?.UndressOk ?? config.DefUndressOk,
        Dps = pair?.DpsOk ?? pref?.DpsOk ?? config.DefDpsOk,
        Touch = pair?.TouchOk ?? pref?.TouchOk ?? config.DefTouchOk,
    };

    private PairChoices ReadTargetChoices(PairTarget target, SyncPair? pair, AutoPairPref? pref) {
        // (saving any edit writes the whole draft, including the ticks you didn't touch)
        var choices = ReadChoices(pair, pref == null ? null : AutoPrefAs(pref, target.Uid));
        if(pairSounds.Prefs.Overrides.TryGetValue(target.AudioKey, out var muted)) choices.Muted = muted;
        return choices;
    }

    private void SetPermissions(SyncPair pair, PairChoices value) {
        if(pair.HandsOk && !value.Hands) consents.HandsUnticked(pair.Uid);
        if(pair.LewdOk && !value.Lewd) consents.LewdUnticked(pair.Uid);
        pair.HandsOk = value.Hands;
        pair.LeashOk = value.Leash;
        pair.CarryOk = value.Carry;
        pair.KissOk = value.Kiss;
        pair.PairEmotes = value.PairEmotes;
        pair.AnimSync = value.AnimSync;
        pair.UndressOk = value.Undress;
        pair.DpsOk = value.Dps;
        pair.TouchOk = value.Touch;
        pair.LewdOk = value.Lewd;
    }

    private void SetPermissions(AutoPairPref pref, PairChoices value) {
        if(pref.LewdOk && !value.Lewd) consents.LewdUnticked(pref.Uid);
        // (what you've changed here is theirs from now on, whatever the Consent tab says later)
        pref.Own = Math.Max(pref.Own, 0) | (pref.HandsOk != value.Hands ? OwnHands : 0) | (pref.LeashOk != value.Leash ? OwnLeash : 0) | (pref.CarryOk != value.Carry ? OwnCarry : 0) |
            (pref.KissOk != value.Kiss ? OwnKiss : 0) | (pref.UndressOk != value.Undress ? OwnUndress : 0) | (pref.DpsOk != value.Dps ? OwnDps : 0) | (pref.TouchOk != value.Touch ? OwnTouch : 0);
        pref.HandsOk = value.Hands;
        pref.LeashOk = value.Leash;
        pref.CarryOk = value.Carry;
        pref.KissOk = value.Kiss;
        pref.PairEmotes = value.PairEmotes;
        pref.AnimSync = value.AnimSync;
        pref.UndressOk = value.Undress;
        pref.DpsOk = value.Dps;
        pref.TouchOk = value.Touch;
        pref.LewdOk = value.Lewd;
    }

    private void ApplyChoices(PairTarget target, SyncPair? pair, PairChoices value) {
        if(pair != null) {
            SetPermissions(pair, value);
            SetDirectPaused(pair, value.Paused);
        } else if(ReadChoices(null, AutoPrefShown(target.Ident)) != (value with { Muted = null })) {
            var pref = AutoPrefMake(target.Ident, target.Name);
            SetPermissions(pref, value);
            SetAutoPaused(pref, value.Paused);
        }
        pairSounds.Prefs.Set(target.AudioKey, value.Muted, target.Direct ? null : target.Name);
        pairSounds.Refresh();
        Save();
    }

    internal static bool PermissionCheck(string label, FontAwesomeIcon icon, ref bool value) {
        var at = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var gap = ImGui.GetStyle().ItemInnerSpacing;
        ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, new Vector2(height + 2 * gap.X, gap.Y));
        var changed = UiToggle(label, ref value);
        ImGui.PopStyleVar();
        var center = at + new Vector2(ToggleWidth + height / 2 + gap.X, height / 2);
        Look.IconText(ImGui.GetWindowDrawList(), center, icon, ImGui.GetStyle().Colors[(int)ImGuiCol.Text], 0.85f);
        return changed;
    }

    internal sealed class PairPermissionsWindow : Window {
        private readonly Plugin plugin;
        private PairTarget? target;
        private PairChoices saved, draft;
        private string title = string.Empty;

        public PairPermissionsWindow(Plugin plugin) : base("Permissions###SlappyPairPermissions",
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings) {
            this.plugin = plugin;
        }

        public void OpenFor(PairTarget selected) {
            if(!plugin.ResolvePair(selected, out var pair, out var pref)) return;
            target = selected;
            saved = draft = plugin.ReadTargetChoices(selected, pair, pref);
            title = $"Permissions - {selected.Name} - {FormatUid(selected.Uid)}";
            WindowName = title + "###SlappyPairPermissions";
            IsOpen = true;
            BringToFront();
        }

        // Reserve space inside the checkbox so the icon, label and box share one hit area.
        private static void Option(string label, ref bool value) {
            PermissionCheck(label, PermissionIcon(label), ref value);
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
            if(target == null || !plugin.ResolvePair(target, out var pair, out var pref)) {
                IsOpen = false;
                return;
            }
            var current = plugin.ReadTargetChoices(target, pair, pref);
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
            PermissionCheck("Pause Sync", FontAwesomeIcon.Pause, ref draft.Paused);
            if(ImGui.IsItemHovered()) PluginTip.Text("Pause synchronization with this pair without removing them.");
            var configured = (draft with { Muted = null, Paused = false }) != plugin.ReadChoices(null, null);
            var muted = draft.Muted ?? plugin.pairSounds.Prefs.Inherited(target.Direct, configured);
            if(PermissionCheck("Mute Sounds", FontAwesomeIcon.VolumeMute, ref muted)) draft.Muted = muted;
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) draft.Muted = null;
            if(ImGui.IsItemHovered()) PluginTip.Show(null, "Only affects what you hear.", (muted ? "Unmute" : "Mute", "LMB"), ("Restore default", "RMB"));
            ImGui.Spacing();
            ImGui.TextUnformatted("Allow without asking");
            Option("Hands", ref draft.Hands);
            Option("Leash", ref draft.Leash);
            Option("Carry", ref draft.Carry);
            PermissionCheck("Always allow 18+ carry and leashes", FontAwesomeIcon.Link, ref draft.Lewd);
            if(ImGui.IsItemHovered()) PluginTip.Text("Allows upside-down carrying and crotch, nipple, plug and ring leashes without a second question.\nThey still need your permission for Carry or Leash. Allowing DPS also covers these 18+ options.");
            Option("Kiss", ref draft.Kiss);
            Option("Undress", ref draft.Undress);
            Option("DPS", ref draft.Dps);
            ImGui.Separator();
            Option("Touch", ref draft.Touch);
            ImGui.Separator();
            plugin.PairEmoteOverride(ref draft.PairEmotes, footerWidth);
            plugin.AnimSyncOverride(target.Uid, ref draft.AnimSync, footerWidth);
            ImGui.Separator();
            if(conflict) ImGui.TextColored(Look.Coral, "Settings changed. Revert to load the latest values.");
            ImGui.BeginDisabled(conflict || draft == saved);
            if(ActionButton("##Save", "Save", FontAwesomeIcon.Save, saveWidth)) {
                plugin.ApplyChoices(target, pair, draft);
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
                draft = plugin.ReadChoices(null, null);
                draft.Paused = paused;
            }
        }
    }
}
