using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>Per-frame stop-key, remote intensity, and wand feedback snapshot passed into OwnToys updates.</summary>
internal readonly record struct ToyInput(bool StopDown, bool StopIgnored, float Remote, long WandTicks, float WandTaken, float WandGiven);
/// <summary>Kinds of discrete impact events (DPS plaps or slaps) that can pulse a connected physical toy.</summary>
internal enum ToyHit { Plap, Slap }

// Toys (18+): your own toys buzz with what happens to you - a DPS's impacts and how deep it is, slaps. Through Buttplug.io:
// Intiface Central runs on this PC and talks to the toys over Bluetooth; ToyLink.cs talks to it, ToyMixer.cs works out
// the level. Only what you give or take reaches your toy - never anyone else's - and nothing of it is sent anywhere.
// Off unless turned on. Stopped by the plugin going off, logging out, unloading, the Stop button, the stop key and
// /slappy toys stop (those last three turn toys off too).
internal sealed class OwnToys(Func<Settings> settings, Action Save, Func<nint, nint> ToyFrom) {
    private Settings config => settings();
    private const float ToyPlapSeconds = 0.35f, ToySlapSeconds = 0.25f;
    private const double ToyDepthFresh = 0.2;   // (how deep it is: noted this long ago at most, or it's over)

    private ToyLink? toyLink;
    private readonly System.Collections.Generic.List<ToyLink> toyLinksClosing = new();   // (turned off / a new address: still stopping and saying goodbye)
    // (an impact from the bone update, a slap - maybe from a hand landing: who to whom, how hard - sorted out on the UI side)
    private readonly ConcurrentQueue<(ToyHit Kind, nint From, nint On, float Size)> toyHits = new();
    // (how deep it's in - in you, yours in someone - from the bone update: this frame's deepest, and when)
    private int toyDepthFrame = -1;
    private float toyDepthTakenNow, toyDepthGivenNow;
    private volatile float toyDepthTaken, toyDepthGiven;
    private long toyDepthTicks;
    // (each act's stroke, how far in, m - whoever's: from the bone update, hands from the UI side - and the UI side's own of each)
    private readonly ConcurrentDictionary<(nint From, nint On, int Which), (float In, long Ticks)> toyStrokesNoted = ByAddress.Shared<(nint From, nint On, int Which), (float In, long Ticks)>(k => k.From, k => k.On);
    private readonly System.Collections.Generic.Dictionary<(nint From, nint On, int Which), ToyStroke> toyStrokes = ByAddress.Map<(nint From, nint On, int Which), ToyStroke>(k => k.From, k => k.On);
    private bool toyStopWas;

    /// <summary>(Anywhere) something that may buzz your toy - only yours count, which is worked out on the UI side.</summary>
    internal void ToyHitNote(ToyHit kind, nint from, nint on, float size) {
        if(config.ToysOn && toyHits.Count < 64) toyHits.Enqueue((kind, from, on, size));
    }

    /// <summary>Whose toy it is: your own character - in GPose, your GPose copy (never the GPose target that grabs for
    /// you: what's done to them isn't done to you).</summary>
    internal static Dalamud.Game.ClientState.Objects.Types.IGameObject? ToySelf() {
        var self = Objects.LocalPlayer;
        if(self == null || !Client.IsGPosing) return self;
        return Presence.CopyOf(self);
    }

    /// <summary>(The bone update) how deep a shaft is in (0 to 1), noted if it's yours or in you.</summary>
    internal void ToyDepthNote(nint from, nint on, float depth) {
        if(!config.ToysOn || ToySelf() is not { } me) return;
        from = ToyFrom(from);
        if(toyDepthFrame != renderFrame) { toyDepthFrame = renderFrame; toyDepthTakenNow = toyDepthGivenNow = 0f; }
        if(on == me.Address) toyDepthTakenNow = MathF.Max(toyDepthTakenNow, depth);
        if(from == me.Address) toyDepthGivenNow = MathF.Max(toyDepthGivenNow, depth);
        toyDepthTaken = toyDepthTakenNow;
        toyDepthGiven = toyDepthGivenNow;
        Volatile.Write(ref toyDepthTicks, clock.ElapsedTicks);
    }

