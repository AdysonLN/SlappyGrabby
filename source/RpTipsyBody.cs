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
        LeanBodiesRead();
        // (someone leaning on something: as a drunk is posed, with no drink in it)
        foreach(var who in leanBodies.Keys) if(!tipsies.ContainsKey(who) && (leanBodies[who].On || leanBodies[who].Stays || RemoteFor(who) is { } pair && (pair.Stance != null || pair.Legs != null) || leans.ContainsKey((who, 0)) || leans.ContainsKey((who, 1)))) tipsies[who] = new Tipsy { OnlyLeans = true, Weight = leanBodies[who].On ? 1 : 0 };
        if(tipsies.Count == 0) return;
        foreach(var (who, t) in tipsies) {
            if(!ObjectAlive(who) || PassedOut(who)) { t.Weight = t.Top = 0; continue; }
            var dt = Math.Clamp(lastDt, 0, .1f);
            // (down by hand: crouched just now, before this. Seen to early for a hand that strokes, standing up: nothing's been done to them)
            var crouched = CrouchLevelOf(who) > .001f || crouchSeen.ContainsKey(who);
            var early = crouched && crouchedEarly.Contains(who);
            if(!early) { LeanTakesLegs(who, t); LeanStep(who); crouched = CrouchLevelOf(who) > .001f || crouchSeen.ContainsKey(who); }
            var leant = t.Leant = !early && leanBodies.TryGetValue(who, out var leaning) && leaning.On;
            var drink = t.Drunk > 0 || t.High > 0 || t.Wired > 0;
            var busy = CrowdBusy(who, handsToo: false);
            // all of them: the hips and the legs too. (Someone's lips or a leash on them, a mount, a DPS that joins them, down by hand, sat
            // on a chair or the ground: the legs are those'. Hands on them, anyone's: they go along, put there after it's swayed)
            var free = (leant || drink) && (!tipsyStill || leant) && !busy && !crouched && !Mounted(who) && !Seated(who) && !LeashedBy(who) && !(tipsySwims && SelfActor()?.Address == who);
            // (theirs at once, where they pose the same bones)
            if(early || !TipsyLater(who) && kissStances.ContainsKey(who) || phoneWeight.ContainsKey(who)) (t.Weight, t.Leg0) = (0, false);
            else t.Weight = Math.Clamp(t.Weight + (free ? leant && !drink ? 8 : 1 : -1) * dt / .6f, 0, 1);
            // (sat down with too much caffeine: a knee that won't keep still - the hips stay where they're sat)
            var sits = t.Wired > 0 && !tipsyStill && !busy && !crouched && !early && Seated(who) && !Mounted(who) && !LeashedBy(who) && !kissStances.ContainsKey(who) && !phoneWeight.ContainsKey(who);
            t.Sat = Math.Clamp(t.Sat + (sits ? 1 : -1) * dt / .6f, 0, 1);
            t.Near += (RpAtLips(who) - t.Near) * (1 - MathF.Exp(-dt * 12));
            // the rest of them, wherever they are: the back, the neck and the head
            var had = t.Top;
            t.Top = Math.Clamp(t.Top + (drink && !tipsyStill ? 1 : -1) * dt / .6f, 0, 1);
            // (what of that's free to go: not a mouth with something in it, nor a chest - over to that, never at once)
            var (back, held) = TipsyFree(who);
            t.Back += Math.Clamp((back ? 1 : 0) - t.Back, -dt / .4f, dt / .4f);
            t.Held += Math.Clamp((held ? 1 : 0) - t.Held, -dt / .4f, dt / .4f);
            if(TipsyLater(who) || FarFromCamera(who)) continue;
            var legs = t.Weight > 0 || t.Sat > 0 || t.Leg0;
            if(!legs && t.Top <= 0 && had <= 0) continue;
            t.Leg0 = t.Weight > 0 || t.Sat > 0;
            if(TipsyBody(who, t, legs, early)) NoteCrouchPosed(who, true, early);
        }
    }

    /// <summary>(The bone update, after the kisses and carries.) Whoever's in one: a little on top of that - the lips stay where they are.</summary>
    private void TipsyLate() {
        foreach(var (who, t) in tipsies) {
            if(t.Top <= 0 && t.Weight <= 0 || !TipsyLater(who) || !ObjectAlive(who) || FarFromCamera(who)) continue;
            TipsyBody(who, t, t.Weight > 0, true);           // (the hips on their way back to theirs)
        }
    }
    // (posed whole, later on: only then is there something to go on top of)
    private bool TipsyLater(nint who) => kissWeight.ContainsKey(who) || carryPosed.Contains(who) || carryCarriers.Contains(who);

    /// <summary>Whether their back's free to go, and whether the head has to stay where it is.</summary>
    private (bool Back, bool Held) TipsyFree(nint who) {
        if(kissWeight.ContainsKey(who)) return (true, true);
        if(carryPosed.Contains(who) || carryCarriers.Contains(who)) return (false, false);
        foreach(var (_, on, which, _) in dpsNow) if(on == who && which == 2) return (true, true);
        foreach(var o in oralNow) if(o.On == who) return (true, true);
        foreach(var (_, on, which, _) in dpsNow) if(on == who && which == DpsTits) return (false, false);
        return (true, false);
    }

    /// <param name="legs">The hips and the legs too.</param>
    /// <param name="onAsIs">Posed already this frame: on from that.</param>
    private unsafe bool TipsyBody(nint who, Tipsy t, bool legs, bool onAsIs) {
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
            knee[side] = BoneIndex(body, pose, "j_asi_b_" + SideName[side]);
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
        // (posed already this frame: on from that - what the game had stays noted under it)
        if(!onAsIs) for(var i = 0; i < count; i++) *BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate) = kissBefore[i];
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
        var held = SmoothStep(t.Held);
        float w = legs ? SmoothStep(t.Weight) : 0, v = SmoothStep(t.Top);
        var walk = t.Walk;
        walk.Step(Math.Clamp(lastDt, .0005f, .1f), now, seed, t.Walks ? t.Drunk * w : 0, rootAt, rootTurn, feet[0] * scale, feet[1] * scale, hips * scale, upright, scale * unit);
        var sway = RpTipsy.Body(now, seed, t.Drunk, t.High);
        t.Lids = sway.Lids;
        // (too much of it: the knees give, the head drops - and up again. RpSleepy.cs)
        var fades = OutWave(who);
        if(fades > 0) {
            sway = sway with { Hips = sway.Hips - Vector3.UnitY * (.055f * fades), Waist = sway.Waist + new Vector3(5 * fades, 0, 0), Chest = sway.Chest + new Vector3(6 * fades, 0, 0), Neck = sway.Neck + new Vector3(9 * fades, 0, 0), Head = sway.Head + new Vector3(12 * fades, 0, 4 * fades) };
            t.Lids = MathF.Max(t.Lids, fades);
        }
        // (too much caffeine: on top of whatever there's to drink. RpCaffeine.cs)
        var wired = CaffeineBody(t);
        if(t.Wired > 0) {
            t.Stands += ((legs && (t.Sat > 0 || walk.Now == RpTipsyWalk.Gait.Still) ? 1 : 0) - t.Stands) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 7));
            var turns = 1 - .85f * SmoothStep(t.Near);
            sway = sway with { Hips = sway.Hips + wired.Hips * t.Stands, Chest = sway.Chest + wired.Chest * turns, Neck = sway.Neck + wired.Neck * turns, Head = sway.Head + wired.Head * turns };
        }
        // (lying, bent right over: the head, still)
        float low = walk.HipShare * w, top = walk.TopShare * v * SmoothStep(t.Back) * (1 - .5f * held), nod = MathF.Max(walk.TopShare, .6f) * v * (1 - held);
        var toModel = Quaternion.Inverse(rootTurn);

        static Quaternion Turn(Vector3 degrees, float much) {
            degrees *= much * MathF.PI / 180;
            return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees.X) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees.Z));
        }
        void At(int bone, Quaternion by) { if(Read(pose, bone, out var pivot, out _) && float.IsFinite(by.W + by.X)) RotateSubtree(body, pose, bone, pivot, by, kissTouched); }

        // the hips, and all that's on them
        // (gone up to something, leant to it: SurfaceBody.cs)
        var leant = legs && t.Leant ? leanBodies.GetValueOrDefault(who) : null;
        var lean = leant == null ? default : default(LeanBend).Toward(leant.Bend, w);
        var stands = leant == null ? default : LeanStance.Between(default, leant.Stands, w);
        var faces = stands.Turn;
        Quaternion Faced(Quaternion q) => Quaternion.Normalize(faces * q * Quaternion.Inverse(faces));
        if(legs) At(hara, Quaternion.Normalize(faces * LeanPart(lean, 0) * Turn(sway.Pelvis, low) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, walk.Yaw * w) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, walk.Drop * w)));
        var by = sway.Hips * (unit * low) + Vector3.Transform(walk.Hips, toModel) * (w / scale) + Vector3.Transform(LeanHips(lean, unit), faces) + (leant == null ? Vector3.Zero : stands.Out(hips, leant.Base.Pivot, unit) - hips);
        // (the feet: where they stand - but for a drunk's step)
        Quaternion Heads(int side) => leant == null ? Quaternion.Identity : LeanStance.Between(default, leant.Feet[side].At, w).Turn;
        Vector3 Planted(int side, Vector3 at) => leant == null ? at : LeanStance.Between(default, leant.Feet[side].At, w).Out(at, leant.Base.Pivot, unit) + Vector3.UnitY * (leant.Feet[side].Lift * unit * w);
        Span<Vector3> to = stackalloc Vector3[2];
        // (and as they've been put by hand: LegHandle.cs)
        Quaternion LegTurns(int side) => Quaternion.Slerp(Quaternion.Identity, Leg(side).Turns, w);
        LegPose Leg(int side) => leant?.Legs[side] ?? LegPose.None;
        for(var side = 0; side < 2; side++) to[side] = Planted(side, feet[side]) + Vector3.Transform(Leg(side).Foot + Vector3.UnitY * Leg(side).Rises, faces) * (unit * w) + (Vector3.Transform(walk.Feet[side].Off, toModel) + Vector3.UnitY * walk.Feet[side].Lift) * (w / scale);
        // (crouched: the knees' way; on them, the shins back along the floor)
        Span<float> toes = stackalloc float[2];
        Span<Vector3> kneeWay = stackalloc Vector3[2];
        toes.Clear();
        kneeWay.Clear();
        if(lean.Down > 0 || lean.Kneel > 0) {
            Span<Vector3> joints = stackalloc Vector3[2];
            var there = true;
            for(var side = 0; side < 2; side++) { there &= Read(pose, thigh[side], out var hip, out _); joints[side] = hip + by; }
            if(there) LeanLegs(lean, faces, unit, -HeelsLiftModel(who), joints, to, toes, kneeWay, Vector3.Distance(hipAt[0], knees[0]), Vector3.Distance(knees[0], feet[0]));
        }
        // (a heel that won't stay down)
        Span<Quaternion> heels = stackalloc Quaternion[2];
        heels[0] = heels[1] = Quaternion.Identity;
        if(legs && t.Wired > 0 && leant == null) for(var side = 0; side < 2; side++) {
            heels[side] = HeelUp(body, pose, side, knees[side], feet[side], unit, (side == 0 ? wired.Heels.X : wired.Heels.Y) * MathF.Max(w, SmoothStep(t.Sat)) * t.Stands, out var up2);
            to[side] += up2;
        }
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
        // (soon, not in one go: with every step the hips dropped and popped up again, the head with them)
        down = Math.Clamp(down, 0, (Leg(0).Any || Leg(1).Any ? .22f : .07f) * unit);
        t.Low += (down - t.Low) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * (down > t.Low ? 20 : 10)));
        if(leant == null && t.Low <= down + .002f * unit || MathF.Abs(t.Low - down) < 1e-4f * unit) t.Low = down;
        by.Y -= t.Low;
        if(legs) MoveSubtree(body, pose, hara, by, kissTouched);
        Read(pose, back[3], out var neckAt, out var neckTurn);
        // up the back: each a bit more, the head last and most
        At(back[0], Faced(LeanPart(lean, 1) * Turn(sway.Waist, top)));
        At(back[1], Faced(LeanPart(lean, 2) * Turn(sway.Chest, top * .5f)));
        At(back[2], Faced(LeanPart(lean, 3) * Turn(sway.Chest, top * .5f)));
        // (leant over, the head comes up again: looking where it was)
        var up = LeanHead(lean);
        // (something at the mouth: the head where it was, the neck gives a little)
        if(held > 0 && Read(pose, back[3], out var neckIs, out var neckTurned)) {
            RotateSubtree(body, pose, back[3], neckIs, Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(neckTurn * Quaternion.Inverse(neckTurned)), held), kissTouched);
            MoveSubtree(body, pose, back[3], (neckAt - neckIs) * held, kissTouched);
        }
        At(back[3], Faced(up * Turn(sway.Neck, nod)));
        At(back[4], Faced(up * Turn(sway.Head, nod)));
        // the legs, to where the feet are
        if(legs) for(var side = 0; side < 2; side++) {
            if(!Read(pose, thigh[side], out var hip, out _) || !Read(pose, knee[side], out var bent, out _)) continue;
            float upper = Vector3.Distance(hipAt[side], knees[side]), lower = Vector3.Distance(knees[side], feet[side]);
            var line = to[side] - hip;
            var far = Math.Clamp(line.Length(), MathF.Abs(upper - lower) + .004f, (upper + lower) * .9995f);
            var along = SafeNormal(line, -Vector3.UnitY);
            // (the knee the way it's bent already; a straight one ahead)
            var wasLine = SafeNormal(feet[side] - hipAt[side], -Vector3.UnitY);
            var out_ = knees[side] - hipAt[side]; out_ -= wasLine * Vector3.Dot(out_, wasLine);
            out_ += Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, walk.Yaw * w)) * (.012f * unit);
            // (over its foot, between that and the hips' way)
            if(leant != null) out_ = Vector3.Transform(out_, Quaternion.Slerp(Heads(side), faces, .5f));
            // (straight down that's no way at all: out over the toes)
            if(kneeWay[side] != Vector3.Zero) out_ = Vector3.Lerp(SafeNormal(out_, kneeWay[side]), kneeWay[side], SmoothStep(Math.Clamp(MathF.Max(lean.Down / .12f, lean.Kneel), 0, 1)));
            out_ = SafeNormal(out_ - along * Vector3.Dot(out_, along), Vector3.Transform(Vector3.UnitZ, faces));
            if(Leg(side).Knee != 0) out_ = ElbowSwung(out_, along, Leg(side).Knee * w, side == 0 ? 1 : -1);
            var angle = MathF.Acos(Math.Clamp((upper * upper + far * far - lower * lower) / (2 * upper * far), -1, 1));
            var kneeTo = hip + (along * MathF.Cos(angle) + out_ * MathF.Sin(angle)) * upper;
            RotateSubtree(body, pose, thigh[side], hip, FromTo(bent - hip, kneeTo - hip), kissTouched);
            if(!Read(pose, knee[side], out bent, out _) || !Read(pose, ankle[side], out var foot, out _)) continue;
            RotateSubtree(body, pose, knee[side], bent, FromTo(foot - bent, hip + along * far - bent), kissTouched);
            // (the foot as flat on the floor as it was)
            if(Read(pose, ankle[side], out foot, out var turned)) RotateSubtree(body, pose, ankle[side], foot, Quaternion.Normalize(heels[side] * Heads(side) * LegTurns(side) * LeanX(toes[side]) * feetTurn[side] * Quaternion.Inverse(turned)), kissTouched);
        }
        // (the toes flat again under it)
        for(var side = 0; side < 2; side++) if(heels[side] != Quaternion.Identity && BoneIndex(body, pose, BallOfFoot[side]) is >= 0 and var ball) At(ball, Quaternion.Inverse(heels[side]));
        // (not over a kiss or a carry: the arms are where those want them by now)
        if(t.Wired > 0 && !TipsyLater(who)) JitterArms(body, pose, wired, now, v * (1 - .7f * held));
        if(kissTouched.Count > 0) KissDone(who, body, pose, count);
        return true;
    }
}
