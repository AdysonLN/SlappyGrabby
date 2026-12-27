using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Ape;
using SolvedArm = Ape.ArmPose;

namespace GrabbySlappy;

internal sealed unsafe partial class HandPoser : Arms.IGraspAim {
    // Easing the chosen turn would keep starting the search over. Keep the eased palm for a refusal.
    Vector3 Arms.IGraspAim.Facing(int side) {
        var solve = handSolves[side];
        solve.HandUndo = Matrix4x4.Invert(solve.HandDelta, out var undo) ? undo : Matrix4x4.Identity;
        PrepareReach(solve);
        AimDirectedGrip(solve, null, solve.HandUndo, placed: true);
        var chosen = solve.FacePosed;
        solve.FacePosed = solve.PalmFace;
        solve.DirectedGrip = false;   // (don't turn the grip a second time this frame)
        return solve.ShaftArmGrip ? chosen : default;
    }
}

// A hand DPS held by the shape of what it holds (APE's ArmGrasp, its docs/arm.md "Round a shaft, into an opening"): a
// stroking hand round the measured shaft, a fingering hand's middle finger into the measured opening - the whole arm worked
// out, out of both bodies. Behind Measured spots; whatever it can't hold goes the plain way (Hands.cs).
//  - the shaft's place along it and the fingering's depth come from the stroke as before; the hand goes along with its choices;
//  - settled once it's held, or refused (the plain way then, for the rest of the hold); the bodies are waited for a moment;
//  - the shaft stands for itself as a tube: its own mesh is left out of the questions (BodyData.Shaft);
//  - the pairs are told the choices (GraspTold), and make the hand again on their own measure of the shaft or the opening.
internal sealed partial class Arms {
    // Choosing the turn advances it. Leave the starting turn alone until there's a measured shaft.
    internal interface IGraspAim {
        Vector3 Facing(int side);
    }

    /// <summary>One hand of yours held this way.</summary>
    private sealed class GraspHand(HandHold hold, ArmScene scene, int side) {
        private readonly ArmGrasp grasp = new(scene.Mine.Rigs[side]) { Regrip = true };
        private ToldGrasp words = new(hold.Finger);
        private bool back, there;
        private float lost;
        private int seen = -1;
        public HandHold Hold => hold;
        public ArmScene Scene { get; private set; } = scene;
        public GraspTube Tube { get; } = new(MeasuredRingsMost + 2);
        public ArmState State => grasp.State;
        public bool Shown => grasp.Driver.Shown.Reaches;
        public bool GoingPlain { get; private set; }
        public bool Missed(int through) => seen >= 0 && seen < through;

        // A new hold while the arm is out. Release starts a fresh search but keeps the driver.
        public void Take(HandHold next) {
            grasp.Release();
            Tube.Clear();
            hold = next;
            words = new(hold.Finger);   // (the last hold's words may still be going out)
            back = there = GoingPlain = false;
            lost = 0;
            (hold.Arm.Grasp, hold.Arm.GraspTold) = (true, null);
        }

        public void GoPlain() {
            GoingPlain = Shown;
            back = false;   // (even on the way back, start from the last arm drawn)
            if(!GoingPlain) hold.Weight = 0;
        }

        // A new reading of their body doesn't change the arm that holds it.
        public ArmScene On(ArmScene? ready) {
            if(ready != null && ready.Mine == Scene.Mine) Scene = ready;
            return Scene;
        }

