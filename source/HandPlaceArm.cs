using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// A hand moved by its handle - a sign's, a toy's: the hand goes just where it's put and turned just as it's turned; the
// elbow, the collarbone and the upper body go with it (HandPlace.cs has where).
public sealed partial class Plugin {
    // The game poses bodies sixty times a second, whatever the screen draws. What's only for others to see, or hangs on a
    // body, is moved on at that pace too.
    private bool tick60 = true;
    private float tick60Dt = 1 / 60f;   // (since the one before)
    private float tick60Due, tick60Since;

    /// <summary>(Each frame, once) is this frame one of the sixty a second.</summary>
    private void Tick60(float dt) {
        const float step = 1 / 60f;
        tick60Due += dt;
        tick60Since += dt;
        tick60 = tick60Due >= step - .002f;   // (a screen at 60 itself: every frame, a little early or late)
        if(!tick60) return;
        tick60Dt = MathF.Min(tick60Since, .1f);
        tick60Since = 0;
        tick60Due = Math.Clamp(tick60Due - step, -.001f, step / 2);
    }

    /// <summary>One hand moved off where it comes: how far it's got, and its arm.</summary>
    internal sealed class PlacedHand {
        public readonly HandPlaceArm Arm = new();
        public SignEditData Shown = SignEditData.None;   // (as it's got to; Elbow: the older pull, eased out once it's moved)
        public float Share, Body;                        // (how much the arm's from the table; how much the upper body helps)
        public int Frame = -100;
        // (where an edit really ends up - in reach - and the one that's for)
        public Vector3 Goal, GoalOf = new(float.NaN);
        public Vector3 At, Fingers, Palm;
        public bool Solved, First;
        public Vector3 Elbow;                            // (its way off the shoulder as shown)
        public int ElbowFrame = -100;
        public SignEditData Usual = SignEditData.None;   // (a sign's own default edit - and which sign that's for)
        public string? UsualOf;

        public void Afresh() { Arm.Reset(); Solved = false; First = true; Share = Body = 0; }
        /// <summary>An edit's move as it's really taken: dragged on from there, not from out of reach.</summary>
        public Vector3 Taken(Vector3 move) => GoalOf == move && Vector3.Distance(Goal, move) > .004f ? Goal : move;
    }

    /// <summary>An arm as worked out: the elbow's way off the shoulder (model space), the collarbone's turn (in the chest's frame),
    /// the upper body's twist, lean, side (radians).</summary>
    internal readonly record struct PlacedPose(Vector3 Elbow, Quaternion Collar, Vector3 Body);

    // (the table's arm is the left one: a way in the chest's frame to it and back, the right mirrored)
    internal static Vector3 OwnSide(Vector3 v, float outward) => v with { X = v.X * outward };
    internal static Quaternion OwnSide(Quaternion q, float outward) => outward > 0 ? q : new Quaternion(q.X, -q.Y, -q.Z, q.W);

    internal static Vector3 GripOf(Vector3 wrist, Vector3 fingers, Vector3 palm) => wrist + fingers * HandPlace.GripAlong + palm * HandPlace.GripOut;

    /// <summary>How far off the shoulder a hand goes, in arm lengths: a little further with the upper body leaning after it.</summary>
    internal static float ReachMost(PlacedHand h) => .97f + .08f * h.Body;

    /// <summary>A hand's edit as it's shown this frame: right where it's been put, as far as the arm goes - only the corners of
    /// a jump (a reset, a pair's word of it) taken off. <paramref name="wrist"/>: the hand with no edit on it, in the chest's
    /// frame off the shoulder (arm lengths) - with its turn on it, if that's round something else than the wrist.</summary>
    private void EaseEdit(PlacedHand h, SignEditData want, Vector3 wrist) {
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
        h.Shown = new SignEditData(move, fresh ? want.Turn : Quaternion.Normalize(Quaternion.Slerp(h.Shown.Turn, want.Turn, k)), Vector3.Lerp(h.Shown.Elbow, want.Elbow, k),
            MathF.Abs(SwingWrap(want.Swing - h.Shown.Swing)) < 1e-4f ? want.Swing : SwingBetween(h.Shown.Swing, want.Swing, k));
    }

