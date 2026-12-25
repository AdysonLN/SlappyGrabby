using System;
using System.Collections.Concurrent;
using System.Numerics;

namespace GrabbySlappy;

public sealed partial class Plugin {
    // Audio scheduling is on the UI thread. Only the bone update changes a face. Samples
    // are shared read-only with the sound cache, with no decoding on the render thread.
    private readonly ConcurrentQueue<(nint Actor, double Start, float[] Clip)> faceVoices = new();

    internal sealed partial class FaceMotion {
        public float[]? Clip;
        public double VoiceStart;
        public double ReceiverAt = -100, GiverAt = -100, BeatAt = -100, RestAt = -100, StrainAt = -100;
        public float Voice, Pace, Tension, Wave, Rest, Jaw, Lids, Brow;
        public float GazeSide, GazeUp, LidLift, LipRound, TongueReach, TongueCurl, TongueSide;
        public float TongueMix, MouthClearance;
        private float tongueProgress;
        private float stroke, phase, tonguePhase, tongueLag;
        private bool started;
        private int pass;
        private float rate;
        private double lastHit = -100;

        public Quaternion TurnEye(Quaternion current, Quaternion rest, float amount) {
            var glance = Quaternion.CreateFromYawPitchRoll(GazeSide * amount, -GazeUp * amount, 0);
            return Quaternion.Normalize(current * Quaternion.Inverse(rest) * glance * rest);
        }

        public Quaternion TurnTongue(Quaternion current, float weight) =>
            Quaternion.Normalize(current * Quaternion.CreateFromYawPitchRoll(TongueSide * weight, 0, TongueCurl * weight));

        private static float Unit(float x) => Math.Clamp(x, 0f, 1f);
        private static float Ease(float x) { x = Unit(x); return x * x * (3 - 2 * x); }
        private static float Follow(float current, float target, float dt, float attack, float release) =>
            current + (target - current) * (1f - MathF.Exp(-dt / (target > current ? attack : release)));

        public void Impact(FaceMood m, double now, float speed) {
            var gap = now - lastHit;
            // Same-frame contacts contribute the strongest hit, never an infinite cadence.
            if(gap > .055) {
                rate = Unit((float)((1.3 - gap) / 1.08));
                lastHit = now;
            }
            var force = .12f + .88f * MathF.Sqrt(Unit(speed / 3f));
            m.ImpactStrength = gap <= .055 ? MathF.Max(m.ImpactStrength, force) : force;
            m.LastImpact = now;
        }

        // A short RMS window follows individual syllables, including silence within a take.
        // Stride through it to keep the work bounded even with several voices playing.
        private float VoiceLevel(double now) {
            if(Clip is not { Length: > 0 } samples) return 0;
            var time = now - VoiceStart;
            if(time < 0) return 0;
            if(time >= samples.Length / (double)SoundRate) { Clip = null; return 0; }
            var first = (int)(time * SoundRate);
            var end = Math.Min(samples.Length, first + SoundRate / 25);
            var sum = 0f;
            var n = 0;
            for(int i = first; i < end; i += 8) { sum += samples[i] * samples[i]; n++; }
            if(n == 0 || !float.IsFinite(sum)) return 0;
            var rms = MathF.Max(0, MathF.Sqrt(sum / n) - .002f);
            return rms / (rms + .054f);
        }

        private static float Pulse(double t, float rise, float fall) =>
            t < 0 || t > 2 ? 0f : t < rise ? Ease((float)t / rise) : MathF.Exp(-(float)(t - rise) / fall);

