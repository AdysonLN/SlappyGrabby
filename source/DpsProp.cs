using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The DPS test prop: a pink toy of its own, on your screen only, to see how your spots take one while you set them up -
// no second player needed. Its model is one of the plugin's own, like the leashes and the phone (LeashFiles/
// m8146b0001_dpsprop.mdl - a body's own shaft, weighted as it was to its six bones, with a toy's flared base in place of
// the rest - on the leash's skeleton: j_leash_00 the base, j_leash_01..06 the six joints). Shown, it goes in and out of the spot picked by itself - or each of your
// spots in turn - bent exactly as a pair's would, and you react to it as to a pair's: jiggle, impacts, sounds, moans, face.
public sealed partial class Plugin {
    internal const string DpsPropType = "dpsprop";
    private static readonly nint DpsPropSlot = 2;
    private double dpsPropAutoAt;   // (kept with the leashes' stand-ins, as the phone's is)
    internal bool dpsPropOn;
    private double dpsPropAutoPhase;      // (how far through the sequence: in strokes)
    private int dpsPropAutoHole = -1;     // (the spot it's in right now, cycling)
    private const int DpsPropStrokesEach = 6;   // (strokes into each spot before the next, cycling)
    internal int dpsPropHole { get => config.DpsToyHole; set => config.DpsToyHole = value; }   // (saved: Settings)
    internal float DpsPropFar = -0.07f, DpsPropHigh = 0.406f, DpsPropSide, DpsPropTilt = -46f, DpsPropTurn = -180f, DpsPropSize = 1f;
    // where it stands for each spot as it comes: in front / behind, height, left / right, tilt, turn, size
    private static readonly float[][] DpsPropPlaces = {
        new[] { 0.047f, 0.416f, 0f, -75f, 0f, 0.9f },      // pussy: under you, pointing up
        new[] { -0.07f, 0.406f, 0f, -46f, -180f, 0.9f },   // butthole: behind you, pointing up and in
        new[] { 0.105f, 0.982f, 0f, 0f, 0f, 0.8f },       // mouth: in front of your face
    };

    /// <summary>A spot's own offset for the prop (right, up, forward - metres, in your body's directions).</summary>
    internal Vector3 DpsPropOffset(int hole) {
        var o = config.DpsPropOffsets;
        return o != null && hole is >= 0 and <= 3 && o.Length >= hole * 6 + 6 ? new Vector3(o[hole * 6], o[hole * 6 + 1], o[hole * 6 + 2]) : Vector3.Zero;
    }

    // (where it sits for each spot as it comes - what the sliders' 0 is: pussy, butthole, mouth; right, up, forward (m) and
    // tilt, turn, roll (deg))
    private static readonly Vector3[] DpsPropBaseAt = { new(0f, 0.007f, 0f), new(0f, 0.02f, 0f), new(0f, 0f, -0.05f), Vector3.Zero };
    private static readonly Vector3[] DpsPropBaseAngles = { new(0f, 0f, -65f), new(0f, 0f, -65f), Vector3.Zero, Vector3.Zero };
    private Vector3 DpsPropOffsetUsed(int hole) => DpsPropOffset(hole) + (hole is >= 0 and <= 3 ? DpsPropBaseAt[hole] : Vector3.Zero);
    private Vector3 DpsPropAnglesUsed(int hole) => DpsPropAngles(hole) + (hole is >= 0 and <= 3 ? DpsPropBaseAngles[hole] : Vector3.Zero);

    // (in your hands: the toy held up in front of you - not going in anywhere - your own hands stroking it as a pair's;
    // 3 the left hand, 4 the right, 5 both. Your screen only: nothing of it is sent)
    internal const int DpsPropLeftHand = 3, DpsPropRightHand = 4, DpsPropBothHands = 5;
    internal bool DpsPropInHands => dpsPropOn && config.DpsToyHole is DpsPropLeftHand or DpsPropRightHand or DpsPropBothHands;

    /// <summary>The toy's shaft, for your hands to hold: the stand-in it's on, its joints and tip (world) and how thick.</summary>
    internal sealed class PropShaft {
        public nint Actor;
        public Vector3[] Points = Array.Empty<Vector3>();
        public Quaternion Turn = Quaternion.Identity;
        public float Radius = 0.016f;
    }
    private volatile PropShaft? propShaft;   // (set each bone update while it's in your hands - swapped whole, read from anywhere)