    /// <summary>(Anywhere) how far in an act's stroke is now (m) - sorted out on the UI side.</summary>
    internal void ToyStrokeNote(nint from, nint on, int which, float metres) {
        if(!config.ToysOn) return;
        toyStrokesNoted[(ToyFrom(from), on, which)] = (metres, clock.ElapsedTicks);
    }

    /// <summary>What's being done with you now, as strokes (0 out to 1 deep): the one a stroker goes with - in a hole, then a
    /// mouth, breasts, a hand; the first to start of two alike - and the strongest that isn't in a hole (that one's level is
    /// how deep it is).</summary>
    private (float Stroke, float Level) ToyStrokesNow(nint me) {
        var now = clock.Elapsed.TotalSeconds;
        var ticks = clock.ElapsedTicks;
        float stroke = 0f, level = 0f;
        var best = (Rank: int.MaxValue, Started: double.MaxValue);
        foreach(var (key, note) in toyStrokesNoted) {
            if((ticks - note.Ticks) / (double)Stopwatch.Frequency >= ToyDepthFresh) {
                toyStrokesNoted.TryRemove(key, out _);
                toyStrokes.Remove(key);
                continue;
            }
            var (from, on, which) = key;
            var hand = DpsLink.Hand(which);
            if(which == DpsLink.Mouth ? !config.ToysDepthMouth : which == DpsLink.Tits ? !config.ToysDepthTits : hand && !config.ToysDepthHands) continue;
            // (a hand: only the one it's on feels it - done to them, with their shaft: either tick)
            var mine = hand ? from == me && (config.ToysDepthTaken || config.ToysDepthGiven) : on == me && config.ToysDepthTaken || from == me && config.ToysDepthGiven;
            if(!mine) continue;
            if(!toyStrokes.TryGetValue(key, out var run)) toyStrokes[key] = run = new ToyStroke(now);
            var at = run.Follow(note.In, now);
            if(!run.In) continue;   // (near, never in: not going)
            var rank = hand ? 3 : which == DpsLink.Tits ? 2 : which == DpsLink.Mouth ? 1 : 0;
            if(rank > 0) level = MathF.Max(level, at);
            if(rank > best.Rank || rank == best.Rank && run.StartedAt >= best.Started) continue;
            best = (rank, run.StartedAt);
            stroke = at;
        }
        return (stroke, level);
    }

