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
public sealed partial class Plugin {
    // LineUpHold reads this from the render hook while the UI updates speeds.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, float> dpsSpeedOwn = new();
    private readonly Dictionary<nint, (nint Actor, nint Binding)> dpsSpeedWhose = new();
    // (the speed's one for the whole group: whoever changes it last, everyone in it goes by - and sees it. Each change
    // counted and sent; a pair's newer change taken on as yours. Back to 100% as a DPS starts and ends)
    private int dpsSpeedSeq;
    private float dpsSpeedSeen = 1f;
    private bool dpsSpeedInGroup;

    /// <summary>The speed the DPS goes at now: yours - or, left at 100%, a partner's who set one.</summary>
    private float DpsSpeedNow(List<nint> group) {
        var mine = Math.Clamp(config.DpsSpeed, 0f, 4f);
        if(MathF.Abs(mine - 1f) > 0.005f || Client.IsGPosing) return mine;   // (GPose: the slider's, for every DPS posed there)
        // (a pair's changes are taken on as yours - so yours it is: their old one, not caught up yet, isn't. An older
        // plugin's, that doesn't count its changes - or an actor of yours set to its own: theirs, left at 100% here)
        foreach(var actor in group)
            if(StyleFor(actor) is { } remote && (remote.DpsSpeedSeq < 0 || RemoteFor(actor) == null) && MathF.Abs(remote.DpsSpeed - 1f) > 0.005f) return remote.DpsSpeed;
        return 1f;
    }

    /// <summary>You and whoever's in a DPS with you (your copy too, if it's in one with you).</summary>
    private List<nint> DpsSpeedGroup() {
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
        return DpsChainOf(me, withSelf: false);
    }

