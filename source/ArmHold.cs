using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Ape;
using SolvedArm = Ape.ArmPose;
using ArmPath = Ape.ArmWay;

namespace GrabbySlappy;

// The rebuilt arm (APE's docs/arm.md): a hand of yours resting on skin, your own or someone else's, held by an arm a
// person could make and that stays out of both bodies - or none, and the arm is left as animated. For a plain hold
// only; everything else goes the plain way: the hand put where it holds, the arm to it placed by APE from the skeleton
// alone (Hands.cs, PosedArm.cs).
//  - only your own hands are worked out, a pair's arms are told by them (ArmTold.cs): what it costs doesn't grow with a crowd;
//  - that's done in the background, a frame behind (ArmWork): a search is milliseconds, which your frames don't wait for;
//  - a body as APE wants it is made in the background, once per surface and skeleton: yours, and those you hold or
//    rest the mouse on (UpdateArmBody). A hand on your own skin minds you alone, one on somebody else the two of you;
//  - it gets there, and back, round your body (APE's ArmWay), not blended joint by joint through it, and is drawn without a jerk (ArmFlow);
//  - dragged, it stays on you: along the edge of where an arm can go, or stopped there (APE's ArmSlide). To a place
//    it can't slide to, and to a new click while it's on its way back, it goes over straight from where it is;
//  - no arm for a spot as you stand, on someone or on your own hips and legs: your upper body turns and leans to where there's one,
//    as little as it takes (APE's ArmLean, looked for in the background; "Turn toward target" off: it doesn't), the arm going
//    there along with it (ArmHand.Ahead), and back on letting go;
//  - nor one from any lean: the hand reaches out for it with its fingertips, and you lean so that they get there (ArmHand.Tips);
//  - else the nearest spot there's an arm for: 60 cm round it, or 5 while leaning may still help (ArmHand.Wide). The hover
//    preview shows that arm, without a lean (ArmPreview.cs);
//  - it's worked out on the body as drawn: Customize+'s changes put on first, and taken off again for what's written.
internal sealed partial class Arms(ArmNeeds needs, SkinNow skinNow) {
    /// <summary>A bone's turn and place, without its size.</summary>
    private readonly record struct Placed(Vector3 At, Quaternion Turn) {
        public Placed Against(in Placed parent) {
            var undo = Quaternion.Conjugate(parent.Turn);
            return new(Vector3.Transform(At - parent.At, undo), Quaternion.Normalize(undo * Turn));
        }

        public Placed On(in Placed parent) => new(parent.At + Vector3.Transform(At, parent.Turn), Quaternion.Normalize(parent.Turn * Turn));
    }

    /// <summary>A body for the arms: its mesh and bones, and this frame's pose of them. Its key never changes; the pose
    /// is the bone update's alone.</summary>
    private sealed class ArmBody {
        public Placed[]? Put;                              // (the arm as it's put on the bones, WriteArmBones)
        public Placed[]? Now, Drawn;                       // (...an arm's bones and the one it hangs from, as in Model and as last drawn: each is a parent of the next, so worked out once)
        public SurfaceMesh? Mesh;                          // (none: someone whose arms are told - ArmTold.cs)
        public required Rig Rig;                           // (the skeleton it was made from)
        public required int Main;                          // (the main skeleton's bones come first...)
        public required (int Part, int Index)[] Others;    // (...then the ones of the face, hair and tail the skin follows)
        public required BodyData Data;
        public required ArmRig[] Rigs;                     // left, right
        public required Matrix4x4[] Rest, Model;           // (Model: as drawn, its own model space)
        public required Placed[] Own;                      // the arms' bones against their parents, as we have them
        public required Quaternion[] Change;               // ...and Customize+'s turn on each
        public required int[] Hung;                        // which of the main ones the others go with (the head, the hips) - -1: a main one
        public required Spine Spine;                       // to put a lean on Model, and take it off again
        public int ReadFrame = int.MinValue;                         // (someone else's: the frame Model is of)
        public long UsedAt;
        private HashSet<string>? goes;
        /// <summary>Whether this bone goes along when the upper body leans.</summary>
        public bool Goes(string bone) {
            if(goes == null) {
                var all = new HashSet<string>(StringComparer.Ordinal);
                for(var b = 0; b < Hung.Length; b++) if(Spine.Carries(Hung[b] < 0 ? b : Hung[b])) all.Add(Data.Bones[b].Name);
                goes = all;
            }
            return goes.Contains(bone);
        }
        /// <summary>The same body, for poses of its own.</summary>
        public ArmBody Apart() => new() {
            Mesh = Mesh, Rig = Rig, Main = Main, Others = Others, Data = Data, Rigs = Rigs, Rest = Rest, Hung = Hung, Spine = Spine,
            Model = (Matrix4x4[])Rest.Clone(), Own = new Placed[Main], Change = new Quaternion[Main],
        };
    }

    /// <summary>What an arm of yours has to keep out of: you, and the one whose skin the hand's on, if that's not you. All in
    /// metres round your root, turned as you are.</summary>
    private sealed class ArmScene(ArmBody mine, nint on, ArmBody? theirs) {
        public readonly ArmBody Mine = mine;
        public readonly nint On = on;                      // whose skin (your own: yours)
        public readonly ArmBody? Theirs = theirs;
        public readonly PoseInput[] Input = new PoseInput[theirs == null ? 1 : 2];
        public readonly ClearanceFrame Frame = new(new BodySnapshot(theirs == null ? [Resting(0, mine)] : [Resting(0, mine), Resting(1, theirs)]));
        private PointSurface? surface;
        public PointSurface Surface => surface ??= new(Frame.Snapshot);
        /// <summary>...made now, which can be stopped: it throws then.</summary>
        public void MakeSurface(CancellationToken stop) => surface = new(Frame.Snapshot, stop: stop);
        /// <summary>How your upper body has to go for a hand to reach them, or your own legs (null: not made). Has poses of its own, for the background.</summary>
        public ArmLean? Lean;
        public void MakeLean() => Lean = new(Frame.Snapshot, Mine.Rigs);
        private readonly ArmWork?[] works = new ArmWork?[2];
        /// <summary>Where one of your hands' arms is worked out, left or right.</summary>
        public ArmWork Work(int side) => works[side] ??= new(this, side);

        private static BodyPose Resting(int actor, ArmBody body) => new(actor, body.Data, body.Rest, Vector3.One, Matrix4x4.Identity);
    }

    /// <summary>A way for a hand: from the animation to its arm, or back, or from one arm to another.</summary>
    private enum ArmWays : byte { None, There, Over }

    /// <summary>What a hand's arm is asked for.</summary>
    private struct ArmQuestion {
        public bool Holds;              // an arm's looked for, or held. (Else it's let go: only a way is wanted)
        public ArmStart? Start;         // the arm the preview showed there: this one, if it still passes
        public Ape.ArmAsk Ask;
        public float Reach, Seconds;    // (as ArmSlide has it; since the last question)
        public Part[] Own;              // of your body, not minded
        public bool Shows, Gone;        // it has an arm to show; ...that's not held any more
        public bool Stands, Out;        // it's not on the move; ...not where the animation has it
        public SolvedArm Goal, Shown;   // where it's going, and where it is
        public ArmWays Wants;           // the way it's still without...
        public SolvedArm From, To;      // ...from this arm (Over), to this one if none's held
        public ArmReach? Tips, Offer;   // it reaches out so now; ...and could with the lean that's been found
        public float Past;              // ...and that far past the arm's length at most, a share of it
        public bool Alone, Leans;       // no lean to wait for: it may reach out by itself; ...your body's still on its way there
    }

    /// <summary>What came of it.</summary>
    private struct ArmAnswer {
        public bool Holds;              // (as asked)
        public ArmState State;
        public ArmLaid Laid;            // held: the arm
        public bool AtEdge, Other;      // ...it goes no further; ...it's another than the hand was on, and too far from that to just go over
        public float Beside;            // ...metres its palm lies beside its spot. One in the hair is as deep as the skin under that
        public ArmReach? Tips;          // no palm gets there: this way its fingertips do
        public ArmWays Way;             // the way found, ArmWork.Way: to the arm that's held, or the one asked for
    }

    /// <summary>
    /// One hand's arm worked out in the background, a question at a time: a search takes milliseconds, and your frames none of them. Asked with the bodies
    /// as they are; what comes of it is there a frame later, and is put on the skin as that is by then (APE's ArmLaid). Takes it longer, the hand
    /// goes on with the last answer.
    /// While it rests all of it is the bone update's. From Ask until it rests again it's the background's, but for order and fresh.
    /// </summary>
    private sealed class ArmWork(ArmScene of, int side) : IThreadPoolWorkItem {
        private readonly ArmRig rig = of.Mine.Rigs[side];
        private readonly PoseInput[] poses = new PoseInput[of.Input.Length];   // (with models of its own)
        private int order;              // (what comes of a question from before the hand began anew isn't for it any more)
        private bool fresh, busy;
        private (ArmQuestion What, int Order, bool Fresh) asked;
        private ArmAnswer answer;
        private ArmScene? scene;        // (the same bodies, posed for it alone)
        private ArmSlide? slide;
        private Vector3 spotWas;        // the spot asked for, till it has gone on from there...
        private float still;            // ...and for how long it hasn't, seconds
        private int tried;              // questions since a hand that doesn't get there last tried to reach out
        public ArmPath Way = new(of.Mine.Rigs[side]);
        public Exception? Fault;

        public bool Rests => !Volatile.Read(ref busy);

        /// <summary>The arm it has is let go of: with the next question one's looked for anew.</summary>
        public void Anew() {
            order++;
            fresh = true;
        }

        /// <summary>The last question was of an arm that has been let go of since.</summary>
        public bool Old => asked.Order != order;

        /// <summary>What came of the last question, once.</summary>
        public ArmAnswer Take() {
            var came = answer;
            answer = default;
            return Old ? default : came;
        }

