using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>A body to be leant till its mouth is on a spot: what's wanted of it this frame. In the world, where not said otherwise.</summary>
/// <param name="At">The spot for the lips.</param>
/// <param name="Facing">Which way the skin there faces. Zero: not known.</param>
/// <param name="W">How far into it, 0..1.</param>
/// <param name="Tilt">The head turned about on the spot, degrees: rolled to a side, nodded.</param>
/// <param name="Amount">How much of what each joint may bend this one's given: the one who's kissed leans in less.</param>
/// <param name="Legs">The legs may take them there too: bent, or down on the knees.</param>
/// <param name="Tiptoe">...or up on tiptoes: the shorter of two, mouth to mouth.</param>
/// <param name="Lick">A lick: the knees spread and slide in, the body leant in a shape of its own - the back bowed, the neck and the head bent back.</param>
/// <param name="LegsAt">Where the legs go by, if not the lips' spot: a head's nod, a bob's stroke move that, not the legs.</param>
/// <param name="Paced">A lick, a bob knelt down to it: no further on than the knees are down.</param>
/// <param name="Stroke">A bob: how far this moment of it takes the lips off its middle.</param>
/// <param name="Nod">A lick: how far its nod moves the lips off the spot.</param>
/// <param name="Sway">...and how far its body rocks with it, degrees: + drawn back at the top of a lick, - in at the bottom.</param>
/// <param name="Fresh">...and it's eased in again from nothing: its reach for her eased in again from none.</param>
/// <param name="Shared">The stance chosen together with the other mouth's.</param>
/// <param name="Blend">How far the shared kiss has eased in, including when a later try succeeds.</param>
internal readonly record struct Lean(Vector3 At, Vector3 Facing, float W, Vector2 Tilt = default, float Amount = 1, bool Legs = false, bool Tiptoe = false,
    bool Lick = false, Vector3? LegsAt = null, bool Paced = false, Vector3 Stroke = default, Vector3 Nod = default, float Sway = 0, bool Fresh = false,
    ReachState Shared = default, float Blend = 0f);

// Bringing a mouth to a spot: where somebody's lips are, and the back, the neck and the head bent till they're where they're wanted - a kiss, a
// mouth's own DPS, two at a pair emote. The legs, where a lean isn't enough, are KissLegs.cs's.
/// <param name="people">Who's leant.</param>
/// <param name="limbs">What's done with the rest of them.</param>
/// <param name="time">Times a step of it, by its name.</param>
internal sealed unsafe class Leaning(Crouching crouching, Scene scene, Leaning.People people, Leaning.Limbs limbs, Func<string, PerfScope> time) {
    /// <param name="LipsClicked">Where they clicked their own lips, off where they are. Zero: they didn't.</param>
    /// <param name="Hands">What their hands hold.</param>
    /// <param name="Carried">They're carried, or carry somebody: their body's somewhere else already.</param>
    internal readonly record struct People(Func<nint, Vector3> LipsClicked, Func<nint, Holds.Slots?> Hands, Func<nint, bool> Carried);

    /// <param name="Legs">The legs put where the spot wants them. False: they don't help.</param>
    /// <param name="PalmBack">An arm bent and swung to put its palm on a spot.</param>
    /// <param name="Done">What's been turned is kept track of.</param>
    /// <param name="EaseLick">How far the back reaches as the knees come down.</param>
    internal readonly record struct Limbs(LegsFor Legs, PalmOnto PalmBack, Posed Done, Func<KissStance, bool, float, float> EaseLick);
    /// <param name="hang">How much of an arm's hang is given back to it after: less, folded forward by hand.</param>
    internal delegate bool LegsFor(nint actor, Body body, hkaPose* pose, int count, float unit, Vector3 lips, Vector3 goal, Vector3 facing, Lean lean, HashSet<int> touched, out float hang);
    internal delegate void PalmOnto(hkaPose* pose, Body body, HashSet<int> touched, int upper, int fore, int hand, int side, Vector3 palmTo);
    internal delegate void Posed(nint actor, Body body, hkaPose* pose, int count, Dictionary<int, hkQsTransformf> before, HashSet<int> touched);

    // ---------------------------------------------------------------- where the lips are

    // (the lips' joints, on the face's own skeleton - whichever of these a face has: their middle is the mouth)
    internal static readonly string[] KissLipJoints = { "j_f_ulip_01_l", "j_f_ulip_01_r", "j_f_dlip_01_l", "j_f_dlip_01_r", "j_f_ulip_a", "j_f_dlip_a", "j_f_ulip_b", "j_f_dlip_b" };

    /// <summary>The lips against the head's joint (the head's own turned axes): where the face's own lip joints are,
    /// right now (the face as it's drawn) - none found: about where a face has them. <paramref name="measured"/>: nobody
    /// clicked them - on a measured face, the middle of its lips.</summary>
    internal Vector3 LipsOf(nint actor, hkaPose* pose, int head, Quaternion restHead, float unit, bool measured = true) {
        var off = people.LipsClicked(actor);
        if(measured && off == Vector3.Zero && LipsMeasured(actor, restHead) is { } own) return own;
        var lips = LipsBase(actor, pose, head, restHead, unit);
        return off == Vector3.Zero ? lips : lips + off * unit;
    }

