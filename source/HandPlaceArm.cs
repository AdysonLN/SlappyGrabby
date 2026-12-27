using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>One hand moved off where it comes: how far it's got, and its arm.</summary>
internal sealed class PlacedHand {
    internal HandPlace.Motion Arm { get; } = new(HandPlace.Searches);
    private Body? owner;
    private Rig? rig;
    private float side;
    private int seen = -100, advanced = -100;
    private ArmGuideGoal last;
    public SignEditData Shown = SignEditData.None;   // (as it's got to; Elbow: the older pull, eased out once it's moved)
    public float Share, Body;                        // (how much the arm's from the table; how much the upper body helps)
    public int Frame = -100;
    // (where an edit really ends up - in reach - and the one that's for)
    public Vector3 Goal, GoalOf = new(float.NaN);
    public bool Solved, First;
    public Vector3 Elbow;                            // (its way off the shoulder as shown)
    public int ElbowFrame = -100;
    public SignEditData Usual = SignEditData.None;   // (a sign's own default edit - and which sign that's for)
    public string? UsualOf;

    public void Afresh() { Arm.Reset(); Solved = false; First = true; Share = Body = 0; }

    // The body and its rig stay on the game thread. A change of either retires even an answer already in flight.
    internal bool Follow(Body body, float outward, in ArmGuideGoal goal, bool due, float dt) {
        var changed = owner != body || rig != body.Rig || side != outward;
        if(changed || renderFrame - seen > 5) {
            if(changed && owner != null) Elbow = default;
            (owner, rig, side) = (body, body.Rig, outward);
            Arm.Reset();
            Solved = false;
        }
        seen = renderFrame;
        if(Solved && (advanced == renderFrame || !due || Arm.Settled && HandPlace.Motion.Same(goal, last))) return true;
        if(!Arm.Step(goal, dt).Found) return false;
        (last, advanced, Solved) = (goal, renderFrame, true);
        return true;
    }

    /// <summary>An edit's move as it's really taken: dragged on from there, not from out of reach.</summary>
    public Vector3 Taken(Vector3 move) => GoalOf == move && Vector3.Distance(Goal, move) > .004f ? Goal : move;
}

/// <summary>An arm as worked out: the elbow's way off the shoulder (model space), the collarbone's turn (in the chest's frame),
/// the upper body's twist, lean, side (radians).</summary>
internal readonly record struct PlacedPose(Vector3 Elbow, Quaternion Collar, Vector3 Body);

/// <summary>A hand moved by its handle - a sign's, a toy's: the hand goes just where it's put and turned just as it's turned; the
/// elbow, the collarbone and the upper body follow the guide.</summary>
internal sealed class PlacedHands(Plugin old) {
    // The game poses bodies sixty times a second, whatever the screen draws. What's only for others to see, or hangs on a
    // body, is moved on at that pace too.
    internal bool tick60 = true;
    internal float tick60Dt = 1 / 60f;   // (since the one before)
    private float tick60Due, tick60Since;

    /// <summary>(Each frame, once) is this frame one of the sixty a second.</summary>
    internal void Tick60(float dt) {
        const float step = 1 / 60f;
        tick60Due += dt;
        tick60Since += dt;
        tick60 = tick60Due >= step - .002f;   // (a screen at 60 itself: every frame, a little early or late)
        if(!tick60) return;
        tick60Dt = MathF.Min(tick60Since, .1f);
        tick60Since = 0;
        tick60Due = Math.Clamp(tick60Due - step, -.001f, step / 2);
    }

    // (the table's arm is the left one: a way in the chest's frame to it and back, the right mirrored)
    internal static Vector3 OwnSide(Vector3 v, float outward) => outward > 0 ? v : MotionMirror.Position(v);
    internal static Quaternion OwnSide(Quaternion q, float outward) => outward > 0 ? q : MotionMirror.Rotation(q);

    internal static Vector3 GripOf(Vector3 wrist, Vector3 fingers, Vector3 palm) => HandPlace.Goal(wrist, fingers, palm).Grip;

    /// <summary>How far off the shoulder a hand goes, in arm lengths: a little further with the upper body leaning after it.</summary>
    internal static float ReachMost(PlacedHand h) => .97f + .08f * h.Body;

