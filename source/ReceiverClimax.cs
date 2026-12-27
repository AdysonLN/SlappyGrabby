using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The receiver's climax (a test for now - /slappy climax test): on top of whatever animation you're in, your body
// builds up tense, then comes in waves - spasms that jerk the hips forward and arch the back, the thighs squeezing in,
// a fine shake all through it - both holes clenching and letting go with each wave, moans and the face's reaction with
// them; the waves weaker and further apart, then it trembles out. Pairs see it: each one's is run on the others' screens
// from when it started (SoloClimax.cs runs everyone else's).
internal sealed partial class Climaxes {
    private double receiverClimaxAt = -100;
    private volatile bool receiverClimaxAsked;
    private readonly HashSet<int> receiverTouched = new();

    private double receiverShootAt;   // (/slappy climax test with a penis: when it shoots - as the waves begin)

    internal void ShootAtPeak() {
        if(penisModes.MeHasPenis) receiverShootAt = clock.Elapsed.TotalSeconds + ReceiverBuild;
    }

    /// <summary>(Every frame, UI) the shots started when they're due.</summary>
    internal void UpdateReceiverShoot() {
        if(receiverShootAt > 0 && clock.Elapsed.TotalSeconds >= receiverShootAt) { receiverShootAt = 0; Start(); }
    }

    internal bool ReceiverClimaxOn => clock.Elapsed.TotalSeconds - receiverClimaxAt < ReceiverBuild + ReceiverPeak + ReceiverAfter;

    internal bool StartReceiver() {
        if(SelfLalafell || SelfActor() is null) return false;
        receiverClimaxAsked = true;
        receiverStartCount++;
        jets.FluidsOnClimax(ReceiverBuild, fromHeartButton);   // (at its peak: squirting, milk - FluidTest.cs)
        return true;
    }

    // (your body's climaxes: counted and sent - pairs' plugins show your body coming, as they show a shaft's)
    private int receiverStartCount;
    private string ReceiverState() => receiverStartCount == 0 || SelfLalafell ? string.Empty : $",\"rc\":{receiverStartCount}";

    private void ReceiveReceiver(RemotePlayer remote, System.Text.Json.JsonElement d) {
        var count = d.TryGetProperty("rc", out var rc) && rc.ValueKind == System.Text.Json.JsonValueKind.Number && rc.TryGetInt32(out var n) ? n : 0;
        // (first heard: not one starting now)
        if(remote.Climax.ReceiverStarts >= 0 && count > remote.Climax.ReceiverStarts && remote.Owner != 0) StartOtherReceiver(remote.Owner);
        remote.Climax.ReceiverStarts = count;
    }

