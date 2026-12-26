using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

/// <summary>The toy's shaft, for your hands to hold: the stand-in it's on, its joints and tip (world) and how thick.</summary>
internal sealed class PropShaft {
    public nint Actor;
    public Vector3[] Points = Array.Empty<Vector3>();
    public Quaternion Turn = Quaternion.Identity;
    public float Radius = 0.016f;
}

/// <summary>The DPS test prop: a pink toy of its own, on your screen only, to see how your spots take one while you set them up -
/// no second player needed. Its model is one of the plugin's own, like the leashes and the phone (LeashFiles/
/// m8146b0001_dpsprop.mdl - a body's own shaft, weighted as it was to its six bones, with a toy's flared base in place of
/// the rest - on the leash's skeleton: j_leash_00 the base, j_leash_01..06 the six joints). Shown, it goes in and out of the spot picked by itself - or each of your
/// spots in turn - bent exactly as a pair's would, and you react to it as to a pair's: jiggle, impacts, sounds, moans, face.</summary>
internal sealed unsafe class TestToy(Func<Settings> config, HoleSpots spots, ShaftNotes notes, TestToy.Others others) {
    /// <summary>What it asks others: whether it may be there, your spots, and its stand-in.</summary>
    /// <param name="Want">A stand-in wanted for this one, with that look.</param>
    /// <param name="StandIn">...and there. 0: not yet.</param>
    internal sealed record Others(Func<bool> May, Func<int, DpsHole> Spot, Action<nint, nint, string> Want, Func<nint, nint, nint> StandIn, Action<nint, nint, nint> Show);

    internal const string Type = "dpsprop";
    internal const nint Slot = 2;
    // (in your hands: the toy held up in front of you - not going in anywhere - your own hands stroking it as a pair's;
    // 3 the left hand, 4 the right, 5 both. Your screen only: nothing of it is sent)
    private const int LeftHand = 3, RightHand = 4, BothHands = 5;
    private const float Deg = MathF.PI / 180;

    /// <summary>Shown.</summary>
    internal bool On { get; set; }
    /// <summary>Which of your spots it goes into, or which hands hold it: 0 to 5. Under 0: each spot in turn. (Saved: Settings.)</summary>
    internal int Hole { get => config().DpsToyHole; set => config().DpsToyHole = value; }
    internal bool InHands => On && Hole is LeftHand or RightHand or BothHands;
    /// <summary>Held in that hand of yours (0 the left one), while it's in your hands.</summary>
    internal bool InHand(int side) => Hole != (side == 0 ? RightHand : LeftHand);

    // (the prop in one of your spots this frame - and which: your own reactions to it, as to a pair's - moans, your face,
    // the jiggle, the sounds, the opening; never counted in your stats)
    private volatile int into = -1, shown = -1, spot = -1;
    private volatile PropShaft? shaft;   // (set each bone update while it's in your hands - swapped whole, read from anywhere)
    private double spotSeen = -10;

    /// <summary>In this spot of yours right now. -1: none.</summary>
    internal int Into => into;
    /// <summary>The spot it's at, in or not - or the hands (3 to 5). -1: none.</summary>
    internal int Shown => shown;
    /// <summary>How deep it's in, m.</summary>
    internal float Deep { get; private set; }
    /// <summary>Its stand-in, while it's at a spot or in your hands. 0: not there.</summary>
    internal nint Actor { get; private set; }
    /// <summary>...while it's in your hands - kept, not cleared each bone update.</summary>
    internal nint HandActor { get; private set; }
    /// <summary>This is the toy in your hands.</summary>
    internal bool Held(nint actor) => actor != 0 && actor == HandActor;
    /// <summary>The toy's shaft if this is the toy in your hands now.</summary>
    internal PropShaft? ShaftOf(nint actor) => shaft is { } p && p.Actor == actor && actor != 0 ? p : null;

    /// <summary>The spot it's going in and out of right now (0 to 2) - for the whole time, as a pair's DPS is,
    /// not just while it's in; -1: none.</summary>
    // (steady for the face and moans: the rest are cleared at the start of each frame's go, and the toy's all the way out between strokes)
    internal int Working => On && clock.Elapsed.TotalSeconds - spotSeen < 0.5 ? spot : -1;

