using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;

namespace GrabbySlappy;

// Each actor has one voice. Contacts, sustained motion and climax timing
// determine when it plays and which takes suit the current intensity.
public sealed partial class Plugin {
    // (the female voices first, then the male ones - a voice sent to pairs is its place in the whole list)
    internal static readonly string[] MoanNames = { "Deep", "Erotic", "Sexy", "Sexier", "Kinky", "Hentai", "Mommy", "Shy", "Soft", "Laughing", "Gagged",
        "Male Medium Moan", "Male Deep Moan", "Femboy Moan", "Femboy Closed Mouth", "Softboy Moans", "Softboy Closed Mouth", "Male Grunt",
        "Aggressive", "Chest Deep", "Deeper", "Guttural", "Heavy Breathing" };
    private static readonly string[] MoanFamilies = { "moan_deep", "moan_erotic", "moan_sexy2", "moan_sexy3", "moan_kinky", "moan_hentai", "moan_mommy", "moan_shy", "moan_soft", "moan_laughing", "moan_gagged",
        "moan_male_medium", "moan_male_deep", "moan_femboy", "moan_femboy_closed", "moan_softboy", "moan_softboy_closed", "moan_male_grunt",
        "moan_male_aggressive", "moan_male_chest", "moan_male_deeper", "moan_male_guttural", "moan_male_breathing" };
    private const int MoanFemaleCount = 11;
    internal static readonly string[] MoanGenderNames = { "As my character", "Female", "Male" };

    /// <summary>Your voice as it's picked: the female or the male one - as your character is, unless you've said which.</summary>
    private bool MyVoiceMale(Settings config) => config.MoanGender switch { 1 => false, 2 => true, _ => SelfActor() is { } me && !DrawnFemale(me.Address) };
    private int MyMoanVoice(Settings config) => MyVoiceMale(config) ? MoanFemaleCount + Math.Clamp(config.MoanVoiceMale, 0, MoanFamilies.Length - MoanFemaleCount - 1) : Math.Clamp(config.MoanVoice, 0, MoanFemaleCount - 1);
    /// <summary>Whether someone's voice is a man's: yours as picked, a pair's by the voice they've picked (or their body).</summary>
    private bool VoiceMaleOf(nint actor) {
        if(MineFor(actor)) return MyVoiceMale(config);
        return StyleFor(actor)?.Moan is { } theirs ? theirs.Voice >= MoanFemaleCount : !DrawnFemale(actor);
    }

    private readonly Dictionary<nint, MoanVoice> moanVoices = ByAddress.Map<MoanVoice>();
    // HandDps and the scheduler run on the UI thread. Publish a finished snapshot
    // to the bone update so faces never enumerate a collection being changed.
    private volatile Dictionary<nint, (float Stroke, float Energy)> faceActivity = new();
    private readonly ConcurrentQueue<(nint Actor, nint Partner, float Speed, float Depth)> moanImpacts = new();
    private readonly ConcurrentQueue<(nint Actor, double Start, bool Receiver)> moanPeaks = new();

    private (bool On, int Voice, float Volume, float Rate) MoanSettingsOf(nint actor) {
        if(MineFor(actor)) return (config.MoanOn, MyMoanVoice(config), config.MoanVolume, config.MoanRate);
        return StyleFor(actor)?.Moan ?? (false, 0, 1f, 0.5f);
    }

    private string MoanState(Settings config) => !config.DpsOn || SelfLalafell || !config.MoanOn ? string.Empty :
        FormattableString.Invariant($",\"mn\":[{MyMoanVoice(config)},{Math.Clamp(config.MoanVolume, 0f, 2f):0.##},{Math.Clamp(config.MoanRate, 0.1f, 2f):0.##}]");

