using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// A slap as an arm does it. The arm's posed on the spot - the hit - and each joint swung back from there: let go in turn, the
// upper arm first, the elbow late, the wrist last. Blended in from the animation while that runs, which is what makes the loop at the
// back. On it a moment, the wrist kicked back, the hand off it, and home. (Worked out with an arm that has weight and strength: Slap logic.)
public sealed partial class Plugin {
    /// <summary>Speed at the hit (m/s); from the click to it, the strike itself (s); the body turned away before (degrees); on the skin
    /// (s); the wrist kicked back (degrees); home (s); how far round from its own side it comes (degrees).</summary>
    internal readonly record struct SlapKind(float Speed, float Takes, float Strike, float Turn, float Stays, float Kick, float Back, float Round);
    private static readonly SlapKind SlapLight = new(3, .30f, .10f, 4, .025f, 22, .45f, 7), SlapNormal = new(6, .36f, .11f, 8, .035f, 34, .55f, 11);
    private const float SlapAgainNormal = .24f, SlapAgainLight = .22f;   // (clicked again before the arm's home: from where it is)
    private const float SlapUpper = .46f, SlapElbow = .42f, SlapWrist = .13f;   // (who does how much of the speed)
    private const float SlapArmLength = .4604f;                              // (the arm it was worked out with, metres)

    /// <summary>Which one it is: by where it lands - so pairs have the same without being told.</summary>
    internal static SlapKind SlapKindFor(ZoneKind zone) => zone is ZoneKind.Penis or ZoneKind.Balls ? SlapLight : SlapNormal;

    /// <summary>The arm on the spot, in metres of the arm it was worked out with; its own side is +X.</summary>
    internal readonly record struct SlapArm(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Fingers, Vector3 Palm, Vector3 PalmAt);

    /// <summary>One slap: its times, and how fast each joint goes at the hit.</summary>
    internal sealed class SlapSwing {
        private const float D = MathF.PI / 180;
        public SlapKind Kind;
        public float After;                                    // (since the hit)
        private bool known;
        private float upper, elbow, wrist, way, free, room, round;
        // (as the arm was last drawn, against the chest: another slap before it's home sets off from there)
        public Dictionary<int, (Vector3 At, Quaternion Turn, hkQsTransformf Was)>? From, Posed;
        public int PosedFrame = -100;
        public float Turned { get; private set; }              // (the body with it, as last drawn: radians)
        private float turnMost = float.MaxValue;

        /// <summary>Never twice the same: by the slap's own number, so a pair sees the same one.</summary>
        public static SlapSwing For(SlapKind kind, int id, bool again) {
            static float Own(int id, int n) { var h = (uint)id * 2654435761u ^ (uint)n * 2246822519u; h ^= h >> 15; h *= 3266489917u; h ^= h >> 13; return (h & 0xFFFF) / 32767.5f - 1; }
            var slower = 1 + .08f * Own(id, 2);
            var takes = again ? kind.Speed < 4 ? SlapAgainLight : SlapAgainNormal : kind.Takes;
            return new SlapSwing { Kind = kind with { Speed = kind.Speed * (1 + .08f * Own(id, 1)), Takes = takes * slower, Round = kind.Round + 4 * Own(id, 3) } };
        }

        /// <summary>(Once, from the first arm that's posed for it.)</summary>
        public void Learn(in SlapArm hit, Vector3 out_) {
            if(known) return;
            known = true;
            var v = Kind.Speed;
            var o = SafeNormal(out_, -Vector3.UnitZ);
            var r = hit.PalmAt - hit.Shoulder;
            var lever = Vector3.Cross(r, o).Length();
            Vector3 u = SafeNormal(hit.Elbow - hit.Shoulder, -Vector3.UnitY), w = SafeNormal(hit.Wrist - hit.Elbow, Vector3.UnitZ);
            var hinge = SlapHinge(u, w, o);
            var opens = Vector3.Dot(Vector3.Cross(hinge, hit.PalmAt - hit.Elbow), o);
            room = MathF.Acos(Math.Clamp(Vector3.Dot(u, w), -1, 1));
            var share = SlapElbow * Math.Clamp((MathF.Abs(opens) - .05f) / .10f, 0, 1);
            // (it'd have to straighten to draw back: only from a bent arm)
            if(opens < 0) share *= Math.Clamp((room - 30 * D) / (40 * D), 0, 1);
            var along = MathF.Max(.04f, Vector3.Dot(hit.PalmAt - hit.Wrist, hit.Fingers));
            way = Vector3.Dot(Vector3.Cross(Vector3.Cross(hit.Fingers, hit.Palm), hit.Fingers), o) < 0 ? -1 : 1;
            upper = MathF.Min((1 - share - SlapWrist) * v / MathF.Max(lever, .12f), 16);
            elbow = MathF.Abs(opens) > .05f ? Math.Clamp(share * v / opens, -22, 22) : 0;
            wrist = way * SlapWrist * v / along;
            // (bent back on the spot already: only so much more of it)
            free = MathF.Max(.02f, 62 * D - MathF.Max(0, MathF.Asin(Math.Clamp(Vector3.Dot(w, hit.Palm), -1, 1))));
            var side = Vector3.Cross(o, r);
            var much = side.Length();
            round = Kind.Round * D * Math.Clamp(side.X / MathF.Max(much, .05f), -1, 1) * Math.Clamp(much / .2f, 0, 1);
        }

