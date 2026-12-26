using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Ape;

namespace GrabbySlappy;

// The hover preview of a hand that'd go the rebuilt way (ArmHold.cs): the arm the click will bring, not the plain way's. A
// search is tens of milliseconds, so it's done in the background, and the ghost made of what it found. Clicked there, the
// hold takes that arm over instead of looking again.
// Who owns what:
//  - the bone update: all the fields below, and an ArmLook's bodies (the live ones' mesh, rig and rest, which never change,
//    with poses of their own: what the hands read this frame isn't touched). The ghost and the click both run there;
//  - the search: an ArmLook's scene and slides, nobody else's. One search at a time - each waits for the one before it to be
//    out - so they're never used by two;
//  - an ArmSearch goes to the background whole, with copies of the poses, and is only read from then on (Seen and Taken: the
//    bone update's alone). What it found comes back as its task's result.
internal sealed partial class Arms {
    /// <summary>What the preview needs for hands on one person's skin.</summary>
    private sealed class ArmLook(ArmScene of) {
        public readonly ArmScene Of = of;                  // the live hands' (never touched: only to know it's still the one there)
        public readonly ArmBody Mine = of.Mine.Apart();
        public readonly ArmBody? Theirs = of.Theirs?.Apart();
        public PoseInput Them;
        public volatile bool Broken;                       // (a search threw: the plain ghost from then on, not an error every frame)
        // the search's:
        private ArmScene? scene;
        private readonly ArmSlide?[] slides = new ArmSlide?[2];
        private readonly ArmFound?[] held = new ArmFound?[2];   // (what each of them found last, while it still holds just that)

        /// <summary>In the background. Null: stopped, or these poses are of no use.</summary>
        public ArmFound? Find(ArmSearch what) {
            if(what.Stop.IsCancellationRequested) return null;
            scene ??= new(Mine, Of.On, Theirs);
            if(!scene.Frame.Bind(what.Poses)) return null;
            scene.Surface.Rebind(what.Own);
            var rig = Mine.Rigs[what.Side];
            var frame = rig.Read(what.Poses[0].Model, Matrix4x4.CreateScale(what.Poses[0].RootScale));
            var slide = slides[what.Side] ??= new(rig);
            slide.Reach = what.Reach;
            // (the one shown: gone on with, as a held hand is, so it can give way a little where the body's come into it. Else taken
            // up where it was, and only then looked for anew: another arm is a jump to see)
            var again = what.From is { } from && (held[what.Side] == from && slide.Update(frame, what.Ask, scene.Surface, what.Own, ArmLookGoesOn) == ArmState.Held ||
                from.Start is { } start && slide.Begin(start, frame, what.Ask, scene.Surface, what.Own, ArmLookTick));
            held[what.Side] = null;
            if(!again) slide.Release();
            var state = again ? ArmState.Held : ArmState.Searching;
            while(state == ArmState.Searching) {
                if(what.Stop.IsCancellationRequested) return null;
                state = slide.Update(frame, what.Ask, scene.Surface, what.Own, ArmLookTick);
            }
            if(state == ArmState.Refused) return new(false, default, null);
            // (just taken, its fingers are still straight and its palm up: as it'll lie a moment later. One shown before is that already)
            for(var n = again ? 0 : ArmLookSettles; n > 0 && state == ArmState.Held; n--) {
                if(what.Stop.IsCancellationRequested) return null;
                state = slide.Update(frame, what.Ask, scene.Surface, what.Own, ArmLookTick);
            }
            return state == ArmState.Held ? held[what.Side] = new(true, slide.Solver.Pose.Tell(frame), slide.Start) : null;
        }
    }

