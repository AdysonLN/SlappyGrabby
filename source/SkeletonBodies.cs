using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>One character's springs and where its bones are in its skeleton.</summary>
internal sealed partial class Body {
    public nint Actor;
    public Rig? Rig;                           // the skeleton all this is of: another one, and it's let go of (BoneNames)
    public readonly BoneSpring?[] Springs = new BoneSpring?[ZoneDef.All.Length];
    public readonly Dictionary<int, Written> Last = new();   // by bone index
    public readonly Dictionary<int, Written> Jiggled = new();   // (what the jiggle wrote last, by bone index - it comes after everything that starts from StartOf)
    public readonly BoneSpring[][]?[] Links = new BoneSpring[][]?[ZoneDef.All.Length];  // chain parts: a spring per link
    // held: each of the part's bones as it was against its parent when taken (its own animation stops while held)
    public readonly Dictionary<int, hkQsTransformf>?[] PinLocal = new Dictionary<int, hkQsTransformf>?[ZoneDef.All.Length];
    public readonly float[] PinWeight = new float[ZoneDef.All.Length];   // 0..1: eased in when taken, out when let go
    public readonly Dictionary<int, int[]> Subtrees = new();  // a bone and everything under it (hands)
    public readonly Dictionary<string, int[]> Carried = new(); // a part's bone: the other bones that go with it (CarriedBones)
    public Matrix4x4[]? Pre, Delta, Post;      // (Post: the bones as drawn, last frame)            // bones as we left them / what Customize+ & co did to them after us
    public Matrix4x4[]? LocalDelta;            // the same in each bone's own space (against its parent): Customize+'s
                                               // own per-bone change, whatever the pose - it carries down the chain
    public readonly Turns<Matrix4x4> PreTurns = new(), DeltaTurns = new(), PostTurns = new(), LocalTurns = new();
    public readonly Turns<hkQsTransformf> DrawnTurns = new();
    public Rig? PreRig;                        // (...and of which skeleton: another one can be at the same place by the time it's drawn)
    public int PreFrame = -10;                 // (the frame Pre was last taken)
    public int DeltaFrame = -10;               // (the frame Delta was last measured)
    private int[] hiddenAt = [];               // (...and by bone, the frame it was last your hidden head's as Pre was taken)
    /// <summary>What was measured last of that bone may be of your head hidden in first person, down in the neck: nothing to ease a new measure out of.</summary>
    public bool WasHidden(int bone) => bone >= 0 && bone < hiddenAt.Length && DrawnBone.WasHidden(hiddenAt[bone], DeltaFrame);
    public void Hidden(int bone, int bones, int frame) {
        if(hiddenAt.Length != bones) System.Array.Fill(hiddenAt = new int[bones], int.MinValue);
        hiddenAt[bone] = frame;
    }
    public readonly LegsDrawn Legs = new();    // (posed legs: as left at the very end of the bone update, as drawn - KissLegs.cs)
    public hkQsTransformf[]? Drawn;            // (the bones exactly as drawn last frame - after Customize+ & co)
    public int KissPosedFrame = -10;           // (the last frame a kiss - or its crouch, a stance held after it - posed them)
    public int ClimaxPosedFrame = -10;         // (the last frame a climax moved them, after all that: as they are then, not as drawn last frame)
    public int ReadyFrame = -10;               // (the last frame the body was taken to what its hands hold)
    public int FinalFrame = -10;               // (the last frame the mouths were done with them, and the hands that waited for that go by them)
    /// <summary>Their bones are to be read as they are now: all that takes them somewhere late in the frame has. Until then a body a kiss poses is read as drawn last frame.</summary>
    public bool AsPosed => ClimaxPosedFrame == Skeletons.renderFrame || FinalFrame == Skeletons.renderFrame && Skeletons.OnBoneThread;
    private (int Frame, float Share) mouth = (-10, 0f);
    /// <summary>How far its mouth's on a spot this frame, 0..1: its back and head are taken by that (Leaning.To).</summary>
    public float MouthTaken { get => mouth.Frame == Skeletons.renderFrame ? mouth.Share : 0f; set => mouth = (Skeletons.renderFrame, Math.Clamp(value, 0f, 1f)); }
}

/// <summary>What was written onto a bone last frame, and what was there before: when the game didn't pose the
/// bone again since (a frozen pose), the old base is used, so the offset isn't added twice.</summary>
internal struct Written {
    public bool Valid;
    public hkQsTransformf Base, Result;
    public readonly int Frame = Skeletons.renderFrame;   // (the bone update it was written in)
    public Written() { }
}

// Each one's record: what was written on their bones, and what was there before.
internal static unsafe partial class Skeletons {
    /// <summary>The bone update's number.</summary>
    internal static int renderFrame { get; private set; }

    // Whose bones are compared with how they're drawn: as we leave them (RecordPre), against what Customize+ & co made of them (UpdateDelta, in
    // the UI after). Said anew each bone update by whatever poses somebody; it stands till the next one begins, for the UI and the tick between.
    private static readonly HashSet<nint> followed = ByAddress.Set(), followedLast = ByAddress.Set();

