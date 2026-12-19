using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Moans in a DPS: each one's own (their tick, their voice, how loud - sent to pairs), from their head. Not on every
// thrust: an impact makes one likely - harder, likelier - after a breath; none over another still playing, a pause
// after each; and with no impacts (slow, or the mouth) one now and then anyway. Never the same take twice running.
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
    private static unsafe bool DrawnFemale(nint actor) {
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

    private sealed class MoanVoice {
        public double BusyUntil, NextIdle, PlayAt = -1, LastStart = -10;
        public int Last = -1;
    }
    private readonly Dictionary<nint, MoanVoice> moanVoices = new();
    private readonly ConcurrentQueue<(nint Actor, float Speed)> moanImpacts = new();

    private (bool On, int Voice, float Volume, float Rate) MoanSettingsOf(nint actor) {
        if(MineFor(actor)) return (config.MoanOn, MyMoanVoice(), config.MoanVolume, config.MoanRate);
        return StyleFor(actor)?.Moan ?? (false, 0, 1f, 0.5f);
    }

    private string MoanState() => !config.DpsOn || SelfLalafell || !config.MoanOn ? string.Empty :
        FormattableString.Invariant($",\"mn\":[{MyMoanVoice()},{Math.Clamp(config.MoanVolume, 0f, 2f):0.##},{Math.Clamp(config.MoanRate, 0.1f, 2f):0.##}]");

    private static void ReceiveMoan(RemotePlayer remote, JsonElement d) {
        remote.Moan = null;
        if(!d.TryGetProperty("mn", out var m) || m.ValueKind != JsonValueKind.Array || m.GetArrayLength() is not (2 or 3)) return;
        if(m[0].ValueKind != JsonValueKind.Number || !m[0].TryGetInt32(out var voice) ||
           m[1].ValueKind != JsonValueKind.Number || !m[1].TryGetSingle(out var volume) || !float.IsFinite(volume)) return;
        var rate = m.GetArrayLength() == 3 && m[2].ValueKind == JsonValueKind.Number && m[2].TryGetSingle(out var r) && float.IsFinite(r) ? Math.Clamp(r, 0.1f, 2f) : 0.5f;
        remote.Moan = (true, Math.Clamp(voice, 0, MoanFamilies.Length - 1), Math.Clamp(volume, 0f, 2f), rate);
    }

    private static int MoanTakes(string family) => MoanCues.TryGetValue(family, out var cues) ? cues.Length / 2 : 0;

    // (impacts counted - yours: given, taken - and saved at most every half minute, not on every one)
    private bool statsUnsaved;
    private double impactsSavedAt;

    private void CountImpact(nint from, nint on) {
        if(SelfActor() is not { } me || !mainConfig.StatsOn) return;
        if(from == me.Address) { config.StatImpactsGiven++; statsUnsaved = true; }
        if(on == me.Address) { config.StatImpactsTaken++; statsUnsaved = true; }
    }

    /// <summary>(The bone update) an impact on someone - giver or taken: maybe a moan from them.</summary>
    private void MoanImpact(nint actor, float speed) { moanImpacts.Enqueue((actor, speed)); FaceImpact(actor, speed); }

    /// <summary>Every frame (UI): whoever's in a DPS with moans on - now and then, and after impacts.</summary>
    // (the timeline's sequence: how often, by how far along it is - and a moan now, on a wave or a throb)
    internal float moanPace = 1f;
    internal readonly HashSet<nint> moanPaced = new();
    internal readonly Queue<nint> moanNow = new();

    private void UpdateMoans() {
        var now = clock.Elapsed.TotalSeconds;
        if(statsUnsaved && (now - impactsSavedAt > 30 || dpsNow.Length == 0)) { statsUnsaved = false; impactsSavedAt = now; Save(); }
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
        if(DpsPropWorking() is 0 or 1 && SelfActor() is { } propOn) inIt.Add(propOn.Address);   // (the test prop in you)   // (a stroke this game wasn't told the DPS of: a pair on themselves)
        while(moanImpacts.TryDequeue(out var hit)) {
            if(!inIt.Contains(hit.Actor) || !moanVoices.TryGetValue(hit.Actor, out var v)) continue;
            // (an impact: likelier the harder - after a breath - unless one's still going or was just now)
            if(v.PlayAt >= 0 || now < v.BusyUntil) continue;
            var rate = Math.Clamp(MoanSettingsOf(hit.Actor).Rate, 0.1f, 2f) * 2f * (moanPaced.Contains(hit.Actor) ? moanPace : SoloPaceOf(hit.Actor));   // (50%: as it first came)
            if(random.NextDouble() < Math.Min(0.95, (0.35 + 0.3 * Math.Min(hit.Speed, 1.5f) / 1.5f) * rate)) v.PlayAt = now + 0.06 + random.NextDouble() * 0.25;
        }
        // (a moan now: on the wave - over a pause, not over one that's only just begun)
        while(moanNow.TryDequeue(out var loud))
            if(inIt.Contains(loud) && moanVoices.TryGetValue(loud, out var lv) && now - lv.LastStart > 0.7) { lv.PlayAt = now + 0.03; lv.BusyUntil = 0; }
        List<nint>? gone = null;
        foreach(var actor in moanVoices.Keys) if(!inIt.Contains(actor)) (gone ??= new()).Add(actor);
        if(gone != null) foreach(var actor in gone) moanVoices.Remove(actor);
        foreach(var actor in inIt) {
            var (enabled, voice, volume, often) = MoanSettingsOf(actor);
            often = Math.Clamp(often, 0.1f, 2f) * 2f * (moanPaced.Contains(actor) ? moanPace : SoloPaceOf(actor));
            if(!enabled || volume <= 0.001f || DrawnLalafell(actor)) { moanVoices.Remove(actor); continue; }
            if(!moanVoices.TryGetValue(actor, out var v)) {
                if(moanVoices.Count > 32) moanVoices.Clear();
                moanVoices[actor] = v = new MoanVoice { NextIdle = now + 1.0 + random.NextDouble() * 2.0 };
            }
            // (nothing for a while - slow, or the mouth: one now and then anyway)
            if(v.PlayAt < 0 && now >= v.NextIdle && now >= v.BusyUntil) v.PlayAt = now;
            if(v.PlayAt < 0 || now < v.PlayAt) continue;
            v.PlayAt = -1;
            var family = MoanFamilies[Math.Clamp(voice, 0, MoanFamilies.Length - 1)];
            var takes = MoanTakes(family);
            if(takes == 0) continue;
            var take = random.Next(1, takes + 1);
            if(takes > 1 && take == v.Last) take = take % takes + 1;
            v.Last = take;
            var name = $"{family}_{take}";
            var length = SoundClip(name) is { Length: > 0 } clip ? clip.Length / (double)SoundRate : 1.0;
            // (a pause after: from a short breath to a few seconds)
            // (how often they've set: shorter pauses, sooner the next one with nothing going on)
            v.LastStart = now;
            v.BusyUntil = now + length + (0.25 + random.NextDouble() * 0.9) / often;
            v.NextIdle = v.BusyUntil + (2.0 + random.NextDouble() * 3.5) / often;
            if(DpsSoundHeard(actor)) PlaySound(name, HeadWorld(actor), Math.Clamp(volume, 0f, 2f) * (0.85f + 0.3f * random.NextSingle()), fx: PlapSettingsOf(actor).Echo, voice: true, far: HeardWithin(mainConfig.MoanFar, 13f));
        }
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
        changed |= ImGui.Checkbox("##moanon", ref config.MoanOn);
        if(ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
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
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(tip);
        changed |= ResetIcon(male ? "MoanVoiceMale" : "MoanVoice");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * scale);
        var percent = Math.Clamp(config.MoanVolume, 0f, 2f) * 100f;
        if(ImGui.SliderFloat("##moanvolume", ref percent, 0f, 200f, "%.0f%%")) { config.MoanVolume = Math.Clamp(percent / 100f, 0f, 2f); changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("How loud.");
        changed |= ResetIcon("MoanVolume");
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        ImGui.SetNextItemWidth(160 * scale);
        var often = Math.Clamp(config.MoanRate, 0.1f, 2f) * 100f;
        if(ImGui.SliderFloat("How often##moanrate", ref often, 10f, 200f, "%.0f%%")) { config.MoanRate = Math.Clamp(often / 100f, 0.1f, 2f); changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Higher: moans come more often - lower: less.");
        changed |= ResetIcon("MoanRate");
        ImGui.SameLine();
        if(ImGui.Button("Hear one##moantry") && SelfActor() is { } me) {
            var family = MoanFamilies[MyMoanVoice()];
            var takes = MoanTakes(family);
            if(takes > 0) PlaySound($"{family}_{random.Next(1, takes + 1)}", HeadWorld(me.Address), Math.Clamp(config.MoanVolume, 0f, 2f), fx: config.RoomEcho, voice: true, far: HeardWithin(mainConfig.MoanFar, 13f));
        }
        if(!config.MoanOn) ImGui.EndDisabled();
        return changed;
    }
}