        // The frame is empty when the measurement is missing. Show keeps the last arm a moment, fingers and all.
        public ArmProgress Show(in ArmFrame frame, in Matrix4x4 metres, bool otherToCome, float share, Vector3 facing, in GraspOpening opening, float depth, float deepest, float dt) {
            seen = renderFrame;
            var surface = Scene.Surface;
            if(GoingPlain || hold.Releasing || hold.OwnerOut) {
                if(!back) {
                    grasp.Release();
                    back = true;
                    lost = 0;
                    if(GoingPlain) {
                        Tube.Clear();
                        dt = 0;   // (start with the last arm drawn, fingers and helpers too)
                    }
                }
                surface.Rebind();
            } else {
                back = false;
                // (your arm, the other one if it's still to be posed, and the shaft's own skin: the tube stands for that)
                Span<Part> left = stackalloc Part[3];
                left[0] = new(0, 0, side + 1);
                if(otherToCome) left[1] = new(0, 0, 2 - side);
                var own = otherToCome ? 2 : 1;
                if(!hold.Finger) left[own] = new(Scene.Theirs == null ? 0 : 1, 0, BodyData.Shaft);
                var count = hold.Finger ? own : own + 1;
                surface.Rebind(left[..count]);
                var was = grasp.State;
                var state = hold.Finger
                    ? grasp.Finger(frame, opening, depth, deepest, GraspFingers, surface, left[..own], dt)
                    : grasp.TubeToward(frame, Tube, share, !hold.Grip.ThumbToBase, Vector3.TransformNormal(-facing, metres), surface, left[..own], left[own..count], dt);
                if(state != was && (state is ArmState.Held or ArmState.Refused or ArmState.Lost) && LoggingOn)
                    Log.Information($"[grasp] your {new OurText(SideName[side])} hand {(hold.Finger ? "fingering" : "on the shaft")}: {state} ({grasp.Queries} questions, {grasp.Room * 1000:0.0} mm off the body)");
                if(state == ArmState.Held) {
                    (hold.Arm.Grasp, hold.Arm.GraspWaited, hold.Away, lost) = (true, 0, false, 0);
                    // A replacement is held too. Tell the new grip while the arm is still going over.
                    var told = grasp.Tell();
                    if(there && ToldGrip.Replaced(words.Value, told)) there = false;
                    hold.Arm.GraspTold = words.Of(told, hold.Arm.GraspTold);
                } else if(state == ArmState.Lost || state == ArmState.Searching && lost > 0) {
                    // APE keeps the same arm through the search after a loss.
                    lost += Math.Clamp(dt, 0f, 0.1f);
                } else if(state == ArmState.Searching && Shown && hold.Arm.GraspTold == ToldGrasp.Waiting) {
                    // Give the new grip the usual wait, keeping the arm where it was, even halfway home.
                    hold.Arm.GraspWaited += Math.Clamp(dt, 0f, 0.1f);
                    dt = 0;
                }
                if(state == ArmState.Refused || lost > GraspLostFor || hold.Arm.GraspWaited > GraspWait) {
                    GoPlain();
                    GraspNot(hold, side, state == ArmState.Refused ? "no arm holds it" : "its arm can't follow");
                    return GoingPlain ? ArmProgress.Moving : ArmProgress.Home;
                }
            }
            var progress = grasp.Show(frame, Scene.Mine.Model, metres, dt, surface);
            if(GoingPlain) {
                GoingPlain = progress != ArmProgress.Home;
                return progress;
            }
            // Weight still eases what goes with the hand. Only the driver knows when the arm is back.
            if(!Shown) hold.Weight = 0;
            else if(progress == ArmProgress.There) hold.Weight = 1;
            if(hold.Finger) {
                there = FingerThere(grasp.Driver, progress, there && State == ArmState.Held);
                GraspFingerNote(hold, grasp.Along, depth, there);
            }
            if(back && progress == ArmProgress.Home) (hold.Arm.Grasp, hold.Arm.GraspTold) = (null, null);
            return progress;
        }
    }

