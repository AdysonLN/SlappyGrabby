using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy;

internal sealed partial class Consents {
    private const double DpsLiveAskSeconds = 40;   // (you haven't answered in a while: dropped)
    private readonly List<(string Uid, int Spot, bool Receive, double At)> dpsLiveAsks = new();

    // (waiting for an answer: nothing begun, no refusal either)
    internal (bool Begin, string Reply) RequestLiveDps(nint who, int spot, bool receive, bool ask) {
        if(who == 0 || who == (Objects.LocalPlayer?.Address ?? 0) || around.RemoteFor(who) is not { } remote) return (false, "only with your pairs.");
        if(!ask || DpsAcceptedFor(remote, spot, !receive)) return (true, string.Empty);
        if(DeclinesDps || DpsToldNo(remote.Uid)) return (false, $"you don't allow it with {around.NameOf(who)}.");
        if(!dpsLiveAsks.Any(a => a.Uid == remote.Uid && a.Spot == spot && a.Receive == receive)) dpsLiveAsks.Add((remote.Uid, spot, receive, clock.Elapsed.TotalSeconds));
        return (false, string.Empty);
    }

    internal bool HasLiveDpsAsks => dpsLiveAsks.Count > 0;
    internal void CancelLiveDpsAsks() => dpsLiveAsks.Clear();

    /// <summary>Only the first question each frame. On a yes, use the pair's current actor.</summary>
    internal (nint Partner, int Spot, bool Receive)? TakeLiveDps(bool phoneUp) {
        const string id = "dpslive";
        if(!HasLiveDpsAsks) return null;
        var now = clock.Elapsed.TotalSeconds;
        var (uid, spot, receive, at) = dpsLiveAsks[0];
        if(now - at > DpsLiveAskSeconds || !config.DpsOn || DpsToldNo(uid) || !remotes.TryGetValue(uid, out var remote) || remote.Owner == 0) { dpsLiveAsks.RemoveAt(0); return null; }
        if(phoneUp || Client.IsGPosing) return null;
        var name = around.NameOf(remote.Owner);
        var where = $"{(spot == DpsTits ? "between" : "in")} {(receive ? "your" : "their")} {DpsNames[spot]}";
        var answer = DpsAcceptedFor(remote, spot, !receive) ? ConsentChoice.Once : !AdultOptions.AdultShown(config) ? ConsentChoice.Deny : ConsentPrompt(id, remote, name, $"- the animation puts {(receive ? "theirs" : "yours")} {where}.");
        if(answer == ConsentChoice.Pending) return null;
        dpsLiveAsks.RemoveAt(0);
        if(answer == ConsentChoice.Deny) return null;
        if(answer == ConsentChoice.Always) RecordConsent(ConsentKind.Dps, answer, uid, name);
        return (remote.Owner, spot, receive);
    }
}

internal sealed partial class DpsCommands {
    internal string? DpsLiveUnavailable() {
        if(!config.Enabled || !config.DpsOn) return "it's switched off in Slappy & Grabby.";
        if(noFollowHere() || Client.IsGPosing) return "not in a duty, PvP or GPose.";
        return null;
    }

    internal string DpsLiveStart(nint partner, int spot, bool receive, bool ask) {
        var who = dps.RealActor(partner);
        var (begin, reply) = consents.RequestLiveDps(who, spot, receive, ask);
        return begin ? DpsLiveBegin(who, spot, receive) : reply;
    }

    private string DpsLiveBegin(nint who, int spot, bool receive) {
        if(Objects.LocalPlayer is not { } self || SelfLalafell || DrawnLalafell(who)) return "not with this character.";
        // (going already, by your own hand: left alone - and not ended with the animation)
        if(dps.Has(who, spot, receive)) return string.Empty;
        if(dps.WhyNot(self.Address, who, spot, receive, out var ident) is { } why) return why;
        lineUps.Cancel(false);
        if(spot == 2 && receive) Targets.Target = null;   // (in your mouth: no target turning your head)
        dps.Begin(who, ident, spot, receive, live: true);
        return string.Empty;
    }

    /// <summary>All of those over, and none asked about any more. Yours started by hand go on.</summary>
    internal void DpsLiveStop() {
        consents.CancelLiveDpsAsks();
        dps.StopLive();
    }

    internal float DpsLiveSpeed() => Math.Clamp(config.DpsSpeed, 0f, 4f);

    /// <summary>As the slider, in GPose too - but not saved: it's back at 100% as a DPS starts or ends anyway, and a pair's isn't
    /// either. In whole percents, as it's sent.</summary>
    internal bool DpsLiveSetSpeed(float to) {
        if(!config.Enabled || !config.DpsOn || !float.IsFinite(to)) return false;
        config.DpsSpeed = MathF.Round(Math.Clamp(to, 0f, 4f) * 100f) / 100f;
        return true;
    }

    internal void UpdateDpsLiveAsks(bool phoneUp) {
        if(consents.TakeLiveDps(phoneUp) is not { } start) return;
        if(DpsLiveBegin(dps.RealActor(start.Partner), start.Spot, start.Receive) is { Length: > 0 } why) Say($"[Slappy & Grabby] {why}");
    }
}

internal sealed partial class DpsFrame {
    /// <summary>You, with the plugin and DPS on, out of GPose.</summary>
    internal nint DpsLiveSelf => config.Enabled && config.DpsOn && !Client.IsGPosing ? Objects.LocalPlayer?.Address ?? 0 : 0;

    internal void DpsLivePairs(nint me, List<(nint From, nint On, int Spot)> pairs) {
        foreach(var (shownFrom, shownOn, which, _) in scene.Dps) {
            if(shownFrom != me && shownOn != me) continue;
            // (a pair walking with you as a copy: them, not the copy)
            pairs.Add((dps.RealActor(shownFrom), dps.RealActor(shownOn), which));
        }
    }

    // (one with an actor of yours: picked in its Scene, by you)
    internal bool DpsLiveMine(nint from, nint on, int which) => dps.CanSwitchDps(from, on, which) || posedDps.Contains((from, on, which));

    internal bool DpsLiveEnd(nint me, nint partner, int spot, bool receive) {
        if(dps.RealActor(partner) is not (var who and not 0)) return false;
        foreach(var one in scene.Dps) {
            if(one.Which != spot || (receive ? one.On != me || dps.RealActor(one.From) != who : one.From != me || dps.RealActor(one.On) != who)) continue;
            dpsCommands.DpsEnd(one.From, one.On, one.Which);
            // (gone from what's going right away: asked again before the next frame, it would be theirs that's refused)
            scene.Publish(scene.Dps.Without(one));
            return true;
        }
        return false;
    }
}
