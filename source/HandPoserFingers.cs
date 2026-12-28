using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using PalmAxes = Ape.Posing.PalmFrame;   // (HandPoser has one of its own: HandPoser.cs)

namespace GrabbySlappy;

// The fingers: as an example has them, round something by its size, on the skin as it is. Which shape, how far and how quickly is told here; APE's
// hand solvers (HandShapes) turn the joints (FingerBones: FingerShape.cs).
internal sealed class GripState {
    public float LogWidth = float.NaN;
    public bool Far;           // (a bar: the thumb past round it; a cup: flat)
    public float FarMix;       // (0 to 1 toward that, eased)
}

internal sealed unsafe partial class HandPoser {
    private readonly Dictionary<(nint Actor, int Side), GripState> gripStates = ByAddress.Map<(nint Actor, int Side), GripState>(k => k.Actor);

    /// <summary>The hand's frame for the tables (model space): the wrist, x to the middle knuckle, y out of the palm, z to
    /// the thumb's side; the palm's length (wrist to middle knuckle). Rest: the skeleton's rest pose.</summary>
    internal unsafe bool GripFrame(Body body, PoseView pose, int side, bool rest, out Vector3 wrist, out Vector3 x, out Vector3 y, out Vector3 z, out float palm) {
        wrist = x = y = z = default;
        palm = 0f;
        var s = SideName[side];
        int te = BoneIndex(body, pose, $"j_te_{s}"), naka = BoneIndex(body, pose, $"j_naka_a_{s}"), hito = BoneIndex(body, pose, $"j_hito_a_{s}"), ko = BoneIndex(body, pose, $"j_ko_a_{s}");
        if(te < 0 || naka < 0 || hito < 0 || ko < 0) return false;
        Vector3 knuckle, index, little;
        if(rest) (wrist, knuckle, index, little) = (RestTransform(pose, te).At, RestTransform(pose, naka).At, RestTransform(pose, hito).At, RestTransform(pose, ko).At);
        else if(!Read(pose, te, out wrist, out _) || !Read(pose, naka, out knuckle, out _) || !Read(pose, hito, out index, out _) || !Read(pose, ko, out little, out _)) return false;
        var hand = PalmAxes.From(side == 0 ? MotionSide.Left : MotionSide.Right, wrist, knuckle, index, little);
        (x, y, z, palm) = (hand.X, config.FlipPalm ? -hand.Y : hand.Y, hand.Z, hand.Length);
        return palm > 0 && float.IsFinite(x.X + y.X + z.X);
    }

    /// <summary>Where a thing of this diameter (model space) sits in the hand as posed now: a bar - its middle line's point
    /// in the grip and its way (toward the thumb's side); a cup - its flat end's middle and the way it stands out of the
    /// palm.</summary>
    internal unsafe bool GripPlace(Body body, hkaPose* pose, int side, float diameter, bool cup, out Vector3 at, out Vector3 axis, out Vector3 fingers) {
        at = axis = fingers = default;
        if(!GripFrame(body, pose, side, false, out var wrist, out var x, out var y, out var z, out var palm)) return false;
        var hand = new PalmAxes(wrist, x, y, z, palm);
        Span<float> p = stackalloc float[5];
        GripPlaceAt(cup, Math.Clamp(diameter / (2.11f * palm), 0.02f, 6f), p);
        var (forward, across) = (p[3] * (MathF.PI / 180), p[4] * (MathF.PI / 180));
        fingers = x;
        at = hand.ModelPoint(cup ? new(p[0], p[1], p[2]) : new(p[0], p[1] + diameter / 2 / palm, 0));
        axis = SafeNormal(hand.ModelDirection(cup ? new(MathF.Sin(forward), 1, MathF.Sin(across)) : new(MathF.Sin(forward), MathF.Sin(across), MathF.Cos(forward) * MathF.Cos(across))), cup ? y : z);
        return true;
    }