    /// <summary>Put away.</summary>
    internal void Drop() => On = false;
    /// <summary>One of your hands (0 the left one) lets go of it: down to the other hand, or put away.</summary>
    internal void Drop(int side) {
        if(Hole == BothHands) Hole = side == 0 ? RightHand : LeftHand;
        else Drop();
    }

    // (tugged by your hands: bent toward you and back as a body's shaft bobs with a stroking hand)
    private volatile float tug;
    private float bob, bobSpeed;
    private double bobAt;
    /// <summary>What your hands pull it by now, m - set with their strokes.</summary>
    internal void Tug(float by) => tug = by;

    // ---- where it sits for each spot

    // (as it comes - what the sliders' 0 is: pussy, butthole, mouth, the hands; right, up, forward (m) and tilt, turn, roll (deg))
    private static readonly Vector3[] BaseAt = { new(0f, 0.007f, 0f), new(0f, 0.02f, 0f), new(0f, 0f, -0.05f), Vector3.Zero };
    private static readonly Vector3[] BaseAngles = { new(0f, 0f, -65f), new(0f, 0f, -65f), Vector3.Zero, Vector3.Zero };

    /// <summary>A spot's own offset for the prop (right, up, forward - metres, in your body's directions).</summary>
    internal Vector3 Offset(int hole) => Set(hole, 0);
    /// <summary>...and its turn: tilted (up / down), turned (left / right) and rolled round itself - degrees.</summary>
    internal Vector3 Angles(int hole) => Set(hole, 3);
    private Vector3 Set(int hole, int from) {
        var o = config().DpsPropOffsets;
        return o != null && hole is >= 0 and <= 3 && o.Length >= hole * 6 + 6 ? new Vector3(o[hole * 6 + from], o[hole * 6 + from + 1], o[hole * 6 + from + 2]) : Vector3.Zero;
    }

    internal void SetOffset(int hole, Vector3 by, Vector3 angles) {
        if(hole is < 0 or > 3) return;
        var settings = config();
        if(settings.DpsPropOffsets is not { Length: 24 }) {
            var grown = new float[24];
            if(settings.DpsPropOffsets != null) Array.Copy(settings.DpsPropOffsets, grown, Math.Min(settings.DpsPropOffsets.Length, 24));
            settings.DpsPropOffsets = grown;
        }
        var o = settings.DpsPropOffsets;
        o[hole * 6] = by.X; o[hole * 6 + 1] = by.Y; o[hole * 6 + 2] = by.Z;
        o[hole * 6 + 3] = angles.X; o[hole * 6 + 4] = angles.Y; o[hole * 6 + 5] = angles.Z;
    }

    /// <summary>That offset in the world: your right, up and forward, as you're turned.</summary>
    private static Vector3 OffsetWorld(Vector3 by, Quaternion turn) =>
        Vector3.Transform(new Vector3(-by.X, by.Y, by.Z), turn);   // (the game's x is left: right is -x)

    /// <summary>Your head's directions in the world: the body's, turned as the head's turned from how it rests (looking
    /// left, up, tilted) - the body's alone if the head can't be read.</summary>
    private static Quaternion HeadFrame(nint actor, Quaternion bodyTurn) {
        var pose = Pose(actor, out _);
        if(pose == null) return bodyTurn;
        var head = BoneIndex(HandBody(actor), pose, "j_kao");
        if(head < 0 || !Read(pose, head, out _, out var headTurn) || !ReferenceModelTurn(pose, head, out var rest)) return bodyTurn;
        var lean = Quaternion.Normalize(headTurn * Quaternion.Inverse(rest));
        return float.IsFinite(lean.W) ? Quaternion.Normalize(bodyTurn * lean) : bodyTurn;
    }

