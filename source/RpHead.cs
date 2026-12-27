using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using SlappyProps;

namespace GrabbySlappy;

// The head tipped back to drink - a little for a sip, more for the last of a glass - and to blow smoke up and out; down to a
// flame. Before the
// arms: the glass goes to where the lips are then. What's looked at, for how long, how much of it is said here; how neck and head turn
// for that is APE's (GazeHistory, HeadSolver.Follow).
internal sealed class PropHeads(PropHeads.Others others) {
    /// <summary>Who else has a hand in the same bones, and the eyes.</summary>
    /// <param name="Start">(After the phones) a bone's start.</param>
    /// <param name="Remember">...and what was made of it kept: it, the start, the end, whether it was turned.</param>
    /// <param name="PosedThis">Someone else has posed this one this frame.</param>
    /// <param name="EyesTo">The eyes on a spot (the body's own space): how much, how far round (degrees), the head as it is and at rest.</param>
    /// <param name="EyesOnLens">...on a phone's lens again, if they were on it this frame.</param>
    internal sealed record Others(Func<Body, nint, int, hkQsTransformf, hkQsTransformf> Start, Action<Body, nint, int, hkQsTransformf, hkQsTransformf, bool> Remember,
        Func<nint, int, bool> PosedThis, Action<nint, Vector3, float, float, Quaternion, Quaternion> EyesTo, Action<nint, Quaternion, Quaternion> EyesOnLens);

    private const float Degree = MathF.PI / 180;
    private const float NeckBack = 9 * Degree, HeadBack = 14 * Degree;   // (all the way back)
    private const float BackForLens = .25f;              // (as much of it with the face turned to a phone: that stays on the lens)
    private readonly Dictionary<nint, float> backs = new();

    private const float LookShare = .52f, LookMost = 34 * Degree;   // (of the way to what's looked at, for the neck and head; the eyes do the rest)
    private static readonly Vector2 Behind = new Vector2(105, 160) * Degree;   // (right behind them no way round to it is the way: hardly at it, then)
    private readonly Dictionary<nint, (float Much, Vector3 At, Vector3? World, GazeHistory Track)> gazes = ByAddress.Map<(float Much, Vector3 At, Vector3? World, GazeHistory Track)>();
    private readonly Dictionary<int, hkQsTransformf> starts = new();   // (one at a time: the neck and all on it as this found them)
    private readonly HashSet<int> touched = new();
    private readonly Dictionary<nint, (Vector3 At, long Until)> lookTo = ByAddress.Map<(Vector3 At, long Until)>();   // (a place their eyes are on for a moment: where something's set down, taken up, taken hold of)
    /// <summary>Their eyes, and the head with them, on a place in the world for so many seconds.</summary>
    internal void LookAt(nint who, Vector3 at, float seconds) => lookTo[who] = (at, Environment.TickCount64 + (long)(seconds * 1000));

    /// <summary>Whose head is off where it was, or on its way back.</summary>
    internal Dictionary<nint, float>.KeyCollection Off => backs.Keys;

    /// <summary>How far back someone's head is tipped: radians.</summary>
    internal float Leant(nint who) => backs.GetValueOrDefault(who) * (NeckBack + HeadBack);

    /// <summary>One of them isn't there any more, or is somebody else.</summary>
    internal void Forget(nint who) {
        backs.Remove(who);
        gazes.Remove(who);
        lookTo.Remove(who);
    }

    internal void Clear() {
        backs.Clear();
        gazes.Clear();
        lookTo.Clear();
    }

