using System;
using System.Numerics;

namespace GrabbySlappy;

// How a hand that holds a prop moves: kept as it is while it's only held (a little life in it), taken to the mouth and back on
// one path and one clock, locked on the lips while it's there. No bones and no game here. Everything's in the arm's own frame,
// as HandPlace: the left arm, x to its own side, y up, z ahead, the chest straight; metres of an arm HandPlace.Arm long.

/// <summary>A prop as a hand has it. In the hand's frame (x along the fingers, y out of the palm, z = palm x fingers), metres:
/// the held spot, the prop's up, its side.</summary>
internal readonly record struct RpHandGrip(Vector3 At, Vector3 Up, Vector3 Side) {
    /// <summary>The hand for a held spot, the prop's up and its side being so.</summary>
    internal (Vector3 Wrist, Vector3 Fingers, Vector3 Palm) Hand(Vector3 spot, Vector3 up, Vector3 side) {
        up = Vector3.Normalize(up);
        side = Vector3.Normalize(side - up * Vector3.Dot(side, up));
        Vector3 third = Vector3.Cross(side, up), own = Vector3.Cross(Up, Side);
        var (a, s) = (Up, Side);
        Vector3 Out(Vector3 v) => up * Vector3.Dot(v, a) + side * Vector3.Dot(v, s) + third * Vector3.Dot(v, own);
        return (spot - Out(At), Out(Vector3.UnitX), Out(Vector3.UnitY));
    }
    /// <summary>One hold on its way to another (a cigarette: the two fingers straighter for a drag).</summary>
    internal static RpHandGrip Between(in RpHandGrip a, in RpHandGrip b, float t) => t <= 0 || a == b ? a : t >= 1 ? b :
        Vector3.Dot(a.Up, b.Up) > .3f ? new(Vector3.Lerp(a.At, b.At, t), Vector3.Normalize(Vector3.Lerp(a.Up, b.Up, t)), Vector3.Normalize(Vector3.Lerp(a.Side, b.Side, t))) : Over(a, b, t);
    /// <summary>...turned over in the fingers on the way.</summary>
    private static RpHandGrip Over(in RpHandGrip a, in RpHandGrip b, float t) {
        static Quaternion Of(in RpHandGrip g) => Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(g.Side.X, g.Side.Y, g.Side.Z, 0, Vector3.Cross(g.Up, g.Side).X, Vector3.Cross(g.Up, g.Side).Y, Vector3.Cross(g.Up, g.Side).Z, 0, g.Up.X, g.Up.Y, g.Up.Z, 0, 0, 0, 0, 1)));
        var turn = Quaternion.Slerp(Of(a), Of(b), t);
        return new(Vector3.Lerp(a.At, b.At, t), Vector3.Transform(Vector3.UnitZ, turn), Vector3.Transform(Vector3.UnitX, turn));
    }
    /// <summary>The held spot, up and side of what's in a hand that's there.</summary>
    internal (Vector3 Spot, Vector3 Up, Vector3 Side) In(Vector3 wrist, Vector3 fingers, Vector3 palm) {
        var thumb = Vector3.Cross(palm, fingers);
        Vector3 Out(Vector3 v) => fingers * v.X + palm * v.Y + thumb * v.Z;
        return (wrist + Out(At), Out(Up), Out(Side));
    }
}

/// <summary>What of a prop goes to the lips: how far along its up from the held spot, and how far out from its middle there (a
/// glass's rim).</summary>
internal readonly record struct PropMouth(float Along, float Out) {
    /// <summary>A glass that's drunk from: which way's down (none: it's the nearest of its rim that's at the lips). The lowest of it, where
    /// the drink is - however the wrist has it rolled.</summary>
    internal Vector3 Down { get; init; }
    /// <summary>The way from the middle of its mouth to the spot on its rim that's at the lips.</summary>
    internal Vector3 Edge(Vector3 up, Vector3 toLips) {
        toLips -= up * Vector3.Dot(toLips, up);
        var near = toLips.LengthSquared() < 1e-10f ? Vector3.Zero : Vector3.Normalize(toLips);
        var low = Down - up * Vector3.Dot(Down, up);
        var much = low.Length();                               // (how far over it is: upright, no side of it's the lowest)
        if(much < .06f) return near;
        var k = Math.Clamp((much - .06f) / .20f, 0, 1);
        var way = Vector3.Lerp(near, low / much, k * k * (3 - 2 * k));
        return way.LengthSquared() < 1e-8f ? near : Vector3.Normalize(way);
    }
    internal Vector3 Of(Vector3 spot, Vector3 up, Vector3 lips) {
        var at = spot + up * Along;
        if(Out <= 0) return at;
        return at + Edge(up, lips - at) * Out;
    }
}

