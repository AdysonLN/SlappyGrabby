using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Ape;
using SolvedArm = Ape.ArmPose;
using ArmPath = Ape.ArmWay;

namespace GrabbySlappy;

// The rebuilt arm (ArmHold.cs) on everyone else's screen: the finished arm is told, nobody looks for it again.
//  - told is where the wrist is from a spot on the held one's skin and how the hand's turned there, both as that skin lies at
//    rest: it stays on it however their body moves here. And the elbow, the collarbone, the fingers. "No arm holds it" too;
//  - told anew only once it's visibly another: a breathing body sends nothing;
//  - here it's put on the bones as it is - no mesh, no surface, no landing: a crowd's arms cost next to nothing. The way there
//    and back is round their trunk;
//  - every number is checked, and what comes out has to be an arm: else theirs is left as animated.
public sealed partial class Plugin {
    /// <summary>An arm as it's told, rounded as it's sent. Never changed: another one is another arm.</summary>
    private sealed class ToldArm(float[] numbers) {
        /// <summary>Goes this way, but no arm holds the hand there now.</summary>
        public static readonly ToldArm None = new([]);
        public const int Count = 13 + 10;
        private readonly float[] n = numbers;
        public bool IsNone => n.Length == 0;
        public Vector3 Spot => new(n[0], n[1], n[2]);                // on the held one's skin, at rest
        public Vector3 Wrist => new(n[3], n[4], n[5]);               // from there, metres
        public Quaternion Hand => Quaternion.Normalize(new(n[6], n[7], n[8], n[9]));
        public float Swing => n[10];
        public float Raise => n[11];
        public float Forward => n[12];
        public Grip Fingers {
            get {
                var grip = new Grip();
                for(var i = 0; i < 5; i++) grip[i] = new(n[13 + i * 2], n[14 + i * 2]);
                return grip;
            }
        }
        // the skin point it goes with, found once for a reading of their skin
        public SkinCloud? Cloud;
        public int Vertex = -1;

        public static ToldArm Of(Vector3 spot, Vector3 wrist, Quaternion hand, float swing, float raise, float forward, in Grip fingers) {
            var n = new float[Count];
            void Put(int i, Vector3 v) => (n[i], n[i + 1], n[i + 2]) = (Round(v.X), Round(v.Y), Round(v.Z));
            Put(0, spot);
            Put(3, wrist);
            Put(6, new(hand.X, hand.Y, hand.Z));
            (n[9], n[10], n[11], n[12]) = (Round(hand.W), MathF.Round(swing), MathF.Round(raise), MathF.Round(forward));
            for(var i = 0; i < 5; i++) (n[13 + i * 2], n[14 + i * 2]) = (MathF.Round(fingers[i].X), MathF.Round(fingers[i].Y));
            foreach(var v in n) if(!float.IsFinite(v)) return None;
            return new(n);
            static float Round(float v) => MathF.Round(v * 1000) / 1000;
        }

        public static bool Same(ToldArm? a, ToldArm? b) => a == b || a != null && b != null && a.n.AsSpan().SequenceEqual(b.n);

        public void Write(StringBuilder text) {
            text.Append('[');
            for(var i = 0; i < n.Length; i++) {
                if(i > 0) text.Append(',');
                text.Append(n[i].ToString("0.###", CultureInfo.InvariantCulture));
            }
            text.Append(']');
        }

        /// <summary>From a pair: null for anything that isn't an arm - then the old way shows the hand.</summary>
        public static ToldArm? Read(JsonElement hold) {
            if(!hold.TryGetProperty("na", out var a) || a.ValueKind != JsonValueKind.Array) return null;
            if(a.GetArrayLength() == 0) return None;
            if(a.GetArrayLength() != Count) return null;
            var n = new float[Count];
            for(var i = 0; i < Count; i++) {
                if(Finite(a[i]) is not { } v) return null;
                n[i] = v;
            }
            var turn = new Quaternion(n[6], n[7], n[8], n[9]).LengthSquared();
            if(new Vector3(n[0], n[1], n[2]).Length() > 5 || new Vector3(n[3], n[4], n[5]).Length() > 0.5f || turn is not (> 0.8f and < 1.2f)) return null;
            n[10] = MathF.IEEERemainder(n[10], 360);
            for(var i = 11; i < 13; i++) n[i] = Math.Clamp(n[i], -15, 15);
            for(var i = 13; i < Count; i++) n[i] = Math.Clamp(n[i], -45, 110);
            return new(n);
        }
    }