    /// <summary>Pose the body before the final hand and effect attachments.</summary>
    internal unsafe void ApplyReceiverClimax() {
        var now = clock.Elapsed.TotalSeconds;
        others.ClearCaptureTargets();
        climaxMoved.Clear();
        if(receiverClimaxAsked) { receiverClimaxAsked = false; receiverClimaxAt = now; }
        // (fingering yourself, the heart pressed: the build-up's own moving first - SoloClimax.cs; pairs' too)
        ApplySoloBodies(now);
        var t = now - receiverClimaxAt;
        if(t > ReceiverBuild + ReceiverPeak + ReceiverAfter || t < 0) return;
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) return;
        ReceiverBody(self.Address, holds.ActingNow.Hands, t, true);
    }

    /// <summary>The climax on one body, <paramref name="t"/> seconds into it - yours (<paramref name="mine"/>), or
    /// someone's shown here (a pair's, your copy's: SoloClimax.cs). Their hands' holds: left to those - but one fingering
    /// its own body goes with the hips, so the fingers stay where they are in it.</summary>
    private unsafe void ReceiverBody(nint me, Holds.Slots? handSet, double t, bool mine) {
        var pose = Pose(me, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(me);
        climaxMoved.Add(me);
        // how it goes: tension building, the waves, then the trembling out
        var build = (float)Math.Clamp(t / ReceiverBuild, 0, 1);
        var sincePeak = t - ReceiverBuild;
        var wave = sincePeak >= 0 ? ReceiverWave(sincePeak) : 0f;
        var after = t > ReceiverBuild + ReceiverPeak ? 1f - (float)Math.Clamp((t - ReceiverBuild - ReceiverPeak) / ReceiverAfter, 0, 1) : 1f;
        var tension = build * (t < ReceiverBuild + ReceiverPeak ? 1f : after);
        // (the fine shake: fast, uneven - most at the peak, fading after)
        var shakeAmount = (0.25f * build + 0.75f * MathF.Min(1f, wave * 1.5f + (sincePeak > 0 ? 0.35f : 0f))) * (sincePeak > ReceiverPeak ? after : 1f);
        var ts = (float)t;
        // (only the faintest tremble left - any more and the limbs looked jittery, not shaking with it)
        float Shake(float seed) => (MathF.Sin(ts * 19f + seed) * 0.6f + MathF.Sin(ts * 29f + seed * 2.3f) * 0.4f) * shakeAmount * 0.15f;
        // (breathing: deep and slow through it - quicker at the peak - the back rising and falling)
        var breath = MathF.Sin(ts * (sincePeak > 0 && sincePeak < ReceiverPeak ? 4.4f : 2.6f)) * (0.4f + 0.6f * tension);
        const float deg = MathF.PI / 180f;
        void Turn(string bone, Vector3 axis, float angle) {
            if(MathF.Abs(angle) < 1e-4f) return;
            var index = BoneIndex(body, pose, bone);
            if(index < 0 || !Read(pose, index, out var at, out _)) return;
            receiverTouched.Clear();
            RotateSubtree(body, pose, index, at, Quaternion.CreateFromAxisAngle(axis, angle), receiverTouched);
        }
        // (a turn about the bone's own axis - the fingers, whichever way the hand's turned)
        void TurnLocal(string bone, Vector3 axis, float angle) {
            if(MathF.Abs(angle) < 1e-4f) return;
            var index = BoneIndex(body, pose, bone);
            if(index < 0 || !Read(pose, index, out var at, out var turn)) return;
            receiverTouched.Clear();
            RotateSubtree(body, pose, index, at, Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Transform(axis, turn)), angle), receiverTouched);
        }
        // (where the hands and feet are - as the animation has them - and the head: kept, the body moved under them)
        using var lent1 = Spare.List(out List<(int Side, Vector3 At, Quaternion Turn)> hold);
        using var lentFollow = Spare.List(out List<(int Side, Vector3 Local, Quaternion Rel)> follow);
        HipsFollowers(me, body, pose, handSet, follow);
        foreach(var (_, _, end, side) in ReceiverLimbs) {
            if(side >= 0 && handSet?[side] is { } held && !OnAnother(held, me)) continue;   // (a hand on their own body goes with it, one stroking is brought back by StrokeFollow)
            if(!Read(pose, BoneIndex(body, pose, end), out var endAt, out var endTurn)) continue;
            if(side >= 0) hold.Add((side, endAt, endTurn));
            if(mine) others.CaptureThis(end, endAt);
        }
        var stood = new Footing(body, pose, scene.Stances.Of(me));
        var kao = BoneIndex(body, pose, "j_kao");
        Vector3 headWas = default;
        Quaternion headTurnWas = Quaternion.Identity;
        var headKnown = kao >= 0 && Read(pose, kao, out headWas, out headTurnWas);
        // (carried, or carrying somebody: the two hold on to each other's bodies, so neither recoils. A mouth on a spot: it stays there,
        // so the back does, and the hips beside it are still free)
        var free = scene.InCarryPose(me) ? 1f - scene.Carries.Share(me) : 1f;
        var back = free * (1f - body.MouthTaken);
        // the body: recoiling back a little with each wave - the hips drawn back and up, the back arching, breathing
        var hips = BoneIndex(body, pose, "j_kosi");
        if(hips >= 0) {
            var recoil = new Vector3(0f, 0.006f * wave, -0.018f * wave - 0.005f * tension) * free;
            foreach(var index in Subtree(body, pose, hips)) {
                var bone = BoneAt(pose, index, FFXIVClientStructs.Havok.Animation.Rig.hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                bone->Translation.X += recoil.X; bone->Translation.Y += recoil.Y; bone->Translation.Z += recoil.Z;
            }
        }
        Turn("j_kosi", Vector3.UnitX, (2.5f * wave + 1f * tension + Shake(1f)) * free * deg);
        Turn("j_sebo_b", Vector3.UnitX, (-2.5f * tension - 5f * wave + 1.2f * breath + Shake(2f)) * back * deg);
        Turn("j_sebo_c", Vector3.UnitX, (-1.5f * wave + 0.8f * breath) * back * deg);
        // the toes curling (down, under) and the fingers a little, tighter with each wave
        var curl = 0.35f * tension + 0.65f * MathF.Min(1f, wave * 1.4f);
        Turn("j_asi_e_l", Vector3.UnitX, 28f * curl * deg);
        Turn("j_asi_e_r", Vector3.UnitX, 28f * curl * deg);
        // (not a hand that's holding something: its fingers are the hold's)
        foreach(var finger in ReceiverFingers) if(handSet?[finger.EndsWith("_r") ? 1 : 0] == null) TurnLocal(finger, Vector3.UnitZ, 14f * curl * deg);
        // the feet and hands back where they were - the legs and arms bending to reach them. (What the legs can't reach, the hips give
        // way for: them alone, the back hangs beside them)
        receiverTouched.Clear();
        stood.PutBack(body, pose, hips, receiverTouched);
        foreach(var (side, at, turn) in hold) WristTo(body, pose, side, at, turn, receiverTouched);
        HipsFollow(body, pose, follow);
        // the face's own skeleton moved as the body's head was (it doesn't follow it by itself - the ears did, the face stayed)
        if(headKnown && Read(pose, kao, out var headNow, out var headTurnNow))
            MoveOtherHeads(me, headWas, headNow, Quaternion.Normalize(headTurnNow * Quaternion.Inverse(headTurnWas)));
        // the holes: clenching on each wave, letting go between - open a little as it eases off
        var clench = sincePeak >= 0 && sincePeak < ReceiverPeak ? wave : 0f;
        var loose = 0.35f * MathF.Max(0f, 1f - clench * 2f) * tension;
        if(loose > 0.01f) { openHoles.Note(me, 0, 0.02f * loose, 1f, 1.2f); openHoles.Note(me, 1, 0.02f * loose, 1f, 1.2f); }
    }

    /// <summary>A hand resting on somebody else: it stays on them, whatever the body it hangs from does.</summary>
    private static bool OnAnother(HandHold held, nint me) => held is { Stroking: false, Releasing: false, Leash: false, Away: false } && held.Actor != me;

    /// <summary>The hands fingering their own body (pussy, butthole): where each is against the hips now - before the
    /// body's moved.</summary>
    private unsafe void HipsFollowers(nint actor, Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Holds.Slots? handSet, List<(int Side, Vector3 Local, Quaternion Rel)> follow) {
        if(handSet == null || !Read(pose, BoneIndex(body, pose, "j_kosi"), out var hipsAt, out var hipsTurn)) return;
        var back = Quaternion.Inverse(hipsTurn);
        foreach(var (_, _, end, side) in ReceiverLimbs) {
            if(side < 0 || side >= handSet.Length || handSet[side] is not { Finger: true, Releasing: false } h || h.Actor != actor) continue;
            if(Read(pose, BoneIndex(body, pose, end), out var at, out var turn)) follow.Add((side, Vector3.Transform(at - hipsAt, back), Quaternion.Normalize(back * turn)));
        }
    }

    /// <summary>...and after: each brought back to the same spot against the hips, the arm bending to it.</summary>
    private unsafe void HipsFollow(Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, List<(int Side, Vector3 Local, Quaternion Rel)> follow) {
        if(follow.Count == 0 || !Read(pose, BoneIndex(body, pose, "j_kosi"), out var hipsAt, out var hipsTurn)) return;
        receiverTouched.Clear();
        foreach(var (side, local, rel) in follow)
            WristTo(body, pose, side, hipsAt + Vector3.Transform(local, hipsTurn), Quaternion.Normalize(hipsTurn * rel), receiverTouched);
    }

    // (arms: upper, lower, hand - and which hand it is; legs: thigh, knee, foot)
    internal static (string Upper, string Lower, string End, int Side) Limb(int side) => ReceiverLimbs[side];
    private static readonly (string Upper, string Lower, string End, int Side)[] ReceiverLimbs = {
        ("j_ude_a_l", "j_ude_b_l", "j_te_l", 0), ("j_ude_a_r", "j_ude_b_r", "j_te_r", 1),
        ("j_asi_a_l", "j_asi_b_l", "j_asi_d_l", -1), ("j_asi_a_r", "j_asi_b_r", "j_asi_d_r", -1),
    };
    private static readonly string[] ReceiverFingers = {
        "j_hito_a_l", "j_naka_a_l", "j_kusu_a_l", "j_ko_a_l", "j_hito_b_l", "j_naka_b_l", "j_kusu_b_l", "j_ko_b_l",
        "j_hito_a_r", "j_naka_a_r", "j_kusu_a_r", "j_ko_a_r", "j_hito_b_r", "j_naka_b_r", "j_kusu_b_r", "j_ko_b_r",
    };

    /// <summary>The head in the character's other skeletons (the face's) moved as the body's head was: from where it was to
    /// where it is, turned by this.</summary>
    private unsafe void MoveOtherHeads(nint actor, Vector3 from, Vector3 to, Quaternion turn) {
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return;
        for(var p = 1; p < skeleton->PartialSkeletonCount; p++) {
            var partial = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(partial == null || partial->Skeleton == null || partial->ModelInSync == 0) continue;
            var bones = partial->Skeleton->Bones;
            var parents = partial->Skeleton->ParentIndices;
            var head = FaceBone(partial, "j_kao");
            // (every skeleton with the head in it - the face's and the hair's both: the capture showed the hair left behind
            // too, 5 cm off at a wave, once the face was moved)
            if(head < 0) continue;
            using var lent = Spare.Array(bones.Length, out bool[] inside);
            inside[head] = true;
            for(var i = head; i < bones.Length; i++) {
                int parent = parents[i];
                if(i != head && !(parent >= 0 && inside[parent])) continue;
                inside[i] = true;
                var bone = BoneAt(partial, i, FFXIVClientStructs.Havok.Animation.Rig.hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                *bone = Moved(*bone, from, to, turn, 1f);
            }
        }
    }
}

