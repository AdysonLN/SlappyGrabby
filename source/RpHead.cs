using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The head tipped back to drink - a little for a sip, more for the last of a glass - and to blow smoke up and out; down to a
// flame. Before the
// arms: the glass goes to where the lips are then.
public sealed partial class Plugin {
    private const float RpNeckBack = 9, RpHeadBack = 14;   // (degrees, all the way back)
    private const float RpBackForLens = .25f;              // (as much of it with the face turned to a phone: that stays on the lens)
    private readonly Dictionary<nint, (int Frame, HashSet<int> Bones)> phoneMoved = ByAddress.Map<(int Frame, HashSet<int> Bones)>();                          // (what someone's phone posed this frame)
    private readonly Dictionary<nint, (int Frame, Vector3 At, float Weight, PhonePose Held)> lensAimed = ByAddress.Map<(int Frame, Vector3 At, float Weight, PhonePose Held)>();     // (what their eyes were put on)

    private bool PhoneMoved(nint who, int index) => phoneMoved.TryGetValue(who, out var had) && had.Frame == renderFrame && had.Bones.Contains(index);

    /// <summary>(After the phones) a bone's start: as a phone has just posed it - put back to the game's, the face was turned
    /// off the lens again and the arm came off a turned back.</summary>
    private hkQsTransformf StartAfterPhone(Body body, nint who, int index, hkQsTransformf current) =>
        PhoneMoved(who, index) ? current : StartAfterHands(body, who, index, current);

    private void RememberAfterPhone(Body body, nint who, int index, hkQsTransformf start, hkQsTransformf result, bool touched) {
        if(!PhoneMoved(who, index)) { RememberAfterHands(body, who, index, start, result, touched); return; }
        // (the game's under it as the phone had it)
        if(touched && body.Last.TryGetValue(index, out var had) && had.Valid) body.Last[index] = new Written { Valid = true, Base = had.Base, Result = result };
    }
    private readonly Dictionary<nint, float> rpHeads = new();

    private const float RpLookShare = .52f, RpLookMost = 34 * MathF.PI / 180;   // (of the way to what's looked at, for the neck and head; the eyes do the rest)
    private readonly Dictionary<nint, (float Much, Vector3 At, Vector3? World, float By, Vector3 On, Vector3 OnBy)> rpGazes = ByAddress.Map<(float Much, Vector3 At, Vector3? World, float By, Vector3 On, Vector3 OnBy)>();
    private readonly Dictionary<nint, (Vector3 At, long Until)> rpLookTo = ByAddress.Map<(Vector3 At, long Until)>();   // (a place their eyes are on for a moment: where something's set down, taken up, taken hold of)
    private void RpLookTo(nint who, Vector3 at, float seconds) => rpLookTo[who] = (at, Environment.TickCount64 + (long)(seconds * 1000));