    /// <summary>Every frame (UI, the plugin on or off): connected while toys are on, the level handed to the link.</summary>
    internal void Tick(ToyInput input) {
        toyLinksClosing.RemoveAll(old => old.Closed);
        var on = config.Enabled && config.ToysOn;
        if(!on) {
            CloseToyLink();
            toyHits.Clear();
            toyStrokesNoted.Clear();
            toyStrokes.Clear();
        }
        // (even with the plugin off: keep the toys from starting up again with it)
        var pressed = input.StopDown && !toyStopWas && !input.StopIgnored;
        toyStopWas = !config.ToysOn || input.StopDown || input.StopIgnored;   // (held as toys come on, as it's set or as it's typed: not a press)
        if(pressed) { ToysPanic("the stop key"); return; }
        if(!on) return;
        config.ToysDevicesOff ??= new();
        config.ToysRoutes ??= new();
        var url = config.ToysUrl.Trim();
        if(toyLink != null && toyLink.Url != url) CloseToyLink();
        // (a new one only once the old has stopped its toys and let go - two clients at once don't mix)
        if(toyLink == null && toyLinksClosing.Count == 0) toyLink = new ToyLink(url, text => Log.Debug($"[toys] {text}"), config.ToysDevicesOff, config.ToysRoutes);
        if(toyLink == null) { toyHits.Clear(); return; }
        toyLink.SetMax(config.ToysMax);
        var me = ToySelf()?.Address ?? 0;
        while(toyHits.TryDequeue(out var hit)) {
            if(me == 0) continue;
            var taken = hit.On == me;
            var given = hit.From == me;
            if(hit.Kind == ToyHit.Plap) {
                var strength = MathF.Max(taken && config.ToysPlapsTaken ? config.ToysPlapsStrength : 0f, given && config.ToysPlapsGiven ? config.ToysPlapsStrength : 0f);
                if(strength > 0f) toyLink.Pulse(ToyChannel.Impacts, strength * (0.35f + 0.65f * MathF.Min(hit.Size / 1.5f, 1f)), ToyPlapSeconds);
            } else {
                var strength = MathF.Max(taken && config.ToysSlapsTaken ? config.ToysSlapsStrength : 0f, given && config.ToysSlapsGiven ? config.ToysSlapsStrength : 0f);
                if(strength > 0f) toyLink.Pulse(ToyChannel.Slaps, strength * Math.Clamp(0.7f * hit.Size, 0.2f, 1f), ToySlapSeconds);
            }
        }
        // (how deep, and the strokes of a mouth, breasts, a hand: of the Depth row's strength for the level - a stroker: the stroke)
        var depth = 0f;
        if((clock.ElapsedTicks - Volatile.Read(ref toyDepthTicks)) / (double)Stopwatch.Frequency < ToyDepthFresh) {
            if(config.ToysDepthTaken) depth = toyDepthTaken;
            if(config.ToysDepthGiven) depth = MathF.Max(depth, toyDepthGiven);
        }
        // (a pair's toy remote on yours - RemoteToy.cs - and the wand: on you, yours on someone - ToyBox.cs)
        var remote = config.ToysRemoteTaken ? input.Remote * Math.Clamp(config.ToysRemoteStrength, 0f, 1f) : 0f;
        if((clock.ElapsedTicks - input.WandTicks) / (double)Stopwatch.Frequency < ToyDepthFresh)
            remote = MathF.Max(remote, MathF.Max(config.ToysWandTaken ? input.WandTaken : 0f, config.ToysWandGiven ? input.WandGiven : 0f) * Math.Clamp(config.ToysWandStrength, 0f, 1f));
        toyLink.SetRemote(remote);
        var (stroke, level) = me != 0 ? ToyStrokesNow(me) : default;
        toyLink.SetSteady(MathF.Max(depth, level) * config.ToysDepthStrength, stroke);
    }

    /// <summary>Every toy stopped now (toys stay on: they go again with what happens next).</summary>
    internal void StopToys() {
        toyHits.Clear();
        toyLink?.StopAll();
    }

    /// <summary>The link stopped and let go of - on its own thread, kept till it's done.</summary>
    private void CloseToyLink() {
        if(toyLink == null) return;
        toyLink.Close(TimeSpan.Zero);
        toyLinksClosing.Add(toyLink);
        toyLink = null;
    }

    /// <summary>(Unloading) every link stopped and disconnected - waiting a second at most, for all of them together.</summary>
    internal void ShutdownToys() {
        toyHits.Clear();
        CloseToyLink();
        var budget = Stopwatch.StartNew();
        foreach(var old in toyLinksClosing) {
            var left = TimeSpan.FromSeconds(1) - budget.Elapsed;
            try { old.Close(left > TimeSpan.Zero ? left : TimeSpan.FromMilliseconds(1)); } catch(Exception) { }
        }
        toyLinksClosing.Clear();
    }

    /// <summary>The Stop button, the stop key, /slappy toys stop: every toy stopped, and toys turned off.</summary>
    internal void ToysPanic(string why) {
        StopToys();
        Log.Debug($"[toys] stopped - {new OurText(why)}");
        if(config.ToysOn) { config.ToysOn = false; Save(); }
        Say("[Slappy & Grabby] devices stopped and turned off - /slappy toys on to turn them back on.");
    }

