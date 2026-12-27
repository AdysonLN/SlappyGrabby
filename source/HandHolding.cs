using System;
using System.Collections.Generic;
using System.Numerics;
using static GrabbySlappy.HoldPoses;

namespace GrabbySlappy;

// Holding hands (an example pose: the smaller character's right hand in the taller one's left, the taller 1.3x her size).
// The two hands meet at a spot found from both characters: between their holding shoulders (55% of the way from the
// leader's), at a height between where each arm hangs to (the leader's 57% of an arm below its shoulder, the
// follower's 101%), a little in front of them. Each palm, its facing and its fingers' way are kept in that pair's frame
// (X: leader's shoulder to the follower's, Y: up, Z: back), sizes in arm lengths; the fingers exactly as posed.
internal sealed partial class HandInHand {
    private static readonly (string Joint, Quaternion K)[] HoldLead = new (string, Quaternion)[] { ("j_hito_a", new(0.1130f, -0.1130f, 0.4404f, 0.8834f)), ("j_hito_b", new(0.2167f, -0.2402f, 0.7833f, 0.5309f)), ("iv_hito_c", new(0.2167f, -0.2402f, 0.7833f, 0.5309f)), ("j_naka_a", new(0.0804f, -0.0804f, 0.3368f, 0.9347f)), ("j_naka_b", new(0.1591f, -0.2009f, 0.8394f, 0.4793f)), ("iv_naka_c", new(0.1591f, -0.2009f, 0.8394f, 0.4793f)), ("j_kusu_a", new(0.0428f, -0.0428f, 0.3951f, 0.9166f)), ("j_kusu_b", new(0.1154f, -0.1858f, 0.8451f, 0.4878f)), ("iv_kusu_c", new(0.1154f, -0.1858f, 0.8451f, 0.4878f)), ("j_ko_a", new(-0.0443f, 0.0443f, 0.3867f, 0.9201f)), ("j_ko_b", new(0.1010f, -0.0820f, 0.7931f, 0.5950f)), ("iv_ko_c", new(0.1010f, -0.0820f, 0.7931f, 0.5950f)), ("j_oya_a", new(-0.0215f, -0.0755f, -0.1320f, 0.9881f)), ("j_oya_b", new(0.1203f, -0.2021f, 0.1446f, 0.9611f)) };
    private static readonly (string Joint, Quaternion K)[] HoldFollow = new (string, Quaternion)[] { ("j_hito_a", new(0.0889f, 0.0889f, -0.4940f, 0.8603f)), ("j_hito_b", new(0.1023f, 0.1315f, -0.9666f, 0.1949f)), ("iv_hito_c", new(0.1023f, 0.1315f, -0.9666f, 0.1949f)), ("j_naka_a", new(0.0574f, 0.0574f, -0.5533f, 0.8290f)), ("j_naka_b", new(0.0189f, 0.0796f, -0.9741f, 0.2108f)), ("iv_naka_c", new(0.0189f, 0.0796f, -0.9741f, 0.2108f)), ("j_kusu_a", new(0.0026f, 0.0026f, -0.6309f, 0.7759f)), ("j_kusu_b", new(-0.0132f, 0.1063f, -0.9738f, 0.2006f)), ("iv_kusu_c", new(-0.0132f, 0.1063f, -0.9738f, 0.2006f)), ("j_ko_a", new(-0.0460f, -0.0460f, -0.6257f, 0.7773f)), ("j_ko_b", new(0.0147f, 0.2742f, -0.9540f, 0.1207f)), ("iv_ko_c", new(0.0147f, 0.2742f, -0.9540f, 0.1207f)), ("j_oya_a", new(0.0242f, -0.0109f, -0.0283f, 0.9992f)), ("j_oya_b", new(0.5825f, 0.0144f, 0.2192f, 0.7826f)) };

    /// <summary>The fingers for holding hands: the leader's are a right hand's, the follower's a left hand's
    /// (mirrored for the other hand).</summary>
    internal static (string Joint, Quaternion K)[] HoldShape(bool lead, int side) {
        var shape = lead ? HoldLead : HoldFollow;
        var shapeSide = lead ? 1 : 0;
        return side == shapeSide ? shape : Array.ConvertAll(shape, j => (j.Joint, new Quaternion(j.K.X, -j.K.Y, -j.K.Z, j.K.W)));
    }

