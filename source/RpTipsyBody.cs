using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A body with a few drinks in it: swaying where it stands, weaving as it walks - over whatever the game's playing, before the hands and
// the props are put on it, so they go along. Only how it's drawn: where someone is stays the game's.
public sealed partial class Plugin {
    /// <summary>(The bone update, before the hands.)</summary>
    private void TipsyBodies() {
        if(tipsies.Count == 0) return;
        foreach(var (who, t) in tipsies) {
            if(!ObjectAlive(who) || crouchedEarly.Contains(who)) { t.Weight = 0; continue; }
            // (someone else's hands, lips or leash on them, a duty, a mount: the body's not the drink's)
            var free = !tipsyOffNow && !TipsyHeld(who) && !CrowdBusy(who) && CrouchLevelOf(who) <= .001f && !crouchSeen.ContainsKey(who) && !Mounted(who) && !LeashedBy(who);
            t.Weight = Math.Clamp(t.Weight + (free ? 1 : -1) * Math.Clamp(lastDt, 0, .1f) / .6f, 0, 1);
            if(t.Weight <= 0 && !t.Leg0 || FarFromCamera(who)) continue;
            if(CrowdBusy(who)) { t.Weight = 0; t.Leg0 = false; continue; }   // (theirs at once: they pose the same bones)
            t.Leg0 = t.Weight > 0;
            if(TipsyBody(who, t)) NoteCrouchPosed(who, true);
        }
    }

    private bool TipsyHeld(nint who) {
        static bool On(HandHold?[]? set, nint who) { if(set != null) foreach(var h in set) if(h is { Releasing: false } && h.Actor == who) return true; return false; }
        if(On(hands, who)) return true;
        foreach(var remote in remotes.Values) if(On(remote.Hands, who)) return true;
        return false;
    }

    private unsafe bool TipsyBody(nint who, Tipsy t) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(count <= 0 || count > 4096) return false;
        var unit = KissUnit(body, pose, count);
        if(!(unit > 0)) return false;
        int hara = BoneIndex(body, pose, "n_hara"), chest = BoneIndex(body, pose, "j_sebo_c"), head = BoneIndex(body, pose, "j_kao");
        Span<int> back = stackalloc int[] { BoneIndex(body, pose, "j_sebo_a"), BoneIndex(body, pose, "j_sebo_b"), chest, BoneIndex(body, pose, "j_kubi"), head };
        Span<int> thigh = stackalloc int[2], knee = stackalloc int[2], ankle = stackalloc int[2];
        for(var side = 0; side < 2; side++) {
            thigh[side] = BoneIndex(body, pose, "j_asi_a_" + SideName[side]);
            knee[side] = BoneIndex(body, pose, "j_asi_c_" + SideName[side]);
            ankle[side] = BoneIndex(body, pose, "j_asi_d_" + SideName[side]);
            if(thigh[side] < 0 || knee[side] < 0 || ankle[side] < 0 || thigh[side] >= count || knee[side] >= count || ankle[side] >= count) return false;
        }
        foreach(var bone in back) if(bone < 0 || bone >= count) return false;
        if(hara < 0 || hara >= count) return false;

