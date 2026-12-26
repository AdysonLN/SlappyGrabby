using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The DPS's own sounds beyond the impacts and moans: a hand stroking a shaft, a shaft between breasts, fingers pushing in, wet squelches in a
// hole (more of them, louder, the wetter it's got), throbs as it comes, and a heartbeat - in your ears only - through the climax you start.
// It's told each frame where a shaft or a hand is, and notices the strokes in it itself. Heard close up only; each on its own tick, loudness
// and distance (DPS settings, Sounds). All of it on the main thread: the bone update and the UI.
/// <param name="tip">Where someone's shaft ends, drawn or not. Null: they've none.</param>
internal sealed class DpsSounds(Settings yours, Sounds sounds, RecordedSounds recorded, Func<nint, Vector3?> tip) {
    private const float Far = 5f;
    private enum Place { Hole, Breasts, Hand, Mouth }
    private static Place PlaceOf(int which) => which switch { DpsLink.Mouth => Place.Mouth, DpsLink.Tits => Place.Breasts, DpsLink.LeftHand or DpsLink.RightHand => Place.Hand, _ => Place.Hole };

    private bool On => yours.Enabled && yours.SoundDps;

    private void Play(nint source, string sound, Vector3? at, float volume, float far) {
        if(volume <= 0.001f || recorded.Take(sound) is not { } clip) return;
        sounds.PlayClip(clip, at, Math.Clamp(volume, 0f, 2f), far, yours.RoomEcho, source);
    }

    // ---- how wet a hole is
    // (0..1: up with every stroke, more when it's come in - drying off over ten minutes)
    private readonly Dictionary<(nint On, int Which), (float Wet, double At)> holeWet = ByAddress.Map<(nint On, int Which), (float Wet, double At)>(k => k.On);
    private const float WetPerStroke = 0.025f, WetPerThrob = 0.06f;
    private const double WetDriesIn = 600;

    private float Wetter((nint On, int Which) hole, double now, float by) {
        var (wet, at) = holeWet.TryGetValue(hole, out var known) ? known : (0f, now);
        wet = Math.Clamp(wet - (float)((now - at) / WetDriesIn) + by, 0f, 1f);
        ByAddress.MakeRoom(holeWet, 32, hole);
        holeWet[hole] = (wet, now);
        return wet;
    }

    // ---- strokes
    private enum Turn { None, In, Out }

    /// <summary>Something going in and out, by how far out it is: when it turns round.</summary>
    private sealed class Turning(float far, double now) {
        private float turned = far;   // (the furthest it's got the way it goes)
        private Turn way;
        internal float Was { get; private set; } = far;
        internal double Seen = now;

        /// <summary>It's here now: turned in, or out - once it's gone back by more than <paramref name="least"/>.</summary>
        internal Turn To(float far, float least) {
            var to = way != Turn.In && far < turned - least ? Turn.In : way != Turn.Out && far > turned + least ? Turn.Out : Turn.None;
            if(to != Turn.None) way = to;
            turned = way switch { Turn.In => MathF.Min(turned, far), Turn.Out => MathF.Max(turned, far), _ => far };
            Was = far;
            return to;
        }
        /// <summary>...nobody minds which way.</summary>
        internal void Unheard(float far) => Was = turned = far;
    }

    private readonly Dictionary<(nint From, nint On), Turning> thrusts = ByAddress.Map<(nint From, nint On), Turning>(k => k.From, k => k.On);
    private readonly Dictionary<object, Turning> stroking = new(), fingering = new();
    // (where a shaft was last in something - its throbs there, as it comes)
    private readonly Dictionary<nint, (Vector3 At, Place Place, double When, (nint On, int Which) Hole)> shaftAt = ByAddress.Map<(Vector3 At, Place Place, double When, (nint On, int Which) Hole)>();

    private void ShaftIn(nint whose, Vector3 at, Place place, double now, (nint On, int Which) hole) {
        ByAddress.MakeRoom(shaftAt, 32, whose);
        shaftAt[whose] = (at, place, now, hole);
    }

    /// <summary>(The bone update, each shaft in a spot, every frame) how far its base is from the opening, against how long it is.</summary>
    internal void Thrust(nint from, nint on, int which, float far, float length, float weight, Vector3 at) {
        if(!float.IsFinite(far) || !float.IsFinite(length) || length < 0.01f) return;
        var now = clock.Elapsed.TotalSeconds;
        var place = PlaceOf(which);
        ShaftIn(from, at, place, now, (on, which));
        if(!thrusts.TryGetValue((from, on), out var t) || now - t.Seen > 1.0) {
            ByAddress.MakeRoom(thrusts, 32, (from, on));
            thrusts[(from, on)] = new(far, now);
            return;
        }
        var speed = MathF.Abs(far - t.Was) / (float)Math.Max(now - t.Seen, 0.001);
        t.Seen = now;
        if(weight < 0.5f || !(sounds.DpsHeard(on) || sounds.DpsHeard(from))) { t.Unheard(far); return; }
        var way = t.To(far, 0.004f);
        var inside = length - far;
        // (all the way out of it: nothing)
        if(way == Turn.None || inside <= (way == Turn.In ? -0.03f : 0f) || !On) return;
        var loud = Math.Clamp(0.65f + speed * 0.6f, 0.65f, 1.2f);
        if(place == Place.Hand) Stroked(on, at, loud);
        else if(place == Place.Breasts && yours.SndTitsOn) Play(on, "dps_stroke", at, yours.SndTitsVolume * loud, Sounds.HeardWithin(yours.SndTitsFar, Far));
        else if(place == Place.Hole && way == Turn.Out) {
            // (wetter: more often, and louder)
            var wet = Wetter((on, which), now, WetPerStroke);
            if(yours.SndSquelchOn && random.NextSingle() < 0.35f + 0.65f * wet)
                Play(on, "dps_squelch", at, yours.SndSquelchVolume * loud * (0.45f + 0.55f * wet), Sounds.HeardWithin(yours.SndSquelchFar, 3f));
        }
    }