    private readonly GraspHand?[] graspHands = new GraspHand?[2];
    private const float GraspWait = 2f;                              // seconds the bodies are waited for before it goes the plain way
    // (the middle fingertip this near where the hand's shape puts it (metres): in her)
    internal const float FingerInWithin = 0.02f;
    internal const float GraspRubDepth = 0.005f, GraspInDepth = 0.027f;   // m past the entry, her size: rubbing her, and in - the finger's own stroke, the hand stays
    private const float GraspLostFor = 0.5f;                         // seconds a held arm that can't follow keeps its last pose before it goes the plain way
    private const int GraspFingers = 0b10;                           // the middle finger in, as the old pose has it

    /// <summary>UI, after the hands have been chosen. The driver stays with the hand across holds.</summary>
    internal void PrepareGrasp(int side, HandHold? hold, bool enabled) {
        if(hold == null) { graspHands[side] = null; return; }
        var mine = graspHands[side];
        // The bone update has run. If it skipped this arm, its last pose isn't the one on screen any more.
        if(mine != null && mine.Missed(renderFrame)) {
            if(mine.Hold == hold && hold.Arm.Grasp == true) (hold.Arm.Grasp, hold.Arm.GraspTold, hold.Weight) = (null, null, 0);
            graspHands[side] = mine = null;
        }
        var canTake = (hold.Stroking || hold.Finger) && !hold.Slap && hold.Arm.Grasp != false;
        var plain = !enabled || !canTake || hold.Pat;
        if(plain && hold.Arm.GraspTold == ToldGrasp.Waiting) hold.Arm.GraspTold = null;
        if(plain && mine == null) return;
        armScenes.TryGetValue(hold.Actor, out var scene);
        if(mine != null && mine.Hold != hold) {
            if(canTake && mine.Shown && (scene == null || scene.Mine == mine.Scene.Mine)) mine.Take(hold);
            else graspHands[side] = mine = null;
        }
        // The plain arm still needs the driver until the hand has gone over to it.
        if(plain) {
            if(mine?.Shown != true || scene != null && scene.Mine.Rig != mine.Scene.Mine.Rig) graspHands[side] = null;
            return;
        }
        if(hold.Releasing) return;
        // The first message can go out before either body is ready.
        hold.Arm.GraspTold ??= ToldGrasp.Waiting;
        if(scene == null || mine?.Scene.Mine == scene.Mine) return;
        graspHands[side] = new(hold, scene, side);
    }

    internal void DropGrasps() {
        Array.Clear(graspHands);
        toldPeople.Clear();
    }

    // Another grasp takes the driver on its way back. A plain hand still waits for the ordinary fade.
    internal static bool TakesOverGrasp(HandHold? hand, ToldGrasp? next) =>
        hand is { Releasing: true, Arm.Grasp: true } && (next != null || hand.Weight <= 0);

    /// <summary>A pair's hand DPS to be made from the grasp they told.</summary>
    internal static bool GoesToldGrasp(HandHold hold, nint actor, bool plainOnly, bool grip, bool fingering) {
        if(plainOnly || hold.Arm.GraspTold is not { } told || hold.Slap || hold.Pat) return false;
        var taking = fingering || hold.Stroking && (told == ToldGrasp.Waiting || grip && !hold.Finger);
        return (hold.Arm.Grasp == true || !hold.Releasing && taking) && !LalaOnly(actor) && !LalaOnly(hold.Actor);
    }

    private bool ArmBodyFresh(nint who, ArmBody made) => Skin(who) is { } cloud && cloud.Surface == made.Mesh;