    /// <summary>The toy's shaft if this is the toy in your hands now.</summary>
    private PropShaft? PropShaftOf(nint actor) => propShaft is { } p && p.Actor == actor && actor != 0 ? p : null;

    /// <summary>...and its turn: tilted (up / down), turned (left / right) and rolled round itself - degrees.</summary>
    internal Vector3 DpsPropAngles(int hole) {
        var o = config.DpsPropOffsets;
        return o != null && hole is >= 0 and <= 3 && o.Length >= hole * 6 + 6 ? new Vector3(o[hole * 6 + 3], o[hole * 6 + 4], o[hole * 6 + 5]) : Vector3.Zero;
    }

    internal void SetDpsPropOffset(int hole, Vector3 by, Vector3 angles) {
        if(hole is < 0 or > 3) return;
        if(config.DpsPropOffsets is not { Length: 24 }) {
            var grown = new float[24];
            if(config.DpsPropOffsets != null) Array.Copy(config.DpsPropOffsets, grown, Math.Min(config.DpsPropOffsets.Length, 24));
            config.DpsPropOffsets = grown;
        }
        var o = config.DpsPropOffsets;
        o[hole * 6] = by.X; o[hole * 6 + 1] = by.Y; o[hole * 6 + 2] = by.Z;
        o[hole * 6 + 3] = angles.X; o[hole * 6 + 4] = angles.Y; o[hole * 6 + 5] = angles.Z;
    }

    /// <summary>That offset in the world: your right, up and forward, as you're turned.</summary>
    internal static Vector3 DpsPropOffsetWorld(Vector3 by, Quaternion turn) =>
        Vector3.Transform(new Vector3(-by.X, by.Y, by.Z), turn);   // (the game's x is left: right is -x)

    /// <summary>Your head's directions in the world: the body's, turned as the head's turned from how it rests (looking
    /// left, up, tilted) - the body's alone if the head can't be read.</summary>
    private unsafe Quaternion DpsPropHeadFrame(nint actor, Quaternion bodyTurn) {
        var pose = Pose(actor, out _);
        if(pose == null) return bodyTurn;
        var head = BoneIndex(HandBody(actor), pose, "j_kao");
        if(head < 0 || !Read(pose, head, out _, out var headTurn) || !ReferenceModelTurn(pose, head, out var rest)) return bodyTurn;
        var lean = Quaternion.Normalize(headTurn * Quaternion.Inverse(rest));
        return float.IsFinite(lean.W) ? Quaternion.Normalize(bodyTurn * lean) : bodyTurn;
    }

    /// <summary>Your hips in the world and their directions: the body's, turned as the hips are turned from how they rest
    /// (bent over, leaning, swaying in an animation) - false if they can't be read.</summary>
    private unsafe bool DpsPropHipFrame(nint actor, Vector3 rootAt, Quaternion bodyTurn, Vector3 rootScale, out Vector3 hipAt, out Quaternion frame) {
        hipAt = rootAt;
        frame = bodyTurn;
        var pose = Pose(actor, out _);
        if(pose == null) return false;
        var hip = BoneIndex(HandBody(actor), pose, "j_kosi");
        if(hip < 0 || !Read(pose, hip, out var at, out var hipTurn) || !ReferenceModelTurn(pose, hip, out var rest)) return false;
        var lean = Quaternion.Normalize(hipTurn * Quaternion.Inverse(rest));
        if(!float.IsFinite(lean.W) || !float.IsFinite(at.X)) return false;
        hipAt = rootAt + Vector3.Transform(at * rootScale, bodyTurn);
        frame = Quaternion.Normalize(bodyTurn * lean);
        return true;
    }

    // (the toy in your hands, tugged by them: bent toward you and back as a body's shaft bobs with a stroking hand)
    internal volatile float dpsPropTug;          // (what the hands pull it by now - set with their strokes)
    private float propBend, propBendSpeed;
    private double propBendAt;