        public void Advance(FaceMood m, double now, float dt, float receiverWave, bool demo) {
            if(m.Idle) {
                if(m.Style is { } style && IdleLookFor(style.Id) is { } look) AdvanceIdle(m, look, now, dt);
                else {
                    idleLook = null;
                    GazeSide = GazeUp = 0;
                    AdvanceTongue(m, dt, 0, 0, 0);
                }
                var sign = m.Sign;
                if(sign.Weight > 0) {
                    if(idleLook == null) { GazeSide = sign.Yaw; GazeUp = sign.Up; }
                    var keep = 1 - sign.Weight;
                    MouthClearance = MouthClearance * keep + sign.Clearance * sign.Weight;
                    TongueReach = TongueReach * keep + sign.Reach * sign.Weight;
                    TongueMix = TongueMix * keep + sign.Reach * sign.Weight;
                    TongueCurl = TongueCurl * keep + sign.Curl * sign.Weight;
                    TongueSide = TongueSide * keep + sign.Side * sign.Weight;
                }
                Jaw = sign.Open * sign.Weight;
                return;
            }
            idleLook = null;
            var since = now - m.LastImpact;
            stroke = Follow(stroke, Unit(m.StrokeRate / 240f), dt, .11f, .36f);
            Pace = Follow(Pace, MathF.Max(stroke, now - lastHit < .72 ? rate : 0f), dt, .18f, .52f);
            var force = m.ImpactStrength;
            var hit = Pulse(since, .135f - .085f * force, .29f - .14f * Pace) * force;
            m.Kick = Follow(m.Kick, hit, dt, .037f, .085f);

            var received = now - ReceiverAt;
            var given = now - GiverAt;
            var taking = received >= 0 && received < ReceiverBuild + ReceiverPeak;
            var giving = given >= 0 && given < ClimaxLength;
            var wave = taking ? receiverWave : 0f;
            if(giving) for(var i = 0; i < ClimaxPulses.Length; i++)
                wave = MathF.Max(wave, ClimaxPulseStrength[i] * Pulse(given - ClimaxPulses[i], .15f, .28f));
            // A sequence can signal the same beat as the body. Prefer the actual body timing.
            if(!taking && !giving && BeatAt > RestAt) wave = Pulse(now - BeatAt, .17f, .38f);
            Wave = Follow(Wave, wave, dt, .042f, .13f);
            var tight = MathF.Max(taking ? Ease((float)(received / ReceiverBuild)) : 0f, giving ? Ease((float)(given / .3)) : 0f);
            tight = MathF.Max(tight, .6f * Pulse(now - StrainAt, .2f, .5f));
            Tension = Follow(Tension, tight, dt, .12f, .5f);
            var restStart = Math.Max(RestAt, Math.Max(ReceiverAt + ReceiverBuild + ReceiverPeak, GiverAt + ClimaxLength));
            var restTime = (float)(now - restStart);
            Rest = restTime < 0 || BeatAt > restStart ? 0 : Ease(restTime / .5f) * (1 - Ease((restTime - 1) / 3));

            // Single-style dev previews use silent synthetic phrases. Live actors use their own take.
            var speaking = demo ? Pulse(since - .18, .16f, .33f) * (.28f + .62f * force) : VoiceLevel(now);
            Voice = Follow(Voice, speaking, dt, .045f, .12f);
            var energy = Unit((m.ArousalShown - .15f) / .85f);
            if(!demo) energy = .7f * energy + .3f * m.VoiceEnergy;
            var activity = (.22f + .78f * energy) * (1f - Rest * .65f);
            var pressure = m.Kick * (m.Giver ? .75f : 1f);
            // Focus, glance, lift, release. Integrate time so changing speed never jumps to a new pose.
            if(!started) {
                phase = (float)(now * .213 % 1);
                tonguePhase = phase * MathF.Tau;
                started = true;
            }
            var beat = m.Style?.Preview?.Beat;
            var drive = Unit(.34f * energy + .46f * Pace + .18f * Voice + .4f * Tension + .21f * Wave);
            var tempo = beat switch { FaceBeat.Slow => .78f, FaceBeat.Laugh => 1.18f, FaceBeat.Flutter => 1.08f, _ => 1f };
            phase += dt * (.15f + .31f * drive) * tempo * (1f - .42f * Rest);
            if(phase >= 1) { phase -= 1; pass = (pass + 1) % 4; }
            var side = (pass & 1) == 0 ? 1f : -1f;
            var glance = Ease((phase - .07f) / .04f) * (1 - Ease((phase - .22f) / .065f));
            var rise = Ease((phase - .29f) / .2f) * (1 - Ease((phase - .57f) / .24f));
            var returnLook = Ease((phase - .74f) / .055f) * (1 - Ease((phase - .85f) / .09f));
            var rolled = m.Style?.Flutter > 0 || beat == FaceBeat.Flutter;
            var focus = 1 - .6f * Rest;
            var yaw = side * (glance * (pass < 2 ? .085f : .054f) - .042f * returnLook);
            var lift = (.046f + .095f * drive) * rise + .05f * pressure + .073f * Wave - .042f * returnLook;
            GazeSide = Follow(GazeSide, yaw * focus, dt, .045f, .055f);
            GazeUp = Follow(GazeUp, (rolled ? .5f : 1f) * lift * focus - .043f * Rest, dt, .08f, .15f);
            LidLift = Follow(LidLift, (.26f * glance + .19f * returnLook) * (1 - Tension), dt, .06f, .14f);
            var breath = rise * (.7f + .3f * drive);
            LipRound = Follow(LipRound, Unit(.24f * rise + .3f * Voice + .16f * Wave), dt, .11f, .18f);
            Jaw = Follow(Jaw, Unit(.78f * Voice + .28f * pressure + .13f * Tension + .5f * Wave +
                activity * (.25f * breath + .1f * Pace) + .1f * stroke), dt, .055f, .16f);
            Lids = Follow(Lids, Unit(.24f * Voice + .35f * pressure + .26f * Tension + .55f * Wave + .26f * Rest +
                (.16f + .25f * drive) * rise + .12f * returnLook), dt, .045f, .21f);
            Brow = Follow(Brow, Unit(.5f * pressure + .3f * Voice + .31f * Tension + .4f * Wave + .1f * Pace), dt, .032f, .19f);
            AdvanceTongue(m, dt, drive, rise, pressure);
        }