    /// <summary>An arm looked for: for whose skin and which hand, where on it (at rest: it's the same spot however they move)
    /// and where that was, what's asked. All in metres round your root, turned as you are.</summary>
    private sealed class ArmSearch(ArmLook look, int side, Vector3 rest, Vector3 contact, PoseInput[] poses, Ape.ArmAsk ask, Part[] own, float reach, ArmFound? from) {
        public readonly ArmLook Look = look;
        public readonly int Side = side;
        public readonly Vector3 Rest = rest, Contact = contact;
        public readonly PoseInput[] Poses = poses;
        public readonly Ape.ArmAsk Ask = ask;
        public readonly Part[] Own = own;
        public readonly float Reach = reach;
        public readonly ArmFound? From = from;             // the arm shown there already: kept if it still passes
        public readonly long At = Environment.TickCount64;
        public readonly CancellationTokenSource Stop = new();
        public Task<ArmFound?> Found = null!;
        public bool Seen;                                  // (the ghost's been made since it was found, or it's not hurried for it)
        public bool Taken;                                 // (what it found has been looked at: TakeArmFound)
        public ArmFound? Answer => Found.IsCompletedSuccessfully ? Found.Result : null;
        public bool For(ArmLook who, int hand, Vector3 spot, float within) => Look == who && Side == hand && Vector3.Distance(Rest, spot) <= within;
    }

    /// <summary>Held: the arm, and where to begin with it. Else no arm holds it there.</summary>
    private sealed class ArmFound(bool held, ArmTold arm, ArmStart? start) {
        public readonly bool Held = held;
        public readonly ArmTold Arm = arm;
        public readonly ArmStart? Start = start;
        public readonly long At = Environment.TickCount64;   // (when the search was through, not when it was asked for)
    }

    internal const float PreviewSameSpot = 0.008f;   // (m: the mouse as good as still - as Near has it)
    private readonly ArmLook?[] armLooks = new ArmLook?[2];   // your own skin, and the one of the others the mouse was on last
    private ArmSearch? armAsked, armSeen;      // the newest search; the last one that found something out: what the ghost goes by
    private Task armSearching = Task.CompletedTask;
    private long armLookingSince;              // with nothing to show for it (0: there is)
    private long armWantedAt;                  // when a ghost last asked for the newest search
    private bool armRefusedOnce;               // the arm shown wasn't held any more, nor was there another: shown till that's so twice in a row
    /// <summary>The ghost just made: none yet, it's still looked for (Waits); the plain one, but nothing holds it there (Far); it's of where the mouse
    /// was a moment ago: there, world (At).</summary>
    internal readonly record struct ArmGhost(bool Waits, bool Far, Vector3? At);
    internal ArmGhost GhostNow { get; private set; }
    /// <summary>Another one's made.</summary>
    internal void BeginArmGhost() => GhostNow = default;
    private const float ArmLookTick = 1 / 30f, ArmLookGoesOn = 0.1f, ArmLookGone = 0.025f, ArmLookStays = 0.1f, ArmShownNear = 0.01f;   // s, a tick and what a shown one's gone on by (the most a slide takes at once); m the mouse goes on for: a search to be stopped, a ghost not to stay behind; and a click to be where it was shown
    private const int ArmLookSettles = 30;     // so many ticks of holding it
    private const long ArmLookWait = 250, ArmLookAgain = 150, ArmRefusedFor = 2000, ArmShownWithin = 600, ArmUnwanted = 300;   // ms: till the plain ghost's shown; till an arm shown is made sure of again, one refused looked for again; how old one may be that's taken over by a click (which waits 180 before it's a grab); till a search no ghost asks for any more is stopped

    /// <summary>Every frame, after the ghost: what was made for bodies that are gone let go of. And a search
    /// no ghost asks for any more (the mouse off them, on a breast) - but not so soon that a press turning into a grab couldn't take it over.</summary>
    /// <param name="clickTime">What of a press isn't a grab yet, seconds.</param>
    internal void DropArmLooks(float clickTime) {
        for(var i = 0; i < 2; i++) {
            if(armLooks[i] is not { } look || armScenes.TryGetValue(look.Of.On, out var scene) && scene == look.Of) continue;
            armLooks[i] = null;
            if(armSeen?.Look == look || armAsked?.Look == look) ForgetArmFound();
        }
        if(armAsked is { Found.IsCompleted: false } going && Environment.TickCount64 - armWantedAt > MathF.Max(ArmUnwanted, clickTime * 1000 + 100)) going.Stop.Cancel();
    }

    /// <summary>The hover begins anew: what was found before is of a body that's moved on since.</summary>
    internal void ForgetArmFound() {
        armAsked?.Stop.Cancel();
        (armAsked, armSeen, armLookingSince, armRefusedOnce) = (null, null, 0, false);
    }