        /// <summary>The bodies as they are now, for the next question.</summary>
        /// <param name="mine">Yours, where that's to be another one.</param>
        public void Read(PoseInput[] input, Matrix4x4[]? mine) {
            for(var i = 0; i < poses.Length; i++) {
                var from = i == 0 && mine != null ? mine : input[i].Model;
                var model = poses[i].Model ?? new Matrix4x4[from.Length];
                from.CopyTo(model, 0);
                poses[i] = input[i] with { Model = model };
            }
        }

        public void Ask(in ArmQuestion what) {
            asked = (what, order, fresh);
            fresh = false;
            Volatile.Write(ref busy, true);
            if(!Background.Enter("an arm", this)) Volatile.Write(ref busy, false);   // (unloading)
        }

        void IThreadPoolWorkItem.Execute() {
            try { if(!Background.Stopping.IsCancellationRequested) Answer(); } catch(Exception ex) { (answer, Fault, slide) = (default, ex, null); }
            Volatile.Write(ref busy, false);
            Background.Leave("an arm");
        }

        private void Answer() {
            var began = Stopwatch.GetTimestamp();
            ref readonly var q = ref asked.What;
            answer = new() { Holds = q.Holds };
            scene ??= new(of.Mine, of.On, of.Theirs);
            // (a new one: what Release leaves - when the fingers next look for skin - had the same hold end otherwise after another one)
            if(slide == null || asked.Fresh) slide = new(rig);
            var (model, metres) = (poses[0].Model, Matrix4x4.CreateScale(poses[0].RootScale));
            var frame = rig.Read(model, metres);
            if(!scene.Frame.Bind(poses)) return;
            var skin = scene.Surface;
            skin.Rebind(q.Own);
            var (way, to) = (q.Wants, q.To);
            if(q.Holds) {
                // (a hand that's held isn't let go of to try)
                var there = q.Start != null && slide.Solver.State == ArmState.Held ? new(rig) : slide;
                there.Reach = slide.Reach = q.Reach;
                var taken = q.Start is { } start && there.Begin(start, frame, q.Ask, skin, q.Own, q.Seconds);
                if(taken) slide = there;
                var state = taken ? ArmState.Held : slide.Update(frame, q.Ask, skin, q.Own, q.Seconds);
                var most = q.Seconds * ArmLooksFor;
                while(state == ArmState.Searching && Stopwatch.GetElapsedTime(began).TotalSeconds < most) state = slide.Update(frame, q.Ask, skin, q.Own, ArmLooksStep);
                while(Stopwatch.GetElapsedTime(began).TotalSeconds < most && slide.Further(frame, q.Ask, skin, q.Own)) { }
                // (one that isn't shown yet: at once as it'll be when it has come to rest, not still changing while the hand's on its way there)
                var other = q.Gone || taken || slide.Switched;
                if(state == ArmState.Held && (other || !q.Shows)) state = slide.Settle(frame, q.Ask, skin, q.Own, ArmSettles, ArmSettleMost);
                answer.State = state;
                if(state == ArmState.Lost) slide = new(rig);
                if(state == ArmState.Held) answer.Beside = Vector3.Distance(slide.Spot, q.Ask.Spot) - MathF.Max(skin.Query(Sweep.Ball(q.Ask.Spot, 0.001f), q.Own).Gap, 0);
                answer.Tips = Tips(q, frame, skin, state);
                if(answer.Tips is { } how) (to, other) = (rig.Toward(frame, q.Ask, how, out _), q.Gone || q.Tips != how);
                else if(state == ArmState.Held) (answer.Laid, answer.AtEdge, to, other) = (slide.Laid(frame), slide.AtEdge, slide.Solver.Pose, other || q.Tips != null);
                if(answer.Tips != null || state == ArmState.Held) {
                    if(!q.Shows) way = ArmWays.There;
                    // (another arm close to where it's going, or is: straight over there, as Aim eases it. Else round the body, once it stands)
                    else if(other && !(q.Goal.Reaches && ArmFlow.Straight(rig, frame, q.Goal, to, skin, q.Own))) {
                        answer.Other = true;
                        way = !q.Stands ? ArmWays.None : q.Out ? ArmWays.Over : ArmWays.There;
                    }
                }
            }
            if(way == ArmWays.None || !to.Reaches || !frame.IsValid) return;
            if(way == ArmWays.Over) {
                (answer.Other ? q.Shown : q.From).Write(rig, frame, model, metres);
                frame = rig.Read(model, metres);
            }
            Way.Release();
            if(!Way.Find(frame, model, metres, to, skin, q.Own, ArmWayMost)) Way.Take(frame, model, metres, to);
            if(Way.Found) answer.Way = way;
        }

        /// <summary>How the hand reaches out for its spot with its fingertips where no arm lays its palm there: as it does already, as your lean was found
        /// for, or as well as it can. Null: it doesn't, or they're too far off.</summary>
        private ArmReach? Tips(in ArmQuestion q, in ArmFrame frame, PointSurface skin, ArmState palm) {
            if(q.Ask.Outward == default) return q.Tips;   // (the skin's facing not known this frame)
            if(asked.Fresh || Vector3.Distance(q.Ask.Spot, spotWas) > ArmTipsStill) (spotWas, still, tried) = (q.Ask.Spot, 0, 0);
            else still += q.Seconds;
            var off = palm == ArmState.Held ? answer.Beside : float.PositiveInfinity;
            if(off < (q.Tips != null ? ArmTipsBack : ArmTipsFrom)) return null;
            if(q.Tips is { } kept && Good(kept, frame, q)) return kept;
            if(q.Offer is { } offer && Good(offer, frame, q)) return offer;
            if(palm == ArmState.Searching) return null;
            // (dragged, a palm that's held is only behind. It may take a few of these: not every frame)
            if(!q.Alone || palm == ArmState.Held && q is { Shows: true, Gone: false, Tips: null } && !(slide!.AtEdge && still > ArmTipsAfter) || tried++ % ArmTipsAgain != 0) return null;
            return rig.Toward(frame, q.Ask, skin, q.Own, palm == ArmState.Held ? ArmTipsFrom : TipsMost(frame.Length, q.Past, false), out _);

            // (on your way to a lean your body may be in its way for a moment)
            bool Good(ArmReach how, in ArmFrame frame, in ArmQuestion q) =>
                rig.Toward(frame, q.Ask, how, out var by) is { Reaches: true } arm && (by < ArmTipsMost || off > by) && by < TipsMost(frame.Length, q.Past, how == q.Tips) && (q.Leans || rig.Free(frame, arm, skin, q.Own, ArmTipsGive));
        }
    }

    /// <summary>Metres the fingertips may be off their spot at most: past that the hand lets go, as any does whose hold is out of reach. To reach out
    /// for it anew it has to be well inside that: no flickering at the edge.</summary>
    /// <param name="past">A share of the arm's length (<see cref="ArmNeeds.HoldsPast"/>).</param>
    internal static float TipsMost(float arm, float past, bool reaches) => MathF.Max(arm * (reaches ? past : past - .13f), ArmTipsMost);

    /// <summary>A hand's arm as it's shown, yours or a pair's (ArmTold.cs): on its way there or back, over from another one, or where it's held.</summary>
    private abstract class ArmMoves(ArmRig rig) {
        public readonly ArmRig Rig = rig;
        public ArmPath Way = new(rig);
        public ArmPath Over = new(rig);   // from one arm to another, not by the animation
        public readonly ArmFlow Flow = new(rig);   // what's drawn: no jerk where the arm worked out jumps, or stops dead
        public readonly ArmFlow Aim = new(rig);    // ...and where it's going: another arm close to that one is gone to on the same way
        public SolvedArm Goal;
        public SolvedArm? From;     // the arm it goes over from, while it does
        public float Share;         // how far over it is
        public bool Quick;          // ...for a click, not by itself: somebody waits for it
        public SolvedArm Shown;     // the arm as last drawn
        public float Weight;        // how far along its way the arm was last shown
        public float Hung = 1;      // how far the fingers have gone over to it from the animation
        /// <summary>The way it's on: from one arm to another, or from the animation.</summary>
        public ArmPath Going => From != null ? Over : Way;

        /// <summary>Over to another arm, from the one that's shown.</summary>
        public void Leave() {
            (From, Share, Quick) = (Shown, 0, false);
            Over.Release();
            Aim.Release();
            Flow.Anew();
        }

        /// <summary>Not over to it after all: the arm that's shown, to go back from.</summary>
        public SolvedArm Stay() {
            From = null;
            Aim.Release();
            Flow.Anew();
            return Shown;
        }

        /// <summary>None is shown any more.</summary>
        public void Out() {
            Flow.Release();
            Aim.Release();
            Goal = default;
        }
    }

    /// <summary>One hand of yours on this path. All of it is the bone update's.</summary>
    private sealed class ArmHand(ArmScene scene, int side) : ArmMoves(scene.Mine.Rigs[side]) {
        public ArmScene Scene = scene;   // (another with the same body of yours: taken to someone else's skin, or back to yours)
        public HandHold? Hold;      // whose arm it is
        public ArmState State;
        public ArmLaid Laid;        // the held arm, on the skin its hand's on...
        public Vector3 Spot, Outward;   // ...which is there now, metres round your root...
        public bool AtEdge;         // ...and it goes no further toward where it's asked to...
        public float Beside;        // ...which it lies so far beside, metres (ArmAnswer)
        public SolvedArm? Pose;       // the arm to show: the held one, or the last one on its way back
        public bool Gone;           // no arm holds it any more: on its way back, while another is looked for
        public float Astray;        // ...and for how long, seconds
        public bool Halts;          // another arm has it now: it comes to a stand, and goes there from where that is
        public float Since;         // the last question, seconds
        public ArmStart? Start;     // the arm the preview showed for this click, till it's been tried
        public float Twist;         // its elbow swung round by its owner (HoldElbow.cs): as far as that last went, degrees
        public bool Back;           // it was being let go
        public int Frame;
        public Placed Elbow, Wrist; // (as worked out, to be drawn just so: for the game checks)
        public Ape.ArmAsk Ask;   // what it was last asked for
        public bool Stuck;          // it doesn't get there as your body stands: still looking, none found, or held back at an edge
        public (HandHold Hold, int Vertex, Vector3 Spot)? Leant;   // the spot a lean was last looked for, and where it was then
        public bool Wide;           // ...and there's none, or it didn't help: any skin further round it that an arm can hold
        public bool Ahead;          // it waits for your body to lean: worked out on that as it'll be then, and shown on it as it is, so it goes there along with it
        public Matrix4x4[]? Later;  // ...that body
        public ArmReach? Tips;      // no arm lays its palm there: it reaches out with its fingertips, so (APE's docs/arm.md). State is the palm's all the same
        public ArmReach? Offer;     // ...so it can from the lean that's been found
        public Vector3 For;         // the spot the last question was for
        public (int Vertex, float For) Rests;   // where it's sent, and since when, seconds
        public int Click;           // the vertex it was clicked to, till it's dragged from there: then -1