    internal static void ReceiveMoan(RemotePlayer remote, JsonElement d) {
        remote.Moan = null;
        if(!d.TryGetProperty("mn", out var m) || m.ValueKind != JsonValueKind.Array || m.GetArrayLength() is not (2 or 3)) return;
        if(m[0].ValueKind != JsonValueKind.Number || !m[0].TryGetInt32(out var voice) ||
           m[1].ValueKind != JsonValueKind.Number || !m[1].TryGetSingle(out var volume) || !float.IsFinite(volume)) return;
        var rate = m.GetArrayLength() == 3 && m[2].ValueKind == JsonValueKind.Number && m[2].TryGetSingle(out var r) && float.IsFinite(r) ? Math.Clamp(r, 0.1f, 2f) : 0.5f;
        remote.Moan = (true, Math.Clamp(voice, 0, MoanFamilies.Length - 1), Math.Clamp(volume, 0f, 2f), rate);
    }

    /// <summary>(UI) A stroke into a mouth, or a lick (<paramref name="inside"/> NaN): the one giving or licked maybe moans,
    /// the face of the one whose mouth it is goes with it.
    /// (The test prop: no moans from it, not counted. Nor is a lick.)</summary>
    private void MouthFelt(nint from, nint on, float speed, float inside) {
        var (prop, lick) = (ToyStandInActor(from), float.IsNaN(inside));
        if(!prop) MoanImpact(from, on, speed, lick ? .5f : Math.Clamp(inside / .16f, 0, 1));
        FaceImpact(on, speed * (lick ? 0.5f : 0.7f));
        if(!prop && !lick) CountSuck(from, on);
    }

    /// <summary>(The bone update) an impact on someone - giver or taken: maybe a moan from them.</summary>
    private void MoanImpact(nint actor, nint partner, float speed, float depth = .5f) {
        moanImpacts.Enqueue((actor, partner, speed, depth));
        FaceImpact(actor, speed);
    }

    /// <summary>Every frame (UI): whoever's in a DPS with moans on - now and then, and after impacts.</summary>
    // The timeline paces everyone playing the same sequence.
    internal float moanPace = 1f;
    internal readonly HashSet<nint> moanPaced = ByAddress.Set();

