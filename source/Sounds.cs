using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Sounds: short clips built into the plugin (Sounds/*.wav, embedded in the dll), mixed and played by the plugin
/// itself (NAudio) - quieter with distance, panned left / right as seen from the camera, and as loud as the game's own
/// sound effects are set (master x sound effects volume). Asked for from anywhere (the bone update too); played from the
/// UI thread. What plays them: SoundEngine.cs.</summary>
/// <param name="settings">Yours: what an actor's say has no part in it.</param>
/// <param name="takes">The sounds that are takes out of a voice's file, not files of their own.</param>
/// <param name="goesOn">What goes on sounding from the props, once a frame.</param>
internal sealed class Sounds(Settings settings, SoundEngine engine, Scene scene, PairSounds pairs, VoiceTakes takes, Action goesOn) {
    private readonly ConcurrentQueue<(string Name, Vector3? At, float Volume, float Offset, bool Fx, bool Voice, float? Far, nint Source)> asked = new();
    private readonly ConcurrentQueue<(float[] Clip, Vector3? At, float Volume, float Far, bool Fx, nint Source)> askedClips = new();

    /// <summary>Play a sound (by file name, no extension) - at a spot in the world (null: as if in your ears), from
    /// <paramref name="offset"/> seconds into it.
    /// <paramref name="voice"/>: as loud as the game's voices are set (the moans) - anything else, its sound effects.
    /// <paramref name="dps"/>: a DPS sound whatever its name says (the licks: kisses' wet ones).</summary>
    internal void Play(string name, Vector3? at = null, float volume = 1, float offset = 0, bool fx = false, bool voice = false, bool dps = false, float? far = null, nint source = 0) {
        if(!(dps ? settings.SoundDps : KindOn(name))) return;
        if(!dps && OfLeash(name)) {
            if(!settings.SoundChainMoving && name.StartsWith("chain_soft_", StringComparison.Ordinal)) return;   // (the clink while it swings: its own switch)
            volume *= Math.Clamp(settings.SoundLeashVolume, 0f, 2f);
        }
        asked.Enqueue((name, at, volume, offset, fx, voice, far, source));
    }

    /// <summary>...one whose samples are there already (the DPS's own: DpsSounds.cs), whatever kinds are turned on.</summary>
    internal void PlayClip(float[] clip, Vector3? at, float volume, float far, bool fx, nint source) => askedClips.Enqueue((clip, at, volume, far, fx, source));

    /// <summary>A "heard within" distance as set - something wrong with it: as it comes.</summary>
    internal static float HeardWithin(float set, float otherwise) => float.IsFinite(set) && set >= 0.5f ? MathF.Min(set, 40f) : otherwise;

    /// <summary>What was asked for and hasn't begun isn't played any more, and what's sounding of the pairs stops.</summary>
    internal void Clear() {
        pairs.Clear();
        asked.Clear();
        askedClips.Clear();
    }

    /// <summary>Its kind turned on (Settings, Sound): by the sound's name - slaps, the leash's chains / clips / plugs,
    /// kisses; everything else is the DPS's (moans, impacts, sucks, gags).</summary>
    private bool KindOn(string name) {
        if(name.StartsWith("slap_", StringComparison.Ordinal)) return settings.SoundSlaps;
        if(OfLeash(name)) return settings.SoundLeash;
        if(name.StartsWith("kiss_", StringComparison.Ordinal)) return settings.SoundKiss;
        if(name.StartsWith("heart", StringComparison.Ordinal)) return true;   // (the climax heartbeat: its own setting)
        if(name.StartsWith("rp_", StringComparison.Ordinal)) return settings.RpSounds;   // (props: Settings, Sound)
        if(name == "shutter") return true;   // (the phone's camera)
        return settings.SoundDps;
    }

    /// <summary>The leash's own sounds: its chain's, its clip's, a plug's.</summary>
    internal static bool OfLeash(string name) =>
        name.StartsWith("chain_", StringComparison.Ordinal) || name.StartsWith("clip_", StringComparison.Ordinal) || name.StartsWith("plug_", StringComparison.Ordinal);

    /// <summary>A DPS sound of this one's (their moan, the impact or the sucks on them) heard: other people's turned off
    /// (Settings, Sound) - only those of the scene you're in: you, the ones in a DPS with you, the ones in a DPS with
    /// them, and so on. GPose: all (only you pose those). (The bone update too: the arrays as they are now, read once.)</summary>
    internal bool DpsHeard(nint owner) {
        if(settings.SoundDpsOthers || Client.IsGPosing) return true;
        if(SelfActor() is not { } self) return false;
        if(owner == self.Address) return true;
        var dps = scene.Dps;
        var strokes = scene.Strokes;
        using var lent = Spare.Set(out HashSet<nint> together);
        together.Add(self.Address);
        // (from you out, one DPS at a time - till nobody more joins)
        for(var grew = true; grew;) {
            grew = false;
            foreach(var (from, on, _, _) in dps) grew |= Joins(together, from, on);
            foreach(var (from, on, _, _) in strokes) grew |= Joins(together, from, on);
        }
        return together.Contains(owner);
        static bool Joins(HashSet<nint> together, nint a, nint b) => together.Contains(a) ? together.Add(b) : together.Contains(b) && together.Add(a);
    }

    /// <summary>A slap, any of those there are.</summary>
    internal void PlaySlap(Vector3 at, float volume, nint source) {
        if(engine.Clips.SlapTakes() is var takes and > 0) PlayOf("slap", takes, at, volume, source);
    }

    /// <summary>One of several takes, at random (e.g. "chain_soft" -> chain_soft_1 .. _5).</summary>
    internal void PlayOf(string family, int takes, Vector3? at = null, float volume = 1, nint source = 0, bool fx = false, bool voice = false, float? far = null) =>
        Play($"{family}_{Random.Shared.Next(1, takes + 1)}", at, volume, fx: fx, voice: voice, far: far, source: source);

    /// <summary>Every frame (UI): what was asked for, started.</summary>
    internal void Tick() {
        engine.Step(SoundFx.Reverb(settings));
        Hush();
        pairs.Sweep();
        while(asked.TryDequeue(out var s)) {
            try {
                if(pairs.Allow(s.Source, out var channel))
                    Start(s.Name, s.At, s.Volume, s.Offset, s.Fx, s.Voice, s.Far, channel);
            }
            catch(Exception ex) { Failed(ex); }
        }
        try { goesOn(); } catch(Exception ex) { Failed(ex); }
        while(askedClips.TryDequeue(out var d)) {
            if(engine.Hush.Se) continue;
            try {
                if(pairs.Allow(d.Source, out var channel))
                    StartClip(d.Clip, d.At, d.Volume, 0f, d.Fx, false, d.Far, channel);
            }
            catch(Exception ex) { Failed(ex); }
        }
    }

    /// <summary>One couldn't be played: said once each time.</summary>
    private void Failed(Exception ex) {
        if(engine.Failed()) Log.Error(ex, "Sound playback failed - tried again in a few seconds.");
    }

    private void Start(string name, Vector3? at, float volume, float offset, bool fx, bool voice, float? far, PairChannel? channel) {
        if(voice ? engine.Hush.Voice : engine.Hush.Se) return;   // (tabbed out, and the game's quiet there too: not played at all)
        var clip = Clip(name);
        if(clip == null) return;
        StartClip(clip, at, volume, offset, fx, voice, far, channel);
    }

    /// <summary>A clip played: <paramref name="far"/> - heard up to this far from the camera (null: as set, Sound).</summary>
    private void StartClip(float[] clip, Vector3? at, float volume, float offset, bool fx, bool voice, float? far, PairChannel? channel) {
        if(!engine.Ready) return;
        var gain = volume * settings.SoundVolume * GameVolume(voice) * From(at, far, out var pan, out var heard);
        if(gain <= 0.001f) return;
        // (the room: duller and more reverb further off - the DPS impacts, or every sound)
        var (smooth, send) = fx || (settings.SfxAll && settings.RoomEcho) ? SoundFx.Room(settings, heard) : (1f, 0f);
        engine.Play(clip, offset, gain, pan, voice, smooth, send, channel);
    }

    /// <summary>How much of it there is from here, on which side, how far off it is.</summary>
    internal float From(Vector3? at, float? far, out float pan, out float? heard) {
        var gain = 1f;
        pan = 0f;
        heard = null;
        if(at is { } spot && CameraPosition(out var camera)) {
            // (quieter with distance: full within a tenth of the set distance, nothing past it - 1.5 m and 15 m by default)
            var distance = Vector3.Distance(camera, spot);
            heard = distance;
            var heardTo = far ?? Math.Clamp(settings.SoundDistance, 5f, 35f);
            if(far == null) {
                var near = heardTo * 0.1f;
                gain *= Math.Clamp(1 - (distance - near) / (heardTo - near), 0, 1);
            } else {
                // (set for its kind: full only right up close, then dropping off quickly - half by a quarter of the way,
                // gone at the distance)
                var near = MathF.Min(1f, heardTo * 0.15f);
                var left = Math.Clamp(1 - (distance - near) / MathF.Max(heardTo - near, 0.01f), 0f, 1f);
                gain *= left * left;
            }
            if(GameGui.WorldToScreen(spot, out var onScreen)) {
                var width = Dalamud.Bindings.ImGui.ImGui.GetMainViewport().Size.X;
                if(width > 0) pan = Math.Clamp((onScreen.X / width) * 2 - 1, -1, 1) * Math.Clamp(settings.SfxPan, 0f, 1f);
            }
        }
        return gain;
    }

    // ---- tabbed out: as the game's own sound does (System Configuration, Sound: play sounds while window is inactive)
    /// <summary>Every frame (UI): the game not in front, and it keeps its master or this kind of sound quiet when it isn't
    /// (its own boxes, ticked: played in the background) - ours quiet too, the ones already playing as well.</summary>
    private void Hush() {
        if(GameInFront()) { engine.Hush.Se = engine.Hush.Voice = false; return; }
        var master = GameAlways("IsSoundAlways");
        engine.Hush.Se = !master || !GameAlways("IsSoundSeAlways");
        engine.Hush.Voice = !master || !GameAlways("IsSoundVoiceAlways");
    }

    /// <summary>One of the game's "play while inactive" boxes ticked - yes if it can't be read.</summary>
    internal static bool GameAlways(string option) {
        try { return !GameConfig.System.TryGet(option, out bool always) || always; } catch(Exception) { return true; }
    }

    /// <summary>The game's own loudness (master x sound effects - or x voice, for the moans; 0..1, and nothing if either's
    /// muted in the game) - 1 if it can't be read.</summary>
    internal float GameVolume(bool voice = false) {
        try {
            float v = 1;
            if(GameConfig.System.TryGet("SoundMaster", out uint master)) v *= master / 100f;
            if(GameConfig.System.TryGet("IsSndMaster", out bool masterOff) && masterOff) return 0;
            if(GameConfig.System.TryGet(voice ? "SoundVoice" : "SoundSe", out uint part)) v *= part / 100f;
            if(GameConfig.System.TryGet(voice ? "IsSndVoice" : "IsSndSe", out bool partOff) && partOff) return 0;
            return Math.Clamp(v, 0, 1);
        } catch(Exception) { return 1; }
    }

    /// <summary>A clip's samples - null: not read yet, there's nothing to play till then.</summary>
    internal float[]? Clip(string name) => takes.Of(name, out var take) ? take : engine.Clips.Of(name);

    internal static void ClipBad(string name, Exception? ex) {
        if(ex == null) Log.Warning($"[sound] no sound called {new OurText(name)}");
        else Log.Warning($"[sound] {new OurText(name)} can't be read, left out for a while: {ex}");
    }
}