    /// <summary>Two characters holding hands: where this one's palm goes, its facing and its fingers' way (world).
    /// Lead: the smaller one (its hand behind); the bigger one's hand is always the one in front.
    /// The same answer for both characters, either way round.</summary>
    internal static unsafe bool HandMeet(nint me, int mySide, nint other, int otherSide, out Vector3 palm, out Vector3 face, out Vector3 fingers, out bool lead) {
        palm = face = fingers = default;
        lead = false;
        if(!ShoulderNow(me, mySide, out var myShoulder, out var myArm, out var myForward) ||
           !ShoulderNow(other, otherSide, out var otherShoulder, out var otherArm, out var otherForward)) return false;
        // the smaller one leads (its hand at the back), by arm length (the same size: whichever, but the same for both)
        lead = MathF.Abs(myArm - otherArm) > 0.002f ? myArm < otherArm : me < other;
        var (shoulderA, armA, forwardA, leaderSide) = lead ? (myShoulder, myArm, myForward, mySide) : (otherShoulder, otherArm, otherForward, otherSide);
        var (shoulderB, armB) = lead ? (otherShoulder, otherArm) : (myShoulder, myArm);
        var x = shoulderB - shoulderA;
        x.Y = 0;
        var apart = x.Length();
        // the example's way round: the leader's right hand (the follower on its right); holding with its left, all
        // of it mirrored (the follower on its left) - "in front" comes from that, not from where they face
        var mirrored = leaderSide == 0;
        x = apart > 0.05f ? x / apart : SafeNormal(Vector3.Cross(forwardA, Vector3.UnitY) * (mirrored ? -1 : 1), Vector3.UnitX);
        var forward = SafeNormal(Vector3.Cross(Vector3.UnitY, x) * (mirrored ? -1 : 1), Vector3.UnitZ);
        var arm = (armA + armB) / 2;
        var meet = shoulderA + x * apart * 0.55f;
        meet.Y = ((shoulderA.Y - 0.573f * armA) + (shoulderB.Y - 1.014f * armB)) / 2;
        meet += forward * 0.184f * arm;
        // further apart: the arms reach out to each other (the meeting spot moves up and between them, as little as
        // it takes for both to reach it); only past both arms' full length together does it come apart
        float reachA = armA * 0.96f, reachB = armB * 0.96f;
        var between = shoulderB - shoulderA;
        if(between.Length() >= reachA + reachB) meet = shoulderA + between * (reachA / (reachA + reachB));
        else
            for(var i = 0; i < 12; i++) {
                var fromA = meet - shoulderA;
                if(fromA.Length() > reachA) meet = shoulderA + fromA * (reachA / fromA.Length());
                var fromB = meet - shoulderB;
                if(fromB.Length() > reachB) meet = shoulderB + fromB * (reachB / fromB.Length());
                if(Vector3.Distance(meet, shoulderA) <= reachA * 1.001f && Vector3.Distance(meet, shoulderB) <= reachB * 1.001f) break;
            }
        Vector3 Pair(float px, float py, float pz) => x * px + Vector3.UnitY * py - forward * pz;
        if(lead) {
            palm = meet + Pair(-0.0125f, -0.0067f, 0.044f) * arm;
            face = SafeNormal(Pair(0.602f, 0.035f, -0.798f), forward);
            fingers = SafeNormal(Pair(0.406f, -0.874f, 0.268f), -Vector3.UnitY);
        } else {
            palm = meet + Pair(0.0125f, 0.0067f, -0.044f) * arm;
            face = SafeNormal(Pair(-0.122f, 0.02f, 0.992f), -forward);
            fingers = SafeNormal(Pair(-0.649f, -0.758f, -0.065f), -Vector3.UnitY);
        }
        return true;
    }

