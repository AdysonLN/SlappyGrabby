using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using HandPatch = Ape.Posing.HandPatch;

namespace GrabbySlappy;

// The fingers: as an example has them, round something by its size, on the skin as it is.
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
        Vector3 At(int i) => RestTransform(pose, i).At;
        Vector3 knuckle, index, little;
        if(rest) { wrist = At(te); knuckle = At(naka); index = At(hito); little = At(ko); }
        else if(!Read(pose, te, out wrist, out _) || !Read(pose, naka, out knuckle, out _) || !Read(pose, hito, out index, out _) || !Read(pose, ko, out little, out _)) return false;
        palm = Vector3.Distance(wrist, knuckle);
        if(palm < 1e-4f) return false;
        x = (knuckle - wrist) / palm;
        var across = index - little;
        y = Vector3.Cross(across, x);
        if(y.LengthSquared() < 1e-12f) return false;
        y = Vector3.Normalize(y);
        // (which way is out of the palm: the solver's hand had y = across x x; the other hand is its mirror - which one
        // that is, checked against the palm's facing as posed, once)
        if(!rest && PalmNormal(body, pose, side, out var facing, out _, out _)) gripMirror[side] = Vector3.Dot(facing, y) < 0f ? -1 : 1;
        if(gripMirror[side] == 0) return false;
        if(gripMirror[side] < 0) y = -y;
        z = SafeNormal(across - x * Vector3.Dot(across, x) - y * Vector3.Dot(across, y), Vector3.Cross(x, y));
        return float.IsFinite(x.X + y.X + z.X);
    }

    private readonly int[] gripMirror = new int[2];   // (each hand: 1 as the solver's, -1 its mirror; 0 not known yet)

    /// <summary>Where a thing of this diameter (model space) sits in the hand as posed now: a bar - its middle line's point
    /// in the grip and its way (toward the thumb's side); a cup - its flat end's middle and the way it stands out of the
    /// palm.</summary>
    internal unsafe bool GripPlace(Body body, hkaPose* pose, int side, float diameter, bool cup, out Vector3 at, out Vector3 axis, out Vector3 fingers) {
        at = axis = fingers = default;
        if(!GripFrame(body, pose, side, false, out var wrist, out var x, out var y, out var z, out var palm)) return false;
        var p = GripPlaceAt(cup, Math.Clamp(diameter / (2.11f * palm), 0.02f, 6f));
        const float Rad = MathF.PI / 180f;
        fingers = x;
        if(cup) {
            at = wrist + x * (p[0] * palm) + y * (p[1] * palm) + z * (p[2] * palm);
            axis = SafeNormal(y + x * MathF.Sin(p[3] * Rad) + z * MathF.Sin(p[4] * Rad), y);
        } else {
            at = wrist + x * (p[0] * palm) + y * (p[1] * palm + diameter / 2);
            axis = SafeNormal(x * MathF.Sin(p[3] * Rad) + y * MathF.Sin(p[4] * Rad) + z * (MathF.Cos(p[3] * Rad) * MathF.Cos(p[4] * Rad)), z);
        }
        return true;
    }

    /// <summary>A bone's own way and pad (its local space): from the rest pose - its way to the next bone, its pad out of
    /// the palm (the thumb's: across the palm, as the solver's resting thumb).</summary>
    private unsafe (Vector3 Dir, Vector3 Pad)? GripLocal(Body body, PoseView pose, int side, string name, string? next, string? before) {
        var s = SideName[side];
        var index = BoneIndex(body, pose, $"{name}_{s}");
        if(index < 0) return null;
        var kept = Skeletons.Of(pose).GripBones;
        if(kept.TryGetValue(index, out var known)) return known;
        if(!GripFrame(body, pose, side, true, out _, out var x, out var y, out var z, out _)) return null;
        var rest = RestTransform(pose, index);
        var nextIndex = next != null ? BoneIndex(body, pose, $"{next}_{s}") : -1;
        var beforeIndex = before != null ? BoneIndex(body, pose, $"{before}_{s}") : -1;
        Vector3 dir;
        if(nextIndex >= 0) dir = RestTransform(pose, nextIndex).At - rest.At;
        else if(beforeIndex >= 0) dir = rest.At - RestTransform(pose, beforeIndex).At;   // (the last bone: on the way the one before points)
        else return null;
        dir = SafeNormal(dir, x);
        Vector3 pad;
        if(name.StartsWith("j_oya", StringComparison.Ordinal)) {
            var n0 = y * 0.25f - z;   // (the solver's resting thumb pad: (0, 0.25, -1) in the hand frame)
            pad = SafeNormal(n0 - dir * Vector3.Dot(n0, dir), y);
        } else pad = SafeNormal(y - dir * Vector3.Dot(y, dir), y);
        var back = Quaternion.Inverse(rest.Turn);
        var local = (Vector3.Transform(dir, back), Vector3.Transform(pad, back));
        kept[index] = local;
        return local;
    }

    /// <summary>The fingers and thumb round a thing of this diameter (model space), from the tables: a bar (round it) or a
    /// cup (from its flat end). <paramref name="thumbAlong"/>: a bar's thumb along it, as on a sword. Eased.</summary>
    internal unsafe bool TableGrip(nint actor, Body body, PoseView pose, int side, HashSet<int> touched, float diameter, bool cup, float dt, bool thumbAlong = false) {
        if(!GripFrame(body, pose, side, false, out _, out var x, out var y, out var z, out var palm)) return false;
        var s = SideName[side];
        var three = BoneIndex(body, pose, $"iv_naka_c_{s}") >= 0;
        var names = three ? GripBones3 : GripBones2;
        var rows = cup ? (three ? CupRows3 : CupRows2) : (three ? BarRows3 : BarRows2);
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
        Vector3 ToModel(Vector3 v) => x * v.X + y * v.Y + z * v.Z;
        for(var k = 0; k < names.Length; k++) {
            var name = names[k];
            var thumb = name.StartsWith("j_oya", StringComparison.Ordinal);
            var swapped = cup || thumb;   // (what the jump changes)
            (Vector3 Dir, Vector3 Pad) Side(bool far) {
                var useAlong = !cup && thumb && thumbAlong && !far;
                var thumbK = thumb ? (name == "j_oya_a" ? 0 : 1) : 0;
                return swapped ? GripBoneAt(rows, st.LogWidth, useAlong ? thumbK : k, useAlong, far ? jumpHi : 0f, far ? float.PositiveInfinity : jumpLo)
                               : GripBoneAt(rows, st.LogWidth, k, false);
            }
            var (dir, pad) = Side(false);
            if(swapped && st.FarMix > 0.001f) {
                var (dir2, pad2) = Side(true);
                dir = SafeNormal(Vector3.Lerp(dir, dir2, st.FarMix), dir2);
                pad = Vector3.Lerp(pad, pad2, st.FarMix);
                pad = SafeNormal(pad - dir * Vector3.Dot(pad, dir), pad2);
            }
            // (its own way and pad: to the next bone of the digit, or on from the one before)
            var stem = name[..name.LastIndexOf('_')];
            var letter = name[^1];
            var prefixB = stem.StartsWith("iv_", StringComparison.Ordinal) ? stem[3..] : stem[2..];
            string? next = letter switch {
                'a' => $"j_{prefixB}_b",
                'b' => thumb ? null : three ? $"iv_{prefixB}_c" : null,
                _ => null,
            };
            string? before = letter switch { 'b' => $"j_{prefixB}_a", 'c' => $"j_{prefixB}_b", _ => null };
            if(thumb && letter == 'b' && BoneIndex(body, pose, $"iv_oya_c_{s}") >= 0) next = "iv_oya_c";
            if(GripLocal(body, pose, side, name, next, before) is not { } local) continue;
            var index = BoneIndex(body, pose, $"{name}_{s}");
            if(!Read(pose, index, out var at, out var now)) continue;
            var wanted = TurnFrame(local.Dir, local.Pad, ToModel(dir), ToModel(pad));
            RotateSubtree(body, pose, index, at, Quaternion.Normalize(wanted * Quaternion.Inverse(now)), touched);
        }
        return true;
    }

    /// <summary>Fingering: every finger as the user's own were (<see cref="FingerHandLocals"/>), then index and middle
    /// together, their joints aimed at the hand's shape's spots for them (your model space: the middle finger's middle joint,
    /// last joint and tip - <see cref="FingerPose"/>, blended between rubbing and in her - the index's moved by
    /// <paramref name="indexBeside"/>); a hand without the last joints' bones bent at its knuckles, middle and last joints
    /// instead (radians, toward the palm).</summary>
    private unsafe void FingeringHand(Body body, PoseView pose, int side, Vector3 middleAt, Vector3 lastAt, Vector3 tipAt, Vector3 indexBeside,
                                      float knuckleBend, float middleBend, float lastBend, HashSet<int> touched) {
        // (each joint's own turn set, in the order listed - a finger's from its knuckle out: each one under the one before)
        foreach(var (joint, local) in FingerHandLocals[side]) {
            var bone = BoneIndex(body, pose, $"{joint}_{SideName[side]}");
            if(bone < 0 || bone >= pose.Skeleton->ParentIndices.Length || !Read(pose, bone, out var jointAt, out var jointTurn) ||
               !Read(pose, pose.Skeleton->ParentIndices[bone], out _, out var parentTurn)) continue;
            var wanted = Quaternion.Normalize(parentTurn * local);
            RotateSubtree(body, pose, bone, jointAt, Quaternion.Normalize(wanted * Quaternion.Inverse(jointTurn)), touched);
        }
        if(!HandFrame(body, pose, side, out var f, out var n, out var sAxis)) return;
        var s = SideName[side];
        var mirror = side == 0 ? -1f : 1f;   // (+: the little finger's side, as the shapes have it)
        var hinge = SafeNormal(Vector3.Cross(f, n), sAxis);   // (the fingers' joints: they all bend round this, toward the palm)
        Vector3 Bent(float by) => f * MathF.Cos(by) + n * MathF.Sin(by);   // (the hand's line, bent that far toward the palm)
        // (the index alongside the middle one, leaning in a little against it)
        foreach(var (finger, lean, beside) in new[] { ("hito", 0.04f, indexBeside), ("naka", 0f, Vector3.Zero) }) {
            var knuckle = BoneIndex(body, pose, $"j_{finger}_a_{s}");
            var middle = BoneIndex(body, pose, $"j_{finger}_b_{s}");
            var last = BoneIndex(body, pose, $"iv_{finger}_c_{s}");
            var leanWay = sAxis * lean * mirror;
            if(!Read(pose, knuckle, out var at, out _) || !Read(pose, middle, out var next, out _)) continue;
            // (each joint at its spot, one after another - from its own knuckle: the hand's where the arm put it)
            if(Read(pose, last, out _, out _)) {
                RotateSubtree(body, pose, knuckle, at, FromTo(next - at, middleAt + beside - at), touched);
                if(!Read(pose, middle, out var bAt, out var bTurn) || !Read(pose, last, out var cAt, out _)) continue;
                RotateSubtree(body, pose, middle, bAt, FromTo(cAt - bAt, lastAt + beside - bAt), touched);
                if(!Read(pose, middle, out bAt, out bTurn) || !Read(pose, last, out cAt, out var cTurn)) continue;
                RotateSubtree(body, pose, last, cAt, FromTo(TipWay(bAt, bTurn, cAt, cTurn), tipAt + beside - cAt), touched);
                continue;
            }
            // (no last joint's bone: bent by the shape's angles - the knuckle aimed, the middle joint turned (it holds the rest))
            var first = Bent(knuckleBend);
            RotateSubtree(body, pose, knuckle, at, FromTo(next - at, SafeNormal(first + leanWay, first)), touched);
            if(middleBend + lastBend > 0.001f && Read(pose, middle, out var bendAt, out _))
                RotateSubtree(body, pose, middle, bendAt, Quaternion.CreateFromAxisAngle(hinge, middleBend + lastBend), touched);
        }
    }
    private const float ThumbOntoShaftBend = 45f;   // (the thumb's turn onto the shaft at a full curl - degrees)   // (the shaft this much of the hand's length nearer the knuckles than the palm's middle)

    /// <summary>How much nearer the knuckles than the palm's middle a shaft this thick sits (model space) - Grip hand logic.</summary>
    private unsafe float GripAlongPalm(Body body, PoseView pose, int side, float diameter) {
        var palm = GripHandLength(body, pose, side);
        // Only the distance along the hand is needed here, not a new array of all five numbers.
        GripMix(BarRows3, MathF.Log(Math.Clamp(diameter / (2.11f * palm), 0.02f, 6f)), out var a, out var b, out var t);
        return palm * MathF.Max(0f, a.Place[0] + (b.Place[0] - a.Place[0]) * t - 0.6f);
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
        var s = SideName[side];
        var mirror = side == 0 ? -1f : 1f;   // the grip was taken from a right hand
        Vector3 InHand(Vector3 way) => Vector3.Normalize(f * way.X + n * way.Y + sAxis * way.Z * mirror);
        // a looser grip (for a thicker shaft): every joint bends less - each one only part of the way from the joint
        // before it (the knuckles from the hand); the thumb swings back out toward where it rests
        var keep = 1 - open * 0.55f;
        var before = f;                // the direction the previous joint of this finger points (ends up pointing)
        var turnSoFar = Quaternion.Identity;
        string? finger = null;
        foreach(var (joint, next, way) in joints) {
            var name = joint[..joint.LastIndexOf('_')];
            if(name != finger) { finger = name; before = f; turnSoFar = Quaternion.Identity; }
            var index = BoneIndex(body, pose, $"{joint}_{s}");
            if(!Read(pose, index, out var at, out _) || !Read(pose, BoneIndex(body, pose, $"{next}_{s}"), out var nextAt, out _)) continue;
            var wanted = InHand(way);
            if(open > 0) {
                // the thumb swings out wide - off the palm and away from the fingers
                if(name == "j_oya") wanted = Vector3.Transform(wanted, Quaternion.Slerp(Quaternion.Identity,
                    FromTo(wanted, InHand(ThumbOpen)), Math.Clamp(open * config.ThumbOpen, 0, 1)));
                else {
                    var carried = Vector3.Transform(wanted, turnSoFar);                 // after the joints before it opened
                    var opened = Vector3.Transform(before, Quaternion.Slerp(Quaternion.Identity, FromTo(before, carried), keep));
                    turnSoFar = Quaternion.Normalize(FromTo(carried, opened) * turnSoFar);
                    wanted = opened;
                }
            }
            before = wanted;
            RotateSubtree(body, pose, index, at, FromTo(nextAt - at, wanted), touched);
        }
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
    private unsafe void ExactThumb(Body body, PoseView pose, int side, Quaternion[] example, HashSet<int> touched) {
        var s = SideName[side];
        var hand = BoneIndex(body, pose, $"j_te_{s}");
        if(!Read(pose, hand, out _, out var handNow)) return;
        var carry = handNow * Quaternion.Inverse(RestTurn(pose, hand));
        string[] joints = { $"j_oya_a_{s}", $"j_oya_b_{s}" };
        for(var j = 0; j < joints.Length; j++) {
            var bone = BoneIndex(body, pose, joints[j]);
            if(!Read(pose, bone, out var at, out var now)) continue;
            var wanted = Quaternion.Normalize(carry * example[j] * RestTurn(pose, bone));
            RotateSubtree(body, pose, bone, at, Quaternion.Normalize(wanted * Quaternion.Inverse(now)), touched);
        }
    }

    private const float CurlA = 45f, CurlB = 55f, CurlMin = -0.35f, CurlMax = 1f;   // degrees per joint at curl 1

    /// <summary>The middle / tip joint's share of a curl: all of it curling in, only a little opening past straight
    /// (a finger tip can't fold back - the opening is done at the knuckle).</summary>
    /// <summary>The hand near enough the camera (and on screen) for its fingers touching the skin to be seen.</summary>
    private unsafe bool FingersSeen(Body body, PoseView pose, int side) {
        if(!Root(body.Actor, pose.Stance, out var rootAt, out var rootTurn, out var rootScale) ||
            !Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wrist, out _)) return true;
        var world = rootAt + Vector3.Transform(wrist * rootScale, rootTurn);
        if(CameraPosition(out var camera) && Vector3.Distance(camera, world) > FingerDetailDistance * MathF.Max(rootScale.Y, 0.5f)) return false;
        return GameGui.WorldToScreen(world, out _);
    }
    private const float FingerDetailDistance = 3.5f;   // metres (times the character's size)

    internal static float TipCurl(float t) => t >= 0 ? t : t * 0.25f;
    // the thumb tip's hinge (left hand), against (toward the palm's facing, across the thumb): from the example poses
    private static readonly Vector2 ThumbTipHinge = new(0.79f, 0.61f);

    private readonly List<Vector3> wrapPoints = new();
    private readonly List<bool> wrapOnTip = new();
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
        if(!HandFrame(body, pose, side, out var f, out var n, out _)) return;
        var hinge = SafeNormal(Vector3.Cross(f, n), Vector3.UnitX);   // turning round it takes the fingers toward the palm side
        var s = SideName[side];
        var useSkin = HasHandSkin(body.Actor, side);
        var dt = Math.Clamp(hold.Ghost.PreviewStep > 0f ? hold.Ghost.PreviewStep : lastDt, 0, 0.1f);
        // the camera far from the hand (or the hand off screen): nobody can see the fingers touch - no working out
        // where they would (each keeps its last curl; the plain grip if it never had one)
        var seen = FingersSeen(body, pose, side);
        var needPatch = onSkin;
        HandPatch patch = default;
        var surface = tube.Surface;
        var points = wrapPoints;
        var onB = wrapOnTip;
        // the four fingers, then the thumb (it bends across the palm: round its own line, toward the palm side)
        for(var i = 0; i <= Fingers.Length; i++) {
            var thumb = i == Fingers.Length;
            var digit = thumb ? "oya" : Fingers[i];
            int a = BoneIndex(body, pose, $"j_{digit}_a_{s}"), b = BoneIndex(body, pose, $"j_{digit}_b_{s}");
            if(!Read(pose, a, out var pivotA, out _) || !Read(pose, b, out var pivotB, out _)) continue;
            var mirrorHand = side == 0 ? -1f : 1f;
            var thumbLaid = false;
            if(thumb) {
                // tuning: where the thumb points before it's curled - spread (away from / toward the index finger, in the
                // palm's plane), lift (out of / into the palm's plane), twist (round its own length)
                var thumbDir = SafeNormal(pivotB - pivotA, f);
                var liftAxis = SafeNormal(Vector3.Cross(thumbDir, n), hinge);
                const float rad = MathF.PI / 180;
                var aim = Quaternion.CreateFromAxisAngle(n, config.ThumbSpread * rad * mirrorHand) *
                    Quaternion.CreateFromAxisAngle(liftAxis, config.ThumbLift * rad) *
                    Quaternion.CreateFromAxisAngle(thumbDir, config.ThumbTwist * rad * mirrorHand);
                if(aim != Quaternion.Identity) {
                    RotateSubtree(body, pose, a, pivotA, Quaternion.Normalize(aim), touched);
                    Read(pose, b, out pivotB, out _);
                }
                // (/slappy hand demo - resting on the skin with the open hand: the thumb laid level with the palm, that far
                // out from the fingers' way; from there it drops onto the skin (or lifts out of it) and its tip bends over it.
                // As it came - the skeleton's rest - it stood wherever that left it, with only the one bend to reach the skin)
                thumbLaid = handDemo.Now.Thumb && onSkin && !round && hold.Zone == ZoneDef.SkinZone && !(handDemo.Now.Shapes && hold.Spot.ShapeNow != null);
                if(thumbLaid) {
                    var dirNow = SafeNormal(pivotB - pivotA, f);
                    var level = dirNow - n * Vector3.Dot(dirNow, n);
                    var outWay = SafeNormal(level - f * Vector3.Dot(level, f), hinge);   // (across the palm, the thumb's side)
                    var want = SafeNormal(f * MathF.Cos(handDemo.Now.ThumbSpread * rad) + outWay * MathF.Sin(handDemo.Now.ThumbSpread * rad), dirNow);
                    RotateSubtree(body, pose, a, pivotA, FromTo(dirNow, want), touched);
                    Read(pose, b, out pivotB, out _);
                }
            }
            var digitHinge = hinge;
            var tipHinge = hinge;   // the middle / tip joint's hinge (as the digit is now, before its own curl)
            if(thumb) {
                var thumbDir = SafeNormal(pivotB - pivotA, f);
                digitHinge = SafeNormal(Vector3.Cross(thumbDir, n), hinge);
                // tuning: which way it bends (its hinge turned round its own length)
                if(config.ThumbHinge != 0)
                    digitHinge = Vector3.Transform(digitHinge, Quaternion.CreateFromAxisAngle(thumbDir, config.ThumbHinge * MathF.PI / 180 * mirrorHand));
                // the tip joint: a plain hinge fixed to the thumb (it only bends toward its pad, never sideways) - its
                // axis measured from the example poses, against the thumb's line and the palm's facing
                var towardPalm = SafeNormal(n - thumbDir * Vector3.Dot(n, thumbDir), liftAxisFor(thumbDir));
                var across = Vector3.Cross(thumbDir, towardPalm);
                tipHinge = SafeNormal(-(towardPalm * ThumbTipHinge.X + across * ThumbTipHinge.Y * (side == 0 ? 1 : -1)), digitHinge);
                // curling it must take the tip toward the palm side (as in the examples) - never back toward the nail
                var tipDir = thumbDir;
                if(Read(pose, b, out var tipFrom, out _)) {
                    var tipBone = BoneIndex(body, pose, $"iv_oya_c_{s}");
                    if(Read(pose, tipBone, out var tipTo, out _)) tipDir = SafeNormal(tipTo - tipFrom, thumbDir);
                }
                var bent = Vector3.Transform(tipDir, Quaternion.CreateFromAxisAngle(tipHinge, 0.3f));
                if(Vector3.Dot(bent - tipDir, n) < 0) tipHinge = -tipHinge;
            }
            Vector3 liftAxisFor(Vector3 d) => SafeNormal(Vector3.Cross(d, n), hinge);
            // (a thumb on the skin bends its tip round its own bone's hinge, -Z, as the game's own thumbs do on every race. Round the
            // palm's axis above it bent the other way, out and away from the fingers: the thumb stood out)
            if(thumb && thumbLaid && Read(pose, a, out _, out var thumbTurn)) tipHinge = SafeNormal(Vector3.Transform(-Vector3.UnitZ, thumbTurn), tipHinge);
            float bendA = thumb ? (thumbLaid ? MathF.Max(config.ThumbBaseBend, 40f) : config.ThumbBaseBend) : CurlA, bendB = thumb ? (thumbLaid ? 30f : 0) : CurlB;   // (the thumb's tip: as in the example)
            // the penis grip (made for the arm): the thumb closes straight onto the shaft, round the line that takes it
            // there - and far enough to, whatever its thickness (from the example's few degrees it floated off a thin
            // one, and sank into a thick one)
            if(thumb && round && AdaptiveGrip(hold) && ZoneDef.All[hold.Zone].Kind == ZoneKind.Penis) {
                var thumbLine = SafeNormal(pivotB - pivotA, f);
                var nearTip = pivotB + (pivotB - pivotA) * 0.9f;
                var off = nearTip - tube.At;
                var toAxis = -(off - tube.Dir * Vector3.Dot(off, tube.Dir));
                var ontoShaft = Vector3.Cross(thumbLine, toAxis);
                if(ontoShaft.LengthSquared() > 1e-10f) digitHinge = Vector3.Normalize(ontoShaft);
                bendA = ThumbOntoShaftBend;
            }
            // the finger's points: its skin (a few dozen), else its joints and an estimated tip
            points.Clear(); onB.Clear();
            var subB = Subtree(body, pose, b);
            var thickness = SkinTouch;
            // (where it touches is worked out every other frame - the two hands taking turns; the finger eases there
            // every frame regardless)
            var fresh = seen && (float.IsNaN(hold.Arm.CurlGoal[i]) || (hold.Ghost.PreviewStep > 0f ? hold.Ghost.PreviewWrapNow : (renderFrame + side) % 2 == 0));
            if(useSkin && fresh) {
                using var handSkin = perf.Time("wrap: hand skin");
                // (posed once, sorted by which joint each hangs off - not twice over)
                singleBone.Clear();
                foreach(var k in Subtree(body, pose, a)) singleBone.Add(k);
                fingerSkinBones.Clear();
                HandSkinOn(body, pose, body.Actor, side, singleBone, handPoints, fingerSkinBones);
                var setB = wrapTipBones;
                setB.Clear();
                foreach(var k in subB) setB.Add(k);
                var step = Math.Max(1, handPoints.Count / 16);
                for(var k = 0; k < handPoints.Count; k += step) { points.Add(handPoints[k]); onB.Add(setB.Contains(fingerSkinBones[k])); }
            }
            if(points.Count == 0 && fresh) {
                thickness = solve.FingerThick;
                var c = thumb ? -1 : BoneIndex(body, pose, $"iv_{digit}_c_{s}");
                var end = Read(pose, c, out var cAt, out _) ? cAt : pivotB + (pivotB - pivotA) * 0.8f;
                points.Add(pivotB); onB.Add(true);
                points.Add(end); onB.Add(true);
                points.Add(end + SafeNormal(end - pivotB, f) * Vector3.Distance(pivotB, end) * 0.9f); onB.Add(true);
            }
            float target;
            if(!fresh) target = float.IsNaN(hold.Arm.CurlGoal[i]) ? 0 : hold.Arm.CurlGoal[i];
            else {
            using var search = perf.Time("wrap: touch search");
            if(needPatch) { patch = contact.Patch(); needPatch = false; }
            // only the part of the digit that curling moves counts: the skin right at its knuckle sits where the palm is
            // (on the skin) whatever the curl - counting it, every curl looks "in" and the finger flew wide open
            var digitLength = 0f;
            foreach(var q in points) digitLength = MathF.Max(digitLength, Vector3.Distance(q, pivotA));
            for(var k = points.Count - 1; k >= 0 && points.Count > 2; k--)
                if(Vector3.Distance(points[k], pivotA) < digitLength * 0.35f) { points.RemoveAt(k); onB.RemoveAt(k); }
            var drawn = solve.HandDelta;   // (the drawn hand vs ours: Customize+ & co)
            float Gap(Vector3 q, in HandPatch skin) {
                q = Vector3.Transform(q, drawn);   // where that point of the finger is drawn
                return (onSkin ? contact.FingerGap(skin, q) : surface.Gap(q)) - thickness;
            }
            // how far the digit is off the skin (its nearest point; negative: in it) at a curl
            float Closest(float t, in HandPatch skin, bool stopOnContact = false) {
                var ra = Quaternion.CreateFromAxisAngle(digitHinge, t * bendA * MathF.PI / 180);
                var rb = Quaternion.CreateFromAxisAngle(SafeNormal(Vector3.Transform(tipHinge, ra), tipHinge), TipCurl(t) * bendB * MathF.PI / 180);
                var pivotBNow = pivotA + Vector3.Transform(pivotB - pivotA, ra);
                var closest = float.MaxValue;
                for(var k = 0; k < points.Count; k++) {
                    var q = pivotA + Vector3.Transform(points[k] - pivotA, ra);
                    if(onB[k]) q = pivotBNow + Vector3.Transform(q - pivotBNow, rb);
                    closest = MathF.Min(closest, Gap(q, skin));
                    if(stopOnContact && closest < 0f) break;
                }
                return closest;
            }
            // look for contact from the uncurled pose, or the closest pose when the finger can't reach
            const int Samples = 12;
            const int Refine = 6;
            float At(int k) => CurlMin + (CurlMax - CurlMin) * k / Samples;
            // test outward from zero only in the direction that can bring the finger to the skin
            var startAt = Math.Clamp((int)MathF.Round(Samples * (0 - CurlMin) / (CurlMax - CurlMin)), 0, Samples);
            var zero = At(startAt);
            var zeroGap = Closest(zero, patch);
            var previous = zero;
            target = zero;
            var bestGap = zeroGap;
            if(zeroGap >= 0f) {
                for(var k = startAt + 1; k <= Samples; k++) {
                    var next = At(k);
                    var gap = Closest(next, patch, stopOnContact: true);
                    if(!(gap >= 0f)) {
                        target = RefineTouch(previous, next, patch);
                        break;
                    }
                    if(gap < bestGap) { target = next; bestGap = gap; }
                    previous = next;
                }
            } else {
                for(var k = startAt - 1; k >= 0; k--) {
                    var next = At(k);
                    var gap = Closest(next, patch);
                    if(gap >= 0f) {
                        target = RefineTouch(next, previous, patch);
                        break;
                    }
                    if(gap > bestGap + 0.001f) { target = next; bestGap = gap; }
                    previous = next;
                }
            }

            float RefineTouch(float clear, float blocked, in HandPatch skin) {
                for(var r = 0; r < Refine; r++) {
                    var mid = (clear + blocked) / 2;
                    if(Closest(mid, skin, stopOnContact: true) >= 0f) clear = mid;
                    else blocked = mid;
                }
                return clear;
            }
            hold.Arm.CurlGoal[i] = target;
            }
            // eased: opening (getting out of the skin) quicker than closing
            var rate = target < hold.Arm.Curl[i] ? 22f : 10f;
            hold.Arm.Curl[i] += (target - hold.Arm.Curl[i]) * (1 - MathF.Exp(-dt * rate));
            var t = hold.Arm.Curl[i];
            if(MathF.Abs(t) < 1e-4f) continue;
            var baseTurn = Quaternion.CreateFromAxisAngle(digitHinge, t * bendA * MathF.PI / 180);
            RotateSubtree(body, pose, a, pivotA, baseTurn, touched);
            if(Read(pose, b, out var bNow, out _))
                RotateSubtree(body, pose, b, bNow, Quaternion.CreateFromAxisAngle(SafeNormal(Vector3.Transform(tipHinge, baseTurn), tipHinge), TipCurl(t) * bendB * MathF.PI / 180), touched);
        }
    }
    private readonly HashSet<int> singleBone = new();
    internal readonly List<Vector3> handPoints = new();   // how much of the part's bone turn the hand follows

    // the thumb opened wide, in the hand frame (right hand): forward, off the palm, out to the side
    private static readonly Vector3 ThumbOpen = Vector3.Normalize(new(0.5f, -0.1f, -0.86f));

    /// <summary>Sets every finger joint exactly as in an example pose (relative to the hand as it is now).</summary>
    private unsafe void ExactHand(Body body, PoseView pose, int side, (string Joint, Quaternion K)[] joints, HashSet<int> touched) {
        var s = SideName[side];
        var hand = BoneIndex(body, pose, $"j_te_{s}");
        if(!Read(pose, hand, out _, out var handNow)) return;
        var carry = handNow * Quaternion.Inverse(RestTurn(pose, hand));
        foreach(var (joint, k) in joints) {
            var bone = BoneIndex(body, pose, $"{joint}_{s}");
            if(!Read(pose, bone, out var at, out var now)) continue;
            var wanted = Quaternion.Normalize(carry * k * RestTurn(pose, bone));
            RotateSubtree(body, pose, bone, at, Quaternion.Normalize(wanted * Quaternion.Inverse(now)), touched);
        }
    }
}

internal sealed partial class Rig {
    internal readonly Dictionary<int, (Vector3 Dir, Vector3 Pad)> GripBones = new();   // (GripLocal)
}
