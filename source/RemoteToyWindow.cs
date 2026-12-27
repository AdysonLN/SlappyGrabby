using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using static GrabbySlappy.ToyRemote;

namespace GrabbySlappy;

/// <summary>Window and phone-screen overlay for configuring wearable toys, answering remote invites, and controlling levels.</summary>
internal sealed class RemoteToyWindow : Window {
    private readonly ToyRemote toys;
    private readonly Settings config;
    private readonly Consents consents;
    private readonly Dictionary<string, RemotePlayer> remotes;
    private readonly Func<nint, string> nameOf;
    private readonly Func<(Vector3 At, Quaternion Turn, float Size)?> phoneAt;
    private readonly Action save;
    private readonly Action<string> prompt;
    private (int Kind, Vector3 Colour)? remoteColourDraft;   // (My toys: a colour being picked - put on when let go)

    private static readonly string[] RemoteToyNames = { "Vibrator", "Butt plug", "Penis ring", "Nipple clamps" };
    private static readonly string[] RemoteSlotNames = { "Head", "Body", "Hands", "Legs", "Feet", "Earrings", "Necklace", "Bracelets", "Right ring", "Left ring" };
    private static readonly string[] RemoteSpotNames = { "Pussy", "Butthole" };
    private static readonly string[][] RemotePositionNames = {
        new[] { "Left / right", "Up / down", "Deeper" }, new[] { "Left / right", "Up / down", "Deeper" },
        new[] { "Left / right", "Up / down", "Along the shaft" }, new[] { "Wider", "Up / down", "Out" },
    };

    internal RemoteToyWindow(ToyRemote toys, Settings config, Consents consents, Dictionary<string, RemotePlayer> remotes,
        Func<nint, string> nameOf, Func<(Vector3 At, Quaternion Turn, float Size)?> phoneAt, Action save)
        : base("Toy remote###GrabbySlappyRemoteToy", ImGuiWindowFlags.NoCollapse) {
        this.toys = toys;
        this.config = config;
        this.consents = consents;
        this.remotes = remotes;
        this.nameOf = nameOf;
        this.phoneAt = phoneAt;
        this.save = save;
        prompt = DrawRemoteToyPrompt;
        Size = new Vector2(400, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(320, 200), MaximumSize = new Vector2(4000, 4000) };
    }

    public override void OnClose() { toys.Close(); FlushChanges(); }

