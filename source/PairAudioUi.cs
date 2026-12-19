using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private static bool Speaker(string id, bool muted) =>
        PairButton(id, muted ? FontAwesomeIcon.VolumeMute : FontAwesomeIcon.VolumeUp,
            muted ? new Vector4(1f, 0.35f, 0.35f, 1f) : null);

    private bool PairHeader(string label, bool direct, ref bool changed) {
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var flags = ImGuiTreeNodeFlags.AllowItemOverlap;
        if(direct) flags |= ImGuiTreeNodeFlags.DefaultOpen;
        var open = ImGui.CollapsingHeader(label, flags);
        ImGui.SameLine();
        ImGui.SetCursorPosX(right - PairButtonWidth());
        var prefs = AudioPrefs;
        var muted = direct ? prefs.DirectMuted : prefs.AutoMuted;
        if(Speaker(direct ? "directSound" : "autoSound", muted)) {
            if(direct) prefs.DirectMuted = !muted;
            else prefs.AutoMuted = !muted;
            RefreshPairAudio();
            changed = true;
        }
        if(ImGui.IsItemHovered())
            PluginTip.Show(direct ? "Direct pairs" : "Unconfigured auto-pairs", "Personal sound settings take priority.",
                (muted ? "Unmute group" : "Mute group", "LMB"));
        return open;
    }

    // Reserve room for both indicators so intermittent sounds never shift the controls.
    private static float PairStatusWidth() => 3 * ImGui.GetFrameHeight();

    private static void PairStatus(bool paused, bool online) {
        ImGui.AlignTextToFramePadding();
        var icon = paused ? FontAwesomeIcon.Pause : FontAwesomeIcon.User;
        var color = paused ? SettingsWindow.Amber : online ? SettingsWindow.Good : new Vector4(0.58f, 0.58f, 0.58f, 1f);
        PairGlyph(icon, color);
        if(ImGui.IsItemHovered()) PluginTip.Text(paused ? "Paused" : online ? "Online" : "Offline");
    }

    private static void PairGlyph(FontAwesomeIcon icon, Vector4 color) {
        SharpFonts.PushIcon();
        ImGui.TextColored(color, icon.ToIconString());
        ImGui.PopFont();
    }

    private bool PairIndicators(string key, SyncPair? direct, ref bool changed, string? autoName = null) {
        var choices = ReadChoices(direct, direct == null ? AutoPrefFor(key) : null);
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