    /// <summary>
    /// A hand DPS of yours held by its grasp: the arm worked out and written, the way there and back round your body. While it's
    /// looked for, or the bodies are made, the arm stays as animated (the hand comes in from there once it's held). False: the plain
    /// way poses it - refused, lost, waited for too long (then for the rest of the hold), or letting go of one never held.
    /// </summary>
    /// <param name="fit">How close round a shaft it goes (the PenisFit setting).</param>
    /// <param name="aim">Where the palm faces in your model, null to leave the choice to the arm.</param>
    internal unsafe bool PoseGrasp(HandHold hold, int side, bool otherToCome, nint actor, Body body, hkaPose* pose, bool fingering, float depth, float deepest, float fit, IGraspAim? aim,
        Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float dt) {
        var tree = Subtree(body, pose, ArmRoot(body, pose, side));
        var mine = graspHands[side];
        if(mine == null || mine.Hold != hold || mine.Missed(renderFrame - 1) || !SkeletonOf(mine.Scene.Mine, pose))
            return GraspWaits(hold, side, pose, tree, blendFrom, dt, "the bodies aren't prepared", armMaking is { IsCompleted: false });
        var current = SceneFor(hold, actor, pose);
        var scene = mine.On(current);
        var made = scene.Mine;
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        ReadArmBody(made, actor, body, pose);
        var metres = Matrix4x4.CreateScale(rootScale);
        var frame = made.Rigs[side].Read(made.Model, metres);
        scene.Input[0] = new(0, made.Model, rootScale, Matrix4x4.Identity);
        var ready = scene == current && ArmBodyFresh(actor, made) &&
            (scene.Theirs is not { } theirs || ArmBodyFresh(hold.Actor, theirs) && ReadThem(scene, theirs, actor));
        // (redrawn: their last pose still gives the arm a way back)
        var bound = (scene.Theirs == null || scene.Input[1].Model != null) && scene.Frame.Bind(scene.Input, renderFrame);
        var share = 0f;
        GraspOpening opening = default;
        var back = hold.Releasing || hold.OwnerOut;
        var measured = ready && bound && (hold.Finger
            ? !back && fingering && MeasuredGraspOpening(hold.Actor, hold.Grip.FingerWhich, rootAt, rootTurn, out opening)
            : MeasuredShaftTube(hold.Actor, mine.Tube, rootAt, rootTurn, fit, hold.Grip.StrokeThick, hold.Grip.GripPointWorld, out share));
        if(!measured) mine.Tube.Clear();
        var facing = aim != null && measured && frame.IsValid && !back ? aim.Facing(side) : default;
        var progress = mine.Show(measured || back ? frame : default, metres, otherToCome, share, facing, opening, depth, deepest, dt);
        if(hold.Arm.Grasp == false) return false;
        if(progress == ArmProgress.Home && !back && mine.State != ArmState.Held)
            return GraspWaits(hold, side, pose, tree, blendFrom, dt, !ready ? "the bodies aren't prepared" : measured ? "still looking" :
                fingering ? "her opening isn't measured" : "the shaft isn't measured", !ready && armMaking is { IsCompleted: false });
        if(mine.Shown) WriteArmBones(made, pose, tree, touched);
        return true;
    }

    /// <summary>
    /// Not held by its grasp yet: the arm left as animated, the hand not there (it comes in from the animation once held). Waited
    /// for too long - the time a body's still being made isn't counted - it goes the plain way. False: that, or it's being let go of.
    /// </summary>
    private unsafe bool GraspWaits(HandHold hold, int side, hkaPose* pose, int[] tree, Dictionary<int, hkQsTransformf> blendFrom, float dt, string why, bool making) {
        if(hold.Releasing) return false;
        if(!making) hold.Arm.GraspWaited += Math.Clamp(dt, 0f, 0.1f);
        if(hold.Arm.GraspWaited > GraspWait) return GraspNot(hold, side, why);
        if(hold.Arm.Grasp == true && LoggingOn) Log.Information($"[grasp] your {new OurText(SideName[side])} hand looked for again: {new OurText(why)}");
        (hold.Arm.Grasp, hold.Arm.GraspTold, hold.Weight) = (null, ToldGrasp.Waiting, 0);
        if(hold.Finger) GraspFingerNote(hold, 0, 0, false);
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        return true;
    }