        /// <summary>So long before the hit (seconds): each joint back from there, radians.</summary>
        public (float Wrist, float Elbow, float Upper, float Round, float Body) Before(float t) {
            t = MathF.Max(0, t);
            var s = MathF.Min(t / Kind.Strike, 1);
            var up = upper * Kind.Strike * (s - .325f * s * s - .1167f * s * s * s);
            var bend = elbow * Kind.Strike * (1 - MathF.Pow(1 - s, 5)) / 5;
            if(bend < 0) bend = -MathF.Min(-bend, MathF.Max(0, room - 8 * D));
            var back = wrist * t * MathF.Exp(-(t / .064f) * (t / .064f));
            back = way * free * MathF.Tanh(MathF.Abs(back) / free);
            return (back, bend, up, round * 1.25f * (1 - MathF.Exp(-(t / .08f) * (t / .08f))), Kind.Turn * D * SmoothStep(Math.Clamp(t / .20f, 0, 1)));
        }

        /// <summary>How far the body goes with it this frame, of the <paramref name="by"/> it would with that hand alone. The other hand there too: no
        /// further than it is by then, and back as the swing takes it - gone by the hit, never at once. Nor does it begin once that hand's gone again.</summary>
        public float Turn(float by, bool alone) {
            if(!alone) turnMost = MathF.Min(turnMost, Turned);
            return Turned = MathF.Min(by, turnMost);
        }

        /// <summary>So long after it: the wrist kicked back, the hand off the skin (metres).</summary>
        public (float Wrist, float Off) Since(float t) {
            var z = MathF.Max(0, t - Kind.Stays * .5f);
            var kick = Kind.Kick * D * (z / .035f) * MathF.Exp(1 - z / .035f);
            return (way * free * MathF.Tanh(kick / free), .012f * Kind.Speed * (1 - MathF.Exp(-MathF.Max(0, t - Kind.Stays) / .05f)));
        }

        public float WeightBefore(float since) => SmoothStep(Math.Clamp(since / (Kind.Takes - .07f), 0, 1));
        /// <summary>(On its way home: eased where it's used, as any hand let go of.)</summary>
        public float WeightAfter => 1 - Math.Clamp((After - Kind.Stays) / Kind.Back, 0, 1);
        /// <summary>The fingers: loose and a little bent, straight on the hit, bent the other way for a moment, loose again (degrees).</summary>
        public float Fingers(bool hit, float t) => !hit ? 20 * SmoothStep(Math.Clamp(t / .09f, 0, 1)) : t < .04f ? -7 * MathF.Sin(MathF.PI * t / .04f) : 14 * SmoothStep(Math.Clamp((t - .04f) / .2f, 0, 1));
    }

    internal static Vector3 SlapHinge(Vector3 upper, Vector3 fore, Vector3 out_) {
        var hinge = Vector3.Cross(upper, fore);
        return hinge.Length() > .05f ? Vector3.Normalize(hinge) : SafeNormal(Vector3.Cross(upper, out_), Vector3.UnitX);
    }

    /// <summary>A slap's time on. True: this frame's the hit - drawn just there, whatever the frame rate.</summary>
    internal static bool SlapStep(HandHold hold, float dt) {
        var swing = hold.Strike.Swing ??= SlapSwing.For(SlapKindFor(ZoneDef.All[hold.Zone].Kind), hold.Strike.SlapGroup ? hold.Strike.SlapId - hold.Side : hold.Strike.SlapId, false);
        if(hold.Strike.SlapHit) {
            swing.After += dt;
            hold.Weight = swing.WeightAfter;
            return false;
        }
        hold.Strike.SlapT += dt;
        if(hold.Strike.SlapT < swing.Kind.Takes) { hold.Weight = swing.WeightBefore(hold.Strike.SlapT); return false; }
        (hold.Strike.SlapT, hold.Weight, swing.After) = (swing.Kind.Takes, 1, 0);
        hold.LetGo(HandRelease.SlapLanded);
        return true;
    }