    /// <summary>/slappy toys on | off | stop - false: not one of those.</summary>
    internal bool ToysCommand(string what) {
        if(what.Equals("stop", StringComparison.OrdinalIgnoreCase)) { ToysPanic("/slappy toys stop"); return true; }
        if(what.Equals("on", StringComparison.OrdinalIgnoreCase)) {
            if(!config.ToysOn) { config.ToysOn = true; Save(); }
            Say($"[Slappy & Grabby] devices on - connecting to Intiface Central at {config.ToysUrl} (it has to be running, its server started).");
            return true;
        }
        if(what.Equals("off", StringComparison.OrdinalIgnoreCase)) {
            StopToys();
            if(config.ToysOn) { config.ToysOn = false; Save(); }
            Say("[Slappy & Grabby] devices off.");
            return true;
        }
        return false;
    }

    internal (bool Connected, string Status) ToyStatus() {
        if(toyLink is { Connected: true }) return (true, toyLink.Status);
        return (false, config.ToysOn && config.Enabled ? toyLink?.Status ?? "Connecting..." : "Off");
    }

    internal ReadOnlySpan<ToyLink.Device> ToyDevices => toyLink is { } link ? link.Devices : [];
    internal void ScanToys() => toyLink?.Scan();
    internal void TestToys() => toyLink?.Pulse(ToyChannel.Test, 1f, 0.5, 0.5);

    internal void SetToyDevice(string name, bool on) {
        if(on) config.ToysDevicesOff.Remove(name); else config.ToysDevicesOff.Add(name);
        toyLink?.SetDevicesOff(config.ToysDevicesOff);
    }

    internal void SetToyRoute(string name, ToyRoute route) {
        config.ToysRoutes[name] = route;
        toyLink?.SetRoutes(config.ToysRoutes);
    }
}

/// <summary>Draws the Settings window's Devices tab for Intiface Central connection, device routing, and panic-stop controls.</summary>
internal sealed class ToySettings {
    internal delegate bool Toggle(string label, ref bool value);
    private string toyUrlEdit = string.Empty;
    private bool toyUrlEditing;