    /// <summary>The fingers and thumb round a thing of this diameter (model space), from the tables: a bar (round it) or a
    /// cup (from its flat end). <paramref name="thumbAlong"/>: a bar's thumb along it, as on a sword. Eased.</summary>
    internal unsafe bool TableGrip(nint actor, Body body, PoseView pose, int side, HashSet<int> touched, float diameter, bool cup, float dt, bool thumbAlong = false) {
        if(!GripFrame(body, pose, side, false, out _, out var x, out var y, out var z, out var palm)) return false;
        var width = Math.Clamp(diameter / (2.11f * palm), 0.02f, 6f);
        ByAddress.MakeRoom(gripStates, 64, (actor, side));
        if(!gripStates.TryGetValue((actor, side), out var st)) gripStates[(actor, side)] = st = new GripState();
        var want = MathF.Log(width);
        st.LogWidth = !float.IsFinite(st.LogWidth) || dt <= 0f ? want : st.LogWidth + (want - st.LogWidth) * Math.Clamp(dt * 8f, 0f, 1f);
        var w = MathF.Exp(st.LogWidth);
        // (the jump: a bar's thumb from round it to along it - a cup's whole hand from hooked to flat; picked with a margin,
        // then swapped over a moment)
        float jumpLo = cup ? 1.06f : 0.55f, jumpHi = cup ? 1.18f : 0.58f;
        if(w >= (cup ? 1.12f : 0.57f)) st.Far = true;
        else if(w <= jumpLo) st.Far = false;
        var mixWant = st.Far ? 1f : 0f;
        st.FarMix = dt <= 0f ? mixWant : st.FarMix + Math.Clamp(mixWant - st.FarMix, -dt / (cup ? 0.25f : 0.2f), dt / (cup ? 0.25f : 0.2f));
        if(FingersOf(body, pose, side) is not { } hand) return true;
        var table = GripTableOf(cup, hand.Bone((HandFinger.Middle, 2)) >= 0);
        var wide = table.Joints.Length * 6;
        Span<float> asIs = stackalloc float[wide], near = stackalloc float[wide], far = stackalloc float[wide], along = stackalloc float[12];
        table.Mix(table.Bones, w, asIs);
        table.Mix(table.Bones, MathF.Min(w, jumpLo), near);
        table.Mix(table.Bones, MathF.Max(w, jumpHi), far);
        if(!cup) table.Mix(table.ThumbAlong, MathF.Min(w, jumpLo), along);
        static (Vector3 Way, Vector3 Pad) Joint(ReadOnlySpan<float> of, int k) {
            var way = SafeNormal(new(of[k * 6], of[k * 6 + 1], of[k * 6 + 2]), Vector3.UnitX);
            var pad = new Vector3(of[k * 6 + 3], of[k * 6 + 4], of[k * 6 + 5]);
            return (way, SafeNormal(pad - way * Vector3.Dot(pad, way), Vector3.UnitY));
        }
        // (the palm turned round by hand, FlipPalm: the pads are on the other side of it then)
        var frame = new PalmAxes(default, x, y, z, 1);
        var padSide = config.FlipPalm ? -1f : 1f;
        hand.Clear();
        for(var k = 0; k < table.Joints.Length; k++) {
            if(hand.Bone(table.Joints[k]) is not (>= 0 and var bone)) continue;
            var (finger, joint) = table.Joints[k];
            var swapped = cup || finger == HandFinger.Thumb;   // (what the jump changes)
            var (way, pad) = !swapped ? Joint(asIs, k) : !cup && thumbAlong ? Joint(along, joint) : Joint(near, k);
            if(swapped && st.FarMix > 0.001f) {
                var (way2, pad2) = Joint(far, k);
                way = SafeNormal(Vector3.Lerp(way, way2, st.FarMix), way2);
                pad = Vector3.Lerp(pad, pad2, st.FarMix);
            }
            (hand.Ways[bone], hand.Rolls[bone]) = (frame.ModelDirection(way), frame.ModelDirection(pad) * padSide);
        }
        hand.AimPads(body, pose, touched);
        return true;
    }

