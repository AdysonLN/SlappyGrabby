using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The receiver's climax (a test for now - /slappy climax test): on top of whatever animation you're in, your body
// builds up tense, then comes in waves - spasms that jerk the hips forward and arch the back, the thighs squeezing in,
// a fine shake all through it - both holes clenching and letting go with each wave, moans and the face's reaction with
// them; the waves weaker and further apart, then it trembles out. Pairs see it: each one's is run on the others' screens
// from when it started (SoloClimax.cs runs everyone else's).
public sealed partial class Plugin {
    private double receiverClimaxAt = -100;
    private volatile bool receiverClimaxAsked;
    private const double ReceiverBuild = 0.9, ReceiverPeak = 4.2, ReceiverAfter = 3.0;
    // (each wave's moment after the build - closer together at first, further apart as it goes)
    private static readonly double[] ReceiverWaves = { 0.0, 0.45, 0.85, 1.3, 1.8, 2.35, 2.95, 3.6 };
    private static readonly float[] ReceiverWaveStrength = { 1f, 0.95f, 0.85f, 0.75f, 0.62f, 0.5f, 0.38f, 0.26f };
    private readonly HashSet<int> receiverTouched = new();

    internal double receiverShootAt;   // (/slappy climax test with a penis: when it shoots - as the waves begin)

    /// <summary>(Every frame, UI) the shots started when they're due.</summary>
    private void UpdateReceiverShoot() {
        if(receiverShootAt > 0 && clock.Elapsed.TotalSeconds >= receiverShootAt) { receiverShootAt = 0; ClimaxStart(); }
    }

    internal bool ReceiverClimaxOn => clock.Elapsed.TotalSeconds - receiverClimaxAt < ReceiverBuild + ReceiverPeak + ReceiverAfter;

    internal bool ReceiverClimaxStart() {
        if(SelfLalafell || SelfActor() is null) return false;
        receiverClimaxAsked = true;
        receiverStartCount++;
        FluidsOnClimax(ReceiverBuild);   // (at its peak: squirting, milk - FluidTest.cs)
        return true;
    }

    // (your body's climaxes: counted and sent - pairs' plugins show your body coming, as they show a shaft's)
    private int receiverStartCount;
    private string ReceiverState() => receiverStartCount == 0 || SelfLalafell ? string.Empty : $",\"rc\":{receiverStartCount}";

    private void ReceiveReceiver(RemotePlayer remote, System.Text.Json.JsonElement d) {
        var count = d.TryGetProperty("rc", out var rc) && rc.ValueKind == System.Text.Json.JsonValueKind.Number && rc.TryGetInt32(out var n) ? n : 0;
        // (first heard: not one starting now)
        if(remote.ReceiverStarts >= 0 && count > remote.ReceiverStarts && remote.Owner != 0) OtherReceiverStart(remote.Owner);
        remote.ReceiverStarts = count;
    }

    /// <summary>How strong the wave is now (0..1) - quick to hit, slower to let go - and how far through the waves.</summary>
    private float ReceiverWave(double since) {
        var most = 0f;
        for(var i = 0; i < ReceiverWaves.Length; i++) {
            var x = since - ReceiverWaves[i];
            if(x < 0 || x > 1.4) continue;
            // (a wave: rising over a sixth of a second, letting go slowly - a clench, not a twitch)
            var shape = x < 0.22 ? 0.5f - 0.5f * MathF.Cos(MathF.PI * (float)(x / 0.22)) : MathF.Exp(-(float)(x - 0.22) * 3.2f);
            most = MathF.Max(most, shape * ReceiverWaveStrength[i]);
        }
        return most;
    }

