using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>What the arms (Arms, ArmHold.cs) need before their frame: whose bodies to have ready, and the hands that will move later in it.</summary>
internal sealed class ArmsAhead(Settings config, Holds holds, HoldPoses holdPoses, Pairs pairs, Actors ownActors, Toybox toybox, HandPreview handPreview, HandPoser handPoser, HandPoser ghostPoser,
    Arms arms, GrabMesh grabMesh, RestingHands restingHands, LineUps lineUps) {
    private HandSlots hands => holds.ActingNow.Hands;
    private readonly List<(nint Who, bool Skin)> armBodiesWanted = new(3);   // two hands and a resting partner

    /// <summary>(Every frame, UI) the arms' bodies.</summary>
    /// <param name="grabKeys">The grab keys are held, the mouse on the world.</param>
    internal void UpdateArmBody(bool grabKeys) {
        PreparePlacedArms();
        var me = Client.IsGPosing ? 0 : Objects.LocalPlayer?.Address ?? 0;
        armBodiesWanted.Clear();
        if(me != 0) WantArmBodies(me);
        arms.UpdateArmBodies(me, armBodiesWanted, grabMesh.PickedWithin(ArmPointIdle)?.Actor ?? 0, grabKeys, holds.AnyHand);
        for(var side = 0; side < 2; side++) arms.PrepareGrasp(side, me != 0 ? hands[side] : null, config.MeasuredSpots);
    }

    /// <summary>Ready before the first reach, also in GPose where there's no measured body.</summary>
    private void PreparePlacedArms() {
        if(SelfActor() is { } self) Ready(self.Address, hands, true);
        if(ownActors.HandsShown != 0) PrepareArmContact(ownActors.HandsShown);
        if(handPreview.Request is { } preview) {
            PrepareArmContact(preview.Actor);
            PrepareArmContact(preview.Target.Actor);
            if(preview.Partner is { } beside) PrepareArmContact(beside.Actor);
        }
        foreach(var remote in pairs.All)
            if(remote.Owner != 0 && (remote.Hands[0] != null || remote.Hands[1] != null || remote.Phone.PhoneUp || remote.Signs.RaisedSign != null ||
               remote.Grabs.FreeSwing[0] != 0 || remote.Grabs.FreeSwing[1] != 0)) Ready(remote.Owner, remote.Hands);
        foreach(var toy in toybox.Now) PrepareArmRig(toy.Actor);
        foreach(var (who, set) in holds.Others) Ready(who, set, true);
        foreach(var (who, set) in holds.Partners) Ready(who, set);
        // (one first seen in the bone update: a prop, a sign in a crowd, a body redrawn)
        foreach(var body in handBodies.Values) body.PrepareArmsAsked();

        void Ready(nint who, HandSlots set, bool chooseGrip = false) {
            PrepareArmContact(who);
            if(set != hands && set.PairDetail < 2) arms.PrepareTold(who, set);
            // (both arms from the first frame: UpdatePartners runs in the bone update)
            foreach(var hold in set) {
                if(hold == null) continue;
                if(hold.Actor != who) PrepareArmContact(hold.Actor);
                if(chooseGrip) handPoser.PrepareGrip(hold);
            }
        }
    }

    /// <summary>The thickness available to a new hold. The ghost and the real hands each pose it on their own.</summary>
    private void PrepareArmContact(nint who) {
        if(who == 0 || PrepareArmRig(who) is not { } pair) return;
        var shape = MeasuredFor(who, ask: false)?.Shape;
        var count = HandBody(who).PrepareObstacles(pair, shape);
        handPoser.PrepareObstacles(pair.Pose.Bones.Length, count);
        ghostPoser.PrepareObstacles(pair.Pose.Bones.Length, count);
    }

    /// <summary>Before the first reach, leave room for the arms the hands will move later this frame.</summary>
    internal void MarkWaitingArms() {
        if(holds.AnyHand && SelfActor() is { } me) Mark(me.Address, hands);
        foreach(var remote in pairs.All) {
            if(remote.Owner == 0 || remote.Hands[0] == null && remote.Hands[1] == null) continue;
            remote.Hands.PairDetail = LiveHands.HandsDetail(remote.Owner, remote.Hands);
            if(remote.Hands.PairDetail < 2) Mark(remote.Owner, remote.Hands);
        }
        foreach(var (who, set) in holds.Others) Mark(who, set);
        // UpdatePartners can change whom they hold before their turn.
        foreach(var (who, set) in holds.Partners) if(LiveHands.HandsDetail(who, set) < 2) Mark(who, set);

        void Mark(nint who, HandSlots set) {
            handBodies.TryGetValue(who, out var owner);
            for(var side = 0; side < 2; side++) {
                if(set[side] is not { Leash: false } hold || hold.Away && hold.Weight <= 0) continue;
                var free = holdPoses.LeftFree(who, side, hold);
                if(!free.Owner) owner?.ArmWaiting(side, true);
                // On the first frame UpdatePartners hasn't made the answering hand yet.
                if(!free.Other && !hold.Partner && !hold.Releasing && !hold.Away && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand &&
                    handBodies.TryGetValue(hold.Actor, out var other)) other.ArmWaiting(ZoneDef.HandSideOf(hold.Zone), true);
            }
        }
    }

    // Keep the first position and merge stronger requests from a second hand or the line-up.
    private void QueueBody(nint who, bool skin) {
        if(who == 0) return;
        for(var i = 0; i < armBodiesWanted.Count; i++) {
            if(armBodiesWanted[i].Who != who) continue;
            if(skin) armBodiesWanted[i] = (who, true);
            return;
        }
        armBodiesWanted.Add((who, skin));
    }

    private void WantArmBodies(nint me) {
        // (one taken before they were ready goes the plain way to its end: made all the same, the next click has them)
        foreach(var hold in hands)
            if(hold is { Releasing: false } && (hold.Arm.NewArm != false || ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin) && hold.Actor != me) QueueBody(hold.Actor, false);
        // (a hand DPS on them that may go by its grasp - HandGrasp.cs: their skin too, it's what the arm keeps out of)
        if(config.MeasuredSpots)
            foreach(var hold in hands)
                if(hold is { Releasing: false, Arm.Grasp: not false } && (hold.Stroking || hold.Finger) && hold.Actor != me) QueueBody(hold.Actor, true);
        // (who your hands rest on in a DPS - DpsRestHands.cs: ready before it starts, from the line-up on)
        if(!restingHands.DpsRestWanted) return;
        var resting = restingHands.DpsRestPartner(me);
        if(resting == 0 && lineUps.Partner is var lining and not 0 && ObjectAlive(lining)) resting = lining;
        if(resting != me) QueueBody(resting, true);
    }
}
