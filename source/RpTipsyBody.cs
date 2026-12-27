using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using ApeReach = Ape.Posing.BodyReach;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// A body as it stands: with a few drinks in it it sways, weaving as it walks; a hand on something, it's gone up to that and leans (SurfaceBody.cs). Both in
// one go, over whatever the game's playing, before the hands and the props are put on it, so they go along. Only how it's drawn: where someone is stays
// the game's.
/// <param name="leans">Whose hands lie on what.</param>
/// <param name="sways">Seconds, the same on every screen: everyone's sway goes by it.</param>
internal sealed partial class StandingBody(Dictionary<string, RemotePlayer> remotes, Dictionary<(nint Who, int Side), LeanHand> leans, Tipsiness tipsiness, Crouching crouching, PassedOut passedOut, Scene scene, Overlay overlay, StandingBody.Around around, Func<double> sways) {
    /// <summary>What it asks about somebody and doesn't know itself: who else has hold of them, what their hands and legs are at.</summary>
    internal sealed class Around {
        /// <summary>Who you are now: in GPose, who you pose as.</summary>
        internal required Func<nint> Me { get; init; }
        internal required Func<nint, RemotePlayer?> Pair { get; init; }
        /// <summary>They have you on a leash.</summary>
        internal required Func<nint, bool> Leashed { get; init; }
        /// <summary>Something else poses them. The first: legs that crouch don't count. The second: hands on them do.</summary>
        internal required Func<nint, bool, bool, bool> Busy { get; init; }
        internal required Func<nint, bool> Kissed { get; init; }
        /// <summary>Carried, or carrying.</summary>
        internal required Func<nint, bool> Carried { get; init; }
        internal required Func<nint, bool> Phones { get; init; }
        /// <summary>How much there's something at their lips.</summary>
        internal required Func<nint, float> AtLips { get; init; }
        /// <summary>A hand of yours has hold of somebody.</summary>
        internal required Func<bool> Holds { get; init; }
        /// <summary>You're looking for something to put a hand on, or were just now.</summary>
        internal required Func<bool> Looks { get; init; }
        /// <summary>The hand of yours that's slid along something this moment. -1: neither.</summary>
        internal required Func<int> Slides { get; init; }
        /// <summary>That hand's still on what it's been let go of.</summary>
        internal required Func<nint, int, bool> Lies { get; init; }
        /// <summary>A leg as it's been put by hand.</summary>
        internal required Func<nint, int, LegPose> Leg { get; init; }
        /// <summary>Yours: not any more.</summary>
        internal required Action LegsBack { get; init; }
        internal required Func<bool> LegDragged { get; init; }
        /// <summary>The legs a kiss or a crouch has them on, taken off that.</summary>
        internal required Func<nint, KissStance?> TakeStance { get; init; }
        /// <summary>How high their shoes have them, in the body's own size.</summary>
        internal required Func<nint, float> HeelsLift { get; init; }
        /// <summary>What there is of them, in the world.</summary>
        internal required Func<nint, (Vector3 A, Vector3 B, float Thick)[]> Skin { get; init; }
        /// <summary>Told once a body's posed: which bones, and how they were.</summary>
        internal required Leaning.Posed Posed { get; init; }
    }

    /// <summary>Somebody who sways, or leans: how much of them is its to move, bit by bit.</summary>
    private sealed class Swaying {
        public Tipsiness.Level Has = new(0, 0, 0);
        public float Weight, Top;                          // (Weight: the hips and the legs, where they're its to move. Top: the back, the neck, the head)
        public float Back = 1, Held;                       // (how much of the back's its to move, how far the head has to stay where it is: eased)
        public float Sat, Stands, Near;                    // (caffeine: sat down - only the legs are its to move then; the feet are down; something's at the lips. All eased)
        public readonly RpTipsyWalk Walk = new();
        public float Lids;
        public float Low;                                  // (the hips let down so far, for legs that wouldn't reach: eased)
        public bool Leant;                                 // (gone up to something a hand's on, leant to it: SurfaceBody.cs)
        public bool Leg0;                                  // (the legs' pose has been ours: put back as it was once more)
    }
    private readonly Dictionary<nint, Swaying> swaying = ByAddress.Map<Swaying>();
    private readonly Dictionary<int, hkQsTransformf> before = new();   // (one body's, while it's posed)
    private readonly HashSet<int> touched = new();
    private MotionTransform[] legModel = [];

