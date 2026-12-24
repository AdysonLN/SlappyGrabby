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
using SolvedArm = Ape.ArmPose;   // (Slappy's own ArmPose, ArmWay and ArmAsk are other things)
using ArmPath = Ape.ArmWay;

namespace GrabbySlappy;

// The rebuilt arm (APE's docs/arm.md): a hand of yours resting on skin, your own or someone else's, held by an arm a
// person could make and that stays out of both bodies - or none, and the arm is left as animated. Behind
// Settings.ArmRebuild, for a plain hold only; everything else goes the old way (Hands.cs).
//  - only your own hands are worked out, a pair's arms are told by them (ArmTold.cs): what it costs doesn't grow with a crowd;
//  - a body as APE wants it is made in the background, once per surface and skeleton: yours, and those you hold or
//    rest the mouse on (UpdateArmBody). A hand on your own skin minds you alone, one on somebody else the two of you;
//  - it gets there, and back, round your body (APE's ArmWay), not blended joint by joint through it, and is drawn without a jerk (ArmFlow);
//  - dragged, it stays on you: along the edge of where an arm can go, or stopped there (APE's ArmSlide). To a place
//    it can't slide to, and to a new click while it's on its way back, it goes over straight from where it is;
//  - no arm for a spot on someone as you stand: your upper body turns and leans to where there's one, as little as it
//    takes (APE's ArmLean, looked for in the background; "Turn toward target" off: it doesn't), and back on letting go;
//  - no arm for the spot itself: the nearest one there's an arm for. On your own skin 60 cm round it, on someone else 5, and 60
//    once leaning didn't help either (ArmHand.Wide). The hover preview shows that same arm (ArmPreview.cs);
//  - it's worked out on the body as drawn: Customize+'s changes put on first, and taken off again for what's written.
public sealed partial class Plugin {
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
        public required nint Skeleton;
        public required int Main;                          // (the main skeleton's bones come first...)
        public required (int Part, int Index)[] Others;    // (...then the ones of the face, hair and tail the skin follows)
        public required BodyData Data;
        public required ArmRig[] Rigs;                     // left, right
        public required Matrix4x4[] Rest, Model;           // (Model: as drawn, its own model space)
        public required Placed[] Own;                      // the arms' bones against their parents, as we have them
        public required Quaternion[] Change;               // ...and Customize+'s turn on each
        public required int[] Hung;                        // which of the main ones the others go with (the head, the hips) - -1: a main one
        public int ReadFrame = -1;                         // (someone else's: the frame Model is of)
        public long UsedAt;
        /// <summary>The same body, for poses of its own.</summary>
        public ArmBody Apart() => new() {
            Mesh = Mesh, Skeleton = Skeleton, Main = Main, Others = Others, Data = Data, Rigs = Rigs, Rest = Rest, Hung = Hung,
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
        /// <summary>How your upper body has to go for a hand to reach them (null: not made, or it's your own skin). Has poses of its own, for the background.</summary>
        public ArmLean? Lean;
        public void MakeLean() => Lean = Theirs == null ? null : new(new BodySnapshot(Resting(0, Mine), Resting(1, Theirs)), Mine.Rigs);

        private static BodyPose Resting(int actor, ArmBody body) => new(actor, body.Data, body.Rest, Vector3.One, Matrix4x4.Identity);
    }

    /// <summary>One hand of yours on this path.</summary>
    private sealed class ArmHand(ArmScene scene, int side) {
        public ArmScene Scene = scene;   // (another with the same body of yours: taken to someone else's skin, or back to yours)
        public ArmSlide Slide = new(scene.Mine.Rigs[side]);
        public readonly ArmPath Way = new(scene.Mine.Rigs[side]);
        public HandHold? Hold;      // whose arm it is
        public readonly ArmPath Over = new(scene.Mine.Rigs[side]);   // from one arm to another, not by the animation
        public readonly ArmFlow Flow = new(scene.Mine.Rigs[side]);   // what's drawn: no jerk where the arm worked out jumps, or stops dead
        public SolvedArm? From;     // the arm it goes over from, while it does
        public float Share;         // how far over it is
        public SolvedArm Shown;     // the arm as last drawn
        public int Looked;          // frames the way there or back has been looked for
        public float Weight;        // how far along it the arm was last shown
        public float Hung = 1;      // how far the fingers have gone over to it from the animation
        public ArmState State;
        public SolvedArm? Pose;       // the arm to show: the held one, or the last one on its way back
        public bool Gone;           // no arm holds it any more: on its way back, while another is looked for
        public float Twist;         // its elbow swung round by its owner (HoldElbow.cs): as far as that last went, degrees
        public bool Back;           // it was being let go
        public int Frame;
        public Placed Elbow, Wrist; // (as worked out, to be drawn just so: for the game checks)
        public Ape.ArmAsk Ask;   // what it was last asked for
        public bool Stuck;          // it doesn't get there as your body stands: still looking, none found, or held back at an edge
        public (HandHold Hold, int Vertex, Vector3 Spot)? Leant;   // the spot a lean was last looked for, and where it was then
        public bool Wide;           // ...and there's none, or it didn't help: any skin further round it that an arm can hold
    }

