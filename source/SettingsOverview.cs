using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static GrabbySlappy.Look;
using static GrabbySlappy.PluginInfo;

namespace GrabbySlappy;

/// <summary>Gathers sync status, online count, auto-pair reports, nearby pairs, and support headers for the overview UI.</summary>
internal sealed class SettingsConnection(PairRoster pairRoster, AutoPairs autoPairs, Pairs pairs,
    ServerLink serverLink, OnlineCount onlineCount, Settings config, PluginLinks pluginLinks) {
    private string? nearbyNames;
    internal string SyncStatus => serverLink.SyncStatus;
    internal AutoPairs.AutoReport Report => autoPairs.Report;
    internal string SupportHeader(string summary) => HeaderOf(summary, config, pluginLinks, pairs.All.Count(r => r.Owner != 0));

    /// <summary>What an exported support log starts with.</summary>
    internal static string HeaderOf(string summary, Settings config, PluginLinks pluginLinks, int nearby) =>
        SupportSessions.Header(summary, SupportSessions.Versions(), pluginLinks.PluginsSaid(), config.SyncPairs.Count, nearby, SupportSettings.Changed(config, SettingsDefaults));

    internal string? RecentCount() {
        var count = onlineCount.Text;
        return count.EndsWith(" online",StringComparison.Ordinal) && onlineCount.AskedInLastMinute ? count : null;
    }

    internal (int Direct, int Auto) Nearby(bool connected) {
        nearbyNames = null;
        var direct = 0;
        var auto = 0;
        if(connected) {
            foreach(var remote in pairs.All) {
                if(remote.Owner == 0) continue;
                if(pairRoster.AutoOnly(remote.Uid)) auto++;
                else direct++;
            }
        }
        return (direct, auto);
    }

    internal void NearbyTip() {
        if(nearbyNames != null) {
            if(nearbyNames.Length > 0) PluginTip.Text(nearbyNames);
            return;
        }
        var names = new StringBuilder();
        foreach(var remote in pairs.All) {
            if(remote.Owner == 0) continue;
            if(names.Length > 0) names.AppendLine();
            names.Append(Presence.NameAt(remote.BoundActor) ?? pairs.NameOf(remote.Owner));
        }
        nearbyNames = names.ToString();
        if(nearbyNames.Length > 0) PluginTip.Text(nearbyNames);
    }
}

internal sealed partial class OptionsWindow {
    private double refreshOverview, stateSince;
    private string? overviewState;
    private string nearbyLabel = "", directLabel = "", autoLabel = "", integrations = "", audioLabel = "", permissionLabel = "";
    private float directShare;
    private string pairSummary = "";
    private string pausedCount = "", mutedCount = "";
    private static readonly string[] Providers = { "Lightless", "PlayerSync", "Snowcloak" };
    private string connectionHint = "";
    private static readonly string VersionHint = "Copy version " + PluginInfo.BuildVersion;

    private void UpdateOverview(Settings c, bool connected) {
        var (direct, auto) = connection.Value.Nearby(connected);
        nearbyLabel = $"{direct + auto} nearby";
        directLabel = $"Direct  {direct}";
        autoLabel = $"Auto  {auto}";
        directShare = direct + auto == 0 ? -1 : (float)direct / (direct + auto);
        var report = connection.Value.Report;
        integrations = !c.AutoPair ? "Auto-Pair off" : !connected ? "Offline" :
            Client.IsGPosing || (DateTime.UtcNow-report.At).TotalSeconds > 5 ? "Not checked" :
            report.Responded.Count == 0 ? "None detected" : string.Join("  /  ",report.Responded);
        var main = mainConfig;
        main.PairAudio.TryGetValue(main.SyncOwner,out var audio);
        audioLabel = audio?.AllMuted == true ? "Sounds muted" : "Pair sounds on";
        var paused = 0;
        var muted = 0;
        foreach(var pair in c.SyncPairs) if(pair.Paused) paused++;
        foreach(var pref in c.AutoPairPrefs) if(pref.Paused) paused++;
        if(audio != null) foreach(var value in audio.Overrides.Values) if(value) muted++;
        pairSummary = $"{paused} paused   /   {muted} muted individually";
        pausedCount = paused.ToString();
        mutedCount = muted.ToString();
        permissionLabel = "Default permissions";
        foreach(var o in Catalog) {
            if(o.Kind is (Control.Permission or Control.Touch) && IsModified(o,c)) {
                permissionLabel = "Custom permissions";
                break;
            }
        }
    }

    // Clipboard data is deliberately independent of tooltips, names and the server's status text.
    private static string Diagnostics(string state, bool autoPair, string detected) {
        var status = state switch {
            "Connected" or "Connecting..." or "Signing in..." or "Offline" or "Slappy is off" or
            "Waiting for your character" or "Invalid sync server" => state,
            _ => "Disconnected"
        };
        return $"Slappy & Grabby {PluginInfo.BuildVersion}\nSync: {status}\nAuto-Pair: {(autoPair ? "On" : "Off")}\nDetected integrations: {detected}";
    }

