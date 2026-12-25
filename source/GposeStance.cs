using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// Going into GPose, everyone there is a new actor - a copy of them: how far down each one was (crouched by hand, knelt
// to a mouth's reach) is kept by character, so it began again from standing on the copy. Handed over here: each one's
// legs as they were, onto their copy as it turns up - and back when GPose is left.
public sealed partial class Plugin {
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint From, nint To)> stanceMoves = new();
    private readonly Dictionary<nint, nint> gposeStanceMoved = new();   // (who - their copy there)
    private bool gposeStanceIn;
    private long gposeStanceUntil;

    /// <summary>(Logged out) nobody's legs to hand over.</summary>
    private void GposeStanceForget() { gposeStanceMoved.Clear(); stanceMoves.Clear(); }

    /// <summary>(Every frame, the game's update.)</summary>
    private void GposeStanceTick() {
        var gposing = Client.IsGPosing;
        if(gposing != gposeStanceIn) {
            gposeStanceIn = gposing;
            if(gposing) { gposeStanceMoved.Clear(); gposeStanceUntil = Environment.TickCount64 + 5000; }
            else {
                // (out: back onto themselves)
                foreach(var (who, copy) in gposeStanceMoved) stanceMoves.Enqueue((copy, who));
                gposeStanceMoved.Clear();
            }
        }
        // (the copies turn up a moment after going in: looked for a few seconds)
        if(!gposing || Environment.TickCount64 > gposeStanceUntil) return;
        if(Objects.LocalPlayer is { } self && !gposeStanceMoved.ContainsKey(self.Address) && GposeSelfCopy() is { } me && me.Address != self.Address) {
            gposeStanceMoved[self.Address] = me.Address;
            stanceMoves.Enqueue((self.Address, me.Address));
        }
        foreach(var remote in remotes.Values) {
            var who = remote.Owner;
            if(who == 0 || gposeStanceMoved.ContainsKey(who)) continue;
            var copy = GposeCopyOf(who);
            if(copy == 0 || copy == who) continue;
            gposeStanceMoved[who] = copy;
            stanceMoves.Enqueue((who, copy));
        }
    }

    /// <summary>(With the bones, each frame.) The legs handed over - and a mouth's own going, by who it's between.</summary>
    private void StanceMovesRun() {
        while(stanceMoves.TryDequeue(out var move)) {
            var (from, to) = move;
            if(from == 0 || to == 0 || from == to) continue;
            if(kissStances.Remove(from, out var stance)) kissStances[to] = stance;
            if(leanBodies.Remove(from, out var stood)) { stood.Frame = renderFrame; leanBodies[to] = stood; }   // (stepped up to something: there on the copy too)
            if(oralLegs.Remove(from, out var legs)) oralLegs[to] = legs;
            List<(nint From, nint On)>? keys = null;
            foreach(var key in oralRuns.Keys) if(key.From == from || key.On == from) (keys ??= new()).Add(key);
            if(keys == null) continue;
            foreach(var key in keys) {
                var now = (key.From == from ? to : key.From, key.On == from ? to : key.On);
                if(oralRuns.Remove(key, out var run) && !oralRuns.ContainsKey(now)) { run.Frame = renderFrame; oralRuns[now] = run; }
            }
        }
    }
}