    // (a slider being dragged: saved once it's let go of - not on every frame of it)
    private bool savePending;
    public override void Draw() {
        savePending |= DrawRemoteToyWindow();
        if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) FlushChanges();
    }

    internal void FlushChanges() {
        if(!savePending) return;
        savePending = false;
        save();
    }

    /// <summary>/slappy remote [stop]: the remote's window - stop: your remote off.</summary>
    internal void RemoteToyCommand(string arg) {
        if(arg.Equals("stop", StringComparison.OrdinalIgnoreCase)) { toys.Stop("stopped."); return; }
        IsOpen = true;
    }

    internal void UpdateRemoteToys() => toys.UpdateRemoteToys(IsOpen, prompt);

    private void DrawRemoteToyPrompt(string uid) {
        if(!remotes.TryGetValue(uid, out var remote) || remote.Owner == 0) return;
        if(PassedOut.Me || consents.DeclinesDps) { consents.RemoteToyEndFor(uid); return; }
        var name = nameOf(remote.Owner);
        var none = !Array.Exists(toys.MyRemoteGear(), g => g.On);
        var answer = consents.ConsentPrompt("remotetoy", remote, name, none ? "wants the remote for your toys (you have none set up: /slappy remote, My toys)." : "wants the remote for your toys.", extra: AlwaysIsDps);
        consents.RecordConsent(ConsentKind.RemoteToy, answer, uid, name);
        if(answer is ConsentChoice.Always or ConsentChoice.Once) Say($"[Slappy & Grabby] {name} has the remote for your toys. /slappy remote, My toys: Stop ends it.");
    }

    // ---------------------------------------------------------------- the phone's screen

    /// <summary>(Your screen) the remote on your phone's screen, in your hand - the toys' levels on it.</summary>
    private unsafe bool PhoneBehindBody(Vector3 camera, Vector3 phoneAt) {
        if(SelfActor() is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var pose = Pose(me.Address, out _);
        if(pose == null) return false;
        var body = HandBody(me.Address);
        var line = phoneAt - camera;
        var length = line.Length();
        if(length < 1e-4f) return false;
        var way = line / length;
        foreach(var (bone, wide) in new[] { ("j_sebo_b", 0.15f), ("j_sebo_c", 0.15f), ("j_kubi", 0.09f), ("j_kao", 0.11f) }) {
            if(!Read(pose, BoneIndex(body, pose, bone), out var model, out _)) continue;
            var at = rootAt + Vector3.Transform(model * rootScale, rootTurn);
            var along = Vector3.Dot(at - camera, way);
            if(along > 0 && along < length - 0.03f && Vector3.Distance(camera + way * along, at) < wide * rootScale.Y) return true;
        }
        return false;
    }

    private void DrawRemotePhone() {
        if(!toys.On || phoneAt() is not { } phone || !CameraPosition(out var camera)) return;
        var normal = Vector3.Transform(Vector3.UnitY, phone.Turn);
        if(Vector3.Dot(normal, camera - phone.At) <= 0) return;   // (its back to you)
        if(PhoneBehindBody(camera, phone.At)) return;   // (you behind them: the screen faces them, not through them to you)
        Vector3 W(float x, float z) => phone.At + Vector3.Transform(new Vector3(x, 0.0062f, z) * phone.Size, phone.Turn);
        const float hx = 0.034f, hz = 0.070f;
        if(!GameGui.WorldToScreen(W(-hx, hz), out var p0) || !GameGui.WorldToScreen(W(hx, hz), out var p1) ||
           !GameGui.WorldToScreen(W(hx, -hz), out var p2) || !GameGui.WorldToScreen(W(-hx, -hz), out var p3)) return;
        var draw = ImGui.GetBackgroundDrawList();
        Vector2 P(float u, float v) => Vector2.Lerp(Vector2.Lerp(p0, p1, u), Vector2.Lerp(p3, p2, u), v);
        draw.AddQuadFilled(p0, p1, p2, p3, ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.05f, 0.09f, 0.96f)));
        var connected = toys.Connected;
        var pink = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.35f, 0.7f, 1f));
        var dim = ImGui.ColorConvertFloat4ToU32(new Vector4(0.35f, 0.2f, 0.3f, 1f));
        var run = toys.TargetRun();
        // (a bar a toy, filling with how strong it is now)
        var shown = new List<int>();
        if(run != null) for(var i = 0; i < RemoteToyCount; i++) if(run.Gear[i] is { On: true }) shown.Add(i);
        for(var n = 0; n < shown.Count; n++) {
            var i = shown[n];
            float v0 = 0.30f + n * 0.14f, v1 = v0 + 0.08f;
            draw.AddQuadFilled(P(0.12f, v0), P(0.88f, v0), P(0.88f, v1), P(0.12f, v1), dim);
            var fill = 0.12f + 0.76f * Math.Clamp(run!.Felt[i], 0f, 1f);
            if(run.Felt[i] > 0.01f) draw.AddQuadFilled(P(0.12f, v0), P(fill, v0), P(fill, v1), P(0.12f, v1), pink);
        }
        // (the big button: lit while it's held)
        var lit = toys.Burst ? pink : dim;
        var c = P(0.5f, 0.86f);
        var r0 = Vector2.Distance(P(0.3f, 0.86f), P(0.7f, 0.86f)) * 0.5f;
        if(r0 > 2f) draw.AddCircleFilled(c, r0, lit, 24);
        var top = P(0.5f, 0.12f);
        if(Vector2.Distance(p0, p3) > 90f) {
            var label = connected ? RemotePatternNames[Math.Clamp(toys.Pattern, 0, RemotePatternNames.Length - 1)] : "asking...";
            draw.AddText(top - ImGui.CalcTextSize(label) / 2, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.85f, 0.95f, 1f)), label);
        }
    }

    // ---------------------------------------------------------------- the window

    private bool DrawRemoteToyWindow() {
        var changed = false;
        if(!ImGui.BeginTabBar("##remotetoytabs")) return false;
        if(ImGui.BeginTabItem("Remote##remotetab")) { changed |= DrawRemoteTab(); ImGui.EndTabItem(); }
        if(ImGui.BeginTabItem("My toys##remotemine")) { changed |= DrawMyToysTab(); ImGui.EndTabItem(); }
        ImGui.EndTabBar();
        return changed;
    }

    private bool DrawRemoteTab() {
        var changed = false;
        var scale = UiScale;
        ImGui.Spacing();
        if(toys.Current() is not { } current) {
            ImGui.TextWrapped("Buzz a pair's toys from your phone. Target them (a pair - or your test copy); nobody targeted: your own toys, to try it. They're asked first, as for a DPS.");
            ImGui.Spacing();
            var (who, label) = toys.RemoteTargetNow();
            ImGui.BeginDisabled(who == 0);
            if(ImGui.Button($"Connect to {label}##remoteconnect", new Vector2(-1, ImGui.GetFrameHeight() * 1.4f))) toys.RemoteStart();
            ImGui.EndDisabled();
        } else {
            var (connected, name, gear) = current;
            if(connected) ImGui.TextColored(new Vector4(0.45f, 0.9f, 0.45f, 1f), $"On {name}");
            else ImGui.TextUnformatted($"Asking {name}...");
            var have = Enumerable.Range(0, RemoteToyCount).Where(i => gear[i] is { On: true }).ToList();
            ImGui.TextDisabled(have.Count == 0 ? "No toys set up." : string.Join(", ", have.Select(i => RemoteToyLabel(i, gear[i]!))));
            ImGui.Spacing();
            ImGui.BeginDisabled(!connected);
            ImGui.SetNextItemWidth(160 * scale);
            var pattern = toys.Pattern;
            if(ImGui.Combo("Pattern##remotepattern", ref pattern, RemotePatternNames, RemotePatternNames.Length)) toys.Pattern = pattern;
            ImGui.SetNextItemWidth(160 * scale);
            var speed = toys.Speed * 100f;
            if(ImGui.SliderFloat("Speed##remotespeed", ref speed, 25f, 300f, "%.0f%%")) toys.Speed = Math.Clamp(speed / 100f, 0.25f, 3f);
            var linked = toys.Linked;
            if(UiToggle("All toys together##remotelinked", ref linked)) toys.Linked = linked;
            if(linked) {
                ImGui.SetNextItemWidth(-1);
                var all = toys.Master * 100f;
                if(ImGui.SliderFloat("##remotemaster", ref all, 0f, 100f, "Strength %.0f%%")) toys.Master = Math.Clamp(all / 100f, 0f, 1f);
            } else
                foreach(var i in have) {
                    ImGui.SetNextItemWidth(-1);
                    var level = toys.Level(i) * 100f;
                    if(ImGui.SliderFloat($"##remotelevel{i}", ref level, 0f, 100f, $"{RemoteToyNames[i]} %.0f%%")) toys.SetLevel(i, Math.Clamp(level / 100f, 0f, 1f));
                }
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.75f, 0.2f, 0.5f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.85f, 0.28f, 0.6f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(1f, 0.35f, 0.7f, 1f));
            ImGui.Button("Hold to buzz##remoteburst", new Vector2(-1, ImGui.GetFrameHeight() * 2f));
            toys.HoldButton(connected && ImGui.IsItemActive());
            ImGui.PopStyleColor(3);
            if(ImGui.IsItemHovered()) PluginTip.Text("Every toy at full while it's held.");
            if(ImGui.Button("All off##remotealloff")) toys.AllOff();
            ImGui.EndDisabled();
            ImGui.SameLine();
            if(ImGui.Button("Disconnect##remotestop")) toys.Stop("stopped.");
        }
        ImGui.Spacing();
        ImGui.Separator();
        changed |= UiToggle("The phone in my hand while it's on##remotephone", ref config.RemoteToyPhone);
        if(ImGui.IsItemHovered()) PluginTip.Text("Your phone comes out with the remote on it (pairs see it in your hand) and goes away after.");
        return changed;
    }

    private static string RemoteToyLabel(int kind, RemoteToyGear g) =>
        (kind == RemoteVibe ? $"{RemoteToyNames[kind]} ({RemoteSpotNames[Math.Clamp(g.Spot, 0, 1)].ToLowerInvariant()})" : RemoteToyNames[kind]) + (g.Own ? " - own item" : string.Empty);

    private bool DrawMyToysTab() {
        var changed = false;
        var scale = UiScale;
        ImGui.Spacing();
        ImGui.TextWrapped("Your toys a pair's remote buzzes - Slappy's own, or something you wear standing in for one. Pairs are asked first, as for a DPS.");
        ImGui.Spacing();
        var gear = toys.MyRemoteGear();
        for(var i = 0; i < RemoteToyCount; i++) {
            var g = gear[i];
            changed |= UiToggle($"{RemoteToyNames[i]}##remoteon{i}", ref g.On);
            if(!g.On) continue;
            ImGui.Indent();
            var own = g.Own ? 1 : 0;
            if(ImGui.RadioButton($"Slappy's##remoteslappy{i}", own == 0)) { g.Own = false; changed = true; }
            ImGui.SameLine();
            if(ImGui.RadioButton($"My own item##remoteown{i}", own == 1)) { g.Own = true; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Something you wear (a mod) is this toy: the remote buzzes it and you react to it as to this one.\nIt shakes on its own bones if its model has any - otherwise it moves with your body.");
            if(g.Own) {
                ImGui.SetNextItemWidth(160 * scale);
                var slot = Math.Clamp(g.Slot, 0, RemoteSlotNames.Length - 1);
                if(ImGui.Combo($"Worn in##remoteslot{i}", ref slot, RemoteSlotNames, RemoteSlotNames.Length)) { g.Slot = slot; changed = true; }
            } else {
                ImGui.SetNextItemWidth(160 * scale);
                var size = Math.Clamp(g.Size, 0.3f, 3f) * 100f;
                if(ImGui.SliderFloat($"Size##remotesize{i}", ref size, 30f, 300f, "%.0f%%")) { g.Size = Math.Clamp(size / 100f, 0.3f, 3f); changed = true; }
                ImGui.SameLine();
                // (put on once you let go - each colour's a new stand-in made, for you and every pair)
                var colour = remoteColourDraft is { } d && d.Kind == i ? d.Colour : g.Color;
                if(ImGui.ColorEdit3($"##remotecolour{i}", ref colour, ImGuiColorEditFlags.NoInputs)) remoteColourDraft = (i, colour);
                if(ImGui.TreeNode($"Position##remotepos{i}")) {
                    var names = RemotePositionNames[i];
                    var o = g.Offset * 100f;
                    float zLow = i == RemoteRing ? -3f : -4f, zHigh = i == RemoteRing ? 10f : 4f;
                    ImGui.SetNextItemWidth(160 * scale);
                    if(ImGui.SliderFloat($"{names[0]}##remoteox{i}", ref o.X, -4f, 4f, "%.1f cm")) { g.Offset.X = o.X / 100f; changed = true; }
                    ImGui.SetNextItemWidth(160 * scale);
                    if(ImGui.SliderFloat($"{names[1]}##remoteoy{i}", ref o.Y, -4f, 4f, "%.1f cm")) { g.Offset.Y = o.Y / 100f; changed = true; }
                    ImGui.SetNextItemWidth(160 * scale);
                    if(ImGui.SliderFloat($"{names[2]}##remoteoz{i}", ref o.Z, zLow, zHigh, "%.1f cm")) { g.Offset.Z = o.Z / 100f; changed = true; }
                    var spin = g.Spin;
                    ImGui.SetNextItemWidth(160 * scale);
                    if(ImGui.SliderFloat($"Turn##remotespin{i}", ref spin, -180f, 180f, "%.0f deg")) { g.Spin = spin; changed = true; }
                    if(ImGui.Button($"Reset##remoteposreset{i}")) { g.Offset = Vector3.Zero; g.Spin = 0f; changed = true; }
                    ImGui.TreePop();
                }
            }
            if(i == RemoteVibe) {
                ImGui.SetNextItemWidth(160 * scale);
                var spot = Math.Clamp(g.Spot, 0, 1);
                if(ImGui.Combo($"In my##remotespot{i}", ref spot, RemoteSpotNames, RemoteSpotNames.Length)) { g.Spot = spot; changed = true; }
                if(!g.Own) {
                    ImGui.SetNextItemWidth(160 * scale);
                    var depth = Math.Clamp(g.Depth, 0f, 1f) * 100f;
                    if(ImGui.SliderFloat($"How deep##remotedepth{i}", ref depth, 0f, 100f, "%.0f%%")) { g.Depth = Math.Clamp(depth / 100f, 0f, 1f); changed = true; }
                }
            }
            ImGui.Unindent();
        }
        if(remoteColourDraft is { } draft && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
            remoteColourDraft = null;
            gear[draft.Kind].Color = draft.Colour;
            changed = true;
        }
        ImGui.Spacing();
        var preview = toys.Preview;
        if(UiToggle("Show them on me##remotepreview", ref preview)) toys.Preview = preview;
        if(ImGui.IsItemHovered()) PluginTip.Text("Your toys on you as pairs would see them - nothing buzzing. Your screen only.");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextDisabled("When they buzz");
        changed |= UiToggle("A hand goes to it when it's strong##remotehands", ref config.RemoteToyHands);
        changed |= UiToggle("My body trembles##remoteshake", ref config.RemoteToyShake);
        if(config.RemoteToyShake) {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(120 * scale);
            var shake = Math.Clamp(config.RemoteToyShakeStrength, 0f, 3f) * 100f;
            if(ImGui.SliderFloat("##remoteshakestrength", ref shake, 0f, 300f, "%.0f%%")) { config.RemoteToyShakeStrength = Math.Clamp(shake / 100f, 0f, 3f); changed = true; }
        }
        ImGui.TextDisabled("Your face, moans and real toys (the Toys tab's Remote row) go by their own settings.");
        // (who has your remote now - and ending it)
        using var lent = Spare.List(out List<string> drivers);
        toys.Drivers(Presence.MyIdent(), drivers);
        foreach(var uid in drivers) {
            if(!consents.RemoteToyAccepted(uid) || !remotes.TryGetValue(uid, out var r) || r.Owner == 0) continue;
            ImGui.Spacing();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(new Vector4(1f, 0.5f, 0.8f, 1f), $"{nameOf(r.Owner)} has your remote");
            ImGui.SameLine();
            if(ImGui.Button($"Stop##remoteend{uid}")) consents.RemoteToyEndFor(uid);
        }
        return changed;
    }
}