    /// <summary>The same as measured (MeasuredParts.cs) - as the lips rest: read as drawn, they'd have what the mouth did last
    /// frame in them, and the head going by them would bob with it.</summary>
    internal Vector3? LipsMeasured(nint actor, Quaternion restHead) => MeasuredMouth(actor) is { } mouth ? Vector3.Transform(mouth.Rest * mouth.Size, restHead) : null;

    private long unreadSaid;

    internal Vector3 LipsBase(nint actor, hkaPose* pose, int head, Quaternion restHead, float unit) {
        var lips = new Vector3(0f, LipRest.Up, LipRest.Out + 0.004f) * unit;
        if(!Read(pose, head, out var headNow, out var headTurnNow)) return lips;
        Vector3 sum = Vector3.Zero, rest = Vector3.Zero;
        int found = 0, resting = 0;
        foreach(var name in KissLipJoints) {
            if(!CachedAnyBone(actor, name, out var lipPose, out var lipIndex) || lipPose == null || lipIndex < 0) continue;
            if(LipAtRest(lipPose, lipIndex, restHead) is { } still) { rest += still; resting++; }
            if(lipPose->ModelInSync == 0 || !Read(lipPose, lipIndex, out var lipAt, out _)) continue;
            sum += lipAt;
            found++;
        }
        // (not to be read just now: where this face has them at rest - not where faces have them, more or less)
        if(resting > 0 && rest / resting is var own && own.Z > 0.03f * unit && own.Length() < 0.25f * unit) lips = own + new Vector3(0f, 0f, 0.004f * unit);
        if(found == 0) {
            if(LoggingOn && Environment.TickCount64 - unreadSaid > 5000) { unreadSaid = Environment.TickCount64; Log.Warning($"[props] {actor:X}: the lips aren't to be read, {(resting > 0 ? "taken as the face rests" : "no lip bones found")}"); }
            return Steady(actor, null, lips, unit);
        }
        var local = Vector3.Transform(sum / found - headNow, Quaternion.Inverse(Quaternion.Normalize(headTurnNow * Quaternion.Inverse(restHead))));
        // (only if it's where a mouth could be: in front of the head's joint, not far off it)
        return float.IsFinite(local.X) && local.Z > 0.03f * unit && local.Length() < 0.25f * unit ? Steady(actor, local + new Vector3(0f, 0f, 0.004f * unit), lips, unit) : Steady(actor, null, lips, unit);
    }

    /// <summary>A lip bone off the head's joint as the face's own skeleton rests. Null: it doesn't hang from a head.</summary>
    internal static Vector3? LipAtRest(hkaPose* face, int lip, Quaternion restHead) {
        if(face->Skeleton == null) return null;
        var parents = face->Skeleton->ParentIndices;
        if(lip >= parents.Length || parents.Length > face->Skeleton->ReferencePose.Length) return null;
        var deep = 0;
        for(int up = parents[lip]; up >= 0 && up < parents.Length && deep++ < 32; up = parents[up]) {
            if(!StillBone(face, up, "j_kao")) continue;
            var skull = RestTransform(face, up);
            return LipRest.Off(skull.At, skull.Turn, RestTransform(face, lip).At, restHead);
        }
        return null;
    }

    // (the lips against the head, in the bone update: read once a frame - the first time, before anything's leant the head
    // - and eased: the lips are read off the face, which can still have some of what the mouth and the face did to it last
    // frame on it. As read, they went back and forth with that each frame - and the head with them, bobbing on a shaft)
    private readonly Dictionary<nint, (int Frame, Vector3 Local, Vector3 Raw)> steady = ByAddress.Map<(int Frame, Vector3 Local, Vector3 Raw)>();
    private const float LipsEase = 0.25f;   // (s to make up most of a change)

    /// <summary>They have another body: what's kept of the lips of the last one is let go of.</summary>
    internal void Forget(nint who) => steady.Remove(who);

    /// <summary>The lips a lean went by this frame, off the head's joint, and as they were read. Null: none asked for them.</summary>
    internal (Vector3 Local, Vector3 Raw)? LipsNow(nint who) => steady.TryGetValue(who, out var lips) && lips.Frame == renderFrame ? (lips.Local, lips.Raw) : null;

    private Vector3 Steady(nint actor, Vector3? read, Vector3 guess, float unit) {
        if(!OnBoneThread) return read ?? guess;
        var had = steady.TryGetValue(actor, out var was);
        if(had && was.Frame == renderFrame) return was.Local;
        var recent = had && renderFrame - was.Frame <= 5;
        // (not found this frame: as they were a moment ago - not the face's usual spot for a frame and back)
        if(read is not { } raw) return recent ? was.Local : guess;
        var local = recent && Vector3.Distance(was.Local, raw) < 0.1f * unit ? was.Local + (raw - was.Local) * MathF.Min(1f, Math.Clamp(lastDt, 0f, 0.1f) / LipsEase) : raw;
        ByAddress.MakeRoom(steady, 64, actor);
        steady[actor] = (renderFrame, local, raw);
        return local;
    }

    /// <summary>Sat down - on the ground or a chair (the game's sitting): their legs stay as they are - nothing crouches or
    /// kneels for a kiss or a grab; the back and the head still turn to it.</summary>
    internal static unsafe bool Seated(nint actor) =>
        actor != 0 && ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->Mode == FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.InPositionLoop;