        public ArmWork Work => Scene.Work(side);
        /// <summary>It has an arm: its palm is held where one gets to, or its fingertips reach out.</summary>
        public bool Has => State == ArmState.Held || Tips != null;

        /// <summary>What it's held by is let go of, and an arm looked for anew.</summary>
        public void Anew() {
            Work.Anew();
            (State, Halts) = (ArmState.None, false);
        }
    }

    /// <summary>Your upper body turned and leant to where an arm can hold someone: how far it is, and where it's going.</summary>
    private sealed class ArmTrunk {
        public TrunkLean From, To, Now;
        public float Share = 1;
        private TrunkLean pace, began;   // degrees a second it goes at, and set out at
        public bool On;      // it may: the setting, no kiss, nobody carried, a hand on someone
        public bool Look;    // once there, the arms not found before are looked for again
        public Task<(TrunkLean Lean, ArmReach? Tips)?>? Looking;   // (none for the palm: how the fingertips get there)
        public CancellationTokenSource? Stop;
        public ArmHand? For; // whose hand it's looked for (for what: its Leant)
        public int Frame;
        public bool Returning => To == default && Now != default;

        public void Go(TrunkLean to, bool look) {
            if(!look && To == to) return;
            (began, From, To, Share, Look) = (Share < 1 ? pace : default, Now, to, 0, look);
        }

        /// <summary>On toward where it's going.</summary>
        public TrunkLean Step(float dt) {
            if(Share >= 1 || dt <= 0) return Now;
            dt = MathF.Min(dt, 0.1f);
            var takes = MathF.Max((To - From).Size, 10) / ArmTrunkSpeed;
            Share = MathF.Min(1, Share + dt / takes);
            // (sent elsewhere on its way: on from the speed it has)
            var next = Share >= 1 ? To : From + (To - From) * SmoothStep(Share) + began * (takes * Share * (1 - Share) * (1 - Share));
            pace = (next - Now) * (1 / dt);
            return Now = next;
        }

        public void GiveUp() {
            Stop?.Cancel();
            (Looking, Stop, For) = (null, null, null);
        }
    }

    private readonly ConcurrentDictionary<nint, ArmBody> armBodies = ByAddress.Shared<ArmBody>();
    private readonly ConcurrentDictionary<nint, ArmScene> armScenes = ByAddress.Shared<ArmScene>();   // (by whose skin the hand's on)
    private readonly Dictionary<nint, (SurfaceMesh? Mesh, Rig Rig)> armBodiesAsked = ByAddress.Map<(SurfaceMesh? Mesh, Rig Rig)>();
    private readonly Dictionary<nint, (ArmBody Mine, ArmBody Theirs)> armScenesAsked = ByAddress.Map<(ArmBody Mine, ArmBody Theirs)>();
    private Task? armMaking;   // (one thing at a time)
    private (nint Who, CancellationTokenSource Stop)? armAhead;   // ...it's for the mouse alone, and is stopped once that's no longer on them (null: for you, or a hand of yours)
    private static bool armWarm;
    // A body is about 13 MB and expensive to build. Keep it as long as its surface to avoid rebuilding it.
    internal const long ArmPointIdle = 1000;
    private const long ArmBodyIdle = SkinLibrary.SurfaceIdle, ArmPointFor = 250;   // ms: dropped when not asked for so long; the mouse was on them so lately (ArmPointIdle), and for so long
    private const int ArmBodiesKept = SkinLibrary.SurfacesKept;   // others' at once: about 80 MB
    private (nint Who, long Since) armPointed;
    private int armHandsFrame;             // the last frame an arm was worked out in
    private readonly ArmHand?[] armHands = new ArmHand?[2];
    internal const float ArmReachTime = 0.4f;   // seconds to take hold this way: round the body it's further than straight over
    internal const float ReleaseTime = 0.6f;     // seconds to go back to the animation
    internal static readonly string[] TwistJoints = { "j_sebo_a", "j_sebo_b", "j_sebo_c" };
    private const float ArmOverLeast = 0.15f, ArmOverMost = 1.25f;   // ...from one arm to another, at least and at most
    private const float ArmHurry = 3, ArmClickFor = 0.5f;   // how many times harder a hand is pushed there for a click than when it goes over by itself, and seconds a click counts as that
    private const float ArmAstrayFor = 0.5f;   // ...a hand whose arm was lost goes on to where that was, while another is looked for: not back at once, and there again a moment later
    private const float ArmHangTime = 0.25f;   // ...and for its fingers to go over from the animation, on to another arm before it was there
    private readonly ArmTrunk armTrunk = new();
    private const float ArmTrunkSpeed = 60f, ArmTrunkEdge = 0.025f;   // degrees a second; how far (m) from where it's dragged to a hand is held back before you lean
    private const float ArmLeantFor = 0.05f; // m a spot may be from where it was when a lean was looked for: further off it's looked for again
    private const int ArmTrunkFor = 300;     // ms a lean for the palm is looked for at most, before one for the fingertips
    private const float ArmTipsFrom = 0.05f, ArmTipsBack = 0.03f;   // m the palm's held off its spot for it to reach out instead, and to lie down again
    private const float ArmTipsMost = 0.08f, ArmTipsGive = 0.01f;   // ...the fingertips may be off it where there's anything else to do; ...and its arm deeper in a body than one that sets out
    private const float ArmTipsStill = 0.02f, ArmTipsAfter = 0.25f, ArmTipsJump = 0.06f;   // m, seconds: a palm held off a spot that hasn't gone on by so much for so long; and a spot that jumps: it doesn't go along
    private const int ArmTipsAgain = 12;     // every so many questions it's tried
    private const float ArmNear = 0.05f, ArmFar = 0.6f;   // m round a spot no arm holds in which another's looked for: someone else's while leaning may still get there; else
    private int handsLegsFrame = -10;          // (the last frame your legs took you to a grab: KissLegs.cs, HandsLegs)
    private const int ArmWayQueries = 250, ArmWayFrames = 10, ArmWayMost = ArmWayQueries * ArmWayFrames;   // the way looked for: questions a frame, and frames at most: the hand stands still for it. In the background: all in one go
    private const float ArmLooksFor = 0.6f, ArmLooksStep = 1 / 150f;   // in the background an arm's looked for in one go for so much of a frame's time, a first one in steps of so many seconds' worth
    private const float ArmWaysFor = 0.5f;  // seconds a hand that's let go waits for its way back
    private const float ArmWorkMost = 0.1f; // seconds a question is for at most: the hand may have been without one for a while
    private const float ArmSettles = 1f;
    private const int ArmSettleMost = 3000;   // ...and so many seconds ahead at most, for so many questions, is an arm that's found taken at once
    private static readonly Part[][] ArmOwn = [[new(0, 0, 1)], [new(0, 0, 2)]], ArmOwnBoth = [[new(0, 0, 1), new(0, 0, 2)], [new(0, 0, 2), new(0, 0, 1)]];   // the arm that's posed; and your other one too

    /// <summary>UI thread: prepares your body on demand, and those you hold or rest the mouse on - so
    /// they're there when you click. Not everyone the mouse passes: in a crowd that was a body after the other.</summary>
    /// <param name="me">You - 0: nobody's now.</param>
    /// <param name="wanted">Whose besides, the first of them first - and whether their skin's asked for here too.</param>
    /// <param name="pointed">Who the mouse is on, or was a moment ago.</param>
    /// <param name="grabKeys">The grab keys are held: without them the mouse asks for nobody, and what's being made for it alone is stopped.</param>
    /// <param name="hand">A hand is still in use, even on yourself where nobody else is wanted.</param>
    internal void UpdateArmBodies(nint me, List<(nint Who, bool Skin)> wanted, nint pointed, bool grabKeys, bool hand) {
        if(armHandsFrame < renderFrame - 60) DropArmHands();
        var now = Environment.TickCount64;
        if(!grabKeys) pointed = 0;
        if(pointed != armPointed.Who) armPointed = (pointed, now);
        var pointedLong = pointed != 0 && now - armPointed.Since >= ArmPointFor;
        // Feed the skin queue even while a scene is being built. WornLooks coalesces requests
        // within the frame, so the second hand can get its surface without waiting for the first.
        var demand = me != 0 && (grabKeys || hand || wanted.Count != 0);
        if(demand) {
            RequestSkin(me);
            RequestSurface(me);
            foreach(var (who, skin) in wanted) {
                if(!skin) continue;
                RequestSkin(who);
                RequestSurface(who);
            }
        }
        if(armMaking is { IsCompleted: false }) {
            if(armAhead is { } ahead && !Wanted(wanted, ahead.Who) &&
               (!grabKeys || pointedLong && pointed != ahead.Who || HandWaiting(me, wanted))) ahead.Stop.Cancel();
            return;
        }
        if(armAhead is { } made) {
            if(made.Stop.IsCancellationRequested) armScenesAsked.Remove(made.Who);   // (made the next time it's asked for)
            made.Stop.Dispose();
            armAhead = null;
        }
        if(me == 0) return;
        if(demand && PrepareArm(me, me)) return;
        foreach(var (who, _) in wanted)
            if(PrepareArm(me, who)) return;
        if(pointedLong && pointed != me && !Wanted(wanted, pointed) && !HandWaiting(me, wanted) && PrepareArm(me, pointed, true)) return;
        nint oldest = 0;
        var others = 0;
        foreach(var (who, body) in armBodies) {
            if(who == me) continue;
            others++;
            if(oldest == 0 || body.UsedAt < armBodies[oldest].UsedAt) oldest = who;
        }
        if(oldest == 0 || others <= ArmBodiesKept && now - armBodies[oldest].UsedAt < ArmBodyIdle) return;
        armBodies.TryRemove(oldest, out _); armScenes.TryRemove(oldest, out _); armBodiesAsked.Remove(oldest); armScenesAsked.Remove(oldest);
    }