    /// <summary>The bone update begins.</summary>
    internal static void BoneUpdate() {
        renderFrame++;
        followedLast.Clear();
        foreach(var actor in followed) followedLast.Add(actor);
        followed.Clear();
    }

    internal static void Follow(nint actor) => followed.Add(actor);
    internal static bool Follows(nint actor) => followed.Contains(actor);
    /// <summary>Everyone followed in this bone update so far - after it: in all of it. (Only to look at.)</summary>
    internal static HashSet<nint> Followed => followed;
    /// <summary>Everyone followed in the one before: for what comes before the hands, when nobody's said yet.</summary>
    internal static HashSet<nint> FollowedLast => followedLast;

    /// <summary>One of ours goes.</summary>
    internal static void Unfollow(nint actor) {
        followed.Remove(actor);
        followedLast.Remove(actor);
    }

    internal static readonly Dictionary<nint, Body> bodies = ByAddress.Map<Body>();

    internal static Body BodyFor(nint actor) {
        if(!bodies.TryGetValue(actor, out var body)) bodies[actor] = body = new Body { Actor = actor };
        return body;
    }

    internal static readonly Dictionary<nint, Body> handBodies = ByAddress.Map<Body>();

    /// <summary>The record of what was written to a character's arms (yours, or a paired player's).</summary>
    internal static Body HandBody(nint actor) {
        if(!handBodies.TryGetValue(actor, out var body)) {
            ByAddress.MakeRoom(handBodies, 128, actor);
            handBodies[actor] = body = new Body { Actor = actor };
        }
        return body;
    }

    internal static unsafe int BoneIndex(Body body, PoseView pose, string name) => BoneNames(body, pose).TryGetValue(name, out var index) ? index : -1;

    /// <summary>The skeleton's bones by name - and what's kept for another skeleton let go of.</summary>
    internal static unsafe Dictionary<string, int> BoneNames(Body body, PoseView pose) {
        if(body.Rig is { } had && had.IsNow(pose.Skeleton)) return had.Names;   // (asked thousands of times a frame)
        var rig = Skeletons.Of(pose);
        if(rig != body.Rig) {
            body.Rig = rig;
            body.Last.Clear();
            body.Jiggled.Clear();
            body.Subtrees.Clear();
            body.Carried.Clear();
            Array.Clear(body.PinLocal);   // (by bone index too: a part still held is taken anew, as the new one has it)
        }
        return rig.Names;
    }

    // ---------------------------------------------------------------- what was written, and what was there before

    internal static readonly WrittenOn<Written> looseWritten = new();   // (static: RotateSubtree keeps it up to date)
    internal static readonly WrittenOn<Written> leashFaceWritten = new();

    private static int frozenStartsNow;   // (this frame: bones put back as the game had them, its pose not renewed)
    private static int frozenAfterOthersNow;   // (the same, the bone changed after us last frame - Customize+ & co)
    private static (int Found, int Missed) jiggleCounts;

    /// <summary>How often StartOf found the jiggle still on a bone, and how often that alone told it from a new pose.</summary>
    internal static (int Found, int Missed) TakeJiggleCounts() {
        var counts = jiggleCounts;
        jiggleCounts = default;
        return counts;
    }

    // (the head watch reads them first, the finger watch takes them)
    internal static (int Starts, int AfterOthers) FrozenStarts => (frozenStartsNow, frozenAfterOthersNow);

    internal static (int Starts, int AfterOthers) TakeFrozenStarts() {
        var counts = FrozenStarts;
        frozenStartsNow = frozenAfterOthersNow = 0;
        return counts;
    }

    private static hkQsTransformf FrozenStart(in Written last, bool afterOthers) {
        if(afterOthers) frozenAfterOthersNow++;
        else frozenStartsNow++;
        return last.Base;
    }

    /// <summary>Where to start from: the bone as the game posed it - or, if the game didn't pose it again since our
    /// last change (a frozen pose), what it was before that change, so the offset isn't added twice.</summary>
    internal static hkQsTransformf StartOf(Body body, int index, hkQsTransformf current) {
        // (the jiggle's own change - made after everything that starts here, so none of them knew it: still on the bone,
        // not animated again since, taken back first and what was under it worked on as below. Taken for a new pose, a
        // carry moved a jiggling butt on a second time every frame the game didn't animate it again - it shook)
        if(body.Jiggled.TryGetValue(index, out var jiggled) && jiggled.Valid && Near(current, jiggled.Result)) {
            jiggleCounts.Found++;
            if(!(body.Last.TryGetValue(index, out var seen) && seen.Valid && Near(current, seen.Result)) &&
               !(body.Drawn is { } drawnThen && index < drawnThen.Length && Near(current, drawnThen[index]))) jiggleCounts.Missed++;
            current = jiggled.Base;
        }
        if(body.Last.TryGetValue(index, out var last) && last.Valid) {
            if(Same(current, last.Result)) return FrozenStart(last, false);
            // (near, not exactly: a bone the game didn't animate again is worked out again from its parent - the same to a
            // hair, not to the bit)
            if(Near(current, last.Result)) return FrozenStart(last, true);
            // (not posed again by the game since, but changed after us - Customize+ & co: still last frame's bone, as it
            // was drawn. Taken as a new pose from the game, our change went on twice every other frame - the fingers
            // (posed on top of what they're given) shook)
            // (written last frame only: drawn since without our change, that's just the animation going slowly - and an arm taken up again a
            // second later began a frame where it had been then: the shoulder flicked as a slap set off)
            var drawn = renderFrame - last.Frame <= 1 ? body.Drawn : null;
            if(drawn != null && index < drawn.Length && Near(current, drawn[index])) return FrozenStart(last, true);
        }
        return current;
    }