        // as the game has them this moment
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            kissBefore[i] = StartOf(body, i, *bone);
        }
        for(var i = 0; i < count; i++) *BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate) = kissBefore[i];
        kissTouched.Clear();
        Read(pose, hara, out var hips, out _);
        Read(pose, chest, out _, out var chestTurn);
        Span<Vector3> feet = stackalloc Vector3[2], knees = stackalloc Vector3[2], hipAt = stackalloc Vector3[2];
        Span<Quaternion> feetTurn = stackalloc Quaternion[2];
        for(var side = 0; side < 2; side++) {
            Read(pose, ankle[side], out feet[side], out feetTurn[side]);
            Read(pose, knee[side], out knees[side], out _);
            Read(pose, thigh[side], out hipAt[side], out _);
        }
        var scale = MathF.Max(rootScale.Y, .05f);
        var upright = Vector3.Dot(Vector3.Transform(Vector3.UnitY, Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chest)))), Vector3.UnitY);

        var now = RpClock;
        var seed = (uint)t.Seed;
        var w = SmoothStep(t.Weight);
        var walk = t.Walk;
        walk.Step(Math.Clamp(lastDt, .0005f, .1f), now, seed, t.Walks ? t.Drunk * w : 0, rootAt, rootTurn, feet[0] * scale, feet[1] * scale, hips * scale, upright, scale * unit);
        var sway = RpTipsy.Body(now, seed, t.Drunk, t.High);
        t.Lids = sway.Lids;
        float low = walk.HipShare * w, top = walk.TopShare * w;
        var toModel = Quaternion.Inverse(rootTurn);

        static Quaternion Turn(Vector3 degrees, float much) {
            degrees *= much * MathF.PI / 180;
            return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees.X) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees.Z));
        }
        void At(int bone, Quaternion by) { if(Read(pose, bone, out var pivot, out _) && float.IsFinite(by.W + by.X)) RotateSubtree(body, pose, bone, pivot, by, kissTouched); }

        // the hips, and all that's on them
        At(hara, Quaternion.Normalize(Turn(sway.Pelvis, low) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, walk.Yaw * w) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, walk.Drop * w)));
        var by = sway.Hips * (unit * low) + Vector3.Transform(walk.Hips, toModel) * (w / scale);
        // (the feet: where they stand - but for a drunk's step)
        Span<Vector3> to = stackalloc Vector3[2];
        for(var side = 0; side < 2; side++) to[side] = feet[side] + (Vector3.Transform(walk.Feet[side].Off, toModel) + Vector3.UnitY * walk.Feet[side].Lift) * (w / scale);
        // (never further than the legs give: down a little for it)
        var down = 0f;
        for(var side = 0; side < 2; side++) {
            var all = Vector3.Distance(hipAt[side], knees[side]) + Vector3.Distance(knees[side], feet[side]);
            if(!Read(pose, thigh[side], out var hip, out _)) continue;
            hip += by;
            var flat = to[side] - hip; var level = new Vector2(flat.X, flat.Z).Length();
            var was = Vector3.Distance(hipAt[side], feet[side]);
            var most = MathF.Max(all * .995f, was);
            if(flat.Length() > most && level < most) down = MathF.Max(down, -flat.Y - MathF.Sqrt(most * most - level * level));
        }
        by.Y -= Math.Clamp(down, 0, .07f * unit);
        MoveSubtree(body, pose, hara, by, kissTouched);
        // up the back: each a bit more, the head last and most
        At(back[0], Turn(sway.Waist, top));
        At(back[1], Turn(sway.Chest, top * .5f));
        At(back[2], Turn(sway.Chest, top * .5f));
        At(back[3], Turn(sway.Neck, top));
        At(back[4], Turn(sway.Head, top));
        // the legs, to where the feet are
        for(var side = 0; side < 2; side++) {
            if(!Read(pose, thigh[side], out var hip, out _) || !Read(pose, knee[side], out var bent, out _)) continue;
            float upper = Vector3.Distance(hipAt[side], knees[side]), lower = Vector3.Distance(knees[side], feet[side]);
            var line = to[side] - hip;
            var far = Math.Clamp(line.Length(), MathF.Abs(upper - lower) + .004f, (upper + lower) * .9995f);
            var along = SafeNormal(line, -Vector3.UnitY);
            // (the knee the way it's bent already; a straight one ahead)
            var wasLine = SafeNormal(feet[side] - hipAt[side], -Vector3.UnitY);
            var out_ = knees[side] - hipAt[side]; out_ -= wasLine * Vector3.Dot(out_, wasLine);
            out_ += Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, walk.Yaw * w)) * (.012f * unit);
            out_ = SafeNormal(out_ - along * Vector3.Dot(out_, along), Vector3.UnitZ);
            var angle = MathF.Acos(Math.Clamp((upper * upper + far * far - lower * lower) / (2 * upper * far), -1, 1));
            var kneeTo = hip + (along * MathF.Cos(angle) + out_ * MathF.Sin(angle)) * upper;
            RotateSubtree(body, pose, thigh[side], hip, FromTo(bent - hip, kneeTo - hip), kissTouched);
            if(!Read(pose, knee[side], out bent, out _) || !Read(pose, ankle[side], out var foot, out _)) continue;
            RotateSubtree(body, pose, knee[side], bent, FromTo(foot - bent, hip + along * far - bent), kissTouched);
            // (the foot as flat on the floor as it was)
            if(Read(pose, ankle[side], out foot, out var turned)) RotateSubtree(body, pose, ankle[side], foot, Quaternion.Normalize(feetTurn[side] * Quaternion.Inverse(turned)), kissTouched);
        }
        if(kissTouched.Count > 0) KissDone(who, body, pose, count);
        return true;
    }
}
