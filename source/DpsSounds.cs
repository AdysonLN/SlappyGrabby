using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The DPS's own sounds beyond the impacts and moans: a hand stroking a shaft, a shaft between breasts, wet squelches in a
// hole (more of them, louder, the wetter it's got), throbs as it comes, and a heartbeat - in your ears only - through the
// climax you start. Heard close up only (4 m from the camera); each on its own tick and loudness (DPS settings, Sounds).
public sealed partial class Plugin {
    private const float DpsSoundFar = 5f;
    private static readonly DemoSound DpsStrokeSound = new("res:dps_stroke", "Stroking", 1, DemoWhen.EveryStroke, DemoHands | DemoTits, DpsSoundFar);
    private static readonly DemoSound DpsSquelchSound = new("res:dps_squelch", "Wet", 0, DemoWhen.PullBack, DemoHoles, DpsSoundFar);
    private static readonly DemoSound DpsThrobSound = new("res:dps_throb", "Throbs", 2, DemoWhen.ClimaxThrob, DemoHoles | DemoTits | DemoHands | DemoMouth, DpsSoundFar);
    private static readonly DemoSound DpsFingerSound = new("res:dps_finger", "Fingering", 3, DemoWhen.PushIn, DemoFingers, DpsSoundFar);
    private static readonly DemoSound DpsHeartSound = new("res:dps_heart", "Heartbeat", 2, DemoWhen.Heartbeat, 0, 30f);
    private static readonly SoundDemoSet DpsSoundPick = new() { Variant = 0 };

    // (each hole's wetness, 0..1: up with every stroke, more when it's come in - drying off over ten minutes)
    private readonly Dictionary<(nint On, int Which), (float Wet, double At)> holeWet = ByAddress.Map<(nint On, int Which), (float Wet, double At)>(k => k.On);
    private const float WetPerStroke = 0.025f, WetPerThrob = 0.06f;
    private const double WetDriesIn = 600;

    private float HoleWetness((nint On, int Which) hole, double now, float add = 0f) {
        var (wet, at) = holeWet.TryGetValue(hole, out var known) ? known : (0f, now);
        wet = Math.Clamp(wet - (float)((now - at) / WetDriesIn) + add, 0f, 1f);
        ByAddress.MakeRoom(holeWet, 32, hole);
        holeWet[hole] = (wet, now);
        return wet;
    }

    /// <summary>(Any thread) the DPS's own sounds for what just happened: as loud as set, heard close up.</summary>
    private void DpsSoundEvent(nint source, DemoWhen when, int where, Vector3? at, float loud, int way, (nint On, int Which)? hole) {
        var now = clock.Elapsed.TotalSeconds;
        var stroke = when is DemoWhen.PushIn or DemoWhen.PullBack;
        if(stroke && where == DemoHands && config.SndStrokeOn) DpsSoundPlay(source, DpsStrokeSound, at, config.SndStrokeVolume * loud, way, HeardWithin(mainConfig.SndStrokeFar, 8f));
        if(stroke && where == DemoTits && config.SndTitsOn) DpsSoundPlay(source, DpsStrokeSound, at, config.SndTitsVolume * loud, way, mainConfig.SndTitsFar);
        if(when == DemoWhen.PullBack && where == DemoHoles && hole is { } h) {
            // (wetter: more often, and louder)
            var wet = HoleWetness(h, now, WetPerStroke);
            if(config.SndSquelchOn && random.NextSingle() < 0.35f + 0.65f * wet)
                DpsSoundPlay(source, DpsSquelchSound, at, config.SndSquelchVolume * loud * (0.45f + 0.55f * wet), 0, HeardWithin(mainConfig.SndSquelchFar, 3f));
        }
        if(when == DemoWhen.ClimaxThrob) {
            if(where == DemoHoles && hole is { } filled) HoleWetness(filled, now, WetPerThrob);
            if(config.SndThrobOn) DpsSoundPlay(source, DpsThrobSound, at, config.SndThrobVolume * loud, 0, HeardWithin(mainConfig.SndThrobFar, 10f));
        }
        if(when == DemoWhen.PushIn && where == DemoFingers && config.SndFingerOn) DpsSoundPlay(source, DpsFingerSound, at, config.SndFingerVolume * loud, 0, HeardWithin(mainConfig.SndFingerFar, 5f));
        if(when == DemoWhen.Heartbeat && config.SndHeartOn) DpsSoundPlay(source, DpsHeartSound, null, config.SndHeartVolume * loud, 0, 30f);
    }

