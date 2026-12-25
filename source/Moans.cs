using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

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

    /// <summary>Whether someone's body is a woman's (as drawn).</summary>
    internal static unsafe bool DrawnFemale(nint actor) {
        if(actor == 0) return true;
        var character = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor;
        var draw = character->GameObject.DrawObject;
        if(draw != null && draw->Object.GetObjectType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) {
            var characterBase = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw;
            if(characterBase->GetModelType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase.ModelType.Human)
                return ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)characterBase)->Customize.Sex == 1;
        }
        return character->DrawData.CustomizeData.Sex == 1;
    }

    /// <summary>Your voice as it's picked: the female or the male one - as your character is, unless you've said which.</summary>
    private bool MyVoiceMale() => config.MoanGender switch { 1 => false, 2 => true, _ => SelfActor() is { } me && !DrawnFemale(me.Address) };
    private int MyMoanVoice() => MyVoiceMale() ? MoanFemaleCount + Math.Clamp(config.MoanVoiceMale, 0, MoanFamilies.Length - MoanFemaleCount - 1) : Math.Clamp(config.MoanVoice, 0, MoanFemaleCount - 1);
    /// <summary>Whether someone's voice is a man's: yours as picked, a pair's by the voice they've picked (or their body).</summary>
    private bool VoiceMaleOf(nint actor) {
        if(MineFor(actor)) return MyVoiceMale();
        return StyleFor(actor)?.Moan is { } theirs ? theirs.Voice >= MoanFemaleCount : !DrawnFemale(actor);
    }

    private readonly Dictionary<nint, MoanVoice> moanVoices = ByAddress.Map<MoanVoice>();
    private readonly ConcurrentQueue<(nint Actor, nint Partner, float Speed, float Depth)> moanImpacts = new();
    private readonly ConcurrentQueue<(nint Actor, double Start, bool Receiver)> moanPeaks = new();

    private (bool On, int Voice, float Volume, float Rate) MoanSettingsOf(nint actor) {
        if(MineFor(actor)) return (config.MoanOn, MyMoanVoice(), config.MoanVolume, config.MoanRate);
        return StyleFor(actor)?.Moan ?? (false, 0, 1f, 0.5f);
    }

    private string MoanState() => !config.DpsOn || SelfLalafell || !config.MoanOn ? string.Empty :
        FormattableString.Invariant($",\"mn\":[{MyMoanVoice()},{Math.Clamp(config.MoanVolume, 0f, 2f):0.##},{Math.Clamp(config.MoanRate, 0.1f, 2f):0.##}]");

    internal static void ReceiveMoan(RemotePlayer remote, JsonElement d) {
        remote.Moan = null;
        if(!d.TryGetProperty("mn", out var m) || m.ValueKind != JsonValueKind.Array || m.GetArrayLength() is not (2 or 3)) return;
        if(m[0].ValueKind != JsonValueKind.Number || !m[0].TryGetInt32(out var voice) ||
           m[1].ValueKind != JsonValueKind.Number || !m[1].TryGetSingle(out var volume) || !float.IsFinite(volume)) return;
        var rate = m.GetArrayLength() == 3 && m[2].ValueKind == JsonValueKind.Number && m[2].TryGetSingle(out var r) && float.IsFinite(r) ? Math.Clamp(r, 0.1f, 2f) : 0.5f;
        remote.Moan = (true, Math.Clamp(voice, 0, MoanFamilies.Length - 1), Math.Clamp(volume, 0f, 2f), rate);
    }

    internal static int MoanTakes(string family) => MoanCues.TryGetValue(family, out var cues) ? cues.Length / 2 : 0;

    // (impacts counted - yours: given, taken - and saved at most every half minute, not on every one)
    private bool statsUnsaved;
    private double impactsSavedAt;

    private void CountImpact(nint from, nint on) {
        if(SelfActor() is not { } me || !mainConfig.StatsOn) return;
        if(from == me.Address) { config.StatImpactsGiven++; statsUnsaved = true; }
        if(on == me.Address) { config.StatImpactsTaken++; statsUnsaved = true; }
    }

    /// <summary>(The bone update) an impact on someone - giver or taken: maybe a moan from them.</summary>
    private void MoanImpact(nint actor, nint partner, float speed, float depth = .5f) {
        moanImpacts.Enqueue((actor, partner, speed, depth));
        FaceImpact(actor, speed);
    }

    // Compare takes within a single voice. A short-window peak captures a
    // strong syllable even on a take with a long quiet tail. The crossing rate
    // gives a small preference to noisier, breathier takes at low intensity.
    private readonly Dictionary<string, float[]> moanLevels = new();
    private readonly Dictionary<string, Task<(float[] Clip, float[] Levels)?>> moanReads = new();

    /// <summary>A voice's file read and its takes compared: in the background, the first time it's wanted (it took long
    /// enough to be seen as a hitch). False: not yet - or it isn't there.</summary>
    private bool MoanReady(string family) {
        if(moanLevels.ContainsKey(family)) return true;
        if(!moanReads.TryGetValue(family, out var read)) {
            soundClips.TryGetValue(family, out var known);
            moanReads[family] = Task.Run<(float[], float[])?>(() => {
                try { return (known ?? OggClip(family)) is { } audio ? (audio, MoanLevels(family, audio)) : null; }
                catch(Exception ex) { Log.Warning($"[moan] {family} couldn't be read: {ex.Message}"); return null; }
            });
            return false;
        }
        if(!read.IsCompleted || read.Result is not { } got) return false;
        soundClips[family] = got.Clip;
        moanLevels[family] = got.Levels;
        return true;
    }

    internal static float[] MoanLevels(string family, float[] audio) {
        var cues = MoanCues[family];
        var scores = new float[cues.Length / 2];
        for(var i = 0; i < scores.Length; i++) {
            var start = cues[2 * i];
            var end = Math.Min(audio.Length, start + cues[2 * i + 1]);
            if(end <= start) { scores[i] = -1; continue; }
            float power = 0, peak = 0;
            int crossings = 0;
            const int window = SoundRate / 20;
            for(var k = start; k < end; k += window) {
                var stop = Math.Min(end, k + window);
                var sum = 0f;
                for(var j = k; j < stop; j++) {
                    var x = audio[j];
                    sum += x * x;
                    if(j > start && (x >= 0) != (audio[j - 1] >= 0)) crossings++;
                }
                power += sum;
                peak = MathF.Max(peak, sum / window);
            }
            var length = end - start;
            var loudness = MathF.Sqrt(.6f * power / length + .4f * peak);
            scores[i] = loudness * (1 + .26f * MathF.Min(2, (float)length / SoundRate))
                / (1 + MathF.Min(.4f, 3f * crossings / length));
        }
        var levels = new float[scores.Length];
        for(var i = 0; i < scores.Length; i++) {
            if(scores[i] <= 0) { levels[i] = -1; continue; }
            int below = 0, valid = 0;
            foreach(var score in scores) if(score > 0) {
                if(score < scores[i]) below++;
                valid++;
            }
            levels[i] = valid <= 1 ? .5f : (float)below / (valid - 1);
        }
        return levels;
    }

    private int MoanTake(string family, float energy, int previous, double available = double.PositiveInfinity) {
        if(!moanLevels.TryGetValue(family, out var levels)) return 0;
        var cues = MoanCues[family];
        var selected = 0;
        var total = 0f;
        for(var i = 0; i < levels.Length; i++) {
            if(levels[i] < 0 || i + 1 == previous || cues[2 * i + 1] > available * SoundRate) continue;
            var distance = levels[i] - energy;
            var weight = MathF.Exp(-10f * distance * distance);
            total += weight;
            if(random.NextSingle() * total < weight) selected = i + 1;
        }
        return selected;
    }


    /// <summary>Every frame (UI): whoever's in a DPS with moans on - now and then, and after impacts.</summary>
    // The timeline paces everyone playing the same sequence.
    internal float moanPace = 1f;
    internal readonly HashSet<nint> moanPaced = ByAddress.Set();

    private void UpdateMoans() {
        var now = clock.Elapsed.TotalSeconds;
        // (a hand's strokes are counted with no DPS on: not written for each)
        if(statsUnsaved && now - impactsSavedAt > (dpsNow.Length == 0 ? 5 : 30) && WriteCounts()) impactsSavedAt = now;
        var inIt = new HashSet<nint>();
        // (the one with it in their mouth: no moans from that - their sucks and gags are its sounds)
        // (fingering her - or maybe, not known yet: from the fingers really in her, not the hand on its way - HandDps.cs)
        foreach(var (from, on, which, _) in dpsNow) {
            if(!DpsHand(which) || (Fingered(from) == false && !DpsAnal(from, on, which)) || fingersInNow.Contains(from)) inIt.Add(from);
            if(which is not (2 or DpsLeftHand or DpsRightHand or DpsTits)) inIt.Add(on);
        }
        foreach(var (from, _, _, finger) in handStrokesNow) if(!finger || fingersInNow.Contains(from)) inIt.Add(from);
        foreach(var (_, on) in grabTitsNow) inIt.Add(on);   // (their breasts played with: they moan)
        foreach(var run in toyRuns) if(run.Active) inIt.Add(run.Receiver);   // (their toys buzzing on a remote - RemoteToy.cs)
        foreach(var (toyOn, toySpot) in ToyboxTaken()) if(toySpot != 2) inIt.Add(toyOn);   // (a Toybox toy in them, a sleeve or the wand on them)
        if(DpsPropWorking() is 0 or 1 && SelfActor() is { } propOn) inIt.Add(propOn.Address);   // (the test prop in you)   // (a stroke this game wasn't told the DPS of: a pair on themselves)
        // (a mouth busy - a shaft in it, or licking: no moans out of it, whatever's done to them meanwhile - in a 69, say;
        // its sucks, gags and licks are its sounds)
        foreach(var (from, on, which, _) in dpsNow) if(which == 2 && from != on && on != 0) inIt.Remove(on);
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
            var clip = SoundClip(name);
            if(clip is not { Length: > 0 }) continue;
            v.Last = take;
            var start = clock.Elapsed.TotalSeconds;
            v.Started(start, clip.Length / (double)SoundRate, rate, pace, random);
            if(faceVoices.Count < 64) faceVoices.Enqueue((actor, start, clip));
            var gain = .78f + .22f * v.TakeEnergy + .08f * random.NextSingle();
            if(DpsSoundHeard(actor)) PlaySound(name, HeadWorld(actor), Math.Clamp(volume, 0f, 2f) * gain,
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

    /// <summary>The DPS window's Moans section.</summary>
    internal bool DrawMoans() {
        var changed = false;
        var scale = UiScale;
        const string tip = "Your own moans while you're in a DPS - giving or taking: now and then, and more with the thrusts.\nFrom your head; pairs hear them.";
        changed |= UiToggle("##moanon", ref config.MoanOn);
        if(ImGui.IsItemHovered()) PluginTip.Text(tip);
        ImGui.SameLine();
        if(!config.MoanOn) ImGui.BeginDisabled();
        // (whose voice: as your character is - or the one you've said)
        ImGui.SetNextItemWidth(160 * scale);
        var gender = Math.Clamp(config.MoanGender, 0, 2);
        if(ImGui.Combo("Gender##moangender", ref gender, MoanGenderNames, MoanGenderNames.Length)) { config.MoanGender = gender; changed = true; }
        changed |= ResetIcon("MoanOn", "MoanGender");
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        ImGui.SetNextItemWidth(160 * scale);
        var male = MyVoiceMale();
        var names = male ? MoanNames[MoanFemaleCount..] : MoanNames[..MoanFemaleCount];
        var voice = male ? Math.Clamp(config.MoanVoiceMale, 0, names.Length - 1) : Math.Clamp(config.MoanVoice, 0, names.Length - 1);
        if(ImGui.Combo("Voice##moanvoice", ref voice, names, names.Length)) { if(male) config.MoanVoiceMale = voice; else config.MoanVoice = voice; changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text(tip);
        changed |= ResetIcon(male ? "MoanVoiceMale" : "MoanVoice");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * scale);
        var percent = Math.Clamp(config.MoanVolume, 0f, 2f) * 100f;
        if(ImGui.SliderFloat("##moanvolume", ref percent, 0f, 200f, "%.0f%%")) { config.MoanVolume = Math.Clamp(percent / 100f, 0f, 2f); changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("How loud.");
        changed |= ResetIcon("MoanVolume");
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        ImGui.SetNextItemWidth(160 * scale);
        var often = Math.Clamp(config.MoanRate, 0.1f, 2f) * 100f;
        if(ImGui.SliderFloat("How often##moanrate", ref often, 10f, 200f, "%.0f%%")) { config.MoanRate = Math.Clamp(often / 100f, 0.1f, 2f); changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("50% is the default. Higher values shorten pauses. Movement and climax timing shape each reaction.");
        changed |= ResetIcon("MoanRate");
        ImGui.SameLine();
        var family = MoanFamilies[MyMoanVoice()];
        MoanReady(family);   // (read as soon as it's shown: there by the first click)
        if(ImGui.Button("Hear one##moantry") && SelfActor() is { } me) {
            var takes = MoanTakes(family);
            if(takes > 0) PlaySound($"{family}_{random.Next(1, takes + 1)}", HeadWorld(me.Address), Math.Clamp(config.MoanVolume, 0f, 2f), fx: config.RoomEcho, voice: true, far: HeardWithin(mainConfig.MoanFar, 13f));
        }
        if(!config.MoanOn) ImGui.EndDisabled();
        return changed;
    }
}
