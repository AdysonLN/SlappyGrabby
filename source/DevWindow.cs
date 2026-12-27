using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using static GrabbySlappy.DevRows;

namespace GrabbySlappy;

/// <summary>Whether the dev key's in, and what goes by it.</summary>
internal sealed class DevKey(Settings config) {
    // the dev's character - kept only as a hash of its name and world (no names in the code)
    private const string DevHash = "6276613745d049785df27a13440144f54e7c2016f48c49259e1de28d51478cbe";
    private bool? isDev;
    private string isDevFor = string.Empty;

    /// <summary>(Test) unsynced players count as pairs - only ever for the dev, whatever the setting says.</summary>
    internal bool StrangersTest => config.LeadStrangersTest && IsDev();

    /// <summary>The dev: whoever put the dev key in (/slappy devkey ...) - only its hash is here, nothing about who.</summary>
    internal bool IsDev() {
        var key = config.DevKey ?? string.Empty;
        if(isDev is { } known && isDevFor == key) return known;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("Slappy&Grabby|key:" + key))).ToLowerInvariant();
        isDevFor = key;
        isDev = key.Length > 0 && hash == DevHash;
        return isDev.Value;
    }

    /// <summary>The Tuning window: the dev's - in a Debug build anyone's, for whoever works on the plugin. (Only that window:
    /// what else the dev key opens stays with it.)</summary>
    internal bool TuningAllowed() {
#if DEBUG
        return true;
#else
        return IsDev();
#endif
    }
}

// Everything that isn't in the plain settings: grabbing, parts, feel, walking hand in hand, sync tuning, the server,
// the advanced numbers and the tuning window. Only for the dev's character - it closes for anyone else (the tuning window: not
// in a Debug build).
internal sealed class DevWindow : Window {
    private readonly DevKey devKey;
    private readonly Lazy<DevPanel> panel;