    /// <summary>Holding both hands, face to face: each pair of hands meets between the shoulders on that side, at
    /// about the waist, palm to palm (each palm toward the other one, the fingers down and a little out). The same
    /// spot for both characters.</summary>
    internal static unsafe bool FaceMeet(nint me, int mySide, nint other, int otherSide, Stance? stance, out Vector3 palm, out Vector3 face, out Vector3 fingers, out bool lead) {
        palm = face = fingers = default;
        lead = false;
        if(!ShoulderNow(me, mySide, out var myShoulder, out var myArm, out var myForward, stance) ||
           !ShoulderNow(other, otherSide, out var otherShoulder, out var otherArm, out _)) return false;
        lead = MathF.Abs(myArm - otherArm) > 0.002f ? myArm < otherArm : me < other;
        var x = otherShoulder - myShoulder;
        x.Y = 0;
        var apart = x.Length();
        x = apart > 0.05f ? x / apart : SafeNormal(new Vector3(myForward.X, 0, myForward.Z), Vector3.UnitZ);
        // (shared by arm length: the longer arm reaches further)
        var meet = myShoulder + (otherShoulder - myShoulder) * (myArm / (myArm + otherArm));
        meet.Y = ((myShoulder.Y - 0.8f * myArm) + (otherShoulder.Y - 0.8f * otherArm)) / 2;
        float reachA = myArm * 0.96f, reachB = otherArm * 0.96f;
        for(var i = 0; i < 12; i++) {
            var fromA = meet - myShoulder;
            if(fromA.Length() > reachA) meet = myShoulder + fromA * (reachA / fromA.Length());
            var fromB = meet - otherShoulder;
            if(fromB.Length() > reachB) meet = otherShoulder + fromB * (reachB / fromB.Length());
        }
        // out: away from the middle between you, on this hand's side
        Root(me, out var myCentre, out _, out _);
        var outward = meet - myCentre;
        outward -= x * Vector3.Dot(outward, x);
        outward.Y = 0;
        outward = SafeNormal(outward, Vector3.Cross(Vector3.UnitY, x) * (mySide == 0 ? 1 : -1));
        var arm = (myArm + otherArm) / 2;
        // (each palm its own side of the meeting spot, by about a hand's thickness - nearer, they sat inside each other)
        palm = meet - x * 0.045f * arm;
        face = SafeNormal(x + Vector3.UnitY * 0.1f, x);
        fingers = SafeNormal(-Vector3.UnitY * 0.8f + outward * 0.5f, -Vector3.UnitY);
        return true;
    }
}

internal sealed partial class Leading {
    /// <summary>How far apart (centre to centre) two holding hands should stand at most: with a big height gap, closer -
    /// so the smaller one's arm goes up at an angle to the taller one's hanging hand, instead of straight out sideways.
    /// No limit (MaxValue) when they're about the same size.</summary>
    private float CloserApart(nint me, int mySide, nint other, int otherSide) {
        if(!ShoulderNow(me, mySide, out var myShoulder, out var myArm, out _) ||
           !ShoulderNow(other, otherSide, out var otherShoulder, out var otherArm, out _)) return float.MaxValue;
        if(!Root(me, out var myCentre, out _, out _) || !Root(other, out var otherCentre, out _, out _)) return float.MaxValue;
        var meSmall = myArm <= otherArm;
        var (shoulderA, armA, centreA) = meSmall ? (myShoulder, myArm, myCentre) : (otherShoulder, otherArm, otherCentre);
        var (shoulderB, armB, centreB) = meSmall ? (otherShoulder, otherArm, otherCentre) : (myShoulder, myArm, myCentre);
        // the taller one's hand at its lowest (arm hanging) against where the smaller one's would sit relaxed
        var lowest = shoulderB.Y - 0.96f * armB;
        if(lowest <= shoulderA.Y - 0.55f * armA) return float.MaxValue;
        // the smaller one's hand up there: reaching out only part of what its arm could, the rest of it going up
        var reach = 0.92f * armA;
        var rise = Math.Clamp(lowest - shoulderA.Y, -reach, reach);
        var outSmall = MathF.Sqrt(MathF.Max(reach * reach - rise * rise, 0)) * 0.6f;
        var outTall = 0.12f * armB;
        static float Width(Vector3 shoulder, Vector3 centre) => new Vector2(shoulder.X - centre.X, shoulder.Z - centre.Z).Length();
        return MathF.Max(Width(shoulderA, centreA) + outSmall + outTall + Width(shoulderB, centreB), 0.3f);
    }

    /// <summary>How far apart two holding hands stand comfortably: shoulder to shoulder, each arm hanging out a little
    /// (not stretched out straight to reach) - by their own sizes.</summary>
    internal float NaturalApart(nint me, int mySide, nint other, int otherSide) {
        if(!ShoulderNow(me, mySide, out var myShoulder, out var myArm, out _) ||
           !ShoulderNow(other, otherSide, out var otherShoulder, out var otherArm, out _)) return float.MaxValue;
        if(!Root(me, out var myCentre, out _, out _) || !Root(other, out var otherCentre, out _, out _)) return float.MaxValue;
        // (arms round each other - /slappy cpose: close, as it was solved - HoldPoses.cs)
        var close = holdPoses.Apart(me, other, myArm, otherArm, holds.FacingPair(me, other));   // (face to face too, its own ways)
        if(close > 0) return Math.Clamp(close, 0.12f, 0.95f);
        static float Width(Vector3 shoulder, Vector3 centre) => new Vector2(shoulder.X - centre.X, shoulder.Z - centre.Z).Length();
        // (each hand ~25 degrees out from hanging straight down)
        return Math.Clamp(Width(myShoulder, myCentre) + Width(otherShoulder, otherCentre) + 0.42f * (myArm + otherArm), 0.4f, 0.95f);
    }
}