    /// <summary>Your upper body turned and leant to where an arm can hold someone: how far it is, and where it's going.</summary>
    private sealed class ArmTrunk {
        public TrunkLean From, To, Now;
        public float Share = 1;
        public bool On;      // it may: the setting, no kiss, nobody carried, a hand on someone
        public bool Look;    // once there, the arms not found before are looked for again
        public Task<TrunkLean?>? Looking;
        public CancellationTokenSource? Stop;
        public ArmHand? For; // whose hand it's looked for (for what: its Leant)
        public int Frame;
        public bool Returning => To == default && Now != default;

        public void Go(TrunkLean to, bool look) {
            if(!look && To == to) return;
            (From, To, Share, Look) = (Now, to, 0, look);
        }

        /// <summary>On toward where it's going.</summary>
        public TrunkLean Step(float dt) {
            if(Share >= 1) return Now;
            Share = MathF.Min(1, Share + Math.Clamp(dt, 0f, 0.1f) * ArmTrunkSpeed / MathF.Max((To - From).Size, 10));
            return Now = Share >= 1 ? To : From + (To - From) * SmoothStep(Share);
        }

        public void GiveUp() {
            Stop?.Cancel();
            (Looking, Stop, For) = (null, null, null);
        }
    }

    private readonly ConcurrentDictionary<nint, ArmBody> armBodies = new();
    private readonly ConcurrentDictionary<nint, ArmScene> armScenes = new();   // (by whose skin the hand's on)
    private readonly Dictionary<nint, (SurfaceMesh? Mesh, nint Skeleton, int Bones)> armBodiesAsked = new();
    private readonly Dictionary<nint, (ArmBody Mine, ArmBody Theirs)> armScenesAsked = new();
    private Task? armMaking;   // (one thing at a time)
    // A body is about 12 MB, and a second's work on half the cores to make.
    private const long ArmBodyIdle = 60_000, ArmPointIdle = 1000, ArmPointFor = 250;   // ms: dropped when not asked for so long; the mouse was on them so lately, and for so long
    private const int ArmBodiesKept = 3;   // others' at once: those your hands are on, and the one the mouse is on
    private (nint Who, long Since) armPointed;
    private int armHandsFrame;             // the last frame an arm was worked out in
    private readonly ArmHand?[] armHands = new ArmHand?[2];
    private const float ArmReachTime = 0.4f;   // seconds to take hold this way: round the body it's further than straight over
    private const float ArmHangTime = 0.25f;   // ...and for its fingers to go over from the animation, on to another arm before it was there
    private readonly ArmTrunk armTrunk = new();
    private const float ArmTrunkSpeed = 45f, ArmTrunkEdge = 0.05f;   // degrees a second; how far (m) from where it's dragged to a hand is held back before you lean
    private const float ArmNear = 0.05f, ArmFar = 0.6f;   // m round a spot no arm holds in which another's looked for: someone else's while leaning may still get there; else
    private int handsLegsFrame = -10;          // (the last frame your legs took you to a grab: KissLegs.cs, HandsLegs)
    private const int ArmWayQueries = 120, ArmWayLeast = 40, ArmWayFrames = 30;   // the way looked for: questions a frame, those the hold asked counted in, but so many at least; and frames at most