    /// <summary>The prop put where it stands, as it comes, for the spot picked.</summary>
    internal void DpsPropPlaceFor(int hole) {
        dpsPropHole = hole;
        if(hole is < 0 or > 2) return;
        var p = DpsPropPlaces[hole];
        DpsPropFar = p[0]; DpsPropHigh = p[1]; DpsPropSide = p[2]; DpsPropTilt = p[3]; DpsPropTurn = p[4]; DpsPropSize = p[5];
    }

    // (where the shaft's fifteen joints rest in the model - x left, y up, z forward: evenly along the line to the tip,
    // from just behind its base - and the tip, where the model's skin ends. j_leash_01..15 sit on them, j_leash_00 with the first)
    private static readonly Vector3[] DpsPropJoints = {
        new(0f, 0f, 0f), new(0f, 0.00689f, 0.02991f), new(0f, 0.01378f, 0.05983f), new(0f, 0.02485f, 0.08987f), new(0f, 0.03593f, 0.11991f), new(0f, 0.04573f, 0.14294f),
    };
    private static readonly Vector3 DpsPropTip = new(0f, 0.06707f, 0.19309f);
    private const int DpsPropJointCount = 6;
    private string DpsPropLook => LookKey(DpsPropType, "silver", new Vector3(1f, 0.22f, 0.62f));   // (bright pink)

    /// <summary>The in / out sequence's depth now (metres past the spot's opening: under 0 still outside) and the spot it's
    /// in - none (-1) when there's no spot set up to go into.</summary>
    private float DpsPropAutoDepth(double dt, float size, out int hole) {
        dpsPropAutoPhase += dt * Math.Clamp(config.DpsToySpeed, 5f, 150f) / 60.0;
        // (the spot: the one picked - or each of yours set up, in turn, a few strokes each)
        hole = -1;
        if(dpsPropHole is >= 0 and <= 2) hole = MyHole(dpsPropHole) is { Set: true } ? dpsPropHole : -1;
        else {
            var set = new System.Collections.Generic.List<int>();
            foreach(var h in new[] { 0, 1, 2 }) if(MyHole(h) is { Set: true }) set.Add(h);
            if(set.Count > 0) hole = set[(int)(dpsPropAutoPhase / DpsPropStrokesEach) % set.Count];
        }
        dpsPropAutoHole = hole;
        // (one stroke: in, a moment deep, out, a moment out - eased)
        var t = (float)(dpsPropAutoPhase - Math.Floor(dpsPropAutoPhase));
        float x;
        if(t < 0.4f) x = SmoothStep(t / 0.4f);
        else if(t < 0.5f) x = 1f;
        else if(t < 0.9f) x = 1f - SmoothStep((t - 0.5f) / 0.4f);
        else x = 0f;
        // (from just outside to most of its length in - the mouth not as deep)
        var deep = (hole == 2 ? 0.10f : 0.14f) * size;
        return -0.04f * size + (deep + 0.04f * size) * x;
    }

