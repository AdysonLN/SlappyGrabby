using System.Collections.Generic;

namespace GrabbySlappy;

// IPC: another plugin that plays a partner animation starts a DPS with it, between you and a pair of yours - never between
// two others - and ends it with it. Theirs is asked as always, by their own DPS permission: having let the animation is no
// yes to this. You aren't lined up: where you stand is that plugin's.
public sealed partial class Plugin {
    private void RegisterLiveIpc() {
        // (why not, from another thread than the game's too: it looks at that itself)
        ipcGates.Add<int, int, bool, bool, string>("Dps.Live.Start", IpcDpsLiveStart, "Slappy & Grabby couldn't start it.", anyThread: true);
        ipcGates.AddAction("Dps.Live.Stop", dpsCommands.DpsLiveStop);
        ipcGates.AddList("Dps.Live.Pairs", IpcDpsLivePairs);
        // (which way: receive as Start has it - both can run at one spot)
        ipcGates.Add<int, int, bool, bool>("Dps.Live.End", IpcDpsLiveEnd, false);

        // (the speed and the heart, for that plugin's own window)
        ipcGates.Add("Dps.Speed", dpsCommands.DpsLiveSpeed, 1f, anyThread: true);
        ipcGates.Add<float, bool>("Dps.SetSpeed", dpsCommands.DpsLiveSetSpeed, false);
        // (asked again after a while: nothing till the next frame's worked it out)
        ipcGates.Add("Heart.State", hearts.Ask, 0, anyThread: true);
        ipcGates.Add<int, bool>("Heart.Press", IpcHeartPress, false);
    }

    /// <summary>With the pair at that object table index: theirs into your spot (<paramref name="receive"/>), or yours into
    /// theirs. <paramref name="ask"/>: it's someone else's idea, not yours - you're asked too, unless you allow their DPS.
    /// Why not, or empty (started, or asked).</summary>
    private string IpcDpsLiveStart(int partner, int spot, bool receive, bool ask) {
        if(!Framework.IsInFrameworkUpdateThread || spot is < 0 or > 5) return "Slappy & Grabby can't start that.";
        return dpsCommands.DpsLiveUnavailable() ?? dpsCommands.DpsLiveStart(IpcActorAt(partner), spot, receive, ask);
    }

    /// <summary>Every one going now with you in it (your own hand on yourself: you, twice) - Mine: begun here, by you or with
    /// Dps.Live.Start.</summary>
    private List<(int Giver, int Receiver, int Spot, bool Mine)> IpcDpsLivePairs() {
        var list = new List<(int Giver, int Receiver, int Spot, bool Mine)>();
        if(dpsFrame.DpsLiveSelf is not (var me and not 0)) return list;
        using var lent = Spare.List(out List<(nint From, nint On, int Spot)> pairs);
        dpsFrame.DpsLivePairs(me, pairs);
        if(pairs.Count == 0) return list;
        var index = new Dictionary<nint, int>();
        foreach(var obj in Objects) index.TryAdd(obj.Address, obj.ObjectIndex);
        foreach(var (from, on, which) in pairs)
            if(index.TryGetValue(from, out var giver) && index.TryGetValue(on, out var receiver))
                list.Add((giver, receiver, which, dpsFrame.DpsLiveMine(from, on, which)));
        return list;
    }

    /// <summary>The one between you and them at that spot ended, as its row's X does: theirs into yours
    /// (<paramref name="receive"/>), or yours into theirs. False: that one isn't going.</summary>
    private bool IpcDpsLiveEnd(int partner, int spot, bool receive) =>
        dpsFrame.DpsLiveSelf is var me and not 0 && dpsFrame.DpsLiveEnd(me, IpcActorAt(partner), spot, receive);

    /// <summary>The heart (0), its Cum (1), Clean up (2) or Push out (3) pressed - done as the next frame's drawn: who's in
    /// whom is looked at anew there, one of the last frame may be gone by now.</summary>
    private bool IpcHeartPress(int what) {
        var can = hearts.Ask();
        if(what is < 0 or > 3 || (can & 1 << what) == 0) return false;
        return hearts.HeartPress(what);
    }
}
