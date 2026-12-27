using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.Havok.Animation.Playback.Control.Default;

namespace GrabbySlappy;

// A sequence made out of a plain loop (the timeline window: Play the test sequence): the same few frames looping, only
// played at other speeds - slow, building, hard, in bursts, flat out - then eased into the deepest frame of a thrust
// (from the recording's depth) and held there, pumping a little on each throb as it comes (the climax's shots and the
// receiver's spasms fired with it); then slid to the shallowest frame to rest - barely rocking - and back at it.
// Everything you and the partner play goes by it together, so the two stay in step. On your screen only.
internal sealed class Sequence(Settings config, Scene scene, TimelineRecorder timeline, SharedClimax sharedClimax, Climaxes climaxes,
    DpsSpeeds dpsSpeeds, DpsSounds dpsSounds, Faces faces, Voices voices, PenisModes penisModes, AnimationSync animationSync, DpsFingers dpsFingers, StatCounts statCounts, DevKey devKey, Func<nint, bool> localOne, Action<double> captureStart) {
    private sealed class SeqPart {
        public required string Name { get; init; }
        public required double Length { get; init; }
        public float From { get; init; }   // (speed at its start and end - eased between)
        public float To { get; init; }
        public int Mode { get; init; }     // (0 played at speed, 1 bursts, 2 held deep and pumping, 3 resting at the shallowest)
        public float Mood { get; init; }   // (the faces: how far gone at least - a minus: calmed to that)
        public float Moans { get; init; } = 1f;
    }

    // (the start of a climax: from where it's going, speeding up - no pauses - to coming, resting, and back at it)
    private static readonly SeqPart[] TestSequence = {
        new() { Name = "Speeding up", Length = 4, From = 1.0f, To = 1.3f, Mood = 0.45f, Moans = 1.2f },
        new() { Name = "Hard", Length = 5, From = 1.3f, To = 1.5f, Mood = 0.6f, Moans = 1.5f },
        new() { Name = "Faster", Length = 3, From = 1.5f, To = 1.7f, Mood = 0.75f, Moans = 1.8f },
        new() { Name = "About to come", Length = 1.5, From = 1.7f, To = 1.85f, Mood = 0.9f, Moans = 2.2f },
        new() { Name = "Came", Length = 6, Mode = 2, Mood = 1f, Moans = 0.6f },
        new() { Name = "Rest", Length = 7, From = 0.75f, To = 0.75f, Mood = -0.35f, Moans = 0.35f },
        new() { Name = "Back at it", Length = 3, From = 0.75f, To = 1.0f, Mood = 0.4f, Moans = 1f },
    };

    internal static double Duration {
        get { var total = 0.0; foreach(var part in TestSequence) total += part.Length; return total; }
    }

    /// <summary>The climax's build-up: how long till you come.</summary>
    internal static double SequenceBuild() {
        double build = 0;
        foreach(var part in TestSequence) { if(part.Mode == 2) break; build += part.Length; }
        return build;
    }

    // The bone update reads one complete frame, even when the target or the pace changes.
    internal sealed record State(double StartedAt, int Part, double Since, nint Lead, nint WatchedLead,
        IReadOnlyList<nint> Group, float Speed, OralPace? MouthPace, float HeldFrame) {
        internal string PartName => Part < 0 ? string.Empty : TestSequence[Part].Name;
        internal HashSet<nint> Actors() => new(Group);
    }

    private volatile State? current;
    internal State? Now => current;
    private float seqBase = 1f;   // (the DPS speed it started from - already going fast, it comes on fast)
    private readonly Dictionary<nint, TimelineRecorder.SavedSpeed> seqSpeeds = new();
    private float seqFrame;                                          // (held: where - frames)
    private float seqHoldFrom, seqHoldTo;                            // (sliding into the hold: from where to where)
    private readonly HashSet<nint> seqGivers = ByAddress.Set(), seqTakers = ByAddress.Set();
    private double seqCameAt = -1;
    private int seqBeatTaker, seqBeatGiver;
    private double seqStrainAt;

    internal double StartedAt => Now?.StartedAt ?? -1;
    internal nint WatchedLead => Now?.WatchedLead ?? 0;
    internal IReadOnlyCollection<nint> Controlled => seqSpeeds.Keys;
    internal bool SequenceOn => Now != null;
    /// <summary>...and it's your climax: your heart pressed for it. A pair's that you're in: it plays, you don't come.</summary>
    internal bool SequenceYours => SequenceOn && sharedClimax.Yours;
    /// <summary>A pair's, in a DPS with you, still building up: your heart pressed now, you come with it too.</summary>
    internal bool SequenceJoinable => Now is { } playing && playing.WatchedLead == 0 && !sharedClimax.Yours && clock.Elapsed.TotalSeconds - playing.StartedAt < SequenceBuild();
    /// <summary>Whose chain the sequence plays: theirs you're watching - else yours (or your timeline target's).</summary>
    private nint SequenceLead(nint watched) => watched != 0 ? watched : timeline.TimelineSubject;
    /// <summary>Line-up runs before the sequence, so check the target again here.</summary>
    internal HashSet<nint>? SequencedActors() => Now is { } playing ? new(timeline.TimelineActors(SequenceLead(playing.WatchedLead), playing.WatchedLead)) : null;

    /// <summary><paramref name="by"/>: the pair whose heart it was - none: yours. <paramref name="watch"/>: in a DPS you're not in.</summary>
    internal void SequenceStart(nint by = 0, bool watch = false) {
        if(SequenceOn) SequenceStop();
        sharedClimax.Begin(by);
        if(by == 0) statCounts.CountClimax();   // (the big heart's climax: one for the stats)
        timeline.Stop();
        seqBase = watch ? dpsSpeeds.Watched(by) : dpsSpeeds.Base(config);
        var start = clock.Elapsed.TotalSeconds;
        var watched = watch ? by : 0;
        var lead = SequenceLead(watched);
        current = new(start, -1, start, lead, watched, timeline.TimelineActors(lead, watched).AsReadOnly(), 0, null, seqFrame);
        seqSpeeds.Clear();
        var total = Duration;
        if(devKey.IsDev() && LoggingOn) captureStart(total + 2);   // (the dev's, logging on: every frame of it written down - to see what went wrong)
    }

    internal void SequenceStop() {
        if(!SequenceOn) return;
        current = null;
        seqCameAt = -1;
        voices.Unpace();
        foreach(var (pointer, saved) in seqSpeeds) Release(pointer, saved);
        sharedClimax.Over();
    }

    private unsafe void Release(nint pointer, TimelineRecorder.SavedSpeed saved) {
        seqSpeeds.Remove(pointer);
        var c = saved.StillPlaying(pointer);
        if(c != null) dpsSpeeds.PlayAtOwn(saved.Actor, c, saved.Speed);
    }

    /// <summary>(Timing just given to the other plugin - AnimSync.cs) what it has of those: at their own speed again.</summary>
    internal void SequenceReleaseTimed(IEnumerable<nint> animHeld, IReadOnlyList<(nint Giver, nint Receiver, int Hole)> posed) {
        if(seqSpeeds.Count == 0) return;
        foreach(var actor in posed.SelectMany(p => new[] { p.Giver, p.Receiver }).Concat(animHeld).Distinct().ToList()) {
            if(!animationSync.HoldsSpeed(actor)) continue;
            foreach(var (pointer, saved) in seqSpeeds)
                if(saved.Actor == actor) Release(pointer, saved);
        }
    }

    /// <summary>The nearest frame ahead (from <paramref name="from"/>, going round) as deep as the deepest - or, shallow, as
    /// shallow as the shallowest. (Only within the next thrust - a loop of many thrusts isn't run through to find its
    /// deepest one.)</summary>
    internal static int SequenceFind(TimelineRecording? rec, int from, int frames, bool deep) {
        if(rec == null || rec.Depth.Length != frames) return from;
        // (how long a thrust is: the gap between the deep points - else a second's worth)
        var within = Math.Min(frames, SequenceThrust(rec, frames) + 2);
        var best = from;
        var bestDepth = deep ? float.MinValue : float.MaxValue;
        for(var step = 0; step < within; step++) {
            var i = (from + step) % frames;
            if(!rec.Seen[i]) continue;
            var d = rec.Depth[i];
            if(deep ? d > bestDepth + 1e-5f : d < bestDepth - 1e-5f) { bestDepth = d; best = i; }
        }
        return best;
    }

    /// <summary>How many frames one thrust takes (from the depth's ups and downs) - 30 if it can't tell.</summary>
    internal static int SequenceThrust(TimelineRecording rec, int frames) {
        float lo = float.MaxValue, hi = float.MinValue;
        for(var i = 0; i < frames; i++) if(rec.Seen[i]) { lo = MathF.Min(lo, rec.Depth[i]); hi = MathF.Max(hi, rec.Depth[i]); }
        if(hi - lo < 0.002f) return 30;
        var middle = (lo + hi) / 2;
        var crossings = 0;
        for(var i = 1; i < frames; i++) if(rec.Seen[i] && rec.Seen[i - 1] && rec.Depth[i - 1] < middle && rec.Depth[i] >= middle) crossings++;
        return crossings > 0 ? Math.Clamp(frames / crossings, 6, 120) : 30;
    }

    // During a hold the animation is paused. The recording gives us the frame to play.
    private static (int Part, double Into, float Speed) SequencePosition(double elapsed, float start) {
        var part = 0;
        var partStart = 0.0;
        while(part < TestSequence.Length && elapsed >= partStart + TestSequence[part].Length) { partStart += TestSequence[part].Length; part++; }
        if(part == TestSequence.Length) return (-1, 0, 0);
        var p = TestSequence[part];
        var into = elapsed - partStart;
        if(p.Mode is 2 or 3) return (part, into, 0);
        var ease = (float)Math.Clamp(into / p.Length, 0, 1);
        // (from the DPS speed it was going at: never slower than that on the way up; resting slower than it, and
        // back at it to it)
        var rest = MathF.Min(0.75f, start);
        // (already going faster than usual: it still builds from there - less the faster it was: 100% up to 185%,
        // 200% to about 265%, 300% to about 350%, 400% to 430%)
        float Climb(float at) {
            if(start <= 1f) return MathF.Max(at, start);
            var extra = 0.85f - 0.55f * Math.Clamp((start - 1f) / 3f, 0f, 1f);
            return start + extra * Math.Clamp((at - 1f) / 0.85f, 0f, 1f);
        }
        var (from, to) = p.Name switch {
            "Rest" => (rest, rest),
            "Back at it" => (rest, start),
            _ => (Climb(p.From), Climb(p.To)),
        };
        return (part, into, from + (to - from) * (ease * ease * (3 - 2 * ease)));
    }

    private static float SequenceTarget(TimelineRecording? rec, float frame, int frames, bool deep) {
        var target = SequenceFind(rec, (int)frame, frames, deep);
        return target < frame ? target + frames : target;   // (forward, round the loop - never backward)
    }

    private static (float Frame, float Seconds) SequenceHold(int part, double into, float from, float to, int frames, double rt) {
        var p = TestSequence[part];
        // held: slid into the deepest (or shallowest) frame, then pumping (or barely rocking) round it
        // (getting there: going on at the pace it had - coming: as fast as the last part, slowing into it; resting: slowly)
        var pace = p.Mode == 2 ? 1.85f * TimelineFps : 0.35f * TimelineFps;   // (frames a second)
        var reach = MathF.Max(to - from, 0.01f);
        var needs = reach / pace * 1.6f;                                     // (eased: a little longer than flat out)
        var slide = (float)Math.Clamp(into / needs, 0, 1);
        var eased = 1f - (1f - slide) * (1f - slide);                       // (fast to start, slowing as it arrives)
        var at = from + reach * eased;
        if(slide >= 1f) {
            var since = (float)(into - needs);
            if(p.Mode == 2) {
                // (in deep: pushed home on each of the receiver's waves - drifting back a few frames as it lets go - so
                // the push, the clench and the recoil are one moment, not two timers fighting; shallower as it goes on)
                var left = MathF.Max(0f, (float)p.Length - (float)needs);
                var fade = 1f - 0.6f * Math.Clamp(since / MathF.Max(left, 0.1f), 0f, 1f);
                float home;
                if(rt > ReceiverBuild) home = MathF.Min(1f, ReceiverWave(rt - ReceiverBuild) * 1.3f);
                else home = 0.5f + 0.5f * MathF.Cos(MathF.PI * 2f * since / 1.3f);
                at = to - 3.5f * fade * (1f - home) - 0.5f * (0.5f + 0.5f * MathF.Sin(since * 2.4f));
            } else {
                at = to + 1.2f * MathF.Sin(since * MathF.PI * 2f / 3.2f);
            }
        }
        return (at, ((at % frames) + frames) % frames / TimelineFps);
    }

    private State PlayingAt(State last, double now, int part, nint lead, float speed) {
        var group = timeline.TimelineActors(lead, last.WatchedLead);
        var same = lead == last.Lead && last.Group.SequenceEqual(group);
        if(same && last.Part == part && last.Speed == speed) return last;
        // A mouth keeps the last pace through a hold (Oral.cs).
        var mouth = last.MouthPace;
        if(TestSequence[part].Mode is 0 or 1)
            mouth = new(group, seqBase > 0.01f && float.IsFinite(speed) ? speed / seqBase : 1f);
        return new(last.StartedAt, part, last.Part == part ? last.Since : now, lead, last.WatchedLead,
            same ? last.Group : group.AsReadOnly(), speed, mouth, last.HeldFrame);
    }

    /// <summary>(Every frame, UI) the sequence a frame on: the speed set - or, held, the frame.</summary>
    internal unsafe void UpdateSequence() {
        if(Now is not { } last) return;
        var who = SequenceLead(last.WatchedLead);
        if(who == 0 || (last.WatchedLead != 0 && !ObjectAlive(who)) || TimelineBase(who, out var time, out var length) == null || length <= 0) { SequenceStop(); return; }
        var now = clock.Elapsed.TotalSeconds;
        var (part, into, speed) = SequencePosition(now - last.StartedAt, seqBase);
        if(part < 0) { SequenceStop(); if(LoggingOn) Log.Debug("[climax] sequence done"); return; }
        var playing = PlayingAt(last, now, part, who, speed);
        var p = TestSequence[part];
        foreach(var (pointer, saved) in seqSpeeds)
            if(!playing.Group.Contains(saved.Actor)) Release(pointer, saved);
        voices.Pace(playing.Group, p.Moans, p.Name == "About to come" ? now + p.Length - into : double.PositiveInfinity);
        SequenceMood(playing, now);
        var controls = Controls(playing.Group);
        if(p.Mode is 0 or 1) {
            if(!ReferenceEquals(playing, last)) current = playing;
            foreach(var (pointer, rate) in controls) {
                var c = (hkaDefaultAnimationControl*)pointer;
                var own = seqSpeeds.TryGetValue(pointer, out var s) ? s.Speed : 1f;
                c->PlaybackSpeed = AnimPace.From(rate, own) * playing.Speed;
            }
            return;
        }
        var frames = Math.Max(1, (int)MathF.Round(length * TimelineFps));
        if(part != last.Part) {
            seqHoldFrom = time * TimelineFps;
            seqHoldTo = SequenceTarget(timeline.SequenceRecording(who, frames), seqHoldFrom, frames, p.Mode == 2);
            current = playing;   // (first: a peak that fails isn't come to again the next frame)
            if(p.Mode == 2) Peak(playing.Group, playing.Since);
        }
        var (at, seconds) = SequenceHold(part, into, seqHoldFrom, seqHoldTo, frames, climaxes.Mine.ReceiverT(clock.Elapsed.TotalSeconds));
        seqFrame = at;
        if(at != playing.HeldFrame) playing = playing with { HeldFrame = at };
        if(!ReferenceEquals(playing, last)) current = playing;
        foreach(var (pointer, _) in controls) {
            var c = (hkaDefaultAnimationControl*)pointer;
            var duration = c->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration;
            if(!float.IsFinite(duration) || duration <= 0) continue;
            c->PlaybackSpeed = 0f;
            c->hkaAnimationControl.LocalTime = seconds % duration;
        }
    }

    private unsafe List<(nint At, float? Pace)> Controls(IReadOnlyList<nint> group) {
        // (only what plays this animation - the same length as it; the face's and the ears' own little ones left alone,
        // they came apart from the head held at another time)
        var controls = new List<(nint At, float? Pace)>();   // (Pace: the rate the other plugin has it at, if it does)
        foreach(var actor in group) {
            if(animationSync.HoldsSpeed(actor)) continue;   // (its playing's the other plugin's: it comes, at that speed)
            var rate = animationSync.AnimPaceOf(actor);
            if(TimelineBase(actor, out _, out var leadLength) == null) continue;
            foreach(var pointer in AnimationControls(actor)) {
                var c = (hkaDefaultAnimationControl*)pointer;
                var d = c->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration;
                if(!float.IsFinite(d) || MathF.Abs(d - leadLength) >= 0.05f) continue;
                controls.Add((pointer, rate));
                var binding = (nint)c->hkaAnimationControl.Binding.ptr;
                if(seqSpeeds.TryGetValue(pointer, out var saved) && rate == null) {
                    if(saved.Actor == actor && saved.Binding == binding) continue;
                    seqSpeeds.Remove(pointer);
                    // (another animation in a control that still goes at the speed we gave it: that isn't its own)
                    if(saved.Actor == actor && Now is { } last && (c->PlaybackSpeed == 0f || c->PlaybackSpeed == AnimPace.From(rate, saved.Speed) * last.Speed)) {
                        seqSpeeds[pointer] = saved with { Binding = binding };
                        continue;
                    }
                }
                if(rate != null || (float.IsFinite(c->PlaybackSpeed) && c->PlaybackSpeed > 0))
                    seqSpeeds[pointer] = new(actor, binding, AnimPace.Own(rate, dpsSpeeds.OwnSpeed(pointer, c->PlaybackSpeed)));
            }
        }
        return controls;
    }

    private void Peak(IReadOnlyList<nint> group, double now) {
        seqCameAt = now; seqBeatTaker = 0; seqBeatGiver = 0;
        seqGivers.Clear();
        seqTakers.Clear();
        foreach(var (from, on, which, _) in scene.Dps) {
            var reversed = climaxes.OralLicked(from, on, which) || dpsFingers.HandFingers(from, on, which);
            var (giver, taker) = reversed ? (on, from) : (from, on);
            if(group.Contains(giver)) seqGivers.Add(giver);
            if(group.Contains(taker)) seqTakers.Add(taker);
        }
        seqGivers.ExceptWith(seqTakers);
        // (only who comes here: a pair's face and voice go by their own climax, as it's sent - FaceDynamics.cs)
        var self = SelfActor()?.Address ?? 0;
        seqGivers.RemoveWhere(a => !sharedClimax.BroughtHere(a, self, YoursToBring(a)));
        seqTakers.RemoveWhere(a => !sharedClimax.BroughtHere(a, self, YoursToBring(a)));
        foreach(var actor in seqGivers) voices.Peak(actor, now, receiver: false);
        foreach(var actor in seqTakers) voices.Peak(actor, now, receiver: true);
        // (the climax with it: the shots if it's yours going in, the spasms if it's in you)
        SequenceCome();
        GuestsCome(group);
    }

    /// <summary>(GPose: everyone posed. Out of it: another plugin's own characters, which have no heart of their own to press)</summary>
    private bool YoursToBring(nint actor) => Client.IsGPosing || scene.IsGuest(actor);

    /// <summary>The sequence has built up: you come, if it's yours - nobody else with you. A pair's: they come, by their own
    /// plugin. (An older one's still comes with yours: it takes your heart as pressed for both.)</summary>
    private void SequenceCome() {
        if(!SequenceYours) return;
        var me = SelfActor()?.Address ?? 0;
        var giving = false; var givingInHole = false; var taking = false;
        foreach(var (from, on, which, _) in scene.Dps) {
            if(climaxes.OralLicked(from, on, which)) { if(from == me) taking = true; continue; }   // (licked: you take it; licking: nothing of yours in anything)
            if(from == me) { giving = true; if(!DpsLink.Hand(which) && which != DpsLink.Tits) givingInHole = true; }   // (between the breasts: out in the open, as in a hand)
            if(on == me && !DpsLink.Hand(which) && which != DpsLink.Tits) taking = true;
        }
        // (yours in a hole: it throbs, and it stays in there - nothing shot out; in a hand: it shoots; taking
        // it with one of your own: you shoot, from the moment you come)
        if(giving && PenisZone >= 0) climaxes.Start(inside: givingInHole);
        if(taking || climaxes.FingeredNow(me)) climaxes.StartReceiver();   // (fingered: your body comes - nothing shot)
        if(taking && !giving && penisModes.MeHasPenis) climaxes.Start();
        if(!Client.IsGPosing) {
            // (your hand, mouth or breasts on them - nothing of yours in it: your heart's still yours - as its Cum, SoloClimax)
            if(!taking && !climaxes.FingeredNow(me) && scene.Dps.Has(me)) {
                if(!penisModes.MeHasPenis) climaxes.StartReceiver();
                else if(!giving) climaxes.Start();
            }
            return;
        }
        // (GPose: the whole scene's yours, and nobody else's plugin sees it - the big heart is everyone's posed in it)
        // (your copy - in a hole, throbbing; in a hand, shooting)
        // (no penis on it - fingered, licked: nothing shot - its body comes, as yours would)
        // (an actor of yours the same - each once)
        {
            var cameHere = new HashSet<nint>();
            foreach(var (from, on, which, _) in scene.Dps) {
                if(!localOne(from) || (on != me && !localOne(on)) || !cameHere.Add(from)) continue;
                if(climaxes.OralLicked(from, on, which) || dpsFingers.HandFingers(from, on, which)) climaxes.StartOtherReceiver(from);
                if(!climaxes.OralLicked(from, on, which) && dpsFingers.Fingered(from) != true) climaxes.StartOther(from, !DpsLink.Hand(which) && which != DpsLink.Tits);
            }
        }
        climaxes.GposeGroupClimax(me);   // (GPose: the posed actors come too)
    }

    /// <summary>...and another plugin's own characters with you, as each would by their Cum. (GPose: done with everyone there)</summary>
    private void GuestsCome(IReadOnlyList<nint> group) {
        if(!SequenceYours || Client.IsGPosing) return;
        foreach(var actor in group) if(scene.IsGuest(actor)) climaxes.GposeActorClimax(actor);
    }

    /// <summary>The faces going with it: how far gone - and, coming, a face on
    /// each beat: the taker's on each of their waves, the giver's on each throb.</summary>
    private void SequenceMood(State playing, double now) {
        var group = playing.Group;
        var p = TestSequence[playing.Part];
        var me = SelfActor()?.Address ?? 0;
        foreach(var actor in group) faces.Drive(actor, sharedClimax.Mood(p.Mood, actor, me, YoursToBring(actor)));
        // (about to: strained, now and then)
        if(p.Name == "About to come" && now >= seqStrainAt) { seqStrainAt = now + 0.4; foreach(var actor in group) if(sharedClimax.IsOf(actor, me, YoursToBring(actor))) faces.Drive(actor, p.Mood, 3); }
        if(seqCameAt < 0) return;
        var since = now - seqCameAt;
        // (the taker: on each wave - as the spasms have them)
        while(seqBeatTaker < ReceiverWaves.Length && since >= ReceiverBuild + ReceiverWaves[seqBeatTaker]) {
            foreach(var actor in seqTakers) if(group.Contains(actor)) faces.Drive(actor, 1f, 1);
            seqBeatTaker++;
        }
        // (the giver: on each throb)
        while(seqBeatGiver < ClimaxPulses.Length && since >= ClimaxPulses[seqBeatGiver]) {
            foreach(var actor in seqGivers) if(group.Contains(actor)) faces.Drive(actor, 1f, 1);
            seqBeatGiver++;
        }
        // (resting: the glow after, once)
        if(p.Name == "Rest" && seqCameAt >= 0 && since > 0) {
            foreach(var actor in group) if(sharedClimax.IsOf(actor, me, YoursToBring(actor))) faces.Drive(actor, -0.35f, 2);
            seqCameAt = -1;
        }
    }

    /// <summary>(Every frame, UI) your heartbeat: only through a climax you've started - the DPS's, or your own - not one you're watching.</summary>
    internal void SoundBeat() {
        if(SelfLalafell) return;
        if(SequenceYours) {
            var came = Array.FindIndex(TestSequence, part => part.Mode == 2);
            dpsSounds.Beat(clock.Elapsed.TotalSeconds - StartedAt, SequenceBuild(), TestSequence[came].Length, TestSequence[came + 1].Length);
        } else if(climaxes.SoloSeqOn) climaxes.SoloBeat();
    }
}
