using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Someone with a prop who's another body all at once - another race, another character in the same place: nothing kept of the
// one before. And where the head's drawn, measured every frame a prop may go to its mouth.
internal sealed partial class PropHands {
    /// <summary>What body someone has: their race, and a few of its measures - the skeleton's own place in memory says nothing,
    /// the next one's often made where the last one was.</summary>
    internal readonly record struct RpBodyIs(ushort Race, int Bones, Vector3 Head, Vector3 Hand) {
        // (a fraction of a millimetre at rest shouldn't make them put down what they hold)
        internal bool SameAs(RpBodyIs other) {
            const float mm = .001f;
            return Race == other.Race && Bones == other.Bones &&
                Vector3.DistanceSquared(Head, other.Head) < mm * mm && Vector3.DistanceSquared(Hand, other.Hand) < mm * mm;
        }
    }

    private readonly Dictionary<nint, RpBodyIs> rpBodies = ByAddress.Map<RpBodyIs>();

    /// <summary>(As they're looked at each frame) another body than last time: all that was measured on that one let go of.</summary>
    private unsafe bool RpNewBody(nint who, Body body, hkaPose* pose) {
        int head = BoneIndex(body, pose, "j_kao"), hand = BoneIndex(body, pose, "j_te_l");
        if(head < 0 || hand < 0) return false;
        var now = new RpBodyIs(DrawnRace(who, out _), pose->Skeleton->Bones.Length, RestTransform(pose, head).At, RestTransform(pose, hand).At);
        var known = rpBodies.TryGetValue(who, out var was);
        if(known && was.SameAs(now)) return false;
        ByAddress.MakeRoom(rpBodies, 128, who);
        rpBodies[who] = now;
        if(!known) return false;
        Log.Event("props", $"{who:X}: another body (race {was.Race:0000} to {now.Race:0000}, bones {was.Bones} to {now.Bones}, head {was.Head} to {now.Head}, hand {was.Hand} to {now.Hand}), measured again");
        RpForgetBody(who);
        return true;
    }

    private void RpForgetBody(nint who) {
        foreach(var item in props.All) {
            if(item.P.Owner != who) continue;
            if(item.P.Busy) props.Scene?.Break(item.P.Id);
            item.P.Held = null;
            // (there again as the new hand's up with it)
            if(!item.P.Placed) { (item.Shown, item.There) = (false, 0); item.Way.Finish(); }
            item.Resize = true;
        }
        RpForgetArms(who);
        propEffects.Forget(who);
        propFaces.Forget(who);
        rpHeadDrawn.Remove(who);
        rpHeadPosed.Remove(who);
        leaning.Forget(who);
        // (and what was found in its skeletons, by where those were: the next ones can be in the same place)
        foreach(var key in anyBoneCache.Keys) if(key.Actor == who) anyBoneCache.TryRemove(key, out _);
        foreach(var key in anyBoneMissing.Keys) if(key.Actor == who) anyBoneMissing.TryRemove(key, out _);
        // (what Customize+ did to the last one)
        var body = BodyFor(who);
        foreach(var had in new[] { body, HandBody(who) }) (had.Rig, had.Drawn) = (null, null);   // (all that's of its bones let go of)
        (body.Pre, body.Delta, body.LocalDelta, body.Post, body.Drawn) = (null, null, null, null, null);
        body.Legs.Forget();
        faces.ForgetShift(who);
    }

    /// <summary>How big a prop is for someone: by their arm, as it's drawn.</summary>
    internal float RpSizeFor(nint who, int side, bool bag = false) =>
        Root(who, out _, out _, out var scale) && rpArms.TryGetValue((who, side), out var arm) && arm.Length > .01f ? RpSizeBy(who, scale.Y * arm.Length, bag) : 1f;

    /// <summary>...for an arm so long. A Lalafell's things are everyone's: small people in a big people's world.</summary>
    /// (But a bag: theirs. One of ours'd be on the ground with every step.)
    internal static float RpSizeBy(nint who, float arm, bool bag = false) => DrawnLalafell(who) && !bag ? 1 : Math.Clamp(arm / .46f, bag ? .35f : .5f, 1.6f);