internal sealed class PropMotion {
    private const float D = MathF.PI / 180;
    private const int N = HandPlace.Joints;

    // ---- one arm for one hand

    /// <summary>The arm for a hand there, as near as may be to one it's near (<paramref name="keep"/>: how much that counts).
    /// Looked for all over: for once, not for every frame.</summary>
    internal static float Solve(Vector3 wrist, Vector3 fingers, Vector3 palm, ReadOnlySpan<float> near, float keep, Span<float> best, bool rough = false) {
        Span<float> row = stackalloc float[HandPlace.Columns], q = stackalloc float[N];
        var at = wrist + fingers * HandPlace.GripAlong + palm * HandPlace.GripOut;
        var least = float.MaxValue;
        var any = HandPlace.Near(0, at) || HandPlace.Near(1, at);
        for(var table = 0; table < 2; table++) {
            // (right at the face neither table has a place: from the ones round it, then)
            if(any && !HandPlace.Near(table, at)) continue;
            for(var corner = -1; corner < (rough ? 0 : 8); corner++) {
                if(corner < 0) HandPlace.Look(table, at, null, row); else HandPlace.Corner(table, at, corner).CopyTo(row);
                row[..3].Clear();                              // (the arm by itself: the body's the animation's)
                HandPlace.Give(at, row, fingers, palm, 180 * D, 0, 0, q, out _);
                var cost = Cost(q, at, fingers, palm);
                if(keep > 0) cost += keep * Apart(q, near);
                if(cost >= least) continue;
                least = cost;
                q.CopyTo(best);
            }
        }
        return least;
    }

    internal static float Cost(ReadOnlySpan<float> q, Vector3 at, Vector3 fingers, Vector3 palm) {
        var (cost, deep) = HandPlace.Uneasy(q);
        var p = HandPlace.Pose(q);
        var off = MathF.Acos(Math.Clamp(Vector3.Dot(fingers, p.Fingers), -1, 1)) + MathF.Acos(Math.Clamp(Vector3.Dot(palm, p.Palm), -1, 1));
        return cost + 3000 * MathF.Max(0, deep - .004f) + .25f * off / D + 400 * MathF.Max(0, Vector3.Distance(p.Grip, at) - .001f);
    }

    /// <summary>How far one arm is from another: degrees, the forearm's turn and the wrist counting double - they show.</summary>
    internal static float Apart(ReadOnlySpan<float> a, ReadOnlySpan<float> b) {
        var sum = 0f;
        for(var i = 3; i < N; i++) sum += MathF.Abs(a[i] - b[i]) * (i >= 9 ? 2 : 1);
        return sum / D;
    }

    /// <summary>The same arm, its hand put exactly there: the elbow and the collarbone as they are.</summary>
    internal static void Put(ReadOnlySpan<float> arm, Vector3 wrist, Vector3 fingers, Vector3 palm, float swing, Span<float> q) {
        Span<float> row = stackalloc float[HandPlace.Columns];
        row.Clear();
        arm[..5].CopyTo(row);
        var p = HandPlace.Pose(arm);
        var way = p.Elbow - p.Shoulder;
        (row[5], row[6], row[7]) = (way.X, way.Y, way.Z);
        HandPlace.Give(wrist + fingers * HandPlace.GripAlong + palm * HandPlace.GripOut, row, fingers, palm, swing, 0, .15f, q, out _);
    }

