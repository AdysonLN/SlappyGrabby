using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;

namespace GrabbySlappy;

// Each actor has one voice. Contacts, sustained motion and climax timing
// determine when it plays and which takes suit the current intensity.
/// <param name="hit">Someone's face is told of an impact on them: how fast.</param>
/// <param name="said">...and of what they're heard saying: from when (s on the clock), its samples.</param>
internal sealed class Voices(ActorSettings whose, VoiceTakes takes, Sounds sounds, Plaps plaps, Action<nint, float> hit, Action<nint, double, float[]> said) {
    /// <summary>What a voice goes by, of somebody who's in something: asked once a frame, for all of them in one place (UpdateMoans).</summary>
    /// <param name="Silent">Nothing's to be heard or felt of them now: gone, or left alone.</param>
    /// <param name="Stroke">A hand on them: strokes a minute. 0: none.</param>
    /// <param name="Pace">How often they moan, against as they've set it: in a climax of their own.</param>
    /// <param name="ComesIn">How long till they come (s), if that's known.</param>
    internal readonly record struct Person(bool Silent, float Stroke, float Pace, double ComesIn);

    // (the female voices first, then the male ones - a voice sent to pairs is its place in the whole list)
    internal static readonly string[] MoanNames = { "Deep", "Erotic", "Sexy", "Sexier", "Kinky", "Hentai", "Mommy", "Shy", "Soft", "Laughing", "Gagged",
        "Male Medium Moan", "Male Deep Moan", "Femboy Moan", "Femboy Closed Mouth", "Softboy Moans", "Softboy Closed Mouth", "Male Grunt",
        "Aggressive", "Chest Deep", "Deeper", "Guttural", "Heavy Breathing" };
    private static readonly string[] MoanFamilies = { "moan_deep", "moan_erotic", "moan_sexy2", "moan_sexy3", "moan_kinky", "moan_hentai", "moan_mommy", "moan_shy", "moan_soft", "moan_laughing", "moan_gagged",
        "moan_male_medium", "moan_male_deep", "moan_femboy", "moan_femboy_closed", "moan_softboy", "moan_softboy_closed", "moan_male_grunt",
        "moan_male_aggressive", "moan_male_chest", "moan_male_deeper", "moan_male_guttural", "moan_male_breathing" };
    internal const int MoanFemaleCount = 11;
    internal static readonly string[] MoanGenderNames = { "As my character", "Female", "Male" };

    /// <summary>Your voice as it's picked: the female or the male one - as your character is, unless you've said which.</summary>
    internal static bool MaleIn(Settings config) => config.MoanGender switch { 1 => false, 2 => true, _ => SelfActor() is { } me && !DrawnFemale(me.Address) };
    private static int VoiceIn(Settings config) => MaleIn(config) ? MoanFemaleCount + Math.Clamp(config.MoanVoiceMale, 0, MoanFamilies.Length - MoanFemaleCount - 1) : Math.Clamp(config.MoanVoice, 0, MoanFemaleCount - 1);
    /// <summary>...its file (VoiceTakes).</summary>
    internal static string FamilyIn(Settings config) => MoanFamilies[VoiceIn(config)];

    /// <summary>Whether someone's voice is a man's: yours as picked, a pair's by the voice they've picked (or their body).</summary>
    internal bool MaleOf(nint actor) {
        if(whose.Mine(actor)) return MaleIn(whose.Yours());
        return whose.StyleOf(actor)?.Sounds.Moan is { } theirs ? theirs.Voice >= MoanFemaleCount : !DrawnFemale(actor);
    }

    private (bool On, int Voice, float Volume, float Rate) SettingsOf(nint actor) =>
        whose.Mine(actor) && whose.Yours() is var set ? (set.MoanOn, VoiceIn(set), set.MoanVolume, set.MoanRate) : whose.StyleOf(actor)?.Sounds.Moan ?? (false, 0, 1f, 0.5f);

    /// <summary>What's sent of yours.</summary>
    internal static string State(Settings config) => !config.DpsOn || SelfLalafell || !config.MoanOn ? string.Empty :
        FormattableString.Invariant($",\"mn\":[{VoiceIn(config)},{Math.Clamp(config.MoanVolume, 0f, 2f):0.##},{Math.Clamp(config.MoanRate, 0.1f, 2f):0.##}]");

    internal static void Receive(RemotePlayer remote, JsonElement d) {
        remote.Sounds.Moan = null;
        if(!d.TryGetProperty("mn", out var m) || m.ValueKind != JsonValueKind.Array || m.GetArrayLength() is not (2 or 3)) return;
        if(m[0].ValueKind != JsonValueKind.Number || !m[0].TryGetInt32(out var voice) ||
           m[1].ValueKind != JsonValueKind.Number || !m[1].TryGetSingle(out var volume) || !float.IsFinite(volume)) return;
        var rate = m.GetArrayLength() == 3 && m[2].ValueKind == JsonValueKind.Number && m[2].TryGetSingle(out var r) && float.IsFinite(r) ? Math.Clamp(r, 0.1f, 2f) : 0.5f;
        remote.Sounds.Moan = (true, Math.Clamp(voice, 0, MoanFamilies.Length - 1), Math.Clamp(volume, 0f, 2f), rate);
    }

    private readonly Dictionary<nint, MoanVoice> voices = ByAddress.Map<MoanVoice>();
    private readonly ConcurrentQueue<(nint Actor, nint Partner, float Speed, float Depth)> impacts = new();
    private readonly ConcurrentQueue<(nint Actor, double Start, bool Receiver)> peaks = new();