    /// <summary>Fingering: every finger as the user's own were (<see cref="FingerHandLocals"/>), then index and middle
    /// together, their joints aimed at the hand's shape's spots for them (your model space: the middle finger's middle joint,
    /// last joint and tip - <see cref="FingerPose"/>, blended between rubbing and in her - the index's moved by
    /// <paramref name="indexBeside"/>); a hand without the last joints' bones bent at its knuckles, middle and last joints
    /// instead (radians, toward the palm).</summary>
    private unsafe void FingeringHand(Body body, PoseView pose, int side, Vector3 middleAt, Vector3 lastAt, Vector3 tipAt, Vector3 indexBeside,
                                      float knuckleBend, float middleBend, float lastBend, HashSet<int> touched) {
        if(FingersOf(body, pose, side) is not { } hand) return;
        hand.Clear();
        foreach(var (joint, local) in FingerHandLocals[side]) if(hand.Bone(FingerBones.Of(joint)) is >= 0 and var bone) hand.Turns[bone] = local;
        hand.TurnLocal(body, pose, touched);
        if(!hand.Read(pose) || !HandFrame(body, pose, side, out var f, out var n, out var sAxis)) return;
        var mirror = side == 0 ? -1f : 1f;   // (+: the little finger's side, as the shapes have it)
        var hinge = SafeNormal(Vector3.Cross(f, n), sAxis);   // (the fingers' joints: they all bend round this, toward the palm)
        Span<ReachMove> moves = stackalloc ReachMove[3];
        // (the index alongside the middle one, leaning in a little against it)
        for(var i = 0; i < 2; i++) {
            var (finger, lean, beside) = i == 0 ? (HandFinger.Index, 0.04f, indexBeside) : (HandFinger.Middle, 0f, Vector3.Zero);
            int knuckle = hand.Bone((finger, 0)), middle = hand.Bone((finger, 1));
            if(knuckle < 0) continue;
            // (each joint at its spot, one after another - from its own knuckle: the hand's where the arm put it)
            if(hand.Bone((finger, 2)) >= 0) {
                FingerBones.Put(body, pose, moves[..HandShapes.AimAt(hand.Hand, hand.Now, finger, [middleAt + beside, lastAt + beside, tipAt + beside], moves)], touched);
                continue;
            }
            // (no last joint's bone: bent by the shape's angles - the knuckle aimed, the middle joint turned (it holds the rest))
            var first = f * MathF.Cos(knuckleBend) + n * MathF.Sin(knuckleBend);   // (the hand's line, bent that far toward the palm)
            hand.Clear();
            hand.Ways[knuckle] = SafeNormal(first + sAxis * (lean * mirror), first);
            hand.Aim(body, pose, touched);
            FingerBones.Put(body, pose, moves[..HandShapes.CurlMoves([Hinge(knuckle, hinge, 0), Hinge(middle, hinge, middleBend + lastBend)], 1, moves)], touched);
        }
    }

    /// <summary>A joint that a curl turns by <paramref name="share"/> (radians at a full one), as far as the curl says.</summary>
    private static FingerConstraint Hinge(int bone, Vector3 axis, float share) => new(bone, axis, -MathF.PI, MathF.PI, share);

    private const float ThumbOntoShaftBend = 45f;   // (the thumb's turn onto the shaft at a full curl - degrees)   // (the shaft this much of the hand's length nearer the knuckles than the palm's middle)

    /// <summary>How much nearer the knuckles than the palm's middle a shaft this thick sits (model space) - Grip hand logic.</summary>
    private unsafe float GripAlongPalm(Body body, PoseView pose, int side, float diameter) {
        var palm = GripHandLength(body, pose, side);
        Span<float> place = stackalloc float[5];
        GripPlaceAt(false, Math.Clamp(diameter / (2.11f * palm), 0.02f, 6f), place);
        return palm * MathF.Max(0f, place[0] - 0.6f);
    }