    /// <summary>The same hand with the elbow that way, the collarbone so.</summary>
    internal static void Put(Vector3 way, float lift, float forward, Vector3 wrist, Vector3 fingers, Vector3 palm, Span<float> q) {
        Span<float> row = stackalloc float[HandPlace.Columns];
        row.Clear();
        (row[HandPlace.Lift], row[HandPlace.Forward], row[5], row[6], row[7]) = (lift, forward, way.X, way.Y, way.Z);
        HandPlace.Give(wrist + fingers * HandPlace.GripAlong + palm * HandPlace.GripOut, row, fingers, palm, 0, 0, 0, q, out _);
    }

    // ---- the motion

    private readonly float[] hold = new float[N], lipsArm = new float[N], lips = new float[N], lipsFast = new float[N], now = new float[N], shown = new float[N], part = new float[N], partFrom = new float[N];   // (part: how far there each joint is)
    private bool known, there;
    private float travel;                                      // (0: held, 1: at the lips)
    private float goneFrom, goneFor, goneIn = 1, toward;       // (a way there or back: from how far, how long ago, how long it takes)
    internal ReadOnlySpan<float> Now => shown;
    internal float Travel => travel;
    /// <summary>How far off the lips it is that it's to be on (metres).</summary>
    internal float Off { get; private set; }

    /// <summary>The arm it's held with, once: when it's picked up, held another way or moved by its handle - never by itself.</summary>
    internal void Hold(ReadOnlySpan<float> arm) { arm.CopyTo(hold); if(!known) { arm.CopyTo(now); arm.CopyTo(shown); known = true; } }

    /// <summary>(As it sets off) the arm it has at the lips.</summary>
    internal void ToLips(ReadOnlySpan<float> arm, float takes) { arm.CopyTo(lipsArm); if(!there) { arm.CopyTo(lips); Array.Clear(lipsFast); } there = true; Go(1, takes); }
    internal void Back(float takes) => Go(0, takes);
    private void Go(float to, float takes) { (goneFrom, goneFor, goneIn, toward) = (travel, 0, MathF.Max(takes, .1f), to); part.CopyTo(partFrom, 0); }

    private static Quaternion Lean(Vector3 worldUp) {
        var axis = Vector3.Cross(Vector3.UnitY, worldUp);
        var sin = axis.Length();
        return sin < 1e-5f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(axis / sin, MathF.Atan2(sin, worldUp.Y));
    }

    // (no jolt at either end: speed and its change both from nothing to nothing)
    private static float Smooth(float x) { x = Math.Clamp(x, 0, 1); return x * x * x * (10 - 15 * x + 6 * x * x); }
    // (the shoulder and the elbow lead, the forearm and the wrist come after: all done together)
    private static float Lead(int joint) => joint <= HandPlace.Turn ? 0 : joint == HandPlace.Elbow ? .03f : .14f;
    private static float Ends(int joint) => joint == HandPlace.Elbow ? .97f : joint < HandPlace.Elbow ? .94f : 1;