    // (a finished one takes the place of the last: the bone update never reads one that's being changed)
    private volatile Dictionary<nint, (float Stroke, float Energy)> activity = new();
    /// <summary>Everyone who's in something: a hand's strokes a minute on them, and how far gone they sound (0..1).</summary>
    internal IReadOnlyDictionary<nint, (float Stroke, float Energy)> Activity => activity;

    /// <summary>An impact on someone - giver or taken: maybe a moan from them, and their face goes with it.</summary>
    /// <param name="partner">Whose it is. 0: nobody's (a toy).</param>
    internal void Impact(nint actor, nint partner, float speed, float depth = .5f) {
        impacts.Enqueue((actor, partner, speed, depth));
        hit(actor, speed);
    }

    /// <summary>They come, from then on (s on the clock): in waves, being taken - else in throbs.</summary>
    internal void Peak(nint actor, double start, bool receiver) => peaks.Enqueue((actor, start, receiver));

    // ---- the climax sequence paces everyone who plays it
    private readonly HashSet<nint> paced = ByAddress.Set();
    private float pace = 1f;
    private double comesAt = double.PositiveInfinity;

    /// <summary>These go together, until told otherwise: how often they moan, and when they come (s on the clock), if that's near.</summary>
    internal void Pace(IEnumerable<nint> group, float often, double coming = double.PositiveInfinity) {
        paced.Clear();
        paced.UnionWith(group);
        (pace, comesAt) = (often, coming);
    }

    /// <summary>Each as they are again.</summary>
    internal void Unpace() => Pace([], 1f);

    /// <summary>Every frame (UI): whoever's in something with moans on - now and then, and after impacts.</summary>
    internal void Update(Dictionary<nint, Person> people) {
        var now = clock.Elapsed.TotalSeconds;
        // Keep only the playback lock if a contact drops out briefly. A change
        // of partner must not restart a voice that's already audible.
        foreach(var (actor, v) in voices) if(!people.ContainsKey(actor)) {
            v.Pause();
            if(now >= v.ClipEnd) voices.Remove(actor);
        }
        foreach(var (actor, person) in people)
            if(!person.Silent && !voices.ContainsKey(actor)) voices[actor] = new MoanVoice(now, random);
        while(impacts.TryDequeue(out var hit))
            if(people.ContainsKey(hit.Actor) && voices.TryGetValue(hit.Actor, out var v))
                v.Impact(now, hit.Partner, hit.Speed, hit.Depth);
        while(peaks.TryDequeue(out var cue))
            if(people.ContainsKey(cue.Actor) && voices.TryGetValue(cue.Actor, out var v))
                v.Peak(cue.Start, cue.Receiver);

        if(people.Count == 0 && activity.Count == 0) return;
        var felt = new Dictionary<nint, (float Stroke, float Energy)>(people.Count);
        foreach(var (actor, person) in people) {
            if(!voices.TryGetValue(actor, out var v)) continue;
            if(person.Silent || !whose.Yours().Enabled) { v.Pause(); continue; }
            Voice(actor, person, v, now);
            felt[actor] = (person.Stroke, v.Energy);
        }
        activity = felt;
    }

    private void Voice(nint actor, Person person, MoanVoice v, double now) {
        var (on, voice, volume, rate) = SettingsOf(actor);
        var together = paced.Contains(actor);
        var often = together ? pace : person.Pace;
        var due = v.Due(now, rate, often, person.Stroke, random);
        if(!on || volume <= .001f) { v.Pause(); return; }
        var family = MoanFamilies[Math.Clamp(voice, 0, MoanFamilies.Length - 1)];
        var ready = takes.Ready(family);   // (read from when they're in it - by their first moan it's there)
        if(!due || v.Stagger(actor, now, voices, paced, random)) return;
        if(!ready) { v.BreatheUntil(now + .25); return; }
        // Leave room for the first beat of a known climax. For a manually
        // triggered one the existing clip finishes and the next wave wins.
        var available = together && double.IsFinite(comesAt) ? Math.Max(0, comesAt - now) : person.ComesIn;
        var take = takes.Pick(family, v.TakeEnergy, v.Last, available);
        if(take == 0) { v.BreatheUntil(now + Math.Clamp(available, .05, 1.5)); return; }
        var name = $"{family}_{take}";
        if(sounds.Clip(name) is not { Length: > 0 } clip) return;
        var start = clock.Elapsed.TotalSeconds;
        v.Started(take, start, clip.Length / (double)SoundRate, rate, often, random);
        said(actor, start, clip);
        var gain = .78f + .22f * v.TakeEnergy + .08f * random.NextSingle();
        if(sounds.DpsHeard(actor)) sounds.Play(name, HeadAt(actor), Math.Clamp(volume, 0f, 2f) * gain,
            fx: plaps.Echo(actor), voice: true, source: actor, far: Sounds.HeardWithin(whose.Yours().MoanFar, 13f));
    }

    /// <summary>Where someone's head is (world) - their feet and a bit, if it can't be found.</summary>
    internal static unsafe Vector3? HeadAt(nint actor) {
        var pose = Pose(actor, out _);
        if(pose != null && Root(actor, out var rootAt, out var rootTurn, out var rootScale)) {
            var head = BoneIndex(HandBody(actor), pose, "j_kao");
            if(head >= 0 && Read(pose, head, out var at, out _)) return rootAt + Vector3.Transform(at * rootScale, rootTurn);
            return rootAt + Vector3.UnitY * 1.5f * rootScale.Y;
        }
        return null;
    }
}