    internal static float KissUnit(Body body, hkaPose* pose, int count) {
        var hara = BoneIndex(body, pose, "n_hara");
        var unit = hara >= 0 && hara < count ? pose->Skeleton->ReferencePose[hara].Translation.Y / CarryData.CarriedHipsHigh : 1f;
        return unit > 0.05f && float.IsFinite(unit) ? unit : 0f;
    }

    /// <summary>Where someone's mouth is, as they stand right now (world).</summary>
    internal bool Mouth(nint actor, out Vector3 world) {
        world = default;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out var at, out var turn, out var scale)) return false;
        var body = HandBody(actor);
        var head = BoneIndex(body, pose, "j_kao");
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(head < 0 || head >= count) return false;
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return false;
        var restHead = RestTransform(pose, head).Turn;
        if(!KissMouth(pose, head, restHead, LipsOf(actor, pose, head, restHead, unit), out var mouth, out _)) return false;
        world = at + Vector3.Transform(mouth * scale, turn);
        return float.IsFinite(world.X) && float.IsFinite(world.Y) && float.IsFinite(world.Z);
    }

    // ---------------------------------------------------------------- the lean

    private static readonly string[] KissChain = { "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao" };
    private static readonly float[] KissMost = { 32f, 32f, 32f, 40f, 36f };   // (how far each of those may bend for it, degrees)
    private readonly int[] chain = new int[5];
    private readonly float[] used = new float[5];
    private DateTime farLogged;
    private readonly Dictionary<int, hkQsTransformf> before = new();
    private readonly HashSet<int> touched = new();
    private float firstMost = 32f;   // (how far the bottom of the back may bend: more, down on the knees)
    private float amount = 1f;   // (how much of what each joint may bend this one's given: the one who's kissed leans in less)

    /// <summary>Why the last lean came to nothing.</summary>
    internal string Miss { get; private set; } = "";

    /// <summary>One body leant in till its mouth is on a spot: the back, the neck and the head each bent a share of the way
    /// (none past what it may), the head turned to face the skin. A lick is leant by LickLean. False: not posed at all, or too
    /// far off to lean to.</summary>
    internal bool To(nint actor, Lean lean) {
        var (w, legs) = (lean.W, lean.Legs);
        if(Seated(actor)) legs = false;   // (sat down: only the upper body leans to it)
        using var timing = time("kiss: lean");
        var leanPhase = time("lean: 1 before");
        var pose = Pose(actor, out _);
        Miss = "";
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) { Miss = "not posed"; return false; }
        var toMine = Quaternion.Inverse(rootTurn);
        var goal = Vector3.Transform(lean.At - rootAt, toMine) / rootScale;   // (the spot, in this one's own axes)
        var facing = lean.Facing == Vector3.Zero ? Vector3.Zero : Vector3.Transform(lean.Facing, toMine);
        if(!float.IsFinite(goal.X) || !float.IsFinite(goal.Y) || !float.IsFinite(goal.Z)) { Miss = "the spot not finite"; return false; }
        amount = Math.Clamp(lean.Amount, 0f, 1f);

        var body = HandBody(actor);
        BoneIndex(body, pose, "j_kao");   // (first: a new skeleton forgets what was written on the old one)
        for(var j = 0; j < KissChain.Length; j++) {
            chain[j] = BoneIndex(body, pose, KissChain[j]);
            if(chain[j] < 0) { Miss = "no " + KissChain[j]; return false; }
            used[j] = 0f;
        }
        var head = chain[^1];
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(count <= 0 || count > 4096 || head >= count) { Miss = "bad bone count"; return false; }
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) { Miss = "no body size"; return false; }
        var restHead = RestTransform(pose, head).Turn;
        var lips = LipsOf(actor, pose, head, restHead, unit);

        // (what the game had - for whatever's been posed already this frame: before that)
        var askLegs = (legs || crouching.Level(actor) > 0.001f) && !people.Carried(actor);
        before.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) { Miss = "a bone not readable"; return false; }
            before[i] = askLegs ? StanceReach.StartBone(body, i, bone) : StartOf(body, i, *bone);
        }
        touched.Clear();
        // (the arms: as they were held before any of it - turned back to that after, not swung along with the back)
        int armLeft = BoneIndex(body, pose, "j_ude_a_l"), armRight = BoneIndex(body, pose, "j_ude_a_r");
        Quaternion armLeftWas = default, armRightWas = default;
        var hasLeft = armLeft >= 0 && armLeft < count && Read(pose, armLeft, out _, out armLeftWas);
        var hasRight = armRight >= 0 && armRight < count && Read(pose, armRight, out _, out armRightWas);
        // (a hand that holds something: it stays on it - where its palm is now, and how the hand's turned, kept for after)
        var holds = people.Hands(actor);
        Span<bool> holding = stackalloc bool[2];
        Span<Vector3> palmWas = stackalloc Vector3[2];
        Span<Quaternion> handWas = stackalloc Quaternion[2];
        Span<int> handBone = stackalloc int[2], foreBone = stackalloc int[2];
        for(var side = 0; side < 2; side++) {
            var n = SideName[side];
            handBone[side] = BoneIndex(body, pose, "j_te_" + n);
            foreBone[side] = BoneIndex(body, pose, "j_ude_b_" + n);
            holding[side] = holds != null && side < holds.Length && holds[side] is { Releasing: false, Leash: false, Away: false } && handBone[side] >= 0 && foreBone[side] >= 0 &&
                handBone[side] < count && foreBone[side] < count && PalmOf(body, pose, side, out _, out _, out palmWas[side]) && Read(pose, handBone[side], out _, out handWas[side]);
            // (where the hand wanted to be, not where the arm got it to: from the lean, a spot that was out of reach standing
            // up is reached - and a body that crouched after the hands were worked out is followed)
            if(holding[side] && holds![side] is { } held && held.Arm.TargetFrame == renderFrame) {
                var to = Vector3.Transform(held.Arm.TargetWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                // (eased in with the lean, and out with it: all at once, the hand snapped as a kiss began and ended)
                if(float.IsFinite(to.X) && float.IsFinite(to.Y) && float.IsFinite(to.Z)) palmWas[side] = Vector3.Lerp(palmWas[side], to, Math.Clamp(w, 0f, 1f));
            }
        }

        leanPhase.Dispose();
        leanPhase = time("lean: 2 legs");
        // the legs first: stepped in, knees bent - or down on both knees, sat back as far as the spot's low (KissLegs.cs);
        // not for someone carried or carrying (their body's somewhere else already)
        firstMost = KissMost[0];
        var onLegs = false;
        var armsKissHang = 1f;   // (folded forward by hand: the arms go with the body, by that much)
        var lickReach = 1f;      // (a lick: how far the back's reach for her has eased in yet - LickLean)
        var hipsToGo = Vector3.Zero;   // (a lick: how far the hips have still to go to where the legs are taking them)
        // (down by hand - the crouch key: those legs, whatever the spot - nothing's worked out for the kiss)
        if(askLegs) {
            // (out of reach whatever the legs do - they go up and down only: nothing of theirs touched, and the lean alone
            // goes as far as a lean does)
            var legsGoal = lean.LegsAt is { } legsAt ? Vector3.Transform(legsAt - rootAt, toMine) / rootScale : goal;
            onLegs = limbs.Legs(actor, body, pose, count, unit, lips, legsGoal, facing, lean, touched, out armsKissHang);
            // (down on the knees the bottom of the back may bend further - that much more as they get down, not all at once)
            var down = scene.Stances.Of(actor);
            if(down != null) firstMost = KissMost[0] + 13f * down.KneelShown * SmoothStep(Math.Clamp(down.W, 0f, 1f));
            // (a lick: its shape no further on than the hips have got down to the knees - not the face up into nothing, half
            // stood, while they get there; on the way out the lick's own ease takes it off as ever)
            // A shared kiss can take the taller one down just partway. Let the lean follow the squat too.
            var squat = lean.Shared.Posture is { Drop: > 0f };
            var followHips = lean.Lick || lean.Paced || squat || lean.Shared.Posture is { Sit: not null };
            if(followHips && down != null && down.To.Kneel) {
                var gotDown = down.KneelShown * SmoothStep(Math.Clamp(down.W, 0f, 1f));
                w = MathF.Min(w, gotDown);
                // (...and its reach for her none of it till 70% of the way down, all of it once there)
                if(lean.Lick) lickReach = Math.Clamp((gotDown - 0.7f) / 0.3f, 0f, 1f);
            } else if(squat && down != null) w = float.Lerp(w, MathF.Min(w, SmoothStep(down.W)), lean.Blend);
            if(lean.Lick && down != null) lickReach = limbs.EaseLick(down, lean.Fresh, lickReach);
            // (reach from where the hips will be once they're down, so the back and neck
            // don't bend further to make up for hips still sinking, then give it back as they land)
            if(followHips && down != null && down.DoneFrame == renderFrame) hipsToGo = down.HipsToGo;
            if(squat) hipsToGo *= lean.Blend;
        }
        if(!KissMouth(pose, head, restHead, lips, out var from, out _)) { Miss = "no mouth"; if(onLegs) limbs.Done(actor, body, pose, count, before, touched); return false; }
        // (too far to lean to: left alone - never bent double at something out of reach)
        // (with the legs in it, they've been worked out to reach: the lean's on from the start - it doesn't wait till the body's got near)
        if(!onLegs && Vector3.Distance(from, goal) > 0.75f * unit) {
            Miss = LoggingOn ? $"too far: {Vector3.Distance(from, goal) / unit:0.00} of a body away (0.75 at most), legs {legs}" : "too far";
            if(LoggingOn && (DateTime.UtcNow - farLogged).TotalSeconds > 1) { farLogged = DateTime.UtcNow; Log.Trace("kiss", $"too far to lean to: {Vector3.Distance(from, goal) / unit:0.00} of a body away (0.75 at most), legs {legs}"); }
            return false;
        }
        leanPhase.Dispose();
        leanPhase = time("lean: 3 reach, head");
        var aim = Vector3.Lerp(from, goal - hipsToGo - facing * (0.003f * unit), w);   // (the lips on the skin, pressed in a hair - eased there)

        // (a lick, Oral.cs: a lean of its own instead)
        var lick = lean.Lick;
        if(lick) LickLean(actor, body, pose, head, restHead, lips, aim, w, Vector3.Transform(lean.Nod, toMine) / rootScale, lean.Sway, lickReach);
        if(!lick) for(var pass = 0; pass < 4; pass++) Reach(body, pose, head, restHead, lips, aim, w, KissChain.Length, pass < 3 ? 0.4f : 1f, 0f);
        // the head turned so the mouth faces the skin - never round by more than 35 degrees - then the back and the
        // neck take the lips back onto the spot
        if(!lick && KissMouth(pose, head, restHead, lips, out _, out var looks) && Read(pose, head, out var headPivot, out _)) {
            var turn = Quaternion.Identity;
            if(facing != Vector3.Zero) {
                var onto = -Vector3.Normalize(facing);
                var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(looks), onto), -1f, 1f));
                const float most = 35f * MathF.PI / 180f;
                if(angle > 0.02f && float.IsFinite(angle)) turn = Quaternion.Slerp(Quaternion.Identity, FromTo(looks, onto), w * MathF.Min(1f, most / angle));
            }
            // the kissing itself: the head rolled side to side (and turned a little with it), nodded up and down - on
            // the spot: the lips are put back on it after
            if(lean.Tilt != Vector2.Zero) {
                var forward = SafeNormal(Vector3.Transform(looks, turn), Vector3.UnitZ);
                var right = SafeNormal(Vector3.Cross(Vector3.UnitY, forward), Vector3.UnitX);
                const float degree = MathF.PI / 180f;
                var about = Quaternion.CreateFromAxisAngle(forward, lean.Tilt.X * w * degree) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, lean.Tilt.X * 0.35f * w * degree) *
                    Quaternion.CreateFromAxisAngle(right, lean.Tilt.Y * w * degree);
                turn = Quaternion.Normalize(about * turn);
            }
            if(turn != Quaternion.Identity && float.IsFinite(turn.W) && float.IsFinite(turn.X)) {
                RotateSubtree(body, pose, head, headPivot, turn, touched);
                for(var pass = 0; pass < 3; pass++) Reach(body, pose, head, restHead, lips, aim, w, KissChain.Length - 1, pass < 2 ? 0.5f : 1f, AfterTurn);
                if(lean.Blend > 0f && KissMouth(pose, head, restHead, lips, out var after, out _))
                    Meet(body, pose, after, aim, w, lean.Blend);
            }
        }
        leanPhase.Dispose();
        leanPhase = time("lean: 4 rock, arms");
        // (a bob: all of the above for the middle of it, the face down the shaft - then the body rocked for where it is now)
        if(!lick && lean.Stroke != Vector3.Zero) BobRock(body, pose, head, restHead, lips, Vector3.Transform(lean.Stroke, toMine) / rootScale * w);

        if(hasLeft && !holding[0] && Read(pose, armLeft, out var leftAt, out var leftNow)) RotateSubtree(body, pose, armLeft, leftAt, Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(armLeftWas * Quaternion.Inverse(leftNow)), armsKissHang), touched);
        if(hasRight && !holding[1] && Read(pose, armRight, out var rightAt, out var rightNow)) RotateSubtree(body, pose, armRight, rightAt, Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(armRightWas * Quaternion.Inverse(rightNow)), armsKissHang), touched);
        // (the holding hands: the body's leant away from under them - each arm bent and swung to put its palm back where it
        // was, the hand turned back as it was, the palm put back once more)
        for(var side = 0; side < 2; side++) {
            var upper = side == 0 ? armLeft : armRight;
            if(!holding[side] || upper < 0 || upper >= count) continue;
            limbs.PalmBack(pose, body, touched, upper, foreBone[side], handBone[side], side, palmWas[side]);
            if(Read(pose, handBone[side], out var wristNow, out var handNow)) {
                var back = Quaternion.Normalize(handWas[side] * Quaternion.Inverse(handNow));
                if(float.IsFinite(back.W) && float.IsFinite(back.X)) RotateSubtree(body, pose, handBone[side], wristNow, back, touched);
            }
            limbs.PalmBack(pose, body, touched, upper, foreBone[side], handBone[side], side, palmWas[side]);
        }
        leanPhase.Dispose();
        leanPhase = time("lean: 5 done");
        limbs.Done(actor, body, pose, count, before, touched);
        leanPhase.Dispose();
        return true;
    }

    /// <summary>Where the lips are as the head is now, and which way the face looks.</summary>
    internal static bool KissMouth(hkaPose* pose, int head, Quaternion restHead, Vector3 lips, out Vector3 at, out Vector3 looks) {
        at = looks = default;
        if(!Read(pose, head, out var headAt, out var headTurn)) return false;
        var turned = Quaternion.Normalize(headTurn * Quaternion.Inverse(restHead));
        at = headAt + Vector3.Transform(lips, turned);
        looks = Vector3.Transform(Vector3.UnitZ, turned);
        return float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z);
    }

    private const float AfterTurn = 10f;   // (degrees the back and neck have in reserve to put the lips back after the head turns)

    private float Room(int j, float w, float extra, ReadOnlySpan<float> most = default) =>
        ((!most.IsEmpty ? most[j] : j == 0 ? firstMost : KissMost[j]) + extra) * amount * w * MathF.PI / 180f - used[j];

    /// <summary>One pass up the back to the head: each joint turned a share of what would put the lips on the spot -
    /// as far as it's still got room to bend (<paramref name="most"/>: how far each may, degrees - else as a kiss has it).</summary>
    private void Reach(Body body, hkaPose* pose, int head, Quaternion restHead, Vector3 lips, Vector3 aim, float w, int joints, float share, float extra, ReadOnlySpan<float> most = default) {
        for(var j = 0; j < joints; j++) {
            if(!Read(pose, chain[j], out var pivot, out _) || !KissMouth(pose, head, restHead, lips, out var mouth, out _)) return;
            Vector3 a = mouth - pivot, b = aim - pivot;
            if(a.LengthSquared() < 1e-8f || b.LengthSquared() < 1e-8f) continue;
            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f));
            var step = MathF.Min(angle * share, Room(j, w, extra, most));
            if(!(step > 0.0005f) || !float.IsFinite(angle) || angle < 1e-5f) continue;
            var turn = Quaternion.Slerp(Quaternion.Identity, FromTo(a, b), step / angle);
            if(!float.IsFinite(turn.W) || !float.IsFinite(turn.X)) continue;
            RotateSubtree(body, pose, chain[j], pivot, turn, touched);
            used[j] += step;
        }
    }

    // Turning the face can leave the mouth short along the neck. Use the bend left there
    // to set the distance from the waist, then swing from the waist to meet the other mouth.
    private void Meet(Body body, hkaPose* pose, Vector3 mouth, Vector3 aim, float w, float blend) {
        if(!Read(pose, chain[0], out var low, out _) || !Read(pose, chain[3], out var neck, out _) ||
           !TwoBone.InPlane(low, neck, mouth, aim, out var bend, out _)) return;
        Quaternion Within(Quaternion turn, int j) {
            var room = Room(j, w, AfterTurn);
            var angle = 2f * MathF.Acos(Math.Min(MathF.Abs(turn.W), 1f));
            if(!(room > 0f && angle > .0005f)) return Quaternion.Identity;
            return Quaternion.Slerp(Quaternion.Identity, turn, MathF.Min(w, room / angle) * blend);
        }
        bend = Within(bend, 3);
        RotateSubtree(body, pose, chain[3], neck, bend, touched);
        var from = neck + Vector3.Transform(mouth - neck, bend);
        var swing = Within(TwoBone.Between(from - low, aim - low), 0);
        RotateSubtree(body, pose, chain[0], low, swing, touched);
    }

    private const float KissLickNodMost = 15f;                  // (a lick's nod: the neck's and the head's turn for it at most, degrees, each)
    private const float KissBobBendShare = 0.5f, KissBobBendMost = 12f;   // (a bob: how much of the bend a straight line needs the top of the back takes, and at most either way of the middle, degrees)
    private const float KissBobKnee = 0.04f;   // (...how near all the way straight (m short of it) it starts easing toward straight instead)

    /// <summary>A bob's stroke (To, after the lips are on its middle): the body rocked forward or back from the bottom
    /// of the back, and the top of the back bent a little with it, till the lips have moved <paramref name="by"/> (this
    /// one's own axes) - in a straight line, the head turned back each time as it was: slid along the shaft, not nodded.</summary>
    private void BobRock(Body body, hkaPose* pose, int head, Quaternion restHead, Vector3 lips, Vector3 by) {
        if(by.LengthSquared() < 1e-8f) return;
        int bottom = chain[0], top = chain[2];
        if(!Read(pose, bottom, out var low, out _) || !Read(pose, top, out var high, out _) || !Read(pose, head, out var headAt, out var headWas)) return;
        // (the head's turned back as it was after: the lips go as its pivot does - so it's the pivot that's moved by it)
        var target = headAt + by;
        // (a turn at the bottom of the back alone swings the head round it - on an arc, off the line: the top of the back
        // bent first, as much as puts the head as far from the bottom as the spot is, then the bottom turned to it)
        // (bent about the body's own left - hip to hip: forward and back only, never sideways, and the same way round
        // through straight; the bend as an angle all the way round it: under 180 curled forward, over it arched back)
        if(!Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var hipLeft, out _) || !Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var hipRight, out _)) return;
        var axis = -SafeNormal(hipLeft - hipRight, Vector3.UnitX);
        Vector3 down = low - high, up = headAt - high;
        down -= axis * Vector3.Dot(down, axis);
        up -= axis * Vector3.Dot(up, axis);
        float lower = down.Length(), upper = up.Length();
        if(lower < 1e-3f || upper < 1e-3f) return;
        var now = MathF.Atan2(Vector3.Dot(axis, Vector3.Cross(down, up)), Vector3.Dot(down, up));
        if(now < 0f) now += 2f * MathF.PI;
        var toTarget = target - low;
        toTarget -= axis * Vector3.Dot(toTarget, axis);
        var toHead = headAt - low;
        toHead -= axis * Vector3.Dot(toHead, axis);
        // (how far open the back is for a reach - near all the way straight, eased toward it and never quite: the last of
        // straightening takes a big turn for a little reach, which jumped with every wobble at the deep end of a stroke)
        float longest = lower + upper, shortest = MathF.Abs(lower - upper), knee = MathF.Min(KissBobKnee, 0.25f * longest);
        float OpenFor(float reach) {
            if(reach > longest - knee) reach = longest - knee * MathF.Exp(-(reach - (longest - knee)) / knee);
            reach = MathF.Max(reach, shortest);
            return MathF.Acos(Math.Clamp((lower * lower + upper * upper - reach * reach) / (2f * lower * upper), -1f, 1f));
        }
        // (opened by as much more as the spot's further off than the head is now - none in the bob's middle; arched back: the
        // other way round)
        var want = OpenFor(toTarget.Length()) - OpenFor(toHead.Length());
        if(now > MathF.PI) want = -want;
        // (...only a share of it, smoothly through the stroke, and never more than a little either way of how the lean left
        // it: the back not curled and arched for it - what's left, the shaft bends to)
        var change = Math.Clamp(want * KissBobBendShare, -KissBobBendMost * MathF.PI / 180f, KissBobBendMost * MathF.PI / 180f);
        if(MathF.Abs(change) > 1e-5f && float.IsFinite(change)) {
            var bend = Quaternion.CreateFromAxisAngle(axis, change);
            if(float.IsFinite(bend.W) && float.IsFinite(bend.X)) RotateSubtree(body, pose, top, high, bend, touched);
        }
        if(!Read(pose, head, out headAt, out _)) return;
        Vector3 from = headAt - low, to = target - low;
        if(from.LengthSquared() > 1e-6f && to.LengthSquared() > 1e-6f) {
            var swing = FromTo(from, to);
            if(float.IsFinite(swing.W) && float.IsFinite(swing.X)) RotateSubtree(body, pose, bottom, low, swing, touched);
        }
        if(!Read(pose, head, out headAt, out var headNow)) return;
        var back = Quaternion.Normalize(headWas * Quaternion.Inverse(headNow));
        if(float.IsFinite(back.W) && float.IsFinite(back.X)) RotateSubtree(body, pose, head, headAt, back, touched);
    }

    /// <summary>How far a turn is pitched about an axis (radians, the twist part of it: a positive one as
    /// CreateFromAxisAngle(axis, +) turns).</summary>
    internal static float PitchAbout(Quaternion q, Vector3 axis) {
        if(q.W < 0f) q = Quaternion.Negate(q);
        return 2f * MathF.Atan2(q.X * axis.X + q.Y * axis.Y + q.Z * axis.Z, q.W);
    }

    /// <summary>A lick's lean (a <see cref="Lean.Lick"/>): the body put in the lick's shape - the back bowed forward,
    /// the neck and the head bent back - then the back alone, a little either way of that, puts the lips on the spot; last
    /// the lick itself: the neck and the head nodded, the lips slid by <paramref name="nod"/> (this one's own axes) along
    /// her skin, kept as far off it as the spot is - the body rocked a little under it by <paramref name="sway"/> (degrees).
    /// <paramref name="reach"/>: how far the back's reach for the spot has eased in yet (0..1 - none till they're nearly
    /// down on their knees).</summary>
    private void LickLean(nint actor, Body body, hkaPose* pose, int head, Quaternion restHead, Vector3 lips, Vector3 aim, float w, Vector3 nod, float sway, float reach) {
        const float deg = MathF.PI / 180f;
        // (pitched about the body's own left - hip to hip: not turned or rolled with it; a positive turn tips the top of the
        // body toward its front, as the legs' hinge does)
        if(!Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var hipLeft, out _) || !Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var hipRight, out _)) return;
        var left = SafeNormal(hipLeft - hipRight, Vector3.UnitX);
        // the shape: each joint pitched to it against its rest - whatever the animation had pitched it (an idle tips the neck
        // forward) undone as far as the lick's on; its roll and turn left as they are. Pitched now: the joint's turn against
        // what it'd be at its rest under its parent as that is now (model space: joint · rest⁻¹ · parent⁻¹), its twist about
        // the body's left. The hips' share less what the legs' hinge has tipped them already (that's eased in by itself)
        var hinged = scene.Stances.Of(actor) is { } down && down.DoneFrame == renderFrame ? down.HingeDone / deg : 0f;
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        for(var j = 0; j < KissChain.Length; j++) {
            var index = chain[j];
            if(index < 0 || index >= parents.Length || index >= reference.Length || parents[index] < 0) continue;
            if(!Read(pose, index, out var pivot, out var jointTurn) || !Read(pose, parents[index], out _, out var parentTurn)) continue;
            var restLocal = reference[index].Rotation;
            var off = Quaternion.Normalize(jointTurn * Quaternion.Inverse(new Quaternion(restLocal.X, restLocal.Y, restLocal.Z, restLocal.W)) * Quaternion.Inverse(parentTurn));
            var now = PitchAbout(off, left) / deg;
            if(!float.IsFinite(now)) now = 0f;
            var by = (KissLickAngles[j] - now) * w;
            // (the hinge counts toward a forward bow - never bent back past the animation's for it)
            if(j == 0 && by > 0f) by = MathF.Max(by - hinged, 0f);
            if(MathF.Abs(by) < 0.01f) continue;
            var turn = Quaternion.CreateFromAxisAngle(left, by * deg);
            if(float.IsFinite(turn.W) && float.IsFinite(turn.X)) RotateSubtree(body, pose, index, pivot, turn, touched);
        }
        // the lips onto the spot: the back alone, each joint at most the slack off its shape (used: none of it yet) -
        // the bottom of it first, the face kept up. Getting down: none of it till
        // nearly there, then eased in - the lips taken from where the shape has them toward the spot by reach, not
        // lunged at her as far as the slack lets (the body goes down in its shape, not tipped over at her from half stood)
        var to = KissMouth(pose, head, restHead, lips, out var shaped, out _) ? Vector3.Lerp(shaped, aim, Math.Clamp(reach, 0f, 1f)) : aim;
        for(var pass = 0; pass < 4; pass++) Reach(body, pose, head, restHead, lips, to, w, 1, pass < 3 ? 0.5f : 1f, 0f, KissLickSlack);
        for(var pass = 0; pass < 3; pass++) Reach(body, pose, head, restHead, lips, to, w, 3, pass < 2 ? 0.5f : 1f, 0f, KissLickSlack);
        // a little of the lick in the body, as the reference rocks: the bottom of the back tipped back toward the top of each
        // lick and in toward the bottom of it, the middle and the top of the back half that each the other way - the chest
        // moved, not tipped; the lips a little off her at the top, a little in at the bottom. Getting down: none of it yet
        var rock = sway * w * Math.Clamp(reach, 0f, 1f);
        if(MathF.Abs(rock) > 0.001f)
            for(var j = 0; j < 3; j++) {
                if(chain[j] < 0 || !Read(pose, chain[j], out var rockAt, out _)) continue;
                var turn = Quaternion.CreateFromAxisAngle(left, (j == 0 ? -rock : 0.5f * rock) * deg);
                if(float.IsFinite(turn.W) && float.IsFinite(turn.X)) RotateSubtree(body, pose, chain[j], rockAt, turn, touched);
            }
        // the lick: the neck and the head pitched about the head's own left-right, together - as near as two turns can get
        // the lips slid up her or down by the nod and nowhere else (not into her, not off her, not across her: least squares
        // over all three ways, exact while her up lies in the plane they nod in - square on to her - and less far, never
        // wild, as she's turned from it); then once more for what's left. The head may turn against the neck: the head
        // turning as the lips slide over her. The back holds as rocked under it
        if(nod == Vector3.Zero || !Read(pose, head, out _, out var headTurn) || !KissMouth(pose, head, restHead, lips, out var start, out _)) return;
        var axis = SafeNormal(Vector3.Transform(Vector3.UnitX, Quaternion.Normalize(headTurn * Quaternion.Inverse(restHead))), Vector3.UnitX);
        var wanted = nod * w;
        const float most = KissLickNodMost * deg;
        float neckDone = 0f, headDone = 0f;   // (the two passes' together: never past what each may)
        for(var pass = 0; pass < 2; pass++) {
            if(!Read(pose, chain[3], out var neckAt, out _) || !Read(pose, head, out var headAt, out _) || !KissMouth(pose, head, restHead, lips, out var mouth, out _)) return;
            // (where a positive turn of each moves the lips - as far as they are from its joint; and how far they've still to go)
            Vector3 byNeck = Vector3.Cross(axis, mouth - neckAt), byHead = Vector3.Cross(axis, mouth - headAt);
            var toGo = wanted - (mouth - start);
            // (JᵀJ θ = Jᵀ r, a hair added down its middle - never singular, whichever way she's turned)
            float n11 = Vector3.Dot(byNeck, byNeck), n12 = Vector3.Dot(byNeck, byHead), n22 = Vector3.Dot(byHead, byHead);
            var ridge = 1e-4f * (n11 + n22) + 1e-12f;
            n11 += ridge; n22 += ridge;
            float g1 = Vector3.Dot(byNeck, toGo), g2 = Vector3.Dot(byHead, toGo);
            var det = n11 * n22 - n12 * n12;
            var neck = (g1 * n22 - n12 * g2) / det;
            var turnHead = (n11 * g2 - n12 * g1) / det;
            if(!float.IsFinite(neck) || !float.IsFinite(turnHead)) return;
            // (more than either may: both cut down together, as far as fits - the lips slide less far, the same way)
            var fits = 1f;
            if(MathF.Abs(neck) > 1e-7f) fits = MathF.Min(fits, ((neck > 0f ? most : -most) - neckDone) / neck);
            if(MathF.Abs(turnHead) > 1e-7f) fits = MathF.Min(fits, ((turnHead > 0f ? most : -most) - headDone) / turnHead);
            fits = Math.Clamp(fits, 0f, 1f);
            neck *= fits;
            turnHead *= fits;
            neck = Math.Clamp(neckDone + neck, -most, most) - neckDone;
            turnHead = Math.Clamp(headDone + turnHead, -most, most) - headDone;
            neckDone += neck;
            headDone += turnHead;
            var turn = Quaternion.CreateFromAxisAngle(axis, neck);
            if(MathF.Abs(neck) > 1e-6f && float.IsFinite(turn.W) && float.IsFinite(turn.X)) RotateSubtree(body, pose, chain[3], neckAt, turn, touched);
            turn = Quaternion.CreateFromAxisAngle(axis, turnHead);
            if(MathF.Abs(turnHead) > 1e-6f && float.IsFinite(turn.W) && float.IsFinite(turn.X) && Read(pose, head, out var headNow, out _)) RotateSubtree(body, pose, head, headNow, turn, touched);
        }
    }
}