    /// <summary>On by <paramref name="dt"/>. <paramref name="want"/>: the held spot, up and side the prop's to have at the lips
    /// this moment - the head moves, a glass tips. <paramref name="worldUp"/>: in the arm's
    /// frame; <paramref name="upright"/>: what's held is kept as it was set (a glass) - its up <paramref name="heldUp"/> on a body stood straight.</summary>
    internal void Step(float dt, in RpHandGrip held, in RpHandGrip atLips, PropMouth mouth, (Vector3 Spot, Vector3 Up, Vector3 Side)? want, Vector3 lipsAt, Vector3 worldUp, bool upright, Vector3 heldUp, PropLife? life, in PropLife.Body body) {
        if(!known) return;
        goneFor += dt;
        var clock = Math.Clamp(goneFor / goneIn, 0, 1);
        travel = goneFrom + (toward - goneFrom) * Smooth(clock);
        var grip = RpHandGrip.Between(held, atLips, travel);
        Span<float> q = stackalloc float[N];
        if(there && want is { } w && travel > 0) {
            // (the arm at the lips as they are now. What the wrist doesn't give is made up for: the end's on the lips)
            // (as near as it comes: where no arm gets it there - a bottle not tipped yet - going on after it only led away)
            var spot = w.Spot;
            Off = float.MaxValue;
            Span<float> tried = stackalloc float[N];
            for(var round = 0; round < 5; round++) {
                var (wrist, f, n) = atLips.Hand(spot, w.Up, w.Side);
                Put(lipsArm, wrist, f, n, round == 0 && mouth.Down == Vector3.Zero ? 6 * D : 0, tried);   // (a glass: its elbow's right already, and kept or not it hopped)
                var p = HandPlace.Pose(tried);
                var had = atLips.In(p.Wrist, p.Fingers, p.Palm);
                var miss = mouth.Of(w.Spot, w.Up, lipsAt) - mouth.Of(had.Spot, had.Up, lipsAt);
                var off = miss.Length();
                if(off >= Off * .97f) break;
                Off = off;
                tried.CopyTo(q);
                if(off < .0004f || off > .12f) break;
                spot += miss;
            }
            // (never a jump of it: eased on, but exactly there once it's to be)
            var k = 1 - MathF.Exp(-dt / .03f);
            // (nor faster than an arm goes: two ways to be there no hand changes between at once)
            for(var i = 0; i < N; i++) {
                var by = (q[i] - lips[i]) * MathF.Max(k, Smooth((travel - .8f) / .2f));
                var most = 6 * dt;
                // (with a drink not from still to that in one go either: picking up speed takes a moment, stopping doesn't)
                if(mouth.Down != Vector3.Zero) most = MathF.Min(most, (MathF.Max(0, lipsFast[i] * MathF.Sign(by)) + 45 * dt) * dt);
                by = Math.Clamp(by, -most, most);
                lipsFast[i] = dt > 0 ? by / dt : 0;
                lips[i] += by;
            }
        }
        // the arm hangs as the world pulls, not as the chest leans: turned at the shoulder - all of it with a glass, half without
        Span<float> held_ = stackalloc float[N];
        hold.CopyTo(held_);
        var lean = Vector3.Cross(Vector3.UnitY, worldUp);
        if(lean.LengthSquared() > 1e-7f) {
            var by = MathF.Min(MathF.Atan2(lean.Length(), worldUp.Y), 40 * D) * (upright ? 1 : .5f);
            var hang = Quaternion.CreateFromAxisAngle(Vector3.Normalize(lean), by);
            var p = HandPlace.Pose(hold);
            Span<float> arm = stackalloc float[HandPlace.Columns], q2 = stackalloc float[N];
            hold.AsSpan(0, 5).CopyTo(arm);
            var elbow = Vector3.Transform(p.Elbow - p.Shoulder, hang);
            (arm[5], arm[6], arm[7]) = (elbow.X, elbow.Y, elbow.Z);
            var (f, n, w2) = (Vector3.Transform(p.Fingers, hang), Vector3.Transform(p.Palm, hang), p.Shoulder + Vector3.Transform(p.Wrist - p.Shoulder, hang));
            HandPlace.Give(w2 + f * HandPlace.GripAlong + n * HandPlace.GripOut, arm, f, n, 0, 0, 0, q2, out _);
            q2.CopyTo(held_);
        }
        if(travel <= 0 && toward <= 0) { held_.CopyTo(now); Array.Clear(part); there = false; Off = 0; }
        else for(var i = 0; i < N; i++) {
            // (each joint on its own stretch of the one clock - back the other way round: the wrist lets go of its turn first. Turned
            // round half way: on from wherever each has got to)
            var (starts, ends) = toward > goneFrom ? (Lead(i), Ends(i)) : (1 - Ends(i), 1 - Lead(i));
            part[i] = partFrom[i] + (toward - partFrom[i]) * Smooth((clock - starts) / (ends - starts));
            now[i] = held_[i] + (lips[i] - held_[i]) * part[i];
        }
        now.CopyTo(shown, 0);
        if(upright && travel < 1) {
            // (a glass: level however the chest leans; and joint by joint it'd tip over on its way to the mouth. The wrist sees to it)
            Span<float> level = stackalloc float[N];
            var p = HandPlace.Pose(now);
            var had = grip.In(p.Wrist, p.Fingers, p.Palm);
            var level_ = Vector3.Transform(heldUp, Lean(worldUp));
            var up = there && want is { } to ? Vector3.Normalize(Vector3.Lerp(level_, to.Up, travel)) : level_;
            var axis = Vector3.Cross(had.Up, up);
            var sin = axis.Length();
            if(sin > 1e-4f) {
                // (less and less of it as it gets there: all of it till the last moment and then none was a hop, where the wrist
                // doesn't get to what's asked)
                var fix = Quaternion.CreateFromAxisAngle(axis / sin, MathF.Atan2(sin, Vector3.Dot(had.Up, up)) * (mouth.Down == Vector3.Zero ? 1 : 1 - Smooth((travel - .3f) / .7f)));
                var (f, n) = (Vector3.Transform(p.Fingers, fix), Vector3.Transform(p.Palm, fix));
                Put(now, had.Spot - grip.In(default, f, n).Spot, f, n, 0, level);
                level.CopyTo(shown);
            }
        }
        if(life == null) return;
        // the life in it: all of it while it's held, none of it well before it's at the lips
        var free = 1 - Smooth(travel / .75f);
        life.Step(dt, body);
        if(free > 0) life.On(shown, grip, free);
    }
}