    /// <summary>A bone of the body's skeleton as the game posed it (null: none; without the body: as it is now).</summary>
    internal static unsafe hkQsTransformf? BodyStart(Body? body, hkaPose* pose, int index) {
        if(index < 0) return null;
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        return bone == null ? null : body == null ? *bone : StartOf(body, index, *bone);
    }

    /// <summary>A bone's position as the game posed it (before our changes this frame).</summary>
    internal static unsafe bool TryStart(Body body, hkaPose* pose, string name, out Vector3 at) {
        at = default;
        var index = BoneIndex(body, pose, name);
        if(index < 0) return false;
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return false;
        at = ToVector(StartOf(body, index, *bone).Translation);
        return true;
    }

    // (which bones a crouch, a kiss's legs or lean moved this frame: started from as they are now, not from what the game
    // had - an arm put back to that came off the lowered shoulder and stretched up to where it'd be standing)
    private static readonly Dictionary<nint, (int Frame, HashSet<int> Bones)> loweredNow = ByAddress.Map<(int Frame, HashSet<int> Bones)>();

    internal static void NoteLowered(nint actor, HashSet<int> moved) {
        if(!loweredNow.TryGetValue(actor, out var had)) {
            ByAddress.MakeRoom(loweredNow, 64, actor);
            had = (0, new HashSet<int>());
        }
        if(had.Frame != renderFrame) had.Bones.Clear();
        had.Bones.UnionWith(moved);
        loweredNow[actor] = (renderFrame, had.Bones);
    }

    internal static bool Lowered(nint actor, int index) => loweredNow.TryGetValue(actor, out var had) && had.Frame == renderFrame && had.Bones.Contains(index);

    /// <summary>A bone's start: as it is if the body's been lowered this frame, else put back as the game had it.</summary>
    internal static hkQsTransformf StartLowered(Body body, nint actor, int index, hkQsTransformf current) =>
        Lowered(actor, index) ? current : StartOf(body, index, current);

    /// <summary>What the game had under a bone that was started from <paramref name="start"/>.</summary>
    internal static hkQsTransformf GameUnder(Body body, nint actor, int index, hkQsTransformf start) =>
        Lowered(actor, index) && body.Last.TryGetValue(index, out var had) && had.Valid ? had.Base : start;

    /// <summary>What was written on a bone kept track of, or forgotten if it was left alone.</summary>
    internal static void RememberLowered(Body body, nint actor, int index, hkQsTransformf start, hkQsTransformf result, bool touched) {
        if(touched) body.Last[index] = new Written { Valid = true, Base = GameUnder(body, actor, index, start), Result = result };
        else if(!Lowered(actor, index)) body.Last.Remove(index);
    }

    internal static Matrix4x4 DeltaOf(Body body, int index) {
        var delta = body.Delta;
        // (not measured since your head was hidden: down in the neck, long after it's seen again)
        if(renderFrame - body.DeltaFrame > 1 && body.WasHidden(index)) return Matrix4x4.Identity;
        return delta != null && index >= 0 && index < delta.Length ? delta[index] : Matrix4x4.Identity;
    }

    /// <summary>Your body as posed, like the arm reaching. The other as drawn, like the spot on it.</summary>
    internal static unsafe void ObstacleBones(nint actor, Rig rig, PoseView pose, Span<Matrix4x4> model, bool other) {
        if(!other || !bodies.TryGetValue(actor, out var record) || record.PreRig != rig) record = null;
        // A kiss poses the other body later in the frame. The hand goes by its last drawn pose too (SkinBoneNow).
        var last = record != null && record.KissPosedFrame >= renderFrame - 2 && !record.AsPosed &&
            record.Drawn?.Length == pose.ModelPose.Length ? record.Drawn : null;
        var hidden = last == null && HiddenHead.Any && !pose.Copied;
        for(var i = 0; i < model.Length; i++) {
            var bone = last != null ? last[i] : pose.ModelPose[i];
            var head = hidden && PovHidden(pose, i);
            if(head) bone = PovUnhidden(pose, i, bone);
            var now = ToMatrix(ToVector(bone.Translation), TurnOf(bone), ToVector(bone.Scale));
            model[i] = last != null || record == null ? now : DrawnBone.Now(now, head, null, DeltaOf(record, i));
        }
    }
}