    /// <summary>(Before the arms, each frame.)</summary>
    /// <param name="said">What a prop has their face do, null: nothing.</param>
    /// <param name="busy">The head's somebody else's to say.</param>
    /// <param name="looks">A phone has turned it to its lens this frame.</param>
    internal unsafe void Tilt(nint who, FaceCue? said, bool busy, bool looks, float lastDt) {
        var want = said is { } cue && float.IsFinite(cue.Back) ? Math.Clamp(cue.Back, -.8f, 1.85f) : 0;
        if(busy) want = 0;
        if(looks) want *= BackForLens;
        // (what they've their eyes on - the lens, if there's one)
        var look = gazes.GetValueOrDefault(who);
        var much = said is { Looks: > 0 } at && float.IsFinite(at.Look.LengthSquared()) && !looks && !busy ? Math.Clamp(at.Looks, 0, 1) : 0;
        if(much > 0) (look.At, look.World) = (said!.Value.Look, null);
        else if(lookTo.TryGetValue(who, out var there)) {
            if(Environment.TickCount64 > there.Until) lookTo.Remove(who);
            else if(!looks && !busy) { much = .8f; look.World = look.World is { } was ? Vector3.Lerp(was, there.At, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9)) : there.At; }
        }
        var had = backs.TryGetValue(who, out var now);
        if(!had && want == 0 && much == 0 && look.Much == 0) return;
        now += (want - now) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9));
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(who);
        int neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao"), chest = BoneIndex(body, pose, "j_sebo_c");
        if(neck < 0 || head < 0 || !Read(pose, chest, out _, out _)) return;
        Vector3? on = null;
        if(much > 0 || look.Much > 0) {
            if(look.World is { } world && Root(who, out var rootAt, out var rootTurn, out var size)) on = Vector3.Transform(world - rootAt, Quaternion.Inverse(rootTurn)) / size;
            else if(Root(who, out _, out _, out var rootScale) && Read(pose, chest, out _, out var chestNow) &&
               Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var leftArm, out _) && Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var rightArm, out _))
                on = (leftArm + rightArm) / 2 + Vector3.Transform(look.At / MathF.Max(rootScale.Y, .05f), Quaternion.Normalize(chestNow * Quaternion.Inverse(RestTurn(pose, chest))));
            if(on is { } goes && !float.IsFinite(goes.LengthSquared())) on = null;
        }
        // (off softly, there softly, and from one thing to another over to it as a head goes. Straight after it, it set off with a jerk)
        (on, look.Much) = look.Track.Track(on, much, lastDt);
        if(much == 0 && look.Much == 0) gazes.Remove(who); else gazes[who] = look;
        var over = want == 0 && MathF.Abs(now) < .004f && look.Much == 0;
        if(over) backs.Remove(who); else backs[who] = now;
        if(!Lean(who, body, pose, now, over, looks, on, look.Much)) return;
        if(over) return;
        MoveHungSkeletons(who, pose, starts);
        // (the eyes went back with it: on the lens again)
        if(on is { } seen && Read(pose, head, out _, out var skullThen)) others.EyesTo(who, seen, look.Much * .9f, 30, skullThen, RestTurn(pose, head));
        if(looks && Read(pose, head, out _, out var skullNow)) others.EyesOnLens(who, skullNow, RestTurn(pose, head));
    }

    /// <summary>How the neck and then the head turn, for a head so far back that's so much on something (null: nothing).</summary>
    internal static GazeResult Turns(in GazeFrame frame, float back, Vector3? on, float much) =>
        HeadSolver.Follow(frame, on ?? frame.Head, on == null ? 0 : much, LookShare, LookMost, Behind, new Vector2(NeckBack, HeadBack) * back);

    /// <summary>The neck and head leant back by so much (over: put back as they were). Where each bone started: starts.</summary>
    private unsafe bool Lean(nint who, Body body, hkaPose* pose, float now, bool over, bool looks, Vector3? on = null, float much = 0) {
        int neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao"), chest = BoneIndex(body, pose, "j_sebo_c");
        if(neck < 0 || head < 0 || !Read(pose, chest, out _, out var chestTurn)) return false;
        starts.Clear();
        touched.Clear();
        foreach(var index in Subtree(body, pose, neck)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = others.Start(body, who, index, *bone);
            *bone = start;
            starts[index] = start;
        }
        if(over) {
            foreach(var index in starts.Keys) if(!others.PosedThis(who, index)) body.Last.Remove(index);
            return true;
        }
        if(!Read(pose, neck, out var neckAt, out var neckTurn) || !Read(pose, head, out var headAt, out var headTurn)) return false;
        var skullRest = RestTurn(pose, head);
        // (a face turned to a lens: back the way it faces, not over to a side)
        var ahead = Quaternion.Normalize(looks ? headTurn * Quaternion.Inverse(skullRest) : chestTurn * Quaternion.Inverse(RestTurn(pose, chest)));
        var turns = Turns(new(neckAt, headAt, default, ahead, neckTurn, headTurn, RestTurn(pose, neck), skullRest), now, on, much);
        if(turns.Found) {
            RotateSubtree(body, pose, neck, neckAt, turns.NeckDelta, touched);
            if(Read(pose, head, out headAt, out _)) RotateSubtree(body, pose, head, headAt, turns.HeadDelta, touched);
        }
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) others.Remember(body, who, index, start, *bone, touched.Contains(index));
        }
        return true;
    }
}
