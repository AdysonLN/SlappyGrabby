using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Ape;
using SolvedArm = Ape.ArmPose;
using ArmPath = Ape.ArmWay;

namespace GrabbySlappy;

// A hand DPS held by the shape of what it holds (APE's ArmGrasp, its docs/arm.md "Round a shaft, into an opening"): a
// stroking hand round the measured shaft, a fingering hand's middle finger into the measured opening - the whole arm worked
// out, out of both bodies. Behind Measured spots; whatever it can't hold goes the plain way (Hands.cs).
//  - the shaft's place along it and the fingering's depth come from the stroke as before; the hand goes along with its choices;
//  - settled once it's held, or refused (the plain way then, for the rest of the hold); the bodies are waited for a moment;
//  - the shaft stands for itself as a tube: its own mesh is left out of the questions (BodyData.Shaft);
//  - the pairs are told the choices (GraspTold), and make the hand again on their own measure of the shaft or the opening.
public sealed partial class Plugin {
    /// <summary>One hand of yours held this way.</summary>
    internal sealed class GraspHand(ArmScene scene, int side) {
        public ArmScene Scene = scene;
        public readonly ArmGrasp Grasp = new(scene.Mine.Rigs[side]);
        public readonly ArmPath Way = new(scene.Mine.Rigs[side]);
        public readonly GraspTube Tube = new(MeasuredRingsMost + 2);
        public readonly Part[] Left = new Part[3];
        public HandHold? Hold;
        public SolvedArm? Pose;     // the held arm, or the last one on its way back
        public ArmState State;
        public int Frame = -10, Looked;
        public float Weight, Lost;
    }

    private readonly GraspHand?[] graspHands = new GraspHand?[2];
    private const float GraspWait = 2f;                              // seconds the bodies are waited for before it goes the plain way
    private const float GraspRubDepth = 0.005f, GraspInDepth = 0.027f;   // m past the entry, her size: rubbing her, and in - the finger's own stroke, the hand stays
    private const float GraspLostFor = 0.5f;                         // seconds a held arm that can't follow keeps its last pose before it goes the plain way
    private const int GraspFingers = 0b10;                           // the middle finger in, as the old pose has it

    /// <summary>Whether this hold of yours may go by the grasp this frame: the settings, a stroking grip or fingering, nothing the
    /// plain way alone knows. Settled false once it's been refused.</summary>
    private bool GraspFor(HandHold hold, nint actor, bool afterKiss, bool grip, bool fingering) =>
        hold.Grasp != false && config.MeasuredSpots && !afterKiss && !Client.IsGPosing && !hold.Test && !hold.Slap && !hold.Pat &&
        (grip && hold.Stroking && !hold.Finger && testToy.ShaftOf(hold.Actor) == null || fingering && hold.FingerHole is { } hole && MeasuredSpots.LeftAlone(hole, hold.FingerWhich)) &&
        !LalaOnly(actor) && !LalaOnly(hold.Actor);

    /// <summary>A pair's hand DPS to be made from the grasp they told.</summary>
    internal static bool GoesToldGrasp(HandHold hold, nint actor, bool afterKiss, bool grip, bool fingering) =>
        !afterKiss && hold.GraspTold != null && !hold.Slap && !hold.Pat && (grip && hold.Stroking && !hold.Finger || fingering) && !LalaOnly(actor) && !LalaOnly(hold.Actor);

    private bool ArmBodyFresh(nint who, ArmBody made) => Skin(who) is { } cloud && cloud.Surface == made.Mesh;

