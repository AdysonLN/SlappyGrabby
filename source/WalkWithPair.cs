using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

/// <summary>Target spot, velocity, facing, and movement state sent by a pair who is leading your character.</summary>
internal sealed class LeadInfo {
    public Vector3 Spot;            // where they want you (world)
    public Vector2 Velocity;        // how they move (world XZ, per second)
    public bool Walking;            // walking, not running
    public bool Jumping;            // jumping (you jump with them)
    public float Facing = float.NaN; // the way they face (radians) - you face the same way (or them, face to face)
    public bool FaceToFace;
    public bool Calling;            // they hold their hold hands key: come over to their side (hands not joined yet)
    public string To = string.Empty; // who it's for (their ident)
    public bool Turning;            // turning on the spot (you turn with them, by as much)
    public bool Moving;             // walking / running (not just standing there)
    public bool Led;                // they're leading you off (not just holding your hand standing)
    public ushort Anim;             // their own movement animation now (a walk, run, strafe - 0: none)
    public float DrawnFacing = float.NaN;   // the way their model's drawn facing (turned from their facing in a diagonal strafe)
    public Vector3 Leader = new(float.NaN);   // where they are (on their screen) - you show them there, against you
    public DateTime At;
}

// Walking with a pair who leads you by the hand (opt-in: "Walk with a pair who leads me"): their plugin sends the spot
// beside them (or in front, face to face) and how they move; yours walks you there - through the game's own movement
// input, the very thing your keys / stick feed (what navigation plugins use): never a position set, nothing sped up.
// Any key or stick of yours takes over at once (and for a couple of seconds after).
internal sealed partial class Following(Settings config, Walker walker, Holds holds, HoldHandsKey holdHandsKey,
    Leading leading, Leading.People people, Companions companions, Carrying carrying, Leashes leashes,
    Grabbing grabbing, Names names, Consents consents, LetGoOfAll letGo, StatCounts statCounts, Action saveStats) {
    private HandSlots hands => holds.ActingNow.Hands;
    /// <summary>Where a game you're at wants you (TableGame.cs). Null: nowhere.</summary>
    private Func<Vector3?> seat = static () => null;
    internal void Also(Func<Vector3?> asked) => seat = asked;
    internal bool Active => followingPair;
    internal nint Owner => followingPair ? followedOwner : 0;

    private bool walkSaid, leadWasJumping, approachSaid;
    private float? turnOffset;   // turning on the spot with them: how you faced against them when it started
    private bool catchingUp;
    private readonly CammyFreeCam cammyFreeCam = new(() => clock.Elapsed.TotalSeconds);

    /// <summary>All there is just now that needs standard movement.</summary>
    internal StandardWhy StandardWhyNow(bool phoneUp, bool fighting) =>
        (Active ? StandardWhy.Following : 0) | (carrying.CarryingNow ? StandardWhy.Carrying : 0) | (phoneUp ? StandardWhy.Phone : 0) | (fighting ? StandardWhy.Fight : 0);

    /// <summary>You walk with somebody, whoever leads, or we have you walk, turn or stay: the camera isn't to go after every bit of that (StillCamera.cs).
    /// All the while hands are held: with each change of who leads it'd swing round.</summary>
    // (not whoever Leading has: those others lead by the hand near you are in there as well, for your screen - the setting went to Never on people who
    // did nothing at all. Nor a leash that moves nobody)
    internal bool MovesTogether => Active || walker.HasYou || statHoldingHand || holdHandsKey.Down || carrying.CarryingNow || carrying.CarriedBy != 0 || leashes.Reaching != 0 && !leashes.ReachClipped;

    private bool VanillaFollowOn => config.VanillaFollow && people.DevKey.IsDev();
    private bool statOnLeash, statHoldingHand;
    private DateTime notWalkedSince;       // (on a leash or carried, but you can't be walked: since when)

    /// <summary>Every frame: a pair leading you by the hand (and saying where): walk there.</summary>
    internal void Tick() {
        walker.StartHook();
        var (onTheirLeash, leashLocked, carryLocked) = MovementLocks();
        var slowWalk = SlowWalk();
        var pace = followingPair ? WalkPace.Keep : slowWalk ? WalkPace.Walk : WalkPace.Restore;
        void Go(Vector3? target = null, float facing = float.NaN) =>
            walker.SetOrder(new(target, facing, pace, followingPair ? followingSince : null, onTheirLeash, leashLocked, carryLocked));

        void Finish(string reason) {
            End(EndWhy.Stopped, reason);
            if(!slowWalk) pace = WalkPace.Restore;
        }
        walker.CancelIdleJump();
        // (a duty / PvP: nothing walks you anywhere)
        if(NoFollowHere) {
            if(followingPair) Finish("in a duty / PvP");
            WalkWhy("in a duty / PvP - nobody leads you here");
            Go();
            return;
        }
        if(walker.UpdateClickMove(config.ClickMoveTest && people.DevKey.IsDev(), out var click, out var clickFace)) { Go(click, clickFace); walker.StuckJump(true); return; }
        if(UpdateGrabApproach(out var goal, out var grabFace)) { Go(goal, grabFace); return; }
        if(!config.WalkWithPair || !walker.IsOn || Client.IsGPosing || SelfRiding() || Objects.LocalPlayer is not { } self) {
            var whyNot = !config.WalkWithPair ? "off in settings" : !walker.IsOn ? "no movement hook" : "gpose / riding / not logged in";
            if(followingPair) Finish(whyNot);
            WalkWhy(whyNot);
            if(walker.IsOn && !Client.IsGPosing && seat() is { } place) { pace = WalkPace.Walk; Go(place); } else Go();
            return;
        }
        PutTargetBack();
        if(WhoLeads(self, out var why) is { } next) {
            var (remote, lead) = next;
            lead = FollowLeader(self, remote, lead, onTheirLeash || leashLocked);
            pace = catchingUp ? WalkPace.Run : WalkPace.Walk;
            // your own choice: the game's /follow walks you after them - nothing steered here
            if(VanillaFollowOn) {
                Go();
                WalkWhy("following them with the game's /follow");
                FollowWithGame(remote.Owner, lead, self);
                JumpWith(lead);
                SayOnce("following the pair who leads you (the game's /follow)");
                return;
            }
            StopGameFollow("walking with them the plugin's way now");
            var (target, facing, tailStanding) = Destination(self, remote, lead);
            Go(target, facing);
            JumpWith(lead);
            walker.StuckJump(false);
            SettleRemember(remote.Owner, lead, tailStanding ? self.Rotation : facing, !catchingUp);
            SayOnce("walking with the pair who leads you by the hand");
            return;
        }
        // let go of: not stopped dead wherever you'd got to - on to your place beside them, facing as they do (FollowNatural.cs)
        if(SettleStep(self.Position, self.Rotation, followingPair)) {
            End(EndWhy.Settling, why);
            pace = settleWalk ? WalkPace.Walk : WalkPace.Run;
            Go(settleSpot, settleFacing);
            return;
        }
        Finish(why);
        // (to your shot round a pool table, to your seat: by itself)
        if(seat() is { } there) { pace = WalkPace.Walk; Go(there); WalkWhy("to your place at a table"); return; }
        Go();
        WalkWhy(why);
    }

    /// <summary>A grab out of your hand's reach (the button still held): walking over to them - to just in front of
    /// them, on your side. False: not now (any key / stick of yours stops it).</summary>
    private unsafe bool UpdateGrabApproach(out Vector3 goal, out float facing) {
        goal = default;
        facing = float.NaN;
        if(grabbing.WalkingForGrab is not { } p) { approachSaid = false; return false; }
        if(!walker.IsOn || Objects.LocalPlayer is not { } me || SelfRiding() || !ObjectAlive(p.Target.Actor)) return false;
        if(walker.MovedAt > p.ApproachAt.AddSeconds(0.15)) { p.Stop(); Log.Information("[hands] you moved yourself - not walking over any more"); return false; }
        if(!approachSaid) { approachSaid = true; Log.Information($"[hands] walking over to {names.Who(p.Target.Actor)} ({FlatDistance(ActorAt(p.Target.Actor), me.Position):0.0} m)"); }
        // where the part is now (moved on with them) - and the side of it your hand comes at it from: its outside (in
        // front of a breast, behind a cheek); stood that far off it, facing it
        var part = p.Target.Centre + (ActorAt(p.Target.Actor) - p.ActorAtPress);
        var outward = Vector3.Transform(p.Target.Outward, p.Target.RootRotation);
        outward.Y = 0;
        if(outward.LengthSquared() < 0.04f) { outward = me.Position - part; outward.Y = 0; }   // (straight up / down: from your side)
        var way = outward.LengthSquared() > 1e-4f ? Vector3.Normalize(outward) : Vector3.UnitZ;
        goal = part + way * (p.Closer ? 0.12f : 0.28f);   // (close enough that the hand is well in reach before it gets there - it takes hold on the way)
        goal.Y = me.Position.Y;
        var left = FlatDistance(goal, me.Position);
        if(left < 0.25f) p.Arrived();
        // (close: turned to face the part - the hand on that side comes at it)
        if(left < 0.9f) facing = MathF.Atan2(part.X - me.Position.X, part.Z - me.Position.Z);
        return true;
    }

    private (bool OnTheirLeash, bool LeashLocked, bool CarryLocked) MovementLocks() {
        // (a leash in free mode: you're on it, but it doesn't move you or take your keys - a balloon always does)
        bool onLeash = false, onAnyLeash = false;
        if(Objects.LocalPlayer is { } leashedMe)
            foreach(var remote in people.Pairs.All)
                if(remote.Owner != 0) foreach(var line in remote.Leashes.LeashLines) if(line.Actor == leashedMe.Address) { onAnyLeash = true; if(remote.Leashes.LeashMode != 2 || line.Balloon) onLeash = true; }
        if(carrying.CarriedBy != 0) onLeash = true;
        // (you can't be walked for a couple of seconds - they're too far off, you're mounted...: your keys are yours till
        // you can again, not both standing still. The one holding you only standing there sends no spot: you stay put)
        var stuck = false;
        if(onLeash && !followingPair && Objects.LocalPlayer is { } heldOne) {
            stuck = SelfRiding();
            foreach(var remote in people.Pairs.All)
                if(remote.Owner != 0 && leashes.LeashedBy(remote.Owner) &&
                   (remote.Walk.Lead != null || (leading.LeaderReallyAt(remote.Owner) is { } theirs && Vector3.Distance(theirs, heldOne.Position) > 20))) stuck = true;
        }
        if(!stuck) notWalkedSince = default;
        else if(notWalkedSince == default) notWalkedSince = DateTime.UtcNow;
        var walkedByThem = config.WalkWithPair && (notWalkedSince == default || (DateTime.UtcNow - notWalkedSince).TotalSeconds < 2);
        var carryLocked = carrying.CarriedBy != 0 && walkedByThem && config.Enabled && !Client.IsGPosing && !NoFollowHere;   // (carried: moved by the one carrying you, like on a leash - Carry.cs)
        if(onAnyLeash && !statOnLeash) statCounts.Count(ref config.StatTimesLeashed);
        if(onAnyLeash != statOnLeash) Log.Act("leash", $"you're {(onAnyLeash ? "on a pair's leash (or balloon string)" : "off every pair's leash")}");
        statOnLeash = onAnyLeash;
        var leashLocked = onLeash && walkedByThem && config.Enabled && !Client.IsGPosing && !VanillaFollowOn && !NoFollowHere;
        var onTheirLeash = onLeash && config.Enabled && !Client.IsGPosing && !NoFollowHere;
        return (onTheirLeash, leashLocked, carryLocked);
    }

    private bool SlowWalk() {
        // holding someone's hand: you slow-walk (your walk toggle on - put back as it was once you let go)
        var holdingHand = false;
        if(Objects.LocalPlayer is { } holder)
            foreach(var h in hands)
                if(h is { Releasing: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor != holder.Address) holdingHand = true;
        if(Objects.LocalPlayer is { } heldBy)
            foreach(var remote in people.Pairs.All) if(HoldsMyHand(remote, heldBy.Address)) holdingHand = true;
        if(holdingHand && !statHoldingHand) statCounts.Count(ref config.StatHandsHeld);
        statHoldingHand = holdingHand;
        saveStats();
        if(holdHandsKey.Down) holdingHand = true;   // (the hold hands key held: slow-walking at once)
        if(holdingHand) cammyFreeCam.Off();
        // (a player on your leash: slow-walking too, like holding a hand - only minions / NPCs on it: you can run)
        var leashing = false;
        foreach(var line in leashes.Mine) if(!leashes.FreeFor(line) && ObjectAlive(line.Actor) && people.Pairs.IsPlayer(line.Actor)) { leashing = true; break; }   // (free mode: no slow walk)
        // (a player you drag by the tail too (TailDrag.cs) - a pair: once agreed: they come along walking backwards - a walk
        // they can keep up with)
        if(config.LeadByHand && Objects.LocalPlayer is { } tailHolder)
            foreach(var h in hands)
                if(leading.TailLeadHold(h, tailHolder.Address) && people.Pairs.IsPlayer(h!.Actor) && (!people.Roster.IsPair(h.Actor) || people.WalkAgreedWith(h.Actor))) leashing = true;
        // (carrying someone: slow-walking too - and on standard movement, like the one being led: StandardWhyNow, Carry.cs)
        var carryingSomeone = carrying.CarryingNow;
        return (holdingHand || leashing || carryingSomeone) && config.WalkWhenHolding;
    }

    private (RemotePlayer Pair, LeadInfo Lead)? WhoLeads(IGameObject self, out string why) {
        // (just let go of everything: walking with nobody for a moment, till their hands have let go too)
        if(letGo.JustNow) { why = "let go of everything"; return null; }
        why = "no pair is leading you";
        foreach(var remote in people.Pairs.All) {
            if(remote.Walk.Lead is not { } lead) continue;
            if(CannotFollow(self, remote, lead) is { } blocked) { why = blocked; continue; }
            return (remote, lead);
        }
        return null;
    }

    private string? CannotFollow(IGameObject self, RemotePlayer remote, LeadInfo lead) {
        if(remote.Owner == 0) return "a pair sends where to walk, but they aren't around here";
        var holdsMine = HoldsMyHandOnly(remote, self.Address);
        // (dragged by the tail - in their hand now, not out of reach: walking backwards - sent as face to face; a plain hold
        // on it walks nobody)
        if(DragsMyTail(remote, self.Address)) holdsMine = true;
        // (hands joined - or were a moment ago: a hand swap / re-grip on either side takes a moment, and the walk
        // carries on through it rather than stopping and dropping their copy back to where they really are)
        // (or they're calling you over with their hold hands key - whitelisted only)
        var calling = lead.Calling && consents.HandsAgreed(remote);
        if(leashes.LeashedBy(remote.Owner)) holdsMine = true;   // (on their leash - accepted: LeashConsent.cs)
        if(holdsMine || leading.IHoldHandOf(remote.Owner)) remote.Walk.JoinedAt = DateTime.UtcNow;
        else if(!calling && (DateTime.UtcNow - remote.Walk.JoinedAt).TotalSeconds > 1.5) return "they send where to walk, but your hands aren't joined here";
        if(!people.WalkAgreed(remote)) return "hand holding / the leash not accepted yet";
        if(!calling && leading.ILead(remote)) return "you lead (you pressed a movement key last)";
        // (too far for a hand to be held: not this)
        // (fallen behind - a backpedal, a strafe, a wall: still following, running to catch up; only really far is it off -
        // the leader lets go of one stuck that far anyway)
        if(leading.LeaderReallyAt(remote.Owner) is { } leaderAt && Vector3.Distance(leaderAt, lead.Spot) > 12) return "their spot for you is far from where they are";
        if(Vector3.Distance(self.Position, lead.Spot) > 20) return $"their spot for you is {Vector3.Distance(self.Position, lead.Spot):0.0} m away (over 20)";
        return null;
    }

    private LeadInfo FollowLeader(IGameObject self, RemotePlayer remote, LeadInfo lead, bool leashed) {
        WalkWhy("walking with them");
        // ("Delayed random following": what they sent a moment ago - all of it - FollowNatural.cs)
        var late = FollowLateOn(leashed);
        if(late) lead = lateLead.Of(remote.Owner, lead);
        if(!followingPair || remote.Walk.ClaimAt > followingSince) followingSince = remote.Walk.ClaimAt == default ? DateTime.UtcNow : remote.Walk.ClaimAt;
        followingPair = true;
        followedOwner = remote.Owner;
        // the one leading you: a copy of them walking with you, placed as they see themselves against you (smooth -
        // no network steps); standing (holding your hand in an emote, say) or copies off: the real one, nudged
        // (the game's /follow: their real character must stay where the server has them - it's what /follow walks to -
        // so never held / swapped for a copy then; only drawn beside you)
        var shownAt = self.Position;
        if((config.PairCopies || config.RealPairs) && lead.Led && !VanillaFollowOn) { RestoreLeader(); LeaderCopy(remote.Owner, lead, shownAt); }
        else { EndLeaderCopy(); ShowLeader(remote.Owner, lead, shownAt, late); }
        // a walk with them - a run only to catch up: from 3 m behind till back within 1.5 m
        var behind = FlatDistance(lead.Spot, self.Position);
        if(behind > 3f) catchingUp = true; else if(behind < 1.5f) catchingUp = false;
        return lead;
    }

    private (Vector3 Target, float Facing, bool TailStanding) Destination(IGameObject self, RemotePlayer remote, LeadInfo lead) {
        // a little ahead of where they want you, by how they move (what's sent is a moment old)
        var target = FollowTrail(lead, self.Position);
        // face the way they do (face to face: them) - strafing / backpedalling along, not turning to run
        var leadFacing = lead.Facing;
        var facing = float.NaN;
        if(config.MatchFacing && !float.IsNaN(leadFacing)) facing = WrapPi(leadFacing + (lead.FaceToFace ? MathF.PI : 0));
        // they turn on the spot: you turn with them, by as much (however you faced against them, you still do)
        if(lead.Turning && !lead.Moving && !float.IsNaN(leadFacing)) {
            turnOffset ??= WrapPi(self.Rotation - leadFacing);
            facing = WrapPi(leadFacing + turnOffset.Value);
        } else turnOffset = null;
        // (dragged by the tail, not pulled just now (sent as face to face only while pulled): you stand as you are - not turned
        // to their facing, nor round with them as they turn on the spot; let go of, still as you are)
        var tailStanding = !lead.FaceToFace && leading.TailLead(remote) < 0;
        // (and right where they have you - not stepped on ahead by how they move: walking up to you, or round you, moves
        // nobody)
        if(tailStanding) { facing = float.NaN; turnOffset = null; target = lead.Spot; }
        return (target, facing, tailStanding);
    }

    private void JumpWith(LeadInfo lead) {
        // they jumped: you jump too (the game's own Jump - as if you'd pressed it)
        if(lead.Jumping && !leadWasJumping) walker.Jump("your pair jumped - jumping with them");
        leadWasJumping = lead.Jumping;
    }

    private void SayOnce(string what) {
        if(walkSaid) return;
        walkSaid = true;
        companions.CloneSay(what);
    }

    internal enum EndWhy { Stopped, Settling, FrameFailed, TurnedOff }

    internal void End(EndWhy why, string detail = "") {
        // A failed frame drops the movement order. The pair can still lead on the next one.
        if(why == EndWhy.FrameFailed) { walker.Stop(); return; }
        if(why == EndWhy.TurnedOff) {
            carrying.EndCarryFollow();
            walker.End();
        }
        if(why == EndWhy.Stopped) walkSaid = false;
        followingPair = false;
        followedOwner = 0;
        // Turning off already restored the leader and let go of their copy in separate steps.
        if(why == EndWhy.TurnedOff) return;
        StopGameFollow(detail);
        leadWasJumping = false;
        turnOffset = null;
        pairTrail.Clear();
        if(why == EndWhy.Settling) WalkWhy("let go of - stepping to your place beside them");
        RestoreLeader();
        EndLeaderCopy();
    }

    // ---- the game's own /follow (your choice in settings): started once they walk off, again if it's dropped (you moved
    // yourself on a leash, a corner it gave up at); stopped by one frame of a step when nobody leads you any more
    private nint gameFollowing;
    private DateTime gameFollowAskedAt, gameFollowStillSince;
    private Vector3 gameFollowStillAt;
    private (IGameObject? Was, nint Leader, DateTime At)? gameFollowTargetBack;

    private unsafe void FollowWithGame(nint leader, LeadInfo lead, IGameObject self) {
        var now = DateTime.UtcNow;
        var them = ObjectAt(leader);
        if(them == null) return;
        var off = FlatDistance((Vector3)them->Position, self.Position);
        if(Vector3.Distance(self.Position, gameFollowStillAt) > 0.3f) { gameFollowStillAt = self.Position; gameFollowStillSince = now; }
        // (you pressing a key just now: a moment before starting it again - on a leash; hand in hand that's you leading)
        var youMoved = (now - walker.MovedAt).TotalSeconds < 1;
        if(gameFollowing != leader) {
            // (standing hand in hand: nothing yet - once they walk off)
            if(!(lead.Moving || off > 2.5f) || youMoved) return;
            AskGameFollow(leader, "they walk off");
            return;
        }
        // following, but you've stood still while they're off a way: the game's follow dropped - again (not too often)
        var still = (now - gameFollowStillSince).TotalSeconds > 1.5;
        if(still && off > 3f && !youMoved && (now - gameFollowAskedAt).TotalSeconds > 3) AskGameFollow(leader, $"it dropped ({off:0.0} m off, you stood still)");
    }

    private void AskGameFollow(nint leader, string why) {
        IGameObject? them = null;
        foreach(var obj in Objects) if(obj.Address == leader) { them = obj; break; }
        if(them == null) return;
        // (/follow follows the target: theirs for a moment, yours back after - unless you've picked another since)
        var was = Targets.Target;
        if(gameFollowTargetBack == null) gameFollowTargetBack = (was, leader, DateTime.UtcNow);
        Targets.Target = them;
        GameCommand("/follow");
        gameFollowing = leader;
        gameFollowAskedAt = DateTime.UtcNow;
        gameFollowStillSince = DateTime.UtcNow;
        walker.GameFollowStep(false);
        Log.Information($"[walk] /follow - {new OurText(why)}");
    }

    private void StopGameFollow(string why) {
        PutTargetBack();
        if(gameFollowing == 0) return;
        gameFollowing = 0;
        // (your keys stopped it already: nothing more)
        if((DateTime.UtcNow - walker.MovedAt).TotalSeconds < 0.5) { Log.Information($"[walk] /follow over ({new OurText(why)}) - you moved yourself"); return; }
        walker.GameFollowStep(true);
        Log.Information($"[walk] /follow over ({new OurText(why)}) - a step stops it");
    }

    /// <summary>(Every frame) The target /follow took: yours back a moment later.</summary>
    private void PutTargetBack() {
        if(gameFollowTargetBack is not { } back || (DateTime.UtcNow - back.At).TotalSeconds < 0.3) return;
        gameFollowTargetBack = null;
        if(Targets.Target?.Address != back.Leader) return;   // (you've picked something else since: yours)
        Targets.Target = back.Was is { } was && ObjectAlive(was.Address) ? was : null;
    }

    // ---- your screen, being led: the one leading you shown where they see themselves against you (their screen
    // places you beside them - this places them beside you the same way; only where they're drawn)
    private nint shownLeader;
    private readonly DrawOffset leaderOffset = new();
    private Vector3 leaderWanted, leaderLastReal, followerLastAt;

    internal unsafe void RestoreLeader() {
        if(shownLeader == 0) return;
        if(ObjectAlive(shownLeader)) ((GameObjectStruct*)shownLeader)->SetDrawOffset(0, 0, 0);
        shownLeader = 0;
        leaderWanted = Vector3.Zero;
        leaderOffset.ResetLeader();
    }

    private unsafe void ShowLeader(nint who, LeadInfo lead, Vector3 me, bool late) {
        if(shownLeader != who) RestoreLeader();
        if(who == 0 || float.IsNaN(lead.Leader.X)) return;
        var obj = ObjectAt(who);
        if(obj == null) return;
        shownLeader = who;
        var real = (Vector3)obj->Position;
        var realDelta = Horizontal(real - leaderLastReal);
        if(realDelta.Length() > 0.6f) realDelta = Vector3.Zero;
        var realStep = realDelta.Length();
        leaderLastReal = real;
        var meDelta = Horizontal(me - followerLastAt);
        if(meDelta.Length() > 0.6f) meDelta = Vector3.Zero;
        followerLastAt = me;
        var dt = Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0.001f, 0.1f);
        // where they'd stand against you, as they see it
        // (drawn next frame: where you and they will be by then - or they jitter by a frame's step)
        var wanted = (me + meDelta) + (lead.Leader - lead.Spot) - (real + realDelta);
        if(wanted.Length() > (late ? 15f : 3f)) wanted = Vector3.Zero;   // (following late: they're that much ahead by now)
        // (far off: something's wrong - show them where they are)
        leaderWanted = Vector3.Lerp(leaderWanted, wanted, 1 - MathF.Exp(-dt * 25));
        if(!float.IsNaN(lead.Facing)) obj->SetRotation(lead.Facing);
        if(Root(who, out var drawnAt, out _, out _)) leaderOffset.LearnLeader(Horizontal(drawnAt - real), realStep);
        var facing = float.IsNaN(lead.Facing) ? obj->Rotation : lead.Facing;
        leaderOffset.WriteLed(obj, leaderWanted, facing, 0);
    }

    // ---- the one leading you, as a copy (like one you lead: placed and animated by your plugin - their mods on it)
    private Vector3 leaderCopyLastMe;
    private Vector3? leaderCopyOffset;

    private unsafe void LeaderCopy(nint owner, LeadInfo lead, Vector3 me) {
        if(float.IsNaN(lead.Leader.X)) return;
        var realLeader = companions.PairOfCopy(owner) is var r and not 0 ? r : owner;
        var obj = ObjectAt(realLeader);
        if(obj == null) return;
        var dt = Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0.001f, 0.1f);
        // (what's set now is drawn next frame: where you'll be by then)
        var meStep = Horizontal(me - leaderCopyLastMe);
        if(meStep.Length() > 0.6f) meStep = Vector3.Zero;
        leaderCopyLastMe = me;
        // (where they are against your spot: it comes ~10 times a second, and it changes as they speed up / slow down and
        // turn - used as it comes, the copy jumped with each one: eased in instead, every frame)
        var offset = lead.Leader - lead.Spot;
        // (no further from you than comfortably holding hands - plus a little for the trail / drag behind them)
        var mySide = hands[0] is { Releasing: false } h0 && (h0.Actor == realLeader || h0.Actor == owner) ? 0 : 1;
        var natural = leading.NaturalApart(Objects.LocalPlayer?.Address ?? 0, mySide, realLeader, 1 - mySide);
        var flat = new Vector2(offset.X, offset.Z);
        if(natural < 5 && flat.Length() > natural + 0.35f) {
            flat *= (natural + 0.35f) / flat.Length();
            offset = new Vector3(flat.X, offset.Y, flat.Y);
        }
        if(leaderCopyOffset is not { } eased || Vector3.Distance(eased, offset) > 2f) eased = offset;
        else eased = Vector3.Lerp(eased, offset, 1 - MathF.Exp(-dt * 8));
        leaderCopyOffset = eased;
        leading.PlaceLeader(owner, realLeader, obj, lead, me + meStep + eased, dt);
    }

    internal void EndLeaderCopy() {
        leading.LetGoLeader();
        leaderCopyOffset = null;
    }

    private string walkWhyWas = string.Empty;
    /// <summary>(Log: why you are / aren't walking with a pair - when it changes.)</summary>
    private void WalkWhy(string why) {
        if(why == walkWhyWas) return;
        walkWhyWas = why;
        Log.Information($"[walk] with a pair: {new OurText(why)}");
    }

    private readonly System.Collections.Generic.List<Vector3> pairTrail = new();
    private DateTime trailAt;

    /// <summary>The pair's trail: the spots they want you at, in order - walked through so turns aren't cut across.</summary>
    // (carried: always, at a second - Carry.cs)
    private bool FollowLateOn(bool leashed) => carrying.CarriedBy != 0 || (config.DelayedFollowing && !leashed);

    private Vector3 FollowTrail(LeadInfo lead, Vector3 me) {
        void Add(Vector3 spot) {
            if(pairTrail.Count == 0 || FlatDistance(pairTrail[^1], spot) > 0.3f) pairTrail.Add(spot);
            if(pairTrail.Count > 60) pairTrail.RemoveAt(0);
        }
        if(lead.At != trailAt) {
            trailAt = lead.At;
            Add(lead.Spot);
        }
        // passed / reached: gone - and one further along already as close: a shortcut, everything before it goes
        for(var i = pairTrail.Count - 1; i >= 0; i--)
            if(FlatDistance(pairTrail[i], me) < 0.6f) { pairTrail.RemoveRange(0, i + 1); break; }
        // (the last stretch - or nothing queued: where they want you now, a little ahead by how they move)
        // (what's sent only comes when something changes: an old one is them standing - no running ahead)
        var fresh = (DateTime.UtcNow - lead.At).TotalSeconds < 0.5;
        if(pairTrail.Count <= 1) return fresh ? lead.Spot + new Vector3(lead.Velocity.X, 0, lead.Velocity.Y) * 0.2f : lead.Spot;
        return pairTrail[0];
    }
}

