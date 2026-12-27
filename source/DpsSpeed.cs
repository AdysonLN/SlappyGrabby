using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FFXIVClientStructs.Havok.Animation.Playback.Control.Default;

namespace GrabbySlappy;

// The DPS window's Speed (0 to 400%): how fast you and whoever's in a DPS with you play it - the animation each of you
// plays (only the one that is the DPS: the face's and ears' own little ones left be), the two kept in step. Shared:
// your partner's plugin plays it at your speed too, unless they've set one of their own. The climax sequence starts
// from it - already going fast, it comes on fast.
/// <summary>How fast every DPS on your screen goes, and each animation's own speed under it. Settings are handed in, none kept.</summary>
/// <param name="styleFor">Somebody's settings of their own: a pair's as sent, an actor's.</param>
/// <param name="by">What of somebody's animation is the other plugin's.</param>
internal sealed class DpsSpeeds(Scene scene, Dictionary<string, RemotePlayer> remotes, Func<nint, RemotePlayer?> remoteFor, Func<nint, RemotePlayer?> styleFor, Func<nint, AnimBy> by) {
    // LineUps.Hold reads this from the render hook while the UI updates speeds.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, float> ownSpeeds = new();
    private readonly Dictionary<nint, (nint Actor, nint Binding)> whose = new();
    // (the speed's one for the whole group: whoever changes it last, everyone in it goes by - and sees it. Each change
    // counted and sent; a pair's newer change taken on as yours. Back to 100% as a DPS starts and ends)
    private int seq;
    private float seen = 1f;
    private bool inGroup;
    private volatile nint[] pacing = [];   // (whose speed or time is written here now - as the last frame drawn had it)

    /// <summary>The speed the DPS goes at now: yours - or, left at 100%, a partner's who set one.</summary>
    internal float Now(List<nint> group, Settings yours) {
        var mine = Math.Clamp(yours.DpsSpeed, 0f, 4f);
        if(MathF.Abs(mine - 1f) > 0.005f || Client.IsGPosing) return mine;   // (GPose: the slider's, for every DPS posed there)
        // (a pair's changes are taken on as yours - so yours it is: their old one, not caught up yet, isn't. An older
        // plugin's, that doesn't count its changes - or an actor of yours set to its own: theirs, left at 100% here)
        foreach(var actor in group)
            if(styleFor(actor) is { } remote && (remote.Speed.DpsSpeedSeq < 0 || remoteFor(actor) == null) && MathF.Abs(remote.Speed.DpsSpeed - 1f) > 0.005f) return remote.Speed.DpsSpeed;
        return 1f;
    }

    /// <summary>You and whoever's in a DPS with you (your copy too, if it's in one with you).</summary>
    internal List<nint> Group() {
        var group = new List<nint>();
        var me = SelfActor()?.Address ?? 0;
        if(me == 0) return group;
        if(Client.IsGPosing) {   // (GPose: every DPS posed there - yours or not)
            foreach(var (from, on, _, _) in scene.Dps) {
                if(!group.Contains(from)) group.Add(from);
                if(!group.Contains(on)) group.Add(on);
            }
            return group;
        }
        return ChainOf(scene, me, withSelf: false);
    }

    /// <summary>Everyone in a DPS chain with this one - in them, them in, and on through whoever those are in or have in
    /// them (two in one, one of them in a third: all three). Empty: in none.</summary>
    internal static List<nint> ChainOf(Scene scene, nint who, bool withSelf) {
        var group = new List<nint>();
        if(who == 0) return group;
        var queue = new Queue<nint>();
        queue.Enqueue(who);
        var seen = new HashSet<nint> { who };
        while(queue.Count > 0) {
            var at = queue.Dequeue();
            foreach(var (from, on, _, _) in scene.Dps) {
                var other = from == at ? on : on == at ? from : 0;
                if(other == 0 || !seen.Add(other)) continue;
                queue.Enqueue(other);
            }
        }
        if(seen.Count == 1 && !withSelf) return group;
        group.Add(who);
        foreach(var a in seen) if(a != who) group.Add(a);
        return group;
    }

    private double groupAt;   // (when anyone was last in one with you)