/// <summary>The little there always is in an arm that holds something: it sways, it's behind when the body moves, it goes a little
/// with what the animation does with it, and now and then it does something. All from one number and the time: a pair sees the
/// same.</summary>
internal sealed class PropLife(uint seed, PropLife.Kind kind) {
    internal enum Kind { Smoke, Glass, Other }
    /// <summary>The body this moment. Shoulder: where it is (world, metres of this arm). Chest: its turn (world). Arm: the hand as
    /// the animation has it, off the shoulder (own frame).</summary>
    internal readonly record struct Body(Vector3 Shoulder, Quaternion Chest, Vector3 Arm, double Time, float Fill = 0, float Outward = 1);
    private const float D = MathF.PI / 180;

    /// <summary>All of it, 0 to 2: a setting.</summary>
    internal float Much = 1;
    /// <summary>None of it for now (something's being done with it): let go of, and taken up again, bit by bit.</summary>
    internal bool Calm;
    /// <summary>A hand that shakes: degrees - over, up and down, sideways. By itself, whatever the setting is.</summary>
    internal Vector3 Shakes;
    /// <summary>A cigarette that burns: there's ash on it.</summary>
    internal bool Lit;

    private Vector3 off, offBy, turned, turnedBy, wasAt, wasBy, slow, went;
    private Quaternion wasChest = Quaternion.Identity;
    private bool known;
    private double time;
    private float fill, fits = 1, step, stirs;

    private static Vector3 Limited(Vector3 v, float most) { var l = v.Length(); return l < 1e-6f ? v : v * (most * MathF.Tanh(l / most) / l); }

