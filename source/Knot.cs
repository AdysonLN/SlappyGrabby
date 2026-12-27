using System;
using System.Collections.Generic;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// A knot on the shaft (its owner's setting - sent to pairs): this far from the base. Reaching the opening it's held there
// - the shaft before it squeezing up, only creeping on - until it's pushed past by as much as set, then it pops in, all at
// once. Pulled back out past it: out again.
internal sealed class Knots(ActorSettings whose) {
    private sealed class KnotHold { public bool In; public float Hold; }
    private readonly Dictionary<(nint From, nint On), KnotHold> knots = ByAddress.Map<(nint From, nint On), KnotHold>(k => k.From, k => k.On);
    private const float KnotPopSeconds = 0.12f;   // (the pop: this quick)
    private const float KnotCreep = 0.25f;        // (held: it still goes on this much of what it's pushed)

    private (bool On, float At, float Give) KnotSettingsOf(nint shaft) {
        if(whose.Mine(shaft)) {
            var config = whose.Yours();
            return (config.KnotOn, config.KnotAtCm, config.KnotGiveCm);
        }
        return whose.StyleOf(shaft)?.Soft.Knot ?? (false, 0f, 0f);
    }

    internal static string KnotState(Settings config) => !config.DpsOn || SelfLalafell || !config.KnotOn ? string.Empty :
        FormattableString.Invariant($",\"kn\":[{Math.Clamp(config.KnotAtCm, 0f, 40f):0.#},{Math.Clamp(config.KnotGiveCm, 0.5f, 10f):0.#}]");

    internal static void ReceiveKnot(RemotePlayer remote, JsonElement d) {
        remote.Soft.Knot = null;
        if(!d.TryGetProperty("kn", out var k) || k.ValueKind != JsonValueKind.Array || k.GetArrayLength() != 2) return;
        if(k[0].ValueKind != JsonValueKind.Number || !k[0].TryGetSingle(out var at) || !float.IsFinite(at) ||
           k[1].ValueKind != JsonValueKind.Number || !k[1].TryGetSingle(out var give) || !float.IsFinite(give)) return;
        remote.Soft.Knot = (true, Math.Clamp(at, 0f, 40f), Math.Clamp(give, 0.5f, 10f));
    }

    /// <summary>A shaft's knot this frame (its body's own space): where along it, how much it's held at the opening (0 to
    /// 1), and how far on it's crept while held. None: 0s.</summary>
    internal (float At, float Hold, float Creep) DpsKnot(nint from, nint on, float far, float size, float weight) {
        var (enabled, atCm, giveCm) = KnotSettingsOf(from);
        if(!enabled || atCm <= 0.05f || weight < 0.3f) { knots.Remove((from, on)); return (0f, 0f, 0f); }
        if(!knots.TryGetValue((from, on), out var s)) {
            ByAddress.MakeRoom(knots, 32, (from, on));
            // (already past it when it starts: in)
            knots[(from, on)] = s = new KnotHold { In = far < atCm / 100f / size };
        }
        var at = atCm / 100f / size;
        var give = Math.Clamp(giveCm, 0.5f, 10f) / 100f / size;
        if(!s.In && far < at - give) s.In = true;                 // (pushed past the hold: in it goes)
        else if(s.In && far > at + 0.01f / size) s.In = false;      // (pulled back out past it)
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        s.Hold = !s.In && far < at ? 1f : MathF.Max(0f, s.Hold - dt / KnotPopSeconds);
        return (at, s.Hold, Math.Clamp(at - far, 0f, give) * KnotCreep);
    }
}

/// <summary>Draws the experimental knot toggle, position, and pop-in resistance sliders in the DPS window.</summary>
internal static class KnotRows {
    /// <summary>The DPS window's Knot section.</summary>
    internal static bool DrawKnot(Settings config) {
        var changed = false;
        var scale = UiScale;
        changed |= UiToggle("Knot##knot", ref config.KnotOn);
        if(ImGui.IsItemHovered()) PluginTip.Text("On your shaft: at the opening it's held a moment - then it pops in.\nPairs see it on yours.");
        changed |= ResetIcon(config, nameof(Settings.KnotOn));
        ImGui.SameLine();
        ImGui.TextColored(new System.Numerics.Vector4(1f, 0.25f, 0.25f, 1f), "(Experimental)");
        if(!config.KnotOn) ImGui.BeginDisabled();
        ImGui.SetNextItemWidth(160 * scale);
        changed |= ImGui.SliderFloat("From the base##knotat", ref config.KnotAtCm, 0f, 40f, "%.1f cm");
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Where the knot is on the shaft.");
        changed |= ResetIcon(config, nameof(Settings.KnotAtCm));
        ImGui.SetNextItemWidth(160 * scale);
        changed |= ImGui.SliderFloat("Pops in after##knotgive", ref config.KnotGiveCm, 0.5f, 10f, "%.1f cm");
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("How much further it's pushed, held at the opening, before it pops in - more: a longer squeeze.");
        changed |= ResetIcon(config, nameof(Settings.KnotGiveCm));
        if(!config.KnotOn) ImGui.EndDisabled();
        return changed;
    }
}