    /// <summary>Your hips in the world and their directions: the body's, turned as the hips are turned from how they rest
    /// (bent over, leaning, swaying in an animation) - false if they can't be read.</summary>
    private static bool HipFrame(nint actor, Vector3 rootAt, Quaternion bodyTurn, Vector3 rootScale, out Vector3 hipAt, out Quaternion frame) {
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

    // ---- its strokes

    private double phaseAt;
    private double phase;                    // (how far through the sequence: in strokes)
    private const int StrokesEach = 6;       // (strokes into each spot before the next, cycling)

    /// <summary>The in / out sequence's depth now (metres past the spot's opening: under 0 still outside) and the spot it's
    /// in - none (-1) when there's no spot set up to go into.</summary>
    private float Stroke(float size, out int hole) {
        var now = clock.Elapsed.TotalSeconds;
        var dt = phaseAt > 0 ? Math.Clamp(now - phaseAt, 0, 0.1) : 0;
        phaseAt = now;
        phase += dt * Math.Clamp(config().DpsToySpeed, 5f, 150f) / 60.0;
        // (the spot: the one picked - or each of yours set up, in turn, a few strokes each)
        hole = -1;
        if(Hole is >= 0 and <= 2) hole = others.Spot(Hole) is { Set: true } ? Hole : -1;
        else {
            using var lent = Spare.List(out List<int> set);
            for(var h = 0; h < 3; h++) if(others.Spot(h) is { Set: true }) set.Add(h);
            if(set.Count > 0) hole = set[(int)(phase / StrokesEach) % set.Count];
        }
        // (one stroke: in, a moment deep, out, a moment out - eased)
        var t = (float)(phase - Math.Floor(phase));
        float x;
        if(t < 0.4f) x = SmoothStep(t / 0.4f);
        else if(t < 0.5f) x = 1f;
        else if(t < 0.9f) x = 1f - SmoothStep((t - 0.5f) / 0.4f);
        else x = 0f;
        // (from just outside to most of its length in - the mouth not as deep)
        var deep = (hole == 2 ? 0.10f : 0.14f) * size;
        return -0.04f * size + (deep + 0.04f * size) * x;
    }

    // ---- where it stands, and how it's bent

    // (where the shaft's joints rest in the model - x left, y up, z forward: evenly along the line to the tip,
    // from just behind its base - and the tip, where the model's skin ends. j_leash_01..06 sit on them, j_leash_00 with the first)
    private static readonly Vector3[] Joints = {
        new(0f, 0f, 0f), new(0f, 0.00689f, 0.02991f), new(0f, 0.01378f, 0.05983f), new(0f, 0.02485f, 0.08987f), new(0f, 0.03593f, 0.11991f), new(0f, 0.04573f, 0.14294f),
    };
    private static readonly Vector3 Tip = new(0f, 0.06707f, 0.19309f);
    private const int J = 6;
    private static string Look => LookKey(Type, "silver", new Vector3(1f, 0.22f, 0.62f));   // (bright pink)

    // (this frame's, world: its base, its joints and tip, and how much of each joint's own skin is left - smaller when pushed in past the point)
    private Vector3 baseAt, tipAt;
    private Quaternion baseTurn;
    private readonly Vector3[] points = new Vector3[J];
    private readonly Quaternion[] turns = new Quaternion[J];
    private readonly float[] along = new float[J], shrunk = new float[J];

    /// <summary>Every frame (render): the prop where the sliders have it, bent into the spot picked.</summary>
    internal void Apply() {
        Actor = 0;
        into = -1;
        shown = -1;
        Deep = 0f;
        // (not there this frame, whyever: nothing for the hands to hold either - kept, they went on holding a toy that was gone)
        if(!Ready(out var self, out var at, out var turn, out var scale, out var prop, out var pose, out var skeleton)) { NoneInHands(); return; }
        // (as big as a body's own: the model's one - grown with your own size, as a character's is)
        var tall = MathF.Max(scale.Y, 0.3f);
        var size = Math.Clamp(tall * Math.Clamp(config().DpsToySize, 0.3f, 3f), 0.2f, 4f);   // (and the size slider on top)
        var inHands = InHands;
        if(inHands) {
            StandInHands(self, at, turn, scale, tall, size);
            shown = Hole;
            Actor = HandActor = prop;
        } else {
            NoneInHands();
            var hole = StandAtSpot(self, at, turn, size);
            Straight(size);
            // (the spot itself where it is: the offsets move only where the prop comes from - whether it reaches, how deep,
            // and everything you feel of it, measured from the real spot, as a pair's is)
            if(hole is >= 0 and <= 2 && others.Spot(hole) is { Set: true } h && spots.World(self, hole, h, out var entry, out _, out var midAt, out var insideAt)) GoInto(self, prop, hole, entry, midAt, insideAt);
        }
        if(inHands) {
            Straight(size);
            Bob(turn);
            // (the shaft as it stands, for the hands to hold - joints and tip)
            var held = new Vector3[J + 1];
            points.CopyTo(held, 0);
            held[J] = tipAt;
            shaft = new PropShaft { Actor = prop, Points = held, Turn = turn, Radius = 0.017f * size };
        }
        others.Show(prop, self, Slot);
        PlaceStandIn(prop, skeleton, baseAt, 2f);
        Write(pose, skeleton, size);
    }

    private void NoneInHands() { shaft = null; HandActor = 0; }

    private bool Ready(out nint self, out Vector3 at, out Quaternion turn, out Vector3 scale, out nint prop, out hkaPose* pose, out Skeleton* skeleton) {
        (self, at, turn, scale, prop) = (0, default, default, default, 0);
        pose = null;
        skeleton = null;
        if(!On || !others.May() || SelfActor() is not { } me || !Root(me.Address, out at, out turn, out scale)) return false;
        self = me.Address;
        others.Want(self, Slot, Look);
        prop = others.StandIn(self, Slot);
        if(prop == 0) return false;
        pose = MinionPose(prop, out skeleton);
        return pose != null && skeleton != null;
    }

    /// <summary>Laid along a way, its top that way up, then rolled.</summary>
    private void Lay(Vector3 way, Vector3 up, float roll) {
        var axis = Vector3.Normalize(Tip);
        var lie = FromTo(axis, way);
        var wantUp = up - way * Vector3.Dot(up, way);
        var modelUp = Vector3.Transform(Vector3.Normalize(Vector3.UnitY - axis * Vector3.Dot(Vector3.UnitY, axis)), lie);
        if(wantUp.LengthSquared() > 1e-8f) {
            wantUp = Vector3.Normalize(wantUp);
            var spin = MathF.Atan2(Vector3.Dot(way, Vector3.Cross(modelUp, wantUp)), Vector3.Dot(modelUp, wantUp));
            lie = Quaternion.CreateFromAxisAngle(way, spin) * lie;
        }
        baseTurn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(way, roll) * lie);
    }