    // A speculative scene yields only when a hand has a surface to work on. A missing skin can take seconds.
    private bool HandWaiting(nint me, List<(nint Who, bool Skin)> wanted) {
        foreach(var (who, _) in wanted)
            if(Skin(who)?.Surface != null && !ArmReadyFor(me, who)) return true;
        return false;
    }

    private static bool Wanted(List<(nint Who, bool Skin)> wanted, nint who) {
        foreach(var one in wanted) if(one.Who == who) return true;
        return false;
    }

    /// <summary>The hands' last arms let go: they'd keep the bodies they were on.</summary>
    private void DropArmHands() {
        armHands[0] = armHands[1] = null;
        armTrunk.For = null;
    }

    /// <summary>Starts making what's missing for a hand of yours on this character: their body, then the two of you
    /// together. False: nothing to do, or not yet.</summary>
    /// <param name="ahead">No hand's on them yet, only the mouse: it can be stopped (armAhead).</param>
    private unsafe bool PrepareArm(nint me, nint who, bool ahead = false) {
        if(Skin(who) is not { } cloud || cloud.Surface is not { } mesh || !Presence.Has(who) || (who != me && LalaOnly(who))) return false;
        var pose = Pose(who, out var skeleton);
        if(pose == null) return false;
        var main = pose->Skeleton->Bones.Length;
        var rig = Skeletons.Of(pose);
        var key = (mesh, rig);
        if(armBodiesAsked.TryGetValue(who, out var asked) && key == asked) {
            if(!armBodies.TryGetValue(who, out var theirs) || !armBodies.TryGetValue(me, out var mine)) return false;
            theirs.UsedAt = Environment.TickCount64;
            if(armScenesAsked.TryGetValue(who, out var pair) && pair == (mine, theirs)) return false;
            armScenesAsked[who] = (mine, theirs);
            var stop = ahead ? CancellationTokenSource.CreateLinkedTokenSource(Background.Stopping) : null;
            if(stop != null) armAhead = (who, stop);
            var till = stop?.Token ?? Background.Stopping;
            armMaking = Background.Run("arm bodies", stopping => {
                var started = Stopwatch.GetTimestamp();
                try {
                    var scene = new ArmScene(mine, who, who == me ? null : theirs);
                    scene.MakeSurface(till);
                    till.ThrowIfCancellationRequested();
                    var surfaceDone = Stopwatch.GetTimestamp();
                    scene.Surface.Rebind([new(0, 0, 1), new(0, 0, 2), new(0, 0, BodyData.Shaft)]);   // (room for both arms and the shaft before the bone update)
                    scene.MakeLean();
                    till.ThrowIfCancellationRequested();
                    var leanDone = Stopwatch.GetTimestamp();
                    try { if(who == me && !armWarm) WarmArm(scene, stopping); } catch(Exception ex) { Log.Warning(ex, "[arm] couldn't warm up"); }
                    armScenes[who] = scene;
                    Log.Event("arm", $"self {who == me}, ahead {ahead}, surface {Stopwatch.GetElapsedTime(started, surfaceDone).TotalMilliseconds:0} ms, bind and lean {Stopwatch.GetElapsedTime(surfaceDone, leanDone).TotalMilliseconds:0} ms, practice {Stopwatch.GetElapsedTime(leanDone).TotalMilliseconds:0} ms");
                } catch(OperationCanceledException) {   // (the mouse left them, or it's unloading)
                    Log.Event("arm", $"ahead {ahead}, cancelled after {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms");
                } catch(Exception ex) { Log.Warning(ex, "[arm] couldn't put the bodies together"); }
            });
            return true;
        }
        armBodiesAsked[who] = key;

        BonesOf(pose, main, out var names, out var parents);
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for(var i = 0; i < main; i++) index.TryAdd(names[i], i);
        var others = new List<(int Part, int Index)>();
        for(var part = 1; part < skeleton->PartialSkeletonCount; part++) {
            var other = skeleton->PartialSkeletons[part].GetHavokPose(0);
            if(other == null || other->Skeleton == null || other->Skeleton->Bones.Length > 4096) continue;
            for(var i = 0; i < other->Skeleton->Bones.Length; i++) {
                if(other->Skeleton->Bones[i].Name.String is not { Length: > 0 } name || !cloud.BoneNames.Contains(name) || !index.TryAdd(name, names.Count)) continue;
                names.Add(name);
                parents.Add(-1);
                others.Add((part, i));
            }
        }
        var rest = new Matrix4x4[names.Count];
        for(var i = 0; i < rest.Length; i++)
            rest[i] = cloud.Rest.TryGetValue(names[i], out var r) ? ToMatrix(r.At, r.Turn, r.Scale) : Matrix4x4.Identity;
        var slots = new int[cloud.BoneNames.Count];
        for(var s = 0; s < slots.Length; s++) slots[s] = index.TryGetValue(cloud.BoneNames[s], out var b) ? b : -1;
        armMaking = Background.Run("arm body", _ => {
            try {
                var clock = Stopwatch.StartNew();
                var made = MakeArmBody(mesh, rig, main, others.ToArray(), names, parents, rest, slots);
                made.UsedAt = Environment.TickCount64;
                armBodies[who] = made;
                Log.Information($"[arm] {(who == me ? "your" : "their")} body prepared in {clock.Elapsed.TotalSeconds:0.00} s: {mesh.TriCount} triangles, {names.Count} bones");
            } catch(Exception ex) { Log.Warning(ex, $"[arm] couldn't prepare {(who == me ? "your" : "their")} body"); }
        });
        return true;
    }

    /// <summary>The belly taken hold of once on the body at rest, for nobody to see: left to
    /// your first click, it would stand still for a tenth of a second.</summary>
    private static void WarmArm(ArmScene scene, CancellationToken stopping) {
        armWarm = true;
        // The first self scene exercises the solver on this worker before a hand uses it.
        if(stopping.IsCancellationRequested) return;
        var mine = scene.Mine;
        Vector3 hips = default;
        for(var b = 0; b < mine.Main; b++) if(mine.Data.Bones[b].Name == "j_kosi") hips = mine.Rest[b].Translation;
        var belly = hips;
        foreach(var v in mine.Mesh!.Rest) if(v.Z > belly.Z && MathF.Abs(v.X) < 0.05f && MathF.Abs(v.Y - hips.Y) < 0.1f) belly = v;
        var (rig, model, metres) = (mine.Rigs[0], (Matrix4x4[])mine.Rest.Clone(), Matrix4x4.Identity);
        var frame = rig.Read(model, metres);
        if(!frame.IsValid || !scene.Frame.Bind([new(0, model, Vector3.One, metres)], -1)) return;
        Part[] own = [new(0, 0, 1)];
        scene.Surface.Rebind(own);
        var slide = new ArmSlide(rig) { Reach = ArmFar };
        for(var n = 0; n < 60; n++) {
            if(stopping.IsCancellationRequested) return;
            slide.Update(frame, new(belly + new Vector3(0, n * 0.001f, 0), Vector3.UnitZ, Vector3.UnitX), scene.Surface, own, 1 / 60f);
        }
        if(slide.Solver.State != ArmState.Held) return;
        var (way, flow, arm) = (new ArmPath(rig), new ArmFlow(rig), slide.Laid(frame).On(rig, frame, scene.Surface, out _, out _));
        ArmFlow.Straight(rig, frame, arm, arm, scene.Surface, own);
        for(var n = 0; n < ArmWayFrames; n++) {
            if(stopping.IsCancellationRequested) return;
            way.Find(frame, model, metres, arm, scene.Surface, own, ArmWayQueries);
        }
        way.Take(frame, model, metres, arm);
        var share = 0f;
        for(var n = 0; n < 10; n++) way.Write(share = way.Go(share, 1, 1 / 60f, frame, model, metres, arm), frame, arm, (Matrix4x4[])mine.Rest.Clone(), metres, flow, 1 / 60f);
        Log.Debug("[arm] warmed up");
    }

    internal static unsafe void BonesOf(hkaPose* pose, int main, out List<string> names, out List<int> parents) {
        (names, parents) = (new(main), new(main));
        for(var i = 0; i < main; i++) {
            names.Add(pose->Skeleton->Bones[i].Name.String ?? string.Empty);
            parents.Add(i < pose->Skeleton->ParentIndices.Length ? pose->Skeleton->ParentIndices[i] : -1);
        }
    }

