using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>The actor presets: yours, kept in the settings, those of Plappy and Instant Edit, and what one can be made of.</summary>
internal sealed class ActorPresets(Settings settings, Action save) {
    private sealed class PresetFile { public List<ActorPreset>? Presets { get; set; } }

    private readonly ActorPenumbra penumbra = new();
    private readonly ActorGlamourer glamourer = new();
    private readonly ActorCustomize customize = new();

    internal IReadOnlyList<ActorPreset> Mine => settings.ActorPresets;

    /// <summary>Why a name can't be a preset's, or null: it has to be shaped like a player's (Penumbra tells actors apart
    /// by it), and not yours or another preset's.</summary>
    internal string? Problem(string name, Guid self) {
        var trimmed = name.Trim();
        if(Objects.LocalPlayer is { } you && string.Equals(trimmed, you.Name.TextValue, StringComparison.OrdinalIgnoreCase)) return "Use a name other than your character's.";
        if(settings.ActorPresets.Any(p => p.Id != self && string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase))) return "Another preset has this name.";
        return PlayerShaped(trimmed) ? null : "Use a first and last name, like a player's.";
    }

    private static bool PlayerShaped(string name) {
        static bool Part(string part) {
            if(part.Length is < 2 or > 15 || part[0] is < 'A' or > 'Z') return false;
            for(var i = 1; i < part.Length; i++) {
                if(part[i] is not (>= 'a' and <= 'z' or '\'' or '-')) return false;
                if((part[i - 1], part[i]) is ('-', '-') or ('-', '\'') or ('\'', '-')) return false;
            }
            return true;
        }
        return name.Length <= 21 && name.Split(' ') is [var first, var last] && Part(first) && Part(last);
    }

    /// <summary>Plappy's and Instant Edit's, as their files have them now - but none under a name one of yours has.</summary>
    internal List<(string From, ActorPreset Preset)> OfOthers() {
        var found = new List<(string, ActorPreset)>();
        foreach(var (folder, from) in new[] { ("Plappy", "Plappy"), ("InstantEdit", "Instant Edit") }) {
            try {
                var path = Path.Combine(Interface.ConfigDirectory.Parent!.FullName, folder, "partner-presets.json");
                if(!File.Exists(path)) continue;
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                foreach(var preset in JsonSerializer.Deserialize<PresetFile>(file)?.Presets ?? new())
                    if(preset is { Name: not null } && PlayerShaped(preset.Name) && !settings.ActorPresets.Any(p => string.Equals(p.Name, preset.Name, StringComparison.OrdinalIgnoreCase))
                        && !found.Any(f => string.Equals(f.Item2.Name, preset.Name, StringComparison.OrdinalIgnoreCase)))
                        found.Add((from, preset));
            } catch(Exception ex) { Log.Warning($"[actor] {new OurText(from)}'s presets couldn't be read: {ex}"); }
        }
        return found;
    }

    /// <summary>Penumbra's collections, Glamourer's designs and Customize+'s profiles, each by name. Empty: it couldn't say.</summary>
    internal (List<(Guid Id, string Name)> Collections, List<(Guid Id, string Name)> Designs, List<(Guid Id, string Name)> Profiles) Choices() {
        static List<(Guid, string)> Sorted(IEnumerable<(Guid, string)> all) => all.OrderBy(a => a.Item2, StringComparer.OrdinalIgnoreCase).ToList();
        List<(Guid, string)> collections = new(), designs = new(), profiles = new();
        try { collections = Sorted(penumbra.Collections().Select(p => (p.Key, p.Value))); }
        catch(Exception ex) { Log.Warning($"[actor] Penumbra's collections couldn't be listed: {ex}"); }
        try { designs = Sorted(glamourer.Designs().Select(p => (p.Key, p.Value))); }
        catch(Exception ex) { Log.Warning($"[actor] Glamourer's designs couldn't be listed: {ex}"); }
        try { profiles = Sorted(customize.Profiles()); }
        catch(Exception ex) { Log.Warning($"[actor] Customize+'s profiles couldn't be listed: {ex}"); }
        return (collections, designs, profiles);
    }

    /// <summary>A profile's own text - none: it's gone, or Customize+ didn't say.</summary>
    internal string ProfileText(ActorLink? profile) {
        if(profile == null) return string.Empty;
        try { return customize.Text(profile.Id); }
        catch(Exception ex) { Log.Warning($"[actor] Customize+: {ex}"); return string.Empty; }
    }

    /// <summary>One of yours added, or put in place of the one it was changed from.</summary>
    internal void Keep(ActorPreset preset) {
        var at = settings.ActorPresets.FindIndex(p => p.Id == preset.Id);
        if(at >= 0) settings.ActorPresets[at] = preset;
        else settings.ActorPresets.Add(preset);
        save();
    }

    internal void Delete(ActorPreset preset) {
        settings.ActorPresets.Remove(preset);
        save();
    }

    /// <summary>One of another plugin's, made yours.</summary>
    internal void CopyIn(ActorPreset theirs) {
        var mine = theirs.Copy();
        mine.Id = Guid.NewGuid();   // (copied again after a rename: two of yours, not one)
        settings.ActorPresets.Add(mine);
        save();
    }
}