    /// <summary>The hand's length: wrist to the middle finger's knuckle (your model space).</summary>
    private unsafe float GripHandLength(Body body, PoseView pose, int side) =>
        PalmNormal(body, pose, side, out _, out var fingers, out _) && float.IsFinite(fingers.X) ? Math.Clamp(fingers.Length(), 0.03f, 0.2f) : 0.08f;
    // each joint's direction in the hand frame (F, N, S)
    private static readonly (string Joint, string Next, Vector3 Way)[] GripJoints = {
        ("j_hito_a", "j_hito_b", new(0.734f, 0.628f, 0.256f)), ("j_hito_b", "iv_hito_c", new(-0.257f, 0.965f, 0.047f)),
        ("j_naka_a", "j_naka_b", new(0.76f, 0.631f, 0.154f)), ("j_naka_b", "iv_naka_c", new(-0.153f, 0.987f, 0.052f)),
        ("j_kusu_a", "j_kusu_b", new(0.732f, 0.681f, 0.019f)), ("j_kusu_b", "iv_kusu_c", new(-0.042f, 0.999f, -0.003f)),
        ("j_ko_a", "j_ko_b", new(0.748f, 0.656f, -0.102f)), ("j_ko_b", "iv_ko_c", new(0.123f, 0.989f, -0.081f)),
        ("j_oya_a", "j_oya_b", new(0.717f, 0.697f, -0.007f)),
    };

    /// <summary>The hand's frame now (model space): fingers, palm facing, side.</summary>
    internal unsafe bool HandFrame(Body body, PoseView pose, int side, out Vector3 f, out Vector3 n, out Vector3 sAxis) {
        f = n = sAxis = default;
        if(!PalmNormal(body, pose, side, out n, out var fingers, out _)) return false;
        f = Vector3.Normalize(fingers);
        sAxis = Vector3.Cross(n, f);
        return true;
    }

    /// <summary>Poses the fingers like the grip: each joint aimed the way it pointed in the animation.</summary>
    internal unsafe void GripFingersPose(Body body, PoseView pose, int side, HashSet<int> touched, float open, HandSolve? wraps = null) =>
        PoseFingers(body, pose, side, touched, open, GripJoints, wraps);

    /// <summary>The fingers' joints aimed as in an example. <paramref name="wraps"/>: the hand whose fingers then close onto what it holds (null: they stay so).
    /// (Asked for, never left over: a leash fist, a phone, someone else's hand once wrapped onto the skin of the hand posed before, with its curls,
    /// and the two took turns: every posed finger shook)</summary>
    internal unsafe void PoseFingers(Body body, PoseView pose, int side, HashSet<int> touched, float open, (string Joint, string Next, Vector3 Way)[] joints, HandSolve? wraps = null) {
        if(!HandFrame(body, pose, side, out var f, out var n, out var sAxis)) return;
        if(FingersOf(body, pose, side) is not { } hand) return;
        var mirror = side == 0 ? -1f : 1f;   // the grip was taken from a right hand
        Vector3 InHand(Vector3 way) => Vector3.Normalize(f * way.X + n * way.Y + sAxis * way.Z * mirror);
        hand.Clear();
        foreach(var (joint, next, way) in joints) {
            var bone = hand.Bone(FingerBones.Of(joint));
            if(bone < 0 || hand.Bone(FingerBones.Of(next)) < 0) continue;
            // (looser: the thumb swings out wide - off the palm and away from the fingers)
            hand.Ways[bone] = open > 0 && FingerBones.Of(joint).Finger == HandFinger.Thumb
                ? MotionMath.TurnToward(InHand(way), InHand(ThumbOpen), Math.Clamp(open * config.ThumbOpen, 0, 1), n) : InHand(way);
        }
        // a looser grip (for a thicker shaft): every joint bends less
        if(open > 0) HandShapes.Loosen(hand.Hand, hand.Ways, f, 1 - open * 0.55f);
        hand.Aim(body, pose, touched);
        // the thumb: exactly as in the example pose (its roll too, which no aiming gets right)
        var exact = joints == GripJoints ? (side == 1 ? ThumbPenisRight : ThumbPenisLeft)
            : joints == BreastGrip.Joints ? (side == 0 ? ThumbBreastLeft : ThumbBreastRight)
            : joints == ButtGrip.Joints ? (side == 0 ? ThumbButtLeft : ThumbButtRight) : null;
        if(exact != null) ExactThumb(body, pose, side, exact, touched);
        // then each finger curls as one (both joints together) until it just touches - eased, not snapped
        if(wraps != null) WrapFingers(wraps);
    }

