using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// GPose's "Action" list (the DPS window there): besides a shaft in a spot - a hand's stroke, a hand fingering her pussy or
// the butthole (which, said outright - not worked out from the body), and the other things two actors do: one carried,
// a hand held, a leash, a balloon. Each between the giver and the receiver picked there.
public sealed partial class Plugin {
    // (a posed hand: 1 - fingering her pussy whatever the body has; 2 - the butthole. None: a stroke - or, no shaft there, fingering)
    private readonly Dictionary<(nint Giver, nint Receiver, int Hole), int> dpsPoseKinds = ByAddress.Map<(nint Giver, nint Receiver, int Hole), int>(k => k.Giver, k => k.Receiver);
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

    /// <summary>A rimjob: the doer's mouth on the other one's butthole.</summary>
    internal void DpsPoseAddRim(nint doer, nint other) {
        if(doer == 0 || other == 0 || doer == other) return;
        // (as the list has a mouth's: the one licked first, then whose mouth it is)
        DpsPoseAdd(other, doer, 2);
        if(dpsPose.Contains((other, doer, 2))) dpsPoseKinds[(other, doer, 2)] = 2;
    }

    /// <summary>(The rows) a posed mouth that's on the butthole.</summary>
    internal bool DpsPoseRim(nint from, nint on, int which) => which == 2 && dpsPoseKinds.TryGetValue((from, on, which), out var kind) && kind == 2;

    // ---------------------------------------------------------------- carried

    /// <summary>One actor carried by another: how (its own way of carrying, and where the hands go) and moved / turned off that.</summary>
    internal sealed class SceneCarry {
        public nint Carrier;
        public CarryOne One = null!;        // (Target: the carried one)
        public Vector3 Nudge, Turn;         // (left / up / forward, metres - tipped / turned / rolled, degrees: as the carry window's sliders)
    }
    private readonly List<SceneCarry> sceneCarries = new();

    internal void SceneCarryAdd(nint carrier, nint carried) {
        if(carrier == 0 || carried == 0 || carrier == carried) return;
        sceneCarries.RemoveAll(c => c.One.Target == carried || (c.Carrier == carried && c.One.Target == carrier));   // (carried by one at a time - never by the one they carry)
        if(sceneCarries.Count < 8) sceneCarries.Add(new SceneCarry { Carrier = carrier, One = new CarryOne { Target = carried, Kind = CarryFirstKind[0], On = true } });
    }

    internal void SceneCarryRemove(nint carrier, nint carried) => sceneCarries.RemoveAll(c => c.Carrier == carrier && c.One.Target == carried);

    // ---------------------------------------------------------------- a hand held

    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Giver, nint Receiver)> gposeHandAsks = new();
    // (the way a posed pair holds hands, picked in the row: the giver's pick for the receiver)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Giver, nint Receiver), int> sceneHoldPicks = ByAddress.Shared<(nint Giver, nint Receiver), int>(k => k.Giver, k => k.Receiver);

    /// <summary>The giver's hand - the one toward them - takes the receiver's, whose arm comes to meet it (kept, as any
    /// grab in GPose, till it's let go of).</summary>
    internal void GposeHandHold(nint giver, nint receiver) {
        if(giver == 0 || receiver == 0 || giver == receiver) return;
        gposeHandAsks.Enqueue((giver, receiver));
    }

    /// <summary>(With the hands, each frame.) The hands asked for: taken.</summary>
    private unsafe void GposeHandAsksRun() {
        while(gposeHandAsks.TryDequeue(out var ask)) {
            var (giver, receiver) = ask;
            if(!Client.IsGPosing || !ObjectAlive(giver) || !ObjectAlive(receiver) || Pose(giver, out _) == null || Pose(receiver, out _) == null) continue;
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
    }

    /// <summary>The hands held between GPose's actors, for the rows: whose hand, whose it holds.</summary>
    private List<(nint Giver, nint Receiver, HandHold Hold)> GposeHandHolds() {
        var found = new List<(nint, nint, HandHold)>();
        if(!Client.IsGPosing) return found;
        void From(nint owner, HandHold?[] set) {
            foreach(var h in set)
                if(h is { Releasing: false, Partner: false, Leash: false } && h.Actor != owner && h.Zone >= 0 && h.Zone < ZoneDef.All.Length && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand)
                    found.Add((owner, h.Actor, h));
        }
        try {
            if(SelfActor() is { } self) From(self.Address, handsOwn);
            foreach(var (who, set) in gposeHands) From(who, set);
        } catch(InvalidOperationException) { }   // (changed under us this frame: next frame)
        return found;
    }

    internal static string[] SceneHoldNames => sceneHoldNames ??= SideKinds.Select(k => HoldName(k, false)).ToArray();
    private static string[]? sceneHoldNames;
    internal int SceneHoldPick(nint giver, nint receiver) => sceneHoldPicks.TryGetValue((giver, receiver), out var step) ? Math.Clamp(step, 0, SideKinds.Length - 1) : 0;
    internal void SceneHoldPickSet(nint giver, nint receiver, int step) {
        ByAddress.MakeRoom(sceneHoldPicks, 32, (giver, receiver));
        sceneHoldPicks[(giver, receiver)] = step;
    }

    // ---------------------------------------------------------------- a leash, a balloon

    /// <summary>A leash from the giver's right hand to the receiver - or, a balloon: the receiver floating on it.</summary>
    internal void GposeLeashAdd(nint holder, nint leashed, bool balloon) {
        if(!Client.IsGPosing || holder == 0 || leashed == 0 || holder == leashed) return;
        if(!balloon && (DrawnLalafell(holder) || DrawnLalafell(leashed))) return;
        PoseLeashAdd(holder, leashed, 1, balloon ? BalloonCord(PickedLook()) : PickedLook());
        foreach(var (h, line) in poseLeashes) if(h == holder && line.Actor == leashed) line.Balloon = balloon;
        PoseLeashesChanged();
    }

    internal void GposeLeashRemove(nint holder, nint leashed) {
        if(poseLeashes.RemoveAll(p => p.Holder == holder && p.Line.Actor == leashed) > 0) PoseLeashesChanged();
    }
}