    /// <summary>Someone whose arms are told: their bones, and where each arm is.</summary>
    private sealed class ToldPerson {
        public required nint Skeleton;
        public required int Main;
        public required Task<(ArmBody Body, ToldSide[] Sides)> Making;
        public int Frame;
        public readonly ArmTrunk Trunk = new();
    }

    private sealed class ToldSide(ArmRig rig) {
        public readonly ArmRig Rig = rig;
        public readonly ArmPath Way = new(rig), Over = new(rig);
        public readonly GraspTube Tube = new(MeasuredRingsMost + 2);   // (a told grasp's shaft, as measured here: HandGrasp.cs)
        public HandHold? Hold;
        public ToldArm? Goal;          // what it goes by...
        public Vector3 Wrist;          // ...and how far it's got there, in the same terms
        public Quaternion Hand;
        public float Swing, Raise, Forward;
        public Grip Fingers;
        public GraspSetting? Eased;    // a told grasp's choices as far as they've got here (HandGrasp.cs)
        public SolvedArm? Arm;         // the arm to show: the last one that was good, on its way back
        public SolvedArm Shown;
        public SolvedArm? From;        // the arm it goes over from, while it does
        public float Share, Weight;
        public bool Off;               // it's no arm here: they stand further apart, say
        public int Frame = -10;
    }

    private readonly Dictionary<nint, ToldPerson> toldPeople = new();   // (the bone update's)
    private const float ToldWithin = 0.004f, ToldHandWithin = 3f, ToldArmWithin = 4f, ToldFingerWithin = 8f;   // told anew past these: metres, degrees
    private const float ToldEase = 12f, ToldJump = 0.12f;   // a second; metres it goes over, not along the skin
    private const float SkinNearEnough = 0.05f;   // m from a skin point its spot is: further, it may be another limb's
    private const float ToldWait = 5f;      // seconds till the old way shows a hold that can't be shown this way
    private const int ToldKeep = 1800;      // frames someone's bones are kept unused
    private const int ToldWaysMost = 8;     // ways looked for in a frame, everybody's together: a crowd's arms start a few at a time
    private (int Frame, int Count) toldWays;

    // ---- yours, told

    /// <summary>Your held arm as the others are told of it: the one told last as long as that's still as good as it.</summary>
    private unsafe ToldArm TellArm(HandHold hold, nint actor, ArmRig rig, in ArmTold arm, Vector3 spot, ToldArm? last) {
        if(!SkinOf(hold.Actor, out var cloud, out var body, out var pose) || !Root(actor, out var at, out var turn, out _) || !Root(hold.Actor, out var theirAt, out var theirTurn, out var theirScale)) return last ?? ToldArm.None;
        // (as they're turned, metres from where they stand)
        var undo = Quaternion.Inverse(theirTurn);
        var to = Quaternion.Normalize(undo * turn);
        var from = Vector3.Transform(at - theirAt, undo);
        var wrist = from + Vector3.Transform(arm.Wrist, to);
        var hand = Quaternion.Normalize(to * arm.Hand);
        spot = from + Vector3.Transform(spot, to);
        if(last is { IsNone: false } && last.Cloud == cloud && SkinAt(body, pose, cloud, last, theirScale, out var there, out var lies)) {
            var back = Quaternion.Conjugate(lies);
            if(Vector3.Distance(Vector3.Transform(wrist - there, back), last.Wrist) < ToldWithin && Apart(back * hand, last.Hand) < ToldHandWithin &&
               MathF.Abs(MathF.IEEERemainder(arm.Swing - last.Swing, 360)) < ToldArmWithin && MathF.Abs(arm.Raise - last.Raise) < ToldArmWithin &&
               MathF.Abs(arm.Forward - last.Forward) < ToldArmWithin && FingersApart(arm.Grip, last.Fingers) < ToldFingerWithin) return last;
        }
        // where the spot is on the skin at rest: from a point of it near there, then the one nearest to what that says. The
        // last one told is on this limb; the one clicked may be where a slide's only going, and of an earlier reading of them
        var facing = Vector3.Transform(arm.Outward(rig), to);
        var clicked = hold.ClickedCloud is { } of && hold.ClickedVertex >= 0 && hold.ClickedVertex < of.Vertices.Count ? of.Vertices[hold.ClickedVertex] : null;
        var (vertex, rest, near) = (-1, Vector3.Zero, float.MaxValue);
        (there, lies) = (default, Quaternion.Identity);
        for(var seed = 0; seed < 2 && near > SkinNearEnough; seed++) {
            var point = seed == 0 ? last?.Cloud == cloud ? last.Vertex : -1 : clicked == null ? -1 : hold.ClickedCloud == cloud ? hold.ClickedVertex : SkinNearest(cloud, clicked.Rest, clicked.RestNormal);
            for(var round = 0; round < 4 && point >= 0; round++) {
                if(!SkinMove(body, pose, cloud, cloud.Vertices[point], out var move) || !Matrix4x4.Invert(move, out var unmove)) break;
                var r = Vector3.Transform(spot / theirScale, unmove);
                var turned = RigidTurn(move);
                if(Vector3.Distance(cloud.Vertices[point].Rest, r) is var off && off < near) (vertex, rest, near, there, lies) = (point, r, off, Vector3.Transform(r, move) * theirScale, turned);
                var next = SkinNearest(cloud, r, Vector3.Transform(facing, Quaternion.Conjugate(turned)));
                if(next == point) break;
                point = next;
            }
        }
        if(vertex < 0) return last ?? ToldArm.None;
        if(!(rest.Length() < 5) || !(Vector3.Distance(wrist, there) < 0.5f)) return ToldArm.None;
        var still = Quaternion.Conjugate(lies);
        var told = ToldArm.Of(rest, Vector3.Transform(wrist - there, still), Quaternion.Normalize(still * hand), arm.Swing, arm.Raise, arm.Forward, arm.Grip);
        (told.Cloud, told.Vertex) = (cloud, vertex);
        return told;
    }