    /// <summary>What's been found is what the ghost goes by from now on. But not at once that there's no arm any more where one's
    /// shown: a body that sways may be back out of its way a moment later.</summary>
    private void TakeArmFound() {
        if(armAsked is not { Taken: false, Answer: { } found } done) return;
        done.Taken = true;
        if(armRefusedOnce = !found.Held && done.From != null && !armRefusedOnce) return;
        armSeen = done;
    }

    /// <summary>The arm for where the mouse is has just been found, or the first one: the ghost's made now, once for each,
    /// not when its turn comes.</summary>
    /// <param name="shown">There's a ghost already.</param>
    internal bool ArmGhostDue(Vector3 contact, bool shown) {
        if(armAsked is not { Seen: false, Found.IsCompleted: true } asked) return false;
        asked.Seen = true;
        return asked.From == null && (!shown || Vector3.Distance(asked.Contact, contact) < PreviewSameSpot);
    }

    /// <summary>Where on the skin at rest a hold is.</summary>
    private static Vector3? RestSpot(HandHold hold) =>
        hold.Spot.SurfMesh is { } mesh && (uint)hold.Spot.SurfTri < (uint)mesh.TriCount ? mesh.RestAt(hold.Spot.SurfTri, hold.Spot.SurfBary)
            : hold.Spot.ClickedCloud is { } cloud && (uint)hold.Spot.ClickedVertex < (uint)cloud.Vertices.Count ? cloud.Vertices[hold.Spot.ClickedVertex].Rest : null;

    /// <summary>The arm the ghost showed for this very click: what was shown is what comes.</summary>
    private ArmStart? ArmShownFor(HandHold hold, int side, ArmScene scene) {
        TakeArmFound();
        return armSeen is { Answer: { Held: true } found } shown && shown.Look.Of == scene && Environment.TickCount64 - shown.At < ArmShownWithin &&
            RestSpot(hold) is { } rest && shown.For(shown.Look, side, rest, ArmShownNear) ? found.Start : null;
    }