    /// <summary>The plain way for the rest of the hold.</summary>
    private static bool GraspNot(HandHold hold, int side, string why) {
        if(LoggingOn) Log.Information($"[grasp] your {new OurText(SideName[side])} hand goes the plain way: {new OurText(why)}");
        (hold.Arm.Grasp, hold.Arm.GraspTold) = (false, null);
        return false;
    }

    /// <summary>The hold no longer goes by a grasp, even if the driver still has the arm out.</summary>
    internal void PlainGrasp(HandHold hold, int side) {
        hold.Arm.GraspTold = null;
        if(hold.Arm.Grasp != true) return;
        hold.Arm.Grasp = false;
        if(graspHands[side] is { } mine && mine.Hold == hold && !mine.Missed(renderFrame - 1)) mine.GoPlain();
    }

    /// <summary>The plain arm, as posed this frame, is the animation the driver goes back to. True until it's there.</summary>
    internal unsafe bool FromGrasp(HandHold hold, int side, nint actor, Body body, hkaPose* pose, Vector3 rootScale, HashSet<int> touched, float dt) {
        if(graspHands[side] is not { GoingPlain: true } mine || mine.Hold != hold || mine.Missed(renderFrame - 1)) return false;
        var scene = mine.Scene;
        var made = scene.Mine;
        if(!SkeletonOf(made, pose)) return false;
        ReadArmBody(made, actor, body, pose);
        scene.Input[0] = new(0, made.Model, rootScale, Matrix4x4.Identity);
        if(scene.Theirs is { } theirs) ReadThem(scene, theirs, actor);
        scene.Frame.Bind(scene.Input, renderFrame);
        var metres = Matrix4x4.CreateScale(rootScale);
        var frame = made.Rigs[side].Read(made.Model, metres);
        if(mine.Show(frame, metres, false, 0, default, default, 0, 0, dt) == ArmProgress.Home) return false;
        WriteArmBones(made, pose, Subtree(body, pose, ArmRoot(body, pose, side)), touched);
        // The wrist the plain way asked for isn't where the hand is yet.
        hold.Arm.HasWantedHand = false;
        hold.Grip.FollowFrame = -1;
        return true;
    }

    // Moving also covers easing a stroke. Once there, only a new way over sets the hand off again.
    private static bool FingerThere(ArmDriver driver, ArmProgress progress, bool stayed) {
        if(!stayed || progress != ArmProgress.Moving) return progress == ArmProgress.There;
        driver.Request(out var from, out _);
        return !from.Reaches;
    }

    /// <summary>A fingering hand as held: how deep the middle finger is - the strokes, the moans and her opening go by it.</summary>
    private static void GraspFingerNote(HandHold hold, float along, float depth, bool there) {
        hold.Grip.FingerDepth = there ? MathF.Max(along, 0f) : 0;
        hold.Grip.FingerOff = there ? MathF.Abs(along - depth) : float.MaxValue;
        hold.Grip.FingerIn = there && !hold.Away && !hold.Releasing && hold.Grip.FingerOff <= FingerInWithin;
        hold.Grip.FingerInFrame = renderFrame;
        if(hold.Grip.FingerIn) hold.Grip.FingerInAt = clock.Elapsed.TotalSeconds;
        else if(!there) hold.Grip.FingerInAt = -10;   // (the last stroke's grace doesn't carry over to another reach)
    }

    /// <summary>One grasp told by a pair. The stroke runs here, the choices come from them about ten times a second.</summary>
    private sealed class ToldGrip(HandHold hold, ArmRig rig) {
        private readonly ArmDriver driver = new(rig);
        private ToldGrasp? last;
        private GraspSetting eased;
        private SolvedArm before;
        private bool off, there;
        private float lastAt, lastSpeed;
        private int seen = -1;
        public HandHold Hold => hold;
        public GraspTube Tube { get; } = new(MeasuredRingsMost + 2);
        public bool Missed => seen >= 0 && seen < renderFrame - 1;
        public bool Shown => driver.Shown.Reaches;
        public bool NeedsWay => !Shown && !off || driver.Request(out _, out _) != 0 ||
            (hold.Releasing || hold.OwnerOut ? last != null : !off && last != hold.Arm.GraspTold);

