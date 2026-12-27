using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// Going into GPose, everyone there is a new actor - a copy of them: how far down each one was (crouched by hand, knelt
// to a mouth's reach) is kept by character, so it began again from standing on the copy. Handed over here: each one's
// legs as they were, onto their copy as it turns up - and back when GPose is left.
internal sealed partial class GposeSession {
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint From, nint To)> stanceMoves = new();
    private readonly Dictionary<nint, nint> gposeStanceMoved = new();   // (who - their copy there)
    private bool gposeStanceIn;
    private long gposeStanceUntil;

    /// <summary>(Logged out) nobody's legs to hand over.</summary>
    internal void GposeStanceForget() { gposeStanceMoved.Clear(); stanceMoves.Clear(); }

    /// <summary>(Every frame, the game's update.)</summary>
    private void GposeStanceTick() {
        var gposing = Client.IsGPosing;
        if(gposing != gposeStanceIn) {
            gposeStanceIn = gposing;
            if(gposing) { gposeStanceMoved.Clear(); gposeStanceUntil = Environment.TickCount64 + 5000; }
        }
        // (the copies turn up a moment after going in: looked for a few seconds)
        if(!gposing || Environment.TickCount64 > gposeStanceUntil) return;
        if(Objects.LocalPlayer is { } self && !gposeStanceMoved.ContainsKey(self.Address) && actorSettings.GposeSelfCopy() is { } me && me.Address != self.Address) {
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
    internal void StanceMovesRun() {
        // (out: back onto themselves, right as the copies go. Told by the windows it was a frame late: nobody's there, so the legs
        // had been let go of, and everyone knelt down all over again)
        if(gposeStanceMoved.Count > 0) {
            var gposing = Client.IsGPosing;
            foreach(var (who, copy) in gposeStanceMoved)
                if(!gposing || !ObjectAlive(copy)) { stanceMoves.Enqueue((copy, who)); gposeStanceMoved.Remove(who); }
        }
        if(stanceMoves.IsEmpty) return;
        while(stanceMoves.TryDequeue(out var move)) {
            var (from, to) = move;
            if(from == 0 || to == 0 || from == to) continue;
            stances.HandOver(from, to);
            standing.MovedTo(from, to);   // (stepped up to something: there on the copy too)
            oral.HandOverLegs(from, to);
            List<(nint From, nint On)>? keys = null;
            foreach(var key in oral.Pairs) if(key.From == from || key.On == from) (keys ??= new()).Add(key);
            if(keys == null) continue;
            foreach(var key in keys) {
                var now = (key.From == from ? to : key.From, key.On == from ? to : key.On);
                oral.HandOverRun(key, now);
            }
        }
    }
}
