using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using LinkIk;
using SolvedArm = LinkIk.ArmPose;   // (Slappy's own ArmPose, ArmWay and ArmAsk are other things)
using ArmPath = LinkIk.ArmWay;

namespace GrabbySlappy;

// The rebuilt arm (LinkIk's docs/arm.md): a hand resting on your own skin, held by an arm a person could make and that
// stays out of your body - or none, and the arm is left as animated. Behind Settings.ArmRebuild, for a plain hold on
// yourself only; everything else goes the old way (Hands.cs).
//  - your body as LinkIk wants it is made in the background, once per surface and skeleton (UpdateArmBody);
//  - it gets there, and back, round your body (LinkIk's ArmWay), not blended joint by joint through it;
//  - dragged, it stays on you: along the edge of where an arm can go, or stopped there (LinkIk's ArmSlide). To a place
//    it can't slide to, and to a new click while it's on its way back, it goes over straight from where it is;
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

    /// <summary>Your body for the arms: its mesh and bones, and this frame's pose of them. Its key never changes; the
    /// pose is the bone update's alone.</summary>
    private sealed class ArmBody {
        public required SurfaceMesh Mesh;
        public required nint Skeleton;
        public required int Main;                          // (the main skeleton's bones come first...)
        public required (int Part, int Index)[] Others;    // (...then the ones of the face, hair and tail the skin follows)
        public required ClearanceFrame Frame;
        public required PointSurface Surface;
        public required ArmRig[] Rigs;                     // left, right
        public required Matrix4x4[] Rest, Model;           // (Model: as drawn, your model space)
        public required Placed[] Own;                      // the arms' bones against their parents, as we have them
        public required Quaternion[] Change;               // ...and Customize+'s turn on each
        public readonly PoseInput[] Input = new PoseInput[1];
        public double Took;                                // (seconds it took to make: for the game checks)
    }

    /// <summary>One hand of yours on this path.</summary>
    private sealed class ArmHand(ArmBody body, int side) {
        public readonly ArmBody Body = body;
        public readonly ArmSlide Slide = new(body.Rigs[side]);
        public readonly ArmPath Way = new(body.Rigs[side]);
        public HandHold? Hold;      // whose arm it is
        public readonly ArmPath Over = new(body.Rigs[side]);   // from one arm to another, not by the animation
        public SolvedArm? From;     // the arm it goes over from, while it does
        public float Share;         // how far over it is
        public SolvedArm Shown;     // the arm as last drawn
        public int Looked;          // frames the way there or back has been looked for
        public float Weight;        // how far along it the arm was last shown
        public ArmState State;
        public SolvedArm? Pose;       // the arm to show: the held one, or the last one on its way back
        public bool Gone;           // no arm holds it any more: on its way back, while another is looked for
        public bool Back;           // it was being let go
        public int Frame;
        public Placed Elbow, Wrist; // (as worked out, to be drawn just so: for the game checks)
    }

    private volatile ArmBody? armBody;
    private Task? armBodyMaking;
    private (SurfaceMesh? Mesh, nint Skeleton, int Bones) armBodyAsked;
    private readonly ArmHand?[] armHands = new ArmHand?[2];
    private const float ArmReachTime = 0.4f;   // seconds to take hold this way: round the body it's further than straight over
    private const int ArmWayQueries = 200, ArmWayFrames = 30;   // the way looked for: questions a frame, and frames at most

    /// <summary>UI thread: keeps your body prepared while the switch is on - so it's there when you click.</summary>
    private unsafe void UpdateArmBody() {
        if(!config.ArmRebuild) { armBody = null; armBodyAsked = default; return; }
        if(Client.IsGPosing || Objects.LocalPlayer is not { } me) return;
        RequestSkin(me.Address);
        RequestSurface(me.Address);
        if(armBodyMaking is { IsCompleted: false } || !skins.TryGetValue(me.Address, out var cloud) || !cloud.Done || cloud.Surface is not { } mesh) return;
        var pose = Pose(me.Address, out var skeleton);
        if(pose == null) return;
        var main = pose->Skeleton->Bones.Length;
        var key = (mesh, (nint)pose->Skeleton, main);
        if(key == armBodyAsked) return;
        armBodyAsked = key;

        var names = new List<string>(main);
        var parents = new List<int>(main);
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for(var i = 0; i < main; i++) {
            names.Add(pose->Skeleton->Bones[i].Name.String ?? string.Empty);
            parents.Add(i < pose->Skeleton->ParentIndices.Length ? pose->Skeleton->ParentIndices[i] : -1);
            index.TryAdd(names[i], i);
        }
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
        armBodyMaking = Task.Run(() => {
            try {
                var clock = Stopwatch.StartNew();
                var made = MakeArmBody(mesh, key.Item2, main, others.ToArray(), names, parents, rest, slots);
                made.Took = clock.Elapsed.TotalSeconds;
                armBody = made;
                Log.Information(FormattableString.Invariant($"[arm] your body prepared in {made.Took:0.00} s: {mesh.TriCount} triangles, {names.Count} bones"));
            } catch(Exception ex) { Log.Warning(ex, "[arm] couldn't prepare your body"); }
        });
    }

    private static ArmBody MakeArmBody(SurfaceMesh mesh, nint skeleton, int main, (int Part, int Index)[] others, List<string> names, List<int> parents, Matrix4x4[] rest, int[] slots) {
        var bones = new Bone[names.Count];
        for(var b = 0; b < bones.Length; b++) bones[b] = new(names[b], parents[b], rest[b]);
        var weights = new Influence[mesh.Rest.Length][];
        var known = new bool[weights.Length];
        var some = new List<Influence>();
        for(var v = 0; v < weights.Length; v++) {
            some.Clear();
            var total = 0;
            for(var k = v * SurfaceMesh.Slots; k < (v + 1) * SurfaceMesh.Slots; k++) {
                if(mesh.Weights[k] == 0 || mesh.Bones[k] >= slots.Length || slots[mesh.Bones[k]] < 0) continue;
                some.Add(new(slots[mesh.Bones[k]], mesh.Weights[k]));
                total += mesh.Weights[k];
            }
            known[v] = total > 2.55f;   // (as SurfaceVertexNow has it)
            weights[v] = known[v] ? some.ToArray() : [new(0, 1)];
        }
        var faces = new List<Triangle>[Math.Max(mesh.PieceCount, 1)];
        var loose = new bool[faces.Length];
        for(var p = 0; p < faces.Length; p++) faces[p] = new();
        for(var t = 0; t < mesh.Tri.Length; t += 3) {
            int a = mesh.Tri[t], b = mesh.Tri[t + 1], c = mesh.Tri[t + 2];
            if(!known[a] || !known[b] || !known[c]) continue;
            var piece = mesh.Piece[a];
            if(faces[piece].Count == 0) loose[piece] = mesh.Area[a] == (byte)TouchArea.Hair || names[weights[a][0].Bone].StartsWith("j_ex_earring", StringComparison.Ordinal);
            faces[piece].Add(new(a, b, c));
        }
        // (an arm may go through hair and what dangles from an ear; the rest, skin and what's worn, is one body)
        var body = new BodyData(bones, mesh.Rest, weights, Array.ConvertAll(loose, h => new Piece("skin", h ? PieceMode.Ignore : PieceMode.Barrier)),
            Array.ConvertAll(faces, f => f.ToArray()), BodyData.ArmRegions(bones)).Joined();
        var frame = new ClearanceFrame(new BodySnapshot(new BodyPose(0, body, rest, Vector3.One, Matrix4x4.Identity)));
        return new() {
            Mesh = mesh, Skeleton = skeleton, Main = main, Others = others, Frame = frame, Surface = new PointSurface(frame.Snapshot),
            Rigs = [new(body, true), new(body, false)], Rest = rest, Model = (Matrix4x4[])rest.Clone(),
            Own = new Placed[main], Change = new Quaternion[main],
        };
    }

    /// <summary>Whether this hold goes the new way: settled on its first frame - your body prepared by then - and kept,
    /// so an arm never changes from one way to the other while it's held (but for a kiss or the like, which only the old
    /// way knows).</summary>
    private unsafe bool NewArmFor(HandHold hold, nint actor, hkaPose* pose, bool local, bool afterKiss) {
        if(hold.NewArm == false) return false;
        var plain = (config.ArmRebuild || hold.NewArm == true) && local && !afterKiss && hold.Actor == actor && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin && !Client.IsGPosing &&
            !(hold.World || hold.Slap || hold.Pat || hold.Leash || hold.Finger || hold.Stroking || hold.Loose || hold.TailDrag || hold.Titjob || hold.Fondle || hold.Partner || hold.Test) &&
            BodyFor(actor).KissPosedFrame < renderFrame - 2;
        var ready = armBody is { } made && skins.TryGetValue(actor, out var cloud) && cloud.Surface == made.Mesh && SkeletonOf(made, pose);
        hold.NewArm = plain && (hold.NewArm == true || ready);
        return hold.NewArm == true;
    }

    private static unsafe bool SkeletonOf(ArmBody made, hkaPose* pose) => made.Skeleton == (nint)pose->Skeleton && made.Main == pose->Skeleton->Bones.Length;

    /// <summary>
    /// A hand of yours on your own skin: its arm worked out and written - or, with none that can hold it there, left as
    /// animated (the hold's then Away, looked for again as the spot or the body moves). The spot, the way the skin faces
    /// there and the way the fingers point: your model space, as drawn. The hand needn't be on that spot: see NewArmSpot. Without a way it faces (not known this frame) the
    /// arm stays as it is. False: your skeleton was made anew, the old way takes over.
    /// </summary>
    private unsafe bool PoseNewArm(HandHold hold, int side, bool otherToCome, nint actor, Body body, hkaPose* pose, Vector3 spot, Vector3 outward, Vector3 fingers, Vector3 rootScale,
        Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float dt) {
        var mine = armHands[side];
        if(mine == null || mine.Frame < renderFrame - 1 || !SkeletonOf(mine.Body, pose)) {
            if(armBody is not { } ready || !SkeletonOf(ready, pose)) { hold.NewArm = false; return false; }
            armHands[side] = mine = new(ready, side);
        }
        mine.Frame = renderFrame;
        var made = mine.Body;
        var rig = made.Rigs[side];
        var tree = Subtree(body, pose, BoneIndex(body, pose, $"j_sako_{SideName[side]}"));
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        ReadArmBody(made, actor, body, pose);
        var metres = Matrix4x4.CreateScale(rootScale);
        var frame = rig.Read(made.Model, metres);

        var stale = made != armBody;
        if(stale) mine.Gone = true;   // (dressed anew: let go, and taken again on the body as it is now)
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
        made.Input[0] = new(0, made.Model, rootScale, Matrix4x4.Identity);
        var bound = (holds || !mine.Way.Found || mine.From != null && !mine.Over.Found) && made.Frame.Bind(made.Input, renderFrame);
        if(bound) made.Surface.Rebind(own);
        if(holds) {
            var was = mine.State;
            mine.State = bound ? mine.Slide.Update(frame, new LinkIk.ArmAsk(spot * rootScale, outward, fingers), made.Surface, own, dt) : ArmState.None;
            if(mine.State == ArmState.Held) {
                if(mine.Pose != null && mine.Weight > 0 && (mine.Gone || mine.Slide.Switched)) {
                    mine.Over.Release();
                    (mine.From, mine.Share, mine.Looked) = (mine.Shown, 0, 0);
                }
                (mine.Pose, mine.Gone) = (mine.Slide.Solver.Pose, false);
            } else if(mine.State == ArmState.Lost) {
                mine.Gone = true;
                mine.Slide.Release();
            }
            if(mine.State != was && mine.State is ArmState.Refused or ArmState.Lost)
                Log.Information($"[arm] your {SideName[side]} hand on {ZoneDef.All[hold.Zone].Name}: {(mine.State == ArmState.Lost ? "the body moved into its arm" : "no arm holds it within 5 cm of there")}");
        }
        if(mine.From != null) hold.Weight = 1;   // (let go meanwhile: once it's over)
        // (none: the weight goes down, or stays down - Away, as for a spot out of reach)
        hold.Away = !hold.Releasing && (mine.Gone || mine.Pose == null);
        if(hold.Away) hold.AwayWhy = $"no arm for it ({mine.State})";
        if(mine.Pose == null) hold.Weight = 0;   // (one it took over from the hold before: this arm comes in from nothing)
        if(mine.Pose is not { } arm || hold.Weight <= 0 || !frame.IsValid) { mine.Weight = hold.Weight; return true; }

        var shown = arm;
        if(mine.From is { } left) {
            mine.Way.Release();
            left.Write(rig, frame, made.Model, metres);
            var start = rig.Read(made.Model, metres);
            // (it stays where it is while its way over is looked for)
            if(mine.Over.Found || mine.Looked >= ArmWayFrames) mine.Share += dt / ArmReachTime;
            else {
                mine.Looked++;
                if(bound) mine.Over.Find(start, made.Model, metres, arm, made.Surface, own, ArmWayQueries);
            }
            shown = mine.Share > 0 ? mine.Over.Write(SmoothStep(MathF.Min(mine.Share, 1)), start, arm, made.Model, metres) : left;
            if(mine.Share >= 1) (mine.From, mine.Looked) = (null, 0);
        } else if(hold.Weight >= 1 && !hold.Releasing && !mine.Gone) {   // (there: the way back is looked for when it lets go)
            mine.Way.Release();
            mine.Looked = 0;
            arm.Write(rig, frame, made.Model, metres);
        } else {
            // (it stays where it is while its way is looked for - a few frames)
            if(!mine.Way.Found && mine.Looked < ArmWayFrames) {
                mine.Looked++;
                if(!bound || !mine.Way.Find(frame, made.Model, metres, arm, made.Surface, own, ArmWayQueries)) hold.Weight = mine.Weight;
            }
            shown = mine.Way.Write(SmoothStep(hold.Weight), frame, arm, made.Model, metres);
        }
        if(shown.Reaches) mine.Shown = shown;
        mine.Weight = hold.Weight;
        var parents = pose->Skeleton->ParentIndices;
        Read(pose, parents[tree[0]], out var topAt, out var topTurn);
        var top = new Placed(topAt, Quaternion.Normalize(topTurn));
        var set = new Dictionary<int, Placed>(tree.Length);
        foreach(var index in tree) {
            // (so that with Customize+'s turn on it, it's drawn as worked out against its parent as drawn)
            var against = PlacedOf(made.Model[index]).Against(PlacedOf(made.Model[parents[index]]));
            var now = new Placed(made.Own[index].At, against.Turn * Quaternion.Conjugate(made.Change[index])).On(set.TryGetValue(parents[index], out var up) ? up : top);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null || !float.IsFinite(now.At.X + now.At.Y + now.At.Z + now.Turn.W)) continue;
            set[index] = now;
            touched.Add(index);
            bone->Translation.X = now.At.X; bone->Translation.Y = now.At.Y; bone->Translation.Z = now.At.Z;
            bone->Rotation.X = now.Turn.X; bone->Rotation.Y = now.Turn.Y; bone->Rotation.Z = now.Turn.Z; bone->Rotation.W = now.Turn.W;
        }
        mine.Elbow = PlacedOf(made.Model[BoneIndex(body, pose, $"j_ude_b_{SideName[side]}")]);
        mine.Wrist = PlacedOf(made.Model[BoneIndex(body, pose, $"j_te_{SideName[side]}")]);
        return true;
    }

    /// <summary>Where this way holds the hand (your model space), which needn't be where it was asked to: else that.</summary>
    private Vector3 NewArmSpot(int side, Vector3 asked, Vector3 rootScale) =>
        armHands[side] is { State: ArmState.Held } mine ? mine.Slide.Spot / rootScale : asked;

    private static Placed PlacedOf(in Matrix4x4 m) => new(m.Translation, RigidTurn(m));

    /// <summary>
    /// Your bones as they'll be drawn from the pose as it is now. The trunk: with last frame's change from how we left it
    /// to how it was drawn. The arms aren't where they were last frame, and that change goes by where they are - so bone by
    /// bone: Customize+'s turn on each against its parent, its place there and its size as last drawn.
    /// </summary>
    private unsafe void ReadArmBody(ArmBody made, nint actor, Body body, hkaPose* pose) {
        var model = made.Model;
        var record = BodyFor(actor);
        var same = record.PreSkeleton == made.Skeleton;
        var delta = same && record.Delta?.Length == made.Main ? record.Delta : null;
        var turns = same && record.LocalDelta?.Length == made.Main ? record.LocalDelta : null;
        var drawn = same && record.Post?.Length == made.Main ? record.Post : null;
        static Matrix4x4 Of(in hkQsTransformf t) => ToMatrix(ToVector(t.Translation), TurnOf(t), ToVector(t.Scale));
        for(var i = 0; i < made.Main; i++) {
            model[i] = Of(pose->ModelPose[i]);
            if(delta == null) continue;
            model[i] *= delta[i];
            // (worked out through an inverse, its last column is a rounding off: LinkIk takes no body with that)
            (model[i].M14, model[i].M24, model[i].M34, model[i].M44) = (0, 0, 0, 1);
        }
        Pose(actor, out var skeleton);
        for(var i = 0; i < made.Others.Length; i++) {
            var (part, index) = made.Others[i];
            var other = skeleton != null && part < skeleton->PartialSkeletonCount ? skeleton->PartialSkeletons[part].GetHavokPose(0) : null;
            // (not there just now: as last read)
            if(other != null && index < other->ModelPose.Length) model[made.Main + i] = Of(other->ModelPose[index]);
        }
        var parents = pose->Skeleton->ParentIndices;
        for(var side = 0; side < 2; side++)
            foreach(var index in Subtree(body, pose, BoneIndex(body, pose, $"j_sako_{SideName[side]}"))) {
                int parent = parents[index];
                ref readonly var bone = ref pose->ModelPose.Data[index];
                ref readonly var up = ref pose->ModelPose.Data[parent];
                var own = made.Own[index] = new Placed(ToVector(bone.Translation), Quaternion.Normalize(TurnOf(bone)))
                    .Against(new(ToVector(up.Translation), Quaternion.Normalize(TurnOf(up))));
                var change = made.Change[index] = turns != null ? RigidTurn(turns[index]) : Quaternion.Identity;
                var at = drawn != null ? PlacedOf(drawn[index]).Against(PlacedOf(drawn[parent])).At : own.At;
                var size = drawn != null ? SizeOf(drawn[index]) : ToVector(bone.Scale);
                var now = new Placed(at, own.Turn * change).On(PlacedOf(model[parent]));
                model[index] = ToMatrix(now.At, now.Turn, size);
            }
        // (a bone of no size - hidden so, by some - or not read: the body would be of no use with it)
        for(var i = 0; i < model.Length; i++) {
            var size = SizeOf(model[i]);
            if(!float.IsFinite(size.X + size.Y + size.Z + model[i].M41 + model[i].M42 + model[i].M43)) model[i] = made.Rest[i];
            else if(MathF.Min(size.X, MathF.Min(size.Y, size.Z)) < 0.01f) model[i] = ToMatrix(model[i].Translation, RigidTurn(model[i]), Vector3.Max(size, new(0.01f)));
        }
    }

    private static Vector3 SizeOf(in Matrix4x4 m) =>
        new(new Vector3(m.M11, m.M12, m.M13).Length(), new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length());
}
