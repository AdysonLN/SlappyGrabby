using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Ipc;

namespace GrabbySlappy;

// IPC: another plugin (a timeline, say) sets who's posed into whom in GPose - as the DPS tab does by hand. Characters
// by their object table index; spots as DpsNames (0-4). Calls come on the framework / draw thread. (Version 1 - version
// 2, everything the DPS tab does in GPose: IpcGpose.cs, IpcFields.cs, IpcAlign.cs.)
public sealed partial class Plugin {
    // (pairs put there through IPC: their animations' timing is the other plugin's - not started over when they begin)
    private readonly HashSet<(nint Giver, nint Receiver)> dpsPoseByIpc = ByAddress.Set<(nint Giver, nint Receiver)>(k => k.Giver, k => k.Receiver);

    private ICallGateProvider<int>? ipcVersion;
    private ICallGateProvider<bool>? ipcIsEnabled;
    private ICallGateProvider<bool>? ipcDpsIsOn;
    private ICallGateProvider<object>? ipcDpsTurnOn;
    private ICallGateProvider<List<(int Giver, int Receiver, int Spot)>>? ipcDpsPosePairs;
    private ICallGateProvider<int, int, int, bool>? ipcDpsPoseAdd;
    private ICallGateProvider<int, int, int, bool>? ipcDpsPoseRemove;
    private ICallGateProvider<object>? ipcDpsPoseClear;

    private void StartIpc() {
        // (it failing: the plugin still loads - only the other plugin can't reach it)
        try { RegisterIpc(); } catch(Exception ex) { Log.Error(ex, "IPC couldn't be registered."); }
    }

    private void RegisterIpc() {
        ipcVersion = Interface.GetIpcProvider<int>("GrabbySlappy.Api.Version");
        ipcVersion.RegisterFunc(() => IpcTry("version", () => 2, 2));
        ipcDpsIsOn = Interface.GetIpcProvider<bool>("GrabbySlappy.Dps.IsOn");
        ipcIsEnabled = Interface.GetIpcProvider<bool>("GrabbySlappy.IsEnabled");
        ipcIsEnabled.RegisterFunc(() => IpcTry("is enabled", () => config.Enabled, false));
        ipcDpsIsOn.RegisterFunc(() => IpcTry("is on", () => config.DpsOn, false));
        ipcDpsTurnOn = Interface.GetIpcProvider<object>("GrabbySlappy.Dps.TurnOn");
        // (DPS only - the whole plugin's switch stays the player's own. From another thread than the game's: this and those below
        // change nothing and have nothing to tell. The ones above read one value each: answered from any)
        ipcDpsTurnOn.RegisterAction(() => IpcTry("turn on", () => { if(!Framework.IsInFrameworkUpdateThread) return; config.DpsOn = true; Save(); }));
        ipcDpsPosePairs = Interface.GetIpcProvider<List<(int Giver, int Receiver, int Spot)>>("GrabbySlappy.Dps.Pose.Pairs");
        ipcDpsPosePairs.RegisterFunc(() => IpcTry("pairs", () => Framework.IsInFrameworkUpdateThread ? IpcDpsPosePairs() : new(), new List<(int Giver, int Receiver, int Spot)>()));
        ipcDpsPoseAdd = Interface.GetIpcProvider<int, int, int, bool>("GrabbySlappy.Dps.Pose.Add");
        ipcDpsPoseAdd.RegisterFunc((giver, receiver, spot) => IpcTry("add", () => Framework.IsInFrameworkUpdateThread && IpcDpsPoseAdd(giver, receiver, spot), false));
        ipcDpsPoseRemove = Interface.GetIpcProvider<int, int, int, bool>("GrabbySlappy.Dps.Pose.Remove");
        ipcDpsPoseRemove.RegisterFunc((giver, receiver, spot) => IpcTry("remove", () => Framework.IsInFrameworkUpdateThread && IpcDpsPoseRemove(giver, receiver, spot), false));
        ipcDpsPoseClear = Interface.GetIpcProvider<object>("GrabbySlappy.Dps.Pose.Clear");
        ipcDpsPoseClear.RegisterAction(() => IpcTry("clear", () => { if(!Framework.IsInFrameworkUpdateThread) return; dpsPose.Clear(); DpsPoseByIpcPrune(); }));
        RegisterGposeIpc();
        RegisterAnimIpc();
        RegisterLiveIpc();
    }

