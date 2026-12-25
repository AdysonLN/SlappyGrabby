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
        var start = Interface.GetIpcProvider<int, int, bool, bool, string>("GrabbySlappy.Dps.Live.Start");
        start.RegisterFunc((partner, spot, receive, ask) => IpcTry("Dps.Live.Start", () => IpcDpsLiveStart(partner, spot, receive, ask), "Slappy & Grabby couldn't start it."));
        ipcGposeOff.Add(start.UnregisterFunc);
        var stop = Interface.GetIpcProvider<object>("GrabbySlappy.Dps.Live.Stop");
        stop.RegisterAction(() => IpcTry("Dps.Live.Stop", IpcDpsLiveStop));
        ipcGposeOff.Add(stop.UnregisterAction);
        var pairs = Interface.GetIpcProvider<List<(int Giver, int Receiver, int Spot, bool Mine)>>("GrabbySlappy.Dps.Live.Pairs");
        pairs.RegisterFunc(() => IpcTry("Dps.Live.Pairs", IpcDpsLivePairs, new List<(int Giver, int Receiver, int Spot, bool Mine)>()));
        ipcGposeOff.Add(pairs.UnregisterFunc);
        // (which way: receive as Start has it - both can run at one spot)
        var end = Interface.GetIpcProvider<int, int, bool, bool>("GrabbySlappy.Dps.Live.End");
        end.RegisterFunc((partner, spot, receive) => IpcTry("Dps.Live.End", () => IpcDpsLiveEnd(partner, spot, receive), false));
        ipcGposeOff.Add(end.UnregisterFunc);

        // (the speed and the heart, for that plugin's own window. Asked every frame, Speed and State: nothing made anew for a call)
        Func<float> speedNow = () => Math.Clamp(DpsSpeedSet, 0f, 4f);
        var speed = Interface.GetIpcProvider<float>("GrabbySlappy.Dps.Speed");
        speed.RegisterFunc(() => IpcTry("Dps.Speed", speedNow, 1f));
        ipcGposeOff.Add(speed.UnregisterFunc);
        var setSpeed = Interface.GetIpcProvider<float, bool>("GrabbySlappy.Dps.SetSpeed");
        setSpeed.RegisterFunc(to => IpcTry("Dps.SetSpeed", () => IpcDpsSetSpeed(to), false));
        ipcGposeOff.Add(setSpeed.UnregisterFunc);
        // (asked again after a while: nothing till the next frame's worked it out)
        Func<int> heartNow = () => { heartAskedAt = Environment.TickCount64; return mainConfig.Enabled && !Client.IsGPosing ? heartCan : 0; };
        var state = Interface.GetIpcProvider<int>("GrabbySlappy.Heart.State");
        state.RegisterFunc(() => IpcTry("Heart.State", heartNow, 0));
        ipcGposeOff.Add(state.UnregisterFunc);
        var press = Interface.GetIpcProvider<int, bool>("GrabbySlappy.Heart.Press");
        press.RegisterFunc(what => IpcTry("Heart.Press", () => IpcHeartPress(what), false));
        ipcGposeOff.Add(press.UnregisterFunc);
    }

    /// <summary>With the pair at that object table index: theirs into your spot (<paramref name="receive"/>), or yours into
    /// theirs. <paramref name="ask"/>: it's someone else's idea, not yours - you're asked too, unless you allow their DPS.
    /// Why not, or empty (started, or asked).</summary>
    private string IpcDpsLiveStart(int partner, int spot, bool receive, bool ask) {
        if(!Framework.IsInFrameworkUpdateThread || spot is < 0 or > 5) return "Slappy & Grabby can't start that.";
        if(!config.Enabled || !config.DpsOn) return "it's switched off in Slappy & Grabby.";
        if(NoFollowHere || Client.IsGPosing) return "not in a duty, PvP or GPose.";
        var who = RealActor(IpcActorAt(partner));
        if(who == 0 || who == (Objects.LocalPlayer?.Address ?? 0) || RemoteFor(who) is not { } remote) return "only with your pairs.";
        if(!ask || DpsAccepted(remote.Uid)) return DpsLiveBegin(who, spot, receive);
        if((config.AutoDenyDps && !config.DefDpsOk) || DpsToldNo(remote.Uid)) return $"you don't allow it with {NameOf(who)}.";
        if(!dpsLiveAsks.Any(a => a.Uid == remote.Uid && a.Spot == spot && a.Receive == receive)) dpsLiveAsks.Add((remote.Uid, spot, receive, clock.Elapsed.TotalSeconds));
        return string.Empty;
    }

    /// <summary>You've just said no to them, or ended theirs.</summary>
    private bool DpsToldNo(string uid) => dpsDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow;

    private string DpsLiveBegin(nint who, int spot, bool receive) {
        if(Objects.LocalPlayer is not { } self || SelfLalafell || DrawnLalafell(who)) return "not with this character.";
        // (going already, by your own hand: left alone - and not ended with the animation)
        if(myDps.Any(m => m.Target == who && m.Hole == spot && m.Bottom == receive)) return string.Empty;
        if(DpsWhyNot(self.Address, who, spot, receive, out var ident) is { } why) return why;
        CancelLineUp(false);
        if(spot == 2 && receive) Targets.Target = null;   // (in your mouth: no target turning your head)
        DpsBegin(who, ident, spot, receive, live: true);
        return string.Empty;
    }

    /// <summary>All of those over, and none asked about any more. Yours started by hand go on.</summary>
    private void IpcDpsLiveStop() {
        if(!Framework.IsInFrameworkUpdateThread) return;
        dpsLiveAsks.Clear();
        if(myDps.RemoveAll(m => m.Live) > 0) Say("[Slappy & Grabby] DPS stopped.");
    }

    /// <summary>The plugin and DPS on, out of GPose, on the game's thread.</summary>
    private bool IpcDpsLiveReady => Framework.IsInFrameworkUpdateThread && mainConfig.Enabled && mainConfig.DpsOn && !Client.IsGPosing;

    /// <summary>Every one going now with you in it (your own hand on yourself: you, twice) - Mine: begun here, by you or with
    /// Dps.Live.Start.</summary>
    private List<(int Giver, int Receiver, int Spot, bool Mine)> IpcDpsLivePairs() {
        var list = new List<(int Giver, int Receiver, int Spot, bool Mine)>();
        if(!IpcDpsLiveReady || Objects.LocalPlayer?.Address is not (var me and not 0)) return list;
        Dictionary<nint, int>? index = null;
        foreach(var (shownFrom, shownOn, which, _) in dpsNow) {
            if(shownFrom != me && shownOn != me) continue;
            // (a pair walking with you as a copy: them, not the copy)
            var (from, on) = (RealActor(shownFrom), RealActor(shownOn));
            if(index == null) { index = new(); foreach(var obj in Objects) index.TryAdd(obj.Address, obj.ObjectIndex); }
            // (one with an actor of yours: picked in its Scene, by you)
            if(index.TryGetValue(from, out var giver) && index.TryGetValue(on, out var receiver))
                list.Add((giver, receiver, which, MyDpsOf(from, on, which) != null || dpsPose.Contains((from, on, which))));
        }
        return list;
    }

    /// <summary>The one between you and them at that spot ended, as its row's X does: theirs into yours
    /// (<paramref name="receive"/>), or yours into theirs. False: that one isn't going.</summary>
    private bool IpcDpsLiveEnd(int partner, int spot, bool receive) {
        if(!IpcDpsLiveReady || Objects.LocalPlayer?.Address is not (var me and not 0) || RealActor(IpcActorAt(partner)) is not (var who and not 0)) return false;
        foreach(var one in dpsNow) {
            if(one.Which != spot || (receive ? one.On != me || RealActor(one.From) != who : one.From != me || RealActor(one.On) != who)) continue;
            DpsEnd(one.From, one.On, one.Which);
            // (gone from what's going right away: asked again before the next frame, it would be theirs that's refused)
            dpsNow = dpsNow.Where(d => d != one).ToArray();
            return true;
        }
        return false;
    }

    /// <summary>As the slider, in GPose too - but not saved: it's back at 100% as a DPS starts or ends anyway, and a pair's isn't
    /// either. In whole percents, as it's sent.</summary>
    private bool IpcDpsSetSpeed(float to) {
        if(!Framework.IsInFrameworkUpdateThread || !mainConfig.Enabled || !mainConfig.DpsOn || !float.IsFinite(to)) return false;
        mainConfig.DpsSpeed = MathF.Round(Math.Clamp(to, 0f, 4f) * 100f) / 100f;
        return true;
    }

    /// <summary>The heart (0), its Cum (1), Clean up (2) or Push out (3) pressed - done as the next frame's drawn: who's in
    /// whom is looked at anew there, one of the last frame may be gone by now.</summary>
    private bool IpcHeartPress(int what) {
        if(!Framework.IsInFrameworkUpdateThread) return false;
        heartAskedAt = Environment.TickCount64;
        if(!mainConfig.Enabled || Client.IsGPosing || what is < 0 or > 3 || (heartCan & 1 << what) == 0 || (what == 1 && HeartCumBusy)) return false;
        heartPressed |= 1 << what;
        return true;
    }

    /// <summary>(Every frame) the first of those you're asked about - nothing else being asked.</summary>
    private void UpdateDpsLiveAsks() {
        const string id = "dpslive";
        var now = clock.Elapsed.TotalSeconds;
        var (uid, spot, receive, at) = dpsLiveAsks[0];
        if(now - at > DpsLiveAskSeconds || !config.DpsOn || DpsToldNo(uid) || !remotes.TryGetValue(uid, out var remote) || remote.Owner == 0) { dpsLiveAsks.RemoveAt(0); return; }
        // (any other question up now: after it - two windows in the same place, and a click meant for one lands on the other)
        if(phoneUp || Client.IsGPosing || consentHeard.Any(h => h.Key != id && now - h.Value.At < 0.5)) return;
        var name = NameOf(remote.Owner);
        var where = $"{(spot == DpsTits ? "between" : "in")} {(receive ? "your" : "their")} {DpsNames[spot]}";
        var answer = DpsAccepted(uid) ? ConsentChoice.Once : ConsentPrompt(id, remote, name, $"- the animation puts {(receive ? "theirs" : "yours")} {where}.");
        if(answer == ConsentChoice.Pending) return;
        dpsLiveAsks.RemoveAt(0);
        if(answer == ConsentChoice.Deny) return;
        if(answer == ConsentChoice.Always) DpsAlways(uid, name);
        if(DpsLiveBegin(RealActor(remote.Owner), spot, receive) is { Length: > 0 } why) Say($"[Slappy & Grabby] {why}");
    }
}