    /// <summary>(Every frame, UI - after the sequence) the DPS played at the speed set; back as it was when it's over.</summary>
    /// <param name="sequenced">Whom the climax sequence plays. Null: it's not on.</param>
    /// <param name="controlled">The animations it has.</param>
    /// <param name="lostOne">Someone in a DPS of yours is out of sight a moment.</param>
    /// <returns>The speed set was put back to 100%: to be saved.</returns>
    internal unsafe bool Update(Settings mine, HashSet<nint>? sequenced, IReadOnlyCollection<nint> controlled, bool lostOne) {
        var reset = false;
        var group = mine.Enabled ? Group() : new List<nint>();
        // (a DPS started or over: 100% again. Someone in it out of sight a moment: not over - they go on at the speed set)
        var now = clock.Elapsed.TotalSeconds;
        if(group.Count > 0) groupAt = now;
        var paused = mine.Enabled && group.Count == 0 && inGroup && now - groupAt < DpsLinks.GraceSeconds &&
            (lostOne || remotes.Values.Any(r => r.Owner == 0 && r.Dps.Said.Count > 0));
        if((group.Count > 0) != inGroup && !paused) {
            inGroup = group.Count > 0;
            if(MathF.Abs(mine.DpsSpeed - 1f) > 0.005f) { mine.DpsSpeed = 1f; reset = true; }
            seen = 1f;
            foreach(var r in remotes.Values) r.Speed.DpsSpeedSeqSeen = r.Speed.DpsSpeedSeq;   // (their changes before this: not taken on)
        }
        // (changed here - the slider, the heart's wheel: counted, sent)
        if(MathF.Abs(mine.DpsSpeed - seen) > 0.0001f) { seq++; seen = mine.DpsSpeed; }
        // (a pair in it with you changed it since: theirs taken on - shown here too)
        foreach(var actor in group)
            if(remoteFor(actor) is { Speed.DpsSpeedSeq: >= 0 } r && r.Speed.DpsSpeedSeq != r.Speed.DpsSpeedSeqSeen) {
                r.Speed.DpsSpeedSeqSeen = r.Speed.DpsSpeedSeq;
                if(MathF.Abs(mine.DpsSpeed - r.Speed.DpsSpeed) > 0.0001f) { mine.DpsSpeed = r.Speed.DpsSpeed; seen = r.Speed.DpsSpeed; }
            }
        // each DPS chain on your screen at its speed: yours - and, near you, others' (pairs': the speed they're going at,
        // as they see it). One the sequence has: left to it
        var wanted = new Dictionary<nint, (nint Actor, float Speed)>();
        var done = new HashSet<nint>();
        void Chain(List<nint> chain, float speed) {
            foreach(var actor in chain) done.Add(actor);
            if(MathF.Abs(speed - 1f) <= 0.005f) return;
            if(sequenced != null && chain.Exists(sequenced.Contains)) return;
            foreach(var actor in chain) {
                if(by(actor).Speed) continue;   // (how fast it plays: the other plugin's)
                var lead = TimelineBase(actor, out _, out var leadLength);
                if(lead == null) continue;
                foreach(var pointer in AnimationControls(actor)) {
                    var c = (hkaDefaultAnimationControl*)pointer;
                    if(MathF.Abs(c->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration - leadLength) < 0.05f)
                        wanted[pointer] = (actor, speed);
                }
            }
        }
        if(group.Count > 0) Chain(group, Now(group, mine));
        if(mine.Enabled && !Client.IsGPosing)
            foreach(var (from, _, _, _) in scene.Dps) {
                if(done.Contains(from)) continue;
                var chain = ChainOf(scene, from, withSelf: true);
                Chain(chain, ChainSpeed(chain));
            }
        foreach(var pointer in new List<nint>(whose.Keys)) {
            // (paced by the other plugin: what's kept as its own is 1, whatever it was found at)
            if(by(whose[pointer].Actor).Pace is { } rate) ownSpeeds[pointer] = AnimPace.Own(rate, 1f);
            if(wanted.ContainsKey(pointer) || (sequenced != null && controlled.Contains(pointer))) continue;
            Release(pointer);
        }
        foreach(var (pointer, target) in wanted) {
            var c = (hkaDefaultAnimationControl*)pointer;
            var owner = (target.Actor, (nint)c->hkaAnimationControl.Binding.ptr);
            var pace = by(target.Actor).Pace;
            if(!whose.TryGetValue(pointer, out var previous) || previous != owner) {
                ownSpeeds[pointer] = AnimPace.Own(pace, c->PlaybackSpeed);
                whose[pointer] = owner;
            }
            c->PlaybackSpeed = AnimPace.From(pace, ownSpeeds[pointer]) * target.Speed;
        }
        // (told over IPC - Anim.Paced: whose speed or time is written here now)
        if(wanted.Count == 0 && sequenced == null) { pacing = []; return reset; }
        var paced = new HashSet<nint>();
        foreach(var target in wanted.Values) paced.Add(target.Actor);
        if(sequenced != null) foreach(var actor in sequenced) if(!by(actor).Speed) paced.Add(actor);
        pacing = paced.ToArray();
        return reset;
    }