    /// <summary>How much of an edit is a hand moved off its usual place: none - the arm as the sign has it; all - the table's.</summary>
    internal static float MovedShare(SignEditData edit, SignEditData usual) {
        var turned = 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(edit.Turn, usual.Turn)), 0, 1));
        return SmoothStep(Math.Clamp(MathF.Max(Vector3.Distance(edit.Move, usual.Move) / .22f, turned / (45 * MathF.PI / 180)), 0, 1));
    }

    private void EaseShare(PlacedHand h, float share, bool bodyFree) {
        var step = Math.Clamp(lastDt, 0, .1f);
        h.Share = h.First ? share : Math.Clamp(share, h.Share - step / .25f, h.Share + step / .25f);
        h.First = false;
        h.Body = MathF.Min(h.Share, Math.Clamp(bodyFree ? h.Share : 0, h.Body - step / .35f, h.Body + step / .35f));
        if(h.Share <= 0) { h.Arm.Reset(); h.Solved = false; }
    }

    /// <summary>The arm for a hand there (model space), eased on from last frame's.</summary>
    private PlacedPose? PlaceHand(PlacedHand h, Vector3 shoulder, Vector3 wrist, Vector3 fingers, Vector3 palm, Quaternion heading, float length, float outward, bool everyFrame) {
        if(length < .01f) return null;
        var toChest = Quaternion.Inverse(heading);
        Vector3 Own(Vector3 v) => OwnSide(Vector3.Transform(v, toChest), outward);
        Vector3 Model(Vector3 v) => Vector3.Transform(OwnSide(v, outward), heading);
        Vector3 f = Own(SafeNormal(fingers, Vector3.UnitZ)), n = Own(SafeNormal(palm, -Vector3.UnitX));
        var at = GripOf(HandPlace.Shoulder + Own(wrist - shoulder) * (HandPlace.Arm / length), f, n);
        if(!float.IsFinite(at.LengthSquared() + f.LengthSquared() + n.LengthSquared())) return null;
        // (still, and there: nothing to work out again)
        var same = h.Solved && h.Arm.Settled && Vector3.DistanceSquared(at, h.At) < 2.5e-7f && Vector3.Dot(f, h.Fingers) > .99999f && Vector3.Dot(n, h.Palm) > .99999f;
        if(!h.Solved || !same && (everyFrame || tick60)) {
            h.Arm.Step(at, f, n, Math.Clamp(everyFrame ? lastDt : tick60Dt, .0005f, .1f));
            (h.At, h.Fingers, h.Palm, h.Solved) = (at, f, n, true);
        }
        var q = h.Arm.Now;
        var p = HandPlace.Pose(q);
        if(!float.IsFinite(p.Grip.LengthSquared())) { h.Arm.Reset(); h.Solved = false; return null; }
        // (the elbow's way, never faster than an elbow goes: by the body the easiest one can flip from one step to the next)
        var way = Vector3.Normalize(p.Elbow - p.Shoulder);
        if(renderFrame - h.ElbowFrame <= 5 && h.Elbow != Vector3.Zero) {
            var off = MathF.Acos(Math.Clamp(Vector3.Dot(h.Elbow, way), -1, 1));
            var most = 7f * Math.Clamp(lastDt, .0005f, .1f);
            if(off > most) way = TurnToward(h.Elbow, way, most / off, Vector3.UnitZ);
        }
        (h.Elbow, h.ElbowFrame) = (way, renderFrame);
        return new PlacedPose(Model(way),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, -outward * q[HandPlace.Forward]) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, outward * q[HandPlace.Lift]),
            new Vector3(q[HandPlace.Twist], q[HandPlace.Lean], q[HandPlace.Side]));
    }

    /// <summary>The elbow's way between two, round the line from the shoulder to the hand.</summary>
    internal static Vector3 ElbowBetween(Vector3 a, Vector3 b, Vector3 reach, float share) {
        var dir = SafeNormal(reach, Vector3.UnitZ);
        a = SafeNormal(a - dir * Vector3.Dot(a, dir), -Vector3.UnitY);
        b = SafeNormal(b - dir * Vector3.Dot(b, dir), a);
        return TurnToward(a, b, share, dir);
    }

    /// <summary>Is the upper body free to go with a hand: stood on their own, no one's hands, phone, kiss or DPS on it.</summary>
    private unsafe bool UpperBodyFree(nint actor, Body body, hkaPose* pose, int side) {
        var mine = SelfActor()?.Address == actor;
        var remote = mine ? null : RemoteFor(actor);
        if(!(mine ? config.GrabTwist : remote?.GrabTwist ?? true) || !PhoneHipsFree(actor)) return false;
        if((mine ? FightActive || phoneUp : remote?.Fight.In == true || remote?.PhoneUp == true) || phoneWeight.ContainsKey(actor)) return false;
        var back = BoneIndex(body, pose, TwistJoints[0]);
        if(back < 0 || HandsPosed(actor, back) || Lowered(actor, back)) return false;
        var other = SideName[1 - side];
        return !HandsPosed(actor, BoneIndex(body, pose, $"j_te_{other}")) && !HandsPosed(actor, BoneIndex(body, pose, $"j_ude_b_{other}"));
    }

    /// <summary>The upper body's bones as the game has them this frame, noted as an arm's are - it's about to be turned.</summary>
    private unsafe void StartUpperBody(nint actor, Body body, hkaPose* pose, Dictionary<int, hkQsTransformf> starts) {
        var back = BoneIndex(body, pose, TwistJoints[0]);
        if(back < 0) return;
        foreach(var index in Subtree(body, pose, back)) {
            if(starts.ContainsKey(index)) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = StartAfterHands(body, actor, index, *bone);
            *bone = start;
            starts[index] = start;
        }
    }

    /// <summary>The upper body turned to help a hand get there - the head left facing as it was. Returns the chest's turn (model
    /// space).</summary>
    private unsafe Quaternion TurnUpperBody(nint actor, Body body, hkaPose* pose, Quaternion heading, Vector3 by, float outward, Dictionary<int, hkQsTransformf> starts, HashSet<int> touched) {
        if(!float.IsFinite(by.LengthSquared()) || by.LengthSquared() < 1e-6f || !Read(pose, BoneIndex(body, pose, "j_kao"), out _, out var headWas)) return Quaternion.Identity;
        var all = TurnSpine(body, pose, heading, by, outward, touched);
        MoveHungSkeletons(actor, pose, starts);
        KeepHeadOnTarget(actor, body, pose, headWas, 1f, touched);
        return all;
    }

    internal static unsafe Quaternion TurnSpine(Body body, hkaPose* pose, Quaternion heading, Vector3 by, float outward, HashSet<int> touched) {
        var all = Quaternion.Identity;
        for(var j = 0; j < TwistJoints.Length; j++) {
            var joint = BoneIndex(body, pose, TwistJoints[j]);
            if(joint < 0 || !Read(pose, joint, out var pivot, out _)) continue;
            var part = by * TwistShare[j];
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -outward * part.X) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, part.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -outward * part.Z);
            turn = Quaternion.Normalize(heading * turn * Quaternion.Inverse(heading));
            RotateSubtree(body, pose, joint, pivot, turn, touched);
            all = Quaternion.Normalize(turn * all);
        }
        return all;
    }

    /// <summary>What an arm's pose moved, noted for what comes after it this frame: the arm's its own, the rest of the body turned
    /// under it - the other hand starts from there.</summary>
    private unsafe void NotePlaced(nint actor, Body body, hkaPose* pose, int top, HashSet<int> touched, bool turned) {
        if(!handsPosedNow.TryGetValue(actor, out var posedNow)) handsPosedNow[actor] = posedNow = new HashSet<int>();
        if(!turned) { posedNow.UnionWith(touched); return; }
        NoteLowered(actor, touched);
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
            along ? Vector3.Lerp(a.FixedAt, b.FixedAt, t) : b.FixedAt, along ? Vector3.Lerp(a.FixedWay, b.FixedWay, t) : b.FixedWay, a.Swing == b.Swing ? b.Swing : Plugin.SwingBetween(a.Swing, b.Swing, t));
    }
}