internal sealed partial class Leading {
    /// <summary>Where the one leading you is by the game (not by what they send): their real character's place - held on
    /// your screen, where the game would have had them.</summary>
    internal unsafe Vector3? LeaderReallyAt(nint owner) {
        var real = companions.PairOfCopy(owner) is var r and not 0 ? r : owner;
        if(real == 0 || !ObjectAlive(real)) return null;
        if(heldPlayers.ServerSpot(real) is { } held) return held;
        var at = (Vector3)((GameObjectStruct*)real)->Position;
        return float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z) ? at : null;
    }

    private DateTime copyRetryAt;

    internal unsafe void PlaceLeader(nint owner, nint realLeader, GameObjectStruct* obj, LeadInfo lead, Vector3 want, float dt) {
        if(!led.TryGetValue(owner, out var l) && !led.TryGetValue(realLeader, out l)) {
            if(owner != realLeader) return;   // (a copy with nothing leading it: being let go of)
            l = new LedOne {
                External = true, Side = 1, Apart = 0.7f, BaseApart = 0.7f,
                At = obj->Position, LastReal = obj->Position, Origin = obj->Position,
                StartRotation = obj->Rotation, Facing = obj->Rotation, UsePosition = false,
            };
            led[owner] = l;
            if((IsHumanizedPet(realLeader) || config.RealPairs) && heldPlayers.HoldReal(realLeader)) { l.UsePosition = true; companions.CloneSay($"being led by object {obj->ObjectIndex} - their real character walks with you"); }
            else if(IsPetKind(realLeader)) { }   // (a pet: never a copy)
            else { companions.CloneSay($"being led by object {obj->ObjectIndex} - a copy of them walks with you"); companions.StartClone(realLeader, true); }
        }
        l.External = true;
        l.Releasing = false;
        // (their copy gone - let go of in a lead swap, a zone, Mare redrawing them: made again)
        var hasCopy = heldPlayers.Holds(realLeader) || companions.HasCopy(realLeader);
        if(!hasCopy && DateTime.UtcNow > copyRetryAt) {
            copyRetryAt = DateTime.UtcNow.AddSeconds(1);
            companions.RetryCopy(realLeader);
            if((IsHumanizedPet(realLeader) || config.RealPairs) && heldPlayers.HoldReal(realLeader)) l.UsePosition = true;
            else if(IsPetKind(realLeader)) { }   // (a pet: never a copy)
            else {
                companions.CloneSay($"being led by object {obj->ObjectIndex} - their copy was missing, making it again");
                companions.StartClone(realLeader, true);
            }
        }
        var before = l.At;
        l.At = new Vector3(want.X, want.Y, want.Z);
        var step = Horizontal(l.At - before) / dt;
        l.Moved = Vector3.Lerp(l.Moved, step, 1 - MathF.Exp(-dt * 10));
        l.FaceToFace = lead.FaceToFace;
        l.MimicAnim = lead.FaceToFace ? (ushort)0 : lead.Anim;   // (their movement animation, as the game plays it for them)
        // the way they face (as their model's drawn, moving) - turned to smoothly, as it comes in steps
        var face = l.MimicAnim != 0 && !float.IsNaN(lead.DrawnFacing) ? lead.DrawnFacing : lead.Facing;
        if(!float.IsNaN(face)) {
            var turn = WrapPi(face - l.Facing);
            l.Facing = MathF.Abs(turn) > 2.5f ? face : WrapPi(l.Facing + turn * (1 - MathF.Exp(-dt * 12)));
        }
    }
}