    /// <summary>Pose the body before the final hand and effect attachments.</summary>
    private unsafe void ApplyReceiverClimax() {
        var now = clock.Elapsed.TotalSeconds;
        captureTargets.Clear();
        climaxMoved.Clear();
        if(receiverClimaxAsked) { receiverClimaxAsked = false; receiverClimaxAt = now; }
        // (fingering yourself, the heart pressed: the build-up's own moving first - SoloClimax.cs; pairs' too)
        ApplySoloBodies(now);
        var t = now - receiverClimaxAt;
        if(t > ReceiverBuild + ReceiverPeak + ReceiverAfter || t < 0) return;
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) return;
        ReceiverBody(self.Address, hands, t, true);
    }

    /// <summary>The climax on one body, <paramref name="t"/> seconds into it - yours (<paramref name="mine"/>), or
    /// someone's shown here (a pair's, your copy's: SoloClimax.cs). Their hands' holds: left to those - but one fingering
    /// its own body goes with the hips, so the fingers stay where they are in it.</summary>
    private unsafe void ReceiverBody(nint me, HandHold?[]? handSet, double t, bool mine) {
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
        var hold = new List<(string Upper, string Lower, string End, Vector3 At, Quaternion Turn)>();
        var follow = HipsFollowers(me, body, pose, handSet);
        foreach(var (upper, lower, end, side) in ReceiverLimbs) {
            if(side >= 0 && handSet != null && handSet[side] != null) continue;   // (a hand that's holding something: left to that)
            var e = BoneIndex(body, pose, end);
            if(e >= 0 && Read(pose, e, out var endAt, out var endTurn)) { hold.Add((upper, lower, end, endAt, endTurn)); if(mine) captureTargets.Add((end, endAt)); }
        }
        var kao = BoneIndex(body, pose, "j_kao");
        Vector3 headWas = default;
        Quaternion headTurnWas = Quaternion.Identity;
        var headKnown = kao >= 0 && Read(pose, kao, out headWas, out headTurnWas);
        // the body: recoiling back a little with each wave - the hips drawn back and up, the back arching, breathing
        var hips = BoneIndex(body, pose, "j_kosi");
        if(hips >= 0) {
            var recoil = new Vector3(0f, 0.006f * wave, -0.018f * wave - 0.005f * tension);
            foreach(var index in Subtree(body, pose, hips)) {
                var bone = BoneAt(pose, index, FFXIVClientStructs.Havok.Animation.Rig.hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                bone->Translation.X += recoil.X; bone->Translation.Y += recoil.Y; bone->Translation.Z += recoil.Z;
            }
        }
        Turn("j_kosi", Vector3.UnitX, (2.5f * wave + 1f * tension + Shake(1f)) * deg);
        Turn("j_sebo_b", Vector3.UnitX, (-2.5f * tension - 5f * wave + 1.2f * breath + Shake(2f)) * deg);
        Turn("j_sebo_c", Vector3.UnitX, (-1.5f * wave + 0.8f * breath) * deg);
        // the toes curling (down, under) and the fingers a little, tighter with each wave
        var curl = 0.35f * tension + 0.65f * MathF.Min(1f, wave * 1.4f);
        Turn("j_asi_e_l", Vector3.UnitX, 28f * curl * deg);
        Turn("j_asi_e_r", Vector3.UnitX, 28f * curl * deg);
        // (not a hand that's holding something: its fingers are the hold's)
        foreach(var finger in ReceiverFingers) if(handSet?[finger.EndsWith("_r") ? 1 : 0] == null) TurnLocal(finger, Vector3.UnitZ, 14f * curl * deg);
        // the hands and feet back where they were - the arms and legs bending to reach them
        foreach(var (upper, lower, end, at, turn) in hold) ReachLimb(body, pose, upper, lower, end, at, turn);
        HipsFollow(body, pose, follow);
        // the face's own skeleton moved as the body's head was (it doesn't follow it by itself - the ears did, the face stayed)
        if(headKnown && Read(pose, kao, out var headNow, out var headTurnNow))
            MoveOtherHeads(me, headWas, headNow, Quaternion.Normalize(headTurnNow * Quaternion.Inverse(headTurnWas)));
        // the holes: clenching on each wave, letting go between - open a little as it eases off
        var clench = sincePeak >= 0 && sincePeak < ReceiverPeak ? wave : 0f;
        var loose = 0.35f * MathF.Max(0f, 1f - clench * 2f) * tension;
        if(loose > 0.01f) { HoleNote(me, 0, 0.02f * loose, 1f, 1.2f); HoleNote(me, 1, 0.02f * loose, 1f, 1.2f); }
    }

    /// <summary>The hands fingering their own body (pussy, butthole): where each is against the hips now - before the
    /// body's moved.</summary>
    private unsafe List<(string Upper, string Lower, string End, Vector3 Local, Quaternion Rel)> HipsFollowers(nint actor, Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, HandHold?[]? handSet) {
        var follow = new List<(string, string, string, Vector3, Quaternion)>();
        if(handSet == null || !Read(pose, BoneIndex(body, pose, "j_kosi"), out var hipsAt, out var hipsTurn)) return follow;
        var back = Quaternion.Inverse(hipsTurn);
        foreach(var (upper, lower, end, side) in ReceiverLimbs) {
            if(side < 0 || side >= handSet.Length || handSet[side] is not { Finger: true, Releasing: false } h || h.Actor != actor) continue;
            if(Read(pose, BoneIndex(body, pose, end), out var at, out var turn)) follow.Add((upper, lower, end, Vector3.Transform(at - hipsAt, back), Quaternion.Normalize(back * turn)));
        }
        return follow;
    }

    /// <summary>...and after: each brought back to the same spot against the hips, the arm bending to it.</summary>
    private unsafe void HipsFollow(Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, List<(string Upper, string Lower, string End, Vector3 Local, Quaternion Rel)> follow) {
        if(follow.Count == 0 || !Read(pose, BoneIndex(body, pose, "j_kosi"), out var hipsAt, out var hipsTurn)) return;
        foreach(var (upper, lower, end, local, rel) in follow)
            ReachLimb(body, pose, upper, lower, end, hipsAt + Vector3.Transform(local, hipsTurn), Quaternion.Normalize(hipsTurn * rel));
    }

    // (arms: upper, lower, hand - and which hand it is; legs: thigh, knee, foot)
    private static readonly (string Upper, string Lower, string End, int Side)[] ReceiverLimbs = {
        ("j_ude_a_l", "j_ude_b_l", "j_te_l", 0), ("j_ude_a_r", "j_ude_b_r", "j_te_r", 1),
        ("j_asi_a_l", "j_asi_b_l", "j_asi_d_l", -1), ("j_asi_a_r", "j_asi_b_r", "j_asi_d_r", -1),
    };
    private static readonly string[] ReceiverFingers = {
        "j_hito_a_l", "j_naka_a_l", "j_kusu_a_l", "j_ko_a_l", "j_hito_b_l", "j_naka_b_l", "j_kusu_b_l", "j_ko_b_l",
        "j_hito_a_r", "j_naka_a_r", "j_kusu_a_r", "j_ko_a_r", "j_hito_b_r", "j_naka_b_r", "j_kusu_b_r", "j_ko_b_r",
    };
    private readonly HashSet<int> reachTouched = new();

    /// <summary>A limb bent to reach back to where its end was (and turned as it was): the middle joint bent to the
    /// length that's needed, in the plane it already bends in, then the whole limb swung onto it - an IK on the hand / foot.</summary>
    private unsafe void ReachLimb(Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, string upperName, string lowerName, string endName, Vector3 target, Quaternion endTurn, Vector3 bendHint = default) {
        int a = BoneIndex(body, pose, upperName), b = BoneIndex(body, pose, lowerName), c = BoneIndex(body, pose, endName);
        if(a < 0 || b < 0 || c < 0) return;
        if(!Read(pose, a, out var pa, out _) || !Read(pose, b, out var pb, out _) || !Read(pose, c, out var pc, out _)) return;
        var l1 = Vector3.Distance(pa, pb);
        var l2 = Vector3.Distance(pb, pc);
        if(l1 < 1e-4f || l2 < 1e-4f) return;
        var want = Math.Clamp(Vector3.Distance(pa, target), MathF.Abs(l1 - l2) + 1e-3f, l1 + l2 - 1e-3f);
        // the bend at the middle joint: to the angle that makes the limb that long
        var normal = Vector3.Cross(pb - pa, pc - pb);
        // A straight arm has no bend plane. Use the grip's outward elbow
        // direction so it can fold again as the shoulder moves closer.
        if(normal.LengthSquared() <= 1e-10f && bendHint != default) {
            normal = Vector3.Cross(bendHint, pc - pa);
            if(normal.LengthSquared() <= 1e-10f) normal = Vector3.Cross(Vector3.UnitY, pc - pa);
        }
        if(normal.LengthSquared() > 1e-10f) {
            normal = Vector3.Normalize(normal);
            float Angle(Vector3 end) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(pa - pb), Vector3.Normalize(end - pb)), -1f, 1f));
            var now = Angle(pc);
            var wanted = MathF.Acos(Math.Clamp((l1 * l1 + l2 * l2 - want * want) / (2f * l1 * l2), -1f, 1f));
            var q = Quaternion.CreateFromAxisAngle(normal, wanted - now);
            if(MathF.Abs(Angle(pb + Vector3.Transform(pc - pb, q)) - wanted) > MathF.Abs(Angle(pb + Vector3.Transform(pc - pb, Quaternion.Inverse(q))) - wanted)) q = Quaternion.Inverse(q);
            reachTouched.Clear();
            RotateSubtree(body, pose, b, pb, q, reachTouched);
        }
        // the whole limb swung so its end's on the spot
        if(!Read(pose, c, out pc, out _)) return;
        // The small-angle cutoff in FromTo can leave several millimetres
        // of wrist error on a long arm.
        var from = SafeNormal(pc - pa, Vector3.UnitY);
        var to = SafeNormal(target - pa, Vector3.UnitY);
        var dot = Vector3.Dot(from, to);
        var swing = dot < -.99999f ? FromTo(from, to) : Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1 + dot));
        reachTouched.Clear();
        RotateSubtree(body, pose, a, pa, swing, reachTouched);
        // and the hand / foot turned as it was
        if(!Read(pose, c, out pc, out var turnNow)) return;
        reachTouched.Clear();
        RotateSubtree(body, pose, c, pc, Quaternion.Normalize(endTurn * Quaternion.Inverse(turnNow)), reachTouched);
    }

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
            var head = -1;
            // (every skeleton with the head in it - the face's and the hair's both: the capture showed the hair left behind
            // too, 5 cm off at a wave, once the face was moved)
            for(var i = 0; i < bones.Length; i++) if((bones[i].Name.String ?? string.Empty) == "j_kao") { head = i; break; }
            if(head < 0) continue;
            var inside = new bool[bones.Length];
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