    /// <summary>A hand's edit as it's shown this frame: right where it's been put, as far as the arm goes - only the corners of
    /// a jump (a reset, a pair's word of it) taken off. <paramref name="wrist"/>: the hand with no edit on it, in the chest's
    /// frame off the shoulder (arm lengths) - with its turn on it, if that's round something else than the wrist.</summary>
    internal void EaseEdit(PlacedHand h, SignEditData want, Vector3 wrist) {
        var fresh = renderFrame - h.Frame > 5;
        h.Frame = renderFrame;
        if(fresh) h.Afresh();
        var to = wrist + want.Move;
        var most = ReachMost(h);
        h.Goal = want.Move != Vector3.Zero && to.Length() > most ? Vector3.Normalize(to) * most - wrist : want.Move;
        h.GoalOf = want.Move;
        var k = fresh ? 1 : 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 30);
        var move = Vector3.Lerp(h.Shown.Move, h.Goal, k);
        if(h.Goal == Vector3.Zero && move.LengthSquared() < 1e-8f) move = Vector3.Zero;
        h.Shown = new SignEditData(move, fresh ? want.Turn : MotionMath.Slerp(h.Shown.Turn, want.Turn, k), Vector3.Lerp(h.Shown.Elbow, want.Elbow, k),
            MathF.Abs(SwingWrap(want.Swing - h.Shown.Swing)) < 1e-4f ? want.Swing : SwingBetween(h.Shown.Swing, want.Swing, k));
    }

    /// <summary>How much of an edit is a hand moved off its usual place: none - the arm as the sign has it; all - the table's.</summary>
    internal static float MovedShare(SignEditData edit, SignEditData usual) {
        var turned = 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(edit.Turn, usual.Turn)), 0, 1));
        return MotionMath.SmoothStep(Math.Clamp(MathF.Max(Vector3.Distance(edit.Move, usual.Move) / .22f, turned / (45 * MathF.PI / 180)), 0, 1));
    }

    internal void EaseShare(PlacedHand h, float share, bool bodyFree) {
        var step = Math.Clamp(lastDt, 0, .1f);
        h.Share = h.First ? share : Math.Clamp(share, h.Share - step / .25f, h.Share + step / .25f);
        h.First = false;
        h.Body = MathF.Min(h.Share, Math.Clamp(bodyFree ? h.Share : 0, h.Body - step / .35f, h.Body + step / .35f));
        if(h.Share <= 0) { h.Arm.Reset(); h.Solved = false; }
    }

    /// <summary>The arm for a hand there (model space), eased on from last frame's.</summary>
    internal PlacedPose? PlaceHand(PlacedHand h, Body body, Vector3 shoulder, Vector3 wrist, Vector3 fingers, Vector3 palm, Quaternion heading, float length, float outward, bool everyFrame) {
        if(length < .01f) return null;
        var toChest = Quaternion.Inverse(heading);
        Vector3 Own(Vector3 v) => OwnSide(Vector3.Transform(v, toChest), outward);
        Vector3 Model(Vector3 v) => Vector3.Transform(OwnSide(v, outward), heading);
        Vector3 f = Own(SafeNormal(fingers, Vector3.UnitZ)), n = Own(SafeNormal(palm, -Vector3.UnitX));
        var goal = HandPlace.Goal(HandPlace.Shoulder + Own(wrist - shoulder) * (HandPlace.Arm / length), f, n);
        if(!float.IsFinite(goal.Grip.LengthSquared() + f.LengthSquared() + n.LengthSquared())) return null;
        if(!h.Follow(body, outward, goal, everyFrame || tick60, Math.Clamp(everyFrame ? lastDt : tick60Dt, .0005f, .1f))) return null;
        var q = h.Arm.Now;
        var p = HandPlace.Guide.Pose(q);
        if(!float.IsFinite(p.Grip.LengthSquared())) { h.Arm.Reset(); h.Solved = false; return null; }
        // (the elbow's way, never faster than an elbow goes: by the body the easiest one can flip from one step to the next)
        var way = Vector3.Normalize(p.Elbow - p.Shoulder);
        if(renderFrame - h.ElbowFrame <= 5 && h.Elbow != Vector3.Zero) {
            var off = MathF.Acos(Math.Clamp(Vector3.Dot(h.Elbow, way), -1, 1));
            var most = 7f * Math.Clamp(lastDt, .0005f, .1f);
            if(off > most) way = MotionMath.TurnToward(h.Elbow, way, most / off, Vector3.UnitZ);
        }
        (h.Elbow, h.ElbowFrame) = (way, renderFrame);
        return new PlacedPose(Model(way),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, -outward * q[HandPlace.Forward]) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, outward * q[HandPlace.Lift]),
            new Vector3(q[ArmGuide.Twist], q[ArmGuide.Lean], q[ArmGuide.Side]));
    }

    /// <summary>The elbow's way between two, round the line from the shoulder to the hand.</summary>
    internal static Vector3 ElbowBetween(Vector3 a, Vector3 b, Vector3 reach, float share) => ArmPlacer.BetweenPoles(a, b, reach, share);

    /// <summary>What an arm's pose moved, noted for what comes after it this frame: the arm's its own, the rest of the body turned
    /// under it - the other hand starts from there.</summary>
    internal unsafe void NotePlaced(nint actor, Body body, hkaPose* pose, int top, HashSet<int> touched, bool turned) {
        if(!old.handsPosedNow.TryGetValue(actor, out var posedNow)) old.handsPosedNow[actor] = posedNow = new HashSet<int>();
        if(!turned) { posedNow.UnionWith(touched); return; }
        old.NoteLowered(actor, touched);
        foreach(var index in Subtree(body, pose, top)) if(touched.Contains(index)) posedNow.Add(index);
    }
}

