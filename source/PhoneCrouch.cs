using System;
using System.Collections.Generic;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The phone with the body lowered. The arm, the stick and the camera all go from the head and shoulders - so whatever
// takes the body down has to have done it first. The crouch key, and legs a kiss or a DPS left kneeling: put there before
// the hands. A grab's own crouch: done with the hands, already before the phone. A kiss, a mouth's DPS, a bob: they come
// late in the frame, and move the head themselves - their phone's held after them, the head left where they have it.
// (Carried or carrying: after that too - PhoneCarry.cs.)
public sealed partial class Plugin {
    // (which bones a crouch, a kiss's legs or lean moved this frame: started from as they are now, not from what the game
    // had - an arm put back to that came off the lowered shoulder and stretched up to where it'd be standing)
    private readonly Dictionary<nint, (int Frame, HashSet<int> Bones)> loweredNow = ByAddress.Map<(int Frame, HashSet<int> Bones)>();

    private void NoteLowered(nint actor, HashSet<int> moved) {
        if(!loweredNow.TryGetValue(actor, out var had)) {
            if(loweredNow.Count > 64) loweredNow.Clear();
            had = (0, new HashSet<int>());
        }
        if(had.Frame != renderFrame) had.Bones.Clear();
        had.Bones.UnionWith(moved);
        loweredNow[actor] = (renderFrame, had.Bones);
    }

    private bool Lowered(nint actor, int index) => loweredNow.TryGetValue(actor, out var had) && had.Frame == renderFrame && had.Bones.Contains(index);

    /// <summary>A bone's start: as it is if the body's been lowered this frame, else put back as the game had it.</summary>
    private hkQsTransformf StartLowered(Body body, nint actor, int index, hkQsTransformf current) =>
        Lowered(actor, index) ? current : StartOf(body, index, current);

    /// <summary>What the game had under a bone that was started from <paramref name="start"/>.</summary>
    private hkQsTransformf GameUnder(Body body, nint actor, int index, hkQsTransformf start) =>
        Lowered(actor, index) && body.Last.TryGetValue(index, out var had) && had.Valid ? had.Base : start;

    /// <summary>What was written on a bone kept track of, or forgotten if it was left alone.</summary>
    private void RememberLowered(Body body, nint actor, int index, hkQsTransformf start, hkQsTransformf result, bool touched) {
        if(touched) body.Last[index] = new Written { Valid = true, Base = GameUnder(body, actor, index, start), Result = result };
        else if(!Lowered(actor, index)) body.Last.Remove(index);
    }

    // ---- who's lowered when

    private readonly HashSet<nint> phoneHolders = new();
    private readonly List<nint> phonesLate = new();                                 // (their phone's held after the kisses)
    private readonly Dictionary<nint, float> phoneLookShare = ByAddress.Map<float>(), phoneBackShare = ByAddress.Map<float>();   // (how much of the head, of the back is the phone's: less, something else moving them)

    /// <summary>A kiss, a mouth's DPS or a bob has their body: it moves them late in the frame.</summary>
    private bool PhoneBodyTaken(nint who) {
        if(kissWeight.ContainsKey(who) || titsRuns.ContainsKey(who)) return true;
        foreach(var k in kissNow) if(k.Kisser == who) return true;
        foreach(var o in oralNow) if(o.On == who) return true;
        foreach(var key in oralRuns.Keys) if(key.On == who) return true;
        foreach(var (_, on, which, _) in dpsNow) if(which == DpsTits && on == who) return true;
        return kissStances.ContainsKey(who) && kissLegTargets.TryGetValue(who, out var at) && at >= renderFrame - 1;
    }

    private bool PhoneLate(nint who) => InCarry(who) || PhoneBodyTaken(who);

    /// <summary>The hands take the legs to what they hold themselves, before the phone (KissLegs.cs: HandsLegs).</summary>
    private bool HandsHaveLegs(nint who, HandHold?[]? set) {
        if(set == null || HandsAfterKissFor(who, set)) return false;
        var holds = false;
        foreach(var h in set) {
            if(h == null || h.Releasing) continue;
            if(h.Stroking) return false;
            holds |= !h.Leash && !h.Slap && h.Actor != 0 && h.Actor != who && ZoneDef.All[h.Zone].Kind != ZoneKind.Hand;
        }
        return holds;
    }

    /// <summary>(The bone update, before the hands) everyone with a phone out: down already where they'll be this frame.</summary>
    private unsafe void LowerPhoneHolders(Action<nint> crouch) {
        phoneHolders.Clear();
        phoneHolders.UnionWith(phoneWeight.Keys);
        if(phoneUp && SelfActor() is { } me) phoneHolders.Add(me.Address);
        foreach(var remote in remotes.Values) if(remote.Owner != 0 && remote.PhoneUp) phoneHolders.Add(remote.Owner);
        foreach(var who in phoneHolders) {
            if(!ObjectAlive(who) || PhoneLate(who)) continue;
            crouch(who);
            if(crouchedEarly.Contains(who)) continue;
            var bowing = handsBowLast.ContainsKey(who);
            if(!bowing && !kissStances.ContainsKey(who)) continue;
            if(HandsHaveLegs(who, SelfActor() is { } self && self.Address == who ? hands : RemoteFor(who)?.Hands)) continue;
            if(!PutBackForLegs(who)) continue;
            if(bowing) {
                var pose = Pose(who, out _);
                HandsBowOut(who, HandBody(who), pose, Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length)));
            }
            KissStanceHoldOne(who);
            NoteCrouchPosed(who, true);
        }
    }

    /// <summary>Every bone as the game had it (a pose it didn't make again is last frame's, lowered already).</summary>
    private unsafe bool PutBackForLegs(nint who) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
        var body = HandBody(who);
        BoneIndex(body, pose, "j_kao");   // (first: a new skeleton forgets what was written on the old one)
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(count <= 0 || count > 4096) return false;
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) *bone = StartOf(body, i, *bone);
        }
        return true;
    }

    /// <summary>How much of the head and the back the phone turns now, eased: neither while a kiss or a DPS has them, the
    /// head alone while they're carried or carrying.</summary>
    private (float Head, float Back) PhoneLookShare(nint who) {
        var taken = PhoneBodyTaken(who);
        return (PhoneShare(phoneLookShare, who, taken ? 0f : 1f), PhoneShare(phoneBackShare, who, taken || InCarry(who) ? 0f : 1f));
    }

    private float PhoneShare(Dictionary<nint, float> shares, nint who, float to) {
        if(!shares.TryGetValue(who, out var share)) {
            if(shares.Count > 64) shares.Clear();
            share = to;
        }
        share = Math.Clamp(share + Math.Clamp(to - share, -lastDt / .35f, lastDt / .35f), 0f, 1f);
        shares[who] = share;
        return SmoothStep(share);
    }
}