    /// <summary>What's seen of the sway of somebody: how heavy the lids are, how much of the sway is theirs now, how much of it up the back.</summary>
    internal (float Lids, float Much, float Top) SwayOf(nint who) => swaying.TryGetValue(who, out var t) ? (t.Lids, MathF.Max(t.Weight, t.Top), t.Top) : default;

    /// <summary>(The UI, every frame, after Tipsiness) who sways by now, and who doesn't any more.</summary>
    internal void Update() {
        foreach(var who in tipsiness.Everyone) if(!swaying.ContainsKey(who)) swaying[who] = new();
        List<nint>? gone = null;
        foreach(var (who, t) in swaying) {
            // (sober again: they go on from where they were in it, till it's out of them altogether)
            t.Has = tipsiness.LevelOf(who) is { Any: true } level ? level : t.Has with { Drunk = 0, High = 0, Wired = 0 };
            if(!Presence.Has(who) || !t.Has.Any && t.Weight <= 0 && t.Top <= 0 && t.Sat <= 0 && !t.Leant) (gone ??= new()).Add(who);
        }
        if(gone != null) foreach(var who in gone) swaying.Remove(who);
    }

    /// <summary>(It failed, or you've logged out) everybody stands as the game has them.</summary>
    internal void Clear() {
        swaying.Clear();
        leanBodies.Clear();
        reached.Clear();
        level = 0;
    }

    /// <summary>(Before the hands) whoever's drunk is down first, then sways from there.</summary>
    internal void CrouchFirst() {
        foreach(var (who, t) in swaying) if((t.Has.Drunk > 0 || t.Has.High > 0 || t.Top > 0) && !On(who)) crouching.FirstIfDown(who);
    }

    /// <summary>(The bone update, before the hands.)</summary>
    internal void PoseBeforeHands() {
        LeanBodiesRead();
        // (someone leaning on something: as a drunk is posed, with no drink in it)
        foreach(var (who, body) in leanBodies) if(!swaying.ContainsKey(who) && (body.On || body.Stays || around.Pair(who) is { } pair && (pair.Standing.Stance != null || pair.Standing.Legs != null) || leans.ContainsKey((who, 0)) || leans.ContainsKey((who, 1)))) swaying[who] = new() { Weight = body.On ? 1 : 0 };
        if(swaying.Count == 0) return;
        foreach(var (who, t) in swaying) {
            if(!Presence.Has(who) || PassedOut.Is(who)) { t.Weight = t.Top = 0; continue; }
            var dt = Math.Clamp(lastDt, 0, .1f);
            // (down by hand: crouched just now, before this. Seen to early for a hand that strokes, standing up: nothing's been done to them)
            var crouched = crouching.Level(who) > .001f || crouching.SeenDown(who);
            var early = crouched && crouching.PosedEarly(who);
            if(!early) { LeanTakesLegs(who, t); LeanStep(who); crouched = crouching.Level(who) > .001f || crouching.SeenDown(who); }
            var leant = t.Leant = !early && leanBodies.TryGetValue(who, out var leaning) && leaning.On;
            var drink = t.Has.Any;
            var busy = around.Busy(who, false, false);
            // all of them: the hips and the legs too. (Someone's lips or a leash on them, a mount, a DPS that joins them, down by hand, sat
            // on a chair or the ground: the legs are those'. Hands on them, anyone's: they go along, put there after it's swayed)
            bool rides = Mounted(who), seated = Seated(who);
            var free = (leant || drink) && (!tipsiness.Still || leant) && !busy && !crouched && !rides && !seated && !around.Leashed(who) && !(tipsiness.Swims && around.Me() == who);
            // (theirs at once, where they pose the same bones)
            if(early || !TipsyLater(who) && scene.Stances.Has(who) || around.Phones(who)) (t.Weight, t.Leg0) = (0, false);
            else t.Weight = Math.Clamp(t.Weight + (free ? leant && !drink ? 8 : 1 : -1) * dt / .6f, 0, 1);
            // (sat down with too much caffeine: a knee that won't keep still - the hips stay where they're sat)
            var sits = t.Has.Wired > 0 && !tipsiness.Still && !busy && !crouched && !early && seated && !rides && !around.Leashed(who) && !scene.Stances.Has(who) && !around.Phones(who);
            t.Sat = Math.Clamp(t.Sat + (sits ? 1 : -1) * dt / .6f, 0, 1);
            t.Near += (around.AtLips(who) - t.Near) * (1 - MathF.Exp(-dt * 12));
            // the rest of them, wherever they are: the back, the neck and the head
            var had = t.Top;
            t.Top = Math.Clamp(t.Top + (drink && !tipsiness.Still ? 1 : -1) * dt / .6f, 0, 1);
            // (what of that's free to go: not a mouth with something in it, nor a chest - over to that, never at once)
            var (back, held) = TipsyFree(who);
            t.Back += Math.Clamp((back ? 1 : 0) - t.Back, -dt / .4f, dt / .4f);
            t.Held += Math.Clamp((held ? 1 : 0) - t.Held, -dt / .4f, dt / .4f);
            if(TipsyLater(who) || FarFromCamera(who)) continue;
            var legs = t.Weight > 0 || t.Sat > 0 || t.Leg0;
            if(!legs && t.Top <= 0 && had <= 0) continue;
            t.Leg0 = t.Weight > 0 || t.Sat > 0;
            if(TipsyBody(who, t, legs, early)) crouching.NotePosed(who, BodyFor(who).KissPosedFrame == renderFrame ? touched : null, early);   // (told with which bones that moved: the hands start from those as they are now)
        }
    }