    private void Stroked(nint by, Vector3 at, float loud) {
        if(yours.SndStrokeOn) Play(by, "dps_stroke", at, yours.SndStrokeVolume * loud, Sounds.HeardWithin(yours.SndStrokeFar, 8f));
    }

    /// <summary>(The bone update, each stroking hand, every frame) up and down the shaft: each turn a stroke.</summary>
    /// <param name="hand">Which hand: whatever's the same one each frame.</param>
    /// <param name="grip">Where along it, 0 at its base.</param>
    /// <param name="speed">Strokes a minute.</param>
    internal void Stroke(object hand, nint whose, float grip, Vector3 at, float speed) {
        if(!float.IsFinite(grip)) return;
        ShaftIn(whose, at, Place.Hand, clock.Elapsed.TotalSeconds, default);
        if(HandTurned(stroking, hand, whose, grip, 0.03f) != Turn.None && On) Stroked(whose, at, HandLoud(speed));
    }

    /// <summary>(The bone update, each fingering hand, every frame) in and out of her, or rubbing her: each push in.</summary>
    /// <param name="grip">How deep.</param>
    internal void Finger(object hand, nint whose, float grip, Vector3 at, float speed) {
        if(!float.IsFinite(grip)) return;
        if(HandTurned(fingering, hand, whose, -grip, 0.05f) == Turn.In && On && yours.SndFingerOn)
            Play(whose, "dps_finger", at, yours.SndFingerVolume * HandLoud(speed), Sounds.HeardWithin(yours.SndFingerFar, 5f));
    }

    private Turn HandTurned(Dictionary<object, Turning> hands, object hand, nint whose, float far, float least) {
        var now = clock.Elapsed.TotalSeconds;
        if(!hands.TryGetValue(hand, out var t) || now - t.Seen > 1.0) {
            if(hands.Count > 16) hands.Clear();
            hands[hand] = new(far, now);
            return Turn.None;
        }
        t.Seen = now;
        if(sounds.DpsHeard(whose)) return t.To(far, least);
        t.Unheard(far);
        return Turn.None;
    }

    private static float HandLoud(float speed) => Math.Clamp(0.7f + speed / 300f, 0.7f, 1.15f);

    // ---- coming
    private readonly Dictionary<(nint, double), int> throbs = ByAddress.Map<(nint, double), int>(k => k.Item1);

    /// <summary>(The bone update, every frame, after the climax) someone who's coming, since then: each throb once, where their shaft was last
    /// in something - a hole, the breasts, a hand, a mouth.</summary>
    internal void Throbs(nint who, double startedAt) {
        var now = clock.Elapsed.TotalSeconds;
        var due = 0;
        while(due < ClimaxPulses.Length && now - startedAt >= ClimaxPulses[due]) due++;
        if(due <= throbs.GetValueOrDefault((who, startedAt))) return;
        ByAddress.MakeRoom(throbs, 16, (who, startedAt));
        throbs[(who, startedAt)] = due;
        if(!On || !sounds.DpsHeard(who)) return;
        Vector3 at;
        if(shaftAt.TryGetValue(who, out var spot) && now - spot.When <= 1.5) {
            at = spot.At;
            if(spot.Place == Place.Hole) Wetter(spot.Hole, now, WetPerThrob);
        } else if(tip(who) is { } end) at = end;   // (in nothing - coming on their own: at the tip)
        else return;
        if(yours.SndThrobOn) Play(who, "dps_throb", at, yours.SndThrobVolume, Sounds.HeardWithin(yours.SndThrobFar, 10f));
    }

    // ---- your heart
    private const double BeatCalm = 0.75, BeatFast = 0.4, BeatSlow = 0.85;   // (s between beats: starting / coming / at the end)
    private double beatNext;

    /// <summary>One beat of your heart, in your own ears only.</summary>
    internal void Heart(float volume) => Play(0, "dps_heart", null, volume, 30f);

    /// <summary>(Every frame, UI) the heart in a climax you've started, <paramref name="t"/> seconds in: quickening as it builds, pounding as you
    /// come, slowing as you rest.</summary>
    internal void Beat(double t, double build, double came, double rest) {
        if(t > build + came + rest) return;
        float gap, loud;
        if(t < build) { var k = (float)(t / Math.Max(build, 0.1)); gap = (float)(BeatCalm + (BeatFast - BeatCalm) * k); loud = 0.55f + 0.45f * k; }
        else if(t < build + came) { gap = (float)BeatFast * 0.95f; loud = 1f; }
        else { var k = (float)((t - build - came) / Math.Max(rest, 0.1)); gap = (float)(BeatFast + (BeatSlow - BeatFast) * k); loud = 1f - 0.85f * k; }
        var now = clock.Elapsed.TotalSeconds;
        if(t < 0.05) beatNext = now;
        if(now < beatNext) return;
        if(On && yours.SndHeartOn) Heart(yours.SndHeartVolume * loud);
        beatNext = now + gap * (0.95 + 0.1 * random.NextDouble());
    }
}