        public void Take(HandHold next) {
            hold = next;
            Tube.Clear();
            off = there = false;
            last = null;   // (even the same words on another body are a change of grip)
        }

        // There's no new-grip bit. A turn further than a held grasp can go between messages is for the driver
        // to go over to, as is a change of thumb. Small steps keep the held arm's own easing.
        public static bool Replaced(in GraspTold a, in GraspTold b) =>
            a.Inserted != b.Inserted || Apart(a.Turn, b.Turn) > ToldHandWithin ||
            MathF.Abs(MathF.IEEERemainder(a.Setting.Around - b.Setting.Around, 360)) > 90 * ToldTakes ||
            MathF.Abs(a.Setting.Swing - b.Setting.Swing) > 120 * ToldTakes ||
            MathF.Abs(a.Setting.Raise - b.Setting.Raise) > 30 * ToldTakes || MathF.Abs(a.Setting.Forward - b.Setting.Forward) > 30 * ToldTakes;

        public ArmProgress Show(in ArmFrame frame, Matrix4x4[] model, in Matrix4x4 metres, float share, in GraspOpening opening, float depth, float deepest, float dt, int queries) {
            seen = renderFrame;
            var told = hold.Arm.GraspTold;
            var back = hold.Releasing || hold.OwnerOut || told == null;
            var waiting = !back && told == ToldGrasp.Waiting;
            var changed = false;
            SolvedArm goal = default;
            if(waiting) {
                // Leave a first hand as animated, a replacement where the driver last drew it.
                hold.Weight = 0;
                dt = 0;
            } else if(!back && told != null) {
                var value = told.Value;
                changed = last == null || last != told && Replaced(last.Value, value);
                if(changed) before = default;   // (the driver takes the fingers over with the rest of the arm)
                eased = changed ? value.Setting : ArmGrasp.Ease(eased, value.Setting, dt);
                value = value with { Setting = eased };
                var here = hold.Finger
                    ? ArmGrasp.Build(rig, frame, opening, depth, deepest, value, before, dt)
                    : ArmGrasp.Build(rig, frame, Tube, share, value, before, dt);
                // They may stand further apart here. Take it again only well inside the limits.
                off = !here.Reaches || !(ArmLimits.Keep(here.Angles).Most < (off ? 1.2f : 1.35f));
                if(!off) (goal, hold.Away) = (here, false);
            }
            // Only the stroke's own acceleration counts, as in ArmGrasp.Show. In an opening the hand goes
            // a quarter of the way with the finger. A moving body or a new grip adds nothing.
            var at = hold.Finger ? depth * .25f : share;
            var follows = goal.Reaches && !changed && dt > 1e-5f;
            var speed = follows ? (at - lastAt) * (hold.Finger ? 1 : Tube.Length) / dt : 0;
            var pushed = follows ? MathF.Abs(speed - lastSpeed) / dt : 0;
            if(dt > 0) (lastAt, lastSpeed) = (at, speed);
            if(told == null && last != null) dt = 0;   // (the plain arm takes over from the last frame drawn)
            last = goal.Reaches ? told : null;
            before = goal;
            var was = Shown;
            var progress = driver.Write(back || goal.Reaches ? frame : default, goal, model, metres, dt,
                queries: queries, changed: changed, pushed: pushed, tube: Tube.Count >= 2 ? Tube : null);
            hold.Arm.Grasp = progress == ArmProgress.Home ? null : true;
            if(told != null && (was || goal.Reaches)) {
                if(!was || !Shown) hold.Weight = 0;
                if(progress == ArmProgress.There) hold.Weight = 1;
            }
            if(hold.Finger) {
                there = FingerThere(driver, progress, there && goal.Reaches && !changed);
                if(told != null) GraspFingerNote(hold, depth, depth, there);
            }
            return waiting ? ArmProgress.Moving : progress;   // (Home would set the plain arm off)
        }
    }