    /// <summary>(The bone update, after the kisses and carries.) Whoever's in one: a little on top of that - the lips stay where they are.</summary>
    internal void PoseLate() {
        foreach(var (who, t) in swaying) {
            if(t.Top <= 0 && t.Weight <= 0 || !TipsyLater(who) || !Presence.Has(who) || FarFromCamera(who)) continue;
            TipsyBody(who, t, t.Weight > 0, true);           // (the hips on their way back to theirs)
        }
    }
    // (posed whole, later on: only then is there something to go on top of)
    private bool TipsyLater(nint who) => around.Kissed(who) || around.Carried(who);

    /// <summary>Whether their back's free to go, and whether the head has to stay where it is.</summary>
    private (bool Back, bool Held) TipsyFree(nint who) {
        if(around.Kissed(who)) return (true, true);
        if(around.Carried(who)) return (false, false);
        if(scene.Dps.Takes(who, 2)) return (true, true);
        if(scene.Mouths.By(who)) return (true, true);
        if(scene.Dps.Takes(who, DpsTits)) return (false, false);
        return (true, false);
    }

    // ---- one body posed

    /// <summary>A leg while its body's posed: its bones, how the game has it, where it's to go.</summary>
    private struct OneLeg {
        public int Thigh, Knee, Ankle;
        public Vector3 HipAt, KneeAt, FootAt;
        public Quaternion FootTurn;
        public Vector3 To, KneeWay;                        // (the foot's; which way the knee goes, crouched - none: as it's bent)
        public float Toes;                                 // (on the knees: the foot back along the floor)
        public Quaternion Heel;                            // (up over its ball)
        public readonly float Upper => Vector3.Distance(HipAt, KneeAt);
        public readonly float Lower => Vector3.Distance(KneeAt, FootAt);
    }
    /// <summary>A body while it's posed.</summary>
    private unsafe ref struct OneBody {
        public nint Who;
        public Body Body;
        public hkaPose* Pose;
        public int Count, Hara;
        public Span<int> Back;                             // (from the waist up, the neck and the head last)
        public Span<OneLeg> Legs;
        public Vector3 RootAt, Hips;
        public Quaternion RootTurn;
        public float Scale, Unit;
        public float W, V, Held;                           // (how much of the hips and the legs it has, of the back; how much the head stays where it was)
        public LeanBody? Leant;                            // (gone up to something, leant to it: SurfaceBody.cs)
        public LeanBend Lean;
        public LeanStance Stands;
        public Quaternion Faces;

        /// <summary>A leg as it's been put by hand (LegHandle.cs).</summary>
        public readonly LegPose Put(int side) => Leant?.Legs[side] ?? LegPose.None;
        /// <summary>How the foot's turned where it stands.</summary>
        public readonly Quaternion Heads(int side) => Leant == null ? Quaternion.Identity : LeanStance.Between(default, Leant.Feet[side].At, W).Turn;
        public readonly Vector3 Planted(int side) => Leant == null ? Legs[side].FootAt : LeanStance.Between(default, Leant.Feet[side].At, W).Out(Legs[side].FootAt, Leant.Base.Pivot, Unit) + Vector3.UnitY * (Leant.Feet[side].Lift * Unit * W);
    }