    /// <summary>The settings' Devices tab.</summary>
    internal bool DrawToys(Settings config, OwnToys toys, float scale, Toggle UiToggle) {
        var changed = false;
        ImGui.Spacing();
        if(UiToggle("Connect to my devices (18+)##toyson", ref config.ToysOn)) { changed = true; if(!config.ToysOn) toys.StopToys(); }
        if(ImGui.IsItemHovered()) PluginTip.Text("Your devices buzz with what happens to you - impacts and depth in a DPS, slaps.\nNeeds Intiface Central running on this PC, its server started (intiface.com/central).\nNothing leaves this PC: only what you give or take reaches your devices, and none of it is sent anywhere.");
        // (the address: taken once it's typed, not on every letter)
        if(!toyUrlEditing) toyUrlEdit = config.ToysUrl;
        ImGui.SetNextItemWidth(220 * scale);
        ImGui.InputText("Intiface Central address##toysurl", ref toyUrlEdit, 128);
        toyUrlEditing = ImGui.IsItemActive();
        if(ImGui.IsItemDeactivatedAfterEdit()) {
            var typed = toyUrlEdit.Trim();
            config.ToysUrl = typed.Length > 0 ? typed : Settings.DefaultToysUrl;
            changed = true;
        }
        if(ImGui.IsItemHovered()) PluginTip.Text($"Where Intiface Central's server is - as its Server tab shows it. Usually {Settings.DefaultToysUrl}");
        var (connected, status) = toys.ToyStatus();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled("Status:");
        ImGui.SameLine();
        if(connected) ImGui.TextColored(new Vector4(0.45f, 0.9f, 0.45f, 1f), status);
        else ImGui.TextUnformatted(status);
        ImGui.Spacing();
        // (stop: always there, and big)
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.7f, 0.12f, 0.12f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.85f, 0.18f, 0.18f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.95f, 0.25f, 0.25f, 1f));
        if(ImGui.Button("Stop all devices##toysstop", new Vector2(160 * scale, ImGui.GetFrameHeight() * 1.5f))) toys.ToysPanic("the Stop button");
        ImGui.PopStyleColor(3);
        if(ImGui.IsItemHovered()) PluginTip.Text("Every device stops at once, and devices are turned off.\nAlso: the stop key (Keybinds), /slappy toys stop");
        ImGui.SameLine();
        ImGui.BeginDisabled(!connected);
        if(ImGui.Button("Scan##toysscan")) toys.ScanToys();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Look for devices again - turn yours on first.");
        ImGui.SameLine();
        if(ImGui.Button("Test##toystest")) toys.TestToys();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Half a second at the max intensity - a stroker strokes once.");
        ImGui.EndDisabled();
        // (the toys found: each ticked unless you've unticked it)
        if(connected) {
            var devices = toys.ToyDevices;
            if(devices.Length == 0) ImGui.TextDisabled("No devices found yet - turn yours on and press Scan.");
            foreach(var device in devices) {
                var on = !config.ToysDevicesOff.Contains(device.Name);
                if(UiToggle($"{device.Shown}##toydevice{device.Name}", ref on)) {
                    toys.SetToyDevice(device.Name, on);
                    changed = true;
                }
                ImGui.SameLine();
                ImGui.TextDisabled(device.Strokes ? (device.Motors == 1 ? "(stroker)" : $"({device.Motors} motors, a stroker)") : device.Motors == 1 ? "(1 motor)" : $"({device.Motors} motors)");
                // (what it takes of the rows below - none kept: all of it)
                var route = config.ToysRoutes.TryGetValue(device.Name, out var kept) && kept != null ? kept : new ToyRoute();
                var routeChanged = false;
                ImGui.Indent();
                ImGui.BeginDisabled(!on);
                // (a stroker a level can't drive: always strokes - no choice to show)
                if(device.Strokes && device.LevelMotors) {
                    routeChanged |= UiToggle($"Strokes follow depth##toystrokes{device.Name}", ref route.Strokes);
                    if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Its stroker goes with each stroke: deepest - the sleeve down, furthest out - up.\nIts whole length, however far the animation goes: it takes a few seconds to get there.\nThe Depth row's Taken / Given say whose - not scaled by its strength or the max intensity.\nThe wrong way round? Turn Reverse on for it in Intiface Central.\nOff: driven by a level, like the others.");
                }
                // (a stroker and nothing else: nothing a level would drive)
                ImGui.BeginDisabled(device.Strokes && (route.Strokes || !device.LevelMotors) && !device.OtherMotors);
                routeChanged |= UiToggle($"Impacts##toyroutep{device.Name}", ref route.Impacts);
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("This device buzzes with the impacts (the Impacts row below).");
                ImGui.SameLine();
                routeChanged |= UiToggle($"Depth##toyrouted{device.Name}", ref route.Depth);
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("This device buzzes with the depth (the Depth row below).");
                ImGui.SameLine();
                routeChanged |= UiToggle($"Slaps##toyroutes{device.Name}", ref route.Slaps);
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("This device buzzes with slaps (the Slaps row below).");
                ImGui.SameLine();
                routeChanged |= UiToggle($"Remote##toyrouter{device.Name}", ref route.Remote);
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("This device buzzes with a pair's toy remote on you and the wand (the Remote and Wand rows below).");
                ImGui.EndDisabled();
                ImGui.EndDisabled();
                ImGui.Unindent();
                if(routeChanged) {
                    toys.SetToyRoute(device.Name, route);
                    changed = true;
                }
            }
        }
        ImGui.Spacing();
        ImGui.SetNextItemWidth(220 * scale);
        var most = Math.Clamp(config.ToysMax, 0f, 1f) * 100f;
        if(ImGui.SliderFloat("Max intensity##toysmax", ref most, 0f, 100f, "%.0f%%")) { config.ToysMax = Math.Clamp(most / 100f, 0f, 1f); changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Text("Never stronger than this - everything below is a share of it.");
        ImGui.Spacing();
        bool Row(string name, string id, ref bool taken, ref bool given, ref float strength, string tip) {
            var rowChanged = false;
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(name);
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            ImGui.SameLine(80 * scale);
            rowChanged |= UiToggle($"Taken##toys{id}taken", ref taken);
            if(ImGui.IsItemHovered()) PluginTip.Text("Done to you.");
            ImGui.SameLine(160 * scale);
            rowChanged |= UiToggle($"Given##toys{id}given", ref given);
            if(ImGui.IsItemHovered()) PluginTip.Text("Done by you to someone.");
            ImGui.SameLine(240 * scale);
            ImGui.SetNextItemWidth(160 * scale);
            var percent = Math.Clamp(strength, 0f, 1f) * 100f;
            if(ImGui.SliderFloat($"##toys{id}strength", ref percent, 0f, 100f, "%.0f%%")) { strength = Math.Clamp(percent / 100f, 0f, 1f); rowChanged = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How strong (of the max intensity).");
            return rowChanged;
        }
        changed |= Row("Impacts", "plaps", ref config.ToysPlapsTaken, ref config.ToysPlapsGiven, ref config.ToysPlapsStrength, "A DPS's impacts: a buzz each - harder, stronger.");
        changed |= Row("Depth", "depth", ref config.ToysDepthTaken, ref config.ToysDepthGiven, ref config.ToysDepthStrength, "A DPS or a toy from the Toys window: the deeper it is, the stronger it buzzes - all the while. A stroker goes with its strokes.");
        // (what else counts as depth, besides the holes)
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled("Also");
        ImGui.SameLine(80 * scale);
        changed |= UiToggle("Mouth##toysdepthmouth", ref config.ToysDepthMouth);
        if(ImGui.IsItemHovered()) PluginTip.Text("Depth goes with a blowjob's strokes too.\nTaken: in your mouth. Given: yours in theirs.");
        ImGui.SameLine(160 * scale);
        changed |= UiToggle("Breasts##toysdepthtits", ref config.ToysDepthTits);
        if(ImGui.IsItemHovered()) PluginTip.Text("Depth goes with a titjob's strokes too.\nTaken: between your breasts. Given: yours between theirs.");
        ImGui.SameLine(240 * scale);
        changed |= UiToggle("Hands##toysdepthhands", ref config.ToysDepthHands);
        if(ImGui.IsItemHovered()) PluginTip.Text("Depth goes with a hand stroking or fingering you too - someone's or your own.\nWith Taken or Given on, either.");
        changed |= Row("Slaps", "slaps", ref config.ToysSlapsTaken, ref config.ToysSlapsGiven, ref config.ToysSlapsStrength, "A buzz on each slap.");
        changed |= Row("Wand", "wand", ref config.ToysWandTaken, ref config.ToysWandGiven, ref config.ToysWandStrength, "The wand (Toys window): buzzes while it's on you, or yours is on someone.");
        // (a pair's toy remote on your toys: only ever taken)
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Remote");
        const string remoteTip = "A pair's toy remote on you (/slappy remote): your devices buzz as the toys on you do.";
        if(ImGui.IsItemHovered()) PluginTip.Text(remoteTip);
        ImGui.SameLine(80 * scale);
        changed |= UiToggle("Taken##toysremotetaken", ref config.ToysRemoteTaken);
        if(ImGui.IsItemHovered()) PluginTip.Text(remoteTip);
        ImGui.SameLine(240 * scale);
        ImGui.SetNextItemWidth(160 * scale);
        var remotePercent = Math.Clamp(config.ToysRemoteStrength, 0f, 1f) * 100f;
        if(ImGui.SliderFloat("##toysremotestrength", ref remotePercent, 0f, 100f, "%.0f%%")) { config.ToysRemoteStrength = Math.Clamp(remotePercent / 100f, 0f, 1f); changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Text("How strong (of the max intensity).");
        ImGui.Spacing();
        ImGui.TextDisabled("Only what's done to you or by you - nobody else's. Nothing leaves this PC.");
        return changed;
    }
}
