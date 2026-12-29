using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using ApeReach = Ape.Posing.BodyReach;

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
    /// <param name="Carried">They're carried, or carry somebody: their body's somewhere else already.</param>
    internal readonly record struct People(Func<nint, Vector3> LipsClicked, Func<nint, bool> Carried);

    /// <param name="Legs">The legs put where the spot wants them. False: they don't help.</param>
    /// <param name="Bow">The back bowed to what their hands hold, as much of it as goes with the lips.</param>
    /// <param name="Turn">...and turned after it, their arms along. The hands themselves are put on once the mouths are done. False: neither.</param>
    /// <param name="Done">What's been turned is kept track of.</param>
    /// <param name="EaseLick">How far the back reaches as the knees come down.</param>
    internal readonly record struct Limbs(LegsFor Legs, ForHands Bow, ForHands Turn, Posed Done, Func<KissStance, bool, float, float> EaseLick);
    /// <param name="hang">How much of an arm's hang is given back to it after: less, folded forward by hand.</param>
    internal delegate bool LegsFor(nint actor, Body body, hkaPose* pose, int count, float unit, Vector3 lips, Vector3 goal, Vector3 facing, Lean lean, HashSet<int> touched, out float hang);
    /// <param name="headWas">How the head was turned before the legs.</param>
    internal delegate bool ForHands(nint actor, Body body, hkaPose* pose, Quaternion headWas, HashSet<int> touched);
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
    internal static bool Seated(nint actor) => SeatedByGame(actor) || TableSeats.Has(actor);   // (at a table of ours: CardTablesBody.cs)

    /// <summary>...as the game has it, not at a table of ours.</summary>
    internal static unsafe bool SeatedByGame(nint actor) => actor != 0 && ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->Mode == FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.InPositionLoop;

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
    private MotionTransform[] model = [];
    private DateTime farLogged;
    private readonly Dictionary<int, hkQsTransformf> before = new();
    private readonly HashSet<int> touched = new();

    // (the frame each one was last leant in, how far, whether the hips go down to a kneel; and what's left of a lean from before they did)
    private readonly Dictionary<nint, (int Frame, float W, bool Kneel, float Left)> leantIn = ByAddress.Map<(int Frame, float W, bool Kneel, float Left)>();
    private const float LeanLeaves = 0.4f;   // (s for all of one to come off while the hips get down)

    /// <summary>Their body's leant for a mouth, since the frame before at least.</summary>
    internal bool Has(nint who) => leantIn.TryGetValue(who, out var last) && last.Frame >= renderFrame - 1;
    internal bool Any => leantIn.Count > 0;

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

        var body = HandBody(actor);
        foreach(var bone in KissChain) if(BoneIndex(body, pose, bone) < 0) { Miss = "no " + bone; return false; }
        var head = BoneIndex(body, pose, "j_kao");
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
        var hasHead = Read(pose, head, out _, out var headWas);

        leanPhase.Dispose();
        leanPhase = time("lean: 2 legs");
        // the legs first: stepped in, knees bent - or down on both knees, sat back as far as the spot's low (KissLegs.cs);
        // not for someone carried or carrying (their body's somewhere else already)
        var firstMost = KissMost[0];   // (how far the bottom of the back may bend: more, down on the knees)
        var onLegs = false;
        var armsKissHang = 1f;   // (folded forward by hand: the arms go with the body, by that much)
        var lickReach = 1f;      // (a lick: how far the back's reach for her has eased in yet - LickLean)
        var hipsToGo = Vector3.Zero;   // (a lick: how far the hips have still to go to where the legs are taking them)
        var (kneels, left) = (false, 0f);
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
                // (leant already as they turn from their feet to their knees - still going up or down for a hand's hold: that comes off as the
                // hips go, it doesn't end with a jerk of the head)
                kneels = true;
                if(leantIn.TryGetValue(actor, out var last) && last.Frame >= renderFrame - 1)
                    left = !last.Kneel ? last.W : last.Frame == renderFrame ? last.Left : MathF.Max(0f, last.Left - lastDt / LeanLeaves);
                w = MathF.Min(w, MathF.Max(gotDown, left));
                // (...and its reach for her none of it till 70% of the way down, all of it once there)
                if(lean.Lick) lickReach = Math.Clamp((gotDown - 0.7f) / 0.3f, 0f, 1f);
                if(lean.Lick && left > 0f) lickReach = MathF.Max(lickReach, down.LickReach - lastDt / LeanLeaves);
            } else if(squat && down != null) w = float.Lerp(w, MathF.Min(w, SmoothStep(down.W)), lean.Blend);
            if(lean.Lick && down != null) lickReach = limbs.EaseLick(down, lean.Fresh, lickReach);
            // (reach from where the hips will be once they're down, so the back and neck
            // don't bend further to make up for hips still sinking, then give it back as they land)
            if(followHips && down != null && down.DoneFrame == renderFrame) hipsToGo = down.HipsToGo;
            if(squat) hipsToGo *= lean.Blend;
        }
        // (what their hands hold: the back goes some of the way to it before the lips, which come last - they're the ones that must be there)
        if(hasHead) {
            limbs.Bow(actor, body, pose, headWas, touched);
            Quaternion leftBowed = default, rightBowed = default;
            if(hasLeft) Read(pose, armLeft, out _, out leftBowed);
            if(hasRight) Read(pose, armRight, out _, out rightBowed);
            if(limbs.Turn(actor, body, pose, headWas, touched)) {
                if(hasLeft && Read(pose, armLeft, out _, out var turned)) armLeftWas = Quaternion.Normalize(turned * Quaternion.Inverse(leftBowed) * armLeftWas);
                if(hasRight && Read(pose, armRight, out _, out turned)) armRightWas = Quaternion.Normalize(turned * Quaternion.Inverse(rightBowed) * armRightWas);
            }
        }
        if(!KissMouth(pose, head, restHead, lips, out var from, out _)) { Miss = "no mouth"; if(touched.Count > 0) limbs.Done(actor, body, pose, count, before, touched); return false; }
        // (too far to lean to: left alone - never bent double at something out of reach)
        // (with the legs in it, they've been worked out to reach: the lean's on from the start - it doesn't wait till the body's got near)
        if(!onLegs && Vector3.Distance(from, goal) > 0.75f * unit) {
            Miss = LoggingOn ? $"too far: {Vector3.Distance(from, goal) / unit:0.00} of a body away (0.75 at most), legs {legs}" : "too far";
            if(LoggingOn && (DateTime.UtcNow - farLogged).TotalSeconds > 1) { farLogged = DateTime.UtcNow; Log.Trace("kiss", $"too far to lean to: {Vector3.Distance(from, goal) / unit:0.00} of a body away (0.75 at most), legs {legs}"); }
            if(touched.Count > 0) limbs.Done(actor, body, pose, count, before, touched);
            return false;
        }
        leanPhase.Dispose();
        leanPhase = time("lean: 3 reach, head");
        goal -= hipsToGo + facing * (0.003f * unit);   // (the lips on the skin, pressed in a hair)
        // (how much of what each joint may bend this one's given: the one who's kissed leans in less)
        var bend = Math.Clamp(lean.Amount, 0f, 1f) * w;
        var lipsOff = Vector3.Transform(lips, Quaternion.Inverse(restHead));   // (in the head joint's own axes)
        // (a lick, Oral.cs: a lean of its own instead)
        if(lean.Lick) LickLean(actor, body, pose, head, restHead, lips, unit, new(ReachPoint.HeadPoint, Vector3.Lerp(from, goal, w), lipsOff) { Weight = Math.Clamp(lickReach, 0f, 1f), Bow = 0f }, w, bend,
            Vector3.Transform(lean.Nod, toMine) / rootScale, lean.Sway);
        else {
            // The head's turned so the mouth faces the skin, then the back and the neck take the lips back onto the spot. The kissing
            // itself, on it: rolled side to side (and turned a little with it), nodded up and down.
            Span<BackJoint> joints = stackalloc BackJoint[ApeReach.BackMoves];
            for(var j = 0; j < joints.Length; j++) joints[j] = new((j == 0 ? firstMost : KissMost[j]) * Degree * bend, Extra: AfterTurn * Degree * bend);
            joints[^1] = joints[^1] with { Extra = HeadRound * Degree };
            Bend(body, pose, unit, new(ReachPoint.HeadPoint, goal, lipsOff, -facing) {
                Weight = Math.Clamp(w, 0f, 1f), Tilt = new Vector3(lean.Tilt.X * .35f, lean.Tilt.Y, lean.Tilt.X) * (w * Degree), Meet = lean.Blend, Bow = 0f
            }, joints);
        }
        leanPhase.Dispose();
        leanPhase = time("lean: 4 rock, arms");
        // (a bob: all of the above for the middle of it, the face down the shaft - then the body rocked for where it is now: in a straight
        // line, the head turned back as it was - slid along the shaft, not nodded)
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.BackMoves];
        if(!lean.Lick && lean.Stroke != Vector3.Zero) {
            var now = StanceReach.Read(body, pose, ref model);
            now.Put(moves[..ApeReach.Rock(now.Frame(MotionTransform.Identity, unit), Vector3.Transform(lean.Stroke, toMine) / rootScale * w, KissBobBendShare, KissBobBendMost * Degree, KissBobKnee, moves)], touched);
        }
        var after = StanceReach.Read(body, pose, ref model);
        after.Put(moves[..ApeReach.RestoreArms(after.Frame(MotionTransform.Identity, unit), hasLeft ? armLeftWas : null, hasRight ? armRightWas : null, armsKissHang, moves)], touched);
        leanPhase.Dispose();
        leanPhase = time("lean: 5 done");
        limbs.Done(actor, body, pose, count, before, touched);
        ByAddress.MakeRoom(leantIn, 64, actor);
        leantIn[actor] = (renderFrame, w, kneels, left);
        body.MouthTaken = w;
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

    private const float Degree = MathF.PI / 180f;
    private const float HeadRound = 35f, AfterTurn = 10f;   // (degrees: the head turned to the skin by no more; and what the back and neck have in reserve to put the lips back after it turns)

    /// <summary>The back, the neck and the head bent for the lips, each as far as it may.</summary>
    private void Bend(Body body, hkaPose* pose, float unit, in ReachGoal goal, ReadOnlySpan<BackJoint> joints) {
        var now = StanceReach.Read(body, pose, ref model);
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.BackMoves];
        Span<ReachMiss> misses = stackalloc ReachMiss[1];
        now.Put(moves[..ApeReach.BendBack(now.Frame(MotionTransform.Identity, unit), [goal], moves, misses, joints)], touched);
    }

    private const float KissLickNodMost = 15f;                  // (a lick's nod: the neck's and the head's turn for it at most, degrees, each)
    private const float KissBobBendShare = 0.5f, KissBobBendMost = 12f;   // (a bob: how much of the bend a straight line needs the top of the back takes, and at most either way of the middle, degrees)
    private const float KissBobKnee = 0.04f;   // (...how near all the way straight (m short of it) it starts easing toward straight instead)

    /// <summary>A lick's lean (a <see cref="Lean.Lick"/>): the body put in the lick's shape - the back bowed forward,
    /// the neck and the head bent back - then the back alone, a little either way of that, puts the lips on the spot; last
    /// the lick itself: the neck and the head nodded, the lips slid by <paramref name="nod"/> (this one's own axes) along
    /// her skin, kept as far off it as the spot is - the body rocked a little under it by <paramref name="sway"/> (degrees).
    /// </summary>
    /// <param name="spot">The lips' spot. Its weight: how far the back's reach for it has eased in yet - none till they're nearly down on their
    /// knees: the body goes down in its shape, not tipped over at her from half stood.</param>
    private void LickLean(nint actor, Body body, hkaPose* pose, int head, Quaternion restHead, Vector3 lips, float unit, in ReachGoal spot, float w, float bend, Vector3 nod, float sway) {
        // (the hips' share less what the legs' hinge has tipped them already: that's eased in by itself)
        var hinged = scene.Stances.Of(actor) is { } down && down.DoneFrame == renderFrame ? down.HingeDone : 0f;
        Span<BackJoint> joints = stackalloc BackJoint[ApeReach.BackMoves];
        Span<float> shape = stackalloc float[ApeReach.BackMoves];
        for(var j = 0; j < joints.Length; j++) {
            joints[j] = new(KissLickSlack[j] * Degree * bend);
            shape[j] = KissLickAngles[j] * Degree;
        }
        var now = StanceReach.Read(body, pose, ref model);
        ApeReach.ShapeBack(now.Frame(MotionTransform.Identity, unit), shape, w, joints, hinged);
        Bend(body, pose, unit, spot, joints);
        // a little of the lick in the body, as the reference rocks: the bottom of the back tipped back toward the top of each
        // lick and in toward the bottom of it, the middle and the top of the back half that each the other way - the chest
        // moved, not tipped; the lips a little off her at the top, a little in at the bottom. Getting down: none of it yet
        var rock = sway * w * spot.Weight!.Value * Degree;
        now = StanceReach.Read(body, pose, ref model);
        Span<ReachMove> moves = stackalloc ReachMove[3];
        now.Put(moves[..ApeReach.Pitch(now.Frame(MotionTransform.Identity, unit), [-rock, .5f * rock, .5f * rock], moves)], touched);
        // the lick: the neck and the head pitched about the head's own left-right, together - the lips slid up her or down by the nod and
        // nowhere else, as near as two turns get. The back holds as rocked under it
        if(nod == Vector3.Zero || !Read(pose, head, out _, out var headTurn) || !KissMouth(pose, head, restHead, lips, out var start, out _)) return;
        now = StanceReach.Read(body, pose, ref model);
        var axis = Vector3.Transform(Vector3.UnitX, headTurn * Quaternion.Inverse(restHead));
        now.Put(moves[..ApeReach.Nod(now.Frame(MotionTransform.Identity, unit), start, start + nod * w, axis, KissLickNodMost * Degree, moves)], touched);
    }
}