    private void DpsSoundPlay(nint source, DemoSound sound, Vector3? at, float volume, int way, float far) {
        if(volume <= 0.001f || DemoTake(sound, DpsSoundPick, 0.5f, way) is not { } clip) return;
        soundPlayer.PlayClip(clip, at, Math.Clamp(volume, 0f, 2f), HeardWithin(far, DpsSoundFar), config.RoomEcho, source);
    }

    /// <summary>A "heard within" distance as set - something wrong with it: as it comes.</summary>
    internal static float HeardWithin(float set, float otherwise) => float.IsFinite(set) && set >= 0.5f ? MathF.Min(set, 40f) : otherwise;

    /// <summary>Something happened: the DPS's own sound for it.</summary>
    private void DemoEvent(nint source, DemoWhen when, int where, Vector3? at, float loud, float speed, int way, (nint On, int Which)? hole = null) {
        if(!config.Enabled || !config.SoundDps) return;
        DpsSoundEvent(source, when, where, at, loud, way, hole);
    }

    // ---------------------------------------------------------------- what's happening (the bone update)

    internal sealed class DemoThrust {
        public float FarWas = float.NaN, Turned, InsideWas;
        public int Way;              // (1 going in, 2 coming back, 0 not yet known)
        public double PushedAt, Seen;
        public float Rate;           // (strokes a minute, eased)
    }
    private readonly Dictionary<(nint From, nint On), DemoThrust> demoThrusts = ByAddress.Map<(nint From, nint On), DemoThrust>(k => k.From, k => k.On);
    // (where a shaft was last in something - its throbs there, as it comes)
    private readonly Dictionary<nint, (Vector3 At, int Where, double When, nint On, int Which)> demoShaftAt = ByAddress.Map<(Vector3 At, int Where, double When, nint On, int Which)>();

    internal static int DemoWhereOfSpot(int which) => which switch { 2 => DemoMouth, DpsTits => DemoTits, DpsLeftHand or DpsRightHand => DemoHands, _ => DemoHoles };

    /// <summary>(The bone update, each shaft in a spot, every frame) how far its base is from the opening against how long
    /// it is: going in, coming back, all the way out.</summary>
    private void DemoThrustNote(nint from, nint on, int which, float far, float length, float weight, Vector3 holeAt) {
        if(!float.IsFinite(far) || !float.IsFinite(length) || length < 0.01f) return;
        var now = clock.Elapsed.TotalSeconds;
        var where = DemoWhereOfSpot(which);
        ByAddress.MakeRoom(demoShaftAt, 32, from);
        demoShaftAt[from] = (holeAt, where, now, on, which);
        if(!demoThrusts.TryGetValue((from, on), out var t) || now - t.Seen > 1.0) {
            ByAddress.MakeRoom(demoThrusts, 32, (from, on));
            demoThrusts[(from, on)] = t = new DemoThrust { FarWas = far, Turned = far, InsideWas = length - far, Seen = now };
            return;
        }
        var dt = (float)Math.Max(now - t.Seen, 0.001);
        t.Seen = now;
        if(weight < 0.5f || !(soundPlayer.DpsHeard(on) || soundPlayer.DpsHeard(from))) { t.FarWas = far; t.Turned = far; t.InsideWas = length - far; return; }
        var inside = length - far;
        var speed = MathF.Abs(far - t.FarWas) / dt;
        var loud = Math.Clamp(0.65f + speed * 0.6f, 0.65f, 1.2f);
        var bySpeed = Math.Clamp((t.Rate - 40f) / 120f, 0f, 1f);
        // (in and out: the tip past the opening, or back out of it)
        if(t.InsideWas <= 0.003f && inside > 0.003f) DemoEvent(on, DemoWhen.GoesIn, where, holeAt, loud, bySpeed, 1, (on, which));
        if(t.InsideWas > 0.01f && inside <= 0f) DemoEvent(on, DemoWhen.PullsOut, where, holeAt, loud, bySpeed, 2, (on, which));
        // (turned round - a few millimetres the other way: pushing in, or pulling back)
        const float Turn = 0.004f;
        if(t.Way != 1 && far < t.Turned - Turn) {
            t.Way = 1;
            if(t.PushedAt > 0) { var gap = now - t.PushedAt; if(gap > 0.15 && gap < 4) t.Rate = t.Rate <= 0 ? (float)(60 / gap) : t.Rate + ((float)(60 / gap) - t.Rate) * 0.4f; }
            t.PushedAt = now;
            if(inside > -0.03f) DemoEvent(on, DemoWhen.PushIn, where, holeAt, loud, bySpeed, 1, (on, which));
        } else if(t.Way != 2 && far > t.Turned + Turn) {
            t.Way = 2;
            if(inside > 0f) DemoEvent(on, DemoWhen.PullBack, where, holeAt, loud, bySpeed, 2, (on, which));
        }
        if(t.Way == 1) t.Turned = MathF.Min(t.Turned, far); else if(t.Way == 2) t.Turned = MathF.Max(t.Turned, far); else t.Turned = far;
        t.FarWas = far;
        t.InsideWas = inside;
    }

