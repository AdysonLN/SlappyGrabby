using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy;

// IPC: another plugin that plays a partner animation starts a DPS with it, between you and a pair of yours - never between
// two others - and ends it with it. Theirs is asked as always, by their own DPS permission: having let the animation is no
// yes to this. You aren't lined up: where you stand is that plugin's.
public sealed partial class Plugin {
    private const double DpsLiveAskSeconds = 40;   // (you haven't answered in a while: dropped)
    private readonly List<(string Uid, int Spot, bool Receive, double At)> dpsLiveAsks = new();

    private void RegisterLiveIpc() {
        // (why not, from another thread than the game's too: it looks at that itself)
        ipcGates.Add<int, int, bool, bool, string>("Dps.Live.Start", IpcDpsLiveStart, "Slappy & Grabby couldn't start it.", anyThread: true);
        ipcGates.AddAction("Dps.Live.Stop", DpsLiveStop);
        ipcGates.AddList("Dps.Live.Pairs", IpcDpsLivePairs);
        // (which way: receive as Start has it - both can run at one spot)
        ipcGates.Add<int, int, bool, bool>("Dps.Live.End", IpcDpsLiveEnd, false);

        // (the speed and the heart, for that plugin's own window)
        ipcGates.Add("Dps.Speed", DpsLiveSpeed, 1f, anyThread: true);
        ipcGates.Add<float, bool>("Dps.SetSpeed", DpsLiveSetSpeed, false);
        // (asked again after a while: nothing till the next frame's worked it out)
        ipcGates.Add("Heart.State", hearts.Ask, 0, anyThread: true);
        ipcGates.Add<int, bool>("Heart.Press", IpcHeartPress, false);
    }

    /// <summary>With the pair at that object table index: theirs into your spot (<paramref name="receive"/>), or yours into
    /// theirs. <paramref name="ask"/>: it's someone else's idea, not yours - you're asked too, unless you allow their DPS.
    /// Why not, or empty (started, or asked).</summary>
    private string IpcDpsLiveStart(int partner, int spot, bool receive, bool ask) {
        if(!Framework.IsInFrameworkUpdateThread || spot is < 0 or > 5) return "Slappy & Grabby can't start that.";
        return DpsLiveUnavailable() ?? DpsLiveStart(IpcActorAt(partner), spot, receive, ask);
    }

    private string? DpsLiveUnavailable() {
        if(!config.Enabled || !config.DpsOn) return "it's switched off in Slappy & Grabby.";
        if(NoFollowHere || Client.IsGPosing) return "not in a duty, PvP or GPose.";
        return null;
    }

    private string DpsLiveStart(nint partner, int spot, bool receive, bool ask) {
        var who = dps.RealActor(partner);
        var (begin, reply) = RequestLiveDps(who, spot, receive, ask);
        return begin ? DpsLiveBegin(who, spot, receive) : reply;
    }