    /// <summary>A new slap with that hand, its last one hardly over: on from where the arm is.</summary>
    private void SlapAfter(HandHold hold, HandHold? before) {
        if(before is not { Slap: true, Strike.Swing: { Posed: { } posed } last } || renderFrame - last.PosedFrame > 3 || before.Weight < .05f) return;
        hold.Strike.Swing = SlapSwing.For(SlapKindFor(ZoneDef.All[hold.Zone].Kind), hold.Strike.SlapGroup ? hold.Strike.SlapId - hold.Side : hold.Strike.SlapId, true);
        hold.Strike.Swing.From = posed;
    }

    /// <summary>(The arm posed on the spot) each joint swung back from there. Returns how far the body's turned away with it.</summary>
    internal unsafe float SwingSlap(Body body, hkaPose* pose, int side, HandHold hold, SlapSwing swing, Vector3 outward, Quaternion heading, float scale, HashSet<int> touched) {
        var s = SideName[side];
        int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
        if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _) ||
           !handPoser.PalmNormal(body, pose, side, out var palm, out var fingers, out var palmAt)) return 0;
        var length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
        if(!(length > .01f)) return 0;
        // (any body: as the arm it was worked out with, so much bigger or smaller)
        var size = SlapArmLength / length;
        var mirror = side == 0 ? 1f : -1f;
        var back = Quaternion.Inverse(heading);
        fingers = SafeNormal(fingers, Vector3.UnitY);
        palm = SafeNormal(palm - fingers * Vector3.Dot(palm, fingers), Vector3.UnitZ);
        Vector3 Own(Vector3 v) => PlacedHands.OwnSide(Vector3.Transform(v, back), mirror);
        swing.Learn(new SlapArm(Vector3.Zero, Own(elbow - shoulder) * size, Own(wrist - shoulder) * size, Own(fingers), Own(palm), Own(palmAt - shoulder) * size), Own(outward));

        var axis = SafeNormal(Vector3.Cross(palmAt - shoulder, outward), Vector3.UnitX);
        var thumb = SafeNormal(Vector3.Cross(fingers, palm), Vector3.UnitX);
        void Turn(int root, Vector3 at, Vector3 about, float by) { if(MathF.Abs(by) > 1e-5f && float.IsFinite(by)) RotateSubtree(body, pose, root, at, Quaternion.CreateFromAxisAngle(about, by), touched); }
        var bend = swing.Fingers(hold.Strike.SlapHit, hold.Strike.SlapHit ? swing.After : swing.Kind.Takes - hold.Strike.SlapT);
        foreach(var finger in Fingers) Curl(body, pose, new[] { $"j_{finger}_a_{s}", $"j_{finger}_b_{s}", $"iv_{finger}_c_{s}" }, palm, bend, touched);
        if(hold.Strike.SlapHit) {
            var (kick, off) = swing.Since(swing.After);
            Turn(hand, wrist, thumb, kick);
            Turn(upper, shoulder, axis, off / MathF.Max(Vector3.Cross(axis, palmAt - shoulder).Length() * size, .12f));
            return 0;
        }
        var turns = swing.Before(swing.Kind.Takes - hold.Strike.SlapT);
        Turn(hand, wrist, thumb, turns.Wrist);
        Turn(fore, elbow, SlapHinge(SafeNormal(elbow - shoulder, -Vector3.UnitY), SafeNormal(wrist - elbow, Vector3.UnitZ), outward), turns.Elbow);
        Turn(upper, shoulder, axis, turns.Upper);
        // (the other arm's the mirror of it: round the other way)
        Turn(upper, shoulder, outward, turns.Round * mirror);
        return turns.Body;
    }

    /// <summary>The arm as it's drawn now, against the chest.</summary>
    internal unsafe void SlapNote(Body body, hkaPose* pose, int[] tree, SlapSwing swing) {
        if(!Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out var turn)) return;
        var back = Quaternion.Inverse(turn);
        var posed = swing.Posed ??= new();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) posed[index] = (Vector3.Transform(ToVector(bone->Translation) - chest, back), Quaternion.Normalize(back * TurnOf(*bone)), *bone);
        }
        swing.PosedFrame = renderFrame;
    }

    /// <summary>...and as it would be on the chest as that is now.</summary>
    internal unsafe Dictionary<int, hkQsTransformf>? SlapFrom(Body body, hkaPose* pose, SlapSwing swing) {
        if(swing.From is not { } from || !Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out var turn)) return null;
        var there = new Dictionary<int, hkQsTransformf>(from.Count);
        foreach(var (index, (at, way, was)) in from) {
            var bone = was;
            var (p, q) = (chest + Vector3.Transform(at, turn), Quaternion.Normalize(turn * way));
            (bone.Translation.X, bone.Translation.Y, bone.Translation.Z) = (p.X, p.Y, p.Z);
            (bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W) = (q.X, q.Y, q.Z, q.W);
            there[index] = bone;
        }
        return there;
    }
}