    internal void Step(float dt, in Body b) {
        dt = Math.Clamp(dt, .001f, .05f);
        step = dt;
        (time, fill) = (b.Time, b.Fill);
        stirs = Math.Clamp(stirs + (Calm ? -dt / .3f : dt / .6f), 0, 1);
        var back = Quaternion.Inverse(b.Chest);
        var outward = b.Outward;
        Vector3 Own(Vector3 v) { v = Vector3.Transform(v, back); return v with { X = v.X * outward }; }
        if(!known || Vector3.Distance(b.Shoulder, wasAt) > .5f) { known = true; wasAt = b.Shoulder; wasBy = default; wasChest = b.Chest; slow = b.Arm; off = offBy = turned = turnedBy = went = default; return; }
        // behind when the body moves: a weight on a spring, as a relaxed arm is (1.6 swings a second, soon still)
        var by = (b.Shoulder - wasAt) / dt;
        var pull = Limited(Own(by - wasBy) / dt, 9);
        (wasAt, wasBy) = (b.Shoulder, by);
        const float w = MathF.Tau * 1.6f, still = .55f;
        offBy += (-pull * .55f - off * (w * w) - offBy * (2 * still * w)) * dt;
        off += offBy * dt;
        var turn = Quaternion.Normalize(b.Chest * Quaternion.Inverse(wasChest));
        if(turn.W < 0) turn = -turn;
        wasChest = b.Chest;
        // (a turn's a pseudo-vector: mirrored for the other arm, its y and z go the other way, not its x)
        var spun = Vector3.Transform(new Vector3(turn.X, turn.Y, turn.Z) * 2, back);
        if(b.Outward < 0) spun = new Vector3(spun.X, -spun.Y, -spun.Z);
        turned -= Limited(spun, .2f) * .6f;
        turnedBy += (-turned * (w * w) - turnedBy * (2 * still * w)) * dt;
        turned += turnedBy * dt;
        // what the animation does with the arm: a little of it - not where it holds it, only how it moves it
        slow += (b.Arm - slow) * (1 - MathF.Exp(-dt / 1.2f));
        went += (Limited((b.Arm - slow) * .16f, .035f) - went) * (1 - MathF.Exp(-dt / .12f));
    }

    /// <summary>All of it as the hand's own: how far it goes (metres of this arm), how it's turned. (own frame)</summary>
    internal (Vector3 Move, Vector3 Spin) Loose() {
        var much = Much * stirs * stirs * (3 - 2 * stirs);
        if(much <= 0) return default;
        var sway = new Vector3(Wave(0) * .010f, Wave(1) * .009f + Wave(3) * .005f, Wave(3) * .008f + Wave(7) * .004f);
        return ((Limited(off + went, .045f) * .8f + sway) * much, (Limited(turned, 9 * D) * .8f + new Vector3(Wave(5) * 2.2f, Wave(4) * 2.6f, Wave(6) * 1.5f) * D) * much);
    }