    /// <summary>A bone of the prop's skeleton as it rests, in the model's space (its parents' rests on top of its own).</summary>
    internal static unsafe (Vector3 At, Quaternion Turn) DpsPropRest(hkaPose* pose, int index) {
        var skeleton = pose->Skeleton;
        var at = Vector3.Zero;
        var turn = Quaternion.Identity;
        var chain = new System.Collections.Generic.List<int>();
        for(var i = index; i >= 0 && chain.Count < 64; i = skeleton->ParentIndices[i]) chain.Add(i);
        for(var c = chain.Count - 1; c >= 0; c--) {
            var local = skeleton->ReferencePose[chain[c]];
            var t = new Vector3(local.Translation.X, local.Translation.Y, local.Translation.Z);
            var q = new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W);
            at += Vector3.Transform(t, turn);
            turn = Quaternion.Normalize(turn * q);
        }
        return (at, turn);
    }

    /// <summary>Every frame (render): the prop where the sliders have it, bent into the spot picked.</summary>
    // (the prop in one of your spots this frame - and which: your own reactions to it, as to a pair's - moans, your face,
    // the jiggle, the sounds, the opening; never counted in your stats)
    internal volatile int dpsPropInto = -1;
    private nint dpsPropActor;

    internal volatile int dpsPropShown = -1;
    private nint dpsPropHandActor;   // (the toy's stand-in while it's in your hands - kept, not cleared each bone update)   // (the spot it's at - in or not: the main window's Right now)
    internal float dpsPropDeep;
    // (the spot it's working, in or out, and when last seen there - steady for the face and moans: the rest are cleared
    // at the start of each frame's go, and the toy's all the way out between strokes)
    private volatile int dpsPropSpot = -1;
    private double dpsPropSpotSeen = -10;

    /// <summary>The spot the test toy is going in and out of right now (0 to 2) - for the whole time, as a pair's DPS is,
    /// not just while it's in; -1: none.</summary>
    private int DpsPropWorking() => dpsPropOn && clock.Elapsed.TotalSeconds - dpsPropSpotSeen < 0.5 ? dpsPropSpot : -1;

    private unsafe void ApplyDpsProp() {
        dpsPropActor = 0;
        dpsPropInto = -1;
        dpsPropShown = -1;
        dpsPropDeep = 0f;
        // (not there this frame, whyever: nothing for the hands to hold either - kept, they went on holding a toy that was gone)
        void NoneInHands() { propShaft = null; dpsPropHandActor = 0; }
        if(!dpsPropOn || !config.DpsOn || SelfLalafell || SelfActor() is not { } self) { NoneInHands(); return; }
        var rest = DpsPropJoints;
        if(!Root(self.Address, out var at, out var turn, out var selfScale)) { NoneInHands(); return; }
        WantLeashActor(self.Address, DpsPropSlot, DpsPropLook);
        var prop = LeashActorOf(self.Address, DpsPropSlot);
        if(prop == 0) { NoneInHands(); return; }
        var pose = MinionPose(prop, out var skeleton);
        if(pose == null || skeleton == null) { NoneInHands(); return; }
        const float deg = MathF.PI / 180;
        // (as big as a body's own: the model's one - grown with your own size, as a character's is)
        var size = Math.Clamp(MathF.Max(selfScale.Y, 0.3f) * Math.Clamp(config.DpsToySize, 0.3f, 3f), 0.2f, 4f);   // (and the size slider on top)
        const int J = DpsPropJointCount;
        // where it stands: in front of you, pointing back at you - as the sliders have it
        var baseAt = at + Vector3.Transform(Vector3.UnitZ, turn) * DpsPropFar + Vector3.UnitY * DpsPropHigh + Vector3.Transform(Vector3.UnitX, turn) * DpsPropSide;
        var baseTurn = Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI + DpsPropTurn * deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, DpsPropTilt * deg));
        var into = dpsPropHole;
        var inHands = DpsPropInHands;
        if(!inHands) NoneInHands();
        if(inHands) {
            // (in your hands: held up in front of your hips, standing up and leaning a little away - moved and turned as set;
            // going with your hips as you're animated, so the hands stay on it)
            var tall = MathF.Max(selfScale.Y, 0.3f);
            var hipsRead = DpsPropHipFrame(self.Address, at, turn, selfScale, out var hipAt, out var hipFrame);
            var frame = hipsRead ? hipFrame : turn;
            var bodyUp = Vector3.Transform(Vector3.UnitY, frame);
            var bodyFront = Vector3.Transform(Vector3.UnitZ, frame);
            var bodyLeft = Vector3.Transform(Vector3.UnitX, frame);
            var spotAt = (hipsRead ? hipAt + bodyFront * (0.30f * tall) : at + bodyUp * (0.92f * tall) + bodyFront * (0.32f * tall))
                + DpsPropOffsetWorld(DpsPropOffsetUsed(3), frame);
            var angles = DpsPropAnglesUsed(3) * deg;
            var way = SafeNormal(bodyUp * MathF.Cos(25f * deg) + bodyFront * MathF.Sin(25f * deg), bodyUp);
            way = SafeNormal(Vector3.Transform(way, Quaternion.CreateFromAxisAngle(bodyUp, angles.Y) * Quaternion.CreateFromAxisAngle(bodyLeft, angles.X)), way);
            var axis = Vector3.Normalize(DpsPropTip);
            var lie = FromTo(axis, way);
            var wantUp = -bodyFront - way * Vector3.Dot(-bodyFront, way);
            var modelUp = Vector3.Transform(Vector3.Normalize(Vector3.UnitY - axis * Vector3.Dot(Vector3.UnitY, axis)), lie);
            if(wantUp.LengthSquared() > 1e-8f) {
                wantUp = Vector3.Normalize(wantUp);
                var spin = MathF.Atan2(Vector3.Dot(way, Vector3.Cross(modelUp, wantUp)), Vector3.Dot(modelUp, wantUp));
                lie = Quaternion.CreateFromAxisAngle(way, spin) * lie;
            }
            lie = Quaternion.CreateFromAxisAngle(way, angles.Z) * lie;
            baseTurn = Quaternion.Normalize(lie);
            // (its middle where it's held: the base half its length below)
            baseAt = spotAt - Vector3.Transform(DpsPropTip * size * 0.5f, baseTurn);
            into = config.DpsToyHole;
            dpsPropShown = into;
            dpsPropActor = prop;
            dpsPropHandActor = prop;
        } else
        // (the in / out sequence: lined up on the spot's way in, its tip as deep as the stroke has it)
        {
            var now = clock.Elapsed.TotalSeconds;
            var dt = dpsPropAutoAt > 0 ? Math.Clamp(now - dpsPropAutoAt, 0, 0.1) : 0;
            dpsPropAutoAt = now;
            var depth = DpsPropAutoDepth(dt, size, out into);
            if(into >= 0 && MyHole(into) is { Set: true } h && DpsHoleWorld(self.Address, into, h, out var opening, out var way)) {
                // (the mouth: everything in the head's own directions - turned with the head, not just the body)
                var frame = into == 2 ? DpsPropHeadFrame(self.Address, turn) : turn;
                opening += DpsPropOffsetWorld(DpsPropOffsetUsed(into), frame);   // (this spot's own offset for the prop)
                // (the way it comes: straight on along the way in - the mouth: from in front of the face, as someone's would)
                way = into == 2 ? SafeNormal(-Vector3.Transform(Vector3.UnitZ, frame), Vector3.UnitZ) : SafeNormal(way, Vector3.UnitZ);
                // (tilted and turned as set for this spot - in your body's own directions)
                var angles = DpsPropAnglesUsed(into) * deg;
                var bodyUp = Vector3.Transform(Vector3.UnitY, frame);
                var bodyFront = Vector3.Transform(Vector3.UnitZ, frame);
                var bodyLeft = Vector3.Transform(Vector3.UnitX, frame);
                way = SafeNormal(Vector3.Transform(way, Quaternion.CreateFromAxisAngle(bodyUp, angles.Y) * Quaternion.CreateFromAxisAngle(bodyLeft, angles.X)), way);
                // (laid along it the same way round every time, whichever way you face: its top toward your head - coming
                // up from below, toward your front (the pussy) or your back (the butthole) - then rolled as set)
                var axis = Vector3.Normalize(DpsPropTip);
                var lie = FromTo(axis, way);
                var wantUp = MathF.Abs(Vector3.Dot(way, bodyUp)) > 0.7f ? (into == 1 ? -bodyFront : bodyFront) : bodyUp;
                wantUp = wantUp - way * Vector3.Dot(wantUp, way);
                var modelUp = Vector3.Transform(Vector3.Normalize(Vector3.UnitY - axis * Vector3.Dot(Vector3.UnitY, axis)), lie);
                if(wantUp.LengthSquared() > 1e-8f) {
                    wantUp = Vector3.Normalize(wantUp);
                    var spin = MathF.Atan2(Vector3.Dot(way, Vector3.Cross(modelUp, wantUp)), Vector3.Dot(modelUp, wantUp));
                    lie = Quaternion.CreateFromAxisAngle(way, spin) * lie;
                }
                lie = Quaternion.CreateFromAxisAngle(way, angles.Z) * lie;
                baseTurn = Quaternion.Normalize(lie);
                var tipWant = opening + way * depth;
                baseAt = tipWant - Vector3.Transform(DpsPropTip * size, baseTurn);
            }
        }
        var points = new Vector3[J];
        var turns = new Quaternion[J];
        var shrink = new float[J];   // (each joint's own skin: smaller when pushed in past the point)
        for(var i = 0; i < J; i++) { points[i] = baseAt + Vector3.Transform(rest[i] * size, baseTurn); turns[i] = baseTurn; shrink[i] = 1; }
        var tipAt = baseAt + Vector3.Transform(DpsPropTip * size, baseTurn);
        // the bend: the same as a body's shaft (Dps.cs), on these points
        if(into is >= 0 and <= 2 && MyHole(into) is { Set: true } hole && DpsHoleWorld(self.Address, into, hole, out var entry, out _, out var midAt, out var insideAt)) {
            // (the spot itself where it is: the offsets move only where the prop comes from - whether it reaches, how deep,
            // and everything you feel of it, measured from the real spot, as a pair's is)
            var along = new float[J];
            for(var i = 1; i < J; i++) along[i] = along[i - 1] + Vector3.Distance(points[i], points[i - 1]);
            var tip = Vector3.Distance(tipAt, points[J - 1]);
            var length = along[J - 1] + tip;
            var toEntry = entry - points[0];
            var far = toEntry.Length();
            if(length > 0.01f && far > 1e-4f && float.IsFinite(far)) {
                var weight = SmoothStep(Math.Clamp((2.2f * length - far) / (0.95f * length), 0f, 1f));
                // (your reactions to it, as to a pair's shaft: the jiggle, impacts and their sounds, moans, the opening / mouth)
                dpsPropActor = prop;
                if(weight > 0.5f && length - far > 0f) dpsPropInto = into;
                dpsPropShown = into;
                dpsPropSpot = into;
                dpsPropSpotSeen = clock.Elapsed.TotalSeconds;
                dpsPropDeep = MathF.Max(0f, (length - far) * weight);
                JiggleNote(prop, self.Address, into, far, length, weight, toEntry, entry, Vector3.Distance(entry, midAt) + Vector3.Distance(midAt, insideAt));
                if(into == 2) MouthNote(self.Address, length - far, weight);
                else HoleNote(self.Address, into, length - far, weight, 1f);
                var from = points[0];
                var line = new[] { from, entry, midAt, insideAt };
                Vector3 Path(float s) => DpsPath(line, length * 0.22f, s);
                // (what's past the point between: pushed into itself there and shrunk away, as a body's is)
                var room = far + Vector3.Distance(midAt, entry);
                float Pushed(float s) => s <= room ? s : s + (room + (s - room) * DpsPastStop - s) * weight;
                for(var i = 0; i < J && weight > 0.001f; i++) {
                    var end = i < J - 1 ? along[i + 1] : along[i] + tip;
                    var now = (i < J - 1 ? points[i + 1] : tipAt) - points[i];
                    var want = Path(Pushed(end)) - points[i];
                    if(now.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) continue;
                    var bend = Quaternion.Slerp(Quaternion.Identity, FromTo(now, want), weight);
                    for(var j = i + 1; j < J; j++) points[j] = points[i] + Vector3.Transform(points[j] - points[i], bend);
                    tipAt = points[i] + Vector3.Transform(tipAt - points[i], bend);
                    for(var j = i; j < J; j++) turns[j] = Quaternion.Normalize(bend * turns[j]);
                    var span = end - along[i];
                    if(span < 1e-5f || end <= room) continue;
                    var kept = Math.Clamp((Pushed(end) - Pushed(along[i])) / span, 0.02f, 1f);
                    var slide = ((i < J - 1 ? points[i + 1] : tipAt) - points[i]) * (kept - 1);
                    for(var j = i + 1; j < J; j++) points[j] += slide;
                    tipAt += slide;
                    shrink[i] = MathF.Max(kept, DpsSmallest);
                }
            }
        }
        // (in your hands: tugged by the strokes - a spring bending it toward you and back, as a body's shaft bobs)
        if(inHands) {
            var now = clock.Elapsed.TotalSeconds;
            var bendDt = (float)Math.Clamp(propBendAt > 0 ? now - propBendAt : 0, 0, 0.05);
            propBendAt = now;
            var want = Math.Clamp(dpsPropTug, -0.06f, 0.06f) * 9f;   // (radians: about 15 degrees at a hard pull)
            var w = 2f * MathF.PI * 3f;
            const int steps = 2;
            for(var n = 0; n < steps && bendDt > 0; n++) {
                var h = bendDt / steps;
                propBendSpeed += (-w * w * (propBend - want) - 2f * 0.35f * w * propBendSpeed) * h;
                propBend += propBendSpeed * h;
            }
            if(!float.IsFinite(propBend + propBendSpeed)) propBend = propBendSpeed = 0;
            var shaftDir = SafeNormal(tipAt - points[0], Vector3.UnitY);
            var bodyUpNow = Vector3.Transform(Vector3.UnitY, turn);
            var toward = bodyUpNow - shaftDir * Vector3.Dot(bodyUpNow, shaftDir);
            if(toward.LengthSquared() < 1e-4f) toward = -Vector3.Transform(Vector3.UnitZ, turn) - shaftDir * Vector3.Dot(-Vector3.Transform(Vector3.UnitZ, turn), shaftDir);
            var bendAxis = SafeNormal(Vector3.Cross(shaftDir, toward), Vector3.UnitX);
            // (pulled a little along with the hand too)
            var slideBy = shaftDir * Math.Clamp(dpsPropTug, -0.06f, 0.06f) * 0.25f;
            for(var i = 0; i < J; i++) points[i] += slideBy;
            tipAt += slideBy;
            baseAt += slideBy;
            // (the bend spread along it, joint by joint)
            if(MathF.Abs(propBend) > 1e-4f)
                for(var i = 0; i < J; i++) {
                    var q = Quaternion.CreateFromAxisAngle(bendAxis, propBend / J);
                    for(var j = i + 1; j < J; j++) points[j] = points[i] + Vector3.Transform(points[j] - points[i], q);
                    tipAt = points[i] + Vector3.Transform(tipAt - points[i], q);
                    for(var j = i; j < J; j++) turns[j] = Quaternion.Normalize(q * turns[j]);
                }
        }
        // (in your hands: the shaft as it stands, for the hands to hold - joints and tip)
        if(inHands) {
            var shaft = new Vector3[J + 1];
            for(var i = 0; i < J; i++) shaft[i] = points[i];
            shaft[J] = tipAt;
            propShaft = new PropShaft { Actor = prop, Points = shaft, Turn = turn, Radius = 0.017f * size };
        }
        // onto the stand-in's bones: j_leash_00 the base, 01..15 the shaft
        if(((GameObjectStruct*)prop)->DrawObject is var shown && shown != null && !shown->IsVisible) shown->IsVisible = true;
        PlaceStandIn(prop, skeleton, baseAt, 2f);
        var root = skeleton->Transform;
        var rootAt = (Vector3)root.Position;
        Quaternion rootTurn = root.Rotation;
        var rootScale = MathF.Max(root.Scale.Y, 0.01f);
        var toModel = Quaternion.Inverse(rootTurn);
        for(var k = 0; k <= J; k++) {
            var index = LeashBone(pose, $"j_leash_{k:00}");
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            var i = Math.Max(k - 1, 0);
            // (j_leash_00: the base - as a body's hip is to its shaft: where it stands, never bent; the shaft's joints on it)
            var jointAt = points[i];
            var jointTurn = k == 0 ? baseTurn : turns[i];
            var jointRest = rest[i];
            // (the mesh sits round the shaft's own joints; the stand-in's bones rest elsewhere in its skeleton - the difference carried here)
            var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
            var grow = size * (k == 0 ? 1f : shrink[i]);
            var world = jointAt + Vector3.Transform((boneRest - jointRest) * grow, jointTurn);
            var t = Vector3.Transform(world - rootAt, toModel) / rootScale;
            var q = Quaternion.Normalize(toModel * jointTurn * boneRestTurn);
            if(!float.IsFinite(t.X) || !float.IsFinite(t.Y) || !float.IsFinite(t.Z) || !float.IsFinite(q.W)) return;
            bone->Translation.X = t.X; bone->Translation.Y = t.Y; bone->Translation.Z = t.Z; bone->Translation.W = 1;
            bone->Rotation.X = q.X; bone->Rotation.Y = q.Y; bone->Rotation.Z = q.Z; bone->Rotation.W = q.W;
            bone->Scale.X = bone->Scale.Y = bone->Scale.Z = grow / rootScale; bone->Scale.W = 1;
        }
    }
}