    /// <summary>
    /// A hand DPS of yours held by its grasp: the arm worked out and written, the way there and back round your body. While it's
    /// looked for, or the bodies are made, the arm stays as animated (the hand comes in from there once it's held). False: the plain
    /// way poses it - refused, lost, waited for too long (then for the rest of the hold), or letting go of one never held.
    /// </summary>
    /// <param name="fit">How close round a shaft it goes (the PenisFit setting).</param>
    internal unsafe bool PoseGrasp(HandHold hold, int side, bool otherToCome, nint actor, Body body, hkaPose* pose, bool fingering, float depth, float deepest, float fit,
        Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float dt) {
        var tree = Subtree(body, pose, ArmRoot(body, pose, side));
        var scene = SceneFor(hold, actor, pose);
        if(scene == null || !ArmBodyFresh(actor, scene.Mine) || scene.Theirs is { } them && !ArmBodyFresh(hold.Actor, them))
            return GraspWaits(hold, side, pose, tree, blendFrom, dt, "the bodies aren't prepared", armMaking is { IsCompleted: false });
        var mine = graspHands[side];
        if(mine == null || mine.Scene.Mine != scene.Mine) graspHands[side] = mine = new(scene, side);
        // (another hold, or their body made anew: looked for afresh. A frame or a few not posed this way - a kiss, say: held on)
        if(mine.Hold != hold || mine.Scene != scene) {
            mine.Grasp.Release();
            mine.Way.Release();
            (mine.Pose, mine.State, mine.Looked, mine.Weight, mine.Lost) = (null, ArmState.None, 0, 0, 0);
        }
        (mine.Hold, mine.Scene, mine.Frame) = (hold, scene, renderFrame);
        armHandsFrame = renderFrame;   // (kept while it's used: DropArmHands)
        var made = scene.Mine;
        var rig = made.Rigs[side];
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        ReadArmBody(made, actor, body, pose);
        var metres = Matrix4x4.CreateScale(rootScale);
        var frame = rig.Read(made.Model, metres);
        scene.Input[0] = new(0, made.Model, rootScale, Matrix4x4.Identity);
        if(scene.Theirs is { } theirs && !ReadThem(scene, theirs, actor)) return GraspWaits(hold, side, pose, tree, blendFrom, dt, "they're not drawn", false);
        // (your arm, the other one if it's still to be posed, and the shaft's own skin: the tube stands for that)
        var count = 0;
        mine.Left[count++] = new(0, 0, side + 1);
        if(otherToCome) mine.Left[count++] = new(0, 0, 2 - side);
        var own = count;
        if(!fingering) mine.Left[count++] = new(hold.Actor == actor ? 0 : 1, 0, BodyData.Shaft);
        ReadOnlySpan<Part> left = mine.Left.AsSpan(0, count);
        var bound = scene.Frame.Bind(scene.Input, renderFrame);
        if(bound) scene.Surface.Rebind(left);
        if(!hold.Releasing && bound) {
            var state = ArmState.None;
            var asked = false;
            if(fingering) {
                if(asked = MeasuredGraspOpening(hold.Actor, hold.FingerWhich, rootAt, rootTurn, out var opening))
                    state = mine.Grasp.Finger(frame, opening, depth, deepest, GraspFingers, scene.Surface, left[..own], dt);
            } else if(asked = MeasuredShaftTube(hold.Actor, mine.Tube, rootAt, rootTurn, fit, hold.StrokeThick, hold.GripPointWorld, out var share))
                state = mine.Grasp.Tube(frame, mine.Tube, share, !hold.ThumbToBase, scene.Surface, left[..own], left[own..], dt);
            // (not measured this frame: the held arm stays as it was)
            if(!asked && mine.Pose == null) return GraspWaits(hold, side, pose, tree, blendFrom, dt, fingering ? "her opening isn't measured" : "the shaft isn't measured", false);
            if(asked) {
                if(state != mine.State && (state is ArmState.Held or ArmState.Refused or ArmState.Lost) && LoggingOn)
                    Log.Information($"[grasp] your {new OurText(SideName[side])} hand {(fingering ? "fingering" : "on the shaft")}: {state} ({mine.Grasp.Queries} questions, {mine.Grasp.Room * 1000:0.0} mm off the body)");
                mine.State = state;
                if(state == ArmState.Held) {
                    (mine.Pose, hold.Grasp, hold.GraspWaited, hold.Away, mine.Lost) = (mine.Grasp.Pose, true, 0, false, 0);
                    hold.GraspTold = ToldGrasp.Of(mine.Grasp.Tell(), hold.GraspTold);
                } else if(state == ArmState.Refused) return GraspNot(hold, side, "no arm holds it");
                // (past its reach or its joints for a moment: the last pose stays - only for good does it go the plain way)
                else if(state == ArmState.Lost && (mine.Lost += Math.Clamp(dt, 0f, 0.1f)) > GraspLostFor) return GraspNot(hold, side, "its arm can't follow");
            }
        }
        if(mine.Pose is not { } arm || !frame.IsValid) return GraspWaits(hold, side, pose, tree, blendFrom, dt, "still looking", false);
        if(mine.Way.Found && mine.Weight > 0) hold.Weight = mine.Weight;   // (on its way: as far as that one's own pace has taken it - WayGoes)
        if(hold.Weight >= 1 && !hold.Releasing) {
            mine.Way.Release();
            mine.Looked = 0;
            arm.Write(rig, frame, made.Model, metres);
        } else {
            // (it stays where it is while its way is looked for - a few frames)
            if(!mine.Way.Found && mine.Looked < ArmWayFrames) {
                mine.Looked++;
                if(bound) mine.Way.Find(frame, made.Model, metres, arm, scene.Surface, left, ArmWayQueries);
                if(mine.Looked >= ArmWayFrames) mine.Way.Take(frame, made.Model, metres, arm);
                hold.Weight = mine.Weight;
            }
            WayGoes(hold, mine.Way, mine.Weight, false, dt, frame, made.Model, metres, arm);
            mine.Way.Write(hold.Weight, frame, arm, made.Model, metres);
        }
        mine.Weight = hold.Weight;
        WriteArmBones(made, pose, tree, touched);
        if(fingering) GraspFingerNote(hold, mine.Grasp.Along, depth, mine.State == ArmState.Held);
        return true;
    }

