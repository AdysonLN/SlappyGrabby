using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal static bool Speaker(string id, bool muted) =>
        PairButton(id, muted ? FontAwesomeIcon.VolumeMute : FontAwesomeIcon.VolumeUp,
            muted ? new Vector4(1f, 0.35f, 0.35f, 1f) : null);

    internal sealed class PairSections {
        public bool Visible = true, Direct, Configured;
    }

    private readonly PairSections pairSections = new();
    private readonly PairSections searchSections = new();

    private static float PairLabelInset => ImGui.GetFrameHeight() + 7 * UiScale;

    internal static void EmptyPairList(string text) {
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + PairLabelInset);
        ImGui.TextDisabled(text);
    }

    private bool VisibleMuted(PairAudioSettings prefs) {
        foreach(var row in visiblePairs)
            if(!prefs.Muted(row.AudioKey,row.Direct != null,row.CustomPermissions)) return false;
        return visiblePairs.Count > 0;
    }

    // Apply to the displayed snapshot only. Do not change inheritance for absent or future pairs.
    private void SetVisibleMuted(PairAudioSettings prefs, bool muted) {
        foreach(var row in visiblePairs) {
            var direct = row.Direct != null;
            if(prefs.Muted(row.AudioKey,direct,row.CustomPermissions) == muted) continue;
            bool? value = prefs.Inherited(direct,row.CustomPermissions) == muted ? null : muted;
            prefs.Set(row.AudioKey,value,direct ? null : row.Name);
            if(muted) StopPairAudio(row.AudioKey);
        }
    }

    private bool PairHeader(string label, FontAwesomeIcon icon, int online, int total, ref bool open, bool? direct, ref bool changed) {
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetFrameHeight() + 4 * UiScale;
        var button = PairButtonWidth();
        var size = new Vector2(width, height);
        var draw = ImGui.GetWindowDrawList();
        var over = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(at, at + size);
        var bg = over ? new Vector4(0.23f, 0.24f, 0.26f, 0.95f) : new Vector4(0.075f, 0.08f, 0.09f, 0.77f);
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), 5 * UiScale);
        var center = at + new Vector2(height / 2);
        SettingsWindow.IconText(draw, center, icon, SettingsWindow.Sky, 0.9f);
        var text = at + new Vector2(PairLabelInset, (height - ImGui.GetTextLineHeight()) / 2);
        draw.AddText(text, ImGui.GetColorU32(ImGuiCol.Text), label);
        text.X += ImGui.CalcTextSize(label).X + 10 * UiScale;
        SettingsWindow.BigText(draw, text + new Vector2(0, ImGui.GetTextLineHeight() * 0.06f),
            $"{online}/{total}", new Vector4(0.72f, 0.73f, 0.76f, 1f), 0.88f);

        ImGui.PushID(label);
        var body = width - (direct.HasValue ? 2 : 1) * button;
        if(ImGui.InvisibleButton("##group", new Vector2(body, height))) open = !open;
        if(direct is bool isDirect) {
            var prefs = AudioPrefs;
            var muted = isDirect ? prefs.DirectMuted : VisibleMuted(prefs);
            ImGui.SetCursorScreenPos(at + new Vector2(body, (height - ImGui.GetFrameHeight()) / 2));
            ImGui.BeginDisabled(!isDirect && total == 0);
            if(Speaker(isDirect ? "directSound" : "visibleSound", muted)) {
                if(isDirect) {
                    prefs.DirectMuted = !muted;
                    RefreshPairAudio();
                } else SetVisibleMuted(prefs,!muted);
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
        SettingsWindow.IconText(draw, at + new Vector2(width - button / 2, height / 2),
            open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, over ? SettingsWindow.White : SettingsWindow.Muted, 0.75f);
        ImGui.PopID();
        return open;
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
        var color = paused ? SettingsWindow.Amber : online ? SettingsWindow.Good : new Vector4(0.58f, 0.58f, 0.58f, 1f);
        PairGlyph(icon, color);
        if(ImGui.IsItemHovered()) PluginTip.Text(paused ? "Paused" : online ? "Online" : "Offline");
    }

    internal static void PairGlyph(FontAwesomeIcon icon, Vector4 color) {
        SharpFonts.PushIcon();
        ImGui.TextColored(color, icon.ToIconString());
        ImGui.PopFont();
    }

    private bool PairIndicators(string key, SyncPair? direct, ref bool changed, string? autoName = null) {
        var choices = ReadChoices(direct, direct == null ? AutoPrefShown(key) : null);
        var customized = (choices with { Paused = false }) != ReadChoices(null, null);
        var muted = AudioPrefs.Muted(key, direct != null, customized);
        if(!muted && pairChannels.TryGetValue(key, out var channel) && channel.Until is > 0 and var until) {
            var age = Environment.TickCount64 - until;
            if(age < 30000) {
                ImGui.SameLine();
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - 2 * ImGui.GetFrameHeight());
                var size = new Vector2(ImGui.GetFrameHeight());
                var center = ImGui.GetCursorScreenPos() + size / 2;
                if(ImGui.InvisibleButton("##muteActiveSound", size)) {
                    SetPairMute(key, true, autoName);
                    changed = true;
                    muted = true;
                } else {
                    var hovered = ImGui.IsItemHovered();
                    SettingsWindow.IconText(ImGui.GetWindowDrawList(), center, FontAwesomeIcon.VolumeUp,
                        hovered ? new Vector4(0.75f, 1f, 0.75f, 1f) : new Vector4(0.5f, 1f, 0.5f, 1f), 1f);
                    if(hovered) {
                        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                        var activity = age <= 0 ? "Playing sound now" : $"Last sound {Math.Max(1, age / 1000)}s ago";
                        PluginTip.Show(activity, null, ("Mute this player", "LMB"));
                    }
                }
            }
        }
        if(customized) {
            ImGui.SameLine();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight());
            PairGlyph(FontAwesomeIcon.InfoCircle, new Vector4(1f, 0.88f, 0.46f, 1f));
            if(ImGui.IsItemHovered()) {
                PluginTip.Begin();
                SharpFonts.PushIcon();
                ImGui.TextUnformatted(FontAwesomeIcon.UserShield.ToIconString());
                ImGui.PopFont();
                ImGui.SameLine();
                ImGui.TextUnformatted("Pair permissions");
                PermissionSummary(choices);
                PluginTip.End();
            }
        }
        return muted;
    }

    private bool PairSpeaker(string key, bool muted, string? autoName = null) {
        ImGui.SameLine();
        var toggle = Speaker("pairSound", muted);
        var reset = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        if(ImGui.IsItemHovered()) PluginTip.Action(muted ? "Unmute" : "Mute");
        if(!toggle && !reset) return false;
        SetPairMute(key, reset ? null : !muted, autoName);
        return true;
    }

    private void SetPairMute(string key, bool? muted, string? autoName) {
        AudioPrefs.Set(key, muted, autoName);
        if(AudioPrefs.Muted(key, autoName == null, autoName != null && AutoConfigured(key))) StopPairAudio(key);
    }

    private void PermissionSummary(PairChoices p) {
        var allowed = new List<string>();
        var ask = new List<string>();
        var blocked = new List<string>();
        void Add(string name, bool enabled, bool deny) =>
            (enabled ? allowed : deny ? blocked : ask).Add(name);
        Add("Hands", p.Hands, config.AutoDenyHands && !config.DefHandsOk);
        Add("Leash", p.Leash, config.AutoDenyLeash && !config.DefLeashOk);
        Add("Carry", p.Carry, config.AutoDenyCarry && !config.DefCarryOk);
        Add("Kiss", p.Kiss, config.AutoDenyKiss && !config.DefKissOk);
        Add("Undress", p.Undress, config.AutoDenyUndress && !config.DefUndressOk);
        Add("DPS", p.Dps, config.AutoDenyDps && !config.DefDpsOk);
        var emotes = p.PairEmotes ?? config.PairEmotes;
        Add("Pair Emotes", emotes == Settings.EmotePolicy.Allow, emotes == Settings.EmotePolicy.Deny);
        var animations = p.AnimSync ?? config.AnimSync;
        Add("Animation Sync", animations == Settings.EmotePolicy.Allow, animations == Settings.EmotePolicy.Deny);
        Add("Touch", p.Touch, true);
        Section("Allowed", allowed, FontAwesomeIcon.Check, new Vector4(0.58f, 0.88f, 0.62f, 1f));
        Section("Ask first", ask, FontAwesomeIcon.QuestionCircle, new Vector4(1f, 0.88f, 0.46f, 1f));
        Section("Disabled", blocked, FontAwesomeIcon.Times, new Vector4(1f, 0.55f, 0.52f, 1f));
        static void Section(string title, List<string> entries, FontAwesomeIcon icon, Vector4 color) {
            if(entries.Count == 0) return;
            ImGui.Separator();
            ImGui.TextDisabled(title);
            foreach(var entry in entries) {
                PairGlyph(icon, color);
                ImGui.SameLine();
                ImGui.TextUnformatted(entry);
            }
        }
    }
}
