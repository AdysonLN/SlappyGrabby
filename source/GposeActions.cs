using System;
using System.Collections.Generic;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// GPose's "Action" list (the DPS window there): besides a shaft in a spot - a hand's stroke, a hand fingering her pussy or
// the butthole (which, said outright - not worked out from the body), and the other things two actors do: one carried,
// a hand held, a leash, a balloon. Each between the giver and the receiver picked there.
public sealed partial class Plugin {
    // (a posed hand: 1 - fingering her pussy whatever the body has; 2 - the butthole. None: a stroke - or, no shaft there, fingering)
    private readonly Dictionary<(nint Giver, nint Receiver, int Hole), int> dpsPoseKinds = new();
    private HashSet<(nint From, nint On, int Which)> dpsFinger = new();

    /// <summary>A hand's: the doer's hand (left 0 / right 1) on the other one - kind 0 a stroke, 1 fingering her pussy, 2 the butthole.</summary>
    internal void DpsPoseAddHand(nint doer, nint other, int side, int kind) {
        if(doer == 0 || other == 0) return;
        var hole = side == 0 ? DpsLeftHand : DpsRightHand;
        // (as the list has a hand's: the one touched first, then whose hand it is)
        DpsPoseAdd(other, doer, hole);
        dpsPoseKinds.Remove((other, doer, hole));
        if(kind is 1 or 2) dpsPoseKinds[(other, doer, hole)] = kind;
    }

    // ---------------------------------------------------------------- carried

    internal readonly List<(nint Carrier, nint Carried, int Kind)> sceneCarries = new();

    internal void SceneCarryAdd(nint carrier, nint carried) {
        if(carrier == 0 || carried == 0 || carrier == carried) return;
        sceneCarries.RemoveAll(c => c.Carried == carried || (c.Carrier == carried && c.Carried == carrier));   // (carried by one at a time - never by the one they carry)
        if(sceneCarries.Count < 8) sceneCarries.Add((carrier, carried, CarryFirstKind[0]));
    }

    internal void SceneCarryRemove(nint carrier, nint carried) => sceneCarries.RemoveAll(c => c.Carrier == carrier && c.Carried == carried);

    // ---------------------------------------------------------------- a hand held

    /// <summary>The giver's hand - the one toward them - takes the receiver's (kept, as any grab in GPose, till it's let go of).</summary>
    internal unsafe void GposeHandHold(nint giver, nint receiver) {
        if(giver == 0 || receiver == 0 || giver == receiver || !ObjectAlive(giver) || !ObjectAlive(receiver)) return;
        HandHold?[] set;
        if(giver == (SelfActor()?.Address ?? 0)) set = hands;
        else if(!gposeHands.TryGetValue(giver, out set!)) gposeHands[giver] = set = new HandHold?[2];
        var from = (GameObjectStruct*)giver;
        var to = (GameObjectStruct*)receiver;
        var side = SideToward(from->Position, from->Rotation, to->Position);
        var hold = new HandHold {
            Side = side, Actor = receiver, Zone = ZoneDef.HandZone(1 - side), HasTarget = true, Size = 1,
            SurfaceWorld = (Vector3)to->Position + Vector3.UnitY, OutwardWorld = Vector3.UnitZ, UpWorld = Vector3.UnitY,
        };
        set[side] = hold;
        StartGrip(hold, hold.SurfaceWorld);
    }

    // ---------------------------------------------------------------- a leash, a balloon

    /// <summary>A leash from the giver's right hand to the receiver - or, a balloon: the receiver floating on it.</summary>
    internal void GposeLeashAdd(nint holder, nint leashed, bool balloon) {
        if(!Client.IsGPosing || holder == 0 || leashed == 0 || holder == leashed) return;
        PoseLeashAdd(holder, leashed, 1, balloon ? BalloonCord(PickedLook()) : PickedLook());
        foreach(var (h, line) in poseLeashes) if(h == holder && line.Actor == leashed) line.Balloon = balloon;
        PoseLeashesChanged();
    }

    internal void GposeLeashRemove(nint holder, nint leashed) {
        if(poseLeashes.RemoveAll(p => p.Holder == holder && p.Line.Actor == leashed) > 0) PoseLeashesChanged();
    }
}