    private unsafe (ArmBody, ToldGrip)? ToldGripFor(HandHold hold, int side, nint actor, hkaPose* pose) {
        if(ToldBody(actor, pose) is { Making.IsCompletedSuccessfully: true } person) {
            var (made, sides) = person.Making.Result;
            if(sides[side].Grasp is { Missed: false } grip && grip.Hold == hold) return (made, grip);
        }
        hold.Arm.Grasp = null;
        return null;
    }

    private int ToldQueries(ToldGrip grip) => !grip.NeedsWay || RoomForToldWay() ? 250 : 0;

    /// <summary>A pair's grasp, made on their bones with this screen's own measure and stroke. False: the plain way shows it.</summary>
    internal unsafe bool PoseToldGrasp(HandHold hold, int side, nint actor, Body body, hkaPose* pose, bool fingering, float depth, float deepest, float fit,
        Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float dt) {
        if(ToldGripFor(hold, side, actor, pose) is not var (made, grip)) {
            // Even the finished grip can get here before their arm is ready.
            if(hold.Releasing || hold.OwnerOut || (hold.Arm.ToldWaited += dt) > ToldWait) return false;
            ArmAsAnimated(body, pose, side, blendFrom);
            hold.Weight = 0;
            if(hold.Finger) GraspFingerNote(hold, 0, 0, false);
            return true;
        }
        hold.Arm.ToldWaited = 0;
        var tree = Subtree(body, pose, ArmRoot(body, pose, side));
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        ReadArmBody(made, actor, body, pose, only: side);
        var metres = Matrix4x4.CreateScale(rootScale);
        var frame = made.Rigs[side].Read(made.Model, metres);
        var back = hold.Releasing || hold.OwnerOut;
        var share = 0f;
        GraspOpening opening = default;
        var waiting = !back && hold.Arm.GraspTold == ToldGrasp.Waiting;
        var measured = !waiting && (hold.Finger
            ? !back && fingering && MeasuredGraspOpening(hold.Actor, hold.Grip.FingerWhich, rootAt, rootTurn, out opening)
            : (back || hold.Grip.HasChain) && MeasuredShaftTube(hold.Actor, grip.Tube, rootAt, rootTurn, fit, hold.Grip.StrokeThick, hold.Grip.GripPointWorld, out share));
        if(!measured) grip.Tube.Clear();
        var progress = grip.Show(measured || back ? frame : default, made.Model, metres, share, opening, depth, deepest, dt, waiting ? 0 : ToldQueries(grip));
        if(progress == ArmProgress.Home && !back) return false;
        if(grip.Shown) WriteArmBones(made, pose, tree, touched);
        return true;
    }

    // They stopped telling a grasp but kept the hold. Go home to the arm the plain way just posed.
    internal unsafe bool FromToldGrasp(HandHold hold, int side, nint actor, Body body, hkaPose* pose, Vector3 rootScale, HashSet<int> touched, float dt) {
        if(ToldGripFor(hold, side, actor, pose) is not var (made, grip)) return false;
        ReadArmBody(made, actor, body, pose, only: side);
        var metres = Matrix4x4.CreateScale(rootScale);
        var frame = made.Rigs[side].Read(made.Model, metres);
        grip.Tube.Clear();
        if(grip.Show(frame, made.Model, metres, 0, default, 0, 0, dt, ToldQueries(grip)) == ArmProgress.Home) return false;
        WriteArmBones(made, pose, Subtree(body, pose, ArmRoot(body, pose, side)), touched);
        hold.Arm.HasWantedHand = false;
        hold.Grip.FollowFrame = -1;
        return true;
    }