    internal sealed class DemoStroke { public float GripWas = float.NaN, Turned; public int Way; public double Seen; }
    private readonly Dictionary<HandHold, DemoStroke> demoStrokes = new();

    /// <summary>(The bone update, each stroking hand, every frame) up and down the shaft: each turn a stroke. Down to the
    /// base: "in"; up to the tip: "out".</summary>
    private void DemoStrokeNote(HandHold hold) {
        if(hold.Finger || !float.IsFinite(hold.GripT)) return;
        var now = clock.Elapsed.TotalSeconds;
        ByAddress.MakeRoom(demoShaftAt, 32, hold.Actor);
        demoShaftAt[hold.Actor] = (hold.GripPointWorld, DemoHands, now, 0, -1);
        if(!demoStrokes.TryGetValue(hold, out var s) || now - s.Seen > 1.0) {
            if(demoStrokes.Count > 16) demoStrokes.Clear();
            demoStrokes[hold] = s = new DemoStroke { GripWas = hold.GripT, Turned = hold.GripT, Seen = now };
            return;
        }
        s.Seen = now;
        var grip = hold.GripT;
        if(!soundPlayer.DpsHeard(hold.Actor)) { s.GripWas = grip; s.Turned = grip; return; }
        var bySpeed = Math.Clamp((hold.StrokeSpeed - 30f) / 120f, 0f, 1f);
        var loud = Math.Clamp(0.7f + hold.StrokeSpeed / 300f, 0.7f, 1.15f);
        const float Turn = 0.03f;
        if(s.Way != 1 && grip < s.Turned - Turn) { s.Way = 1; DemoEvent(hold.Actor, DemoWhen.PushIn, DemoHands, hold.GripPointWorld, loud, bySpeed, 1); }
        else if(s.Way != 2 && grip > s.Turned + Turn) { s.Way = 2; DemoEvent(hold.Actor, DemoWhen.PullBack, DemoHands, hold.GripPointWorld, loud, bySpeed, 2); }
        if(s.Way == 1) s.Turned = MathF.Min(s.Turned, grip); else if(s.Way == 2) s.Turned = MathF.Max(s.Turned, grip); else s.Turned = grip;
        s.GripWas = grip;
    }

    private readonly Dictionary<HandHold, DemoStroke> demoFingers = new();

    /// <summary>(The bone update, each fingering hand, every frame) in and out of her - or rubbing her: each turn a stroke.
    /// Deeper: "in"; back out: "out".</summary>
    private void DemoFingerNote(HandHold hold) {
        if(!hold.Finger || !hold.Stroking || hold.Releasing || !float.IsFinite(hold.GripT)) return;
        var now = clock.Elapsed.TotalSeconds;
        if(!demoFingers.TryGetValue(hold, out var s) || now - s.Seen > 1.0) {
            if(demoFingers.Count > 16) demoFingers.Clear();
            demoFingers[hold] = s = new DemoStroke { GripWas = hold.GripT, Turned = hold.GripT, Seen = now };
            return;
        }
        s.Seen = now;
        var grip = hold.GripT;
        if(!soundPlayer.DpsHeard(hold.Actor)) { s.GripWas = grip; s.Turned = grip; return; }
        var bySpeed = Math.Clamp((hold.StrokeSpeed - 30f) / 120f, 0f, 1f);
        var loud = Math.Clamp(0.7f + hold.StrokeSpeed / 300f, 0.7f, 1.15f);
        const float Turn = 0.05f;
        var at = hold.SurfaceWorld;
        if(s.Way != 1 && grip > s.Turned + Turn) { s.Way = 1; DemoEvent(hold.Actor, DemoWhen.PushIn, DemoFingers, at, loud, bySpeed, 1); }
        else if(s.Way != 2 && grip < s.Turned - Turn) { s.Way = 2; DemoEvent(hold.Actor, DemoWhen.PullBack, DemoFingers, at, loud, bySpeed, 2); }
        if(s.Way == 1) s.Turned = MathF.Max(s.Turned, grip); else if(s.Way == 2) s.Turned = MathF.Min(s.Turned, grip); else s.Turned = grip;
        s.GripWas = grip;
    }