    private object?[]? told;                   // (the settings as they were when the support log was last told)
    private volatile string supportSaved = "";

    /// <summary>What's been changed in here: into the support log.</summary>
    private void TellChanges() {
        var now = SupportSettings.Of(mainConfig);
        if(told != null) foreach(var line in SupportSettings.Changed(now,told,"was")) Log.Act("setting",$"{new OurText(line)}");
        told = now;
    }

    private string Summary(Settings c) {
        var state = !c.Enabled ? "Slappy is off" : !c.SyncEnabled ? "Offline" : connection.Value.SyncStatus;
        UpdateOverview(c,state == "Connected");
        return Diagnostics(state,c.AutoPair,integrations);
    }

    private void Support(Settings c) {
        ImGui.TextWrapped("Send this file with a bug report. It has what you and others did with Slappy, errors, and the settings you changed. It has no character names, pair codes or keys: people are \"pair 1\" or \"NPC 2\".");
        ImGui.Spacing();
        var width = MathF.Min(18*Em,ImGui.GetContentRegionAvail().X);
        if(ToolButton("Save support log",FontAwesomeIcon.Save,width,PageColour(Page.Diagnostics),hint:"Saves one file and shows it in its folder")) {
            supportSaved = "Saving...";
            if(SupportLog.Now is not { } log) supportSaved = "There's no support log right now.";
            else log.Save(connection.Value.SupportHeader(Summary(c)),(path,ex) => {
                supportSaved = path == null ? $"Couldn't save it: {ex?.Message}" : $"Saved as {System.IO.Path.GetFileName(path)}.";
                if(ex != null) Log.Error(ex, "[log] the support log couldn't be saved");
                if(path != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe",$"/select,\"{path}\""));
            });
        }
        if(ToolButton("Copy summary",FontAwesomeIcon.Copy,width,PageColour(Page.Diagnostics),hint:"Copies version, sync status, Auto-Pair and sync plugins")) {
            ImGui.SetClipboardText(Summary(c));
            supportSaved = "Copied.";
        }
        if(supportSaved.Length > 0) ImGui.TextWrapped(supportSaved);
    }

    private static void SummaryLine(string label, string value, Vector4 colour, string hint) {
        var left = ImGui.GetCursorPosX();
        var width = ImGui.GetContentRegionAvail().X;
        var x = width - ImGui.CalcTextSize(value).X;
        ImGui.BeginGroup();
        ImGui.TextUnformatted(label);
        if(x >= ImGui.CalcTextSize(label).X + 0.4f*Em) {
            ImGui.SameLine();
            ImGui.SetCursorPosX(left+x);
        }
        ImGui.TextColored(colour,value);
        ImGui.EndGroup();
        if(ImGui.IsItemHovered()) PluginTip.Text(hint);
    }

    private void ProviderStatus(Settings c, bool connected) {
        var report = connection.Value.Report;
        if(!c.AutoPair || !connected || Client.IsGPosing || (DateTime.UtcNow-report.At).TotalSeconds > 5) {
            ImGui.TextWrapped(!c.AutoPair ? "Auto-Pair off" : !connected ? "Offline" :
                Client.IsGPosing ? "Paused in GPose" : "Waiting for check");
            return;
        }
        foreach(var name in Providers) {
            var active = report.Active.Contains(name);
            var ready = report.Responded.Contains(name);
            SummaryLine(name,active ? "Active" : ready ? "Ready" : "—",
                active ? PageColour(Page.Consent) : ready ? PageColour(Page.General) : Secondary,
                active ? "Reported characters in the last sync check." : ready ? "Responded, with no characters to sync." :
                "No response. The plugin may be absent, starting up or incompatible.");
        }
    }

    private void Overview(Settings c) {
        var now = ImGui.GetTime();
        var state = !c.Enabled ? "Slappy is off" : !c.SyncEnabled ? "Offline" : connection.Value.SyncStatus;
        if(state == "Off") state = "Offline";
        var connected = state == "Connected";
        if(overviewState != state) {
            stateSince = overviewState == null ? now - 1 : now;
            overviewState = state;
            refreshOverview = 0;
        }
        if(now >= refreshOverview) {
            UpdateOverview(c,connected);
            connectionHint = $"{state}\n{nearbyLabel}\n{integrations}\n{pairSummary}";
            refreshOverview = now + 1;
        }

        var width = ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var rail = width < 7 * Em;
        var half = rail ? width : (width-gap)/2;
        var blue = PageColour(Page.General);
        var mint = PageColour(Page.Walking);
        var ink = connected ? PageColour(Page.Consent) : state is "Offline" or "Slappy is off" ? Secondary : PageColour(Page.Notifications);
        if(rail) {
            if(ToolButton("Connection",FontAwesomeIcon.Wifi,width,ink,true,connectionHint)) Navigate(Page.Stats);
        } else {
            ImGui.Dummy(new Vector2(0,0.3f*Em));
            var draw = ImGui.GetWindowDrawList();
            var origin = ImGui.GetCursorScreenPos();
            var dot = origin + new Vector2(0.65f*Em,0.55f*Em);
            var pulse = (float)((now-stateSince)/0.38);
            if(pulse < 1) draw.AddCircle(dot,(0.28f+0.35f*pulse)*Em,ImGui.GetColorU32(ink with { W = 1-pulse }),16);
            draw.AddCircleFilled(dot,0.23f*Em,ImGui.GetColorU32(ink),16);
            ImGui.Indent(1.5f*Em);
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(ink,state);
            if(connected && connection.Value.RecentCount() is { } count) {
                ImGui.TextDisabled(count);
                if(ImGui.IsItemHovered()) PluginTip.Text("Last server count from the main window.");
            }
            ImGui.Unindent(1.5f*Em);
            ImGui.PopTextWrapPos();
            if(connected) {
                ImGui.Dummy(new Vector2(0,0.55f*Em));
                ImGui.BeginGroup();
                ImGui.TextUnformatted(nearbyLabel);
                ImGui.Spacing();
                var at = ImGui.GetCursorScreenPos();
                var size = new Vector2(width,0.29f*Em);
                draw.AddRectFilled(at,at+size,ImGui.GetColorU32(directShare < 0 ? Theme(ImGuiCol.FrameBg) : mint),size.Y/2);
                if(directShare > 0) draw.AddRectFilled(at,at+new Vector2(width*directShare,size.Y),ImGui.GetColorU32(blue),size.Y/2);
                ImGui.Dummy(size);
                ImGui.Spacing();
                ImGui.TextColored(blue,directLabel);
                var autoWidth = ImGui.CalcTextSize(autoLabel).X;
                if(ImGui.CalcTextSize(directLabel).X + gap + autoWidth <= width) {
                    ImGui.SameLine();
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX()+ImGui.GetContentRegionAvail().X-autoWidth);
                }
                ImGui.TextColored(mint,autoLabel);
                ImGui.EndGroup();
                if(ImGui.IsItemHovered() && directShare >= 0) connection.Value.NearbyTip();
            }
            ImGui.Spacing();
            SummaryLine("Paused",pausedCount,Secondary,"Paused direct and configured auto-pairs.");
            SummaryLine("Muted",mutedCount,Secondary,"Individual mutes only. Group mutes are excluded.");
            ImGui.Dummy(new Vector2(0,0.65f*Em));
            GroupHeading("Auto-Pair",Page.General);
            ImGui.Spacing();
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing,new Vector2(gap,0.5f*Em));
            ProviderStatus(c,connected);
            ImGui.PopStyleVar();
            ImGui.Dummy(new Vector2(0,0.65f*Em));
        }
        ImGui.Separator();
        ImGui.Spacing();
        var active = search.Length == 0 && !modified;
        var page = Current;
        if(ToolButton("Sound",FontAwesomeIcon.VolumeUp,width,mint,rail,audioLabel,active && page == Page.Sound)) Navigate(Page.Sound);
        if(ToolButton("Consent",FontAwesomeIcon.UserShield,width,PageColour(Page.Consent),rail,permissionLabel,active && page == Page.Consent)) Navigate(Page.Consent);
        if(ToolButton("Statistics",FontAwesomeIcon.ChartBar,width,blue,rail,null,active && page == Page.Stats)) Navigate(Page.Stats);
        var footer = (rail ? 6 : 4)*ImGui.GetFrameHeightWithSpacing()+Em;
        if(ImGui.GetContentRegionAvail().Y > footer) ImGui.SetCursorPosY(ImGui.GetCursorPosY()+ImGui.GetContentRegionAvail().Y-footer);
        ImGui.Separator();
        if(ToolButton("Discord",FontAwesomeIcon.Comments,half,PageColour(Page.Interface),true)) Dalamud.Utility.Util.OpenLink(PluginInfo.DiscordInvite);
        if(!rail) ImGui.SameLine();
        if(ToolButton("Ko-fi",FontAwesomeIcon.Coffee,half,PageColour(Page.Notifications),true)) Dalamud.Utility.Util.OpenLink(PluginInfo.KofiLink);
        if(ToolButton("GitHub",FontAwesomeIcon.CodeBranch,half,blue,true)) Dalamud.Utility.Util.OpenLink(Repository);
        if(!rail) ImGui.SameLine();
        if(ToolButton("Report an issue",FontAwesomeIcon.Bug,half,PageColour(Page.Grab),true)) Dalamud.Utility.Util.OpenLink(Repository+"/issues/new");
        if(ToolButton("Diagnostics",FontAwesomeIcon.FileAlt,width,PageColour(Page.Diagnostics),rail,"The support log, for a bug report",active && page == Page.Diagnostics)) Navigate(Page.Diagnostics);
        if(ToolButton(PluginInfo.BuildVersion,FontAwesomeIcon.InfoCircle,width,Look.Soft,rail,VersionHint))
            ImGui.SetClipboardText(PluginInfo.BuildVersion);
    }
}
