using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private const double ReenableDelay = 5;
    private double syncReadyAt, autoPairReadyAt;
    private double syncCopiedUntil;

    private bool DrawSyncToolbar() {
        var changed = false;
        var style = ImGui.GetStyle();
        var available = ImGui.GetContentRegionAvail().X;
        var gap = style.ItemSpacing.X;
        var minimum = MathF.Max(ImGui.CalcTextSize("Permissions").X, ImGui.CalcTextSize("Pair Sounds").X) + style.FramePadding.X * 2;
        var columns = available >= 4 * minimum + 3 * gap ? 4 : 2;
        var width = MathF.Floor((available - (columns - 1) * gap) / columns);
        var height = ImGui.GetFrameHeight() + ImGui.GetTextLineHeight() + style.ItemInnerSpacing.Y;
        var size = new Vector2(width, height);

        var now = ImGui.GetTime();
        var syncWait = config.SyncEnabled ? 0 : (int)Math.Ceiling(Math.Max(0, syncReadyAt - now));
        ImGui.BeginDisabled(syncWait > 0);
        if(SyncTile("Sync", FontAwesomeIcon.PowerOff, size, config.SyncEnabled, wait: syncWait) && syncWait == 0) {
            config.SyncEnabled = !config.SyncEnabled;
            if(!config.SyncEnabled) {
                syncReadyAt = now + ReenableDelay;
                StopSync();
            }
            changed = true;
        }
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            if(syncWait > 0) PluginTip.Text($"Reconnect in {syncWait}s.");
            else PluginTip.Show("Sync", "Disconnecting keeps your pairs.", (config.SyncEnabled ? "Disconnect" : "Connect", "LMB"));
        }

        ImGui.SameLine();
        var autoWait = config.AutoPair ? 0 : (int)Math.Ceiling(Math.Max(0, autoPairReadyAt - now));
        var canToggleAuto = config.SyncEnabled && autoWait == 0;
        ImGui.BeginDisabled(!canToggleAuto);
        if(SyncTile("Auto-Pair", FontAwesomeIcon.Users, size, config.AutoPair, canToggleAuto, autoWait) && canToggleAuto) {
            config.AutoPair = !config.AutoPair;
            if(!config.AutoPair) autoPairReadyAt = now + ReenableDelay;
            SayAutoOff();
            changed = true;
        }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            if(!config.SyncEnabled) PluginTip.Text("Enable Sync to use Auto-Pair.");
            else if(autoWait > 0) PluginTip.Text($"Enable Auto-Pair in {autoWait}s.");
            else {
                var detected = autoFound.Count > 0 ? string.Join(", ", autoFound.Distinct()) : "None detected";
                PluginTip.Show("Auto-Pair", "Both players must enable Auto-Pair and share a supported sync plugin. Direct pairs are unchanged." +
                    (config.AutoPair ? $"\nDetected plugins: {detected}" : ""), (config.AutoPair ? "Disable" : "Enable", "LMB"));
            }
        }
        ImGui.EndDisabled();

        if(columns == 4) ImGui.SameLine();
        var audio = pairSounds.AudioPrefs;
        var audioAvailable = mainConfig.SyncOwner != 0 && mainConfig.SyncOwner == LocalCharacterId();
        ImGui.BeginDisabled(!audioAvailable);
        if(SyncTile("Pair Sounds", FontAwesomeIcon.VolumeUp, size, !audio.AllMuted, audioAvailable)) {
            audio.AllMuted = !audio.AllMuted;
            pairSounds.RefreshPairAudio();
            changed = true;
        }
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("##syncSoundOptions");
        if(ImGui.IsItemHovered())
            PluginTip.Show("Pair Sounds", "Mutes all pairs for this character until you turn sound back on. Personal and group settings are kept.",
                (audio.AllMuted ? "Restore pair sounds" : "Mute all pairs", "LMB"), ("Plugin sound settings", "RMB"));
        ImGui.EndDisabled();
        if(PluginTip.BeginPopup("##syncSoundOptions")) {
            ImGui.TextDisabled("Plugin sound settings");
            changed |= OptionsWindow.Sound(config);
            PluginTip.EndPopup();
        }

        ImGui.SameLine();
        if(SyncTile("Permissions", FontAwesomeIcon.UserShield, size, null)) ImGui.OpenPopup("##syncPermissions");
        if(ImGui.IsItemHovered()) PluginTip.Action("Open default permissions and requests");
        if(PluginTip.BeginPopup("##syncPermissions")) {
            ImGui.BeginDisabled(!config.Enabled);
            changed |= optionsWindow.Consent(config);
            ImGui.EndDisabled();
            PluginTip.EndPopup();
        }
        ImGui.Spacing();
        return changed;
    }

    internal static bool SyncTile(string label, FontAwesomeIcon icon, Vector2 size, bool? enabled, bool available = true, int wait = 0) {
        var style = ImGui.GetStyle();
        var at = ImGui.GetCursorScreenPos();
        var lit = available && enabled == true;
        var background = lit ? new Vector4(0.13f, 0.32f, 0.49f, 0.94f) : new Vector4(0.12f, 0.12f, 0.12f, 0.92f);
        var rounding = 4 * UiScale;
        ImGui.PushStyleColor(ImGuiCol.Button, background);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, lit ? new Vector4(0.17f, 0.41f, 0.62f, 1f) : SettingsWindow.ChromeHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, lit ? new Vector4(0.1f, 0.26f, 0.41f, 1f) : SettingsWindow.ChromeActive);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, rounding);
        var clicked = ImGui.Button("##sync" + label, size);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(3);

        var draw = ImGui.GetWindowDrawList();
        if(lit)
            draw.AddRect(at, at + size, ImGui.GetColorU32(SettingsWindow.Sky), rounding, ImDrawFlags.None, 1.2f * UiScale);
        var color = style.Colors[(int)(enabled == false ? ImGuiCol.TextDisabled : ImGuiCol.Text)];
        var center = at + new Vector2(size.X / 2, ImGui.GetFrameHeight() / 2);
        if(wait > 0) {
            var countdown = $"{wait}s";
            draw.AddText(center - ImGui.CalcTextSize(countdown) / 2, ImGui.GetColorU32(ImGuiCol.Text), countdown);
        } else SettingsWindow.IconText(draw, center, icon, color, 1f);
        if(enabled == false && wait == 0) {
            var slash = new Vector2(0.48f, 0.42f) * ImGui.GetTextLineHeight();
            draw.AddLine(center - slash, center + slash, ImGui.GetColorU32(ImGuiCol.WindowBg), 4 * UiScale);
            draw.AddLine(center - slash, center + slash, ImGui.GetColorU32(color), 1.6f * UiScale);
        }
        var textSize = ImGui.CalcTextSize(label);
        draw.AddText(at + new Vector2((size.X - textSize.X) / 2, size.Y - textSize.Y - style.FramePadding.Y),
            ImGui.GetColorU32(color), label);
        return clicked;
    }

    private bool DrawPairEntry(out string uid) {
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var height = ImGui.GetFrameHeight();
        var available = ImGui.GetContentRegionAvail().X;
        var codeWidth = ImGui.CalcTextSize("XXXXX-XXXXX").X + height * 2;
        var addWidth = ImGui.CalcTextSize("Add").X + height + 2 * ImGui.GetStyle().FramePadding.X;
        var inline = available >= codeWidth * 2 + addWidth + 2 * gap;
        var ready = syncUid.Length > 0;
        var code = ready ? FormatUid(syncUid) : "Your code";
        ImGui.BeginDisabled(!ready);
        if(SyncAction("##synccode", code, ImGui.GetTime() < syncCopiedUntil ? FontAwesomeIcon.Check : FontAwesomeIcon.Copy,
            inline ? codeWidth : available)) {
            ImGui.SetClipboardText(code);
            syncCopiedUntil = ImGui.GetTime() + 2;
        }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            if(!ready) PluginTip.Text("Your code will appear after connecting.");
            else if(ImGui.GetTime() < syncCopiedUntil) PluginTip.Text("Copied!");
            else PluginTip.Action("Copy your sync code");
        }
        ImGui.EndDisabled();

        if(inline) ImGui.SameLine();
        ImGui.SetNextItemWidth(MathF.Max(height, ImGui.GetContentRegionAvail().X - gap - addWidth));
        CardFieldBegin();
        var enter = ImGui.InputTextWithHint("##addpair", "Other player's sync code", ref addPairText, 16, ImGuiInputTextFlags.EnterReturnsTrue);
        CardFieldEnd();
        if(ImGui.IsItemEdited()) addPairProblem = string.Empty;
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Both players need to add each other.", ("Add pair", "Enter"));
        uid = addPairText.Length >= 10 ? CleanUid(addPairText) : string.Empty;
        ImGui.SameLine();
        ImGui.BeginDisabled(uid.Length == 0);
        var add = SyncAction("##addsyncpair", "Add", FontAwesomeIcon.UserPlus, addWidth);
        if(ImGui.IsItemHovered()) PluginTip.Action("Add pair");
        ImGui.EndDisabled();
        return enter || add;
    }

    internal static bool SyncAction(string id, string label, FontAwesomeIcon icon, float width) {
        var height = ImGui.GetFrameHeight();
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Button(id, new Vector2(width, height));
        var draw = ImGui.GetWindowDrawList();
        var color = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var textSize = ImGui.CalcTextSize(label);
        at.X += (width - textSize.X - height) / 2;
        SettingsWindow.IconText(draw, at + new Vector2(height / 2), icon, color, 0.85f);
        draw.AddText(at + new Vector2(height, (height - textSize.Y) / 2), ImGui.GetColorU32(color), label);
        return clicked;
    }

    private bool DrawPairSearch() {
        var clear = pairSearch.Length > 0;
        var height = ImGui.GetFrameHeight();
        var at = ImGui.GetCursorScreenPos();
        var style = ImGui.GetStyle();
        ImGui.SetNextItemWidth(clear ? -height - style.ItemSpacing.X : -1);
        CardFieldBegin();
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 5 * UiScale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(height, style.FramePadding.Y));
        var changed = ImGui.InputTextWithHint("##pairsearch", "Search pairs by name, note or code", ref pairSearch, 60);
        ImGui.PopStyleVar(2);
        CardFieldEnd();
        if(ImGui.IsItemActive())
            ImGui.GetWindowDrawList().AddRect(at, ImGui.GetItemRectMax(), ImGui.GetColorU32(SettingsWindow.Sky), 5 * UiScale, ImDrawFlags.None, UiScale);
        SettingsWindow.IconText(ImGui.GetWindowDrawList(), at + new Vector2(height / 2), FontAwesomeIcon.Search,
            style.Colors[(int)ImGuiCol.TextDisabled], 0.8f);
        if(clear) {
            ImGui.SameLine();
            if(PairButton("clearSearch", FontAwesomeIcon.Times, null, height)) {
                pairSearch = string.Empty;
                changed = true;
            }
            if(ImGui.IsItemHovered()) PluginTip.Action("Clear search");
        }
        return changed;
    }
}
