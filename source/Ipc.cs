using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy;

// IPC: another plugin (a timeline, say) sets who's posed into whom in GPose - as the DPS tab does by hand. Characters
// by their object table index; spots as DpsNames (0-4). Calls come on the framework / draw thread. (Version 1 - version
// 2, everything the DPS tab does in GPose: IpcGpose.cs, IpcFields.cs, IpcAlign.cs.)
public sealed partial class Plugin {
    // (pairs put there through IPC: their animations' timing is the other plugin's - not started over when they begin)
    private readonly HashSet<(nint Giver, nint Receiver)> dpsPoseByIpc = ByAddress.Set<(nint Giver, nint Receiver)>(k => k.Giver, k => k.Receiver);

    private readonly IpcGates ipcGates = new();

    private void StartIpc() {
        // (it failing: the plugin still loads - only the other plugin can't reach it)
        try { RegisterIpc(); } catch(Exception ex) { Log.Error(ex, "IPC couldn't be registered."); }
    }

    private void RegisterIpc() {
        // (these read one value each: answered from any thread)
        ipcGates.Add("Api.Version", () => 2, 2, anyThread: true);
        ipcGates.Add("IsEnabled", () => config.Enabled, false, anyThread: true);
        ipcGates.Add("Dps.IsOn", () => config.DpsOn, false, anyThread: true);
        // (DPS only - the whole plugin's switch stays the player's own)
        ipcGates.AddAction("Dps.TurnOn", () => { config.DpsOn = true; Save(); });
        ipcGates.AddList("Dps.Pose.Pairs", IpcDpsPosePairs);
        ipcGates.Add<int, int, int, bool>("Dps.Pose.Add", IpcDpsPoseAdd, false);
        ipcGates.Add<int, int, int, bool>("Dps.Pose.Remove", IpcDpsPoseRemove, false);
        ipcGates.AddAction("Dps.Pose.Clear", () => { posedDps.Clear(); ClearIpcPoseMarks(); });
        RegisterGposeIpc();
        animationSync.RegisterAnimIpc(ipcGates);
        RegisterLiveIpc();
    }

    private void StopIpc() {
        ipcGates.Stop();
        SetExternalTiming(false);
        if(ipcSaveAt >= 0) { ipcSaveAt = -1; Save(); }
    }

    private bool IpcPoseMarked(nint giver, nint receiver) => dpsPoseByIpc.Contains((giver, receiver));
    private void UnmarkIpcPose(nint giver, nint receiver) => dpsPoseByIpc.Remove((giver, receiver));
    private void ClearIpcPoseMarks() => dpsPoseByIpc.Clear();

    // (the mark is the pair's: a second hand may not fit, but the first can still be there)
    private void MarkIpcPose(nint giver, nint receiver, bool added, bool wasMarked, IReadOnlyList<(nint Giver, nint Receiver, int Hole)> scenePoses) {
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
    private void DpsPoseByIpcPrune(IReadOnlyList<(nint Giver, nint Receiver, int Hole)> scenePoses) {
        foreach(var pair in dpsPoseByIpc)
            if(!PairStillPosed(scenePoses, pair.Giver, pair.Receiver)) dpsPoseByIpc.Remove(pair);
    }

    /// <summary>The character at that object table index - 0 if there's none.</summary>
    internal static nint IpcActorAt(int index) => index >= 0 && index < Objects.Length ? Objects[index]?.Address ?? 0 : 0;

    private List<(int Giver, int Receiver, int Spot)> IpcDpsPosePairs() {
        var list = new List<(int Giver, int Receiver, int Spot)>();
        if(posedDps.All.Count == 0) return list;
        var index = new Dictionary<nint, int>();
        foreach(var obj in Objects) index.TryAdd(obj.Address, obj.ObjectIndex);
        // (one whose character's no longer in the object table: left out)
        foreach(var (giver, receiver, spot) in posedDps.All)
            if(index.TryGetValue(giver, out var g) && index.TryGetValue(receiver, out var r)) list.Add((g, r, spot));
        return list;
    }

    private bool IpcDpsPoseAdd(int giverIndex, int receiverIndex, int spot) {
        if(!Client.IsGPosing || spot is < 0 or > 5) return false;
        var giver = IpcActorAt(giverIndex);
        var receiver = IpcActorAt(receiverIndex);
        if(giver == 0 || receiver == 0 || (giver == receiver && !DpsLink.Hand(spot))) return false;
        // (only those the DPS tab would offer)
        var actors = dpsActors.DpsPoseActors();
        if(!actors.Any(a => a.Address == giver) || !actors.Any(a => a.Address == receiver)) return false;
        var wasMarked = IpcPoseMarked(giver, receiver);
        var added = gposeLinks.AddSceneDps(giver, receiver, spot);
        MarkIpcPose(giver, receiver, added, wasMarked, posedDps.All);
        return added;
    }

    private bool IpcDpsPoseRemove(int giverIndex, int receiverIndex, int spot) {
        var giver = IpcActorAt(giverIndex);
        var receiver = IpcActorAt(receiverIndex);
        if(giver == 0 || receiver == 0) return false;
        var removed = posedDps.Remove((giver, receiver, spot));
        DpsPoseByIpcPrune(posedDps.All);
        return removed;
    }
}