    private unsafe void RpTiltHead(nint who) {
        var want = RpFaceOf(who) is { } cue && float.IsFinite(cue.Back) ? Math.Clamp(cue.Back, -.8f, 1.85f) : 0;
        // (a kiss, a mouth that's busy, someone being carried: the head's theirs)
        var busy = faceMoods.TryGetValue(who, out var mood) && (mood.In || mood.KissHide > .01f) || carryPosed.Contains(who);
        if(busy) want = 0;
        var looks = phoneTurnedAt.TryGetValue(who, out var turned) && turned == renderFrame;
        if(looks) want *= RpBackForLens;
        // (what they've their eyes on - the lens, if there's one)
        var look = rpGazes.GetValueOrDefault(who);
        var much = RpFaceOf(who) is { Looks: > 0 } at && float.IsFinite(at.Look.LengthSquared()) && !looks && !busy ? Math.Clamp(at.Looks, 0, 1) : 0;
        if(much > 0) (look.At, look.World) = (RpFaceOf(who)!.Value.Look, null);
        else if(rpLookTo.TryGetValue(who, out var there)) {
            if(Environment.TickCount64 > there.Until) rpLookTo.Remove(who);
            else if(!looks && !busy) { much = .8f; look.World = look.World is { } was ? Vector3.Lerp(was, there.At, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9)) : there.At; }
        }
        // (a head on a spring: off softly, there softly. Straight after it, it set off with a jerk, and off what it looked at with another)
        const float stiff = 7.5f;
        var tick = Math.Clamp(lastDt, 0, .1f);
        var gap = look.Much - much;
        var push = (look.By + gap * stiff) * tick;
        var left = MathF.Exp(-stiff * tick);
        (look.Much, look.By) = (Math.Clamp(much + (gap + push) * left, 0, 1), (look.By - push * stiff) * left);
        if(much == 0 && look.Much < .004f) { look.Much = 0; rpGazes.Remove(who); } else rpGazes[who] = look;
        var had = rpHeads.TryGetValue(who, out var now);
        if(!had && want == 0 && look.Much == 0) return;
        now += (want - now) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9));
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(who);
        int neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao"), chest = BoneIndex(body, pose, "j_sebo_c");
        if(neck < 0 || head < 0 || !Read(pose, chest, out _, out _)) return;
        var over = want == 0 && MathF.Abs(now) < .004f && look.Much == 0;
        if(over) rpHeads.Remove(who); else rpHeads[who] = now;
        Vector3? on = null;
        if(look.Much > 0 && look.World is { } world && Root(who, out var rootAt, out var rootTurn, out var size)) on = Vector3.Transform(world - rootAt, Quaternion.Inverse(rootTurn)) / size;
        else if(look.Much > 0 && Root(who, out _, out _, out var rootScale) && Read(pose, chest, out _, out var chestNow) &&
           Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var leftArm, out _) && Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var rightArm, out _))
            on = (leftArm + rightArm) / 2 + Vector3.Transform(look.At / MathF.Max(rootScale.Y, .05f), Quaternion.Normalize(chestNow * Quaternion.Inverse(RestTurn(pose, chest))));
        // (from one thing to another: over to it as a head goes, never there at once)
        if(on is { } goes && float.IsFinite(goes.LengthSquared())) {
            if(look.On == Vector3.Zero || look.Much < .02f) (look.On, look.OnBy) = (goes, Vector3.Zero);
            else {
                var lags = look.On - goes;
                var shove = (look.OnBy + lags * stiff) * tick;
                (look.On, look.OnBy) = (goes + (lags + shove) * left, (look.OnBy - shove * stiff) * left);
            }
            on = look.On;
        } else (look.On, look.OnBy) = (Vector3.Zero, Vector3.Zero);
        if(rpGazes.ContainsKey(who)) rpGazes[who] = look;
        var starts = RpLeanHead(who, body, pose, now, over, looks, on, look.Much);
        if(over || starts == null) return;
        MoveHungSkeletons(who, pose, starts);
        // (the eyes went back with it: on the lens again)
        if(on is { } seen && Read(pose, head, out _, out var skullThen)) TurnEyesTo(who, seen, look.Much * .9f, 30, skullThen, RestTurn(pose, head));
        if(looks && lensAimed.TryGetValue(who, out var eyes) && eyes.Frame == renderFrame && Read(pose, head, out _, out var skullNow)) LookEyesAt(who, eyes.At, eyes.Weight, eyes.Held, skullNow, RestTurn(pose, head));
    }

    /// <summary>The neck and head leant back by so much (over: put back as they were). Each bone's start.</summary>
    private unsafe Dictionary<int, hkQsTransformf>? RpLeanHead(nint who, Body body, hkaPose* pose, float now, bool over, bool looks, Vector3? on = null, float much = 0) {
        int neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao"), chest = BoneIndex(body, pose, "j_sebo_c");
        if(neck < 0 || head < 0 || !Read(pose, chest, out _, out var chestTurn)) return null;
        var starts = new Dictionary<int, hkQsTransformf>();
        foreach(var index in Subtree(body, pose, neck)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = StartAfterPhone(body, who, index, *bone);
            *bone = start;
            starts[index] = start;
        }
        if(over) {
            foreach(var index in starts.Keys) if(!HandsPosed(who, index) && !Lowered(who, index) && !PhoneMoved(who, index)) body.Last.Remove(index);
            return starts;
        }
        var left = Vector3.Transform(Vector3.UnitX, Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chest))));
        // (a face turned to a lens: back the way it faces, not over to a side)
        var skullRest = RestTurn(pose, head);
        if(looks && Read(pose, head, out _, out var skull)) left = Vector3.Transform(Vector3.UnitX, Quaternion.Normalize(skull * Quaternion.Inverse(skullRest)));
        var touched = new HashSet<int>();
        void Back(int index, float degrees) {
            if(Read(pose, index, out var at, out _)) RotateSubtree(body, pose, index, at, Quaternion.CreateFromAxisAngle(left, -degrees * now * MathF.PI / 180), touched);
        }
        Back(neck, RpNeckBack);
        Back(head, RpHeadBack);
        // (toward what they've their eyes on, by the way the face is now: the neck some of it, the head the rest)
        if(on is { } to && Read(pose, head, out var headAt, out var headTurn)) {
            var face = Vector3.Transform(Vector3.UnitZ, Quaternion.Normalize(headTurn * Quaternion.Inverse(skullRest)));
            var way = SafeNormal(to - headAt, face);
            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(face, way), -1, 1));
            var axis = Vector3.Cross(face, way);
            // (right behind them: no way round to it is the way - hardly at it, then)
            much *= 1 - SmoothStep(Math.Clamp((angle * 180 / MathF.PI - 105) / 55, 0, 1));
            if(angle > .01f && axis.LengthSquared() > 1e-6f) {
                axis = Vector3.Normalize(axis);
                var by = MathF.Min(angle * RpLookShare, RpLookMost) * SmoothStep(Math.Clamp(much, 0, 1));
                if(Read(pose, neck, out var neckAt, out _)) RotateSubtree(body, pose, neck, neckAt, Quaternion.CreateFromAxisAngle(axis, by * .42f), touched);
                if(Read(pose, head, out headAt, out _)) RotateSubtree(body, pose, head, headAt, Quaternion.CreateFromAxisAngle(axis, by * .58f), touched);
            }
        }
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) RememberAfterPhone(body, who, index, start, *bone, touched.Contains(index));
        }
        return starts;
    }
}