    // (waiting for an answer: nothing begun, no refusal either)
    private (bool Begin, string Reply) RequestLiveDps(nint who, int spot, bool receive, bool ask) {
        if(who == 0 || who == (Objects.LocalPlayer?.Address ?? 0) || RemoteFor(who) is not { } remote) return (false, "only with your pairs.");
        if(!ask || consents.DpsAcceptedFor(remote, spot, !receive)) return (true, string.Empty);
        if((config.AutoDenyDps && !config.DefDpsOk) || consents.DpsToldNo(remote.Uid)) return (false, $"you don't allow it with {NameOf(who)}.");
        if(!dpsLiveAsks.Any(a => a.Uid == remote.Uid && a.Spot == spot && a.Receive == receive)) dpsLiveAsks.Add((remote.Uid, spot, receive, clock.Elapsed.TotalSeconds));
        return (false, string.Empty);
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
    private void DpsLiveStop() {
        CancelLiveDpsAsks();
        dps.StopLive();
    }

    private bool HasLiveDpsAsks => dpsLiveAsks.Count > 0;
    private void CancelLiveDpsAsks() => dpsLiveAsks.Clear();

    /// <summary>You, with the plugin and DPS on, out of GPose.</summary>
    private nint DpsLiveSelf => config.Enabled && config.DpsOn && !Client.IsGPosing ? Objects.LocalPlayer?.Address ?? 0 : 0;

    /// <summary>Every one going now with you in it (your own hand on yourself: you, twice) - Mine: begun here, by you or with
    /// Dps.Live.Start.</summary>
    private List<(int Giver, int Receiver, int Spot, bool Mine)> IpcDpsLivePairs() {
        var list = new List<(int Giver, int Receiver, int Spot, bool Mine)>();
        if(DpsLiveSelf is not (var me and not 0)) return list;
        using var lent = Spare.List(out List<(nint From, nint On, int Spot)> pairs);
        DpsLivePairs(me, pairs);
        if(pairs.Count == 0) return list;
        var index = new Dictionary<nint, int>();
        foreach(var obj in Objects) index.TryAdd(obj.Address, obj.ObjectIndex);
        foreach(var (from, on, which) in pairs)
            if(index.TryGetValue(from, out var giver) && index.TryGetValue(on, out var receiver))
                list.Add((giver, receiver, which, DpsLiveMine(from, on, which)));
        return list;
    }

    private void DpsLivePairs(nint me, List<(nint From, nint On, int Spot)> pairs) {
        foreach(var (shownFrom, shownOn, which, _) in scene.Dps) {
            if(shownFrom != me && shownOn != me) continue;
            // (a pair walking with you as a copy: them, not the copy)
            pairs.Add((dps.RealActor(shownFrom), dps.RealActor(shownOn), which));
        }
    }

    // (one with an actor of yours: picked in its Scene, by you)
    private bool DpsLiveMine(nint from, nint on, int which) => dps.CanSwitchDps(from, on, which) || posedDps.Contains((from, on, which));

    /// <summary>The one between you and them at that spot ended, as its row's X does: theirs into yours
    /// (<paramref name="receive"/>), or yours into theirs. False: that one isn't going.</summary>
    private bool IpcDpsLiveEnd(int partner, int spot, bool receive) =>
        DpsLiveSelf is var me and not 0 && DpsLiveEnd(me, IpcActorAt(partner), spot, receive);

    private bool DpsLiveEnd(nint me, nint partner, int spot, bool receive) {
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

    private float DpsLiveSpeed() => Math.Clamp(config.DpsSpeed, 0f, 4f);

    /// <summary>As the slider, in GPose too - but not saved: it's back at 100% as a DPS starts or ends anyway, and a pair's isn't
    /// either. In whole percents, as it's sent.</summary>
    private bool DpsLiveSetSpeed(float to) {
        if(!config.Enabled || !config.DpsOn || !float.IsFinite(to)) return false;
        config.DpsSpeed = MathF.Round(Math.Clamp(to, 0f, 4f) * 100f) / 100f;
        return true;
    }

    /// <summary>The heart (0), its Cum (1), Clean up (2) or Push out (3) pressed - done as the next frame's drawn: who's in
    /// whom is looked at anew there, one of the last frame may be gone by now.</summary>
    private bool IpcHeartPress(int what) {
        var can = hearts.Ask();
        if(what is < 0 or > 3 || (can & 1 << what) == 0) return false;
        return hearts.HeartPress(what);
    }

    private void UpdateDpsLiveAsks(bool phoneUp) {
        if(TakeLiveDps(phoneUp) is not { } start) return;
        if(DpsLiveBegin(dps.RealActor(start.Partner), start.Spot, start.Receive) is { Length: > 0 } why) Say($"[Slappy & Grabby] {why}");
    }

    /// <summary>Only the first question each frame. On a yes, use the pair's current actor.</summary>
    private (nint Partner, int Spot, bool Receive)? TakeLiveDps(bool phoneUp) {
        const string id = "dpslive";
        if(!HasLiveDpsAsks) return null;
        var now = clock.Elapsed.TotalSeconds;
        var (uid, spot, receive, at) = dpsLiveAsks[0];
        if(now - at > DpsLiveAskSeconds || !config.DpsOn || consents.DpsToldNo(uid) || !remotes.TryGetValue(uid, out var remote) || remote.Owner == 0) { dpsLiveAsks.RemoveAt(0); return null; }
        if(phoneUp || Client.IsGPosing) return null;
        var name = NameOf(remote.Owner);
        var where = $"{(spot == DpsTits ? "between" : "in")} {(receive ? "your" : "their")} {DpsNames[spot]}";
        var answer = consents.DpsAcceptedFor(remote, spot, !receive) ? ConsentChoice.Once : consents.ConsentPrompt(id, remote, name, $"- the animation puts {(receive ? "theirs" : "yours")} {where}.");
        if(answer == ConsentChoice.Pending) return null;
        dpsLiveAsks.RemoveAt(0);
        if(answer == ConsentChoice.Deny) return null;
        if(answer == ConsentChoice.Always) consents.RecordConsent(ConsentKind.Dps, answer, uid, name);
        return (remote.Owner, spot, receive);
    }
}