        private void AdvanceTongue(FaceMood m, float dt, float drive, float rise, float pressure) {
            // The tip trails the jaw. Keep it inside a closed mouth, and give extended
            // tongue styles a longer reach and a visible withdrawal between phrases.
            tonguePhase = (tonguePhase + dt * (1.7f + 3.6f * drive)) % MathF.Tau;
            tongueLag = Follow(tongueLag, Unit(Jaw + .27f * rise + .24f * stroke), dt, .16f, .22f);
            // Open the lips before extending. On the way back the tongue clears them first.
            tongueProgress = Unit(tongueProgress + dt * (m.TongueWanted ? 3f : -4f));
            MouthClearance = Ease(tongueProgress / .6f);
            TongueMix = Ease((tongueProgress - .4f) / .6f);
            var captured = m.Style?.CapturedTongue == true;
            TongueReach = TongueMix * (captured ? .56f + .44f * tongueLag : .84f + .16f * tongueLag);
            var flex = TongueMix * (.6f + .4f * tongueLag) * (captured ? 1f : .65f);
            TongueCurl = flex * (.14f * MathF.Sin(tonguePhase - .6f) + .09f * Wave - .08f * pressure);
            TongueSide = flex * .094f * MathF.Sin(tonguePhase * 2);
        }
    }

    // Use the existing body clocks even for a standalone climax, and keep a pair's
    // timing separate from ours. An existing interaction still owns the role and mouth.
    private void NoteFaceClimaxes(double now, Action<nint, bool, bool> mood) {
        void Note(nint actor, double start, bool giver) {
            if(actor == 0 || start > now || now - start > (giver ? ClimaxLength : ReceiverBuild + ReceiverPeak)) return;
            if(!faceMoods.TryGetValue(actor, out var face) || !face.In) {
                if(!ObjectAlive(actor) || DrawnLalafell(actor)) return;
                mood(actor, giver, false);
                if(!faceMoods.TryGetValue(actor, out face)) return;
            }
            if((giver ? face.Motion.GiverAt : face.Motion.ReceiverAt) != start)
                moanPeaks.Enqueue((actor, start, !giver));
            if(giver) face.Motion.GiverAt = start;
            else face.Motion.ReceiverAt = start;
        }
        if((now - receiverClimaxAt < ReceiverLength || (cumSource == 0 && now - climaxAt < ClimaxLength)) && SelfActor() is { } self) {
            Note(self.Address, receiverClimaxAt, false);
            if(cumSource == 0) Note(self.Address, climaxAt, true);
        }
        foreach(var other in otherClimaxes) Note(other.Actor, other.At, true);
        if(!soloRuns.IsEmpty) foreach(var (actor, run) in soloRuns) Note(actor, run.At + (run.SpasmOnly ? 0 : SoloBuild), false);
    }

    internal static (float Jaw, float Lids, float Brow) FaceResponse(FaceMood m) {
        var f = m.Motion;
        var beat = m.Style?.Preview?.Beat;
        var mouth = beat switch {
            FaceBeat.Laugh => .78f, FaceBeat.Slow => .58f, FaceBeat.Surprise => .86f,
            _ => m.Style == null ? .91f : .69f
        };
        // Keep enough of a deliberately open mouth to support the tongue.
        if(m.TongueWanted) mouth *= .55f;
        var lids = beat switch {
            FaceBeat.Surprise => .3f, FaceBeat.Slow => .75f,
            _ => m.Style?.Blinks == false ? .38f : .62f
        };
        return (mouth * f.Jaw, lids * f.Lids, (m.Style == null ? .76f : .53f) * f.Brow);
    }

    // Prepare the small overlay poses once. Eyeball direction and tongue placement
    // remain the chosen style's, even at full voice.
    internal static class FaceLayers {
        public static readonly FaceDelta[] Open = Array.FindAll(FaceMoan, d => PreviewRegion(d.Bone) == FaceRegion.Mouth);
        public static readonly FaceDelta[] Gasp = Array.FindAll(FaceGasp, d => PreviewRegion(d.Bone) == FaceRegion.Mouth);
        public static readonly FaceDelta[] Wide = Array.FindAll(FaceGasp, d => PreviewRegion(d.Bone) == FaceRegion.Eyes);
        public static readonly FaceDelta[] Tongue = Array.FindAll(FaceAhegao, d => PreviewRegion(d.Bone) == FaceRegion.Tongue);
        public static readonly FaceDelta[] TongueMouth = Array.FindAll(
            MixFace((FaceAhegao, 1f, "upperlip=0.3,lowerlip=0.8")), d => PreviewRegion(d.Bone) == FaceRegion.Mouth);
        public static readonly FaceDelta[] Tense = Array.FindAll(FaceWince, d => PreviewRegion(d.Bone) is FaceRegion.Brows or FaceRegion.Cheeks);
        public static readonly FaceDelta[] Focus = Array.FindAll(FaceGiverStrain, d => PreviewRegion(d.Bone) is FaceRegion.Brows or FaceRegion.Cheeks);
        public static readonly FaceDelta[] Release = Array.FindAll(FaceRelaxed, d => PreviewRegion(d.Bone) != FaceRegion.Eyes);
    }
}