    /// <summary>The way your upper body leans for a hand, for the "state" message.</summary>
    private string ArmLeanState() =>
        armTrunk.To is var lean && lean != default && (hands[0] is { Releasing: false, Told: not null } || hands[1] is { Releasing: false, Told: not null })
            ? FormattableString.Invariant($",\"nl\":[{lean.Pitch:0},{lean.Yaw:0},{lean.Roll:0}]") : string.Empty;

    private static TrunkLean ReadLean(JsonElement state) =>
        state.TryGetProperty("nl", out var a) && Vec(a, 0, 3) is { } v ? new(Math.Clamp(v.X, -20, 30), Math.Clamp(v.Y, -45, 45), Math.Clamp(v.Z, -15, 15)) : default;

    // ---- the skin it goes with

    private unsafe bool SkinOf(nint who, out SkinCloud cloud, out Body body, out hkaPose* pose) {
        body = null!;
        pose = null;
        if(!skins.TryGetValue(who, out cloud!) || !cloud.Done || cloud.Vertices.Count == 0 || !ObjectAlive(who)) return false;
        pose = Pose(who, out _);
        body = BodyFor(who);
        return pose != null;
    }

    /// <summary>What takes the skin at a point of it from rest to where it's drawn (their model space).</summary>
    private unsafe bool SkinMove(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex v, out Matrix4x4 move) {
        move = default;
        var total = 0f;
        for(var k = 0; k < v.Bones.Length; k++) {
            if(!SkinBoneNow(body, pose, cloud, v.Bones[k], out var m)) continue;
            move += m * v.Weights[k];
            total += v.Weights[k];
        }
        if(total < 0.01f) return false;
        move *= 1 / total;
        move.M44 = 1;
        return float.IsFinite(move.M41 + move.M42 + move.M43 + move.M11 + move.M22 + move.M33);
    }

    /// <summary>Where a told arm's spot is and how the skin lies there now: as they're turned, metres from where they stand.</summary>
    private unsafe bool SkinAt(Body body, hkaPose* pose, SkinCloud cloud, ToldArm told, Vector3 scale, out Vector3 at, out Quaternion lies) {
        (at, lies) = (default, Quaternion.Identity);
        if(told.Vertex < 0 || told.Vertex >= cloud.Vertices.Count || !SkinMove(body, pose, cloud, cloud.Vertices[told.Vertex], out var move)) return false;
        at = Vector3.Transform(told.Spot, move) * scale;
        lies = RigidTurn(move);
        return true;
    }

