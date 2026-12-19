using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin.Services;

namespace GrabbySlappy;

public sealed partial class Plugin {
    [PluginService] public static IContextMenu ContextMenu { get; private set; } = null!;
    private readonly PairPermissionsWindow pairPermissions;

    // Keep only stable keys across menu clicks. A different target or a recycled
    // object address must never redirect an edit to another character.
    private sealed record PairTarget(ulong Owner, string Name, string Ident, string Uid, bool Direct);

    private bool ResolvePair(PairTarget target, out SyncPair? direct, out AutoPairPref? auto) {
        direct = null;
        auto = null;
        if(!config.Enabled || !config.SyncEnabled || config.SyncOwner != target.Owner ||
           LocalCharacterId() != target.Owner || !config.CodePins.TryGetValue(target.Ident, out var pin) ||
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
        if(ident == MyIdent() || !config.CodePins.TryGetValue(ident, out var pin) ||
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

    private record struct PairChoices {
        public bool Paused, Hands, Leash, Carry, Kiss, Undress, Dps, Touch;
    }

    private PairChoices ReadChoices(SyncPair? pair, AutoPairPref? pref) => new() {
        Paused = pair?.Paused ?? pref?.Paused ?? false,
        Hands = pair?.HandsOk ?? pref?.HandsOk ?? config.DefHandsOk,
        Leash = pair?.LeashOk ?? pref?.LeashOk ?? config.DefLeashOk,
        Carry = pair?.CarryOk ?? pref?.CarryOk ?? config.DefCarryOk,
        Kiss = pair?.KissOk ?? pref?.KissOk ?? config.DefKissOk,
        Undress = pair?.UndressOk ?? pref?.UndressOk ?? config.DefUndressOk,
        Dps = pair?.DpsOk ?? pref?.DpsOk ?? config.DefDpsOk,
        Touch = pair?.TouchOk ?? pref?.TouchOk ?? config.DefTouchOk,
    };

    private void ApplyChoices(PairTarget target, SyncPair? pair, PairChoices value) {
        if(pair != null) {
            if(pair.HandsOk && !value.Hands) handsUnticked[pair.Uid] = DateTime.UtcNow;
            pair.HandsOk = value.Hands;
            pair.LeashOk = value.Leash;
            pair.CarryOk = value.Carry;
            pair.KissOk = value.Kiss;
            pair.UndressOk = value.Undress;
            pair.DpsOk = value.Dps;
            pair.TouchOk = value.Touch;
            SetDirectPaused(pair, value.Paused);
        } else {
            var pref = AutoPrefMake(target.Ident, target.Name);
            pref.HandsOk = value.Hands;
            pref.LeashOk = value.Leash;
            pref.CarryOk = value.Carry;
            pref.KissOk = value.Kiss;
            pref.UndressOk = value.Undress;
            pref.DpsOk = value.Dps;
            pref.TouchOk = value.Touch;
            SetAutoPaused(pref, value.Paused);
        }
        Save();
    }

    private sealed class PairPermissionsWindow : Window {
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
            saved = draft = plugin.ReadChoices(pair, pref);
            title = $"Permissions - {selected.Name} - {FormatUid(selected.Uid)}";
            WindowName = title + "###SlappyPairPermissions";
            IsOpen = true;
            BringToFront();
        }

        private static void Option(string label, ref bool value) {
            ImGui.Checkbox(label, ref value);
            ConsentTip(label);
        }

        public override void Draw() {
            if(target == null || !plugin.ResolvePair(target, out var pair, out var pref)) {
                IsOpen = false;
                return;
            }
            var current = plugin.ReadChoices(pair, pref);
            if(saved == draft) saved = draft = current;
            var conflict = current != saved;
            ImGui.Dummy(new Vector2(ImGui.CalcTextSize(title).X + 2 * ImGui.GetFrameHeight(), 0));
            ImGui.TextColored(SettingsWindow.Teal, target.Direct ? "Direct pair" : "Auto-pair");
            ImGui.SameLine();
            ImGui.TextDisabled("Hover over a permission for details.");
            ImGui.Separator();
            ImGui.Checkbox("Pause Sync", ref draft.Paused);
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("Pause synchronization with this pair without removing them.");
            ImGui.Spacing();
            ImGui.TextUnformatted("Allow without asking");
            Option("Hands", ref draft.Hands);
            Option("Leash", ref draft.Leash);
            Option("Carry", ref draft.Carry);
            Option("Kiss", ref draft.Kiss);
            Option("Undress", ref draft.Undress);
            Option("DPS", ref draft.Dps);
            ImGui.Separator();
            Option("Touch", ref draft.Touch);
            ImGui.Separator();
            if(conflict) ImGui.TextColored(SettingsWindow.Coral, "Settings changed. Revert to load the latest values.");
            ImGui.BeginDisabled(conflict || draft == saved);
            if(ImGui.Button("Save", new Vector2(80 * UiScale, 0))) {
                plugin.ApplyChoices(target, pair, draft);
                saved = draft;
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            const string revert = "Revert", reset = "Reset to Default";
            var groupWidth = ImGui.CalcTextSize(revert).X + ImGui.CalcTextSize(reset).X
                + 4 * ImGui.GetStyle().FramePadding.X + ImGui.GetStyle().ItemSpacing.X;
            var space = ImGui.GetContentRegionAvail().X - groupWidth;
            if(space > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + space);
            if(ImGui.Button(revert)) saved = draft = current;
            ImGui.SameLine();
            if(ImGui.Button(reset)) {
                var paused = draft.Paused;
                draft = plugin.ReadChoices(null, null);
                draft.Paused = paused;
            }
        }
    }
}