internal sealed partial class Holds {
    // (a plain hold on a tail drags nobody, nor does a hand out of reach for now)
    internal static bool TailInHand(HandHold h, nint self) =>
        h is { Releasing: false, Away: false, TailDrag: true } && ZoneDef.All[h.Zone].Kind == ZoneKind.Tail && h.Actor != self;

    internal void AddWalkHolds(nint self, List<WalkHold> held) {
        var hands = ActingNow.Hands;
        foreach(var h in hands)
            if(h is { Releasing: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor != self)
                held.Add(new(h.Actor, WalkHold.Kind.Hand, h.Side));
        // (a hand put aside for a grab: still walking together)
        foreach(var p in parkedHands)
            if(p != null && p.Actor != self) held.Add(new(p.Actor, WalkHold.Kind.Hand, p.Side));
        foreach(var h in hands)
            if(h != null && TailInHand(h, self)) held.Add(new(h.Actor, WalkHold.Kind.Tail, h.Side));
    }

    // (a grab can be on the very person whose hand was put aside for it)
    internal static bool OnTheirHand(HandHold? hold, nint who) =>
        hold is { Releasing: false, Leash: false, Partner: false } && hold.Actor == who && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand;

    /// <summary>One holding both the other's hands (yours, or a pair's): they face each other.</summary>
    internal bool HoldsBoth(nint holder, nint held) {
        static bool Both(Slots set, nint held) => OnTheirHand(set[0], held) && OnTheirHand(set[1], held);
        if(SelfActor() is { } self && holder == self.Address && Both(ActingNow.Hands, held)) return true;
        foreach(var remote in pairs) if(remote.Owner == holder && Both(remote.Hands, held)) return true;
        return false;
    }

    internal bool FacingPair(nint a, nint b) => HoldsBoth(a, b) || HoldsBoth(b, a);

    /// <summary>The one whose hand you hold, or who holds yours (0: nobody).</summary>
    internal nint HandPartner() {
        if(SelfActor() is not { } self) return 0;
        foreach(var h in ActingNow.Hands)
            if(h is { Releasing: false, Leash: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor != self.Address) return h.Actor;
        foreach(var p in Parked) if(p != null && p.Actor != self.Address) return p.Actor;
        foreach(var remote in pairs) if(remote.Owner != 0 && HoldsMyHandOnly(remote, self.Address)) return remote.Owner;
        return 0;
    }

    // ---- the two hands: who each holds (yours on theirs, or theirs on yours)
    internal nint HoldSlotOf(int side) {
        if(ActingNow.Hands[side] is { Releasing: false, Leash: false } h && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && SelfActor() is { } me && h.Actor != me.Address) return h.Actor;
        if(Parked[side] is { } parked) return parked.Actor;   // (put aside for a grab)
        if(SelfActor() is not { } self) return 0;
        foreach(var remote in pairs) {
            if(remote.Owner == 0) continue;
            foreach(var t in remote.Hands)
                if(t is { Releasing: false, Leash: false } && t.Actor == self.Address && ZoneDef.All[t.Zone].Kind == ZoneKind.Hand && ZoneDef.HandSideOf(t.Zone) == side) return remote.Owner;
        }
        return 0;
    }

    /// <summary>Which of your hands this one's in (0 left, 1 right; -1: neither).</summary>
    internal int HoldSideOf(nint who) {
        var real = pairOfCopy(who) is var r and not 0 ? r : who;
        for(var s = 0; s < 2; s++) {
            var held = HoldSlotOf(s);
            if(held == 0) continue;
            if(held == who || (pairOfCopy(held) is var hr and not 0 ? hr : held) == real) return s;
        }
        return -1;
    }

    /// <summary>Your hand that holds theirs - its side (-1: none of yours does).</summary>
    internal int MyHandOn(nint partner) {
        for(var s = 0; s < 2; s++)
            if(OnTheirHand(ActingNow.Hands[s], partner)) return s;
        return -1;
    }

    internal bool FreeForHand(int side, nint partner) {
        if(ActingNow.Hands[side] is { Releasing: false }) return false;
        var other = HoldSlotOf(side);
        return other == 0 || other == partner;
    }

    // (their hand on yours leaves yours free to take the new one, a grab doesn't)
    internal bool ReleaseForSwap(int side, nint partner) {
        if(ActingNow.Hands[side] is not { Releasing: false } hold) return true;
        if(!OnTheirHand(hold, partner)) return false;
        hold.LetGo(HandRelease.HandsParted);
        return true;
    }

    /// <summary>Both hands held (face to face) or back to one. Only the one holding can change it.</summary>
    internal unsafe bool SetBothHands(nint partner, bool both) {
        var mine = MyHandOn(partner);
        if(mine < 0) { Say("[Slappy & Grabby] they're the one holding your hand - they can change that."); return false; }
        var other = 1 - mine;
        if(both) {
            if(OnTheirHand(ActingNow.Hands[other], partner)) return true;
            if(!FreeForHand(other, partner)) { Say("[Slappy & Grabby] your other hand's busy."); return false; }
            var them = ObjectAt(partner);
            if(them == null) return false;
            var theirAt = (Vector3)them->Position;
            var hold = HandHold.TakeHand(other, partner, theirAt);
            ActingNow.Hands.Take(other, hold);
            startGrip(hold);
            faceNow(partner);   // (face to face straight away - not only once you walk: LeadWalk.cs)
            Log.Trace("hands", "hold pose: both hands");
        } else {
            // (the hand in the other side's hand let go - the one toward them kept)
            if(ActingNow.Hands[other] is { } h && OnTheirHand(h, partner)) h.LetGo(HandRelease.HandsParted);
            Log.Trace("hands", "hold pose: back to one hand");
        }
        return true;
    }

    // ---------------------------------------------------------------- the held hand's arm

    private readonly Dictionary<nint, Slots> partners = ByAddress.Map<Slots>();
    internal View<nint, Slots> Partners => new(partners);
    internal void ClearPartners() => partners.Clear();
    internal void ForgetPartner(nint who) => partners.Remove(who);

    /// <summary>Your hand (not letting go) holding this one's hand: which of yours, and which of theirs.</summary>
    internal bool HeldByMe(nint actor, out int side, out int zone) {
        foreach(var h in ActingNow.Hands)
            if(h is { Releasing: false } && h.Actor == actor && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand) { side = h.Side; zone = h.Zone; return true; }
        side = zone = -1;
        return false;
    }

    /// <summary>A pair's hand is on this one, or it's a pair with a hand on somebody.</summary>
    internal bool ByPair(nint actor) {
        foreach(var remote in pairs)
            foreach(var hold in remote.Hands)
                if(hold != null && (hold.Actor == actor || remote.Owner == actor)) return true;
        return false;
    }

    /// <summary>Hands on one character moved onto another (the NPC and its copy): the spot found again on the new one.</summary>
    internal void Retarget(nint from, nint to) {
        foreach(var h in ActingNow.Hands)
            if(h != null && h.Actor == from) {
                h.Actor = to;
                h.Spot.ClickedVertex = -1;
                h.Spot.ClickedCloud = null;
                h.Spot.ClickedHit = default;
                h.Spot.SurfMesh = null;
                h.Spot.SurfCloud = null;
                h.Spot.SurfNear = null;
                h.Spot.Anchor = h.Spot.Near = null;
                h.Spot.AnchorCloud = null;
                h.Spot.AnchorSign = h.Spot.NearSign = null;
                h.Spot.Preset = null;
                h.Spot.PresetVertex = -2;
                (h.Spot.Way, h.Spot.RoundWayWas) = (default, default);
            }
        if(partners.Remove(from, out var set)) partners[to] = set;
    }

    /// <summary>A copy that's gone: no hand of yours is on it any more, nor its own in yours.</summary>
    internal void DropCopy(nint copy) {
        var hands = ActingNow.Hands;
        for(var i = 0; i < hands.Length; i++) if(hands[i]?.Actor == copy) hands.Drop(i);
        ForgetPartner(copy);
    }

    /// <summary>Each hand being held (by your hand or a pair's) gets its arm moved to meet the one holding it; it lets
    /// go (blending back) when that hand does.</summary>
    internal void UpdatePartners(Acting acting, Dictionary<string, RemotePlayer> remotes) {
        using var lent1 = Spare.Map(out Dictionary<(nint Actor, int Side), (nint Owner, HandHold By)> wanted);
        void Consider(nint owner, Slots set) {
            foreach(var h in set)
                if(h is { Releasing: false, Away: false, Partner: false, Leash: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand)
                    wanted[(h.Actor, ZoneDef.HandSideOf(h.Zone))] = (owner, h);
        }
        if(acting.Self is { } self) Consider(self.Address, acting.Hands);
        foreach(var remote in remotes.Values) if(remote.Owner != 0) Consider(remote.Owner, remote.Hands);
        // (the other actors' hands - GPose's, an actor's of yours: the hand they hold comes to meet theirs too)
        foreach(var (owner, set) in gposeHands) Consider(owner, set);
        foreach(var ((who, side), (owner, by)) in wanted) {
            // (its own hand busy with something else: it stays with that - out of the one holding it, at once: letting go
            // slowly, it'd still be put in their hand after its own. Out of reach and back down: not busy)
            var busy = acting.Self is { } me && who == me.Address ? acting.Hands[side] : null;
            if(busy == null && gposeHands.TryGetValue(who, out var own)) busy = own[side];
            busy ??= remoteFor(who)?.Hands[side];
            // (each holding the other's: the same two hands - one takes over where the other is, no dropping down and up
            // again: its own from here on once it's as far up, and back to this one as soon as its own lets go)
            var joined = busy != null && busy.Actor == owner && busy.Zone == ZoneDef.HandZone(by.Side);
            if(busy != null && !(busy.Away && busy.Weight <= 0) && !(joined && busy.Releasing)) {
                if(partners.TryGetValue(who, out var was) && was[side] is { } before) {
                    if(joined && !busy.Away && busy.Weight < before.Weight) busy.Weight = before.Weight;
                    else was.Drop(side);
                }
                continue;
            }
            if(!partners.TryGetValue(who, out var set)) partners[who] = set = new();
            var held = set[side];
            if(held == null || held.Releasing || held.Actor != owner || held.Zone != ZoneDef.HandZone(by.Side)) {
                set.Take(side, HandHold.MeetHand(side, owner, by,
                    held != null && held.Actor == owner ? held.Weight : joined ? busy!.Weight : 0));
            }
        }
        foreach(var (who, set) in partners)
            for(var side = 0; side < 2; side++)
                if(set[side] is { Releasing: false } held && !wanted.ContainsKey((who, side))) held.LetGo(HandRelease.HandsParted);
        using var lent2 = Spare.List(partners.Keys, out var now2);
        foreach(var who in now2)
            if(partners[who][0] == null && partners[who][1] == null) partners.Remove(who);
    }

    /// <summary>(The bone update, before the hands) a hand on someone gone from the game - out of range, teleported, an
    /// actor deleted - dropped at once: yours, a pair's (even letting go), GPose's, and the arm of one held - and a pair's
    /// leashes, on someone gone or their own, with them. The UI pass lets go of them only after this frame's hands, and
    /// reading a gone character's skeleton crashed the game. Copies of someone, the leash stand-ins and the test toy go by
    /// the same: there as long as the game has them (Presence), or a loose one's drawn.</summary>
    internal void DropGoneHolds() {
        var hands = ActingNow.Hands;
        if(hands[0] == null && hands[1] == null && gposeHands.Count == 0 && partners.Count == 0 && pairs.Count == 0) return;
        bool Gone(nint actor) => actor != 0 && !Presence.Has(actor);
        for(var s = 0; s < hands.Length; s++)
            if(hands[s] is { } mine && Gone(mine.Actor)) {
                partners.Remove(mine.Actor);
                stopLeading(mine.Actor);
                hands.Drop(s);
            }
        void Drop(Slots set) { for(var s = 0; s < set.Length; s++) if(set[s] is { } h && Gone(h.Actor)) set.Drop(s); }
        foreach(var remote in pairs) {
            if(Gone(remote.Owner)) { remote.ClearOwner(); continue; }
            Drop(remote.Hands);
            var lost = false;
            foreach(var line in remote.Leashes.LeashLines) lost |= Gone(line.Actor);
            if(lost) remote.Leashes.LeashLines = remote.Leashes.LeashLines.FindAll(static line => line.Actor == 0 || Presence.Has(line.Actor));
        }
        foreach(var set in gposeHands.Values) Drop(set);
        using var lent3 = Spare.List(partners.Keys, out var now3);
        foreach(var who in now3)
            if(Gone(who)) partners.Remove(who);
            else Drop(partners[who]);
    }
}