/// <summary>What somebody stands on, taken before their body's moved late in the frame: their feet, and down on their knees those too. Put
/// back on it after.</summary>
internal readonly unsafe struct Footing {
    private readonly Stood stood;
    private readonly float knelt;

    internal Footing(Body body, hkaPose* pose, KissStance? legs) {
        using var lent = Room(pose, out var model);
        stood = Stood.Of(StanceReach.Read(body, pose, ref model).Frame(MotionTransform.Identity, 1));
        if(legs != null) knelt = legs.KneelShown * SmoothStep(Math.Clamp(legs.W, 0f, 1f));
    }

    /// <param name="hips">What gives way where the legs can't reach.</param>
    internal void PutBack(Body body, hkaPose* pose, int hips, HashSet<int> touched) {
        if(hips < 0) return;
        using var lent = Room(pose, out var model);
        var reach = StanceReach.Read(body, pose, ref model);
        var frame = reach.Frame(MotionTransform.Identity, 1);
        if(!frame.Valid) return;
        Span<ReachMove> moves = stackalloc ReachMove[BodyReach.LegMoves];
        var result = BodyReach.KeepStance(frame, model[BoneIndex(body, pose, "n_hara")].Position, stood, knelt, moves);
        if(!result.Found) return;
        moves[0] = moves[0] with { Bone = hips };
        reach.Put(moves[..result.MoveCount], touched);
    }

    private static Spare.LentArray<MotionTransform> Room(hkaPose* pose, out MotionTransform[] model) => Spare.Array(pose->Skeleton == null ? 0 : pose->Skeleton->Bones.Length, out model);
}