    private static ArmBody MakeArmBody(SurfaceMesh mesh, Rig rig, int main, (int Part, int Index)[] others, List<string> names, List<int> parents, Matrix4x4[] rest, int[] slots) {
        var bones = new Bone[names.Count];
        for(var b = 0; b < bones.Length; b++) bones[b] = new(names[b], parents[b], rest[b]);
        var weights = new Influence[mesh.Rest.Length][];
        var known = new bool[weights.Length];
        var tail = names.ConvertAll(n => n.Contains("sippo", StringComparison.Ordinal));
        var onTail = new bool[weights.Length];
        var some = new List<Influence>();
        for(var v = 0; v < weights.Length; v++) {
            some.Clear();
            int total = 0, tails = 0;
            for(var k = v * SurfaceMesh.Slots; k < (v + 1) * SurfaceMesh.Slots; k++) {
                if(mesh.Weights[k] == 0 || mesh.Bones[k] >= slots.Length || slots[mesh.Bones[k]] < 0) continue;
                some.Add(new(slots[mesh.Bones[k]], mesh.Weights[k]));
                total += mesh.Weights[k];
                if(tail[slots[mesh.Bones[k]]]) tails += mesh.Weights[k];
            }
            onTail[v] = tails * 2 > total;
            known[v] = total > 2.55f;   // (as SurfaceVertexNow has it)
            weights[v] = known[v] ? some.ToArray() : [new(0, 1)];
        }
        var faces = new List<Triangle>[Math.Max(mesh.PieceCount, 1)];
        var loose = new bool[faces.Length];
        var tailFaces = new int[faces.Length];
        for(var p = 0; p < faces.Length; p++) faces[p] = new();
        for(var t = 0; t < mesh.Tri.Length; t += 3) {
            int a = mesh.Tri[t], b = mesh.Tri[t + 1], c = mesh.Tri[t + 2];
            if(!known[a] || !known[b] || !known[c]) continue;
            var piece = mesh.Piece[a];
            if(faces[piece].Count == 0) loose[piece] = mesh.Area[a] == (byte)TouchArea.Hair || names[weights[a][0].Bone].StartsWith("j_ex_earring", StringComparison.Ordinal);
            faces[piece].Add(new(a, b, c));
            if(onTail[a] && onTail[b] && onTail[c]) tailFaces[piece]++;
        }
        // (a tail's a piece of its own, held by the hips' bone too where it comes out of them: one that's mostly the tail's bones')
        for(var p = 0; p < faces.Length; p++) loose[p] |= tailFaces[p] * 2 > faces[p].Count;
        // (an arm may go through hair, what dangles from an ear and a tail, which hangs loose over the butt; the rest, skin and what's worn, is one body)
        var body = new BodyData(bones, mesh.Rest, weights, Array.ConvertAll(loose, h => new Piece("skin", h ? PieceMode.Ignore : PieceMode.Barrier)),
            Array.ConvertAll(faces, f => f.ToArray()), BodyData.ArmRegions(bones, shaft: true)).Joined();   // (the shaft its own: a hand round it leaves it out - HandGrasp.cs)
        int head = names.IndexOf("j_kao"), hips = names.IndexOf("j_kosi");
        var hung = new int[bones.Length];
        for(var b = 0; b < hung.Length; b++) hung[b] = b < main ? -1 : names[b].Contains("sippo", StringComparison.Ordinal) ? hips : head;
        return new() {
            Hung = hung, Mesh = mesh, Rig = rig, Main = main, Others = others, Data = body, Spine = new(body),
            Rigs = [new(body, true), new(body, false)], Rest = rest, Model = (Matrix4x4[])rest.Clone(),
            Own = new Placed[main], Change = new Quaternion[main], Put = new Placed[main], Now = new Placed[main], Drawn = new Placed[main],
        };
    }

    /// <summary>Whether this hold goes the new way: settled on its first frame - the bodies prepared by then - and kept,
    /// so an arm never changes from one way to the other while it's held (but for a kiss that has the body itself, or a phone, which
    /// only the plain way knows: <paramref name="plainOnly"/>). When in the frame it's posed, before a kiss or after, doesn't matter.</summary>
    internal unsafe bool NewArmFor(HandHold hold, nint actor, PoseView pose, bool local, bool plainOnly) {
        if(hold.Arm.NewArm == false) return false;
        hold.Arm.NewArm = local && NewArmCould(hold, actor, pose, plainOnly);
        if(hold.Arm.NewArm != true) hold.Arm.Told = null;
        return hold.Arm.NewArm == true;
    }

    /// <summary>...what it goes by, for the hover preview's too.</summary>
    internal unsafe bool NewArmCould(HandHold hold, nint actor, PoseView pose, bool plainOnly) {
        var plain = !plainOnly && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin && !Client.IsGPosing &&
            !(hold.Slap || hold.Pat || hold.Leash || hold.Finger || hold.Stroking || hold.Loose || hold.TailDrag || hold.Titjob || hold.Fondle || hold.Partner || hold.Test) &&
            (BodyFor(actor).KissPosedFrame is var kissed && kissed < renderFrame - 2 || kissed == handsLegsFrame && !needs.Kissing(actor));   // (your legs taken to the grab: before the arms, so it's in the pose)
        return plain && (hold.Arm.NewArm == true || SceneFor(hold, actor, pose) is { } scene && Fresh(actor, scene.Mine) && (scene.Theirs == null || Fresh(hold.Actor, scene.Theirs) && !LalaOnly(hold.Actor)));
        bool Fresh(nint who, ArmBody made) => Skin(who) is { } cloud && cloud.Surface == made.Mesh;
    }

    /// <summary>Your legs have just taken you to a grab (HandsLegs): a kiss's way of posing them, and yet none.</summary>
    internal void ArmLegsTook() => handsLegsFrame = renderFrame;

    /// <summary>They and you are prepared for a hand of yours on them, both as you're dressed now.</summary>
    internal bool ArmReadyFor(nint me, nint them) => armScenes.TryGetValue(them, out var scene) && scene.Theirs is { } theirs && ArmBodyFresh(them, theirs) && ArmBodyFresh(me, scene.Mine);

    /// <summary>The bodies prepared for this hold, if they're still the ones there. (Riding: nobody else's - the plain way lets go.)</summary>
    private unsafe ArmScene? SceneFor(HandHold hold, nint actor, PoseView pose) =>
        (hold.Actor == actor || !needs.Riding()) && armScenes.TryGetValue(hold.Actor, out var scene) && (scene.Theirs == null) == (hold.Actor == actor) && SkeletonOf(scene.Mine, pose) && (scene.Theirs is not { } theirs || PoseOfThem(hold.Actor, theirs) != null) ? scene : null;

    /// <summary>Someone else's pose - null once they're gone or drawn with another skeleton than the one prepared.</summary>
    private unsafe hkaPose* PoseOfThem(nint who, ArmBody theirs) {
        if(!Presence.Has(who)) return null;
        var pose = Pose(who, out _);
        return pose != null && SkeletonOf(theirs, pose) ? pose : null;
    }

    private static unsafe bool SkeletonOf(ArmBody made, PoseView pose) => made.Rig == Skeletons.Of(pose);