    // ---------------------------------------------------------------- the thumb, exactly as in the examples
    // Each thumb joint's turn from the skeleton's rest pose, relative to the hand, in the game's model frame (taken from
    // the example blends: their rest vs posed bones, converted from Blender's frame). On a character: the hand's turn
    // now x the hand's rest turn undone x this x the joint's own rest turn - the example's thumb, roll and all.
    private static readonly Quaternion[] ThumbBreastLeft = { new(-0.0417f, 0.0157f, 0.0437f, 0.9981f), new(0.2747f, 0.0691f, -0.0456f, 0.9580f) };
    private static readonly Quaternion[] ThumbBreastRight = { new(-0.0542f, -0.0005f, -0.0245f, 0.9982f), new(0.0703f, -0.0417f, 0.0083f, 0.9966f) };
    private static readonly Quaternion[] ThumbButtLeft = { new(-0.0481f, 0.0285f, 0.0674f, 0.9962f), new(-0.0061f, 0.1862f, -0.0455f, 0.9814f) };
    private static readonly Quaternion[] ThumbButtRight = { new(-0.0769f, -0.0048f, -0.0415f, 0.9962f), new(-0.0393f, -0.1846f, 0.0334f, 0.9814f) };
    private static readonly Quaternion[] ThumbPenisRight = { new(0.2265f, -0.0035f, 0.0935f, 0.9695f), new(0.4295f, 0.3481f, -0.1083f, 0.8262f) };
    private static readonly Quaternion[] ThumbPenisLeft = Array.ConvertAll(ThumbPenisRight, q => new Quaternion(q.X, -q.Y, -q.Z, q.W));   // mirrored

    /// <summary>Sets the thumb's two joints exactly as in an example pose (relative to the hand as it is now).</summary>
    private static void ExactThumb(Body body, PoseView pose, int side, Quaternion[] example, HashSet<int> touched) {
        if(FingersOf(body, pose, side) is not { } hand) return;
        hand.Clear();
        for(var j = 0; j < example.Length; j++) if(hand.Bone((HandFinger.Thumb, j)) is >= 0 and var bone) hand.Turns[bone] = example[j];
        hand.Turn(body, pose, touched);
    }

    private const float CurlA = 45f, CurlB = 55f, CurlMin = -0.35f, CurlMax = 1f;   // degrees per joint at curl 1