    private float Wave(int n) {
        // (three slow waves that never line up)
        float Part(int k) { var h = Hash(n * 7 + k); return MathF.Sin((float)(time % 100000 * MathF.Tau * (.07 + .06 * k + .03 * (h & 1023) / 1023.0)) + (h >> 10 & 1023) * .00614f); }
        return (Part(0) * .5f + Part(1) * .32f + Part(2) * .18f);
    }
    private uint Hash(int n) { var h = seed * 2654435761u ^ (uint)n * 2246822519u; h ^= h >> 15; h *= 3266489917u; return h ^ h >> 13; }
    private static float Bump(float t, float up, float down) { static float E(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); } return E(t / up) * (1 - E((t - up) / down)); }

    /// <summary>Something done now and then: which (0 nothing), and how far into it (seconds).</summary>
    private (int What, float Since) Habit() {
        const double every = 11;
        var slot = (int)(time / every);
        var h = Hash(9000 + slot);
        var since = (float)(time - slot * every - 1 - (h & 255) / 255.0 * 6);
        return since < 0 || since > 3 || (h >> 8) % 3 == 0 ? (0, 0) : (1 + (int)((h >> 12) % 2), since);
    }

    /// <summary>On an arm: <paramref name="free"/> of it.</summary>
    internal void On(Span<float> q, in RpHandGrip grip, float free) {
        var much = free * Much * fits * stirs * stirs * (3 - 2 * stirs);
        var shakes = Shakes * (D * free * fits);
        if(much <= 0 && shakes == default) return;
        Span<float> eased = stackalloc float[HandPlace.Joints], put = stackalloc float[HandPlace.Joints];
        q.CopyTo(eased);
        // it sways: the big joints a little, the forearm and the wrist more
        eased[HandPlace.SwingX] += Wave(0) * 1.3f * D * much;
        eased[HandPlace.SwingZ] += Wave(1) * 1.2f * D * much;
        eased[HandPlace.Turn] += Wave(2) * 1.8f * D * much;
        eased[HandPlace.Elbow] += Wave(3) * 2.2f * D * much;
        var level = kind == Kind.Glass ? .35f : 1;           // (a glass: what'd spill it, less)
        eased[HandPlace.Pronate] += Wave(4) * 4.0f * D * much * level;
        eased[HandPlace.Bend] += Wave(5) * 3.0f * D * much * level;
        eased[HandPlace.Sideways] += Wave(6) * 1.6f * D * much * level;
        eased[HandPlace.Pronate] += shakes.X;
        eased[HandPlace.Bend] += shakes.Y;
        eased[HandPlace.Sideways] += shakes.Z;
        var ring = Vector3.Zero;
        var (what, t) = Habit();
        if(what > 0) switch(kind) {
            case Kind.Smoke when what == 1 && Lit:                    // the ash off: two short taps
                eased[HandPlace.Sideways] -= (Bump(t - .25f, .07f, .11f) + Bump(t - .47f, .07f, .13f)) * 9 * D * much;
                eased[HandPlace.Pronate] += Bump(t, .3f, .7f) * 12 * D * much;
                break;
            case Kind.Smoke:                                   // turned over a little, and back
                eased[HandPlace.Pronate] -= Bump(t, .7f, 1.5f) * 11 * D * much;
                eased[HandPlace.Elbow] += Bump(t, .8f, 1.5f) * 4 * D * much;
                break;
            case Kind.Glass when what == 1 && fill is > .05f and < .95f:   // round it goes
                var go = Bump(t, .5f, 1.9f) * .010f * much;
                ring = new Vector3(MathF.Cos(t * MathF.Tau * 1.25f), 0, MathF.Sin(t * MathF.Tau * 1.25f)) * go;
                break;
            default:                                           // taken a little closer, and let down again
                eased[HandPlace.Elbow] += Bump(t, .8f, 1.6f) * 5 * D * much;
                break;
        }
        // the rest's the hand moved: put there with the elbow as it is
        var p = HandPlace.Pose(eased);
        var by = Limited(off + went, .045f) * much + ring;
        var spin = Limited(turned, 9 * D) * (much * level);
        var a = spin.Length();
        var turn = a < 1e-5f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(spin / a, a);
        var (f, n) = (Vector3.Transform(p.Fingers, turn), Vector3.Transform(p.Palm, turn));
        if(kind == Kind.Glass) {
            // (the glass itself no further over than it was: what the arm did to it taken back at the wrist)
            var was = HandPlace.Pose(q);
            Vector3 up = grip.In(was.Wrist, was.Fingers, was.Palm).Up, up2 = grip.In(p.Wrist, f, n).Up;
            var axis = Vector3.Cross(up2, up);
            var tip = axis.Length();
            var most = (6 - 3.5f * fill) * D;
            var over = MathF.Asin(Math.Clamp(tip, 0, 1));
            if(over > most) { var fix = Quaternion.CreateFromAxisAngle(axis / tip, over - most); (f, n) = (Vector3.Transform(f, fix), Vector3.Transform(n, fix)); }
        }
        Span<float> row = stackalloc float[HandPlace.Columns];
        row.Clear();
        eased[..5].CopyTo(row);
        var way = p.Elbow - p.Shoulder;
        (row[5], row[6], row[7]) = (way.X, way.Y, way.Z);
        // (the held spot kept where the sway has it, whatever the turn did)
        var spot = grip.In(p.Wrist, p.Fingers, p.Palm).Spot + by;
        var wrist = spot - (grip.In(default, f, n).Spot);
        HandPlace.Give(wrist + f * HandPlace.GripAlong + n * HandPlace.GripOut, row, f, n, 0, 0, 0, put, out _);
        // (into the body with it, or past a joint's end: less of it, a little at a time)
        var bad = HandPlace.Past(put) > MathF.Max(1, HandPlace.Past(q)) || HandPlace.Uneasy(put).Deep > MathF.Max(.006f, HandPlace.Uneasy(q).Deep + .002f);
        fits = Math.Clamp(fits + (bad ? -step / .15f : step / .8f), .1f, 1);
        put.CopyTo(q);
    }
}
