using System;
using System.Collections.Generic;
using System.Text;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

/// <summary>Counts nearby paired characters and formats their names and sync codes for the server info bar tooltip.</summary>
internal sealed class NearbyPairs(Dictionary<string, RemotePlayer>.ValueCollection remotes, Func<nint, string> NameOf) {
    internal (int Count, StringBuilder Players) ForInfoBar() {
        var near = 0;
        var players = new StringBuilder();
        foreach(var remote in remotes) {
            if(remote.Owner == 0) continue;
            if(near == 0) players.Append("\n------------------");
            var name = Presence.NameAt(remote.BoundActor) ?? NameOf(remote.Owner);
            players.Append($"\n{name} ({FormatUid(remote.Uid)})");
            near++;
        }
        return (near, players);
    }
}

// The game's server info bar (top right): how many pairs are near you - an X while sync isn't connected or the plugin's
// off. Off unless turned on (Settings, General). Clicked: the main window.
internal sealed class ServerInfoBar(Settings config, ServerLink serverLink, PairRoster pairRoster, NearbyPairs pairs,
    Window settingsWindow, Window optionsWindow) {
    private IDtrBarEntry? dtrEntry;
    private static readonly string DtrIcon = ((char)Dalamud.Game.Text.SeIconChar.BoxedLetterS).ToString();   // (Slappy's mark in the bar)
    private const string DtrCross = "\uE04C";   // (the X other sync plugins show too: not connected)
    private string dtrShown = string.Empty;
    private DateTime dtrAt;

    private volatile bool dtrClicked;
    private volatile bool dtrOptionsRequested;

    internal void UpdateServerInfoBar() {
        if(dtrClicked) { dtrClicked = false; settingsWindow.IsOpen = !settingsWindow.IsOpen; }
        if(dtrOptionsRequested) { dtrOptionsRequested = false; optionsWindow.IsOpen = true; }
        if(!config.ServerInfoBar) { RemoveServerInfoBar(); return; }
        if((DateTime.UtcNow - dtrAt).TotalSeconds < 0.5 && dtrEntry != null) return;
        dtrAt = DateTime.UtcNow;
        if(dtrEntry == null) {
            dtrEntry = DtrBar.Get("Slappy & Grabby");
            dtrEntry.OnClick = e => {
                if(e.ClickType == MouseClickType.Left && (e.ModifierKeys & ClickModifierKeys.Shift) != 0)
                    dtrOptionsRequested = true;
                else dtrClicked = true;
            };
            dtrShown = string.Empty;
        }
        string text, tip;
        if(!config.Enabled) { text = $"{DtrIcon} {DtrCross}"; tip = "Slappy & Grabby: turned off"; }
        else if(!config.SyncEnabled || !serverLink.Active || pairRoster.Uid.Length == 0 || serverLink.Status != "Connected") {
            text = $"{DtrIcon} {DtrCross}";
            tip = !config.SyncEnabled ? "Slappy & Grabby: sync is off" : $"Slappy & Grabby: not connected ({serverLink.Status ?? "waiting"})";
        } else {
            var (near, players) = pairs.ForInfoBar();
            text = $"{DtrIcon} {near}";
            tip = $"Slappy & Grabby: {near} paired near you{players}";
        }
        var key = text + "|" + tip;
        if(key == dtrShown) return;
        dtrShown = key;
        dtrEntry.Text = new SeString(new TextPayload(text));
        var tooltip = new SeStringBuilder();
        var lines = tip.Split('\n');
        for(var i = 0; i < lines.Length; i++) {
            if(i > 0) tooltip.Add(NewLinePayload.Payload);
            tooltip.AddText(lines[i]);
        }
        dtrEntry.Tooltip = tooltip.Build();
        dtrEntry.Shown = true;
    }

    internal void RemoveServerInfoBar() {
        if(dtrEntry == null) return;
        try { dtrEntry.Remove(); } catch(Exception) { }
        dtrEntry = null;
        dtrShown = string.Empty;
    }
}
