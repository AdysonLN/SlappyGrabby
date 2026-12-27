using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// A pair can be posed over IPC whether or not the other plugin times the whole scene.
internal sealed class ExternalTiming(IReadOnlyList<(nint Giver, nint Receiver, int Hole)> scenePoses, Func<bool> isGposing) {
    // (pairs put there through IPC: their animations' timing is the other plugin's - not started over when they begin)
    private readonly HashSet<(nint Giver, nint Receiver)> dpsPoseByIpc = ByAddress.Set<(nint Giver, nint Receiver)>(k => k.Giver, k => k.Receiver);

    internal bool IpcPoseMarked(nint giver, nint receiver) => dpsPoseByIpc.Contains((giver, receiver));
    internal void UnmarkIpcPose(nint giver, nint receiver) => dpsPoseByIpc.Remove((giver, receiver));
    internal void ClearIpcPoseMarks() => dpsPoseByIpc.Clear();

    // (the mark is the pair's: a second hand may not fit, but the first can still be there)
    internal void MarkIpcPose(nint giver, nint receiver, bool added, bool wasMarked) {
        if(added || (wasMarked && PairStillPosed(scenePoses, giver, receiver))) dpsPoseByIpc.Add((giver, receiver));
    }

    private static bool PairStillPosed(IReadOnlyList<(nint Giver, nint Receiver, int Hole)> scenePoses, nint giver, nint receiver) {
        for(var i = 0; i < scenePoses.Count; i++) {
            var pair = scenePoses[i];
            if(pair.Giver == giver && pair.Receiver == receiver) return true;
        }
        return false;
    }

    /// <summary>(Every frame, and as pairs go) the IPC marks of pairs no longer posed: dropped.</summary>
    internal void DpsPoseByIpcPrune() {
        foreach(var pair in dpsPoseByIpc)
            if(!PairStillPosed(scenePoses, pair.Giver, pair.Receiver)) dpsPoseByIpc.Remove(pair);
    }

    private bool timingRequested;   // (the other plugin plays the animations: no DPS posed in GPose is started over, sped up or lined up here - whoever put it there)
    internal bool TimingIsTheirs => timingRequested && isGposing();
    internal void SetExternalTiming(bool on) => timingRequested = on;

    /// <summary>In a DPS posed in GPose, the timing the other plugin's: how fast and from where it plays isn't ours.</summary>
    internal bool PoseTimedByIpc(nint actor) {
        if(!TimingIsTheirs) return false;
        for(var i = 0; i < scenePoses.Count; i++) {
            var pair = scenePoses[i];
            if(pair.Giver == actor || pair.Receiver == actor) return true;
        }
        return false;
    }

    /// <summary>In a DPS the other plugin posed itself, whoever has the timing.</summary>
    internal bool PosedByIpc(nint actor) {
        foreach(var pair in dpsPoseByIpc)
            if(pair.Giver == actor || pair.Receiver == actor) return true;
        return false;
    }

    private bool wasPosing;
    internal void TimingGposeTick(bool posing) {
        if(wasPosing && !posing) SetExternalTiming(false);
        wasPosing = posing;
    }
}
