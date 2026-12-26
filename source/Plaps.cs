using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

// The sound of a DPS impact: one of a set of takes, at random each time, played at the opening - the one being entered's:
// their set, their loudness, or none if their tick's off (a pair's sent; anyone else's: yours).
internal sealed class Plaps(ActorSettings whose, Sounds sounds) {
    // (the sticky set is the default now; the old default kept as Silky, put last so everyone's picks and a pair's sent number stay the same)
    internal static readonly string[] PlapNames = { "Default Plaps", "Thick Plaps", "Hard Plaps", "Sloppy Plaps", "Sexy Plaps", "Hyper Plaps", "Knot Plap", "Silky Plaps" };
    private static readonly string[] PlapFamilies = { "plap_sticky", "plap_thick", "plap_hard", "plap_sloppy", "plap_sexy", "plap_hyper", "plap_knot", "plap_default" };
    private readonly Dictionary<string, int> takesOf = new();
    private int last = -1;

    /// <summary>Whose impact sound: the one being entered's - yours on you, a pair's as they sent it, anyone else's yours.</summary>
    private (bool On, int Sound, float Boost, bool Echo) SettingsOf(nint receiver) {
        if(!whose.Mine(receiver) && whose.StyleOf(receiver)?.Sounds.Plap is { } theirs) return theirs;
        var yours = whose.Yours();
        return (yours.PlapOn, yours.PlapSound, yours.PlapBoost, yours.RoomEcho);
    }

    /// <summary>What's heard of this one has a room around it.</summary>
    internal bool Echo(nint who) => SettingsOf(who).Echo;

    /// <summary>What's sent of them.</summary>
    internal static void State(StringBuilder text, Settings config) {
        if(config.DpsOn && !SelfLalafell) text.Append(CultureInfo.InvariantCulture, $",\"pl\":[{(config.PlapOn ? 1 : 0)},{Math.Clamp(config.PlapSound, 0, PlapFamilies.Length - 1)},{Math.Clamp(config.PlapBoost, 0f, 2f):0.##},{(config.RoomEcho ? 1 : 0)}]");
    }

    internal static void Receive(RemotePlayer remote, JsonElement d) {
        remote.Sounds.Plap = null;
        if(!d.TryGetProperty("pl", out var p) || p.ValueKind != JsonValueKind.Array || p.GetArrayLength() is not (3 or 4)) return;
        if(p[0].ValueKind != JsonValueKind.Number || !p[0].TryGetInt32(out var on) ||
           p[1].ValueKind != JsonValueKind.Number || !p[1].TryGetInt32(out var sound) ||
           p[2].ValueKind != JsonValueKind.Number || !p[2].TryGetSingle(out var boost) || !float.IsFinite(boost)) return;
        var echo = p.GetArrayLength() == 4 && p[3].ValueKind == JsonValueKind.Number && p[3].TryGetInt32(out var e) && e != 0;
        remote.Sounds.Plap = (on != 0, Math.Clamp(sound, 0, PlapFamilies.Length - 1), Math.Clamp(boost, 0f, 2f), echo);
    }

    /// <summary>How many takes a set has (its _1 .. _N in the dll).</summary>
    private int Takes(string family) {
        if(takesOf.TryGetValue(family, out var known)) return known;
        var names = new HashSet<string>(typeof(Plaps).Assembly.GetManifestResourceNames());
        var count = 0;
        while(names.Contains($"GrabbySlappy.Sounds.{family}_{count + 1}.wav")) count++;
        return takesOf[family] = count;
    }

    /// <summary>One of yours as it's set, where you stand (the dev window's Sound FX tab).</summary>
    internal void Demo() {
        if(SelfActor() is not { } me) return;
        var yours = whose.Yours();
        var family = PlapFamilies[Math.Clamp(yours.PlapSound, 0, PlapFamilies.Length - 1)];
        var takes = Takes(family);
        if(takes > 0) sounds.PlayOf(family, takes, me.Position, 2f * Math.Clamp(yours.PlapBoost, 0f, 2f), fx: true);
    }

    /// <summary>An impact's sound, as loud as the two came together (a take other than the last one).</summary>
    internal void Play(nint receiver, Vector3 at, float speed) {
        var (on, sound, boost, echo) = SettingsOf(receiver);
        if(!on || !sounds.DpsHeard(receiver)) return;
        var family = PlapFamilies[Math.Clamp(sound, 0, PlapFamilies.Length - 1)];
        var takes = Takes(family);
        if(takes == 0) return;
        var take = random.Next(1, takes + 1);
        if(takes > 1 && take == last) take = take % takes + 1;
        last = take;
        sounds.Play($"{family}_{take}", at, Math.Clamp(0.55f + speed * 0.45f, 0.55f, 1.1f) * 2f * Math.Clamp(boost, 0f, 2f), fx: echo, source: receiver, far: Sounds.HeardWithin(whose.Yours().PlapFar, 16f));
    }
}