    /// <summary>In your hands: held up in front of your hips, standing up and leaning a little away - moved and turned as set;
    /// going with your hips as you're animated, so the hands stay on it.</summary>
    private void StandInHands(nint self, Vector3 at, Quaternion turn, Vector3 scale, float tall, float size) {
        var hipsRead = HipFrame(self, at, turn, scale, out var hipAt, out var hipFrame);
        var frame = hipsRead ? hipFrame : turn;
        var bodyUp = Vector3.Transform(Vector3.UnitY, frame);
        var bodyFront = Vector3.Transform(Vector3.UnitZ, frame);
        var bodyLeft = Vector3.Transform(Vector3.UnitX, frame);
        var middle = (hipsRead ? hipAt + bodyFront * (0.30f * tall) : at + bodyUp * (0.92f * tall) + bodyFront * (0.32f * tall))
            + OffsetWorld(Offset(3) + BaseAt[3], frame);
        var angles = (Angles(3) + BaseAngles[3]) * Deg;
        var way = SafeNormal(bodyUp * MathF.Cos(25f * Deg) + bodyFront * MathF.Sin(25f * Deg), bodyUp);
        way = SafeNormal(Vector3.Transform(way, Quaternion.CreateFromAxisAngle(bodyUp, angles.Y) * Quaternion.CreateFromAxisAngle(bodyLeft, angles.X)), way);
        Lay(way, -bodyFront, angles.Z);
        // (its middle where it's held: the base half its length below)
        baseAt = middle - Vector3.Transform(Tip * size * 0.5f, baseTurn);
    }