internal sealed partial class WalkSync(Following following, Leading leading, Leading.People people, LedAnimation ledAnimation,
    Holds holds, HoldHandsKey holdHandsKey, Consents consents) {
    private HandSlots hands => holds.ActingNow.Hands;

    /// <summary>Where a pair says they really are (sent while they follow someone). Null: they don't, or not lately.</summary>
    internal static Vector3? SaysWhere(RemotePlayer? pair) =>
        pair is { Walk.SaysAt: { } says } remote && (DateTime.UtcNow - remote.Walk.SaysAtTime).TotalSeconds < 2 ? says : null;

    /// <summary>(Your hands' state, following someone:) where you really are - rounded to 10 cm, so it isn't a change
    /// every frame.</summary>
    internal string SelfSpotState() {
        if(!following.Active || Objects.LocalPlayer is not { } self) return string.Empty;
        static string R(float v) => (MathF.Round(v * 10) / 10).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        return $",\"me\":[{R(self.Position.X)},{R(self.Position.Y)},{R(self.Position.Z)}]";
    }

    internal void Claims(System.Text.StringBuilder text) => text.Append(",\"lc\":").Append(leading.ClaimCount);

    /// <summary>(The leader:) for each pair you lead by the hand, the spot you want them at - added to your hands' state.</summary>
    internal unsafe string LeadState() {
        if(Objects.LocalPlayer is not { } self) return string.Empty;
        var text = new System.Text.StringBuilder();
        var told = 0;
        var turning = ledAnimation.SelfTurning() != 0 ? 1 : 0;
        var movingNow = leading.OwnVelocity.LengthSquared() > 0.09f ? 1 : 0;
        void Tell(nint who, Vector3 spot, bool faceToFace, bool isLed, bool calling = false) {
            var to = people.Pairs.IdentOf(who);
            if(to.Length == 0) { LeadWhy(who, "a pair, but not known as a player here - not told"); return; }
            LeadWhy(who, "a synced pair - telling them where to walk");
            told++;
            if(text.Length > 0) text.Append(',');
            text.Append("{\"to\":\"").Append(to).Append("\",\"p\":[").Append(F(spot.X)).Append(',').Append(F(spot.Y)).Append(',').Append(F(spot.Z))
                .Append("],\"v\":[").Append(F(leading.OwnVelocity.X)).Append(',').Append(F(leading.OwnVelocity.Z)).Append("],\"w\":").Append(Walker.WalkToggleOn() ? 1 : 0).Append(",\"j\":").Append(leading.OwnJumping ? 1 : 0)
                .Append(",\"r\":").Append(F(self.Rotation)).Append(",\"f\":").Append(faceToFace ? 1 : 0)
                .Append(",\"t\":").Append(turning).Append(",\"mv\":").Append(movingNow).Append(",\"ld\":").Append(isLed ? 1 : 0).Append(",\"a\":").Append(ledAnimation.SelfMoveTimeline()).Append(",\"dr\":").Append(F(ledAnimation.SelfDrawnYaw(self.Rotation)))
                .Append(",\"m\":[").Append(F(self.Position.X)).Append(',').Append(F(self.Position.Y)).Append(',').Append(F(self.Position.Z)).Append(']')
                .Append(calling ? ",\"c\":1}" : "}");
        }
        using var lent = Spare.List(out List<(nint Who, Vector3 At, bool FaceToFace)> spots);
        leading.LeadSpots(spots);
        foreach(var (who, at, face) in spots) {
            if(!people.Roster.IsPair(who)) {
                // (a player who isn't your pair: they can't be told - but your pairs watching are, so on their screens
                // they walk with you too, as on yours)
                if(people.Pairs.IsPlayer(who)) Tell(who, at, face, true);
                else LeadWhy(who, "not a synced pair - not told where to walk");
                continue;
            }
            Tell(who, at, face, true);
        }
        // holding a pair's hand, not walked off yet: where they stand (so they turn with you on the spot)
        foreach(var h in hands) {
            if(h is not { Releasing: false } || ZoneDef.All[h.Zone].Kind != ZoneKind.Hand || h.Actor == self.Address || leading.IsLed(h.Actor) || !ObjectAlive(h.Actor) || !people.Roster.IsPair(h.Actor) || !consents.HandsAgreedWith(h.Actor)) continue;   // (a copy of them the game took away: hands are looked over after this)
            if(text.ToString().Contains(people.Pairs.IdentOf(h.Actor))) continue;   // (both hands: once)
            Tell(h.Actor, ((GameObjectStruct*)h.Actor)->Position, holds.HoldsBoth(self.Address, h.Actor), false);
        }
        // the hold hands key: the pair you're calling over - where to come to, beside you
        if(holdHandsKey.With != 0 && holdHandsKey.CallSpot(holdHandsKey.With) is { } callSpot && !text.ToString().Contains(people.Pairs.IdentOf(holdHandsKey.With)))
            Tell(holdHandsKey.With, callSpot, false, false, true);
        return text.Length == 0 ? string.Empty : ",\"l\":[" + text + "]";
    }

    private readonly System.Collections.Generic.Dictionary<nint, string> leadWhyWas = ByAddress.Map<string>();
    private void LeadWhy(nint who, string why) {
        if(leadWhyWas.TryGetValue(who, out var was) && was == why) return;
        leadWhyWas[who] = why;
        Log.Information($"[walk] leading object {ObjectPlace(who)}: {new OurText(why)}");   // (-1: gone since)
    }

    /// <summary>(The one led:) what a pair's state says about where they want you - and (watching) who else they lead.</summary>
    internal void ReceiveLead(RemotePlayer remote, System.Text.Json.JsonElement d) {
        remote.Walk.Watching = null;
        if(!d.TryGetProperty("l", out var list) || list.ValueKind != System.Text.Json.JsonValueKind.Array || Objects.LocalPlayer is not { } self) { remote.Walk.Lead = null; return; }
        var mine = CharacterIdent(self.Name.TextValue, self.HomeWorld.RowId);
        if(remote.Walk.Lead == null) Log.Information($"[walk] a pair sends walking data ({list.GetArrayLength()} led) - for you: {list.EnumerateArray().Any(e => e.ValueKind == System.Text.Json.JsonValueKind.Object && Str(e, "to") == mine)}");
        LeadInfo? forMe = null;
        foreach(var e in list.EnumerateArray()) {
            if(e.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
            var to = Str(e, "to");
            if(to.Length == 0 || !e.TryGetProperty("p", out var p) || p.ValueKind != System.Text.Json.JsonValueKind.Array || p.GetArrayLength() != 3) continue;
            if(Vec(p, 0, 3) is not { } leadSpot || leadSpot.Length() > 100000) continue;   // (finite, in the world - or not taken)
            var lead = new LeadInfo { Spot = leadSpot, Walking = Int(e, "w", 0) == 1,
                Jumping = Int(e, "j", 0) == 1, Facing = Num(e, "r", float.NaN), FaceToFace = Int(e, "f", 0) == 1,
                Turning = Int(e, "t", 0) == 1, Moving = Int(e, "mv", 1) == 1, Led = Int(e, "ld", 1) == 1, Anim = (ushort)Math.Clamp(Int(e, "a", 0), 0, ushort.MaxValue), At = DateTime.UtcNow,
                Calling = Int(e, "c", 0) == 1, To = to };
            if(!float.IsFinite(lead.Facing) || MathF.Abs(lead.Facing) > 7f) lead.Facing = float.NaN;   // (a facing: within a turn - or not taken)
            if(!ledAnimation.MovementTimeline(lead.Anim)) lead.Anim = 0;   // (how they walk - nothing else played on whoever's led)
            lead.DrawnFacing = Num(e, "dr", float.NaN);
            if(!float.IsFinite(lead.DrawnFacing) || MathF.Abs(lead.DrawnFacing) > 7f) lead.DrawnFacing = float.NaN;
            if(e.TryGetProperty("m", out var m) && m.ValueKind == System.Text.Json.JsonValueKind.Array && m.GetArrayLength() == 3) {
                if(Vec(m, 0, 3) is { } at && Vector3.Distance(at, lead.Spot) < 4) lead.Leader = at;
            }
            if(e.TryGetProperty("v", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Array && v.GetArrayLength() == 2)
                lead.Velocity = Finite(v[0]) is { } vx && Finite(v[1]) is { } vy ? Vector2.Clamp(new Vector2(vx, vy), new Vector2(-15), new Vector2(15)) : Vector2.Zero;
            if(!float.IsFinite(lead.Spot.X) || !float.IsFinite(lead.Spot.Y) || !float.IsFinite(lead.Spot.Z)) continue;
            if(to == mine) forMe ??= lead;
            else if(lead.Led) (remote.Walk.Watching ??= new()).Add(lead);
        }
        remote.Walk.Lead = forMe;
    }
}