    /// <summary>
    /// A hand of yours on skin: its arm, worked out in the background, put on your bones - or, with none that can hold it there, left as
    /// animated (the hold's then Away, looked for again as the spot or the body moves). The spot, the way the skin faces
    /// there and the way the fingers point: your model space, as drawn. The hand needn't be on that spot: see NewArmSpot. Without a way it faces (not known this frame) the
    /// arm stays as it is. False: your skeleton was made anew, the plain way takes over.
    /// </summary>
    internal unsafe bool PoseNewArm(HandHold hold, int side, bool otherToCome, nint actor, Body body, hkaPose* pose, Vector3 spot, Vector3 outward, Vector3 fingers, Vector3 rootScale,
        Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float dt) {
        var mine = armHands[side];
        var ready = SceneFor(hold, actor, pose);
        if(mine == null || mine.Frame < renderFrame - 1 || !SkeletonOf(mine.Scene.Mine, pose)) {
            if(ready == null) {
                // (they're being redrawn, and your hand's back already: it waits for them)
                if(hold.Arm.NewArm == true && hold.Actor != actor && hold.Weight <= 0 && !hold.Releasing && Presence.Has(hold.Actor)) {
                    (hold.Away, hold.Arm.AwayWhy) = (true, "no arm for it (they're not drawn)");
                    hold.Arm.Told = ToldArm.None;
                    return true;
                }
                (hold.Arm.NewArm, hold.Arm.Told) = (false, null);
                return false;
            }
            armHands[side] = mine = new(ready, side);
            mine.Anew();
        } else if(ready != null && mine.Scene.On != ready.On && mine.Scene.Mine == ready.Mine) {
            // (from one body to another: looked for there, and gone over to from where it is)
            (mine.Scene, mine.Gone, mine.Tips) = (ready, mine.Pose != null, null);
            mine.Anew();
        }
        mine.Frame = armHandsFrame = renderFrame;
        var scene = mine.Scene;
        var made = scene.Mine;
        var rig = made.Rigs[side];
        var tree = Subtree(body, pose, ArmRoot(body, pose, side));
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        ReadArmBody(made, actor, body, pose);
        var metres = Matrix4x4.CreateScale(rootScale);
        var frame = rig.Read(made.Model, metres);
        // (your body once it has leant for this hand)
        var there = frame;
        if(mine.Ahead &= armTrunk.Share < 1 && scene.Lean != null) {
            made.Model.CopyTo(mine.Later ??= new Matrix4x4[made.Model.Length], 0);
            made.Spine.Undo(armTrunk.Now, mine.Later, made.Hung);
            made.Spine.Apply(armTrunk.To, mine.Later, made.Hung);
            there = rig.Read(mine.Later, metres);
        }

        scene.Input[0] = new(0, made.Model, rootScale, Matrix4x4.Identity);
        // (redrawn, say: their body stays where it was last, for the way back)
        var stale = scene != ready;
        if(scene.Theirs is { } theirs && !ReadThem(scene, theirs, actor)) {
            if(scene.Input[1].Model == null) { armHands[side] = null; (hold.Arm.NewArm, hold.Arm.Told) = (false, null); return false; }
            stale = true;
        }
        if(stale) mine.Gone = true;   // (dressed anew: let go, and taken again on the body as it is now)
        if(mine.Hold != hold) (mine.Wide, mine.Ahead, mine.Twist, mine.Offer, mine.Start) = (false, false, 0, null, hold.Releasing || stale ? null : ArmShownFor(hold, side, scene));
        // (on its way: as far as that one's own pace has taken it - WayGoes)
        if(mine.From == null && mine.Way.Found && mine.Weight > 0) hold.Weight = mine.Weight;
        // (another click while it's on its way, there or back, or reaches out: looked for from here. Held: it slides or goes over by itself)
        if(mine.Hold != hold && (mine.Pose == null || mine.Back || mine.Gone || mine.Tips != null || hold.Weight < 1)) {
            mine.Anew();
            (mine.Gone, mine.Tips) = (mine.Pose != null, null);
        }
        if(mine.Hold != hold) mine.Click = hold.Spot.ClickedVertex;
        mine.Hold = hold;
        mine.Back = hold.Releasing;
        if(mine.Gone && hold.Weight <= 0 && mine.From == null) {
            mine.Way.Release();
            (mine.Pose, mine.Gone, mine.Halts, mine.Tips) = (null, stale, false, null);
            if(stale) armHands[side] = null;
        }

        // (what the background has made of the last question. The next one's of the bodies as they are now, before this arm's put on yours)
        var holds = !hold.Releasing && !stale;
        var bound = scene.Frame.Bind(scene.Input, renderFrame);
        var work = mine.Work;
        var rests = work.Rests;
        var news = rests ? work.Take() : default;
        if(rests && work.Fault is { } fault) {
            Log.Warning(fault, "[arm] couldn't work your arm out");
            work.Fault = null;
            if(!work.Old) {
                (armHands[side], hold.Arm.NewArm, hold.Arm.Told) = (null, false, null);
                return false;
            }
        }
        if(rests && bound) work.Read(scene.Input, mine.Ahead ? mine.Later : null);
        mine.Since += dt;
        // (further round it: at once with no lean to wait for, or held already: left behind, it goes on meanwhile. Refused nearer by, it's looked for on from there)
        var alone = mine.Wide || scene.Lean == null || !ArmStays(hold, actor, made) || !needs.MayLean(actor);
        var reach = alone || mine.State == ArmState.Held ? ArmFar : ArmNear;
        mine.Stuck = false;
        if(holds) {
            var (was, tips) = (mine.State, mine.Tips);
            mine.Ask = new(spot * rootScale, outward, fingers);
            if(mine.Click != hold.Spot.ClickedVertex) mine.Click = -1;
            mine.Rests = (hold.Spot.ClickedVertex, mine.Rests.Vertex == hold.Spot.ClickedVertex ? mine.Rests.For + dt : 0);
            if(news.Holds) {
                (mine.State, mine.Tips) = (news.State, news.Tips);
                // (over to another arm, round the body: from where it is - or, on its way still, from where it comes to a stand on that one)
                var over = news.Other && mine.Pose != null;
                mine.Halts = over && mine.Going.Moves;
                if(mine.Halts) mine.Gone = true;
                else if(mine.Has) {
                    if(over && mine.Weight > 0) {
                        mine.Leave();
                        mine.Quick = mine.Click >= 0 && mine.Rests.For < ArmClickFor;
                    }
                    else if(over) {
                        mine.Aim.Release();
                        mine.Way.Release();
                    }
                    (mine.Laid, mine.AtEdge, mine.Beside, mine.Gone) = (news.Laid, news.AtEdge, news.Beside, false);
                } else if(news.State == ArmState.Lost || tips != null) (mine.Gone, mine.Leant) = (true, null);
                if(mine.State != was && mine.State is ArmState.Refused or ArmState.Lost)
                    Log.Information($"[arm] your {new OurText(SideName[side])} hand on {new OurText(ZoneDef.All[hold.Zone].Name)}: {(mine.State == ArmState.Lost ? "the body moved into its arm" : $"no arm holds it within {reach * 100:0} cm of there")}");
                if(tips == null && mine.Tips != null) Log.Information($"[arm] your {new OurText(SideName[side])} hand reaches out for {new OurText(ZoneDef.All[hold.Zone].Name)} with its fingertips");
            } else if(was == ArmState.None) mine.State = ArmState.Searching;
            if(mine.Tips != null && Vector3.Distance(mine.Ask.Spot, mine.For) > ArmTipsJump) mine.Gone = true;
            if(!mine.Gone && bound) {
                if(mine.Tips is { } how) {
                    if(rig.Toward(there, mine.Ask, how, out _) is { Reaches: true } far) mine.Pose = far;
                    (mine.Spot, mine.Outward) = (mine.Ask.Spot, mine.Ask.Outward);
                } else if(mine.State == ArmState.Held && mine.Laid.On(rig, there, scene.Surface, out mine.Spot, out mine.Outward) is { Reaches: true } laid) mine.Pose = laid;
            }
            mine.Stuck = mine.Tips != null || mine.State is ArmState.Searching or ArmState.Refused ||
                mine.State == ArmState.Held && !mine.Halts && mine.AtEdge && mine.Beside > ArmTrunkEdge;
            if(mine.Stuck) LeanFor(mine, side, hold, actor);
        } else mine.Halts = false;
        var halts = mine.Halts;
        // (let go on its way over to another arm: back from where it comes to a stand, not there first)
        if(hold.Releasing && mine is { From: not null, Shown.Reaches: true, Hung: >= 1 } && hold.Arm.ElbowTwist == 0 && !(halts = mine.Over.Moves)) mine.Pose = mine.Stay();
        if(news.Way != ArmWays.None && news.Way == (mine.From != null ? ArmWays.Over : ArmWays.There) && !mine.Going.Found) {
            if(mine.From != null) (mine.Over, work.Way) = (work.Way, mine.Over);
            else (mine.Way, work.Way) = (work.Way, mine.Way);
        }
        if(mine.From != null) hold.Weight = 1;   // (let go meanwhile: once it's over)
        // (none: the weight goes down, or stays down - Away, as for a spot out of reach)
        mine.Astray = mine.Gone ? mine.Astray + dt : 0;
        var astray = mine.Gone && !stale && mine.Pose != null && mine.Astray < ArmAstrayFor;
        hold.Away = !hold.Releasing && !astray && !halts && (mine.Gone || mine.Pose == null);
        if(hold.Away) hold.Arm.AwayWhy = $"no arm for it ({mine.State})";
        // (its elbow swung round by its owner, HoldElbow.cs: on top of the arm found, the hand where it is - told to pairs so)
        var posed = mine.Pose;
        if(posed is { } found && hold.Arm.ElbowTwist != 0 && frame.IsValid) posed = ElbowSwungArm(rig, frame, found, hold, mine);
        if(!hold.Releasing && (hold.Away || frame.IsValid)) hold.Arm.Told = hold.Away ? ToldArm.None : TellArm(hold, actor, rig, posed!.Value.Tell(there), mine.Spot, hold.Arm.Told);
        if(mine.Pose == null) hold.Weight = 0;   // (one it took over from the hold before: this arm comes in from nothing)
        if(hold.Releasing && mine.Since > ArmWaysFor) mine.Weight = hold.Weight;   // (nobody to ask for its way - a body that can't be read: straight back)
        if(posed is { } arm && frame.IsValid && (hold.Weight > 0 || !hold.GoesBack && mine.Way.Found)) {
            ShowNewArm(hold, mine, arm, Lies(), halts, frame, made.Model, metres, dt);
            WriteArmBones(made, pose, tree, touched);
            mine.Elbow = PlacedOf(made.Model[BoneIndex(body, pose, $"j_ude_b_{SideName[side]}")]);
            mine.Wrist = PlacedOf(made.Model[BoneIndex(body, pose, $"j_te_{SideName[side]}")]);
            // (as posed: for the elbow's handle, HoldElbow.cs)
            hold.Arm.Joints = ArmJointsOf(pose, BoneIndex(body, pose, $"j_ude_a_{SideName[side]}"), BoneIndex(body, pose, $"j_ude_b_{SideName[side]}"),
                BoneIndex(body, pose, $"j_te_{SideName[side]}"), Quaternion.Identity);
        } else mine.Out();
        mine.Weight = hold.Weight;

        var wants = mine.Pose == null || Lies() || mine.Going.Found || hold.Weight <= 0 && hold.GoesBack ? ArmWays.None : mine.From != null ? ArmWays.Over : ArmWays.There;
        if(!rests || !bound || !holds && wants == ArmWays.None) return true;
        work.Ask(new() {
            Holds = holds, Start = mine.Start, Ask = mine.Ask, Reach = reach, Seconds = MathF.Min(mine.Since, ArmWorkMost), Own = (otherToCome ? ArmOwnBoth : ArmOwn)[side],
            Shows = mine.Pose != null, Gone = mine.Gone, Stands = !mine.Going.Moves, Out = mine.Weight > 0, Goal = mine.Goal, Shown = mine.Shown,
            Wants = wants, From = mine.From ?? default, To = mine.Pose ?? default,
            Tips = mine.Tips, Offer = mine.Leant is { } leant && Vector3.Distance(leant.Spot, mine.Ask.Spot) < ArmLeantFor ? mine.Offer : null, Past = needs.HoldsPast(), Alone = alone && !hold.DpsRest, Leans = armTrunk.Share < 1,
        });
        (mine.Start, mine.Since, mine.For) = (null, 0, mine.Ask.Spot);
        return true;

        // (there: the way back is looked for when it lets go)
        bool Lies() => hold.Weight >= 1 && !hold.Releasing && !hold.OwnerOut && mine.From == null && (!mine.Gone || astray);
    }

    /// <summary>The arm as far as it's got this frame, put on the body: held, on its way there or back, or over from another one. The hand stands still
    /// while its way is looked for.</summary>
    private static void ShowNewArm(HandHold hold, ArmMoves mine, in SolvedArm posed, bool lies, bool halts, in ArmFrame frame, Matrix4x4[] model, in Matrix4x4 metres, float dt) {
        var rig = mine.Rig;
        var arm = mine.Goal = mine.Aim.Next(frame, posed, dt);
        SolvedArm shown;
        if(mine.From is { } left) {
            mine.Way.Release();
            mine.Way.Keep(model);
            left.Write(rig, frame, model, metres);
            var start = rig.Read(model, metres);
            if(mine.Over.Found) mine.Share = mine.Over.Go(mine.Share, halts ? 0 : 1, dt, start, model, metres, arm, ArmOverLeast, ArmOverMost, mine.Quick ? ArmHurry : 1);
            if(mine.Share > 0) shown = mine.Over.Write(mine.Share, start, arm, model, metres, mine.Flow, dt);
            else (shown = mine.Flow.Next(frame, left, dt)).Write(rig, frame, model, metres);
            // (it left with its fingers partly the animation's, still on its way there or back: the rest of the way from there)
            mine.Hung = MathF.Min(1, mine.Hung + dt / ArmHangTime);
            if(mine.Hung < 1) mine.Way.Hang(mine.Hung, model);
            if(mine.Share >= 1) mine.From = null;
        } else if(lies) {
            var came = mine.Way.Found ? mine.Way.Pushing : mine.Over.Found ? mine.Over.Pushing : 0;   // (only just: it comes to a stand)
            mine.Way.Release();
            mine.Over.Release();
            mine.Hung = 1;
            (shown = mine.Flow.Next(frame, arm, dt, pushed: came > 0 ? came : mine.Aim.Eases ? ArmFlow.Push : 0)).Write(rig, frame, model, metres);
        } else {
            if(!mine.Way.Found) hold.Weight = mine.Weight;
            WayGoes(hold, mine.Way, mine.Weight, halts, dt, frame, model, metres, arm);
            shown = mine.Way.Write(hold.Weight, frame, arm, model, metres, mine.Flow, dt, MathF.Min(1, hold.Weight * 4));
            mine.Hung = ArmPath.Hanging(mine.Way.At(hold.Weight));
        }
        if(shown.Reaches) mine.Shown = shown;
    }