    /// <summary>The skin point nearest a spot at rest, facing about that way: the other thigh is as near between two. None so
    /// near: the nearest there is.</summary>
    private static int SkinNearest(SkinCloud cloud, Vector3 rest, Vector3 facing) {
        var (best, off) = (-1, float.MaxValue);
        foreach(var i in RestNear(cloud, rest)) {
            var v = cloud.Vertices[i];
            var d = Vector3.DistanceSquared(v.Rest, rest);
            if(d < off && Vector3.Dot(v.RestNormal, facing) > 0.2f) (best, off) = (i, d);
        }
        if(best >= 0) return best;
        for(var i = 0; i < cloud.Vertices.Count; i++) if(Vector3.DistanceSquared(cloud.Vertices[i].Rest, rest) is var d && d < off) (best, off) = (i, d);
        return best;
    }

    // ---- theirs, shown

    /// <summary>A pair's hand to be shown by the arm they told.</summary>
    private static bool GoesTold(HandHold hold, nint actor) =>
        hold.Told != null && hold.NewArm != false && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin &&
        !(hold.Slap || hold.Pat || hold.Leash || hold.Finger || hold.Stroking || hold.Loose || hold.TailDrag) && !LalaGuard(hold.Actor) && !LalaGuard(actor);

    private static bool ToldArmFor(HandHold hold, nint actor, bool local, bool afterKiss) {
        if(local) return false;
        var goes = !afterKiss && GoesTold(hold, actor);
        if(!goes && hold.NewArm == true) hold.NewArm = null;
        return goes;
    }

    /// <summary>Someone's bones for the arms they tell of: made in the background, null till then.</summary>
    private unsafe (ArmBody Body, ToldSide[] Sides)? ToldBody(nint actor, hkaPose* pose, out ToldPerson person) {
        var main = pose->Skeleton->Bones.Length;
        if(!toldPeople.TryGetValue(actor, out person!) || person.Skeleton != (nint)pose->Skeleton || person.Main != main) {
            foreach(var (who, was) in toldPeople) if(was.Frame < renderFrame - ToldKeep) toldPeople.Remove(who);
            BonesOf(pose, main, out var names, out var parents);
            var bones = new Bone[main];
            for(var i = 0; i < main; i++) {
                var rest = RestTransform(pose, i);
                bones[i] = new(names[i], parents[i], ToMatrix(rest.At, rest.Turn, rest.Scale));
            }
            toldPeople[actor] = person = new() { Skeleton = (nint)pose->Skeleton, Main = main, Making = MakeToldBody(bones, (nint)pose->Skeleton) };
        }
        person.Frame = renderFrame;
        return person.Making.IsCompletedSuccessfully ? person.Making.Result : null;
    }

    private static Task<(ArmBody Body, ToldSide[] Sides)> MakeToldBody(Bone[] bones, nint skeleton) => Task.Run(() => {
        var data = new BodyData(bones, [], [], [], []);
        ArmRig[] rigs = [new(data, true), new(data, false)];
        var body = new ArmBody {
            Skeleton = skeleton, Main = bones.Length, Others = [], Hung = [], Data = data, Rigs = rigs,
            Rest = Array.ConvertAll(bones, b => b.Reference), Model = Array.ConvertAll(bones, b => b.Reference), Own = new Placed[bones.Length], Change = new Quaternion[bones.Length],
        };
        return (body, new ToldSide[] { new(rigs[0]), new(rigs[1]) });
    });

