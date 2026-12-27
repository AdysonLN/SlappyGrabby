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
        ipcGates.AddAction("Dps.Pose.Clear", () => { posedDps.Clear(); DpsPoseByIpcPrune(); });
        RegisterGposeIpc();
        animationSync.RegisterAnimIpc(ipcGates);
        RegisterLiveIpc();
    }

    private void StopIpc() {
        ipcGates.Stop();
        externalTiming = false;
        if(ipcSaveAt >= 0) { ipcSaveAt = -1; Save(); }
    }

    /// <summary>(Every frame, and as pairs go) the IPC marks of pairs no longer posed: dropped.</summary>
    private void DpsPoseByIpcPrune() {
        if(dpsPoseByIpc.Count > 0) dpsPoseByIpc.RemoveWhere(k => !posedDps.All.Any(p => p.Giver == k.Giver && p.Receiver == k.Receiver));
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
        var was = dpsPoseByIpc.Contains((giver, receiver));
        var added = AddSceneDps(giver, receiver, spot);
        // (marked again - also when it wasn't added but the pair's other hand, put there through IPC too, still is)
        if(added || (was && posedDps.All.Any(p => p.Giver == giver && p.Receiver == receiver))) dpsPoseByIpc.Add((giver, receiver));
        return added;
    }

    private bool AddSceneDps(nint giver, nint receiver, int spot) {
        // (a link removed since the last frame still has its kind until the next one)
        var link = (giver, receiver, spot);
        if(!posedDps.Contains(link)) posedDps.ForgetKind(link);
        posedDps.Add(giver, receiver, spot);
        return posedDps.Contains(link);   // (16 already: not added)
    }

    private bool IpcDpsPoseRemove(int giverIndex, int receiverIndex, int spot) {
        var giver = IpcActorAt(giverIndex);
        var receiver = IpcActorAt(receiverIndex);
        if(giver == 0 || receiver == 0) return false;
        var removed = posedDps.Remove((giver, receiver, spot));
        DpsPoseByIpcPrune();
        return removed;
    }
}