    private double demoMyClimax = -1;
    private int demoMyThrobs;
    private readonly Dictionary<(nint, double), int> demoOtherThrobs = ByAddress.Map<(nint, double), int>(k => k.Item1);

    /// <summary>(The bone update, every frame, after the climax) the throbs of anyone coming: played where their shaft was
    /// last in something - a hole, the breasts, a hand, a mouth.</summary>
    private void SoundDemoTick() {
        var now = clock.Elapsed.TotalSeconds;
        void Throbs(nint who, double startedAt, ref int done) {
            var t = now - startedAt;
            var due = 0;
            while(due < ClimaxPulses.Length && t >= ClimaxPulses[due]) due++;
            if(due <= done) return;
            done = due;
            if(!soundPlayer.DpsHeard(who)) return;
            if(!demoShaftAt.TryGetValue(who, out var spot) || now - spot.When > 1.5) {
                // (in nothing - coming on their own: at the tip)
                if(!PenisTipWorld(who, false, out var tip, out _)) return;
                DemoEvent(who, DemoWhen.ClimaxThrob, DemoHands, tip, 1f, 0.5f, 0);
                return;
            }
            DemoEvent(who, DemoWhen.ClimaxThrob, spot.Where, spot.At, 1f, 0.5f, 0, spot.On != 0 ? (spot.On, spot.Which) : null);
        }
        if(SelfActor() is { } me && ClimaxOn) {
            if(demoMyClimax != climaxAt) { demoMyClimax = climaxAt; demoMyThrobs = 0; }
            Throbs(me.Address, climaxAt, ref demoMyThrobs);
        }
        foreach(var o in otherClimaxes) {
            if(now - o.At > ClimaxLength) continue;
            demoOtherThrobs.TryGetValue((o.Actor, o.At), out var done);
            Throbs(o.Actor, o.At, ref done);
            ByAddress.MakeRoom(demoOtherThrobs, 16, (o.Actor, o.At));
            demoOtherThrobs[(o.Actor, o.At)] = done;
        }
    }

    private double demoBeatNext;

    /// <summary>(Every frame, UI) the heartbeat sets: as you come - quickening through the climax sequence, pounding as
    /// you come, slowing as you rest; alone (the heart's Cum, or coming as you're taken), while you come and a little after.</summary>
    private void SoundDemoBeat() {
        // (only the climax you started - not coming alone, not one you're watching; only you hear it, in your ears)
        if(SelfLalafell) return;
        var now = clock.Elapsed.TotalSeconds;
        double t, build = 0, came = 0, rest = 0;
        if(SequenceYours) {
            t = now - seqAt;
            var i = 0;
            for(; i < TestSequence.Length && TestSequence[i].Mode != 2; i++) build += TestSequence[i].Length;
            if(i < TestSequence.Length) came = TestSequence[i].Length;
            if(i + 1 < TestSequence.Length) rest = TestSequence[i + 1].Length;
        } else if(SoloSeqOn) {
            // (fingering yourself, the heart pressed: your own climax - SoloClimax.cs)
            t = now - soloMine.At;
            build = SoloBuild; came = SoloCome; rest = SoloRest;
        } else return;
        if(t > build + came + rest) return;
        float gap, loud;
        if(t < build) { var k = (float)(t / Math.Max(build, 0.1)); gap = (float)(BeatCalm + (BeatFast - BeatCalm) * k); loud = 0.55f + 0.45f * k; }
        else if(t < build + came) { gap = (float)BeatFast * 0.95f; loud = 1f; }
        else { var k = (float)((t - build - came) / Math.Max(rest, 0.1)); gap = (float)(BeatFast + (BeatSlow - BeatFast) * k); loud = 1f - 0.85f * k; }
        if(t < 0.05) demoBeatNext = now;
        if(now < demoBeatNext) return;
        var bySpeed = Math.Clamp((float)((BeatSlow - gap) / (BeatSlow - BeatFast)), 0f, 1f);
        DemoEvent(0, DemoWhen.Heartbeat, 0, null, loud, bySpeed, 0);
        demoBeatNext = now + gap * (0.95 + 0.1 * demoRandom.NextDouble());
    }
}