    public DevWindow(DevKey devKey, Lazy<DevPanel> panel) : base("Slappy & Grabby - Dev###GrabbySlappyDev") {
        this.devKey = devKey;
        this.panel = panel;
        Size = new Vector2(460, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <summary>Every frame: closed for anyone else.</summary>
    internal void CloseForOthers() { if(IsOpen && !devKey.IsDev()) IsOpen = false; }

    public override bool DrawConditions() => devKey.IsDev();
    public override void Draw() => panel.Value.Draw();
}

/// <summary>What's in the dev window: its tabs. A feature's own tab is a class of its own, in a file beside the feature.</summary>
internal sealed class DevPanel(Settings config, OnlineCount onlineCount, SyncToolbar syncToolbar, Plaps plaps, Springs springs, Window tuningWindow,
    TestCopyPage testCopy, LeashDevPage leash, PhoneDevPage phone, SignsDevPage signs, DevDistance distance, Action save) {
    internal void Draw() {
        var changed = false;
        DrawOnlineCount();
        if(ImGui.BeginTabBar("##devtabs")) {
            if(ImGui.BeginTabItem("Grab")) { changed |= Grab(config); ImGui.EndTabItem(); }
            if(ImGui.BeginTabItem("Parts")) { changed |= Parts(config); ImGui.EndTabItem(); }
            if(ImGui.BeginTabItem("Walking")) { changed |= Walking(config); ImGui.EndTabItem(); }
            if(ImGui.BeginTabItem("Leash")) { changed |= leash.Draw(); ImGui.EndTabItem(); }
            if(ImGui.BeginTabItem("Phone")) { changed |= phone.Draw(); ImGui.EndTabItem(); }
            if(ImGui.BeginTabItem("Signs")) { changed |= signs.Draw(); ImGui.EndTabItem(); }
            if(ImGui.BeginTabItem("Sync")) { changed |= syncToolbar.DrawSyncDevSettings(); ImGui.EndTabItem(); }
            if(ImGui.BeginTabItem("Sound FX")) { changed |= SoundFx.Draw(config, plaps.Demo); ImGui.EndTabItem(); }
            if(ImGui.BeginTabItem("Distance")) { distance.Draw(); ImGui.EndTabItem(); }
            if(ImGui.BeginTabItem("Advanced")) { changed |= Advanced(config); ImGui.EndTabItem(); }
            ImGui.EndTabBar();
        }
        distance.DrawRing();
        if(changed) save();
    }

    private void DrawOnlineCount() {
        onlineCount.KeepOnlineCount();
        ImGui.TextDisabled("Connected to sync:");
        ImGui.SameLine();
        ImGui.TextColored(new Vector4(0.5f, 1f, 0.5f, 1f), onlineCount.Text);
        ImGui.SameLine();
        if(ImGui.SmallButton("Refresh##online")) onlineCount.AskOnline();
        ImGui.Spacing();
    }

    private bool Grab(Settings config) {
        var changed = false;
        changed |= UiToggle("Pick parts on the body", ref config.MeshPick);
        if(ImGui.IsItemHovered()) PluginTip.Text("Grab / slap exactly where the mouse is on the body's real skin (read from the models)\n" +
            "instead of by circles. Circles still work where the skin isn't known.");
        if(config.MeshPick) {
            ImGui.Indent();
            ImGui.SetNextItemWidth(Width);
            changed |= ImGui.SliderFloat("Dot pick distance", ref config.PickDistance, 4f, 60f, "%.0f px");
            if(ImGui.IsItemHovered()) PluginTip.Text("How close the mouse has to be to a skin dot to grab it (pixels, default 48).");
            ImGui.Unindent();
        }
        changed |= UiToggle("Use the mesh's surface", ref config.SurfaceSkin);
        if(ImGui.IsItemHovered()) PluginTip.Text("Picking, a hand's landing and keeping the arm out of the body on the models' triangles\n" +
            "instead of the skin's dots.");
        if(YourSurfaceNote() is { Length: > 0 } surfaceNote) {
            ImGui.Indent();
            ImGui.TextWrapped(surfaceNote);
            ImGui.Unindent();
        }
        changed |= UiToggle("Show circles", ref config.ShowCircles);
        if(ImGui.IsItemHovered()) PluginTip.Text("Off: nothing is drawn, but you can still grab and slap the same spots.");
        changed |= UiToggle("Grab with hands", ref config.UseHands);
        if(ImGui.IsItemHovered()) PluginTip.Text("Holding a part makes your character grab it with a hand (both with the group key).\n" +
            "Too far for your arm: the normal grab instead.");
        if(config.UseHands) {
            changed |= UiToggle("...too far: walk over to them first", ref config.GrabApproach);
            if(ImGui.IsItemHovered()) PluginTip.Text("Grabbing someone out of your arm's reach (button held): you walk over to them and your hand takes hold.\nAny movement key of yours stops it.");
            changed |= UiToggle("Slap with hands", ref config.HandSlaps);
            changed |= UiToggle("Hand preview for grabs", ref config.ShowHandPreview);
            changed |= UiToggle("Hand preview for pose adjust", ref config.ShowPosePreview);
            changed |= ImGui.ColorEdit3("Preview colour", ref config.HandPreviewColor, ImGuiColorEditFlags.NoInputs);
            changed |= ImGui.ColorEdit3("Out of reach colour", ref config.HandPreviewFarColor, ImGuiColorEditFlags.NoInputs);
        }
        ImGui.Spacing();
        ImGui.TextDisabled("Who");
        changed |= UiToggle("Yourself", ref config.Self);
        ImGui.SameLine();
        changed |= UiToggle("Other characters", ref config.Others);
        ImGui.Spacing();
        ImGui.TextDisabled("Feel");
        ImGui.SetNextItemWidth(Width);
        changed |= Percent("Strength", ref config.Strength, 0.1f, 1.5f, "How hard slaps hit and how much grabs pull.");
        ImGui.SetNextItemWidth(Width);
        changed |= Percent("Pull limit", ref config.PullLimit, 0.2f, 2.5f, "How far a grab can stretch a part before it stops.");
        ImGui.SetNextItemWidth(Width);
        if(config.Bounce > 1f) { config.Bounce = 1f; changed = true; }
        changed |= Percent("Bounce speed", ref config.Bounce, 0.25f, 1f, "100%: quick, tight jiggle. Lower: slower, heavier wobble.");
        return changed;
    }

    private bool Parts(Settings config) {
        var changed = false;
        changed |= UiToggle("Butt", ref config.Butt);
        ImGui.SameLine();
        changed |= UiToggle("Breasts", ref config.Breasts);
        ImGui.SameLine();
        if(UiToggle("Vanilla Belly", ref config.Belly)) { if(config.Belly) config.RueBelly = false; changed = true; }
        ImGui.SameLine();
        if(UiToggle("Vanilla Thighs", ref config.Thighs)) { if(config.Thighs) config.ThighJiggleBones = false; changed = true; }
        changed |= UiToggle("Penis", ref config.Penis);
        ImGui.SameLine();
        changed |= UiToggle("Balls", ref config.Balls);
        ImGui.SameLine();
        changed |= UiToggle("Hair", ref config.Hair);
        ImGui.SameLine();
        changed |= UiToggle("Tail", ref config.Tail);
        if(ImGui.IsItemHovered()) PluginTip.Text("Only on someone whose tail is drawn (not one hidden by a mod).");
        if(Settings.LooseGrabOn) changed |= UiToggle("Ears", ref config.Ears);
        if(UiToggle("Rue belly", ref config.RueBelly)) { if(config.RueBelly) config.Belly = false; changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Text("The belly's own soft bones (iv_fukubu_phys) instead of the lower spine.");
        ImGui.SameLine();
        if(UiToggle("Thigh jiggle bones", ref config.ThighJiggleBones)) { if(config.ThighJiggleBones) config.Thighs = false; changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Text("The soft bones inside the thighs (iv_daitai_phys) instead of the thigh bone.");
        if(springs.MissingBones.Count > 0)
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.3f, 1f), "Not in the skeleton (can't move): " + string.Join(", ", springs.MissingBones));
        return changed;
    }

    private bool Walking(Settings config) {
        var changed = false;
        changed |= UiToggle("Walk hand in hand", ref config.LeadByHand);
        if(ImGui.IsItemHovered()) PluginTip.Text("Holding someone's hand and moving off: on your screen they come along beside you.");
        if(config.LeadByHand) {
            ImGui.Indent();
            changed |= UiToggle("Keep NPCs with you out of range", ref config.KeepNpcsInView);
            if(config.KeepNpcsInView) changed |= UiToggle("...and through teleports", ref config.NpcsThroughTeleports);
            changed |= UiToggle("Test: players who aren't synced count as pairs (your screen only)", ref config.LeadStrangersTest);
            if(ImGui.IsItemHovered()) PluginTip.Text("For testing without sync: you can grab, slap, lead and leash any player -\ntheir real character held and walked by us, like a pair. Only you see it - turn off before a release.");
            ImGui.Unindent();
        }
        ImGui.Spacing();
        ImGui.Separator();
        testCopy.Draw();
        return changed;
    }

    private bool Advanced(Settings config) {
        var changed = false;
        ImGui.SetNextItemWidth(Width);
        changed |= ImGui.SliderFloat("Reach", ref config.MaxDistance, 1.5f, 12f, "%.1f m");
        if(ImGui.IsItemHovered()) PluginTip.Text("How far the camera can be from a character (scaled by the character's size).");
        ImGui.SetNextItemWidth(Width);
        var ms = (int)MathF.Round(config.ClickTime * 1000);
        if(ImGui.SliderInt("Slap / grab time", ref ms, 80, 500, "%d ms")) { config.ClickTime = ms / 1000f; changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Sets the threshold between a tap and a hold.", ("Slap", "Tap LMB"), ("Grab", "Hold LMB"));
        ImGui.SetNextItemWidth(Width);
        var cm = ArmRun.HandDistanceLocked ? ArmRun.LockedHandDistance * 100 : config.HandDistance * 100;
        ImGui.BeginDisabled(ArmRun.HandDistanceLocked);
        if(ImGui.SliderFloat("Hand distance", ref cm, ArmRun.HandCloser * 100, ArmRun.HandFurther * 100, "%+.1f cm")) { config.HandDistance = cm / 100; changed = true; }
        ImGui.EndDisabled();
        ImGui.Spacing();
        if(UiToggle("Logging", ref config.DebugLog)) { LoggingOn = config.DebugLog; changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Text("Everything to the log (off: only errors). Anyone can turn it on with /slappy debug.");
        // (always clickable: greyed out with logging off, a ticked box couldn't be unticked)
        changed |= UiToggle("Perf timings", ref config.PerfLog);
        if(ImGui.IsItemHovered()) PluginTip.Text("The time each step takes per frame, logged every few seconds (only while Logging is on).");
        ImGui.Spacing();
        if(ImGui.Button("Tuning...")) tuningWindow.Toggle();
        if(ImGui.IsItemHovered()) PluginTip.Text("Every number of every part, to try values live (/slappy tuning).");
        return changed;
    }
}

/// <summary>The Distance tab, and the ring it draws while the window's open.</summary>
internal sealed class DevDistance(Puddles puddles) {
    private float devRing;   // (the ring round you - m, 0 none; not kept)

    /// <summary>A ring round you on the ground, this many metres out - to see how far a distance is. And a full
    /// puddle to drop under you.</summary>
    internal void Draw() {
        ImGui.TextDisabled("A ring on the ground round you, this far out (0: none).");
        ImGui.SetNextItemWidth(260);
        ImGui.SliderFloat("Distance##devring", ref devRing, 0f, 60f, "%.1f m");
        ImGui.TextDisabled("For reference: posing 16 m from the camera (5 m round you), fluid on pairs 4 m, jiggle 18 m.");
        ImGui.Spacing();
        if(ImGui.Button("Full-size puddle under me##devpuddle")) puddles.DevPuddle();
    }

    /// <summary>(Dev) The ring on the ground round you - while the Dev window's open.</summary>
    internal void DrawRing() {
        if(devRing <= 0.01f || SelfActor() is not { } self) return;
        var centre = self.Position;
        var draw = ImGui.GetForegroundDrawList();
        const int Steps = 96;
        Vector2? last = null;
        for(var i = 0; i <= Steps; i++) {
            var a = i / (float)Steps * MathF.PI * 2f;
            var at = centre + new Vector3(MathF.Cos(a) * devRing, 0.02f, MathF.Sin(a) * devRing);
            if(GameGui.WorldToScreen(at, out var p)) {
                if(last is { } l) draw.AddLine(l, p, 0xFF33DDFF, 2.5f);
                last = p;
            } else last = null;
        }
        if(GameGui.WorldToScreen(centre + new Vector3(devRing, 0.05f, 0), out var label))
            draw.AddText(label, 0xFF33DDFF, $"{devRing:0.0} m");
    }
}

/// <summary>What the dev window's tabs share.</summary>
internal static class DevRows {
    internal static float Width => ImGui.GetContentRegionAvail().X * 0.55f;

    internal static bool Percent(string label, ref float value, float min, float max, string tip) {
        var percent = (int)MathF.Round(value * 100);
        var changed = ImGui.SliderInt(label, ref percent, (int)(min * 100), (int)(max * 100), "%d%%");
        if(changed) value = percent / 100f;
        if(ImGui.IsItemHovered()) PluginTip.Text(tip);
        return changed;
    }
}
