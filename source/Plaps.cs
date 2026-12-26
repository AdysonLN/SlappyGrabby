using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The sound of a DPS impact: one of a set of takes, at random each time, played at the opening - the one being entered's:
// their set, their loudness, or none if their tick's off (a pair's sent; anyone else's: yours).
public sealed partial class Plugin {
    // (the sticky set is the default now; the old default kept as Silky, put last so everyone's picks and a pair's sent number stay the same)
    internal static readonly string[] PlapNames = { "Default Plaps", "Thick Plaps", "Hard Plaps", "Sloppy Plaps", "Sexy Plaps", "Hyper Plaps", "Knot Plap", "Silky Plaps" };
    private static readonly string[] PlapFamilies = { "plap_sticky", "plap_thick", "plap_hard", "plap_sloppy", "plap_sexy", "plap_hyper", "plap_knot", "plap_default" };
    private readonly Dictionary<string, int> plapTakes = new();
    private int plapLast = -1;

    /// <summary>Whose impact sound: the one being entered's - yours on you, a pair's as they sent it, anyone else's yours.</summary>
    private (bool On, int Sound, float Boost, bool Echo) PlapSettingsOf(nint receiver) {
        if(MineFor(receiver)) return (config.PlapOn, config.PlapSound, config.PlapBoost, config.RoomEcho);
        return StyleFor(receiver)?.Plap ?? (config.PlapOn, config.PlapSound, config.PlapBoost, config.RoomEcho);
    }

    private string PlapState(Settings config) => !config.DpsOn || SelfLalafell ? string.Empty :
        FormattableString.Invariant($",\"pl\":[{(config.PlapOn ? 1 : 0)},{Math.Clamp(config.PlapSound, 0, PlapFamilies.Length - 1)},{Math.Clamp(config.PlapBoost, 0f, 2f):0.##},{(config.RoomEcho ? 1 : 0)}]");

    internal static void ReceivePlap(RemotePlayer remote, System.Text.Json.JsonElement d) {
        remote.Plap = null;
        if(!d.TryGetProperty("pl", out var p) || p.ValueKind != System.Text.Json.JsonValueKind.Array || p.GetArrayLength() is not (3 or 4)) return;
        if(p[0].ValueKind != System.Text.Json.JsonValueKind.Number || !p[0].TryGetInt32(out var on) ||
           p[1].ValueKind != System.Text.Json.JsonValueKind.Number || !p[1].TryGetInt32(out var sound) ||
           p[2].ValueKind != System.Text.Json.JsonValueKind.Number || !p[2].TryGetSingle(out var boost) || !float.IsFinite(boost)) return;
        var echo = p.GetArrayLength() == 4 && p[3].ValueKind == System.Text.Json.JsonValueKind.Number && p[3].TryGetInt32(out var e) && e != 0;
        remote.Plap = (on != 0, Math.Clamp(sound, 0, PlapFamilies.Length - 1), Math.Clamp(boost, 0f, 2f), echo);
    }

    /// <summary>How many takes a set has (its _1 .. _N in the dll).</summary>
    private int PlapTakes(string family) {
        if(plapTakes.TryGetValue(family, out var known)) return known;
        var names = new HashSet<string>(typeof(Plugin).Assembly.GetManifestResourceNames());
        var count = 0;
        while(names.Contains($"GrabbySlappy.Sounds.{family}_{count + 1}.wav")) count++;
        return plapTakes[family] = count;
    }

    /// <summary>One of yours as it's set, where you stand (the dev window's Sound FX tab).</summary>
    private void PlapDemo() {
        if(SelfActor() is not { } me) return;
        var family = PlapFamilies[Math.Clamp(config.PlapSound, 0, PlapFamilies.Length - 1)];
        var takes = PlapTakes(family);
        if(takes > 0) soundPlayer.PlayOf(family, takes, me.Position, 2f * Math.Clamp(config.PlapBoost, 0f, 2f), fx: true);
    }

    /// <summary>An impact's sound, as loud as the two came together (a take other than the last one).</summary>
    private void PlayPlap(nint receiver, Vector3 at, float speed) {
        var (on, sound, boost, echo) = PlapSettingsOf(receiver);
        if(!on || !soundPlayer.DpsHeard(receiver)) return;
        var pick = Math.Clamp(sound, 0, PlapFamilies.Length - 1);
        var family = PlapFamilies[pick];
        var takes = PlapTakes(family);
        if(takes == 0) return;
        var take = random.Next(1, takes + 1);
        if(takes > 1 && take == plapLast) take = take % takes + 1;
        plapLast = take;
        soundPlayer.Play($"{family}_{take}", at, Math.Clamp(0.55f + speed * 0.45f, 0.55f, 1.1f) * 2f * Math.Clamp(boost, 0f, 2f), fx: echo, source: receiver, far: HeardWithin(mainConfig.PlapFar, 16f));
    }
}