    /// <summary>A grasp as it's told, rounded as it's sent. A pair's stays as it came.</summary>
    internal sealed class ToldGrasp {
        // An empty array says the grip is still being looked for. Older readers skip it.
        public static readonly ToldGrasp Waiting = new([]);
        public const int Count = 23;   // the five choices, the fingers in, five fingers' two bends, the hand's turn, its point; round a shaft one more: the share they were told at
        private readonly float[] n, other;
        private int revision;
        public GraspTold Value { get; private set; }

        // Your hand: room for the next grip while the last one can still be sent.
        public ToldGrasp(bool finger) {
            n = new float[finger ? Count : Count + 1];
            other = new float[n.Length];
        }

        private ToldGrasp(float[] numbers) {
            n = other = numbers;
            if(numbers.Length != 0) Value = From(numbers);
        }

        private float[] Numbers(int which) => (which & 1) == 0 ? n : other;

        private static GraspTold From(float[] n) {
            var grip = new Grip();
            for(var i = 0; i < 5; i++) grip[i] = new(n[6 + i * 2], n[7 + i * 2]);
            return new(new(n[0], n[1], n[2], n[3], n[4]), (int)n[5], grip, Quaternion.Normalize(new(n[16], n[17], n[18], n[19])), new(n[20], n[21], n[22]), n.Length > Count ? n[Count] : float.NaN);
        }

        /// <summary>The one told last while it's as good as this (null: none could be made of it).</summary>
        public ToldGrasp? Of(in GraspTold g, ToldGrasp? last) {
            if(last != null && last != Waiting && Near(g, last.Value)) return last;
            var next = revision + 1;
            var n = Numbers(next);
            var s = g.Setting;
            if(n.Length > Count) n[Count] = Fine(Math.Clamp(g.Along, 0f, 1f));
            (n[0], n[1], n[2], n[3], n[4], n[5]) = (Tenth(s.Around), Tenth(s.Knuckle), Tenth(s.Swing), Tenth(s.Raise), Tenth(s.Forward), g.Inserted);
            for(var i = 0; i < 5; i++) (n[6 + i * 2], n[7 + i * 2]) = (Tenth(g.Grip[i].X), Tenth(g.Grip[i].Y));
            (n[16], n[17], n[18], n[19]) = (Fine(g.Turn.X), Fine(g.Turn.Y), Fine(g.Turn.Z), Fine(g.Turn.W));
            (n[20], n[21], n[22]) = (Fine(g.Hold.X), Fine(g.Hold.Y), Fine(g.Hold.Z));
            foreach(var v in n) if(!float.IsFinite(v)) return last;
            Value = From(n);
            Volatile.Write(ref revision, next);
            return this;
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
            // The bone update can replace the grip while the UI is making the message.
            Span<float> n = stackalloc float[this.n.Length];
            int seen;
            do {
                seen = Volatile.Read(ref revision);
                Numbers(seen).AsSpan().CopyTo(n);
                Thread.MemoryBarrier();
            } while(seen != Volatile.Read(ref revision));
            text.Append('[');
            for(var i = 0; i < n.Length; i++) {
                if(i > 0) text.Append(',');
                text.Append(n[i].ToString("0.####", CultureInfo.InvariantCulture));
            }
            text.Append(']');
        }

        public static bool Same(ToldGrasp? a, ToldGrasp? b) => a == b || a != null && b != null && a.Numbers(a.revision).AsSpan().SequenceEqual(b.Numbers(b.revision));

        /// <summary>From a pair: null for anything that isn't a grasp - then the plain way shows the hand.</summary>
        public static ToldGrasp? Read(JsonElement hold) {
            if(!hold.TryGetProperty("ng", out var a) || a.ValueKind != JsonValueKind.Array) return null;
            if(a.GetArrayLength() == 0) return Waiting;
            if(a.GetArrayLength() is not (Count or Count + 1)) return null;   // (an older sender's: no share)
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