    /// <summary>UI thread: keeps your body prepared while the switch is on, and those you hold or rest the mouse on - so
    /// they're there when you click. Not everyone the mouse passes: in a crowd that was a body after the other.</summary>
    private void UpdateArmBody() {
        if(armHandsFrame < renderFrame - 60) DropArmHands();
        if(armMaking is { IsCompleted: false }) return;
        if(!config.ArmRebuild && arm96) {   // (not before your hands have let go: WhichArm)
            if(armBodiesAsked.Count == 0) return;
            armBodies.Clear(); armScenes.Clear(); armBodiesAsked.Clear(); armScenesAsked.Clear();
            graspHands[0] = graspHands[1] = null;
            return;
        }
        if(Client.IsGPosing || Objects.LocalPlayer?.Address is not { } me) return;
        RequestSkin(me);
        RequestSurface(me);
        if(PrepareArm(me, me)) return;
        foreach(var hold in hands) if(hold is { Releasing: false } && hold.NewArm != false && hold.Actor != me && PrepareArm(me, hold.Actor)) return;
        // (a hand DPS on them that may go by its grasp - HandGrasp.cs: their skin too, it's what the arm keeps out of)
        if(config.MeasuredSpots)
            foreach(var hold in hands)
                if(hold is { Releasing: false, Grasp: not false } && (hold.Stroking || hold.Finger) && hold.Actor != me) {
                    RequestSkin(hold.Actor);
                    RequestSurface(hold.Actor);
                    if(PrepareArm(me, hold.Actor)) return;
                }
        // (who your hands rest on in a DPS - DpsRestHands.cs: ready before it starts, from the line-up on)
        if(DpsRestWanted) {
            var resting = DpsRestPartner(me);
            if(resting == 0 && lineUp?.Partner is { } lining && ObjectAlive(lining)) resting = lining;
            if(resting != 0 && resting != me) {
                RequestSkin(resting);
                RequestSurface(resting);
                if(PrepareArm(me, resting)) return;
            }
        }
        var now = Environment.TickCount64;
        var pointed = lastPick is { } pick && (DateTime.UtcNow - lastPickAt).TotalMilliseconds < ArmPointIdle ? pick.Actor : 0;
        if(pointed != armPointed.Who) armPointed = (pointed, now);
        if(pointed != 0 && pointed != me && now - armPointed.Since >= ArmPointFor && PrepareArm(me, pointed)) return;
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

    /// <summary>The hands' last arms let go: they'd keep the bodies they were on.</summary>
    private void DropArmHands() {
        armHands[0] = armHands[1] = null;
        graspHands[0] = graspHands[1] = null;
        armTrunk.For = null;
    }

    /// <summary>Starts making what's missing for a hand of yours on this character: their body, then the two of you
    /// together. False: nothing to do, or not yet.</summary>
    private unsafe bool PrepareArm(nint me, nint who) {
        if(!skins.TryGetValue(who, out var cloud) || !cloud.Done || cloud.Surface is not { } mesh || !ObjectAlive(who) || (who != me && LalaGuard(who))) return false;
        var pose = Pose(who, out var skeleton);
        if(pose == null) return false;
        var main = pose->Skeleton->Bones.Length;
        var key = (mesh, (nint)pose->Skeleton, main);
        if(armBodiesAsked.TryGetValue(who, out var asked) && key == asked) {
            if(!armBodies.TryGetValue(who, out var theirs) || !armBodies.TryGetValue(me, out var mine)) return false;
            theirs.UsedAt = Environment.TickCount64;
            if(armScenesAsked.TryGetValue(who, out var pair) && pair == (mine, theirs)) return false;
            armScenesAsked[who] = (mine, theirs);
            armMaking = Task.Run(() => {
                try {
                    var scene = new ArmScene(mine, who, who == me ? null : theirs);
                    _ = scene.Surface;   // (made here, not in the bone update)
                    scene.MakeLean();
                    armScenes[who] = scene;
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
        armMaking = Task.Run(() => {
            try {
                var clock = Stopwatch.StartNew();
                var made = MakeArmBody(mesh, key.Item2, main, others.ToArray(), names, parents, rest, slots);
                made.UsedAt = Environment.TickCount64;
                armBodies[who] = made;
                Log.Information(FormattableString.Invariant($"[arm] {(who == me ? "your" : "their")} body prepared in {clock.Elapsed.TotalSeconds:0.00} s: {mesh.TriCount} triangles, {names.Count} bones"));
            } catch(Exception ex) { Log.Warning(ex, $"[arm] couldn't prepare {(who == me ? "your" : "their")} body"); }
        });
        return true;
    }

    private static unsafe void BonesOf(hkaPose* pose, int main, out List<string> names, out List<int> parents) {
        (names, parents) = (new(main), new(main));
        for(var i = 0; i < main; i++) {
            names.Add(pose->Skeleton->Bones[i].Name.String ?? string.Empty);
            parents.Add(i < pose->Skeleton->ParentIndices.Length ? pose->Skeleton->ParentIndices[i] : -1);
        }
    }

    private static ArmBody MakeArmBody(SurfaceMesh mesh, nint skeleton, int main, (int Part, int Index)[] others, List<string> names, List<int> parents, Matrix4x4[] rest, int[] slots) {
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
            Hung = hung, Mesh = mesh, Skeleton = skeleton, Main = main, Others = others, Data = body,
            Rigs = [new(body, true), new(body, false)], Rest = rest, Model = (Matrix4x4[])rest.Clone(),
            Own = new Placed[main], Change = new Quaternion[main],
        };
    }

    /// <summary>Whether this hold goes the new way: settled on its first frame - the bodies prepared by then - and kept,
    /// so an arm never changes from one way to the other while it's held (but for a kiss or the like, which only the old
    /// way knows).</summary>
    private unsafe bool NewArmFor(HandHold hold, nint actor, hkaPose* pose, bool local, bool afterKiss) {
        if(hold.NewArm == false) return false;
        hold.NewArm = local && NewArmCould(hold, actor, pose, afterKiss);
        if(hold.NewArm != true) hold.Told = null;
        return hold.NewArm == true;
    }

    /// <summary>...what it goes by, for the hover preview's too.</summary>
    private unsafe bool NewArmCould(HandHold hold, nint actor, hkaPose* pose, bool afterKiss) {
        var plain = (config.ArmRebuild || hold.NewArm == true) && !afterKiss && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin && !Client.IsGPosing &&
            !(hold.World || hold.Slap || hold.Pat || hold.Leash || hold.Finger || hold.Stroking || hold.Loose || hold.TailDrag || hold.Titjob || hold.Fondle || hold.Partner || hold.Test) &&
            (BodyFor(actor).KissPosedFrame is var kissed && kissed < renderFrame - 2 || kissed == handsLegsFrame && !kissWeight.ContainsKey(actor));   // (your legs taken to the grab: before the arms, so it's in the pose)
        return plain && (hold.NewArm == true || SceneFor(hold, actor, pose) is { } scene && Fresh(actor, scene.Mine) && (scene.Theirs == null || Fresh(hold.Actor, scene.Theirs) && !LalaGuard(hold.Actor)));
        bool Fresh(nint who, ArmBody made) => skins.TryGetValue(who, out var cloud) && cloud.Surface == made.Mesh;
    }

    /// <summary>The bodies prepared for this hold, if they're still the ones there. (Riding: nobody else's - the old way lets go.)</summary>
    private unsafe ArmScene? SceneFor(HandHold hold, nint actor, hkaPose* pose) =>
        (hold.Actor == actor || !SelfRiding()) && armScenes.TryGetValue(hold.Actor, out var scene) && (scene.Theirs == null) == (hold.Actor == actor) && SkeletonOf(scene.Mine, pose) && (scene.Theirs is not { } theirs || PoseOfThem(hold.Actor, theirs) != null) ? scene : null;

    /// <summary>Someone else's pose - null once they're gone or drawn with another skeleton than the one prepared.</summary>
    private unsafe hkaPose* PoseOfThem(nint who, ArmBody theirs) {
        if(!ObjectAlive(who)) return null;
        var pose = Pose(who, out _);
        return pose != null && SkeletonOf(theirs, pose) ? pose : null;
    }

    private static unsafe bool SkeletonOf(ArmBody made, hkaPose* pose) => made.Skeleton == (nint)pose->Skeleton && made.Main == pose->Skeleton->Bones.Length;

    /// <summary>
    /// A hand of yours on skin: its arm worked out and written - or, with none that can hold it there, left as
    /// animated (the hold's then Away, looked for again as the spot or the body moves). The spot, the way the skin faces
    /// there and the way the fingers point: your model space, as drawn. The hand needn't be on that spot: see NewArmSpot. Without a way it faces (not known this frame) the
    /// arm stays as it is. False: your skeleton was made anew, the old way takes over.
    /// </summary>
    private unsafe bool PoseNewArm(HandHold hold, int side, bool otherToCome, nint actor, Body body, hkaPose* pose, Vector3 spot, Vector3 outward, Vector3 fingers, Vector3 rootScale,
        Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float dt) {
        var mine = armHands[side];
        var ready = SceneFor(hold, actor, pose);
        if(mine == null || mine.Frame < renderFrame - 1 || !SkeletonOf(mine.Scene.Mine, pose)) {
            if(ready == null) {
                // (they're being redrawn, and your hand's back already: it waits for them)
                if(hold.NewArm == true && hold.Actor != actor && hold.Weight <= 0 && !hold.Releasing && ObjectAlive(hold.Actor)) {
                    (hold.Away, hold.AwayWhy) = (true, "no arm for it (they're not drawn)");
                    hold.Told = ToldArm.None;
                    return true;
                }
                (hold.NewArm, hold.Told) = (false, null);
                return false;
            }
            armHands[side] = mine = new(ready, side);
        } else if(ready != null && mine.Scene.On != ready.On && mine.Scene.Mine == ready.Mine) {
            // (from one body to another: looked for there, and gone over to from where it is)
            mine.Slide.Release();
            (mine.Scene, mine.Gone) = (ready, mine.Pose != null);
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

        scene.Input[0] = new(0, made.Model, rootScale, Matrix4x4.Identity);
        // (redrawn, say: their body stays where it was last, for the way back)
        var stale = scene != ready;
        if(scene.Theirs is { } theirs && !ReadThem(scene, theirs, actor)) {
            if(scene.Input[1].Model == null) { armHands[side] = null; (hold.NewArm, hold.Told) = (false, null); return false; }
            stale = true;
        }
        if(stale) mine.Gone = true;   // (dressed anew: let go, and taken again on the body as it is now)
        ArmStart? shownThere = null;
        if(mine.Hold != hold) {
            mine.Wide = false;
            mine.Twist = 0;
            if(!hold.Releasing && !stale) shownThere = ArmShownFor(hold, side, scene);
        }
        // (another click while it's on its way, there or back: looked for from here. Held: it slides or goes over by itself)
        if(mine.Hold != hold && (mine.Pose == null || mine.Back || mine.Gone || hold.Weight < 1)) {
            mine.Slide.Release();
            mine.Gone = mine.Pose != null;
        }
        mine.Hold = hold;
        mine.Back = hold.Releasing;
        if(mine.Gone && hold.Weight <= 0 && mine.From == null) {
            mine.Way.Release();
            (mine.Pose, mine.Gone, mine.Looked) = (null, stale, 0);
            if(stale) armHands[side] = null;
        }
        // (the other hand's arm: in the way as posed - but not one that's still to be posed this frame)
        ReadOnlySpan<Part> own = [new(0, 0, side + 1), new(0, 0, 2 - side)];
        if(!otherToCome) own = own[..1];
        var holds = !hold.Releasing && !stale;
        var bound = (holds || !mine.Way.Found || mine.From != null && !mine.Over.Found) && scene.Frame.Bind(scene.Input, renderFrame);
        if(bound) scene.Surface.Rebind(own);
        mine.Stuck = false;
        var forWay = ArmWayQueries;
        if(holds) {
            var was = mine.State;
            mine.Ask = new(spot * rootScale, outward, fingers);
            // (further round it: at once with no lean to wait for. Refused nearer by, it's looked for on from there)
            var reach = mine.Slide.Reach = mine.Wide || scene.Theirs == null || !ArmMayLean(actor) ? ArmFar : ArmNear;
            // (the arm the preview showed there, if it still passes. A hand that's held isn't let go of to try)
            var taken = false;
            if(bound && shownThere is { } start) {
                var there = mine.Slide.Solver.State == ArmState.Held ? new ArmSlide(rig) { Reach = reach } : mine.Slide;
                if(taken = there.Begin(start, frame, mine.Ask, scene.Surface, own, dt)) (mine.Slide, mine.Gone) = (there, mine.Pose != null);
            }
            mine.State = !bound ? ArmState.None : taken ? ArmState.Held : mine.Slide.Update(frame, mine.Ask, scene.Surface, own, dt);
            if(bound) forWay = Math.Max(ArmWayQueries - mine.Slide.Queries, ArmWayLeast);
            if(mine.State == ArmState.Held) {
                if(mine.Pose != null && mine.Weight > 0 && (mine.Gone || mine.Slide.Switched)) {
                    mine.Over.Release();
                    // (one near by: straight over, as Flow eases it. On its way there or back already: from where it is)
                    var straight = mine.Weight >= 1 && ArmFlow.Straight(rig, frame, mine.Shown, mine.Slide.Solver.Pose, scene.Surface, own);
                    (mine.From, mine.Share, mine.Looked) = (straight ? null : mine.Shown, 0, 0);
                }
                (mine.Pose, mine.Gone) = (mine.Slide.Solver.Pose, false);
            } else if(mine.State == ArmState.Lost) {
                mine.Gone = true;
                mine.Leant = null;
                mine.Slide.Release();
            }
            if(mine.State != was && mine.State is ArmState.Refused or ArmState.Lost)
                Log.Information($"[arm] your {SideName[side]} hand on {ZoneDef.All[hold.Zone].Name}: {(mine.State == ArmState.Lost ? "the body moved into its arm" : $"no arm holds it within {reach * 100:0} cm of there")}");
            mine.Stuck = mine.State is ArmState.Searching or ArmState.Refused ||
                mine.State == ArmState.Held && mine.Slide.AtEdge && Vector3.Distance(mine.Slide.Spot, mine.Ask.Spot) > ArmTrunkEdge;
            if(mine.Stuck) LeanFor(mine, side, hold, actor);
        }
        if(mine.From != null) hold.Weight = 1;   // (let go meanwhile: once it's over)
        // (none: the weight goes down, or stays down - Away, as for a spot out of reach)
        hold.Away = !hold.Releasing && (mine.Gone || mine.Pose == null);
        if(hold.Away) hold.AwayWhy = $"no arm for it ({mine.State})";
        // (its elbow swung round by its owner, HoldElbow.cs: on top of the arm found, the hand where it is - told to pairs so)
        var posed = mine.Pose;
        if(posed is { } found && hold.ElbowTwist != 0 && frame.IsValid) posed = ElbowSwungArm(rig, frame, found, hold, mine);
        if(!hold.Releasing && (hold.Away || frame.IsValid)) hold.Told = hold.Away ? ToldArm.None : TellArm(hold, actor, rig, posed!.Value.Tell(frame), mine.Slide.Spot, hold.Told);
        if(mine.Pose == null) hold.Weight = 0;   // (one it took over from the hold before: this arm comes in from nothing)
        if(posed is not { } arm || hold.Weight <= 0 || !frame.IsValid) {
            mine.Flow.Release();
            mine.Weight = hold.Weight;
            return true;
        }

        var shown = arm;
        if(mine.From is { } left) {
            mine.Way.Release();
            mine.Way.Keep(made.Model);
            left.Write(rig, frame, made.Model, metres);
            var start = rig.Read(made.Model, metres);
            // (it stays where it is while its way over is looked for)
            if(mine.Over.Found || mine.Looked >= ArmWayFrames) mine.Share += dt / ArmReachTime;
            else {
                mine.Looked++;
                if(bound) mine.Over.Find(start, made.Model, metres, arm, scene.Surface, own, forWay);
            }
            if(mine.Share > 0) shown = mine.Over.Write(SmoothStep(MathF.Min(mine.Share, 1)), start, arm, made.Model, metres, mine.Flow, dt);
            else (shown = mine.Flow.Next(frame, left, dt)).Write(rig, frame, made.Model, metres);
            // (it left with its fingers partly the animation's, still on its way there or back: the rest of the way from there)
            mine.Hung = MathF.Min(1, mine.Hung + dt / ArmHangTime);
            if(mine.Hung < 1) mine.Way.Hang(mine.Hung, made.Model);
            if(mine.Share >= 1) (mine.From, mine.Looked) = (null, 0);
        } else if(hold.Weight >= 1 && !hold.Releasing && !mine.Gone) {   // (there: the way back is looked for when it lets go)
            mine.Way.Release();
            mine.Looked = 0;
            mine.Hung = 1;
            (shown = mine.Flow.Next(frame, arm, dt)).Write(rig, frame, made.Model, metres);
        } else {
            // (it stays where it is while its way is looked for - a few frames)
            if(!mine.Way.Found && mine.Looked < ArmWayFrames) {
                mine.Looked++;
                if(!bound || !mine.Way.Find(frame, made.Model, metres, arm, scene.Surface, own, forWay)) hold.Weight = mine.Weight;
            }
            shown = mine.Way.Write(SmoothStep(hold.Weight), frame, arm, made.Model, metres, mine.Flow, dt, MathF.Min(1, hold.Weight * 4));
            mine.Hung = ArmPath.Hanging(SmoothStep(hold.Weight));
        }
        if(shown.Reaches) mine.Shown = shown;
        mine.Weight = hold.Weight;
        WriteArmBones(made, pose, tree, touched);
        mine.Elbow = PlacedOf(made.Model[BoneIndex(body, pose, $"j_ude_b_{SideName[side]}")]);
        mine.Wrist = PlacedOf(made.Model[BoneIndex(body, pose, $"j_te_{SideName[side]}")]);
        // (as posed: for the elbow's handle, HoldElbow.cs)
        hold.Joints = ArmJointsOf(pose, BoneIndex(body, pose, $"j_ude_a_{SideName[side]}"), BoneIndex(body, pose, $"j_ude_b_{SideName[side]}"),
            BoneIndex(body, pose, $"j_te_{SideName[side]}"), Quaternion.Identity);
        return true;
    }

    private const float ArmTwistStrain = 1.2f;   // (how far past easy a joint may go for an elbow swung by hand: what a pair's plugin still shows, ArmTold.cs)

    /// <summary>A held arm with its elbow swung round by its owner (HoldElbow.cs), the hand where it is: as far round as the
    /// joints go - past that it stays where it last could, and the handle with it.</summary>
    private static SolvedArm ElbowSwungArm(ArmRig rig, in ArmFrame frame, in SolvedArm found, HandHold hold, ArmHand mine) {
        var told = found.Tell(frame);
        var most = MathF.Max(ArmTwistStrain, ArmLimits.Keep(found.Angles).Most);
        for(var round = 0; round < 2; round++) {
            var twist = round == 0 ? hold.ElbowTwist : mine.Twist;
            if(twist == 0) break;
            // (APE's swing goes the other way round the arm's line than ElbowTwisted's)
            var swung = rig.Build(frame, told with { Swing = told.Swing - twist }, out var shortBy);
            if(!swung.Reaches || shortBy > 0.005f || ArmLimits.Keep(swung.Angles).Most > most) continue;
            mine.Twist = twist;
            if(round == 1 && float.IsNaN(hold.ElbowGoal)) hold.ElbowTwist = twist;
            return swung;
        }
        if(float.IsNaN(hold.ElbowGoal)) hold.ElbowTwist = 0;
        return found;
    }

    private static unsafe int ArmRoot(Body body, hkaPose* pose, int side) => BoneIndex(body, pose, side == 0 ? "j_sako_l" : "j_sako_r");

    /// <summary>An arm worked out on a body, as drawn, onto the bones.</summary>
    private static unsafe void WriteArmBones(ArmBody made, hkaPose* pose, int[] tree, HashSet<int> touched) {
        var parents = pose->Skeleton->ParentIndices;
        Read(pose, parents[tree[0]], out var topAt, out var topTurn);
        var top = new Placed(topAt, Quaternion.Normalize(topTurn));
        var put = made.Put ??= new Placed[made.Own.Length];
        var now = made.Now ??= new Placed[made.Main];
        now[parents[tree[0]]] = PlacedOf(made.Model[parents[tree[0]]]);
        foreach(var index in tree) {
            put[index] = top;
            // (so that with Customize+'s turn on it, it's drawn as worked out against its parent as drawn)
            var against = (now[index] = PlacedOf(made.Model[index])).Against(now[parents[index]]);
            var to = new Placed(made.Own[index].At, against.Turn * Quaternion.Conjugate(made.Change[index])).On(index == tree[0] ? top : put[parents[index]]);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null || !float.IsFinite(to.At.X + to.At.Y + to.At.Z + to.Turn.W)) continue;
            put[index] = to;
            touched.Add(index);
            bone->Translation.X = to.At.X; bone->Translation.Y = to.At.Y; bone->Translation.Z = to.At.Z;
            bone->Rotation.X = to.Turn.X; bone->Rotation.Y = to.Turn.Y; bone->Rotation.Z = to.Turn.Z; bone->Rotation.W = to.Turn.W;
        }
    }

    /// <summary>
    /// A hand of yours that doesn't get to its spot on someone as your body stands: looked for in the background is the
    /// smallest lean with an arm for it, and for your other hand on them (one on your own skin: as if it went with your
    /// body, which one on a leg doesn't). Once for a spot, again when it's 5 cm from where it was: you or they moved. It's
    /// taken once the arm is refused (ArmTrunkNow) - leant already and still none: back up. Nothing more to be had by leaning
    /// (once you're up again, if it's for this hand alone): the nearest skin an arm holds, further round than 5 cm (Wide) - held
    /// there, off the spot, it's still the spot a lean was looked for.
    /// </summary>
    private void LeanFor(ArmHand mine, int side, HandHold hold, nint actor) {
        var trunk = armTrunk;
        var scene = mine.Scene;
        if(!trunk.On || hold.Actor == actor || scene.Lean is not { } lean || trunk.Looking != null || trunk.Share < 1) return;
        var other = armHands[1 - side] is { State: ArmState.Held or ArmState.Searching, Hold: { Releasing: false } with } that && with.Actor != actor && that.Frame >= renderFrame - 1 ? that : null;
        if(mine.Leant is { } last && last.Hold == hold && last.Vertex == hold.ClickedVertex && Vector3.Distance(last.Spot, mine.Ask.Spot) < 0.05f) {
            if(mine.State != ArmState.Refused) return;
            if(other == null) trunk.Go(default, false);
            if(trunk.Share >= 1) mine.Wide = true;
            return;
        }
        (mine.Leant, mine.Wide) = ((hold, hold.ClickedVertex, mine.Ask.Spot), false);
        var upright = Array.ConvertAll(scene.Input, i => i with { Model = (Matrix4x4[])i.Model.Clone() });
        var hung = scene.Mine.Hung;
        var now = trunk.Now;
        lean.Undo(now, upright[0].Model, hung);
        ArmLean.Hand[] asks = other is { State: ArmState.Held } && other.Scene == scene ? [new(side, mine.Ask), new(1 - side, other.Ask with { Spot = other.Slide.Spot, Outward = other.Slide.Outward })] : [new(side, mine.Ask)];
        trunk.For = mine;
        var stop = (trunk.Stop = new()).Token;
        trunk.Looking = Task.Run(() => {
            lock(lean) return lean.Find(upright, asks, now, hung, stop);   // (one given up may still be on its way out)
        }, stop);
    }

    /// <summary>A hold whose arm is worked out this way now - or one just clicked with a hand that was, which isn't settled till it's posed.</summary>
    private bool NewArmLive(HandHold hold, int side) => hold.NewArm != false && armHands[side] is { } hand && hand.Frame >= renderFrame - 2;

    /// <summary>Whether you may lean for a hand on someone: as HandsTwist asks for it.</summary>
    private bool ArmMayLean(nint actor) => config.GrabTwist && !carryPosed.Contains(actor) && !carryCarriers.Contains(actor) && !kissWeight.ContainsKey(actor) &&
        !(hands[0] is { Stroking: true, Releasing: false } || hands[1] is { Stroking: true, Releasing: false });

    /// <summary>How your upper body is leant this frame for your hands on someone; back up once none is.</summary>
    private TrunkLean ArmTrunkNow(HandHold?[] set, nint actor, bool on, float dt) {
        var trunk = armTrunk;
        if(trunk.Frame < renderFrame - 2) {   // (a kiss, GPose: not posed here meanwhile)
            trunk.GiveUp();
            (trunk.To, trunk.Now, trunk.Share, trunk.Look) = (default, default, 1, false);
        }
        trunk.Frame = renderFrame;
        bool any = false, held = false;
        for(var side = 0; side < 2; side++) {
            if(set[side] is not { Releasing: false } hold || hold.Actor == actor || !NewArmLive(hold, side)) continue;
            any = true;
            held |= armHands[side]!.State == ArmState.Held;
        }
        trunk.On = on && any;
        if(!trunk.On) {
            trunk.GiveUp();
            foreach(var hand in armHands) if(hand != null) hand.Leant = null;
            trunk.Go(default, false);
        } else if(trunk.Looking is { } looking && trunk.For is { } asker) {
            // (dragged on, let go, another click: not for that spot any more)
            var which = Array.IndexOf(armHands, asker);
            if(which < 0 || asker.Leant is not { } spot || set[which] != spot.Hold || spot.Hold.Releasing || spot.Hold.ClickedVertex != spot.Vertex) trunk.GiveUp();
            else if(looking.IsCompleted && asker.State is ArmState.Held or ArmState.Refused) {
                trunk.GiveUp();
                if(looking.IsFaulted) Log.Warning(looking.Exception!, "[arm] couldn't work out how to lean");
                else if(!asker.Stuck || !looking.IsCompletedSuccessfully) asker.Leant = null;   // (it got there by itself)
                else if(looking.Result is { } lean) {
                    Log.Information(FormattableString.Invariant($"[arm] leaning for your {SideName[which]} hand: {lean.Pitch:0} forward, {lean.Yaw:0} to the left, {lean.Roll:0} over to it"));
                    trunk.Go(lean, true);
                } else if(!held) trunk.Go(default, false);
            }
        }
        if(trunk.Share >= 1) return trunk.Now;
        trunk.Step(dt);
        if(trunk.Share >= 1 && trunk.Look) {
            trunk.Look = false;
            foreach(var hand in armHands) if(hand is { State: ArmState.Refused }) { hand.Slide.Release(); hand.State = ArmState.None; }
        }
        return trunk.Now;
    }

    /// <summary>Where this way holds the hand (your model space), which needn't be where it was asked to: else that.</summary>
    private Vector3 NewArmSpot(int side, Vector3 asked, Vector3 rootScale) =>
        armHands[side] is { State: ArmState.Held } mine ? mine.Slide.Spot / rootScale : asked;

    /// <summary>Someone else's body as drawn, and where it is from yours. False: not there any more.</summary>
    private unsafe bool ReadThem(ArmScene scene, ArmBody theirs, nint actor) => ReadThem(scene.On, theirs, actor, ref scene.Input[1]);

    private unsafe bool ReadThem(nint who, ArmBody theirs, nint actor, ref PoseInput input) {
        var pose = PoseOfThem(who, theirs);
        if(pose == null || !Root(who, out var at, out var turn, out var scale) || !Root(actor, out var myAt, out var myTurn, out _)) return false;
        if(theirs.ReadFrame != renderFrame) {
            if(pose->ModelInSync == 0) pose->GetSyncedPoseModelSpace();
            ReadArmBody(theirs, who, HandBody(who), pose);
            theirs.ReadFrame = renderFrame;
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
    /// <paramref name="only"/>: the one arm that's posed now, as told - it and the bone it hangs from, nothing else of them is asked for.
    /// </summary>
    private unsafe void ReadArmBody(ArmBody made, nint actor, Body body, hkaPose* pose, int only = -1) {
        var model = made.Model;
        var record = BodyFor(actor);
        var same = record.PreSkeleton == made.Skeleton;
        var delta = same && record.Delta?.Length == made.Main ? record.Delta : null;
        var turns = same && record.LocalDelta?.Length == made.Main ? record.LocalDelta : null;
        var drawn = same && record.Post?.Length == made.Main ? record.Post : null;
        static Matrix4x4 Of(in hkQsTransformf t) => ToMatrix(ToVector(t.Translation), TurnOf(t), ToVector(t.Scale));
        var other = only < 0 && actor != Objects.LocalPlayer?.Address;
        var last = other && same && record.KissPosedFrame >= renderFrame - 2 && record.Drawn?.Length == made.Main &&
            !(skins.TryGetValue(actor, out var cloud) && cloud.ClimaxPosedFrame == renderFrame) ? record.Drawn : null;
        var holding = other && drawn != null && (RemoteFor(actor)?.Hands is { } theirHands && (theirHands[0] != null || theirHands[1] != null) ||
            partners.TryGetValue(actor, out var held) && (held[0] != null || held[1] != null));
        var parents = pose->Skeleton->ParentIndices;
        int first = 0, end = made.Main;
        if(only >= 0) end = (first = parents[ArmRoot(body, pose, only)]) + 1;
        for(var i = first; i < end; i++) {
            if(last != null) { model[i] = Of(last[i]); continue; }
            model[i] = Of(pose->ModelPose[i]);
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
                Matrix4x4.Invert(Rigid(Of(pose->ModelPose[by])), out var undo)) {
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
                ref readonly var bone = ref pose->ModelPose.Data[index];
                ref readonly var up = ref pose->ModelPose.Data[parent];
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
            Mend(first);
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