    private void StopIpc() {
        // (each on its own: one that fails doesn't leave the others registered)
        void Off(Action step) { try { step(); } catch(Exception ex) { Log.Warning($"[ipc] unregister: {ex}"); } }
        Off(() => ipcVersion?.UnregisterFunc());
        Off(() => ipcIsEnabled?.UnregisterFunc());
        Off(() => ipcDpsIsOn?.UnregisterFunc());
        Off(() => ipcDpsTurnOn?.UnregisterAction());
        Off(() => ipcDpsPosePairs?.UnregisterFunc());
        Off(() => ipcDpsPoseAdd?.UnregisterFunc());
        Off(() => ipcDpsPoseRemove?.UnregisterFunc());
        Off(() => ipcDpsPoseClear?.UnregisterAction());
        foreach(var off in ipcGposeOff) Off(off);
        ipcGposeOff.Clear();
        externalTiming = false;
        if(ipcSaveAt >= 0) { ipcSaveAt = -1; Off(Save); }
    }

    /// <summary>An IPC call's body: what goes wrong logged, the safe answer given instead.</summary>
    internal static T IpcTry<T>(string what, Func<T> body, T otherwise) {
        try { return body(); }
        catch(Exception ex) { Log.Warning(ex, $"[ipc] {new OurText(what)}: {ex}"); return otherwise; }
    }
    internal static void IpcTry(string what, Action body) {
        try { body(); }
        catch(Exception ex) { Log.Warning(ex, $"[ipc] {new OurText(what)}: {ex}"); }
    }

    // (the ones called every frame: the body made once, what it's called with passed on)
    internal static T IpcTry<A, T>(string what, Func<A, T> body, A with, T otherwise) {
        try { return body(with); }
        catch(Exception ex) { Log.Warning(ex, $"[ipc] {new OurText(what)}: {ex}"); return otherwise; }
    }
    internal static void IpcTry<A>(string what, Action<A> body, A with) {
        try { body(with); }
        catch(Exception ex) { Log.Warning(ex, $"[ipc] {new OurText(what)}: {ex}"); }
    }

    /// <summary>(Every frame, and as pairs go) the IPC marks of pairs no longer posed: dropped.</summary>
    private void DpsPoseByIpcPrune() {
        if(dpsPoseByIpc.Count > 0) dpsPoseByIpc.RemoveWhere(k => !dpsPose.Any(p => p.Giver == k.Giver && p.Receiver == k.Receiver));
    }

    /// <summary>The character at that object table index - 0 if there's none.</summary>
    internal static nint IpcActorAt(int index) => index >= 0 && index < Objects.Length ? Objects[index]?.Address ?? 0 : 0;

    private List<(int Giver, int Receiver, int Spot)> IpcDpsPosePairs() {
        var list = new List<(int Giver, int Receiver, int Spot)>();
        if(dpsPose.Count == 0) return list;
        var index = new Dictionary<nint, int>();
        foreach(var obj in Objects) index.TryAdd(obj.Address, obj.ObjectIndex);
        // (one whose character's no longer in the object table: left out)
        foreach(var (giver, receiver, spot) in dpsPose)
            if(index.TryGetValue(giver, out var g) && index.TryGetValue(receiver, out var r)) list.Add((g, r, spot));
        return list;
    }

    private bool IpcDpsPoseAdd(int giverIndex, int receiverIndex, int spot) {
        if(!Client.IsGPosing || spot is < 0 or > 5) return false;
        var giver = IpcActorAt(giverIndex);
        var receiver = IpcActorAt(receiverIndex);
        if(giver == 0 || receiver == 0 || (giver == receiver && !DpsHand(spot))) return false;
        // (only those the DPS tab would offer)
        var actors = DpsPoseActors();
        if(!actors.Any(a => a.Address == giver) || !actors.Any(a => a.Address == receiver)) return false;
        var was = dpsPoseByIpc.Contains((giver, receiver));
        DpsPoseAdd(giver, receiver, spot);
        var added = dpsPose.Contains((giver, receiver, spot));   // (16 already: not added)
        // (marked again - also when it wasn't added but the pair's other hand, put there through IPC too, still is)
        if(added || (was && dpsPose.Any(p => p.Giver == giver && p.Receiver == receiver))) dpsPoseByIpc.Add((giver, receiver));
        return added;
    }

    private bool IpcDpsPoseRemove(int giverIndex, int receiverIndex, int spot) {
        var giver = IpcActorAt(giverIndex);
        var receiver = IpcActorAt(receiverIndex);
        if(giver == 0 || receiver == 0) return false;
        var removed = dpsPose.Remove((giver, receiver, spot));
        DpsPoseByIpcPrune();
        return removed;
    }
}