    /// <summary>
    /// A pair's hand on skin: its arm as they told it, put on their bones here. Told there's none, or it's none here, their arm is left
    /// as animated. False: it can't be shown this way, the old one takes over.
    /// </summary>
    private unsafe bool PoseToldArm(HandHold hold, int side, nint actor, Body body, hkaPose* pose, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale,
        Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float dt) {
        var ready = ToldBody(actor, pose, out var person);
        var skin = SkinOf(hold.Actor, out var cloud, out var theirBody, out var theirPose);
        if(ready is not var (made, sides) || !skin && hold.NewArm == null) {
            if(person.Making.IsFaulted || (hold.ToldWaited += dt) > ToldWait) {
                if(person.Making.IsFaulted) _ = person.Making.Exception;
                hold.NewArm = false;
                return false;
            }
            (hold.Weight, hold.Away, hold.AwayWhy) = (0, true, "their arm isn't ready to be shown");
            return true;
        }
        var fresh = hold.NewArm != true;
        hold.NewArm = true;
        hold.HasWantedHand = false;
        hold.SmoothFace = hold.SmoothFingers = Vector3.Zero;   // (shown the old way again: from there, not from before)
        var arm = sides[side];
        if(arm.Frame < renderFrame - 1) {   // (not shown meanwhile: off the screen, say)
            (arm.Hold, arm.Goal, arm.Arm, arm.From, arm.Weight, arm.Off) = (hold, null, null, null, 0, false);
            arm.Way.Release();
        }
        arm.Frame = renderFrame;
        // (another hold with that hand: from where it is)
        if(arm.Hold != hold && arm.Arm != null && arm.Weight > 0) {
            hold.Weight = arm.Weight;
            arm.Way.Release();
        }
        arm.Hold = hold;
        if(fresh && arm.Arm == null) hold.Weight = 0;   // (taken over from a hold shown the old way: this arm comes in from nothing)

        var tree = Subtree(body, pose, ArmRoot(body, pose, side));
        foreach(var index in tree)
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
        ReadArmBody(made, actor, body, pose, only: side);
        var metres = Matrix4x4.CreateScale(rootScale);
        var rig = arm.Rig;
        var frame = rig.Read(made.Model, metres);

        var holds = false;
        if(!hold.Releasing && hold.Told is { IsNone: false } told && skin && Root(hold.Actor, out var theirAt, out var theirTurn, out var theirScale)) {
            var undo = Quaternion.Inverse(rootTurn);
            var to = Quaternion.Normalize(undo * theirTurn);
            var shift = Vector3.Transform(theirAt - rootAt, undo);
            if(told.Cloud != cloud) (told.Cloud, told.Vertex) = (cloud, SkinNearest(cloud, told.Spot, new ArmTold(default, told.Hand, 0, 0, 0, default).Outward(rig)));
            if(SkinAt(theirBody, theirPose, cloud, told, theirScale, out var spot, out var lies)) {
                if(arm.Goal != told) {
                    // on from where it is; far off: over to it, not through them
                    if(arm.Goal is { } was && arm.Weight > 0 && !arm.Off && was.Cloud == cloud && SkinAt(theirBody, theirPose, cloud, was, theirScale, out var wasSpot, out var wasLies)) {
                        var back = Quaternion.Conjugate(lies);
                        (arm.Wrist, arm.Hand) = (Vector3.Transform(wasSpot + Vector3.Transform(arm.Wrist, wasLies) - spot, back), Quaternion.Normalize(back * wasLies * arm.Hand));
                    } else arm.Goal = null;
                    if(arm.Goal == null || Vector3.Distance(arm.Wrist, told.Wrist) > ToldJump) {
                        if(arm.Arm != null && arm.Weight > 0) {
                            (arm.From, arm.Share) = (arm.Shown, 0);
                            arm.Over.Release();
                        }
                        (arm.Wrist, arm.Hand, arm.Swing, arm.Raise, arm.Forward, arm.Fingers) = (told.Wrist, told.Hand, told.Swing, told.Raise, told.Forward, told.Fingers);
                    }
                    arm.Goal = told;
                }
                var step = 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * ToldEase);
                arm.Wrist = Vector3.Lerp(arm.Wrist, told.Wrist, step);
                arm.Hand = Quaternion.Normalize(Quaternion.Slerp(arm.Hand, told.Hand, step));
                arm.Swing += MathF.IEEERemainder(told.Swing - arm.Swing, 360) * step;
                arm.Raise += (told.Raise - arm.Raise) * step;
                arm.Forward += (told.Forward - arm.Forward) * step;
                var fingers = told.Fingers;
                for(var i = 0; i < 5; i++) arm.Fingers[i] = Vector2.Lerp(arm.Fingers[i], fingers[i], step);
                var here = rig.Build(frame, new ArmTold(shift + Vector3.Transform(spot + Vector3.Transform(arm.Wrist, lies), to), Quaternion.Normalize(to * lies * arm.Hand),
                    arm.Swing, arm.Raise, arm.Forward, arm.Fingers), out var shortBy);
                // (they stand or are built otherwise here: a little short is let pass, a broken arm not)
                arm.Off = !here.Reaches || shortBy > (arm.Off ? 0.08f : 0.15f) || !(ArmLimits.Keep(here.Angles).Most < (arm.Off ? 1.2f : 1.35f));
                if(!arm.Off) (arm.Arm, holds) = (here, true);
                hold.TargetWorld = theirAt + Vector3.Transform(spot, theirTurn);
                hold.TargetFrame = renderFrame;
            }
        }
        var weight = arm.Weight;
        if(arm.From != null) hold.Weight = 1;
        hold.Away = !hold.Releasing && !holds;
        if(hold.Away) hold.AwayWhy = arm.Off ? "their arm doesn't reach it here" : "no arm for it on their side";
        if(arm.Arm == null) hold.Weight = 0;
        arm.Weight = hold.Weight;
        if(arm.Arm is not { } goal || hold.Weight <= 0 || !frame.IsValid) {
            arm.Way.Release();
            if(hold.Weight <= 0) (arm.Arm, arm.Goal, arm.From) = (null, null, null);
        } else {
            if(arm.From == null) arm.Weight = hold.Weight = ArmPaced(arm.Way, frame, goal, made, metres, BoneIndex(body, pose, $"j_te_{SideName[side]}"), weight, hold.Weight, dt);
            if(arm.From is { } left) {
                left.Write(rig, frame, made.Model, metres);
                var start = rig.Read(made.Model, metres);
                // (it stays where it is till its way has been looked for)
                if(ToldWay(arm.Over, start, made.Model, metres, goal)) arm.Share = ArmPaced(arm.Over, start, goal, made, metres, BoneIndex(body, pose, $"j_te_{SideName[side]}"), arm.Share, arm.Share + dt / ArmReachTime, dt);
                arm.Shown = arm.Over.Write(SmoothStep(MathF.Min(arm.Share, 1)), start, goal, made.Model, metres) is { Reaches: true } over ? over : left;
                if(arm.Share >= 1) arm.From = null;
                arm.Way.Release();
            } else if(hold.Weight >= 1 && holds) {
                arm.Way.Release();
                goal.Write(rig, frame, made.Model, metres);
                arm.Shown = goal;
            } else {
                if(!ToldWay(arm.Way, frame, made.Model, metres, goal)) arm.Weight = hold.Weight = weight;
                arm.Shown = arm.Way.Write(SmoothStep(hold.Weight), frame, goal, made.Model, metres);
            }
            WriteArmBones(made, pose, tree, touched);
        }
        if(PalmNormal(body, pose, side, out _, out _, out var palm)) hold.IntendedPalm = rootAt + Vector3.Transform(palm * rootScale, rootTurn);
        return true;
    }

    /// <summary>The way of a told arm, looked for in one go. False: enough of them this frame, the next one then.</summary>
    private bool ToldWay(ArmPath way, in ArmFrame frame, Matrix4x4[] model, in Matrix4x4 metres, in SolvedArm to) {
        if(way.Found) return true;
        if(toldWays.Frame != renderFrame) toldWays = (renderFrame, 0);
        if(toldWays.Count++ >= ToldWaysMost) return false;
        for(var n = 0; n < 20 && !way.Find(frame, model, metres, to); n++) { }
        return true;
    }

    /// <summary>How a pair's upper body leans this frame for the arms they told of.</summary>
    private TrunkLean ToldLeanNow(HandHold?[] set, nint actor, bool on, float dt) {
        if(!toldPeople.TryGetValue(actor, out var person)) return default;
        var trunk = person.Trunk;
        if(trunk.Frame < renderFrame - 2) (trunk.To, trunk.Now, trunk.Share) = (default, default, 1);
        trunk.Frame = renderFrame;
        on &= set[0] is { } l && !l.Releasing && GoesTold(l, actor) || set[1] is { } r && !r.Releasing && GoesTold(r, actor);
        trunk.Go(on ? RemoteFor(actor)?.Lean ?? default : default, false);
        return trunk.Step(dt);
    }

    /// <summary>Leant for a told arm, on the way back up from it too.</summary>
    private bool ToldLeant(nint actor) => toldPeople.TryGetValue(actor, out var person) && person.Trunk.Now != default && person.Trunk.Frame >= renderFrame - 2;

    private static float Apart(Quaternion a, Quaternion b) => 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(a, b)))) * 180 / MathF.PI;

    private static float FingersApart(in Grip a, in Grip b) {
        var most = 0f;
        for(var i = 0; i < 5; i++) most = MathF.Max(most, MathF.Max(MathF.Abs(a[i].X - b[i].X), MathF.Abs(a[i].Y - b[i].Y)));
        return most;
    }
}
