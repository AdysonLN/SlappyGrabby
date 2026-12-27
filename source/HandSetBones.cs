using System.Collections.Generic;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>The bones a set of hands takes up and leaves: put back as the game had them before it's posed, noted after.</summary>
internal sealed unsafe class HandSetBones(Crouching crouching, HandFrame handFrame, HandSpares spares) {
    /// <summary>What the game had, if it didn't pose the arms again since our last change (a frozen pose).</summary>
    internal void PutBack(HandSet set, FreeArms elbows) {
        var (actor, hands, body, afterKiss) = (set.Actor, set.Hands, set.Body, set.AfterKiss);
        var pose = set.Pose;
        var starts = set.Starts;
        // (put back and crouched just now, before the hands (Crouch.cs): the arm started from as it is - the crouch's record
        // read as a frozen pose put it back where it was standing, stretched from the crouched shoulder. What's noted under
        // the bones the crouch moved stays the game's, as the crouch had it)
        set.CrouchedNow = crouching.PosedNow(actor);
        set.CrouchBases = null;
        for(var side = 0; side < 2; side++) {
            if(hands[side] == null && side != set.MetArm) continue;
            var upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[side]));
            if(upper < 0) { hands.Drop(side); continue; }
            // (from the collarbone down - it's turned toward the reach too, so it eases back with the arm on letting go)
            foreach(var index in Subtree(body, pose, ArmTop(body, pose, side, upper))) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                // (after the kiss: the arm from where the kiss bent it - put back to what the kiss noted as the game's, it
                // came off the bent shoulder; the game's under it stays what the kiss noted)
                if(afterKiss) {
                    starts[index] = *bone;
                    (set.CrouchBases ??= new())[index] = body.Last.TryGetValue(index, out var kissWrote) && kissWrote.Valid && Same(*bone, kissWrote.Result) ? kissWrote.Base : *bone;
                    continue;
                }
                // (its elbow swung by hand while it was doing nothing: from there - FreeElbow.cs)
                if(elbows.SwungFree(actor, side, index)) {
                    starts[index] = *bone;
                    (set.CrouchBases ??= new())[index] = GameUnder(body, actor, index, *bone);
                    continue;
                }
                if(set.CrouchedNow != null) {
                    starts[index] = *bone;
                    (set.CrouchBases ??= new())[index] = set.CrouchedNow.Contains(index) && body.Last.TryGetValue(index, out var crouchWrote) && crouchWrote.Valid ? crouchWrote.Base : *bone;
                    continue;
                }
                var start = StartOf(body, index, *bone);
                *bone = start;
                starts[index] = start;
            }
        }
    }

    /// <summary>Both hands are on: what was posed is noted, for a frozen pose and for whoever poses the body after the hands.</summary>
    internal void Leave(HandSet set, List<nint> followed) {
        var (actor, hands, body, afterKiss, preview, starts, touched) = (set.Actor, set.Hands, set.Body, set.AfterKiss, set.Preview, set.Starts, set.Touched);
        var pose = set.Pose;
        if(!ReferenceEquals(set.BlendFrom, starts)) spares.Back(set.BlendFrom);
        if(preview) { spares.Back(starts); spares.Back(touched); return; }
        // remember what was written on top of what, so a frozen pose doesn't stack it
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            // (crouched before us: the game's pose under both - the crouch's record kept where we didn't change it)
            var under = set.CrouchBases != null && set.CrouchBases.TryGetValue(index, out var crouchBase) ? crouchBase : start;
            if(touched.Contains(index)) body.Last[index] = new Written { Valid = true, Base = under, Result = *bone };
            else if(!afterKiss && set.CrouchedNow?.Contains(index) != true && !Lowered(actor, index)) body.Last.Remove(index);
        }
        // (what the hands posed this frame: the leash's bends and the phone, later in the frame, carry on from it - they
        // used to put the whole upper body back as the game had it first, wiping a grab with the other hand)
        var posedNow = handFrame.Claim(actor);
        if(set.SlapTurns < 0) posedNow.UnionWith(touched);
        else {
            // (the body only turned under it: whatever else is posed on it goes on from there. The other arm: only if its hand's doing something)
            NoteLowered(actor, touched);
            for(var side = 0; side < 2; side++) {
                if(side != set.SlapTurns && hands[side] is not { Weight: > 0 }) continue;
                var slapUpper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[side]));
                if(slapUpper >= 0) foreach(var index in Subtree(body, pose, ArmTop(body, pose, side, slapUpper))) if(touched.Contains(index)) posedNow.Add(index);
            }
        }
        spares.Back(starts);
        spares.Back(touched);
        if(!followed.Contains(actor)) followed.Add(actor);
        foreach(var h in hands) if(h != null && !followed.Contains(h.Actor)) followed.Add(h.Actor);
    }

    /// <summary>Where an arm's posed from: the collarbone (it's turned toward a far reach), else the upper arm.</summary>
    internal static int ArmTop(Body body, PoseView pose, int side, int upper) {
        var collar = BoneIndex(body, pose, side == 0 ? "j_sako_l" : "j_sako_r");
        return collar >= 0 ? collar : upper;
    }
}