    /// <summary>
    /// Not held by its grasp yet: the arm left as animated, the hand not there (it comes in from the animation once held). Waited
    /// for too long - the time a body's still being made isn't counted - it goes the plain way. False: that, or it's being let go of.
    /// </summary>
    private unsafe bool GraspWaits(HandHold hold, int side, hkaPose* pose, int[] tree, Dictionary<int, hkQsTransformf> blendFrom, float dt, string why, bool making) {
        if(hold.Releasing) return false;
        if(!making) hold.GraspWaited += Math.Clamp(dt, 0f, 0.1f);
        if(hold.GraspWaited > GraspWait) return GraspNot(hold, side, why);
        if(hold.Grasp == true && LoggingOn) Log.Information($"[grasp] your {new OurText(SideName[side])} hand looked for again: {new OurText(why)}");
        (hold.Grasp, hold.GraspTold, hold.Weight) = (null, null, 0);
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        return true;
    }

    /// <summary>The plain way for the rest of the hold.</summary>
    private bool GraspNot(HandHold hold, int side, string why) {
        if(LoggingOn) Log.Information($"[grasp] your {new OurText(SideName[side])} hand goes the plain way: {new OurText(why)}");
        (hold.Grasp, hold.GraspTold) = (false, null);
        if(graspHands[side] is { } mine && mine.Hold == hold) (mine.Hold, mine.Pose) = (null, null);
        return false;
    }

    /// <summary>A fingering hand as held: how deep the middle finger is - the strokes, the moans and her opening go by it.</summary>
    private void GraspFingerNote(HandHold hold, float along, float depth, bool held) {
        hold.FingerDepth = MathF.Max(along, 0f);
        hold.FingerOff = held ? MathF.Abs(along - depth) : float.MaxValue;
        hold.FingerIn = held && !hold.Away && !hold.Releasing && hold.Weight >= 0.9f && hold.FingerOff <= FingerInWithin;
        hold.FingerInFrame = renderFrame;
        if(hold.FingerIn) hold.FingerInAt = clock.Elapsed.TotalSeconds;
    }