    /// <param name="legs">The hips and the legs too.</param>
    /// <param name="onAsIs">Posed already this frame: on from that.</param>
    private unsafe bool TipsyBody(nint who, Swaying t, bool legs, bool onAsIs) {
        Span<int> back = stackalloc int[5];
        Span<OneLeg> both = stackalloc OneLeg[2];
        both.Clear();
        var b = new OneBody { Who = who, Back = back, Legs = both };
        if(!BonesOf(ref b) || !PutBack(b, legs, onAsIs)) return false;
        touched.Clear();
        Read(b.Pose, b.Hara, out b.Hips, out _);
        Read(b.Pose, back[2], out _, out var chestTurn);
        foreach(ref var leg in both) {
            Read(b.Pose, leg.Ankle, out leg.FootAt, out leg.FootTurn);
            Read(b.Pose, leg.Knee, out leg.KneeAt, out _);
            Read(b.Pose, leg.Thigh, out leg.HipAt, out _);
        }
        var upright = Vector3.Dot(Vector3.Transform(Vector3.UnitY, Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(b.Pose, back[2])))), Vector3.UnitY);

        var now = sways();
        (b.Held, b.W, b.V) = (SmoothStep(t.Held), legs ? SmoothStep(t.Weight) : 0, SmoothStep(t.Top));
        t.Walk.Step(Math.Clamp(lastDt, .0005f, .1f), now, (uint)t.Has.Seed, t.Has.Walks ? t.Has.Drunk * b.W : 0, b.RootAt, b.RootTurn, both[0].FootAt * b.Scale, both[1].FootAt * b.Scale, b.Hips * b.Scale, upright, b.Scale * b.Unit);
        var sway = SwayNow(who, t, legs, now, out var wired);

        // the hips, and all that's on them
        b.Leant = legs && t.Leant ? leanBodies.GetValueOrDefault(who) : null;
        (b.Lean, b.Stands) = b.Leant == null ? default : (default(LeanBend).Toward(b.Leant.Bend, b.W), LeanStance.Between(default, b.Leant.Stands, b.W));
        b.Faces = b.Stands.Turn;
        if(legs) TurnBone(b, b.Hara, Quaternion.Normalize(b.Faces * LeanPart(b.Lean, 0) * Turned(sway.Pelvis, t.Walk.HipShare * b.W) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, t.Walk.Yaw * b.W) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, t.Walk.Drop * b.W)));
        var toModel = Quaternion.Inverse(b.RootTurn);
        var by = sway.Hips * (b.Unit * (t.Walk.HipShare * b.W)) + Vector3.Transform(t.Walk.Hips, toModel) * (b.W / b.Scale) + Vector3.Transform(LeanHips(b.Lean, b.Unit), b.Faces) + (b.Leant == null ? Vector3.Zero : b.Stands.Out(b.Hips, b.Leant.Base.Pivot, b.Unit) - b.Hips);
        FeetTo(b, t.Walk, toModel, by);
        if(legs && t.Has.Wired > 0 && b.Leant == null) HeelsUp(b, t, wired);
        by.Y -= LetDown(b, t, by);
        if(legs) MoveSubtree(b.Body, b.Pose, b.Hara, by, touched);
        BackUp(b, t, sway);
        // the legs, to where the feet are
        if(legs) LegsToPins(b, t.Walk.Yaw);
        // (the toes flat again under it)
        for(var side = 0; side < 2; side++) if(both[side].Heel != Quaternion.Identity && BoneIndex(b.Body, b.Pose, Jittery.BallOfFoot[side]) is >= 0 and var ball) TurnBone(b, ball, Quaternion.Inverse(both[side].Heel));
        // (not over a kiss or a carry: the arms are where those want them by now)
        if(t.Has.Wired > 0 && !TipsyLater(who)) Jittery.Arms(b.Body, b.Pose, wired, now, b.V * (1 - .7f * b.Held), touched);
        if(touched.Count > 0) around.Posed(who, b.Body, b.Pose, b.Count, before, touched);
        return true;
    }

    private static Quaternion Turned(Vector3 degrees, float much) {
        degrees *= much * MathF.PI / 180;
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees.X) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees.Z));
    }
    private unsafe void TurnBone(in OneBody b, int bone, Quaternion by) { if(Read(b.Pose, bone, out var pivot, out _) && float.IsFinite(by.W + by.X)) RotateSubtree(b.Body, b.Pose, bone, pivot, by, touched); }

    /// <summary>Its bones, its size, where it is. False: it can't be posed now.</summary>
    private static unsafe bool BonesOf(ref OneBody b) {
        var pose = b.Pose = Pose(b.Who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(b.Who, out b.RootAt, out b.RootTurn, out var rootScale)) return false;
        var body = b.Body = HandBody(b.Who);
        var count = b.Count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(count <= 0 || count > 4096) return false;
        b.Unit = KissUnit(body, pose, count);
        b.Scale = MathF.Max(rootScale.Y, .05f);
        if(!(b.Unit > 0)) return false;
        b.Hara = BoneIndex(body, pose, "n_hara");
        for(var i = 0; i < BackBones.Length; i++) b.Back[i] = BoneIndex(body, pose, BackBones[i]);
        for(var side = 0; side < 2; side++) {
            ref var leg = ref b.Legs[side];
            (leg.Thigh, leg.Knee, leg.Ankle) = (BoneIndex(body, pose, ThighBone[side]), BoneIndex(body, pose, KneeBone[side]), BoneIndex(body, pose, AnkleBone[side]));
            if(leg.Thigh < 0 || leg.Knee < 0 || leg.Ankle < 0 || leg.Thigh >= count || leg.Knee >= count || leg.Ankle >= count) return false;
        }
        foreach(var bone in b.Back) if(bone < 0 || bone >= count) return false;
        return b.Hara >= 0 && b.Hara < count;
    }
    private static readonly string[] BackBones = ["j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao"], ThighBone = ["j_asi_a_l", "j_asi_a_r"], KneeBone = ["j_asi_b_l", "j_asi_b_r"], AnkleBone = ["j_asi_d_l", "j_asi_d_r"];

    /// <summary>As the game has them this moment.</summary>
    private unsafe bool PutBack(in OneBody b, bool legs, bool onAsIs) {
        before.Clear();
        for(var i = 0; i < b.Count; i++) {
            var bone = BoneAt(b.Pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            before[i] = legs || onAsIs ? StartOf(b.Body, i, *bone) : *bone;
        }
        // (posed already this frame: on from that - what the game had stays noted under it)
        if(onAsIs) return true;
        // (only what's up from the waist: the hips and the legs aren't posed, so they're not put back either. Put back, and not noted again, they were
        // as they'd been noted once, half way down to a seat, whenever the seat had them near that)
        if(!legs) foreach(var i in Subtree(b.Body, b.Pose, b.Back[0])) if(i < b.Count) before[i] = StartOf(b.Body, i, before[i]);
        for(var i = 0; i < b.Count; i++) *BoneAt(b.Pose, i, hkaPose.PropagateOrNot.DontPropagate) = before[i];
        return true;
    }

    /// <summary>How they sway this moment, all of it; and what caffeine does on top.</summary>
    private RpTipsy.Sway SwayNow(nint who, Swaying t, bool legs, double now, out RpCaffeine.Jitters wired) {
        var sway = RpTipsy.Body(now, (uint)t.Has.Seed, t.Has.Drunk, t.Has.High);
        t.Lids = sway.Lids;
        // (too much of it: the knees give, the head drops - and up again. RpSleepy.cs)
        var fades = passedOut.Wave(who);
        if(fades > 0) {
            sway = sway with { Hips = sway.Hips - Vector3.UnitY * (.055f * fades), Waist = sway.Waist + new Vector3(5 * fades, 0, 0), Chest = sway.Chest + new Vector3(6 * fades, 0, 0), Neck = sway.Neck + new Vector3(9 * fades, 0, 0), Head = sway.Head + new Vector3(12 * fades, 0, 4 * fades) };
            t.Lids = MathF.Max(t.Lids, fades);
        }
        // (too much caffeine: on top of whatever there's to drink. RpCaffeine.cs)
        wired = tipsiness.Jitters(t.Has);
        if(t.Has.Wired > 0) {
            t.Stands += ((legs && (t.Sat > 0 || t.Walk.Now == RpTipsyWalk.Gait.Still) ? 1 : 0) - t.Stands) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 7));
            var turns = 1 - .85f * SmoothStep(t.Near);
            sway = sway with { Hips = sway.Hips + wired.Hips * t.Stands, Chest = sway.Chest + wired.Chest * turns, Neck = sway.Neck + wired.Neck * turns, Head = sway.Head + wired.Head * turns };
        }
        return sway;
    }

    /// <summary>Where the feet go: where they stand - but for a drunk's step - and as they've been put by hand.</summary>
    private unsafe void FeetTo(in OneBody b, RpTipsyWalk walk, Quaternion toModel, Vector3 by) {
        Span<Vector3> to = stackalloc Vector3[2], kneeWay = stackalloc Vector3[2];
        Span<float> toes = stackalloc float[2];
        toes.Clear();
        kneeWay.Clear();
        for(var side = 0; side < 2; side++) to[side] = b.Planted(side) + Vector3.Transform(b.Put(side).Foot + Vector3.UnitY * b.Put(side).Rises, b.Faces) * (b.Unit * b.W) + (Vector3.Transform(walk.Feet[side].Off, toModel) + Vector3.UnitY * walk.Feet[side].Lift) * (b.W / b.Scale);
        // (crouched: the knees' way; on them, the shins back along the floor)
        if(b.Lean.Down > 0 || b.Lean.Kneel > 0) {
            Span<Vector3> joints = stackalloc Vector3[2];
            var there = true;
            for(var side = 0; side < 2; side++) { there &= Read(b.Pose, b.Legs[side].Thigh, out var hip, out _); joints[side] = hip + by; }
            if(there) LeanMath.LeanLegs(b.Lean, b.Faces, b.Unit, -around.HeelsLift(b.Who), joints, to, toes, kneeWay, b.Legs[0].Upper, b.Legs[0].Lower);
        }
        for(var side = 0; side < 2; side++) (b.Legs[side].To, b.Legs[side].KneeWay, b.Legs[side].Toes, b.Legs[side].Heel) = (to[side], kneeWay[side], toes[side], Quaternion.Identity);
    }

    /// <summary>A heel that won't stay down.</summary>
    private static unsafe void HeelsUp(in OneBody b, Swaying t, in RpCaffeine.Jitters wired) {
        for(var side = 0; side < 2; side++) {
            ref var leg = ref b.Legs[side];
            leg.Heel = Jittery.HeelUp(b.Body, b.Pose, side, leg.KneeAt, leg.FootAt, b.Unit, (side == 0 ? wired.Heels.X : wired.Heels.Y) * MathF.Max(b.W, SmoothStep(t.Sat)) * t.Stands, out var up);
            leg.To += up;
        }
    }

    /// <summary>The feet never further than the legs give: how far the hips are down for it.</summary>
    private static unsafe float LetDown(in OneBody b, Swaying t, Vector3 by) {
        var (down, unit) = (0f, b.Unit);
        foreach(ref var leg in b.Legs) {
            var all = leg.Upper + leg.Lower;
            if(!Read(b.Pose, leg.Thigh, out var hip, out _)) continue;
            hip += by;
            var flat = leg.To - hip; var level = new Vector2(flat.X, flat.Z).Length();
            var was = Vector3.Distance(leg.HipAt, leg.FootAt);
            var most = MathF.Max(all * .995f, was);
            if(flat.Length() > most && level < most) down = MathF.Max(down, -flat.Y - MathF.Sqrt(most * most - level * level));
        }
        // (soon, not in one go: with every step the hips dropped and popped up again, the head with them)
        down = Math.Clamp(down, 0, (b.Put(0).Any || b.Put(1).Any ? .22f : .07f) * unit);
        t.Low += (down - t.Low) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * (down > t.Low ? 20 : 10)));
        if(b.Leant == null && t.Low <= down + .002f * unit || MathF.Abs(t.Low - down) < 1e-4f * unit) t.Low = down;
        return t.Low;
    }

    /// <summary>Up the back: each a bit more, the head last and most.</summary>
    private unsafe void BackUp(in OneBody b, Swaying t, in RpTipsy.Sway sway) {
        // (lying, bent right over: the head, still)
        float top = t.Walk.TopShare * b.V * SmoothStep(t.Back) * (1 - .5f * b.Held), nod = MathF.Max(t.Walk.TopShare, .6f) * b.V * (1 - b.Held);
        var (faces, lean) = (b.Faces, b.Lean);
        var back = b.Back;
        Quaternion Faced(Quaternion q) => Quaternion.Normalize(faces * q * Quaternion.Inverse(faces));
        Read(b.Pose, back[3], out var neckAt, out var neckTurn);
        TurnBone(b, back[0], Faced(LeanPart(lean, 1) * Turned(sway.Waist, top)));
        TurnBone(b, back[1], Faced(LeanPart(lean, 2) * Turned(sway.Chest, top * .5f)));
        TurnBone(b, back[2], Faced(LeanPart(lean, 3) * Turned(sway.Chest, top * .5f)));
        // (leant over, the head comes up again: looking where it was)
        var up = LeanHead(lean);
        // (something at the mouth: the head where it was, the neck gives a little)
        if(b.Held > 0 && Read(b.Pose, back[3], out var neckIs, out var neckTurned)) {
            RotateSubtree(b.Body, b.Pose, back[3], neckIs, Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(neckTurn * Quaternion.Inverse(neckTurned)), b.Held), touched);
            MoveSubtree(b.Body, b.Pose, back[3], (neckAt - neckIs) * b.Held, touched);
        }
        TurnBone(b, back[3], Faced(up * Turned(sway.Neck, nod)));
        TurnBone(b, back[4], Faced(up * Turned(sway.Head, nod)));
    }

    // The sway, the step and LetDown have moved the hips together. Keep them there, even when
    // somebody has dragged a foot farther than their leg goes.
    private unsafe void LegsToPins(in OneBody b, float yaw) {
        var reach = StanceReach.Read(b.Body, b.Pose, ref legModel);
        var frame = reach.Frame(MotionTransform.Identity, b.Unit);
        if(!frame.Valid) return;
        var left = Pin(b, 0, yaw, frame.Model[b.Legs[0].Thigh].Position);
        var right = Pin(b, 1, yaw, frame.Model[b.Legs[1].Thigh].Position);
        if(left == null && right == null) return;
        frame = reach.Frame(MotionTransform.Identity, b.Unit, left, right);
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.LegMoves];
        var result = ApeReach.Squat(frame, 0, false, moves);
        if(result.Found) reach.Put(moves[..result.MoveCount], touched);
    }

    private static FootTarget? Pin(in OneBody b, int side, float yaw, Vector3 hip) {
        ref readonly var leg = ref b.Legs[side];
        // Sat down, only one heel taps. Giving the resting leg a pole turns its knee too.
        if(b.W == 0 && hip == leg.HipAt && leg.Heel == Quaternion.Identity) return null;
        var put = b.Put(side);
        var line = leg.To - hip;
        var far = Math.Clamp(line.Length(), MathF.Abs(leg.Upper - leg.Lower) + .004f, (leg.Upper + leg.Lower) * .9995f);
        var along = SafeNormal(line, -Vector3.UnitY);
        // (the knee the way it's bent already; a straight one ahead)
        var wasLine = SafeNormal(leg.FootAt - leg.HipAt, -Vector3.UnitY);
        var out_ = leg.KneeAt - leg.HipAt; out_ -= wasLine * Vector3.Dot(out_, wasLine);
        out_ += Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * b.W)) * (.012f * b.Unit);
        // (over its foot, between that and the hips' way)
        if(b.Leant != null) out_ = Vector3.Transform(out_, Quaternion.Slerp(b.Heads(side), b.Faces, .5f));
        // (straight down that's no way at all: out over the toes)
        if(leg.KneeWay != Vector3.Zero) out_ = Vector3.Lerp(SafeNormal(out_, leg.KneeWay), leg.KneeWay, SmoothStep(Math.Clamp(MathF.Max(b.Lean.Down / .12f, b.Lean.Kneel), 0, 1)));
        out_ = SafeNormal(out_ - along * Vector3.Dot(out_, along), Vector3.Transform(Vector3.UnitZ, b.Faces));
        var turn = Quaternion.Normalize(leg.Heel * b.Heads(side) * Quaternion.Slerp(Quaternion.Identity, put.Turns, b.W) * LeanX(leg.Toes) * leg.FootTurn);
        return new(hip + along * far, turn, out_, put.Knee * b.W);
    }
}