    /// <summary>A hand on its way there or back, a frame on: as fast as that can be gone without a jerk. It slows down before it turns round, or to a stand.</summary>
    /// <param name="was">How far it was.</param>
    private static void WayGoes(HandHold hold, ArmPath way, float was, bool halts, float dt, in ArmFrame frame, Matrix4x4[] model, in Matrix4x4 metres, in SolvedArm to) {
        if(!way.Found) return;
        var back = hold.GoesBack;
        hold.Weight = way.Go(was, halts ? 0 : back ? -1 : 1, dt, frame, model, metres, to, back ? ReleaseTime : ArmOverLeast, ArmOverMost, back ? 1 : ArmHurry);
    }

    private const float ArmTwistStrain = 1.2f;   // (how far past easy a joint may go for an elbow swung by hand: what a pair's plugin still shows, ArmTold.cs)

    /// <summary>A held arm with its elbow swung round by its owner (HoldElbow.cs), the hand where it is: as far round as the
    /// joints go - past that it stays where it last could, and the handle with it.</summary>
    private static SolvedArm ElbowSwungArm(ArmRig rig, in ArmFrame frame, in SolvedArm found, HandHold hold, ArmHand mine) {
        var told = found.Tell(frame);
        var most = MathF.Max(ArmTwistStrain, ArmLimits.Keep(found.Angles).Most);
        for(var round = 0; round < 2; round++) {
            var twist = round == 0 ? hold.Arm.ElbowTwist : mine.Twist;
            if(twist == 0) break;
            // (APE's swing goes the other way round the arm's line than the hold's)
            var swung = rig.Build(frame, told with { Swing = told.Swing - twist }, out var shortBy);
            if(!swung.Reaches || shortBy > 0.005f || ArmLimits.Keep(swung.Angles).Most > most) continue;
            mine.Twist = twist;
            if(round == 1 && float.IsNaN(hold.Arm.ElbowGoal)) hold.Arm.ElbowTwist = twist;
            return swung;
        }
        if(float.IsNaN(hold.Arm.ElbowGoal)) hold.Arm.ElbowTwist = 0;
        return found;
    }

    private static unsafe int ArmRoot(Body body, PoseView pose, int side) => BoneIndex(body, pose, side == 0 ? "j_sako_l" : "j_sako_r");