    /// <summary>The hand near enough the camera (and on screen) for its fingers touching the skin to be seen.</summary>
    private unsafe bool FingersSeen(Body body, PoseView pose, int side) {
        if(!Root(body.Actor, pose.Stance, out var rootAt, out var rootTurn, out var rootScale) ||
            !Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wrist, out _)) return true;
        var world = rootAt + Vector3.Transform(wrist * rootScale, rootTurn);
        if(CameraPosition(out var camera) && Vector3.Distance(camera, world) > FingerDetailDistance * MathF.Max(rootScale.Y, 0.5f)) return false;
        return GameGui.WorldToScreen(world, out _);
    }
    private const float FingerDetailDistance = 3.5f;   // metres (times the character's size)

    // the thumb tip's hinge, against (toward the palm's facing, across the thumb): from the example poses
    private static readonly Vector2 ThumbTipHinge = new(0.79f, 0.61f);

    private readonly HashSet<int> wrapTipBones = new();
    /// <summary>Curls each finger (knuckle and middle joint together, like a real finger closing) until its skin -
    /// or its bones, if the hand's skin isn't known - just touches the part, then eases there. Nothing if it's on neither
    /// skin nor a shaft.</summary>
    private unsafe void WrapFingers(HandSolve solve) {
        var (contact, onSkin, round, tube) = (solve.Contact, solve.Contact.Touching, solve.Tube != null, solve.Tube.GetValueOrDefault());
        if(!round && !onSkin || !config.WrapFingers || solve.Set.Cheap) return;
        using var timing = perf.Time("hands: fingers wrap");
        var (body, side, touched, hold) = (solve.Set.Body, solve.Side, solve.Set.Touched, solve.Hold);
        var pose = solve.Set.Pose;
        if(!HandFrame(body, pose, side, out var f, out var n, out _) || FingersOf(body, pose, side) is not { } hand) return;
        var handSide = hand.Hand.Side;
        var hinge = SafeNormal(Vector3.Cross(f, n), Vector3.UnitX);   // turning round it takes the fingers toward the palm side
        var useSkin = HasHandSkin(body.Actor, side);
        var dt = Math.Clamp(hold.Ghost.PreviewStep > 0f ? hold.Ghost.PreviewStep : lastDt, 0, 0.1f);
        // the camera far from the hand (or the hand off screen): nobody can see the fingers touch - no working out
        // where they would (each keeps its last curl; the plain grip if it never had one)
        var seen = FingersSeen(body, pose, side);
        var needPatch = onSkin;
        HandPatch patch = default;
        Span<FingerSample> samples = stackalloc FingerSample[32];
        Span<ReachMove> moves = stackalloc ReachMove[2];
        // the four fingers, then the thumb (it bends across the palm: round its own line, toward the palm side)
        for(var i = 0; i <= Fingers.Length; i++) {
            var thumb = i == Fingers.Length;
            var finger = thumb ? HandFinger.Thumb : (HandFinger)(i + 1);
            int a = hand.Bone((finger, 0)), b = hand.Bone((finger, 1)), c = hand.Bone((finger, 2));
            if(a < 0) continue;
            Vector3 Line() => hand.Now[b].Position - hand.Now[a].Position;
            var (digitHinge, tipHinge) = (hinge, hinge);   // (the tip's: as the digit is now, before its own curl)
            float bendA = CurlA, bendB = CurlB;
            if(thumb) {
                // tuning: where the thumb points before it's curled - spread (away from / toward the index finger, in the
                // palm's plane), lift (out of / into the palm's plane), twist (round its own length)
                if(config.ThumbSpread != 0 || config.ThumbLift != 0 || config.ThumbTwist != 0) {
                    moves[0] = new(a, default, HandShapes.ThumbTurn(handSide, Line(), n, config.ThumbSpread, config.ThumbLift, config.ThumbTwist));
                    FingerBones.Put(body, pose, moves[..1], touched);
                    hand.Read(pose);
                }
                // (/slappy hand demo - resting on the skin with the open hand: the thumb laid level with the palm, that far
                // out from the fingers' way; from there it drops onto the skin (or lifts out of it) and its tip bends over it.
                // As it came - the skeleton's rest - it stood wherever that left it, with only the one bend to reach the skin)
                var laid = handDemo.Now.Thumb && onSkin && !round && hold.Zone == ZoneDef.SkinZone && !(handDemo.Now.Shapes && hold.Spot.ShapeNow != null);
                if(laid) {
                    hand.Clear();
                    hand.Ways[a] = HandShapes.ThumbLevel(Line(), n, f, handDemo.Now.ThumbSpread);
                    hand.Aim(body, pose, touched);
                    hand.Read(pose);
                }
                // the tip joint: a plain hinge fixed to the thumb (it only bends toward its pad, never sideways)
                (digitHinge, tipHinge) = HandShapes.ThumbHinges(handSide, Line(), c < 0 ? Line() : hand.Now[c].Position - hand.Now[b].Position, n, ThumbTipHinge, config.ThumbHinge);
                // (a thumb on the skin bends its tip round its own bone's hinge, -Z, as the game's own thumbs do on every race. Round the
                // palm's axis above it bent the other way, out and away from the fingers: the thumb stood out)
                if(laid) tipHinge = Vector3.Transform(-Vector3.UnitZ, hand.Now[a].Rotation);
                (bendA, bendB) = laid ? (MathF.Max(config.ThumbBaseBend, 40f), 30f) : (config.ThumbBaseBend, 0);   // (the thumb's tip: as in the example)
                // the penis grip (made for the arm): the thumb closes straight onto the shaft, round the line that takes it
                // there - and far enough to, whatever its thickness (from the example's few degrees it floated off a thin
                // one, and sank into a thick one)
                if(round && AdaptiveGrip(hold) && ZoneDef.All[hold.Zone].Kind == ZoneKind.Penis) {
                    if(HandShapes.HingeOnto(hand.Now[a].Position, hand.Now[b].Position, tube.At, tube.Dir, 0.9f) is var onto && onto != default) digitHinge = onto;
                    bendA = ThumbOntoShaftBend;
                }
            }
            Span<FingerConstraint> hinges = [Hinge(a, digitHinge, bendA * (MathF.PI / 180)), Hinge(b, tipHinge, bendB * (MathF.PI / 180))];
            // (where it touches is worked out every other frame - the two hands taking turns; the finger eases there
            // every frame regardless. Lying still: only as often as the skin under it's read - RestOnSkin)
            ref var goal = ref hold.Arm.CurlGoal[i];
            if(seen && (solve.Settled ? !solve.Rests : float.IsNaN(goal) || (hold.Ghost.PreviewStep > 0f ? hold.Ghost.PreviewWrapNow : (renderFrame + side) % 2 == 0))) {
                // the finger's points: its skin (a few dozen), else its joints and an estimated tip
                var count = 0;
                if(useSkin) {
                    using var handSkin = perf.Time("wrap: hand skin");
                    // (posed once, sorted by which joint each hangs off - not twice over)
                    singleBone.Clear();
                    foreach(var k in Subtree(body, pose, a)) singleBone.Add(k);
                    fingerSkinBones.Clear();
                    HandSkinOn(body, pose, body.Actor, side, singleBone, handPoints, fingerSkinBones);
                    wrapTipBones.Clear();
                    foreach(var k in Subtree(body, pose, b)) wrapTipBones.Add(k);
                    var step = Math.Max(1, handPoints.Count / 16);
                    for(var k = 0; k < handPoints.Count; k += step) {
                        var on = wrapTipBones.Contains(fingerSkinBones[k]) ? b : a;
                        samples[count++] = FingerSample.FromModel(on, hand.Now[on], handPoints[k], SkinTouch);
                    }
                }
                if(count == 0) count = HandShapes.Samples(hand.Now, a, b, thumb ? -1 : c, solve.FingerThick, missing: 0.8f, extension: 0.9f, midpoints: false, samples);
                using var search = perf.Time("wrap: touch search");
                if(needPatch) { patch = contact.Patch(); needPatch = false; }
                // (HandDelta: the drawn hand vs ours, Customize+ & co)
                var target = onSkin ? HandShapes.CurlTarget(samples[..count], hand.Now, hinges, solve.HandDelta, new FingerSkin(contact, patch), CurlMin, CurlMax, 12, 6)
                    : HandShapes.CurlTarget(samples[..count], hand.Now, hinges, solve.HandDelta, tube.Surface, CurlMin, CurlMax, 12, 6);
                if(!float.IsNaN(target)) goal = target;
            }
            ref var curl = ref hold.Arm.Curl[i];
            curl = HandShapes.EaseCurl(curl, float.IsNaN(goal) ? 0 : goal, dt);
            if(MathF.Abs(curl) >= 1e-4f) FingerBones.Put(body, pose, moves[..HandShapes.CurlMoves(hinges, curl, moves)], touched);
        }
    }

    /// <summary>The skin round the hand as APE's search asks it.</summary>
    private readonly ref struct FingerSkin(Contact contact, HandPatch patch) : IPointGap {
        private readonly HandPatch patch = patch;
        public float Gap(Vector3 point) => contact.FingerGap(patch, point);
    }

    private readonly HashSet<int> singleBone = new();
    internal readonly List<Vector3> handPoints = new();   // how much of the part's bone turn the hand follows

    // the thumb opened wide, in the hand frame (right hand): forward, off the palm, out to the side
    private static readonly Vector3 ThumbOpen = Vector3.Normalize(new(0.5f, -0.1f, -0.86f));

    /// <summary>Sets every finger joint exactly as in an example pose (relative to the hand as it is now).</summary>
    private static void ExactHand(Body body, PoseView pose, int side, (string Joint, Quaternion K)[] joints, HashSet<int> touched) {
        if(FingersOf(body, pose, side) is not { } hand) return;
        hand.Clear();
        foreach(var (joint, k) in joints) if(hand.Bone(FingerBones.Of(joint)) is >= 0 and var bone) hand.Turns[bone] = k;
        hand.Turn(body, pose, touched);
    }
}