    /// <summary>The in / out sequence: lined up on the spot's way in, its tip as deep as the stroke has it. With no spot to go into, it stands in
    /// front of you, pointing back at you. Given back: the spot.</summary>
    private int StandAtSpot(nint self, Vector3 at, Quaternion turn, float size) {
        baseAt = at + Vector3.Transform(Vector3.UnitZ, turn) * -0.07f + Vector3.UnitY * 0.406f;
        baseTurn = Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI - 180f * Deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -46f * Deg));
        var depth = Stroke(size, out var hole);
        if(hole < 0 || others.Spot(hole) is not { Set: true } h || !spots.World(self, hole, h, out var opening, out var way)) return hole;
        // (the mouth: everything in the head's own directions - turned with the head, not just the body)
        var frame = hole == 2 ? HeadFrame(self, turn) : turn;
        opening += OffsetWorld(Offset(hole) + BaseAt[hole], frame);   // (this spot's own offset for the prop)
        // (the way it comes: straight on along the way in - the mouth: from in front of the face, as someone's would)
        way = hole == 2 ? SafeNormal(-Vector3.Transform(Vector3.UnitZ, frame), Vector3.UnitZ) : SafeNormal(way, Vector3.UnitZ);
        // (tilted and turned as set for this spot - in your body's own directions)
        var angles = (Angles(hole) + BaseAngles[hole]) * Deg;
        var bodyUp = Vector3.Transform(Vector3.UnitY, frame);
        var bodyFront = Vector3.Transform(Vector3.UnitZ, frame);
        var bodyLeft = Vector3.Transform(Vector3.UnitX, frame);
        way = SafeNormal(Vector3.Transform(way, Quaternion.CreateFromAxisAngle(bodyUp, angles.Y) * Quaternion.CreateFromAxisAngle(bodyLeft, angles.X)), way);
        // (laid along it the same way round every time, whichever way you face: its top toward your head - coming
        // up from below, toward your front (the pussy) or your back (the butthole) - then rolled as set)
        Lay(way, MathF.Abs(Vector3.Dot(way, bodyUp)) > 0.7f ? hole == 1 ? -bodyFront : bodyFront : bodyUp, angles.Z);
        baseAt = opening + way * depth - Vector3.Transform(Tip * size, baseTurn);
        return hole;
    }

    /// <summary>As it is, where it stands.</summary>
    private void Straight(float size) {
        for(var i = 0; i < J; i++) { points[i] = baseAt + Vector3.Transform(Joints[i] * size, baseTurn); turns[i] = baseTurn; shrunk[i] = 1; }
        tipAt = baseAt + Vector3.Transform(Tip * size, baseTurn);
    }

    /// <summary>The bend: the same as a body's shaft (DpsBend.cs) - and you're told of it as of a pair's.</summary>
    private void GoInto(nint self, nint prop, int hole, Vector3 entry, Vector3 midAt, Vector3 insideAt) {
        for(var i = 1; i < J; i++) along[i] = along[i - 1] + Vector3.Distance(points[i], points[i - 1]);
        var tip = Vector3.Distance(tipAt, points[J - 1]);
        var length = along[J - 1] + tip;
        var toEntry = entry - points[0];
        var far = toEntry.Length();
        if(!(length > 0.01f) || !(far > 1e-4f) || !float.IsFinite(far)) return;
        var weight = SmoothStep(Math.Clamp((2.2f * length - far) / (0.95f * length), 0f, 1f));
        // (your reactions to it, as to a pair's shaft: the jiggle, impacts and their sounds, moans, the opening / mouth)
        Actor = prop;
        if(weight > 0.5f && length - far > 0f) into = hole;
        shown = hole;
        spot = hole;
        spotSeen = clock.Elapsed.TotalSeconds;
        Deep = MathF.Max(0f, (length - far) * weight);
        notes.Jiggle(prop, self, hole, far, length, weight, toEntry, entry, Vector3.Distance(entry, midAt) + Vector3.Distance(midAt, insideAt));
        if(hole == 2) notes.Mouth(self, length - far, weight, 1f);
        else notes.Hole(self, hole, length - far, weight, 1f);
        if(weight <= 0.001f) return;
        using var lent = Spare.Array(4, out Vector3[] line);
        (line[0], line[1], line[2], line[3]) = (points[0], entry, midAt, insideAt);
        var way = new ShaftRoute(line, length * 0.22f, far, far + Vector3.Distance(midAt, entry), weight);
        for(var i = 0; i < J; i++) {
            var end = i < J - 1 ? along[i + 1] : along[i] + tip;
            var now = (i < J - 1 ? points[i + 1] : tipAt) - points[i];
            var want = way.At(end) - points[i];
            if(now.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) continue;
            var bend = Quaternion.Slerp(Quaternion.Identity, FromTo(now, want), weight);
            for(var j = i + 1; j < J; j++) points[j] = points[i] + Vector3.Transform(points[j] - points[i], bend);
            tipAt = points[i] + Vector3.Transform(tipAt - points[i], bend);
            for(var j = i; j < J; j++) turns[j] = Quaternion.Normalize(bend * turns[j]);
            var span = end - along[i];
            if(span < 1e-5f || end <= way.Room) continue;
            var kept = Math.Clamp((way.Pushed(end) - way.Pushed(along[i])) / span, 0.02f, 1f);
            var slide = ((i < J - 1 ? points[i + 1] : tipAt) - points[i]) * (kept - 1);
            for(var j = i + 1; j < J; j++) points[j] += slide;
            tipAt += slide;
            shrunk[i] = MathF.Max(kept, DpsSmallest);
        }
    }

    /// <summary>In your hands: tugged by the strokes - a spring bending it toward you and back, as a body's shaft bobs.</summary>
    private void Bob(Quaternion turn) {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(bobAt > 0 ? now - bobAt : 0, 0, 0.05);
        bobAt = now;
        var pull = Math.Clamp(tug, -0.06f, 0.06f);
        var want = pull * 9f;   // (radians: about 15 degrees at a hard pull)
        var w = 2f * MathF.PI * 3f;
        const int steps = 2;
        for(var n = 0; n < steps && dt > 0; n++) {
            var h = dt / steps;
            bobSpeed += (-w * w * (bob - want) - 2f * 0.35f * w * bobSpeed) * h;
            bob += bobSpeed * h;
        }
        if(!float.IsFinite(bob + bobSpeed)) bob = bobSpeed = 0;
        var way = SafeNormal(tipAt - points[0], Vector3.UnitY);
        var up = Vector3.Transform(Vector3.UnitY, turn);
        var toward = up - way * Vector3.Dot(up, way);
        var back = -Vector3.Transform(Vector3.UnitZ, turn);
        if(toward.LengthSquared() < 1e-4f) toward = back - way * Vector3.Dot(back, way);
        var axis = SafeNormal(Vector3.Cross(way, toward), Vector3.UnitX);
        // (pulled a little along with the hand too)
        var slide = way * pull * 0.25f;
        for(var i = 0; i < J; i++) points[i] += slide;
        tipAt += slide;
        baseAt += slide;
        if(MathF.Abs(bob) <= 1e-4f) return;
        // (the bend spread along it, joint by joint)
        var each = Quaternion.CreateFromAxisAngle(axis, bob / J);
        for(var i = 0; i < J; i++) {
            for(var j = i + 1; j < J; j++) points[j] = points[i] + Vector3.Transform(points[j] - points[i], each);
            tipAt = points[i] + Vector3.Transform(tipAt - points[i], each);
            for(var j = i; j < J; j++) turns[j] = Quaternion.Normalize(each * turns[j]);
        }
    }

    /// <summary>Onto the stand-in's bones: j_leash_00 the base, 01..06 the shaft.</summary>
    private void Write(hkaPose* pose, Skeleton* skeleton, float size) {
        var root = skeleton->Transform;
        var rootAt = (Vector3)root.Position;
        var rootScale = MathF.Max(root.Scale.Y, 0.01f);
        var toModel = Quaternion.Inverse((Quaternion)root.Rotation);
        for(var k = 0; k <= J; k++) {
            var index = LeashBoneN(pose, k);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            var i = Math.Max(k - 1, 0);
            // (j_leash_00: the base - as a body's hip is to its shaft: where it stands, never bent; the shaft's joints on it)
            var jointTurn = k == 0 ? baseTurn : turns[i];
            // (the mesh sits round the shaft's own joints; the stand-in's bones rest elsewhere in its skeleton - the difference carried here)
            var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
            var grow = size * (k == 0 ? 1f : shrunk[i]);
            var world = points[i] + Vector3.Transform((boneRest - Joints[i]) * grow, jointTurn);
            var t = Vector3.Transform(world - rootAt, toModel) / rootScale;
            var q = Quaternion.Normalize(toModel * jointTurn * boneRestTurn);
            if(!float.IsFinite(t.X) || !float.IsFinite(t.Y) || !float.IsFinite(t.Z) || !float.IsFinite(q.W)) return;
            bone->Translation.X = t.X; bone->Translation.Y = t.Y; bone->Translation.Z = t.Z; bone->Translation.W = 1;
            bone->Rotation.X = q.X; bone->Rotation.Y = q.Y; bone->Rotation.Z = q.Z; bone->Rotation.W = q.W;
            bone->Scale.X = bone->Scale.Y = bone->Scale.Z = grow / rootScale; bone->Scale.W = 1;
        }
    }
}
