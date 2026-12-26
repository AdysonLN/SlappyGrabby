using System;
using System.Collections.Generic;
using System.Numerics;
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
        foreach(var (who, body) in leanBodies) if(!swaying.ContainsKey(who) && (body.On || body.Stays || around.Pair(who) is { } pair && (pair.Stance != null || pair.Legs != null) || leans.ContainsKey((who, 0)) || leans.ContainsKey((who, 1)))) swaying[who] = new() { Weight = body.On ? 1 : 0 };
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

    /// <param name="legs">The hips and the legs too.</param>
    /// <param name="onAsIs">Posed already this frame: on from that.</param>
    private unsafe bool TipsyBody(nint who, Swaying t, bool legs, bool onAsIs) {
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
        before.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            before[i] = legs || onAsIs ? StartOf(body, i, *bone) : *bone;
        }
        // (only what's up from the waist: the hips and the legs aren't posed, so they're not put back either. Put back, and not noted again, they were
        // as they'd been noted once, half way down to a seat, whenever the seat had them near that)
        if(!legs && !onAsIs) foreach(var i in Subtree(body, pose, back[0])) if(i < count) before[i] = StartOf(body, i, before[i]);
        // (posed already this frame: on from that - what the game had stays noted under it)
        if(!onAsIs) for(var i = 0; i < count; i++) *BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate) = before[i];
        touched.Clear();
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

        var now = sways();
        var seed = (uint)t.Has.Seed;
        var held = SmoothStep(t.Held);
        float w = legs ? SmoothStep(t.Weight) : 0, v = SmoothStep(t.Top);
        var walk = t.Walk;
        walk.Step(Math.Clamp(lastDt, .0005f, .1f), now, seed, t.Has.Walks ? t.Has.Drunk * w : 0, rootAt, rootTurn, feet[0] * scale, feet[1] * scale, hips * scale, upright, scale * unit);
        var sway = RpTipsy.Body(now, seed, t.Has.Drunk, t.Has.High);
        t.Lids = sway.Lids;
        // (too much of it: the knees give, the head drops - and up again. RpSleepy.cs)
        var fades = passedOut.Wave(who);
        if(fades > 0) {
            sway = sway with { Hips = sway.Hips - Vector3.UnitY * (.055f * fades), Waist = sway.Waist + new Vector3(5 * fades, 0, 0), Chest = sway.Chest + new Vector3(6 * fades, 0, 0), Neck = sway.Neck + new Vector3(9 * fades, 0, 0), Head = sway.Head + new Vector3(12 * fades, 0, 4 * fades) };
            t.Lids = MathF.Max(t.Lids, fades);
        }
        // (too much caffeine: on top of whatever there's to drink. RpCaffeine.cs)
        var wired = tipsiness.Jitters(t.Has);
        if(t.Has.Wired > 0) {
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
        void At(int bone, Quaternion by) { if(Read(pose, bone, out var pivot, out _) && float.IsFinite(by.W + by.X)) RotateSubtree(body, pose, bone, pivot, by, touched); }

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
            if(there) Stance.LeanLegs(lean, faces, unit, -around.HeelsLift(who), joints, to, toes, kneeWay, Vector3.Distance(hipAt[0], knees[0]), Vector3.Distance(knees[0], feet[0]));
        }
        // (a heel that won't stay down)
        Span<Quaternion> heels = stackalloc Quaternion[2];
        heels[0] = heels[1] = Quaternion.Identity;
        if(legs && t.Has.Wired > 0 && leant == null) for(var side = 0; side < 2; side++) {
            heels[side] = Jittery.HeelUp(body, pose, side, knees[side], feet[side], unit, (side == 0 ? wired.Heels.X : wired.Heels.Y) * MathF.Max(w, SmoothStep(t.Sat)) * t.Stands, out var up2);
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
        if(legs) MoveSubtree(body, pose, hara, by, touched);
        Read(pose, back[3], out var neckAt, out var neckTurn);
        // up the back: each a bit more, the head last and most
        At(back[0], Faced(LeanPart(lean, 1) * Turn(sway.Waist, top)));
        At(back[1], Faced(LeanPart(lean, 2) * Turn(sway.Chest, top * .5f)));
        At(back[2], Faced(LeanPart(lean, 3) * Turn(sway.Chest, top * .5f)));
        // (leant over, the head comes up again: looking where it was)
        var up = LeanHead(lean);
        // (something at the mouth: the head where it was, the neck gives a little)
        if(held > 0 && Read(pose, back[3], out var neckIs, out var neckTurned)) {
            RotateSubtree(body, pose, back[3], neckIs, Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(neckTurn * Quaternion.Inverse(neckTurned)), held), touched);
            MoveSubtree(body, pose, back[3], (neckAt - neckIs) * held, touched);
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
            RotateSubtree(body, pose, thigh[side], hip, FromTo(bent - hip, kneeTo - hip), touched);
            if(!Read(pose, knee[side], out bent, out _) || !Read(pose, ankle[side], out var foot, out _)) continue;
            RotateSubtree(body, pose, knee[side], bent, FromTo(foot - bent, hip + along * far - bent), touched);
            // (the foot as flat on the floor as it was)
            if(Read(pose, ankle[side], out foot, out var turned)) RotateSubtree(body, pose, ankle[side], foot, Quaternion.Normalize(heels[side] * Heads(side) * LegTurns(side) * LeanX(toes[side]) * feetTurn[side] * Quaternion.Inverse(turned)), touched);
        }
        // (the toes flat again under it)
        for(var side = 0; side < 2; side++) if(heels[side] != Quaternion.Identity && BoneIndex(body, pose, Jittery.BallOfFoot[side]) is >= 0 and var ball) At(ball, Quaternion.Inverse(heels[side]));
        // (not over a kiss or a carry: the arms are where those want them by now)
        if(t.Has.Wired > 0 && !TipsyLater(who)) Jittery.Arms(body, pose, wired, now, v * (1 - .7f * held), touched);
        if(touched.Count > 0) around.Posed(who, body, pose, count, before, touched);
        return true;
    }
}