    /// <summary>
    /// The ghost of a hand that goes the rebuilt way: asked for as <see cref="PoseNewArm"/> will (spot, outward and fingers as
    /// there), and the last arm found put on the preview's own pose. True: that's done, or it's still being looked
    /// for (GhostNow.Waits). False: the plain ghost - none holds it there (Far: nor would leaning), or it takes too long.
    /// </summary>
    /// <param name="other">Your other hand.</param>
    /// <param name="posed">It's the first: the hand's there to be captured.</param>
    internal unsafe bool PreviewNewArm(HandHold hold, int side, HandHold? other, nint actor, Body body, PoseView pose, Vector3 spot, Vector3 outward, Vector3 fingers,
        Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, Dictionary<int, hkQsTransformf> blendFrom, out bool posed) {
        posed = false;
        if(outward == Vector3.Zero || RestSpot(hold) is not { } rest || SceneFor(hold, actor, pose) is not { } scene) return false;
        var mineToo = scene.Theirs == null;
        var leans = needs.MayLean(actor) && ArmStays(hold, actor, scene.Mine);
        ref var kept = ref armLooks[mineToo ? 0 : 1];
        if(kept?.Of != scene) {
            if(kept != null && (armSeen?.Look == kept || armAsked?.Look == kept)) ForgetArmFound();
            kept = new(scene);
        }
        var look = kept;
        if(look.Broken) return false;

        var tree = Subtree(body, pose, ArmRoot(body, pose, side));
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        var made = look.Mine;
        ReadArmBody(made, actor, body, pose);
        if(look.Theirs is { } theirs && !ReadThem(hold.Actor, theirs, actor, ref look.Them)) return false;
        var metres = Matrix4x4.CreateScale(rootScale);
        var rig = made.Rigs[side];
        // (your other hand: where it's held, and not minded if it's posed after this one - as it'll be with the click)
        if(other != null && armHands[1 - side] is { Pose: not null, Weight: > 0 } held && held.Frame >= renderFrame - 2 && held.Scene.Mine == scene.Mine && held.Shown.Reaches)
            held.Shown.Write(made.Rigs[1 - side], made.Rigs[1 - side].Read(made.Model, metres), made.Model, metres);
        var leftLast = other != null && OnRightArm(side == 0 ? hold : other);
        var frame = rig.Read(made.Model, metres);
        if(!frame.IsValid) return false;

        TakeArmFound();
        var now = Environment.TickCount64;
        var ask = new Ape.ArmAsk(spot * rootScale, outward, fingers);
        // (the mouse gone on: it stays till there's another - not a hand's width behind for long, though)
        var shown = armSeen != null && armSeen.For(look, side, rest, armSeen.Answer!.Held && now - armSeen.At < ArmLookWait ? float.PositiveInfinity : ArmLookStays) ? armSeen : null;
        var here = shown != null && shown.For(look, side, rest, PreviewSameSpot);
        var found = shown?.Answer;
        if(armAsked is { Found.IsCompleted: false } going && !going.For(look, side, rest, ArmLookGone)) going.Stop.Cancel();
        if(armAsked is not { Found.IsCompleted: false, Stop.IsCancellationRequested: false } && !(here && (found!.Held ? now - shown!.At < ArmLookAgain : now - found.At < ArmRefusedFor))) {
            var me = new PoseInput(0, (Matrix4x4[])made.Model.Clone(), rootScale, Matrix4x4.Identity);
            var search = new ArmSearch(look, side, rest, hold.Ghost.PreviewFrom, mineToo ? [me] : [me, look.Them with { Model = (Matrix4x4[])look.Them.Model.Clone() }], ask,
                other != null && side == 1 == leftLast ? [new(0, 0, side + 1), new(0, 0, 2 - side)] : [new(0, 0, side + 1)],
                leans ? ArmNear : ArmFar, here && found!.Held ? found : null);
            armSearching = search.Found = Background.Run("arm preview", stopping => {
                using var on = stopping.Register(search.Stop.Cancel);
                try { return look.Find(search); } catch(Exception ex) {
                    look.Broken = true;
                    Log.Warning(ex, "[arm] couldn't look for the preview's arm");
                    return null;
                }
            }, armSearching);
            armAsked = search;
        }
        armWantedAt = now;

        if(found == null) {
            if(armLookingSince == 0) armLookingSince = now;
            GhostNow = GhostNow with { Waits = now - armLookingSince < ArmLookWait };
            return GhostNow.Waits;
        }
        armLookingSince = 0;
        if(!found.Held) { GhostNow = GhostNow with { Far = !leans }; return false; }
        // (made again on the body as it is now, along with the skin it's on)
        var arm = rig.Build(frame, here ? found.Arm with { Wrist = found.Arm.Wrist + ask.Spot - shown!.Ask.Spot } : found.Arm, out _);
        if(!arm.Reaches) return false;
        arm.Write(rig, frame, made.Model, metres);
        // (as drawn, Customize+'s changes in it: the preview's pose is only looked at)
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var (at, turn, size) = (made.Model[index].Translation, RigidTurn(made.Model[index]), SizeOf(made.Model[index]));
            bone->Translation.X = at.X; bone->Translation.Y = at.Y; bone->Translation.Z = at.Z;
            bone->Rotation.X = turn.X; bone->Rotation.Y = turn.Y; bone->Rotation.Z = turn.Z; bone->Rotation.W = turn.W;
            bone->Scale.X = size.X; bone->Scale.Y = size.Y; bone->Scale.Z = size.Z;
        }
        if(PalmOf(body, pose, side, out _, out _, out var palm)) hold.Arm.IntendedPalm = rootAt + Vector3.Transform(palm * rootScale, rootTurn);
        if(!here) GhostNow = GhostNow with { At = hold.Ghost.PreviewFrom + Vector3.Transform(shown!.Ask.Spot - ask.Spot, rootTurn) };   // (on from where the mouse is: the spot itself may be on your other arm, come forward)
        return posed = true;

        // (then the right one's posed first: ApplyHandSet)
        bool OnRightArm(HandHold left) => left is { Releasing: false } && left.Actor == actor && left.Spot.ClickedCloud is { } cloud &&
            (uint)left.Spot.ClickedVertex < (uint)cloud.Vertices.Count && ArmOrHandSide(cloud.Vertices[left.Spot.ClickedVertex].PartBone) == 1;
    }
}
