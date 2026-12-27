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

    /// <summary>A hand's: the doer's hand (left 0 / right 1) on the other one - kind 0 a stroke, 1 fingering her pussy, 2 the butthole.</summary>
    internal void DpsPoseAddHand(nint doer, nint other, int side, int kind) {
        if(doer == 0 || other == 0) return;
        var hole = side == 0 ? DpsLeftHand : DpsRightHand;
        // (as the list has a hand's: the one touched first, then whose hand it is)
        posedDps.Add(other, doer, hole);
        dpsPoseKinds.Remove((other, doer, hole));
        if(kind is 1 or 2) dpsPoseKinds[(other, doer, hole)] = kind;
    }

    /// <summary>A rimjob: the doer's mouth on the other one's butthole.</summary>
    internal void DpsPoseAddRim(nint doer, nint other) {
        if(doer == 0 || other == 0 || doer == other) return;
        // (as the list has a mouth's: the one licked first, then whose mouth it is)
        posedDps.Add(other, doer, 2);
        posedDps.MarkAnal((other, doer, 2));
    }

    /// <summary>(The rows) a posed mouth that's on the butthole.</summary>
    internal bool DpsPoseRim(nint from, nint on, int which) => which == 2 && posedDps.KindOf((from, on, which)) == 2;

    // ---------------------------------------------------------------- a hand held

    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Giver, nint Receiver)> gposeHandAsks = new();

    /// <summary>The giver's hand - the one toward them - takes the receiver's, whose arm comes to meet it (kept, as any
    /// grab in GPose, till it's let go of).</summary>
    internal void GposeHandHold(nint giver, nint receiver) {
        if(giver == 0 || receiver == 0 || giver == receiver) return;
        gposeHandAsks.Enqueue((giver, receiver));
    }

    // (a hand just asked for counts already, though it's taken at the next bone update)
    private List<(nint Giver, nint Receiver)> GposeHandPairs() =>
        GposeHandHolds().Select(h => (h.Giver, h.Receiver)).Concat(gposeHandAsks).Distinct().ToList();

    private void GposeHandLetGo(nint giver, nint receiver) {
        for(var n = gposeHandAsks.Count; n > 0 && gposeHandAsks.TryDequeue(out var ask); n--)
            if(ask != (giver, receiver)) gposeHandAsks.Enqueue(ask);
        foreach(var hand in GposeHandHolds())
            if(hand.Giver == giver && hand.Receiver == receiver) hand.Hold.LetGo(HandRelease.GPose);
    }

    /// <summary>(With the hands, each frame.) The hands asked for: taken.</summary>
    private unsafe void GposeHandAsksRun() {
        if(gposeHandAsks.IsEmpty) return;
        while(gposeHandAsks.TryDequeue(out var ask)) {
            var (giver, receiver) = ask;
            if(!Client.IsGPosing || !ObjectAlive(giver) || !ObjectAlive(receiver) || Pose(giver, out _) == null || Pose(receiver, out _) == null) continue;
            var set = giver == (SelfActor()?.Address ?? 0) ? holds.ActingNow.Hands : holds.KeepFor(giver);
            var from = (GameObjectStruct*)giver;
            var to = (GameObjectStruct*)receiver;
            var side = SideToward(from->Position, from->Rotation, to->Position);
            var hold = HandHold.TakeHand(side, receiver, (Vector3)to->Position);
            set.Take(side, hold);
            StartGrip(hold, hold.Part.SurfaceWorld);
        }
    }

    /// <summary>The hands held between GPose's actors, for the rows: whose hand, whose it holds.</summary>
    private List<(nint Giver, nint Receiver, HandHold Hold)> GposeHandHolds() {
        var found = new List<(nint, nint, HandHold)>();
        if(!Client.IsGPosing) return found;
        void From(nint owner, Holds.Slots set) {
            foreach(var h in set)
                if(h is { Releasing: false, Partner: false, Leash: false } && h.Actor != owner && h.Zone >= 0 && h.Zone < ZoneDef.All.Length && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand)
                    found.Add((owner, h.Actor, h));
        }
        try {
            if(SelfActor() is { } self) From(self.Address, holds.Own);
            foreach(var (who, set) in holds.Others) From(who, set);
        } catch(InvalidOperationException) { }   // (changed under us this frame: next frame)
        return found;
    }

    // ---------------------------------------------------------------- a leash, a balloon

    /// <summary>A leash from the giver's right hand to the receiver - or, a balloon: the receiver floating on it.</summary>
    internal void GposeLeashAdd(nint holder, nint leashed, bool balloon) {
        if(!Client.IsGPosing || holder == 0 || leashed == 0 || holder == leashed) return;
        if(!balloon && (DrawnLalafell(holder) || DrawnLalafell(leashed))) return;
        leashes.PoseLeashAdd(holder, leashed, balloon);
    }
}