    private void UpdateMoans() {
        var now = clock.Elapsed.TotalSeconds;
        // (a hand's strokes are counted with no DPS on: not written for each)
        if(statsUnsaved && now - impactsSavedAt > (scene.Dps.Count == 0 ? 5 : 30) && WriteCounts()) impactsSavedAt = now;
        var inIt = new HashSet<nint>();
        // (the one with it in their mouth: no moans from that - their sucks and gags are its sounds)
        // (fingering her - or maybe, not known yet: from the fingers really in her, not the hand on its way - HandDps.cs)
        foreach(var (from, on, which, _) in scene.Dps) {
            if(!DpsHand(which) || (Fingered(from) == false && !scene.Dps.Anal(from, on, which)) || fingersInNow.Contains(from)) inIt.Add(from);
            if(which is not (2 or DpsLeftHand or DpsRightHand or DpsTits)) inIt.Add(on);
        }
        foreach(var (from, _, _, finger) in scene.Strokes) if(!finger || fingersInNow.Contains(from)) inIt.Add(from);
        foreach(var (_, on) in grabTitsNow) inIt.Add(on);   // (their breasts played with: they moan)
        foreach(var run in toyRuns) if(run.Active) inIt.Add(run.Receiver);   // (their toys buzzing on a remote - RemoteToy.cs)
        foreach(var (toyOn, toySpot) in ToyboxTaken()) if(toySpot != 2) inIt.Add(toyOn);   // (a Toybox toy in them, a sleeve or the wand on them)
        if(testToy.Working is 0 or 1 && SelfActor() is { } propOn) inIt.Add(propOn.Address);   // (the test prop in you)   // (a stroke this game wasn't told the DPS of: a pair on themselves)
        // (a mouth busy - a shaft in it, or licking: no moans out of it, whatever's done to them meanwhile - in a 69, say;
        // its sucks, gags and licks are its sounds)
        foreach(var (from, on, which, _) in scene.Dps) if(which == 2 && from != on && on != 0) inIt.Remove(on);
        // Keep only the playback lock if a contact drops out briefly. A change
        // of partner must not restart a voice that's already audible.
        List<nint>? gone = null;
        foreach(var (actor, v) in moanVoices) if(!inIt.Contains(actor)) {
            v.Pause();
            if(now >= v.ClipEnd) (gone ??= new()).Add(actor);
        }
        if(gone != null) foreach(var actor in gone) moanVoices.Remove(actor);
        foreach(var actor in inIt) {
            if(actor == 0 || moanVoices.ContainsKey(actor) || !ObjectAlive(actor) || LalaGuard(actor)) continue;
            moanVoices[actor] = new MoanVoice(now, random);
        }
        while(moanImpacts.TryDequeue(out var hit))
            if(inIt.Contains(hit.Actor) && moanVoices.TryGetValue(hit.Actor, out var v))
                v.Impact(now, hit.Partner, hit.Speed, hit.Depth);
        while(moanPeaks.TryDequeue(out var cue))
            if(inIt.Contains(cue.Actor) && moanVoices.TryGetValue(cue.Actor, out var v))
                v.Peak(cue.Start, cue.Receiver);

        if(inIt.Count == 0 && faceActivity.Count == 0) return;
        var activity = new Dictionary<nint, (float Stroke, float Energy)>(inIt.Count);
        foreach(var actor in inIt) {
            if(!moanVoices.TryGetValue(actor, out var v)) continue;
            if(!mainConfig.Enabled || !ObjectAlive(actor) || LalaGuard(actor)) { v.Pause(); continue; }
            var (enabled, voice, volume, rate) = MoanSettingsOf(actor);
            var pace = moanPaced.Contains(actor) ? moanPace : SoloPaceOf(actor);
            var stroke = moanStrokeRates.GetValueOrDefault(actor);
            var due = v.Due(now, rate, pace, stroke, random);
            activity[actor] = (stroke, v.Energy);
            if(!enabled || volume <= .001f) { v.Pause(); continue; }
            var family = MoanFamilies[Math.Clamp(voice, 0, MoanFamilies.Length - 1)];
            var ready = MoanReady(family);   // (read from when they're in it - by their first moan it's there)
            if(!due || v.Stagger(actor, now, moanVoices, moanPaced, random)) continue;
            if(!ready) { v.BreatheUntil(now + .25); continue; }
            // Leave room for the first beat of a known climax. For a manually
            // triggered one the existing clip finishes and the next wave wins.
            var available = double.PositiveInfinity;
            if(moanPaced.Contains(actor) && SequencePartName == "About to come")
                available = Math.Max(0, seqPartAt + TestSequence[seqPart].Length - now);
            else if(soloPace.ContainsKey(actor) && SoloT(actor) is >= 0 and < SoloBuild and var elapsed)
                available = SoloBuild - elapsed;
            var take = MoanTake(family, v.TakeEnergy, v.Last, available);
            if(take == 0) { v.BreatheUntil(now + Math.Clamp(available, .05, 1.5)); continue; }
            var name = $"{family}_{take}";
            var clip = soundPlayer.Clip(name);
            if(clip is not { Length: > 0 }) continue;
            v.Last = take;
            var start = clock.Elapsed.TotalSeconds;
            v.Started(start, clip.Length / (double)SoundRate, rate, pace, random);
            if(faceVoices.Count < 64) faceVoices.Enqueue((actor, start, clip));
            var gain = .78f + .22f * v.TakeEnergy + .08f * random.NextSingle();
            if(soundPlayer.DpsHeard(actor)) soundPlayer.Play(name, HeadWorld(actor), Math.Clamp(volume, 0f, 2f) * gain,
                fx: PlapSettingsOf(actor).Echo, voice: true, source: actor, far: HeardWithin(mainConfig.MoanFar, 13f));
        }
        faceActivity = activity;
    }

    /// <summary>Where someone's head is (world) - their feet and a bit, if it can't be found.</summary>
    private unsafe Vector3? HeadWorld(nint actor) {
        var pose = Pose(actor, out _);
        if(pose != null && Root(actor, out var rootAt, out var rootTurn, out var rootScale)) {
            var head = BoneIndex(HandBody(actor), pose, "j_kao");
            if(head >= 0 && Read(pose, head, out var at, out _)) return rootAt + Vector3.Transform(at * rootScale, rootTurn);
            return rootAt + Vector3.UnitY * 1.5f * rootScale.Y;
        }
        return null;
    }
}
