using System;
using System.Collections.Generic;
using static GrabbySlappy.IpcObjects;

namespace GrabbySlappy;

/// <summary>Translates between Dalamud object table indices and native actor addresses for IPC calls.</summary>
internal static class IpcObjects {
    /// <summary>The object at that table index - 0 if there's none.</summary>
    internal static nint IpcActorAt(int index) => index >= 0 && index < Objects.Length ? Objects[index]?.Address ?? 0 : 0;

    internal static nint IpcCharacterAt(int index) =>
        IpcActorAt(index) is var actor and not 0 && Objects[index] is Dalamud.Game.ClientState.Objects.Types.ICharacter ? actor : 0;

    internal static Dictionary<nint, int> IpcActorIndexes() {
        var index = new Dictionary<nint, int>();
        foreach(var obj in Objects) index.TryAdd(obj.Address, obj.ObjectIndex);
        return index;
    }
}

// IPC: another plugin (a timeline, say) sets who's posed into whom in GPose - as the DPS tab does by hand. Characters
// by their object table index; spots as DpsNames (0-4). Calls come on the framework / draw thread. (Version 1 - version
// 2, everything the DPS tab does in GPose: IpcGpose.cs, IpcFields.cs, IpcAlign.cs.)
internal sealed partial class Ipc(ActorSettings actorSettings, IpcSettingsChanges ipcSettingsChanges, GposeActors gposeActors, GuestActors guestActors, GposeLinks gposeLinks,
    PosedDps posedDps, ExternalTiming externalTiming, AnimationSync animationSync, DpsPresets dpsPresets, SceneAligns sceneAligns, Crouching crouching,
    ClimaxHearts hearts, DpsCommands dpsCommands, DpsFrame dpsFrame, Action save) {
    private readonly IpcGates ipcGates = new();

    internal void StartIpc() {
        // (it failing: the plugin still loads - only the other plugin can't reach it)
        try { RegisterIpc(); } catch(Exception ex) { Log.Error(ex, "IPC couldn't be registered."); }
    }

    private void RegisterIpc() {
        // (these read one value each: answered from any thread)
        ipcGates.Add("Api.Version", () => 2, 2, anyThread: true);
        ipcGates.Add("IsEnabled", () => actorSettings.Yours().Enabled, false, anyThread: true);
        ipcGates.Add("Dps.IsOn", () => actorSettings.Yours().DpsOn, false, anyThread: true);
        // (DPS only - the whole plugin's switch stays the player's own)
        ipcGates.AddAction("Dps.TurnOn", () => { actorSettings.Yours().DpsOn = true; save(); });
        ipcGates.AddList("Dps.Pose.Pairs", IpcDpsPosePairs);
        ipcGates.Add<int, int, int, bool>("Dps.Pose.Add", IpcDpsPoseAdd, false);
        ipcGates.Add<int, int, int, bool>("Dps.Pose.Remove", IpcDpsPoseRemove, false);
        ipcGates.AddAction("Dps.Pose.Clear", () => { posedDps.Clear(); externalTiming.ClearIpcPoseMarks(); });
        // (out of GPose: that plugin's own characters, on this screen only - Dps.Pose and an actor's Climax, PushOut and CleanUp take them then.
        // Told again while they're there)
        ipcGates.AddAction<int[]>("Actors.Guests", guestActors.Take);
        RegisterGposeIpc();
        animationSync.RegisterAnimIpc(ipcGates);
        RegisterLiveIpc();
    }

    internal void StopIpc() {
        ipcGates.Stop();
        externalTiming.SetExternalTiming(false);
        if(ipcSaveAt >= 0) { ipcSaveAt = -1; save(); }
    }

    private List<(int Giver, int Receiver, int Spot)> IpcDpsPosePairs() {
        var list = new List<(int Giver, int Receiver, int Spot)>();
        if(posedDps.All.Count == 0) return list;
        var index = IpcActorIndexes();
        // (one whose character's no longer in the object table: left out)
        foreach(var (giver, receiver, spot) in posedDps.All)
            if(index.TryGetValue(giver, out var g) && index.TryGetValue(receiver, out var r)) list.Add((g, r, spot));
        return list;
    }

    private bool IpcDpsPoseAdd(int giverIndex, int receiverIndex, int spot) {
        if(spot is < 0 or > 5) return false;
        var posing = Client.IsGPosing;
        var giver = IpcActorAt(giverIndex);
        var receiver = IpcActorAt(receiverIndex);
        if(giver == 0 || receiver == 0 || (giver == receiver && !DpsLink.Hand(spot))) return false;
        if(!(posing ? gposeActors.SceneActorsOffered(giver, receiver) : guestActors.Offered(giver, receiver))) return false;
        var wasMarked = externalTiming.IpcPoseMarked(giver, receiver);
        var added = gposeLinks.AddSceneDps(giver, receiver, spot);
        externalTiming.MarkIpcPose(giver, receiver, added, wasMarked);
        return added;
    }

    private bool IpcDpsPoseRemove(int giverIndex, int receiverIndex, int spot) {
        var giver = IpcActorAt(giverIndex);
        var receiver = IpcActorAt(receiverIndex);
        if(giver == 0 || receiver == 0) return false;
        var removed = posedDps.Remove((giver, receiver, spot));
        externalTiming.DpsPoseByIpcPrune();
        return removed;
    }
}