/// <summary>A pair's toy between what they say of it (~10 times a second): played back a moment late, from each to the next in
/// the time it took them - as their phone is (PhoneGlide.cs). Moved on sixty times a second at most.</summary>
internal sealed class ToyGlide {
    internal readonly record struct Spot(Vector3 Move, Quaternion Turn, Vector3 Elbow, float Length, float Width, float Speed, float DepthMin, float DepthMax, float Arch, float Vibe,
        bool Fixed, Vector3 FixedAt, Vector3 FixedWay, float Swing = 0);

    private const double Late = .15, Usual = .11, Pace = 1 / 60.0;
    private readonly List<(double When, Spot Is)> said = new();
    private Spot shown;
    private double shownAt = double.NaN, nextAt;
    private object? last;
    private int kind = -1;

    /// <summary>What they say now (<paramref name="message"/>: new each time they say anything) - and how it goes this moment.</summary>
    internal Spot Now(object message, int which, Spot spot, double now) {
        if(which != kind || said.Count > 0 && now - shownAt > 1) { said.Clear(); shownAt = double.NaN; last = null; kind = which; }
        if(!ReferenceEquals(message, last)) {
            last = message;
            if(said.Count == 0 || said[^1].Is != spot) {
                // (still till now: it sets off now, not slowly since it was last heard of)
                if(said.Count > 0 && now - said[^1].When > Usual * 2.5) said.Add((now - Usual, said[^1].Is));
                said.Add((said.Count > 0 ? Math.Max(now, said[^1].When + .004) : now, spot));
                if(said.Count > 24) said.RemoveRange(0, said.Count - 24);
            }
        }
        if(double.IsNaN(shownAt)) { shown = said[^1].Is; shownAt = now; nextAt = now + Pace; return shown; }
        if(now < nextAt - .002) return shown;
        nextAt = Math.Max(nextAt + Pace, now + Pace / 2);
        var at = now - Late;
        while(said.Count > 2 && said[1].When <= at) said.RemoveAt(0);
        var goal = said[0].Is;
        if(said.Count > 1 && at > said[0].When)
            goal = Mix(goal, said[1].Is, (float)Math.Clamp((at - said[0].When) / Math.Max(1e-3, said[1].When - said[0].When), 0, 1));
        shown = Mix(shown, goal, 1 - MathF.Exp(-(float)Math.Clamp(now - shownAt, 0, .1) * 22));
        shownAt = now;
        return shown;
    }

    private static Spot Mix(Spot a, Spot b, float t) {
        float L(float x, float y) => x + (y - x) * t;
        // (a place in the world: from one to the next only while it's the same one - near)
        var along = a.Fixed && b.Fixed && Vector3.Distance(a.FixedAt, b.FixedAt) < .5f;
        return new Spot(Vector3.Lerp(a.Move, b.Move, t), Quaternion.Normalize(Quaternion.Slerp(a.Turn, b.Turn, t)), Vector3.Lerp(a.Elbow, b.Elbow, t), L(a.Length, b.Length), L(a.Width, b.Width),
            L(a.Speed, b.Speed), L(a.DepthMin, b.DepthMin), L(a.DepthMax, b.DepthMax), L(a.Arch, b.Arch), L(a.Vibe, b.Vibe), b.Fixed,
            along ? Vector3.Lerp(a.FixedAt, b.FixedAt, t) : b.FixedAt, along ? Vector3.Lerp(a.FixedWay, b.FixedWay, t) : b.FixedWay, a.Swing == b.Swing ? b.Swing : SwingBetween(a.Swing, b.Swing, t));
    }
}