    /// <summary>An arm worked out on a body, as drawn, onto the bones.</summary>
    /// <remarks>All of it worked out first: with a number gone wrong anywhere, none of it gets to the bones.</remarks>
    private static unsafe void WriteArmBones(ArmBody made, hkaPose* pose, int[] tree, HashSet<int> touched) {
        var parents = pose->Skeleton->ParentIndices;
        Read(pose, parents[tree[0]], out var topAt, out var topTurn);
        var top = new Placed(topAt, Quaternion.Normalize(topTurn));
        var put = made.Put ??= new Placed[made.Own.Length];
        var now = made.Now ??= new Placed[made.Main];
        now[parents[tree[0]]] = PlacedOf(made.Model[parents[tree[0]]]);
        foreach(var index in tree) {
            // (so that with Customize+'s turn on it, it's drawn as worked out against its parent as drawn)
            var against = (now[index] = PlacedOf(made.Model[index])).Against(now[parents[index]]);
            var to = new Placed(made.Own[index].At, against.Turn * Quaternion.Conjugate(made.Change[index])).On(index == tree[0] ? top : put[parents[index]]);
            if(!float.IsFinite(to.At.LengthSquared() + to.Turn.LengthSquared())) return;
            put[index] = to;
        }
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var to = put[index];
            touched.Add(index);
            bone->Translation.X = to.At.X; bone->Translation.Y = to.At.Y; bone->Translation.Z = to.At.Z;
            bone->Rotation.X = to.Turn.X; bone->Rotation.Y = to.Turn.Y; bone->Rotation.Z = to.Turn.Z; bone->Rotation.W = to.Turn.W;
        }
    }

    /// <summary>
    /// A hand of yours that doesn't get to its spot as your body stands - on someone, or on your own legs: looked for in the background is the
    /// smallest lean with an arm for it, and for your other hand there (one on your upper body goes with that); else one from which its
    /// fingertips get there. Once for a spot, again when it's 5 cm from where it was: you or they moved. It's
    /// taken once the arm is refused (ArmTrunkNow) - leant already and still none: back up. Nothing more to be had by leaning
    /// (once you're up again, if it's for this hand alone): the nearest skin an arm holds, further round than 5 cm (Wide) - held
    /// there, off the spot, it's still the spot a lean was looked for.
    /// Your own leg goes where the animation takes it: once it has, you don't lean for it any more, or you'd bow with every step.
    /// </summary>
    private void LeanFor(ArmHand mine, int side, HandHold hold, nint actor) {
        var trunk = armTrunk;
        var scene = mine.Scene;
        if(!trunk.On || scene.Lean is not { } lean || !ArmStays(hold, actor, scene.Mine) || trunk.Looking != null || trunk.Share < 1) return;
        var other = armHands[1 - side] is { Hold: { Releasing: false } with } that && (that.Has || that.State == ArmState.Searching) && ArmStays(with, actor, scene.Mine) && that.Frame >= renderFrame - 1 ? that : null;
        if(mine.Leant is { } last && last.Hold == hold && Vector3.Distance(last.Spot, mine.Ask.Spot) is var moved && (last.Vertex == hold.Spot.ClickedVertex ? moved < ArmLeantFor || hold.Actor == actor : moved < ArmLeantFor && mine.Rests.For < ArmTipsAfter)) {
            if((mine.State != ArmState.Refused || mine.Tips != null || last.Vertex != hold.Spot.ClickedVertex) && moved < ArmLeantFor) return;
            if(other == null) trunk.Go(default, false);
            if(trunk.Share >= 1) mine.Wide = true;
            return;
        }
        (mine.Leant, mine.Wide, mine.Offer) = ((hold, hold.Spot.ClickedVertex, mine.Ask.Spot), false, null);
        var upright = Array.ConvertAll(scene.Input, i => i with { Model = (Matrix4x4[])i.Model.Clone() });
        var hung = scene.Mine.Hung;
        var now = trunk.Now;
        scene.Mine.Spine.Undo(now, upright[0].Model, hung);
        // (one that reaches out has no arm for its palm: your body stays as it is for it)
        // (one that rests on them in a DPS lies beside its spot rather than reach out for it - and any that lies close to it)
        var (stays, reachesOut, lies) = (other != null, other?.Tips != null, hold.DpsRest || mine is { State: ArmState.Held, Tips: null, Beside: < ArmTipsFrom });
        ArmLean.Hand[] asks = other is { State: ArmState.Held } && other.Scene.Mine == scene.Mine ? [new(side, mine.Ask), new(1 - side, other.Ask with { Spot = other.Spot, Outward = other.Outward })] : [new(side, mine.Ask)];
        trunk.For = mine;
        var givenUp = (trunk.Stop = new()).Token;
        trunk.Looking = Background.Run<(TrunkLean, ArmReach?)?>("lean", stopping => {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(givenUp, stopping);
            var stop = either.Token;
            stop.ThrowIfCancellationRequested();
            lock(lean) {   // (one given up may still be on its way out)
                using var most = CancellationTokenSource.CreateLinkedTokenSource(stop);
                most.CancelAfter(ArmTrunkFor);
                try { if(!reachesOut && lean.Find(upright, asks, now, hung, most.Token) is { } palm) return (palm, null); } catch(OperationCanceledException) { stop.ThrowIfCancellationRequested(); }
                return !lies && lean.Toward(upright, asks[0], now, stays, hung, stop) is { Short: < ArmTipsMost } tips ? (tips.Lean, tips.How) : null;
            }
        });
    }

    /// <summary>Whether the skin a hand of yours is on stays where it is as your upper body leans: someone else's, or your hips' and legs'.</summary>
    private bool ArmStays(HandHold hold, nint actor, ArmBody mine) {
        if(hold.Actor != actor) return true;
        if(needs.Riding() || hold.Spot.ClickedCloud is not { } cloud || (uint)hold.Spot.ClickedVertex >= (uint)cloud.Vertices.Count) return false;
        var spot = cloud.Vertices[hold.Spot.ClickedVertex];
        var goes = 0f;
        for(var k = 0; k < spot.Bones.Length; k++) if(mine.Goes(cloud.BoneNames[spot.Bones[k]])) goes += spot.Weights[k];
        return goes < 0.1f;
    }

    /// <summary>A hold whose arm is worked out this way now - or one just clicked with a hand that was, which isn't settled till it's posed.</summary>
    internal bool NewArmLive(HandHold hold, int side) => hold.Arm.NewArm != false && armHands[side] is { } hand && hand.Frame >= renderFrame - 2;

    /// <summary>How your upper body is leant this frame for your hands on someone, or on your own legs; back up once none is.</summary>
    /// <param name="on">It may. (A hand of yours on a table, a wall: not then, your body stays as it leans on that.)</param>
    internal TrunkLean ArmTrunkNow(HandSlots set, nint actor, bool on, float dt) {
        var trunk = armTrunk;
        if(trunk.Frame < renderFrame - 2) {   // (a kiss, GPose: not posed here meanwhile)
            trunk.GiveUp();
            (trunk.To, trunk.Now, trunk.Share, trunk.Look) = (default, default, 1, false);
        }
        trunk.Frame = renderFrame;
        bool any = false, held = false;
        for(var side = 0; side < 2; side++) {
            if(set[side] is not { Releasing: false } hold || !NewArmLive(hold, side) || !ArmStays(hold, actor, armHands[side]!.Scene.Mine)) continue;
            any = true;
            held |= armHands[side]!.Has;
        }
        trunk.On = on && any;
        if(!trunk.On) {
            trunk.GiveUp();
            foreach(var hand in armHands) if(hand != null) hand.Leant = null;
            trunk.Go(default, false);
        } else if(trunk.Looking is { } looking && trunk.For is { } asker) {
            // (dragged on, let go, another click: not for that spot any more)
            var which = Array.IndexOf(armHands, asker);
            if(which < 0 || asker.Leant is not { } spot || set[which] != spot.Hold || spot.Hold.Releasing || spot.Hold.Spot.ClickedVertex != spot.Vertex) trunk.GiveUp();
            else if(looking.IsCompleted && asker.State is ArmState.Held or ArmState.Refused) {
                trunk.GiveUp();
                if(looking.IsFaulted) Log.Warning(looking.Exception!, "[arm] couldn't work out how to lean");
                else if(!asker.Stuck || !looking.IsCompletedSuccessfully) asker.Leant = null;   // (it got there by itself)
                // (your own leg has gone on meanwhile, you walk say: not for that)
                else if(looking.Result is { } found && !(spot.Hold.Actor == actor && Vector3.Distance(asker.Ask.Spot, spot.Spot) > 0.03f)) {
                    var (lean, tips) = found;
                    Log.Information($"[arm] leaning for your {new OurText(SideName[which])} hand{(tips == null ? "" : "'s fingertips")}: {lean.Pitch:0} forward, {lean.Yaw:0} to the left, {lean.Roll:0} over to it");
                    trunk.Go(lean, tips == null);
                    asker.Offer = tips;
                    // (those without an arm set off now, to where they'll be then)
                    foreach(var hand in armHands)
                        if(hand is { State: ArmState.Refused, Tips: null, Hold.Releasing: false } && hand.Frame >= renderFrame - 1 && (tips == null || hand == asker)) {
                            hand.Ahead = true;
                            hand.Anew();
                        }
                } else if(!held) trunk.Go(default, false);
            }
        }
        if(trunk.Share >= 1) return trunk.Now;
        trunk.Step(dt);
        if(trunk.Share >= 1 && trunk.Look) {
            trunk.Look = false;
            foreach(var hand in armHands) if(hand is { State: ArmState.Refused }) hand.Anew();
        }
        return trunk.Now;
    }

    /// <summary>Your upper body is leant for a hand - on the way back up from it too; ...and that it's on now.</summary>
    internal bool ArmLeant => armTrunk.Now != default;
    internal bool ArmLeansBack => armTrunk.Returning;

    /// <summary>Where this way holds the hand (your model space), which needn't be where it was asked to: else that.</summary>
    internal Vector3 NewArmSpot(int side, Vector3 asked, Vector3 rootScale) =>
        armHands[side] is { Has: true } mine ? mine.Spot / rootScale : asked;

    /// <summary>Someone else's body as drawn, and where it is from yours. False: not there any more.</summary>
    private unsafe bool ReadThem(ArmScene scene, ArmBody theirs, nint actor) => ReadThem(scene.On, theirs, actor, ref scene.Input[1]);

    private unsafe bool ReadThem(nint who, ArmBody theirs, nint actor, ref PoseInput input) {
        var pose = PoseOfThem(who, theirs);
        if(pose == null || !Root(who, out var at, out var turn, out var scale) || !Root(actor, out var myAt, out var myTurn, out _)) return false;
        var read = BodyFor(who).AsPosed ? -renderFrame : renderFrame;   // (again once a mouth's done with them)
        if(theirs.ReadFrame != read) {
            if(pose->ModelInSync == 0) pose->GetSyncedPoseModelSpace();
            ReadArmBody(theirs, who, HandBody(who), pose);
            theirs.ReadFrame = read;
        }
        var undo = Quaternion.Inverse(myTurn);
        input = new(1, theirs.Model, scale, Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(undo * turn)) * Matrix4x4.CreateTranslation(Vector3.Transform(at - myAt, undo)));
        return true;
    }

    private static Placed PlacedOf(in Matrix4x4 m) => new(m.Translation, RigidTurn(m));

    /// <summary>
    /// Someone's bones (yours, mostly) as they'll be drawn from the pose as it is now. The trunk: with last frame's change from how we left it
    /// to how it was drawn. The arms aren't where they were last frame, and that change goes by where they are - so bone by
    /// bone: Customize+'s turn on each against its parent, its place there and its size as last drawn.
    /// Someone else (not one whose arm is posed now) crouched or knelt by a kiss: that's done after the hands in the frame, so as drawn last frame - as the
    /// spot on them is (SkinBoneNow). Their arms too while they hold something: posed after yours.
    /// <paramref name="only"/>: the one arm that's posed now, as told - it and the bone it hangs from (<paramref name="spine"/>: down to where that leans from),
    /// nothing else of them is asked for.
    /// </summary>
    private unsafe void ReadArmBody(ArmBody made, nint actor, Body body, PoseView pose, int only = -1, bool spine = false) {
        var model = made.Model;
        var record = BodyFor(actor);
        var same = record.PreRig == made.Rig;
        var delta = same && record.Delta?.Length == made.Main ? record.Delta : null;
        var turns = same && record.LocalDelta?.Length == made.Main ? record.LocalDelta : null;
        var drawn = same && record.Post?.Length == made.Main ? record.Post : null;
        static Matrix4x4 Of(in hkQsTransformf t) => ToMatrix(ToVector(t.Translation), TurnOf(t), ToVector(t.Scale));
        var other = only < 0 && actor != Objects.LocalPlayer?.Address;
        var last = other && same && record.KissPosedFrame >= renderFrame - 2 && record.Drawn?.Length == made.Main &&
            !record.AsPosed ? record.Drawn : null;
        var holding = other && drawn != null && needs.Holding(actor);
        var parents = pose.Skeleton->ParentIndices;
        int first = 0, end = made.Main;
        if(only >= 0) end = (first = parents[ArmRoot(body, pose, only)]) + 1;
        for(var j = 1; j < TwistJoints.Length && only >= 0 && spine; j++) first = parents[first];
        for(var i = first; i < end; i++) {
            if(last != null) { model[i] = Of(last[i]); continue; }
            model[i] = Of(pose.ModelPose[i]);
            if(delta == null) continue;
            model[i] *= delta[i];
            // (worked out through an inverse, its last column is a rounding off: APE takes no body with that)
            (model[i].M14, model[i].M24, model[i].M34, model[i].M44) = (0, 0, 0, 1);
        }
        Pose(actor, out var skeleton);
        for(var i = 0; i < made.Others.Length; i++) {
            var (part, index) = made.Others[i];
            var hung = skeleton != null && part < skeleton->PartialSkeletonCount ? skeleton->PartialSkeletons[part].GetHavokPose(0) : null;
            // (not there just now: as last read)
            if(hung == null || index >= hung->ModelPose.Length) continue;
            model[made.Main + i] = Of(hung->ModelPose[index]);
            // (the face, the ears, the tail: still where the head and the hips are without the crouch)
            if(last != null && BoneIndex(body, pose, made.Data.Bones[made.Main + i].Name.Contains("sippo", StringComparison.Ordinal) ? "j_kosi" : "j_kao") is var by and >= 0 &&
                Matrix4x4.Invert(Rigid(Of(pose.ModelPose[by])), out var undo)) {
                model[made.Main + i] *= undo * Rigid(model[by]);
                (model[made.Main + i].M14, model[made.Main + i].M24, model[made.Main + i].M34, model[made.Main + i].M44) = (0, 0, 0, 1);
            }
        }
        var placed = made.Now ??= new Placed[made.Main];
        var wasDrawn = made.Drawn ??= new Placed[made.Main];
        for(var side = 0; side < 2 && last == null; side++) {
            if(only >= 0 && side != only) continue;
            var tree = Subtree(body, pose, ArmRoot(body, pose, side));
            int top = parents[tree[0]];
            placed[top] = PlacedOf(model[top]);
            if(drawn != null) wasDrawn[top] = PlacedOf(drawn[top]);
            foreach(var index in tree) {
                int parent = parents[index];
                ref readonly var bone = ref pose.ModelPose.Data[index];
                ref readonly var up = ref pose.ModelPose.Data[parent];
                var own = made.Own[index] = new Placed(ToVector(bone.Translation), Quaternion.Normalize(TurnOf(bone)))
                    .Against(new(ToVector(up.Translation), Quaternion.Normalize(TurnOf(up))));
                var change = made.Change[index] = turns != null ? RigidTurn(turns[index]) : Quaternion.Identity;
                var asDrawn = drawn != null ? (wasDrawn[index] = PlacedOf(drawn[index])).Against(wasDrawn[parent]) : own;
                var size = drawn != null ? SizeOf(drawn[index]) : ToVector(bone.Scale);
                var now = placed[index] = new Placed(asDrawn.At, holding ? asDrawn.Turn : own.Turn * change).On(placed[parent]);
                model[index] = ToMatrix(now.At, now.Turn, size);
            }
        }
        // (a bone of no size - hidden so, by some - or not read: the body would be of no use with it)
        if(only < 0) for(var i = 0; i < model.Length; i++) Mend(i);
        else {
            for(var i = first; i < end; i++) Mend(i);
            foreach(var index in Subtree(body, pose, ArmRoot(body, pose, only))) Mend(index);
        }
        void Mend(int i) {
            var size = SizeOf(model[i]);
            if(!float.IsFinite(size.X + size.Y + size.Z + model[i].M41 + model[i].M42 + model[i].M43)) model[i] = made.Rest[i];
            else if(MathF.Min(size.X, MathF.Min(size.Y, size.Z)) < 0.01f) model[i] = ToMatrix(model[i].Translation, RigidTurn(model[i]), Vector3.Max(size, new(0.01f)));
        }
    }

    private static Vector3 SizeOf(in Matrix4x4 m) =>
        new(new Vector3(m.M11, m.M12, m.M13).Length(), new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length());
}
