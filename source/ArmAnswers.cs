using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// What the arms (Arms, ArmHold.cs) don't know themselves, and are told: whose bodies to have ready, and what else has hold of somebody (ArmNeeds).
public sealed partial class Plugin {
    private readonly List<(nint Who, bool Skin)> armBodiesWanted = new();   // (made anew every frame)

    /// <summary>(Every frame, UI) the arms' bodies.</summary>
    private void UpdateArmBody() {
        PreparePlacedArms();
        var me = Client.IsGPosing ? 0 : Objects.LocalPlayer?.Address ?? 0;
        armBodiesWanted.Clear();
        if(me != 0) WantArmBodies(me);
        arms.UpdateArmBodies(me, armBodiesWanted, lastPick is { } pick && (DateTime.UtcNow - lastPickAt).TotalMilliseconds < ArmPointIdle ? pick.Actor : 0);
        for(var side = 0; side < 2; side++) arms.PrepareGrasp(side, me != 0 && config.MeasuredSpots ? hands[side] : null);
    }

    /// <summary>Ready before the first reach, also in GPose where there's no measured body.</summary>
    private void PreparePlacedArms() {
        if(SelfActor() is { } self) Ready(self.Address, hands, true);
        if(actorHandsShown != 0) PrepareArmContact(actorHandsShown);
        if(handPreviewRequest is { } preview) {
            PrepareArmContact(preview.Actor);
            PrepareArmContact(preview.Target.Actor);
            if(preview.Partner is { } beside) PrepareArmContact(beside.Actor);
        }
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && (remote.Hands[0] != null || remote.Hands[1] != null || remote.Phone.PhoneUp || remote.Signs.RaisedSign != null ||
               remote.Grabs.FreeSwing[0] != 0 || remote.Grabs.FreeSwing[1] != 0)) Ready(remote.Owner, remote.Hands);
        foreach(var toy in toybox.Now) PrepareArmRig(toy.Actor);
        foreach(var (who, set) in holds.Others) Ready(who, set, true);
        foreach(var (who, set) in holds.Partners) Ready(who, set);
        // (one first seen in the bone update: a prop, a sign in a crowd, a body redrawn)
        foreach(var body in handBodies.Values) body.PrepareArmsAsked();

        void Ready(nint who, Holds.Slots set, bool chooseGrip = false) {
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
    private void MarkWaitingArms() {
        if(AnyHand && SelfActor() is { } me) Mark(me.Address, hands);
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || remote.Hands[0] == null && remote.Hands[1] == null) continue;
            remote.Hands.PairDetail = HandsDetail(remote.Owner, remote.Hands);
            if(remote.Hands.PairDetail < 2) Mark(remote.Owner, remote.Hands);
        }
        foreach(var (who, set) in holds.Others) Mark(who, set);
        // UpdatePartners can change whom they hold before their turn.
        foreach(var (who, set) in holds.Partners) if(HandsDetail(who, set) < 2) Mark(who, set);

        void Mark(nint who, Holds.Slots set) {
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

    private void WantArmBodies(nint me) {
        // (one taken before they were ready goes the plain way to its end: made all the same, the next click has them)
        foreach(var hold in hands)
            if(hold is { Releasing: false } && (hold.Arm.NewArm != false || ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin) && hold.Actor != me) armBodiesWanted.Add((hold.Actor, false));
        // (a hand DPS on them that may go by its grasp - HandGrasp.cs: their skin too, it's what the arm keeps out of)
        if(config.MeasuredSpots)
            foreach(var hold in hands)
                if(hold is { Releasing: false, Arm.Grasp: not false } && (hold.Stroking || hold.Finger) && hold.Actor != me) armBodiesWanted.Add((hold.Actor, true));
        // (who your hands rest on in a DPS - DpsRestHands.cs: ready before it starts, from the line-up on)
        if(!DpsRestWanted) return;
        var resting = DpsRestPartner(me);
        if(resting == 0 && lineUps.Partner is var lining and not 0 && ObjectAlive(lining)) resting = lining;
        if(resting != 0 && resting != me) armBodiesWanted.Add((resting, true));
    }

    /// <summary>A pair's hands are on something, or somebody's have hold of theirs.</summary>
    private bool ArmsHolding(nint actor) => RemoteFor(actor)?.Hands is { } theirs && (theirs[0] != null || theirs[1] != null) ||
        holds.Partners.TryGetValue(actor, out var held) && (held[0] != null || held[1] != null);

    /// <summary>Whether nothing else poses this arm: only then it's this one's to move.</summary>
    private bool ArmFree(nint actor, int side) {
        if(Client.IsGPosing || phoneWeight.ContainsKey(actor) || kissing.InPose(actor) || scene.InCarryPose(actor) || balloons.Dangles(actor) ||
           signs.InSign(actor, side) || holds.Partners.TryGetValue(actor, out var held) && held[side] != null ||
           cuffs.ContainsKey(actor) || carryWeight.ContainsKey(actor) || leashFistPosed.ContainsKey((actor, side)) || frontArmWeight.GetValueOrDefault(actor) > 0) return false;
        if(SelfActor()?.Address == actor ? this.fight.Active || hands[side] != null : RemoteFor(actor)?.Fight is { } fight && (fight.In || fight.Down)) return false;
        if(scene.Dps.Has(actor)) return false;
        foreach(var t in toybox.Now) if(t.Actor == actor && t.Toy.Side == side) return false;
        // (something in that hand, or it lies on a table, a wall: that's where it stays)
        return propHands.RpArmWeight(actor, side) is not > 0 && (LeanArms(actor) >> side & 1) == 0;
    }

    /// <summary>Whether you may lean for a hand: as HandsTwist asks for it.</summary>
    private bool ArmMayLean(nint actor) => config.GrabTwist && !scene.InCarryPose(actor) && !kissing.InPose(actor) &&
        !(hands[0] is { Stroking: true, Releasing: false } || hands[1] is { Stroking: true, Releasing: false });

    /// <summary>Whether this hold of yours may go by the grasp this frame: the settings, a stroking grip or fingering, nothing the
    /// plain way alone knows. Settled false once it's been refused.</summary>
    internal bool GraspFor(HandHold hold, nint actor, bool afterKiss, bool grip, bool fingering) =>
        hold.Arm.Grasp != false && config.MeasuredSpots && !afterKiss && !Client.IsGPosing && !hold.Test && !hold.Slap && !hold.Pat &&
        (hold.Releasing && hold.Arm.Grasp == true || grip && hold.Stroking && !hold.Finger && testToy.ShaftOf(hold.Actor) == null || fingering && hold.Grip.FingerHole is { } hole && MeasuredSpots.LeftAlone(hole, hold.Grip.FingerWhich)) &&
        !LalaOnly(actor) && !LalaOnly(hold.Actor);
}