    /// <summary>The DPS speed (not at 100%) or the climax sequence is on this one: its speed, or its time, is written here.</summary>
    internal bool Paces(nint actor) => Array.IndexOf(pacing, actor) >= 0;
    internal void NothingPaced() => pacing = [];

    /// <summary>An animation played at its own speed again - or at the rate the other plugin has it at now.</summary>
    private unsafe void Release(nint pointer) {
        var (actor, binding) = whose[pointer];
        whose.Remove(pointer);
        // During a slot change an eased-out control can remain attached and play
        // again later. Restore it now, but never write through a stale address.
        if(!ownSpeeds.TryRemove(pointer, out var own) || !Presence.Has(actor) ||
            !AnimationControls(actor, includeEasedOut: true).Contains(pointer)) return;
        var c = (hkaDefaultAnimationControl*)pointer;
        if((nint)c->hkaAnimationControl.Binding.ptr == binding) PlayAtOwn(actor, c, own);
    }

    /// <summary>One of theirs put back at its own speed - or, going on, at the other plugin's rate.</summary>
    internal unsafe void PlayAtOwn(nint actor, hkaDefaultAnimationControl* c, float own) =>
        c->PlaybackSpeed = AnimPace.Back(by(actor).Pace, own, leaving: c->EaseStatus is hkaDefaultAnimationControl.EaseStatusEnum.EasingOut or hkaDefaultAnimationControl.EaseStatusEnum.EasedOut);

    /// <summary>(Timing just given to the other plugin) theirs at their own speed again now - not at the next frame, over what it's set by then.</summary>
    internal void ReleaseTimed() {
        foreach(var (pointer, (actor, _)) in whose.ToList()) if(by(actor).Speed) Release(pointer);
    }

    /// <summary>Turned off, logged out or unloaded: every animation at its own speed again, yours back to 100%.</summary>
    internal void Restore(Settings mine) {
        NothingPaced();
        foreach(var pointer in new List<nint>(whose.Keys)) Release(pointer);
        inGroup = false;
        seen = mine.DpsSpeed = 1f;
    }

    /// <summary>A DPS chain near you that you're not in: the speed a pair in it goes at.</summary>
    internal float Watched(nint who) => ChainSpeed(ChainOf(scene, who, withSelf: true));

    /// <summary>A chain you're not in: the speed whoever in it changed it last set - the one changing it (the others take
    /// theirs on only once it's reached them, and send it on: their old one till then). None changed since you came
    /// near: whichever's not at 100%.</summary>
    private float ChainSpeed(List<nint> chain) {
        RemotePlayer? newest = null;
        var anyOff = 1f;
        foreach(var actor in chain) {
            if(remoteFor(actor) is not { } r) continue;
            if(r.Speed.DpsSpeedChangedAt > 0 && (newest == null || r.Speed.DpsSpeedChangedAt > newest.Speed.DpsSpeedChangedAt)) newest = r;
            if(anyOff == 1f && MathF.Abs(r.Speed.DpsSpeed - 1f) > 0.005f) anyOff = r.Speed.DpsSpeed;
        }
        return newest?.Speed.DpsSpeed ?? anyOff;
    }

    /// <summary>An animation's own speed - not ours on top of it (the sequence goes from this).</summary>
    internal float OwnSpeed(nint pointer, float now) => ownSpeeds.TryGetValue(pointer, out var own) ? own : now;

    /// <summary>The speed the sequence builds from: the DPS's, as it's going now.</summary>
    internal float Base(Settings mine) {
        var group = Group();
        return group.Count > 0 ? Now(group, mine) : 1f;
    }

    // (100% sent too: left out, a pair watching took the other one's old speed for it - it's what they're going at)
    internal string State(Settings of) => !of.DpsOn ? string.Empty :
        FormattableString.Invariant($",\"dsp\":{Math.Clamp(of.DpsSpeed, 0f, 4f):0.##},\"dsq\":{seq}");

    internal static void Receive(RemotePlayer remote, JsonElement d) {
        remote.Speed.DpsSpeed = d.TryGetProperty("dsp", out var s) && s.NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, 0f, 4f) : 1f;
        var seq = d.TryGetProperty("dsq", out var q) && q.NumInt32(out var n) ? n : -1;
        if(remote.Speed.DpsSpeedSeqSeen < 0 && seq >= 0 && remote.Speed.DpsSpeedSeq < 0) remote.Speed.DpsSpeedSeqSeen = seq;   // (first heard: not a change)
        if(remote.Speed.DpsSpeedSeq >= 0 && seq >= 0 && seq != remote.Speed.DpsSpeedSeq) remote.Speed.DpsSpeedChangedAt = Environment.TickCount64;   // (changed by them: when)
        remote.Speed.DpsSpeedSeq = seq;
    }
}