    /// <summary>
    /// A pair's hand DPS from the grasp they told, made on their bones here with this screen's own measure of the shaft or the
    /// opening and the stroke as it runs here. False: not this way this frame (not measured here, their bones not ready, or no arm
    /// comes of it here) - the plain way shows it.
    /// </summary>
    internal unsafe bool PoseToldGrasp(HandHold hold, int side, nint actor, Body body, hkaPose* pose, bool fingering, float depth, float deepest, float fit,
        Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float dt) {
        if(hold.GraspTold is not { } told || ToldBody(actor, pose, out _) is not var (made, sides)) return false;
        var arm = sides[side];
        if(arm.Frame < renderFrame - 1 || arm.Hold != hold) {
            (arm.Hold, arm.Arm, arm.From, arm.Weight, arm.Off, arm.Eased) = (hold, null, null, 0, false, null);
            arm.Way.Release();
        }
        arm.Frame = renderFrame;
        var tree = Subtree(body, pose, ArmRoot(body, pose, side));
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        ReadArmBody(made, actor, body, pose, only: side);
        var metres = Matrix4x4.CreateScale(rootScale);
        var rig = arm.Rig;
        var frame = rig.Read(made.Model, metres);
        if(!hold.Releasing) {
            // (their choices come some ten times a second, in steps of a degree to four: gone toward at a held arm's own speeds, and
            // the fingers at theirs, so the arm moves here as smoothly as it does for them. The first one: at once)
            var eased = arm.Eased is { } sofar ? ArmGrasp.Ease(sofar, told.Value.Setting, dt) : told.Value.Setting;
            arm.Eased = eased;
            var value = told.Value with { Setting = eased };
            var before = arm.Arm ?? default;
            SolvedArm here = default;
            if(fingering) {
                if(MeasuredGraspOpening(hold.Actor, hold.FingerWhich, rootAt, rootTurn, out var opening)) here = ArmGrasp.Build(rig, frame, opening, depth, deepest, value, before, dt);
            } else if(MeasuredShaftTube(hold.Actor, arm.Tube, rootAt, rootTurn, fit, hold.StrokeThick, hold.GripPointWorld, out var share))
                here = ArmGrasp.Build(rig, frame, arm.Tube, share, value, before, dt);
            // (they stand or are built otherwise here: an arm past what may be kept isn't shown - taken again only well inside it)
            arm.Off = !here.Reaches || !(ArmLimits.Keep(here.Angles).Most < (arm.Off ? 1.2f : 1.35f));
            if(arm.Off) {
                (arm.Arm, arm.Weight) = (null, 0);
                arm.Way.Release();
                return false;
            }
            if(arm.Arm == null) hold.Weight = 0;   // (shown the plain way till now: this arm comes in from nothing, as a told arm does)
            (arm.Arm, hold.Away) = (here, false);
        }
        if(arm.Arm is not { } goal || !frame.IsValid) return false;
        if(arm.Way.Found && arm.Weight > 0) hold.Weight = arm.Weight;
        if(hold.Weight >= 1 && !hold.Releasing) {
            arm.Way.Release();
            goal.Write(rig, frame, made.Model, metres);
        } else {
            if(!ToldWay(arm.Way, frame, made.Model, metres, goal)) hold.Weight = arm.Weight;
            WayGoes(hold, arm.Way, arm.Weight, false, dt, frame, made.Model, metres, goal);
            arm.Way.Write(hold.Weight, frame, goal, made.Model, metres);
        }
        arm.Weight = hold.Weight;
        arm.Shown = goal;
        arm.Out();   // (what a told arm goes on from, ArmTold.cs: this one, not the last of those)
        WriteArmBones(made, pose, tree, touched);
        if(fingering) GraspFingerNote(hold, depth, depth, true);
        return true;
    }

    /// <summary>A grasp as it's told, rounded as it's sent. Never changed: another one is another grasp.</summary>
    internal sealed class ToldGrasp {
        public const int Count = 23;   // the five choices, the fingers in, five fingers' two bends, the hand's turn, its point; round a shaft one more: the share they were told at
        private readonly float[] n;
        public readonly GraspTold Value;

        private ToldGrasp(float[] numbers) {
            n = numbers;
            var grip = new Grip();
            for(var i = 0; i < 5; i++) grip[i] = new(n[6 + i * 2], n[7 + i * 2]);
            Value = new(new(n[0], n[1], n[2], n[3], n[4]), (int)n[5], grip, Quaternion.Normalize(new(n[16], n[17], n[18], n[19])), new(n[20], n[21], n[22]), n.Length > Count ? n[Count] : float.NaN);
        }