    /// <summary>Everyone in a DPS chain with this one - in them, them in, and on through whoever those are in or have in
    /// them (two in one, one of them in a third: all three). Empty: in none.</summary>
    private List<nint> DpsChainOf(nint who, bool withSelf) {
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

    private double dpsSpeedGroupAt;   // (when anyone was last in one with you)

    /// <summary>(Every frame, UI - after the sequence) the DPS played at the speed set; back as it was when it's over.</summary>
    private unsafe void UpdateDpsSpeed() {
        var group = config.Enabled ? DpsSpeedGroup() : new List<nint>();
        // (a DPS started or over: 100% again. Someone in it out of sight a moment: not over - they go on at the speed set)
        var now = clock.Elapsed.TotalSeconds;
        if(group.Count > 0) dpsSpeedGroupAt = now;
        var paused = config.Enabled && group.Count == 0 && dpsSpeedInGroup && now - dpsSpeedGroupAt < DpsGraceSeconds &&
            (myDps.Exists(m => m.GoneSince >= 0 || m.LostSince >= 0) || remotes.Values.Any(r => r.Owner == 0 && r.Dps.Said.Count > 0));
        if((group.Count > 0) != dpsSpeedInGroup && !paused) {
            dpsSpeedInGroup = group.Count > 0;
            if(MathF.Abs(config.DpsSpeed - 1f) > 0.005f) { config.DpsSpeed = 1f; Save(); }
            dpsSpeedSeen = 1f;
            foreach(var r in remotes.Values) r.DpsSpeedSeqSeen = r.DpsSpeedSeq;   // (their changes before this: not taken on)
        }
        // (changed here - the slider, the heart's wheel: counted, sent)
        if(MathF.Abs(config.DpsSpeed - dpsSpeedSeen) > 0.0001f) { dpsSpeedSeq++; dpsSpeedSeen = config.DpsSpeed; }
        // (a pair in it with you changed it since: theirs taken on - shown here too)
        foreach(var actor in group)
            if(RemoteFor(actor) is { DpsSpeedSeq: >= 0 } r && r.DpsSpeedSeq != r.DpsSpeedSeqSeen) {
                r.DpsSpeedSeqSeen = r.DpsSpeedSeq;
                if(MathF.Abs(config.DpsSpeed - r.DpsSpeed) > 0.0001f) { config.DpsSpeed = r.DpsSpeed; dpsSpeedSeen = r.DpsSpeed; }
            }
        // each DPS chain on your screen at its speed: yours - and, near you, others' (pairs': the speed they're going at,
        // as they see it). One the sequence has: left to it
        var wanted = new Dictionary<nint, (nint Actor, float Speed)>();
        var done = new HashSet<nint>();
        var sequenced = SequenceOn ? new HashSet<nint>(TimelineGroup(SequenceLead())) : null;
        void Chain(List<nint> chain, float speed) {
            foreach(var actor in chain) done.Add(actor);
            if(MathF.Abs(speed - 1f) <= 0.005f) return;
            if(sequenced != null && chain.Exists(sequenced.Contains)) return;
            foreach(var actor in chain) {
                if(SpeedByIpc(actor)) continue;   // (how fast it plays: the other plugin's)
                var lead = TimelineBase(actor, out _, out var leadLength);
                if(lead == null) continue;
                foreach(var pointer in AnimationControls(actor)) {
                    var c = (hkaDefaultAnimationControl*)pointer;
                    if(MathF.Abs(c->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration - leadLength) < 0.05f)
                        wanted[pointer] = (actor, speed);
                }
            }
        }
        if(group.Count > 0) Chain(group, DpsSpeedNow(group));
        if(config.Enabled && !Client.IsGPosing)
            foreach(var (from, _, _, _) in scene.Dps) {
                if(done.Contains(from)) continue;
                var chain = DpsChainOf(from, withSelf: true);
                Chain(chain, ChainSpeed(chain));
            }
        foreach(var pointer in new List<nint>(dpsSpeedWhose.Keys)) {
            // (paced by the other plugin: what's kept as its own is 1, whatever it was found at)
            if(AnimPaceOf(dpsSpeedWhose[pointer].Actor) is { } paced) dpsSpeedOwn[pointer] = AnimPace.Own(paced, 1f);
            if(wanted.ContainsKey(pointer) || (sequenced != null && seqSpeeds.ContainsKey(pointer))) continue;
            ReleaseDpsControl(pointer);
        }
        foreach(var (pointer, target) in wanted) {
            var c = (hkaDefaultAnimationControl*)pointer;
            var owner = (target.Actor, (nint)c->hkaAnimationControl.Binding.ptr);
            var pace = AnimPaceOf(target.Actor);
            if(!dpsSpeedWhose.TryGetValue(pointer, out var previous) || previous != owner) {
                dpsSpeedOwn[pointer] = AnimPace.Own(pace, c->PlaybackSpeed);
                dpsSpeedWhose[pointer] = owner;
            }
            c->PlaybackSpeed = AnimPace.From(pace, dpsSpeedOwn[pointer]) * target.Speed;
        }
        // (told over IPC - Anim.Paced: whose speed or time is written here now)
        if(wanted.Count == 0 && sequenced == null) { animPacing = []; return; }
        var pacing = new HashSet<nint>();
        foreach(var target in wanted.Values) pacing.Add(target.Actor);
        if(sequenced != null) foreach(var actor in sequenced) if(!SpeedByIpc(actor)) pacing.Add(actor);
        animPacing = pacing.ToArray();
    }

    /// <summary>An animation played at its own speed again - or at the rate the other plugin has it at now.</summary>
    private unsafe void ReleaseDpsControl(nint pointer) {
        var (actor, binding) = dpsSpeedWhose[pointer];
        dpsSpeedWhose.Remove(pointer);
        // During a slot change an eased-out control can remain attached and play
        // again later. Restore it now, but never write through a stale address.
        if(!dpsSpeedOwn.TryRemove(pointer, out var own) || !ObjectAlive(actor) ||
            !AnimationControls(actor, includeEasedOut: true).Contains(pointer)) return;
        var c = (hkaDefaultAnimationControl*)pointer;
        if((nint)c->hkaAnimationControl.Binding.ptr == binding) PlayAtOwn(actor, c, own);
    }

    /// <summary>One of theirs put back at its own speed - or, going on, at the other plugin's rate.</summary>
    private unsafe void PlayAtOwn(nint actor, hkaDefaultAnimationControl* c, float own) =>
        c->PlaybackSpeed = AnimPace.Back(AnimPaceOf(actor), own, leaving: c->EaseStatus is hkaDefaultAnimationControl.EaseStatusEnum.EasingOut or hkaDefaultAnimationControl.EaseStatusEnum.EasedOut);

    /// <summary>(Timing just given to the other plugin - or a DPS posed while it has it) what the speed and the sequence have
    /// of their animations: at their own speed again now - not at the next frame, over what it's set by then. Nothing when
    /// the timing's ours, or only how fast it plays is (Anim.HoldPlace).</summary>
    private unsafe void ReleaseTimedByIpc() {
        if(!TimingIsTheirs && animHeld.Length == 0) return;
        // (starting over, asked for and not done yet: not done)
        for(var n = animSyncs.Count; n > 0 && animSyncs.TryDequeue(out var sync); n--) if(!TimedByIpc(sync.A) && !TimedByIpc(sync.B)) animSyncs.Enqueue(sync);
        foreach(var (pointer, whose) in dpsSpeedWhose.ToList()) if(SpeedByIpc(whose.Actor)) ReleaseDpsControl(pointer);
        if(seqSpeeds.Count == 0) return;
        foreach(var actor in dpsPose.SelectMany(p => new[] { p.Giver, p.Receiver }).Concat(animHeld).Distinct().ToList()) {
            if(!SpeedByIpc(actor) || !ObjectAlive(actor)) continue;
            foreach(var pointer in AnimationControls(actor, includeEasedOut: true))
                if(seqSpeeds.Remove(pointer, out var speed)) PlayAtOwn(actor, (hkaDefaultAnimationControl*)pointer, speed);
        }
    }

    private void RestoreDpsSpeed() {
        animPacing = [];
        foreach(var pointer in new List<nint>(dpsSpeedWhose.Keys)) ReleaseDpsControl(pointer);
        dpsSpeedInGroup = false;
        dpsSpeedSeen = mainConfig.DpsSpeed = 1f;
    }

    /// <summary>A DPS chain near you that you're not in: the speed a pair in it goes at.</summary>
    private float WatchedSpeed(nint who) => ChainSpeed(DpsChainOf(who, withSelf: true));

    /// <summary>A chain you're not in: the speed whoever in it changed it last set - the one changing it (the others take
    /// theirs on only once it's reached them, and send it on: their old one till then). None changed since you came
    /// near: whichever's not at 100%.</summary>
    private float ChainSpeed(List<nint> chain) {
        RemotePlayer? newest = null;
        var anyOff = 1f;
        foreach(var actor in chain) {
            if(RemoteFor(actor) is not { } r) continue;
            if(r.DpsSpeedChangedAt > 0 && (newest == null || r.DpsSpeedChangedAt > newest.DpsSpeedChangedAt)) newest = r;
            if(anyOff == 1f && MathF.Abs(r.DpsSpeed - 1f) > 0.005f) anyOff = r.DpsSpeed;
        }
        return newest?.DpsSpeed ?? anyOff;
    }

    /// <summary>An animation's own speed - not ours on top of it (the sequence goes from this).</summary>
    private float DpsOwnSpeed(nint pointer, float now) => dpsSpeedOwn.TryGetValue(pointer, out var own) ? own : now;

    /// <summary>The speed the sequence builds from: the DPS's, as it's going now.</summary>
    private float SequenceBase() {
        var group = DpsSpeedGroup();
        return group.Count > 0 ? DpsSpeedNow(group) : 1f;
    }

    // (100% sent too: left out, a pair watching took the other one's old speed for it - it's what they're going at)
    private string DpsSpeedState(Settings config) => !config.DpsOn ? string.Empty :
        FormattableString.Invariant($",\"dsp\":{Math.Clamp(config.DpsSpeed, 0f, 4f):0.##},\"dsq\":{dpsSpeedSeq}");

    internal static void ReceiveDpsSpeed(RemotePlayer remote, JsonElement d) {
        remote.DpsSpeed = d.TryGetProperty("dsp", out var s) && s.NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, 0f, 4f) : 1f;
        var seq = d.TryGetProperty("dsq", out var q) && q.NumInt32(out var n) ? n : -1;
        if(remote.DpsSpeedSeqSeen < 0 && seq >= 0 && remote.DpsSpeedSeq < 0) remote.DpsSpeedSeqSeen = seq;   // (first heard: not a change)
        if(remote.DpsSpeedSeq >= 0 && seq >= 0 && seq != remote.DpsSpeedSeq) remote.DpsSpeedChangedAt = Environment.TickCount64;   // (changed by them: when)
        remote.DpsSpeedSeq = seq;
    }
}