    /// <summary>(What the models are against how big it looks right in a hand and in the lips: true to life, a cigarette was a cigar on them)</summary>
    internal static float RpTypeSize(string type) => SlappyProps.PropScene.LikeOf(type) switch { "rp_cigarette" => .66f, "rp_joint" => .72f, "rp_pack" => .72f, _ => 1 };

    // ---- the head as it's drawn

    private readonly Dictionary<nint, (int Frame, bool Face, int Bone, Rig Rig, Matrix4x4 Posed)> rpHeadPosed = ByAddress.Map<(int Frame, bool Face, int Bone, Rig Rig, Matrix4x4 Posed)>();
    private readonly Dictionary<nint, (int Frame, Matrix4x4 Shift)> rpHeadDrawn = ByAddress.Map<(int Frame, Matrix4x4 Shift)>();   // (against the head itself)

    internal static unsafe Matrix4x4? BoneMatrix(hkaPose* pose, int index) {
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        return bone == null ? null : ToMatrix(ToVector(bone->Translation), TurnOf(*bone), ToVector(bone->Scale));
    }

    /// <summary>The head's bone the mouth hangs on: the face's own, where it has a skeleton of its own. Customize+ takes a changed neck or chest on to
    /// the body's head, but not over to the face: gone by the body's, a cigarette was up above the lips with it.</summary>
    /// <param name="head">The body's, and the one found.</param>
    private static unsafe hkaPose* RpHeadPose(nint who, hkaPose* pose, ref int head, out bool own) {
        var face = FacePose(who);
        own = face != null && FaceBone(face, "j_kao") is >= 0 and var its && its < face->ModelPose.Length;
        if(own) head = FaceBone(face, "j_kao");
        return own ? face : pose;
    }

    /// <summary>(As the props go by it) a head as it is then: whatever moves it after - a knock on it, Customize+ - is measured from here.</summary>
    private unsafe void RpHeadIs(nint who, hkaPose* pose, int head) {
        ByAddress.MakeRoom(rpHeadPosed, 128, who);
        pose = RpHeadPose(who, pose, ref head, out var own);
        if(BoneMatrix(pose, head) is { } posed) rpHeadPosed[who] = (renderFrame, own, head, Skeletons.Of(pose), posed);
    }

    /// <summary>(After everyone else, Customize+ and all) ...and as they're drawn.</summary>
    internal unsafe void RecordRpHeads() {
        foreach(var (who, had) in rpHeadPosed) {
            if(had.Frame != renderFrame || !Presence.Has(who)) continue;
            var pose = had.Face ? FacePose(who) : Pose(who, out _);
            if(pose == null || pose->ModelInSync == 0 || Skeletons.Of(pose) != had.Rig) continue;
            if(BoneMatrix(pose, had.Bone) is { } drawn && RpShiftOf(had.Posed, drawn) is { } shift) rpHeadDrawn[who] = (renderFrame, shift);
        }
    }

    /// <summary>What's done to a bone after us, in its own space: the same wherever it is and however it's turned.</summary>
    internal static Matrix4x4? RpShiftOf(Matrix4x4 posed, Matrix4x4 drawn) =>
        Matrix4x4.Invert(posed, out var undo) && drawn * undo is var shift && float.IsFinite(shift.M11) && float.IsFinite(shift.M41) ? shift : null;

    /// <summary>The change from the head as it's posed now to how it'll be drawn (model space). Null: not known.</summary>
    private unsafe Matrix4x4? RpHeadShiftNow(nint who, hkaPose* pose, int head) {
        if(!rpHeadDrawn.TryGetValue(who, out var known) || renderFrame - known.Frame > 5) return null;
        pose = RpHeadPose(who, pose, ref head, out _);
        return BoneMatrix(pose, head) is { } now && Matrix4x4.Invert(now, out var undo) && undo * known.Shift * now is var shift && float.IsFinite(shift.M11) && float.IsFinite(shift.M41) ? shift : null;
    }
}
