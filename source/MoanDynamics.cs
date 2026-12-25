using System;
using System.Collections.Generic;

namespace GrabbySlappy;

public sealed partial class Plugin {
    // HandDps and the scheduler run on the UI thread. Publish a finished snapshot
    // to the bone update so faces never enumerate a collection being changed.
    private readonly Dictionary<nint, float> moanStrokeRates = new();
    private volatile Dictionary<nint, (float Stroke, float Energy)> faceActivity = new();

    internal sealed class MoanVoice {
        public int Last = -1;
        public float Energy, TakeEnergy;
        public double ClipEnd;
        private double updated, nextIdle, busyUntil, playAt = -1, lastHit = -10, lastStart = -10, delayLimit = -1;
        private float hit, heat, cadence;
        private readonly Dictionary<nint, double> partners = new();
        private double peakAt = -100;
        private bool receiving;
        private int nextBeat;

        public MoanVoice(double now, Random rng) {
            updated = now;
            nextIdle = now + 1 + rng.NextDouble() * 2;
        }

        // All contacts during a frame feed one reaction. Count distinct recent
        // partners, without counting two hands or duplicate contacts twice.
        public void Impact(double now, nint partner, float speed, float depth) {
            if(!float.IsFinite(speed) || !float.IsFinite(depth) || speed <= 0) return;
            if(partner != 0) {
                if(partners.Count >= 32 && !partners.ContainsKey(partner)) partners.Clear();
                partners[partner] = now;
            }
            var force = MathF.Sqrt(Math.Clamp(speed / 2.4f, 0, 1));
            hit = MathF.Max(hit, .08f + .66f * force + .26f * Math.Clamp(depth, 0, 1));
        }

        // Body and timeline can announce the same peak. A dual-role actor
        // follows the receiver's waves, with just one voice throughout.
        public void Peak(double start, bool receiver) {
            if(start < peakAt - .5 || (Math.Abs(start - peakAt) <= .5 && (receiving || !receiver))) return;
            peakAt = start;
            receiving = receiver;
            nextBeat = 0;
            playAt = delayLimit = -1;
        }

        public void Pause() {
            playAt = delayLimit = -1;
            hit = 0;
        }

        // Separate coincident starts in the same scene. Allow different actors
        // to speak together, and keep the delay bounded even in a large group.
        public bool Stagger(nint actor, double now, Dictionary<nint, MoanVoice> voices, HashSet<nint> sequence, Random rng) {
            if(delayLimit >= 0 && now >= delayLimit) return false;
            foreach(var (other, voice) in voices) {
                if(actor == other || now - voice.lastStart >= .09) continue;
                var linked = sequence.Contains(actor) && sequence.Contains(other);
                foreach(var (partner, seen) in partners) {
                    if(now - seen > 2) continue;
                    if(partner == other || (voice.partners.TryGetValue(partner, out var shared) && now - shared < 2)) {
                        linked = true;
                        break;
                    }
                }
                if(!linked) continue;
                if(delayLimit < 0) delayLimit = now + .22;
                playAt = Math.Min(delayLimit, voice.lastStart + .10 + .045 * rng.NextDouble());
                return true;
            }
            return false;
        }

        public void BreatheUntil(double time) {
            delayLimit = -1;
            busyUntil = time;
        }

        public bool Due(double now, float rate, float pace, float stroke, Random rng) {
            var dt = (float)Math.Clamp(now - updated, 0, 2);
            updated = now;
            var gap = now - lastHit;
            var contact = hit > 0 && gap >= .075;
            heat *= MathF.Exp(-dt / 1.15f);
            if(contact) {
                if(gap < 2) {
                    var tempo = Math.Clamp((float)(1 / gap) / 3.5f, 0, 1);
                    cadence += (tempo - cadence) * .55f;
                } else cadence = 0;
                lastHit = now;
                heat = MathF.Min(1, heat + .055f + .24f * hit);
            } else if(gap > .65) cadence *= MathF.Exp(-dt * 2.2f);
            int active = 0;
            foreach(var seen in partners.Values) if(now - seen < 1.25) active++;
            var group = Math.Clamp(active - 1, 0, 2) * .075f;
            var motion = MathF.Max(cadence, Math.Clamp(stroke / 240f, 0, 1));
            var target = Math.Clamp(.66f * heat + .34f * motion + group, 0, 1);
            var since = now - peakAt;
            var duration = receiving ? ReceiverBuild + ReceiverPeak : ClimaxLength;
            var peak = since >= 0 && since < duration;
            var recovery = since >= duration && since < duration + 3;
            if(peak) target = 1;
            else if(recovery || pace < .5f) target *= .28f;
            else if(pace > 1) target = MathF.Max(target, Math.Clamp((pace - 1) * .79f, 0, .96f));
            Energy += (target - Energy) * (1 - MathF.Exp(-dt * (target > Energy ? 4.5f : recovery ? 2.5f : .95f)));

            var strength = hit;
            hit = 0;
            var often = Math.Clamp(rate, .1f, 2f) * 2f;
            if(peak) {
                var times = receiving ? ReceiverWaves : ClimaxPulses;
                var weights = receiving ? ReceiverWaveStrength : ClimaxPulseStrength;
                var elapsed = since - (receiving ? ReceiverBuild : 0);
                while(nextBeat < times.Length && elapsed >= times[nextBeat]) {
                    var i = nextBeat++;
                    if(elapsed - times[i] > .25 || playAt >= 0) continue;
                    // A wave can shorten a breath, never play over a clip. Drop
                    // missed beats instead of queuing a backlog after the peak.
                    var start = Math.Max(now + .03 + rng.NextDouble() * .075, ClipEnd + .11 / often);
                    if(start - now > .32 || (i > 0 && rng.NextDouble() > (.48 + .52 * weights[i]) * often)) continue;
                    playAt = start;
                    TakeEnergy = .67f + .33f * weights[i];
                }
            } else if(playAt < 0 && now >= busyUntil && now >= ClipEnd) {
                var chance = (.12f + .46f * strength + .27f * Energy + group) * often * pace;
                if(contact && rng.NextDouble() < Math.Min(.94, chance * (recovery ? .25 : 1))) {
                    playAt = now + .055 + (.21 - .14 * Energy) * rng.NextDouble();
                    TakeEnergy = Math.Clamp(.75f * Energy + .25f * strength, 0, 1);
                } else if(now >= nextIdle) {
                    playAt = now;
                    TakeEnergy = Energy * .72f;
                }
            }
            if(playAt < 0 || now < playAt || now < ClipEnd) return false;
            playAt = -1;
            return true;
        }

        public void Started(double now, double length, float rate, float pace, Random rng) {
            var often = Math.Clamp(rate, .1f, 2f) * 2 * pace;
            delayLimit = -1;
            lastStart = now;
            ClipEnd = now + length;
            busyUntil = ClipEnd + (.32 + .98 * rng.NextDouble()) * (1 - .63 * Energy) / often;
            nextIdle = busyUntil + (2.6 + 4 * rng.NextDouble()) * (1 - .45 * Energy) / often;
        }
    }
}