        /// <summary>The one told last while it's as good as this (null: none could be made of it).</summary>
        public static ToldGrasp? Of(in GraspTold g, ToldGrasp? last) {
            if(last != null && Near(g, last.Value)) return last;
            var n = new float[float.IsFinite(g.Along) ? Count + 1 : Count];   // (round a shaft, the share too: the fingers made again round it as it is where the stroke has the hand there - APE 79f0000)
            var s = g.Setting;
            if(n.Length > Count) n[Count] = Fine(Math.Clamp(g.Along, 0f, 1f));
            (n[0], n[1], n[2], n[3], n[4], n[5]) = (Tenth(s.Around), Tenth(s.Knuckle), Tenth(s.Swing), Tenth(s.Raise), Tenth(s.Forward), g.Inserted);
            for(var i = 0; i < 5; i++) (n[6 + i * 2], n[7 + i * 2]) = (Tenth(g.Grip[i].X), Tenth(g.Grip[i].Y));
            (n[16], n[17], n[18], n[19]) = (Fine(g.Turn.X), Fine(g.Turn.Y), Fine(g.Turn.Z), Fine(g.Turn.W));
            (n[20], n[21], n[22]) = (Fine(g.Hold.X), Fine(g.Hold.Y), Fine(g.Hold.Z));
            foreach(var v in n) if(!float.IsFinite(v)) return last;
            return new(n);
            static float Tenth(float v) => MathF.Round(v * 10) / 10;
            static float Fine(float v) => MathF.Round(v * 10000) / 10000;
        }

        // (told anew past these: degrees, metres)
        private static bool Near(in GraspTold a, in GraspTold b) =>
            a.Inserted == b.Inserted && MathF.Abs(MathF.IEEERemainder(a.Setting.Around - b.Setting.Around, 360)) < 1 && MathF.Abs(a.Setting.Knuckle - b.Setting.Knuckle) < 1 &&
            MathF.Abs(MathF.IEEERemainder(a.Setting.Swing - b.Setting.Swing, 360)) < ToldArmWithin && MathF.Abs(a.Setting.Raise - b.Setting.Raise) < ToldArmWithin &&
            MathF.Abs(a.Setting.Forward - b.Setting.Forward) < ToldArmWithin && FingersApart(a.Grip, b.Grip) < ToldFingerWithin &&
            Apart(a.Turn, b.Turn) < 1 && Vector3.Distance(a.Hold, b.Hold) < 0.0005f;

        public void Write(StringBuilder text) {
            text.Append('[');
            for(var i = 0; i < n.Length; i++) {
                if(i > 0) text.Append(',');
                text.Append(n[i].ToString("0.####", CultureInfo.InvariantCulture));
            }
            text.Append(']');
        }

        public static bool Same(ToldGrasp? a, ToldGrasp? b) => a == b || a != null && b != null && a.n.AsSpan().SequenceEqual(b.n);

        /// <summary>From a pair: null for anything that isn't a grasp - then the plain way shows the hand.</summary>
        public static ToldGrasp? Read(JsonElement hold) {
            if(!hold.TryGetProperty("ng", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() is not (Count or Count + 1)) return null;   // (an older sender's: no share)
            var n = new float[a.GetArrayLength()];
            for(var i = 0; i < n.Length; i++) {
                if(Finite(a[i]) is not { } v) return null;
                n[i] = v;
            }
            if(new Quaternion(n[16], n[17], n[18], n[19]).LengthSquared() is not (> 0.8f and < 1.2f) || new Vector3(n[20], n[21], n[22]).Length() > 0.3f ||
               n[5] is not (>= 1 and <= 15) && n[5] != 0) return null;
            n[5] = MathF.Round(n[5]);
            (n[0], n[2]) = (MathF.IEEERemainder(n[0], 360), MathF.IEEERemainder(n[2], 360));
            n[1] = Math.Clamp(n[1], 0, 90);
            for(var i = 3; i < 5; i++) n[i] = Math.Clamp(n[i], -15, 15);
            for(var i = 6; i < 16; i++) n[i] = Math.Clamp(n[i], -45, 120);
            if(n.Length > Count) n[Count] = Math.Clamp(n[Count], 0, 1);
            return new(n);
        }
    }
}
