using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

internal sealed class CarrySkeleton(int ways) {
    public int Count, Hara = -1, Kosi = -1, Chest = -1;
    public readonly Dictionary<string, int> Named = new();
    public readonly (int Bone, int Tip)[][] Dangle = new (int Bone, int Tip)[ways][];   // (per way of carrying: the bones that dangle, and what each one's end is)
    public readonly int[][] DangleSlot = new int[ways][];
    public readonly bool[]?[] PhoneKeep = new bool[]?[2];   // (left, right: that arm, and the neck and head - what a phone in that hand poses)
    public readonly bool[]?[] Arm = new bool[]?[2];   // (left, right: the bones of that arm)
    public bool[]? FreeLeftArm, FreeRightArm;   // (the carrier's arm that holds nothing, under the arm)
    public readonly bool[][] Free = new bool[ways][];   // (per way of carrying: the carried one's bones left to the game)
    public int[] Data = Array.Empty<int>(), Finger = Array.Empty<int>(), Hand = Array.Empty<int>();
    public byte[] Side = Array.Empty<byte>();
    public bool[] Rest = Array.Empty<bool>(), Upper = Array.Empty<bool>(), Head = Array.Empty<bool>(), Spine = Array.Empty<bool>(), Chain = Array.Empty<bool>();
    public bool[] Tail = Array.Empty<bool>();   // (n_sippo_ / j_sippo_: never posed on the one who carries)
    public readonly Dictionary<CarryData.Pose, CarryData.Pose> RawCarrier = new(), RawCarried = new();   // (a posed pair's pose, made for this skeleton - CarryRawFor)
}

internal sealed class CarryPoser(Scene scene, CarryPoser.CarryCopies copies, CarryPoser.CarryPhones phones, Func<HandPoser> handPoser, string[] restBones) {
    internal sealed record CarryCopies(Func<nint, nint> PairOfCopy, Func<nint, nint> GposeCopyOf, Func<nint, nint> SwappedCopyOf);
    internal sealed record CarryPhones(Func<nint, int> Side, Func<nint, (nint Phone, Vector3 At, Quaternion Turn)?> Placed,
        Func<nint, nint, Vector3, Quaternion, bool> Place, Action<nint, HashSet<int>> NoteLowered);
    private const float ElbowFold = 138f + 10f;   // (degrees: the game's own arms never fold theirs further than the first, and a little)

    internal readonly record struct ActiveCarry(nint Carrier, nint Carried, int Kind, CarryFit? Fit);
    private sealed class CarryEase { public int Kind; public float W, DragFloor, DragYaw, T, KUnit, DUnit; public nint Carrier, Carried; public bool DragOn, DragYawOn; public Vector3 DragAt; public CarryFit? Fit; }
    private readonly Dictionary<(nint, nint), CarryEase> carryEase = ByAddress.Map<(nint, nint), CarryEase>(k => k.Item1, k => k.Item2);

    internal const float CarryLooseWithin = 18f;   // (metres from the camera)

    /// <summary>A way of carrying these two may be posed in: the 18+ one never with a Lalafell, whichever way round.</summary>
    internal static bool CarryKindOk(int kind, nint carrier, nint carried) =>
        kind != CarryData.UpsideDown || (carrier != 0 && carried != 0 && !DrawnLalafell(carrier) && !DrawnLalafell(carried) && !PassedOut.Is(carrier) && !PassedOut.Is(carried));

    /// <summary>The pose's own spot for one holding hand (0-3 as CarryFit): the joint, and the palm from it in metres of the pose's.</summary>
    internal static (string Joint, Vector3 At) CarryNominal(int kind, int spot, bool near, float t) {
        var same = CarryData.Poses[kind][0];
        var tall = CarryData.Poses[kind][1];
        var (joints0, at0, joints1, at1) = spot < 2 ? (same.HoldJoint, same.HoldAt, tall.HoldJoint, tall.HoldAt) : (same.RestJoint, same.RestAt, tall.RestJoint, tall.RestAt);
        var side = spot & 1;
        // (lifted in front by a carrier a good deal bigger: their back's too broad to get the arms round - the carried
        // one's hands go on top of the carrier's shoulders instead, each on the one in front of it)
        if(kind == CarryData.InFront && spot >= 2 && !near) return (side == 0 ? "j_ude_a_r" : "j_ude_a_l", new Vector3(side == 0 ? 0.02f : -0.02f, 0.05f, 0f));
        if(side >= joints0.Length || side >= joints1.Length || side >= at0.Length || side >= at1.Length) return (string.Empty, default);
        var joint = near ? joints0[side] : joints1[side];
        if(joint.Length == 0) return (string.Empty, default);
        // (solved on the same joint at both sizes: in between - else the nearer size's as it is)
        return (joint, joints0[side] == joints1[side] ? Vector3.Lerp(at0[side], at1[side], t) : near ? at0[side] : at1[side]);
    }

    /// <summary>Your carry's hands, fitted (again when the way of carrying, the sizes or the bodies change - and till both
    /// skins have been read). No pose yet: leave the old fit alone.</summary>
    internal CarryFit? CarryFitUpdate(nint carrier, nint carried, int kind, CarryFit? fit) {
        if(!carryEase.TryGetValue((carrier, carried), out var e) || !(e.W > 0)) return null;
        // (a way with no hands on the other: nothing to fit - kept only for where the carried one's moved to, the sliders)
        if(!CarryData.ByGrab[kind]) {
            if(fit == null || fit.Kind != kind || fit.Carrier != e.Carrier || fit.Carried != e.Carried)
                return new CarryFit { Kind = kind, Near = e.T < 0.5f, T = e.T, Carrier = e.Carrier, Carried = e.Carried, TriedAt = Environment.TickCount64, Snapped = true };
            return fit;
        }
        var now = Environment.TickCount64;
        var stale = fit == null || fit.Kind != kind || fit.Carrier != e.Carrier || fit.Carried != e.Carried || MathF.Abs(fit.T - e.T) > 0.12f;
        if(!stale && (fit!.Snapped || now - fit.TriedAt < 500)) return fit;
        var made = new CarryFit { Kind = kind, Near = e.T < 0.5f, T = e.T, Carrier = e.Carrier, Carried = e.Carried, TriedAt = now, Snapped = true };
        for(var spot = 0; spot < 4; spot++) {
            var (joint, nominal) = CarryNominal(kind, spot, made.Near, e.T);
            if(joint.Length == 0) continue;
            var on = spot < 2 ? e.Carried : e.Carrier;            // (whose body the spot is on)
            var at = nominal * (spot < 2 ? e.DUnit : e.KUnit);    // (in that body's own units)
            var facing = SafeNormal(at, Vector3.UnitZ);
            if(Skin(on) is { } cloud && cloud.Vertices.Count > 0 && cloud.Rest.TryGetValue(joint, out var rest)) {
                // the skin nearest where the pose has the palm (the body at rest: the joint's turned axes are the model's own there)
                var want = rest.At + at;
                var best = float.MaxValue;
                SkinVertex? found = null;
                foreach(var v in cloud.Vertices) {
                    var far = Vector3.DistanceSquared(v.Rest, want);
                    if(far < best) { best = far; found = v; }
                }
                // (only skin right by where the pose has the palm: further off it's some other part - the pose's own spot stays)
                var near = 0.06f * (spot < 2 ? e.DUnit : e.KUnit);
                var moved = MathF.Sqrt(best);
                var took = found != null && moved < near;
                Log.Information($"[carry] fit {new OurText(CarryData.Names[kind])} spot {spot} on {joint}: pose ({at.X:0.000}, {at.Y:0.000}, {at.Z:0.000}), nearest skin {moved:0.000} off{(took ? " - taken" : " - too far, pose's kept")}");
                if(took) { at = found!.Rest - rest.At; facing = SafeNormal(found.RestNormal, facing); }
            } else {
                made.Snapped = false;
                RequestSkin(on);
                if(fit == null || stale) Log.Information($"[carry] fit {new OurText(CarryData.Names[kind])} spot {spot} on {joint}: no skin read yet - the pose's own spot for now");
            }
            made.Joint[spot] = joint;
            made.At[spot] = at;
            made.Out[spot] = facing;
        }
        return made;
    }

    internal void ClearCarryPoses() {
        scene.Publish(Carries.None);
        carryEase.Clear();
    }

    internal void RetargetCarryPose(nint from, nint to) {
        foreach(var key in carryEase.Keys.ToArray())
            if(key.Item2 == from) { carryEase[(key.Item1, to)] = carryEase[key]; carryEase.Remove(key); }
    }

    /// <summary>The one drawn for a character: the copy standing in for them (a pair led by the hand, the one leading you), else them.</summary>
    internal nint CarryShown(nint actor) {
        var real = copies.PairOfCopy(actor) is var r and not 0 ? r : actor;
        if(Client.IsGPosing && copies.GposeCopyOf(real) is var inGpose and not 0) return inGpose;   // (GPose: its actor for them)
        return copies.SwappedCopyOf(real) is var copy and not 0 ? copy : real;
    }

    internal void EaseCarries(double now, float dt, List<ActiveCarry> active, List<CarryPair> next) {
        // who's posed, and how far into it: eased in once they're close, out as it ends - one way of carrying eased out
        // before the next comes in
        foreach(var (carrier, carried, wantKind, fit) in active) {
            // (the 18+ way with a Lalafell either way round - from a pair, say: carried as a bride instead)
            var kind = CarryKindOk(wantKind, carrier, carried) ? wantKind : 0;
            var key = (carrier, carried);
            if(!carryEase.TryGetValue(key, out var e)) carryEase[key] = e = new CarryEase { Kind = kind };
            e.Fit = fit != null && fit.Kind == kind ? fit : null;
            e.Carrier = CarryShown(carrier);
            e.Carried = CarryShown(carried);
            // (picked up from close by; once carried, their own character may be a good way behind - it follows a moment late)
            var near = Root(e.Carrier, out var a, out _, out _) && Root(e.Carried, out var b, out _, out _) && Vector3.Distance(a, b) < (e.W > 0 ? 14f : 4f);
            if(e.Kind != kind) { e.W -= dt / 0.2f; if(e.W <= 0) { e.W = 0; e.Kind = kind; } }
            else e.W = Math.Clamp(e.W + (near ? dt / 0.45f : -dt / 0.3f), 0f, 1f);
            if(e.W > 0 && CarryMeasure(e, dt, out var made)) next.Add(made);
        }
        if(carryEase.Count > active.Count) {
            using var keys = Spare.List(carryEase.Keys, out var easing);
            foreach(var key in easing) {
                if(active.Any(x => x.Carrier == key.Item1 && x.Carried == key.Item2)) continue;
                var e = carryEase[key];
                e.W -= dt / 0.3f;
                if(e.W <= 0 || !Presence.Has(e.Carrier) || !Presence.Has(e.Carried)) { carryEase.Remove(key); continue; }
                if(CarryMeasure(e, dt, out var made)) next.Add(made);
            }
        }
        CarryReachLog(now);
    }

    /// <summary>One pair as it's to be posed this frame: how much bigger the carrier is (between the two solved sizes), the
    /// carrier's size against the pose's - and, dragged, where on the ground the carried one lies now.</summary>
    private unsafe bool CarryMeasure(CarryEase e, float dt, out CarryPair made) {
        made = default;
        var kPose = Pose(e.Carrier, out _);
        var dPose = Pose(e.Carried, out _);
        if(kPose == null || dPose == null || kPose->Skeleton == null || dPose->Skeleton == null) return false;
        if(!Root(e.Carrier, out var kAt, out var kTurn, out var kScale) || !Root(e.Carried, out _, out _, out var cScale)) return false;
        int kHara = BoneIndex(BodyFor(e.Carrier), kPose, "n_hara"), dHara = BoneIndex(BodyFor(e.Carried), dPose, "n_hara");
        if(kHara < 0 || dHara < 0 || kHara >= kPose->Skeleton->ReferencePose.Length || dHara >= dPose->Skeleton->ReferencePose.Length) return false;
        // (by where each one's hips stand)
        var kHigh = kPose->Skeleton->ReferencePose[kHara].Translation.Y;
        var dHigh = dPose->Skeleton->ReferencePose[dHara].Translation.Y;
        if(!(kHigh > 0.05f) || !(dHigh > 0.05f)) return false;
        var kSize = kHigh / CarryData.CarrierHipsHigh;                      // (the carrier's own units per metre of the pose's)
        var dSize = dHigh / CarryData.CarriedHipsHigh * cScale.Y;           // (the carried one, world, against the pose's)
        var t = Math.Clamp((kSize * kScale.Y / dSize - 1) / 0.3f, 0f, 1f);
        if(!float.IsFinite(t) || !float.IsFinite(dSize)) return false;
        e.T = t; e.KUnit = kSize; e.DUnit = dHigh / CarryData.CarriedHipsHigh;
        var drag = e.Kind == CarryData.Dragged;
        Vector3 dragAt = default;
        var dragTurn = Quaternion.Identity;
        if(!drag) { e.DragOn = false; e.DragYawOn = false; }
        else {
            var same = CarryData.Poses[e.Kind][0];
            var tall = CarryData.Poses[e.Kind][1];
            var grip = Vector3.Lerp(same.Grip, tall.Grip, t) * dSize;
            var reach = MathF.Max(0.2f, MathF.Sqrt(grip.X * grip.X + grip.Z * grip.Z));
            // the ankle they hold (the carrier's right), as it moves
            var ankle = ModelPoint(e.Carrier, BodyFor(e.Carrier), "j_asi_d_r", out var ankleAt) ? kAt + Vector3.Transform(ankleAt * kScale, kTurn) : kAt;
            if(!e.DragOn || Vector3.Distance(e.DragAt, ankle) > 5f) {
                // (to begin with: straight out behind the carrier)
                e.DragAt = ankle + SafeNormal(Horizontal(Vector3.Transform(-Vector3.UnitZ, kTurn)), -Vector3.UnitZ) * reach;
                e.DragFloor = kAt.Y;
                e.DragOn = true;
                e.DragYawOn = false;
            }
            // a trailer: pulled along only once the ankle is further off than they reach - and pushed back, not walked
            // through, when the carrier backs onto them
            var away = Horizontal(e.DragAt - ankle);
            var far = away.Length();
            // (not snapped there: hauled, quickly - their arms take up the difference)
            var hauled = e.DragAt;
            if(far > reach) hauled = ankle + away / far * reach;
            else if(far < reach * 0.6f) hauled = ankle + (far > 0.01f ? away / far : SafeNormal(Horizontal(Vector3.Transform(-Vector3.UnitZ, kTurn)), -Vector3.UnitZ)) * reach * 0.6f;
            e.DragAt += Horizontal(hauled - e.DragAt) * (1 - MathF.Exp(-dt * 16));
            // (never left further behind than their arms can make up)
            var left = Horizontal(e.DragAt - ankle);
            if(left.Length() > reach * 1.12f) e.DragAt = ankle + left / left.Length() * reach * 1.12f;
            // on the ground under them (eased over steps)
            var floor = FloorUnder(new Vector3(e.DragAt.X, kAt.Y, e.DragAt.Z), kAt.Y) is { } ground && MathF.Abs(ground - kAt.Y) < 1.5f ? ground : kAt.Y;
            e.DragFloor += (floor - e.DragFloor) * (1 - MathF.Exp(-dt * 10));
            dragAt = new Vector3(e.DragAt.X, e.DragFloor + (same.HipsHigh + (tall.HipsHigh - same.HipsHigh) * t) * dSize, e.DragAt.Z);
            // turned so the way from their hips to their grip points at the ankle
            var toAnkle = Horizontal(ankle - e.DragAt);
            var yaw = toAnkle.Length() > 0.01f ? MathF.Atan2(toAnkle.X, toAnkle.Z) - MathF.Atan2(grip.X, grip.Z) : e.DragYaw;
            // (swung round to it, not snapped: the body's long, and on the ground)
            e.DragYaw = e.DragYawOn ? e.DragYaw + WrapPi(yaw - e.DragYaw) * (1 - MathF.Exp(-dt * 9)) : yaw;
            e.DragYawOn = true;
            yaw = e.DragYaw;
            dragTurn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) * Quaternion.Slerp(same.HipsTurn, tall.HipsTurn, t));
            if(!float.IsFinite(dragAt.X) || !float.IsFinite(dragAt.Y) || !float.IsFinite(dragAt.Z) || !float.IsFinite(dragTurn.W)) return false;
        }
        // (what hangs loose only swings near the camera - further off, the pose as it is)
        var loose = !CameraPosition(out var camera) || Vector3.Distance(camera, kAt) < CarryLooseWithin;
        made = new CarryPair(e.Carrier, e.Carried, e.Kind, SmoothStep(e.W), t, kSize, drag, dragAt, dragTurn, loose, e.Fit);
        return true;
    }

    private void CarryReachLog(double now) {
        // (for the log, while a carry's hands reach for spots: how far each had to go, every couple of seconds)
        if(scene.Carries.Count > 0 && now - carryLoggedAt > 2 && (carryReachOff[0] + carryReachOff[1] + carryReachOff[2] + carryReachOff[3] + carrySeatMoved) > 0) {
            carryLoggedAt = now;
            if(LoggingOn) Log.Debug($"[carry] reach: seat moved {carrySeatMoved:0.000}; carrier L {carryReachOff[0]:0.000} R {carryReachOff[1]:0.000}; carried L {carryReachOff[2]:0.000} R {carryReachOff[3]:0.000} (model units; over {CarryReachMost} of an arm: not reached for)");
            Array.Clear(carryReachOff);
            carrySeatMoved = 0;
        }
    }

    // ---------------------------------------------------------------- the poses (the render hook)

    private unsafe CarrySkeleton CarrySkeletonOf(hkaPose* pose, int count) {
        var rig = Skeletons.Of(pose);
        if(rig.Carry is { } known && known.Count == count) return known;
        var made = new CarrySkeleton(CarryDangles.Length) { Count = count, Data = new int[count], Finger = new int[count], Hand = new int[count], Side = new byte[count],
            Rest = new bool[count], Upper = new bool[count], Head = new bool[count], Spine = new bool[count], Chain = new bool[count], Tail = new bool[count] };
        var bones = pose->Skeleton->Bones;
        var parents = pose->Skeleton->ParentIndices;
        var wrists = new[] { -1, -1 };
        for(var i = 0; i < count; i++) {
            var name = bones[i].Name.String ?? string.Empty;
            int parent = parents[i];
            made.Named[name] = i;
            made.Data[i] = Array.IndexOf(CarryData.Bones, name);
            made.Side[i] = name.EndsWith("_l", StringComparison.Ordinal) ? (byte)0 : name.EndsWith("_r", StringComparison.Ordinal) ? (byte)1 : (byte)255;
            made.Finger[i] = made.Side[i] != 255 ? Array.IndexOf(CarryData.Fingers, name[..^2]) : -1;
            if(name == "j_te_l") wrists[0] = i;
            if(name == "j_te_r") wrists[1] = i;
            if(name == "n_hara") made.Hara = i;
            if(name == "j_kosi") made.Kosi = i;
            foreach(var rest in restBones) if(name.StartsWith(rest, StringComparison.Ordinal)) made.Rest[i] = true;
            made.Upper[i] = name == "j_sebo_a" || (parent >= 0 && parent < i && made.Upper[parent]);
            made.Head[i] = name is "j_kubi" or "j_kao";
            made.Spine[i] = name is "j_sebo_a" or "j_sebo_b" or "j_sebo_c";
            made.Chain[i] = made.Spine[i] || name is "n_hara" or "j_kosi";
            made.Tail[i] = name.StartsWith("n_sippo_", StringComparison.Ordinal) || name.StartsWith("j_sippo_", StringComparison.Ordinal);
            if(name == "j_sebo_c") made.Chest = i;
        }
        for(var i = 0; i < count; i++) made.Hand[i] = made.Finger[i] >= 0 ? wrists[made.Side[i]] : -1;
        return rig.Carry = made;
    }

    private sealed class CarryScratch {
        public hkQsTransformf[] Starts = Array.Empty<hkQsTransformf>();
        public Quaternion[] Rest = Array.Empty<Quaternion>(), StartTurn = Array.Empty<Quaternion>(), StartDelta = Array.Empty<Quaternion>(),
            NewDelta = Array.Empty<Quaternion>(), NewTurn = Array.Empty<Quaternion>(), PureDelta = Array.Empty<Quaternion>();
        public Vector3[] NewAt = Array.Empty<Vector3>(), PureAt = Array.Empty<Vector3>();
        public bool PureOk;   // (the carrier: hips and spine as the pose alone has them - what the carried one's place was measured against)
        public readonly Dictionary<int, hkQsTransformf> Before = new();
        public readonly HashSet<int> Touched = new();
        public hkQsTransformf[] Was = Array.Empty<hkQsTransformf>();   // (each bone as it was found - before it was put back to what the game had)
        public bool[]? Kept;       // (the arm with the phone in its hand: left as it is, riding along)
        public int KeptHand = -1;

        public void Ensure(int count) {
            if(Starts.Length >= count) return;
            Starts = new hkQsTransformf[count]; Was = new hkQsTransformf[count];
            Rest = new Quaternion[count]; StartTurn = new Quaternion[count]; StartDelta = new Quaternion[count];
            NewDelta = new Quaternion[count]; NewTurn = new Quaternion[count]; PureDelta = new Quaternion[count];
            NewAt = new Vector3[count]; PureAt = new Vector3[count];
        }
    }

    private readonly CarryScratch carryScratchCarrier = new(), carryScratchCarried = new();

    // ---- what dangles
    /// <summary>A bone that hangs loose: what its end is, how hard it's pulled back to the pose (higher: stiffer), how
    /// fast its swinging dies down, how far it may swing off the pose (degrees).</summary>
    private readonly record struct DangleSpec(string Bone, string Tip, float Stiff, float Damp, float Most, float Fall = 0f, bool Kept = false);   // (Fall: pulled straight down this hard, whatever the pose - Kept: kept out of both bodies)

    private static DangleSpec[] Both(string bone, string tip, float stiff, float damp, float most) =>
        new[] { new DangleSpec(bone + "_l", tip + "_l", stiff, damp, most), new DangleSpec(bone + "_r", tip + "_r", stiff, damp, most) };

    private static DangleSpec[] Join(params DangleSpec[][] sets) => sets.SelectMany(s => s).ToArray();

    private static readonly DangleSpec[] DangleHead = { new("j_kubi", "j_kao", 70f, 5f, 18f) };

    // the carried one's tail: the animation has it standing off the hips whichever way up they are - here it just
    // hangs (barely held to the pose, pulled down), each link kept out of the carrier and of their own body
    private static readonly DangleSpec[] DangleTail = {
        new("n_sippo_a", "n_sippo_b", 10f, 3.5f, 120f, 9f, true), new("n_sippo_b", "n_sippo_c", 7f, 3f, 110f, 9f, true),
        new("n_sippo_c", "n_sippo_d", 6f, 3f, 100f, 9f, true), new("n_sippo_d", "n_sippo_e", 6f, 3f, 100f, 9f, true),
    };

    // (in CarryData's order)
    private static readonly DangleSpec[][] CarryDangles = {
        // bridal: the lower legs hang over the arm (the head rests on the carrier's arm: still)
        Join(Both("j_asi_b", "j_asi_d", 85f, 5.5f, 14f), DangleTail),   // (stiff, and never far: they flopped about)
        // piggyback: the lower legs swing from the held thighs
        Join(Both("j_asi_b", "j_asi_d", 45f, 3f, 30f), DangleTail),
        // lifted in front: legs wrapped round - they barely give
        Join(Both("j_asi_b", "j_asi_d", 140f, 8f, 10f), DangleTail),
        // over the shoulder: arms and head hang down the back, the lower legs kick a little in front
        Join(Both("j_ude_a", "j_ude_b", 26f, 2.2f, 45f), Both("j_ude_b", "j_te", 34f, 2.6f, 40f), DangleHead, Both("j_asi_b", "j_asi_d", 70f, 4.5f, 18f), DangleTail),
        // under the arm: everything off the middle hangs - arms, head, the legs from the hips
        Join(Both("j_ude_a", "j_ude_b", 26f, 2.2f, 45f), Both("j_ude_b", "j_te", 34f, 2.6f, 40f), DangleHead, Both("j_asi_a", "j_asi_b", 55f, 3.5f, 22f), Both("j_asi_b", "j_asi_d", 34f, 2.5f, 35f), DangleTail),
        // by the legs, down the back: the whole body hangs from the knees - the back sways, arms and head hang
        Join(new[] { new DangleSpec("j_sebo_a", "j_kubi", 48f, 3.2f, 14f) }, Both("j_ude_a", "j_ude_b", 26f, 2.2f, 45f), Both("j_ude_b", "j_te", 34f, 2.6f, 40f), DangleHead, DangleTail),
        // dragged: flat on the ground - the legs trail a little wide of the pull as it turns, the head bobs
        Join(Both("j_asi_a", "j_asi_b", 42f, 4f, 12f), Both("j_asi_b", "j_asi_d", 36f, 3.5f, 14f), new[] { new DangleSpec("j_kubi", "j_kao", 90f, 6f, 12f) }, DangleTail),
        // on the shoulders: the legs are held against the chest - only the tail hangs
        DangleTail,
        // under the left arm: as under the right
        Join(Both("j_ude_a", "j_ude_b", 26f, 2.2f, 45f), Both("j_ude_b", "j_te", 34f, 2.6f, 40f), DangleHead, Both("j_asi_a", "j_asi_b", 55f, 3.5f, 22f), Both("j_asi_b", "j_asi_d", 34f, 2.5f, 35f), DangleTail),
        // on the left arm, on the right arm: the lower legs swing a little over the front, the tail hangs
        Join(Both("j_asi_b", "j_asi_d", 60f, 4f, 20f), DangleTail),
        Join(Both("j_asi_b", "j_asi_d", 60f, 4f, 20f), DangleTail),
        // on the shoulders, hands free: only the tail hangs
        DangleTail,
        // held up high, hugging: the lower legs swing a little under them
        Join(Both("j_asi_b", "j_asi_d", 80f, 5f, 16f), DangleTail),
        // one-handed: sat on the forearm - the lower legs swing over it
        Join(Both("j_asi_b", "j_asi_d", 60f, 4f, 20f), DangleTail),
        // upside down: held round the middle - only the tail hangs
        DangleTail,
    };

    // What of the carried one's body each way of carrying leaves to the game (bone names starting so): the head where
    // it should still turn to look at a target; sat on the shoulders, the neck, arms and hands too.
    private static readonly string[] FreeHead = { "j_kao" };
    private static readonly string[] FreeHeadNeck = { "j_kao", "j_kubi" };   // (sat on an arm: head and neck the game's)
    private static readonly string[][] CarryFree = {
        FreeHead, FreeHead, FreeHead, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
        new[] { "j_kao", "j_kubi", "j_sako_", "j_ude_", "j_te_", "n_hkata_", "n_hhiji_", "n_hte_" },
        Array.Empty<string>(),
        FreeHeadNeck, FreeHeadNeck,
        new[] { "j_kao", "j_kubi", "j_sako_", "j_ude_", "j_te_", "n_hkata_", "n_hhiji_", "n_hte_" },
        FreeHead, FreeHeadNeck, Array.Empty<string>(),
    };

    /// <summary>Which bones this way of carrying leaves alone on the carried one (by bone).</summary>
    private unsafe bool[] CarryFreeOf(hkaPose* pose, CarrySkeleton info, int kind, int count) {
        if(kind < 0 || kind >= info.Free.Length || kind >= CarryFree.Length) return Array.Empty<bool>();
        var free = info.Free[kind];
        if(free != null && free.Length == count) return free;
        free = new bool[count];
        var bones = pose->Skeleton->Bones;
        for(var i = 0; i < count; i++) {
            var name = bones[i].Name.String ?? string.Empty;
            foreach(var start in CarryFree[kind]) if(name.StartsWith(start, StringComparison.Ordinal)) free[i] = true;
        }
        return info.Free[kind] = free;
    }

    private static readonly string[] LeftArm = { "j_sako_l", "j_ude_a_l", "j_ude_b_l", "j_te_l", "n_hkata_l", "n_hhiji_l", "n_hte_l" };

    /// <summary>The one arm a way of carrying uses (0 left, 1 right) - one under each arm, or sat on each, or one of
    /// each, go together: the second takes the arm the first leaves free. -1: both arms, or none.</summary>
    private static int CarryArmSide(int kind) => kind switch {
        CarryData.UnderArm or CarryData.ShoulderSitRight => 1,
        CarryData.UnderArmLeft or CarryData.ShoulderSit => 0,
        _ => -1,
    };

    /// <summary>The carrier's bones a way of carrying leaves to the game: under the arm, the left arm - it holds nothing.</summary>
    private unsafe bool[]? CarryCarrierFreeOf(hkaPose* pose, CarrySkeleton info, int kind, int count) {
        if(kind is not (CarryData.UnderArm or CarryData.UnderArmLeft or CarryData.ShoulderSit or CarryData.ShoulderSitRight or CarryData.OneArm)) return null;
        // (held under the left, or sat on the left arm: the right arm's the free one - to hold someone's hand with, say)
        var right = kind is CarryData.UnderArmLeft or CarryData.ShoulderSit or CarryData.OneArm;
        var free = right ? info.FreeRightArm : info.FreeLeftArm;
        if(free != null && free.Length == count) return free;
        free = new bool[count];
        var bones = pose->Skeleton->Bones;
        for(var i = 0; i < count; i++) {
            var name = bones[i].Name.String ?? string.Empty;
            foreach(var start in LeftArm) if(name.StartsWith(right ? start[..^1] + "r" : start, StringComparison.Ordinal)) free[i] = true;
        }
        return right ? info.FreeRightArm = free : info.FreeLeftArm = free;
    }

    private struct Dangle { public Vector3 At, Speed, Goal; public bool On; }

    private sealed class DangleRun {
        public int Kind = -1;
        public double Seen;
        public Dangle[] Parts = Array.Empty<Dangle>();
        // (this frame)
        public (int Bone, int Tip)[] Bones = Array.Empty<(int, int)>();
        public int[] Slot = Array.Empty<int>();
        public Vector3 RootAt, RootScale;
        public readonly (Vector3 From, Vector3 To, float Wide)[] Bodies = new (Vector3, Vector3, float)[4];   // (what's kept out of: body parts as rods this wide, world)
        public int BodyCount;
        public float Floor = float.NaN;
        public Quaternion RootTurn = Quaternion.Identity;
        public float Dt;
    }

    private readonly Dictionary<nint, DangleRun> carryDangles = ByAddress.Map<DangleRun>();

    /// <summary>What dangles on this carried one, this way of being carried - ready for this frame.</summary>
    private DangleRun? CarryDangleFor(nint actor, CarrySkeleton info, int kind, int count, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) {
        if(kind < 0 || kind >= CarryDangles.Length || CarryDangles[kind].Length == 0) return null;
        var specs = CarryDangles[kind];
        var bones = info.Dangle[kind];
        var slot = info.DangleSlot[kind];
        if(bones == null || slot == null || slot.Length != count) {
            bones = new (int Bone, int Tip)[specs.Length];
            slot = new int[count];
            Array.Fill(slot, -1);
            for(var j = 0; j < specs.Length; j++) {
                var bone = info.Named.TryGetValue(specs[j].Bone, out var b) ? b : -1;
                var tip = info.Named.TryGetValue(specs[j].Tip, out var e) ? e : -1;
                bones[j] = (bone, tip);
                if(bone >= 0 && bone < count && tip >= 0 && tip < count) slot[bone] = j;
            }
            info.Dangle[kind] = bones;
            info.DangleSlot[kind] = slot;
        }
        var now = clock.Elapsed.TotalSeconds;
        if(!carryDangles.TryGetValue(actor, out var run)) {
            ByAddress.MakeRoom(carryDangles, 16, actor);
            carryDangles[actor] = run = new DangleRun();
        }
        // (another way of being carried, or not carried a moment: everything hangs still to begin with)
        if(run.Kind != kind || run.Parts.Length != specs.Length || now - run.Seen > 0.5) { run.Kind = kind; run.Parts = new Dangle[specs.Length]; }
        run.Seen = now;
        run.Bones = bones;
        run.Slot = slot;
        run.RootAt = rootAt; run.RootTurn = rootTurn; run.RootScale = rootScale;
        run.Dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        return run;
    }

    /// <summary>One loose part, a frame on: a weight on a spring toward where the pose has its end (world), kept its own
    /// length from what it hangs on. Where that weight is now.</summary>
    private static Vector3 DangleStep(ref Dangle part, in DangleSpec spec, Vector3 pivot, Vector3 goal, float length, float dt, DangleRun run) {
        if(!part.On || Vector3.Distance(part.At, goal) > length * 2.5f + 0.3f || !float.IsFinite(part.At.X) || !float.IsFinite(part.Speed.X)) {
            part = new Dangle { At = goal, Goal = goal, On = true };
            return goal;
        }
        // (how the pose's own spot moves: only what it does differently from that swings it - walking steadily, nothing trails)
        var goalSpeed = (goal - part.Goal) / dt;
        if(goalSpeed.Length() > 25f) goalSpeed = Vector3.Zero;
        part.Goal = goal;
        const int steps = 2;
        var h = dt / steps;
        for(var n = 0; n < steps; n++) {
            var pull = (goal - part.At) * spec.Stiff - (part.Speed - goalSpeed) * spec.Damp;
            pull.Y -= spec.Fall;
            part.Speed += pull * h;
            part.At += part.Speed * h;
            if(spec.Kept) {
                // (out of the bodies: to the nearest spot on each one's surface - and not through the floor)
                for(var b = 0; b < run.BodyCount; b++) {
                    var (from, to, wide) = run.Bodies[b];
                    var along = to - from;
                    var u = along.LengthSquared() > 1e-8f ? Math.Clamp(Vector3.Dot(part.At - from, along) / along.LengthSquared(), 0f, 1f) : 0f;
                    var off = part.At - (from + along * u);
                    var gap = off.Length();
                    if(gap < wide && gap > 1e-5f) {
                        var outward = off / gap;
                        part.At += outward * (wide - gap);
                        var into = Vector3.Dot(part.Speed, outward);
                        if(into < 0) part.Speed -= outward * into;
                    }
                }
                if(float.IsFinite(run.Floor) && part.At.Y < run.Floor) { part.At.Y = run.Floor; if(part.Speed.Y < 0) part.Speed.Y = 0; }
            }
            var arm = part.At - pivot;
            var far = arm.Length();
            if(far > 1e-4f) part.At = pivot + arm / far * length;
        }
        return part.At;
    }

    /// <summary>Every frame (render): the carriers and the carried, posed.</summary>
    private double carryLoggedAt;

    private readonly Dictionary<nint, int> carryFirstKinds = new();   // (how each carrier carries the first one - the one their pose is for)
    private readonly HashSet<nint> carryTwoArmed = new();
    private readonly Dictionary<nint, int> carryArmsUsed = new();
    private readonly HashSet<nint> carryBothArms = new();             // (one under each arm: the second arm's taken too)

    /// <summary>One arm of a body, shoulder to fingertips (by bone).</summary>
    private unsafe bool[] CarryArmOf(hkaPose* pose, CarrySkeleton info, int side, int count) {
        var arm = info.Arm[side];
        if(arm != null && arm.Length == count) return arm;
        arm = new bool[count];
        var bones = pose->Skeleton->Bones;
        var parents = pose->Skeleton->ParentIndices;
        var root = "j_sako_" + SideName[side];
        for(var i = 0; i < count; i++) {
            int parent = parents[i];
            arm[i] = (bones[i].Name.String ?? string.Empty) == root || (parent >= 0 && parent < i && arm[parent]);
        }
        return info.Arm[side] = arm;
    }

    /// <summary>The phone in a hand that carrying has just moved: taken along with that hand.</summary>
    private unsafe void CarryPhoneAlong(nint actor, hkaPose* pose, CarryScratch s, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) {
        if(s.KeptHand < 0 || phones.Placed(actor) is not { } placed || !Read(pose, s.KeptHand, out var nowAt, out var nowTurn)) return;
        var was = s.Was[s.KeptHand];
        var wasTurn = Quaternion.Normalize(new Quaternion(was.Rotation.X, was.Rotation.Y, was.Rotation.Z, was.Rotation.W));
        var wasWorld = rootAt + Vector3.Transform(ToVector(was.Translation) * rootScale, rootTurn);
        var nowWorld = rootAt + Vector3.Transform(nowAt * rootScale, rootTurn);
        var turned = Quaternion.Normalize(rootTurn * nowTurn * Quaternion.Inverse(wasTurn) * Quaternion.Inverse(rootTurn));
        var at = nowWorld + Vector3.Transform(placed.At - wasWorld, turned);
        if(!float.IsFinite(at.X) || !float.IsFinite(at.Y) || !float.IsFinite(at.Z) || !float.IsFinite(turned.W)) return;
        phones.Place(placed.Phone, actor, at, Quaternion.Normalize(turned * placed.Turn));
    }

    internal unsafe void ApplyCarry() {
        var pairs = scene.Carries;
        scene.BeginCarryPose();
        carryFirstKinds.Clear();
        carryBothArms.Clear();
        FindCarryArms(pairs);
        foreach(var c in pairs) {
            try {
                if(c.Weight <= 0.001f || c.Kind < 0 || c.Kind >= CarryData.Poses.Length || c.Carrier == c.Carried) continue;
                if(!Presence.Has(c.Carrier) || !Presence.Has(c.Carried)) continue;   // (the list's the last frame's: gone since)
                if(!Root(c.Carrier, out var kAt, out var kTurn, out var kScale) || !Root(c.Carried, out var cAt, out var cTurn, out var cScale)) continue;
                if(Vector3.Distance(kAt, cAt) > 15f) continue;   // (never drawn stretched far off their own spot)
                if(BothUnseen(c.Carrier, c.Carried)) continue;   // (both far off or off the screen: not posed)
                var k = new CarryBody { At = kAt, Turn = kTurn, Scale = kScale, Scratch = carryScratchCarrier };
                var d = new CarryBody { At = cAt, Turn = cTurn, Scale = cScale, Scratch = carryScratchCarried };
                PoseCarry(c, ref k, ref d);
            } catch(Exception ex) { CarryPairFailed(c.Carrier, c.Carried, ex); }   // (one pair read wrong this frame: that pair skipped, not every bone update stopped)
        }
    }

    private void FindCarryArms(Carries pairs) {
        // (carrying with both arms - one on or under each: stood straight, not leant to whichever came first)
        carryTwoArmed.Clear();
        carryArmsUsed.Clear();
        foreach(var c in pairs) {
            var side = CarryArmSide(c.Kind);
            if(c.Drag || c.Weight <= 0.001f || side < 0) continue;
            carryArmsUsed.TryGetValue(c.Carrier, out var used);
            carryArmsUsed[c.Carrier] = used | (1 << side);
            if((used | (1 << side)) == 3) carryTwoArmed.Add(c.Carrier);
        }
    }

    /// <summary>One of the two, while this pair is posed.</summary>
    private unsafe ref struct CarryBody {
        public Vector3 At, Scale;
        public Quaternion Turn;
        public CarryScratch Scratch;
        public hkaPose* Pose;
        public Body Body;
        public CarrySkeleton Info;
        public int Count;
    }

    /// <summary>Where the carried one sits, from the carrier as posed and the carried one's own size.</summary>
    private struct CarryPlacement {
        public CarryData.Pose Same, Tall;
        public CarryFit? Fit;
        public bool More, Posed, OtherArm, First;
        public Vector3 HipsWorld, NeckWorld;
        public Quaternion TurnWorld, ToModel, HipsTurn;
        public float Unit, Wide;
        public bool HasNeck;
        // (the carrier's body, for what's kept out of it: trunk and head, hips and thighs - rods, world)
        public Vector3 TrunkFrom, TrunkTo, SeatTo;
        public bool Trunk;
        // (the carrier's palms as posed, world - where the carried one's held spots go; not for one carried on top of another)
        public Vector3 PalmLeft, PalmRight;
        public bool HasLeft, HasRight;
        // (sat on the shoulders: the carrier's neck and the pose's spot for the hips, as the pose alone has them)
        public bool Astride;
        public Vector3 AstrideNeck, AstrideHips;
        public int AstrideChest;
        // (stood on the shoulders: between the carrier's two shoulders, as they are now)
        public bool Standing;
        public Vector3 StandOn;
        public bool Seated;
        public Vector3 SeatOn;
        public Quaternion SeatTurn;
    }

    private unsafe void PoseCarry(in CarryPair c, ref CarryBody k, ref CarryBody d) {
        var poses = carryTwoArmed.Contains(c.Carrier) ? CarryData.Straight : CarryData.Poses;
        var p = new CarryPlacement {
            Same = poses[c.Kind][0], Tall = poses[c.Kind][1],
            // (where the holding hands go, found on the skin by the one who carries - if this way of carrying has it so)
            Fit = c.Fit != null && c.Fit.Kind == c.Kind && CarryData.ByGrab[c.Kind] ? c.Fit : null,
            AstrideChest = -1, SeatTurn = Quaternion.Identity
        };
        if(c.Drag) {
            // (dragged: the carrier strides on as animated - the carried one lies where they've been pulled to)
            p.HipsWorld = c.DragAt;
            p.TurnWorld = c.DragTurn;
        } else {
            if(!PoseCarrier(c, ref k, ref p)) return;
            CarryFromChest(c, k, ref p);
        }
        if(!CarryPrepare(c.Carried, d.Scratch, out d.Pose, out d.Body, out d.Count, out d.Info, false, phones.Side(c.Carried)) || d.Info.Hara < 0) return;
        if(p.Same.RawCarried != null) p.Tall = p.Same = CarryRawFor(p.Same, d.Pose, d.Scratch, d.Info, d.Count, false);
        p.ToModel = Quaternion.Inverse(d.Turn);
        p.HipsTurn = Quaternion.Normalize(p.ToModel * p.TurnWorld);
        p.Unit = d.Pose->Skeleton->ReferencePose[d.Info.Hara].Translation.Y / CarryData.CarriedHipsHigh;   // (their own units per metre of the pose's)
        p.Wide = p.Unit * d.Scale.Y;
        CarrySeatOnBody(c, k, d, ref p);
        CarrySeatAtPalms(c, d, ref p);
        CarryClearance(c, k, d, ref p);
        CarryAdjust(c, k, ref p);
        var hipsAt = Vector3.Transform(p.HipsWorld - d.At, p.ToModel) / d.Scale;
        if(!float.IsFinite(hipsAt.X) || !float.IsFinite(hipsAt.Y) || !float.IsFinite(hipsAt.Z) || !float.IsFinite(p.HipsTurn.W)) return;
        var loose = CarryLooseLimbs(c, k, d, p);
        CarryApply(d.Pose, d.Scratch, d.Info, d.Count, false, p.Same, p.Tall, c.T, c.Weight, hipsAt, p.HipsTurn, loose, false, CarryFreeOf(d.Pose, d.Info, c.Kind, d.Count));
        if(c.Drag) CarryGrip(c.Carrier, k.At, k.Turn, k.Scale, c.Size, d.Pose, d.Body, d.Scratch, d.Info, d.Count, d.At, d.Turn, d.Scale, p.Same, p.Tall, c.T, c.Weight);
        CarryReachForSkin(c, k, d, p);
        CarryFinish(c.Carried, d.Pose, d.Body, d.Scratch, d.Count);
        scene.MarkCarried(c.Carried);
        // (phones up: each taken along with the hand it's in, as that's ended up)
        CarryPhoneAlong(c.Carried, d.Pose, d.Scratch, d.At, d.Turn, d.Scale);
        if(p.Posed && p.First) CarryPhoneAlong(c.Carrier, k.Pose, k.Scratch, k.At, k.Turn, k.Scale);
    }

    private unsafe bool PoseCarrier(in CarryPair c, ref CarryBody k, ref CarryPlacement p) {
        var again = scene.CarryMoved(c.Carrier);
        // (carrying more than one: their arms and lean are the first one's - for the rest, only where their chest is)
        var more = !scene.MarkCarrier(c.Carrier);
        if(!more) carryFirstKinds[c.Carrier] = c.Kind;
        // (someone under one arm already, and this one goes under the other: that arm - free till now - holds them)
        var otherArm = more && carryFirstKinds.TryGetValue(c.Carrier, out var firstKind) &&
            CarryArmSide(firstKind) is >= 0 and var firstArm && CarryArmSide(c.Kind) is >= 0 and var thisArm && firstArm != thisArm && carryBothArms.Add(c.Carrier);
        var kPhone = phones.Side(c.Carrier);
        if(otherArm && kPhone == CarryArmSide(c.Kind)) otherArm = false;   // (that arm's got the phone)
        if(!CarryPrepare(c.Carrier, k.Scratch, out k.Pose, out k.Body, out k.Count, out k.Info, again || more, kPhone, true)) return false;
        p.First = !again && !more;
        if(k.Info.Hara < 0 || k.Info.Kosi < 0) return false;
        if(p.Same.RawCarrier != null) p.Tall = p.Same = CarryRawFor(p.Same, k.Pose, k.Scratch, k.Info, k.Count, true);
        CarryApply(k.Pose, k.Scratch, k.Info, k.Count, true, p.Same, p.Tall, c.T, c.Weight, default, Quaternion.Identity, null, more, CarryCarrierFreeOf(k.Pose, k.Info, c.Kind, k.Count),
            otherArm ? CarryArmOf(k.Pose, k.Info, CarryArmSide(c.Kind), k.Count) : null);
        if(!more) CarryFinish(c.Carrier, k.Pose, k.Body, k.Scratch, k.Count, again);
        else if(otherArm) CarryFinish(c.Carrier, k.Pose, k.Body, k.Scratch, k.Count, true);
        p.More = more;
        p.OtherArm = otherArm;
        p.Posed = true;
        return true;
    }

    private static unsafe void CarryFromChest(in CarryPair c, in CarryBody k, ref CarryPlacement p) {
        // the carried one's hips: as the pose has them against the carrier's chest - where that is now, turned as it is now
        var hipsPose = ToVector(k.Scratch.Starts[k.Info.Hara].Translation) + Vector3.Lerp(p.Same.Hips, p.Tall.Hips, c.T) * c.Size;
        var turnPose = Quaternion.Slerp(p.Same.HipsTurn, p.Tall.HipsTurn, c.T);
        Vector3 hipsModel;
        Quaternion turnModel;
        var chest = k.Info.Chest;
        if(chest >= 0 && k.Scratch.PureOk) {
            var back = Quaternion.Inverse(k.Scratch.PureDelta[chest]);
            hipsModel = k.Scratch.NewAt[chest] + Vector3.Transform(Vector3.Transform(hipsPose - k.Scratch.PureAt[chest], back), k.Scratch.NewDelta[chest]);
            turnModel = k.Scratch.NewDelta[chest] * back * turnPose;
        } else {
            // (no chest to go by: against the hips, turned as they sway)
            var sway = k.Scratch.StartDelta[k.Info.Kosi];
            hipsModel = ToVector(k.Scratch.Starts[k.Info.Hara].Translation) + Vector3.Transform(hipsPose - ToVector(k.Scratch.Starts[k.Info.Hara].Translation), sway);
            turnModel = sway * turnPose;
        }
        p.HipsWorld = k.At + Vector3.Transform(hipsModel * k.Scale, k.Turn);
        p.TurnWorld = k.Turn * turnModel;
        if(c.Kind == CarryData.Astride && chest >= 0 && k.Scratch.PureOk && k.Info.Named.TryGetValue("j_kubi", out var kNeck) && kNeck < k.Count && k.Pose->Skeleton->ParentIndices[kNeck] == chest) {
            var along = Vector3.Transform(ToVector(k.Scratch.Starts[kNeck].Translation) - ToVector(k.Scratch.Starts[chest].Translation), Quaternion.Inverse(k.Scratch.StartTurn[chest]));
            p.AstrideNeck = k.Scratch.PureAt[chest] + Vector3.Transform(along, Quaternion.Normalize(k.Scratch.PureDelta[chest] * k.Scratch.Rest[chest]));
            p.AstrideHips = hipsPose;
            p.AstrideChest = chest;
            p.Astride = true;
        }
        if(k.Info.Named.TryGetValue("j_kao", out var kHead) && kHead < k.Count) {
            p.Trunk = true;
            p.TrunkFrom = k.At + Vector3.Transform(k.Scratch.NewAt[k.Info.Kosi] * k.Scale, k.Turn);
            p.TrunkTo = k.At + Vector3.Transform(k.Scratch.NewAt[kHead] * k.Scale, k.Turn);
            p.SeatTo = k.At + Vector3.Transform((k.Scratch.NewAt[k.Info.Kosi] - Vector3.UnitY * 0.45f * c.Size) * k.Scale, k.Turn);
        }
        if(c.Kind == CarryData.StandOn && k.Info.Named.TryGetValue("j_ude_a_l", out var kShoulderL) && k.Info.Named.TryGetValue("j_ude_a_r", out var kShoulderR) && kShoulderL < k.Count && kShoulderR < k.Count) {
            p.StandOn = (k.Scratch.NewAt[kShoulderL] + k.Scratch.NewAt[kShoulderR]) * 0.5f;
            p.Standing = true;
        }
        // (sat on the carrier's arm: that upper arm as it's posed now - where the hips go, below)
        if(p.Same.SeatJoint.Length > 0 && k.Info.Named.TryGetValue(p.Same.SeatJoint, out var seatBone) && seatBone < k.Count) {
            p.SeatOn = k.Scratch.NewAt[seatBone];
            p.SeatTurn = k.Scratch.NewDelta[seatBone];
            p.Seated = true;
        }
        if(!p.More && CarryData.ByContact[c.Kind]) {
            for(var side = 0; side < 2; side++) {
                if(!k.Info.Named.TryGetValue("j_te_" + SideName[side], out var wrist) || !k.Info.Named.TryGetValue("j_naka_a_" + SideName[side], out var knuckle) || wrist >= k.Count || knuckle >= k.Count) continue;
                // (the palm: 0.6 of the way from the wrist to the middle finger's knuckle)
                var palm = k.At + Vector3.Transform((k.Scratch.NewAt[wrist] + (k.Scratch.NewAt[knuckle] - k.Scratch.NewAt[wrist]) * 0.6f) * k.Scale, k.Turn);
                if(side == 0) { p.PalmLeft = palm; p.HasLeft = true; } else { p.PalmRight = palm; p.HasRight = true; }
            }
        }
    }

    private static unsafe void CarrySeatOnBody(in CarryPair c, in CarryBody k, in CarryBody d, ref CarryPlacement p) {
        // sat on the shoulders: how far behind and above the carrier's neck the hips are is mostly the rider's own
        // build (their seat, their thighs) - only a little of it the carrier's neck: not all grown with the carrier
        if(p.Astride) {
            var kWide = c.Size * k.Scale.Y;
            var mix = kWide > 0.01f ? Math.Clamp((0.3f * kWide + 0.7f * p.Wide) / kWide, 0.4f, 1.6f) : 1f;
            var back = Quaternion.Inverse(k.Scratch.PureDelta[p.AstrideChest]);
            var model = k.Scratch.NewAt[p.AstrideChest] + Vector3.Transform(Vector3.Transform(p.AstrideNeck + (p.AstrideHips - p.AstrideNeck) * mix - k.Scratch.PureAt[p.AstrideChest], back), k.Scratch.NewDelta[p.AstrideChest]);
            if(float.IsFinite(model.X) && float.IsFinite(model.Y) && float.IsFinite(model.Z)) p.HipsWorld = k.At + Vector3.Transform(model * k.Scale, k.Turn);
        }
        // stood on the shoulders: the soles on the top of them - the hips the rider's own standing height above, upright,
        // facing the way the carrier does
        if(p.Standing) {
            var model = p.StandOn + Vector3.UnitY * 0.04f * c.Size;   // (the shoulder joints: a little under the top of the shoulders)
            var feetUp = d.Pose->Skeleton->ReferencePose[d.Info.Hara].Translation.Y * d.Scale.Y;
            var world = k.At + Vector3.Transform(model * k.Scale, k.Turn) + Vector3.UnitY * feetUp;
            if(float.IsFinite(world.X) && float.IsFinite(world.Y) && float.IsFinite(world.Z)) { p.HipsWorld = world; p.TurnWorld = k.Turn; p.HipsTurn = Quaternion.Normalize(p.ToModel * p.TurnWorld); }
        }
        // sat on the carrier's arm: on that upper arm, as it is now - how far off it, mostly the rider's own seat
        if(p.Seated) {
            var kWide = c.Size * k.Scale.Y;
            var mix = kWide > 0.01f ? Math.Clamp((0.3f * kWide + 0.7f * p.Wide) / kWide, 0.4f, 1.6f) : 1f;
            var model = p.SeatOn + Vector3.Transform(Vector3.Lerp(p.Same.SeatAt, p.Tall.SeatAt, c.T) * c.Size * mix, p.SeatTurn);
            if(float.IsFinite(model.X) && float.IsFinite(model.Y) && float.IsFinite(model.Z)) p.HipsWorld = k.At + Vector3.Transform(model * k.Scale, k.Turn);
        }
    }

    private unsafe void CarrySeatAtPalms(in CarryPair c, in CarryBody d, ref CarryPlacement p) {
        // by where they're held: put so the spots the carrier's hands hold are on those hands - the carrier's part
        // of the way there is the carrier's own body, theirs is their own (whatever the two sizes)
        if((p.HasLeft || p.HasRight) && p.Same.HoldJoint.Length >= 2 && p.Same.HoldAt.Length >= 2 && p.Tall.HoldAt.Length >= 2) {
            var sum = Vector3.Zero;
            var held = 0;
            for(var side = 0; side < 2; side++) {
                // (the spot held: found on their skin if it was, the palm just off it - else the pose's own)
                var holdJoint = p.Fit != null ? p.Fit.Joint[side] : p.Same.HoldJoint[side];
                var holdAt = p.Fit != null ? p.Fit.At[side] + p.Fit.Out[side] * (CarryPalmDeep * p.Unit) : Vector3.Lerp(p.Same.HoldAt[side], p.Tall.HoldAt[side], c.T) * p.Unit;
                if(!(side == 0 ? p.HasLeft : p.HasRight) || holdJoint.Length == 0 || !d.Info.Named.TryGetValue(holdJoint, out var joint) || joint >= d.Count) continue;
                if(!CarryPosedJoint(d.Pose, d.Scratch, d.Info, joint, p.Same, p.Tall, c.T, p.HipsTurn, out var jointFrom, out var jointTurned)) continue;
                var spot = jointFrom + Vector3.Transform(holdAt, jointTurned);
                sum += (side == 0 ? p.PalmLeft : p.PalmRight) - Vector3.Transform(spot * d.Scale, d.Turn);
                held++;
            }
            if(held > 0) {
                var shift = sum / held - p.HipsWorld;
                var most = 0.15f * MathF.Max(p.Wide, 0.3f);   // (never thrown far off the pose's own spot by a hand that's somewhere odd)
                carrySeatMoved = shift.Length();
                if(shift.Length() > most) shift *= most / shift.Length();
                if(float.IsFinite(shift.X) && float.IsFinite(shift.Y) && float.IsFinite(shift.Z)) p.HipsWorld += shift;
            }
        }
    }

    private static void CarryClearance(in CarryPair c, in CarryBody k, in CarryBody d, ref CarryPlacement p) {
        // (their trunk as it'll lie: from the hips to the neck)
        p.NeckWorld = p.HipsWorld;
        p.HasNeck = false;
        if(d.Info.Named.TryGetValue("j_kubi", out var dNeck) && dNeck < d.Count) {
            var spine = ToVector(d.Scratch.Starts[dNeck].Translation) - ToVector(d.Scratch.Starts[d.Info.Hara].Translation);
            var lies = Vector3.Transform(Vector3.Transform(spine, Quaternion.Inverse(d.Scratch.StartDelta[d.Info.Hara])), p.HipsTurn);
            p.NeckWorld = p.HipsWorld + Vector3.Transform(lies * d.Scale, d.Turn);
            p.HasNeck = float.IsFinite(p.NeckWorld.X) && float.IsFinite(p.NeckWorld.Y) && float.IsFinite(p.NeckWorld.Z);
        }
        // never sunk into the carrier: the two trunks kept at least so far apart (a little less than they'd just
        // touch at - the poses rest on each other), the carried one moved straight out of the carrier
        if(p.Trunk && p.HasNeck && CarryData.KeepApart[c.Kind]) {
            CarryNearest(p.TrunkFrom, p.TrunkTo, p.HipsWorld, p.NeckWorld, out var onCarrier, out var onCarried);
            var apart = onCarried - onCarrier;
            var gap = apart.Length();
            var least = 0.75f * (0.12f * c.Size * k.Scale.Y + 0.10f * p.Wide);
            if(gap < least && float.IsFinite(gap)) {
                var away = gap > 0.01f ? apart / gap : SafeNormal(Horizontal(p.HipsWorld - p.TrunkFrom), Vector3.Transform(Vector3.UnitZ, k.Turn));
                var push = away * MathF.Min(least - gap, 0.25f * MathF.Max(p.Wide, 0.3f));
                p.HipsWorld += push;
                p.NeckWorld += push;
            }
        }
    }

    private static void CarryAdjust(in CarryPair c, in CarryBody k, ref CarryPlacement p) {
        if(!c.Drag && c.Fit != null && c.Fit.Kind == c.Kind && c.Fit.Nudge != default) {
            var nudge = Vector3.Transform(c.Fit.Nudge, k.Turn);
            p.HipsWorld += nudge;
            p.NeckWorld += nudge;
        }
        // (turned by the sliders: round their hips, in the carrier's own axes - tipped, turned, rolled)
        if(!c.Drag && c.Fit != null && c.Fit.Kind == c.Kind && c.Fit.Turn != default) {
            const float deg = MathF.PI / 180f;
            var local = Quaternion.CreateFromAxisAngle(Vector3.UnitY, c.Fit.Turn.Y * deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, c.Fit.Turn.X * deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, c.Fit.Turn.Z * deg);
            var spin = Quaternion.Normalize(k.Turn * local * Quaternion.Inverse(k.Turn));
            if(float.IsFinite(spin.W)) {
                p.TurnWorld = Quaternion.Normalize(spin * p.TurnWorld);
                p.HipsTurn = Quaternion.Normalize(p.ToModel * p.TurnWorld);
                p.NeckWorld = p.HipsWorld + Vector3.Transform(p.NeckWorld - p.HipsWorld, spin);
            }
        }
    }

    private DangleRun? CarryLooseLimbs(in CarryPair c, in CarryBody k, in CarryBody d, in CarryPlacement p) {
        var loose = c.Loose ? CarryDangleFor(c.Carried, d.Info, c.Kind, d.Count, d.At, d.Turn, d.Scale) : null;
        if(loose != null) {
            loose.BodyCount = 0;
            loose.Floor = k.At.Y + 0.03f;
            if(p.Trunk) {
                var wide = 0.165f * c.Size * k.Scale.Y;
                loose.Bodies[loose.BodyCount++] = (p.TrunkFrom, p.TrunkTo, wide);
                loose.Bodies[loose.BodyCount++] = (p.TrunkFrom, p.SeatTo, wide);
            }
            // (their own trunk)
            var own = 0.125f * p.Wide;
            if(p.HasNeck && float.IsFinite(own) && own > 0.02f) loose.Bodies[loose.BodyCount++] = (p.HipsWorld, p.NeckWorld, own);
        }
        return loose;
    }

    private unsafe void CarryReachForSkin(in CarryPair c, in CarryBody k, in CarryBody d, in CarryPlacement p) {
        // the holding hands, each reaching for its spot on the other's skin (near the camera - further off, the pose's own arms)
        if(p.Fit != null && p.Posed && (!p.More || p.OtherArm) && !c.Drag && c.Loose) {
            // the carrier's, onto the carried one - as that one lies now
            var toCarrier = Quaternion.Inverse(k.Turn);
            var reached = false;
            for(var side = 0; side < 2; side++) {
                if(p.Fit.Joint[side].Length == 0 || !d.Info.Named.TryGetValue(p.Fit.Joint[side], out var on) || on >= d.Count) continue;
                if(k.Scratch.Kept != null && phones.Side(c.Carrier) == side) continue;   // (the phone's in that hand)
                var skin = d.Scratch.NewAt[on] + Vector3.Transform(p.Fit.At[side] + p.Fit.Out[side] * (CarryPalmDeep * p.Unit), d.Scratch.NewDelta[on]);
                var world = d.At + Vector3.Transform(skin * d.Scale, d.Turn);
                var faces = Vector3.Transform(Vector3.Transform(Vector3.Transform(p.Fit.Out[side], d.Scratch.NewDelta[on]), d.Turn), toCarrier);   // (the skin's facing there, in the carrier's own axes)
                CarryReach(k.Pose, k.Body, k.Scratch.Touched, k.Info, k.Count, side, Vector3.Transform(world - k.At, toCarrier) / k.Scale, faces, c.Weight, side);
                reached = true;
            }
            if(reached) CarryFinish(c.Carrier, k.Pose, k.Body, k.Scratch, k.Count, true);
            // the carried one's, onto the carrier - as the carrier is now, arms moved and all
            for(var side = 0; side < 2; side++) {
                var which = 2 + side;
                if(p.Fit.Joint[which].Length == 0 || !k.Info.Named.TryGetValue(p.Fit.Joint[which], out var on) || on >= k.Count) continue;
                if(d.Scratch.Kept != null && phones.Side(c.Carried) == side) continue;
                if(!Read(k.Pose, on, out var onAt, out var onTurn)) continue;
                var turned = Quaternion.Normalize(onTurn * Quaternion.Inverse(k.Scratch.Rest[on]));
                var skin = onAt + Vector3.Transform(p.Fit.At[which] + p.Fit.Out[which] * (CarryRestDeepOf(c.Kind) * c.Size), turned);
                var world = k.At + Vector3.Transform(skin * k.Scale, k.Turn);
                var faces = Vector3.Transform(Vector3.Transform(Vector3.Transform(p.Fit.Out[which], turned), k.Turn), p.ToModel);
                // (onto the shoulders, a long way from where the pose has the arms - round the back: let to go all that way)
                CarryReach(d.Pose, d.Body, d.Scratch.Touched, d.Info, d.Count, side, Vector3.Transform(world - d.At, p.ToModel) / d.Scale, faces, c.Weight, which, CarryReachMost);
            }
        }
    }

    private DateTime carryFailLogged;
    private void CarryPairFailed(nint carrier, nint carried, Exception ex) {
        if(!LoggingOn || (DateTime.UtcNow - carryFailLogged).TotalSeconds < 10) return;
        carryFailLogged = DateTime.UtcNow;
        Log.Warning($"[carry] a pair skipped this frame ({new OurText(ex.GetType().Name)}: {ex})");
    }

    private readonly HashSet<nint> carryAfterKissSeen = new();
    private readonly HashSet<int> carryAfterKissTouched = new();
    private hkQsTransformf[] carryAfterKissWas = Array.Empty<hkQsTransformf>();

    /// <summary>After a kiss bent either of a carrying two (done after the carry in the frame): each holding hand reaches
    /// again for its spot on the other, as the bodies are now - the carried one's hands left on the air where the
    /// carrier's shoulder had been, the carrier's hand off their body.</summary>
    internal unsafe void HandsAfterKiss(IReadOnlySet<nint> moved, HashSet<nint> changed) {
        carryAfterKissSeen.Clear();
        foreach(var c in scene.Carries) {
            if(c.Weight <= 0.001f || c.Drag || !c.Loose || c.Kind < 0 || c.Kind >= CarryData.Poses.Length || c.Carrier == c.Carried) continue;
            var first = carryAfterKissSeen.Add(c.Carrier);   // (carrying more than one: the hands are the first one's)
            // (one just moved can be carrying the next)
            if(!moved.Contains(c.Carrier) && !moved.Contains(c.Carried) && !changed.Contains(c.Carrier) && !changed.Contains(c.Carried)) continue;
            var fit = c.Fit != null && c.Fit.Kind == c.Kind && CarryData.ByGrab[c.Kind] ? c.Fit : null;
            if(fit == null || !Presence.Has(c.Carrier) || !Presence.Has(c.Carried)) continue;
            if(!Root(c.Carrier, out var kAt, out var kTurn, out var kScale) || !Root(c.Carried, out var cAt, out var cTurn, out var cScale)) continue;
            var kPose = Pose(c.Carrier, out _);
            var dPose = Pose(c.Carried, out _);
            if(kPose == null || dPose == null || kPose->ModelInSync == 0 || dPose->ModelInSync == 0 || kPose->Skeleton == null || dPose->Skeleton == null) continue;
            int kCount = Math.Min(kPose->Skeleton->Bones.Length, kPose->ModelPose.Length), dCount = Math.Min(dPose->Skeleton->Bones.Length, dPose->ModelPose.Length);
            if(kCount <= 0 || dCount <= 0 || kCount > 4096 || dCount > 4096) continue;
            var kInfo = CarrySkeletonOf(kPose, kCount);
            var dInfo = CarrySkeletonOf(dPose, dCount);
            Body kBody = HandBody(c.Carrier), dBody = HandBody(c.Carried);
            var dUnit = dInfo.Hara >= 0 ? dPose->Skeleton->ReferencePose[dInfo.Hara].Translation.Y / CarryData.CarriedHipsHigh : 1f;
            var toCarrier = Quaternion.Inverse(kTurn);
            var toModel = Quaternion.Inverse(cTurn);
            // the carrier's, onto the carried one
            if(first) {
                Snapshot(kPose, kCount);
                for(var side = 0; side < 2; side++) {
                    if(fit.Joint[side].Length == 0 || !dInfo.Named.TryGetValue(fit.Joint[side], out var on) || on >= dCount) continue;
                    if(phones.Side(c.Carrier) == side) continue;   // (the phone's in that hand)
                    if(!Read(dPose, on, out var onAt, out var onTurn)) continue;
                    var turned = Quaternion.Normalize(onTurn * Quaternion.Inverse(RestTransform(dPose, on).Turn));
                    var skin = onAt + Vector3.Transform(fit.At[side] + fit.Out[side] * (CarryPalmDeep * dUnit), turned);
                    var world = cAt + Vector3.Transform(skin * cScale, cTurn);
                    var faces = Vector3.Transform(Vector3.Transform(Vector3.Transform(fit.Out[side], turned), cTurn), toCarrier);
                    CarryReach(kPose, kBody, carryAfterKissTouched, kInfo, kCount, side, Vector3.Transform(world - kAt, toCarrier) / kScale, faces, c.Weight);
                }
                if(CarryAfterKissNote(kPose, kBody, kCount)) changed.Add(c.Carrier);
            }
            // the carried one's, onto the carrier - as the carrier is now
            {
                Snapshot(dPose, dCount);
                for(var side = 0; side < 2; side++) {
                    var which = 2 + side;
                    if(fit.Joint[which].Length == 0 || !kInfo.Named.TryGetValue(fit.Joint[which], out var on) || on >= kCount) continue;
                    if(phones.Side(c.Carried) == side) continue;
                    if(!Read(kPose, on, out var onAt, out var onTurn)) continue;
                    var turned = Quaternion.Normalize(onTurn * Quaternion.Inverse(RestTransform(kPose, on).Turn));
                    var skin = onAt + Vector3.Transform(fit.At[which] + fit.Out[which] * (CarryRestDeepOf(c.Kind) * c.Size), turned);
                    var world = kAt + Vector3.Transform(skin * kScale, kTurn);
                    var faces = Vector3.Transform(Vector3.Transform(Vector3.Transform(fit.Out[which], turned), kTurn), toModel);
                    CarryReach(dPose, dBody, carryAfterKissTouched, dInfo, dCount, side, Vector3.Transform(world - cAt, toModel) / cScale, faces, c.Weight, -1, CarryReachMost);
                }
                if(CarryAfterKissNote(dPose, dBody, dCount)) changed.Add(c.Carried);
            }
        }

        void Snapshot(hkaPose* pose, int count) {
            carryAfterKissTouched.Clear();
            if(carryAfterKissWas.Length < count) carryAfterKissWas = new hkQsTransformf[count];
            for(var i = 0; i < count; i++) { var b = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate); if(b != null) carryAfterKissWas[i] = *b; }
        }
    }

    /// <summary>The arms moved again after the kiss: noted (what the game had stays what it was), and the kiss's note
    /// of these bones taken along, so its pose is measured from here next frame.</summary>
    private unsafe bool CarryAfterKissNote(hkaPose* pose, Body body, int count) {
        if(carryAfterKissTouched.Count == 0) return false;
        foreach(var index in carryAfterKissTouched) {
            if(index < 0 || index >= count) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var basis = body.Last.TryGetValue(index, out var had) && had.Valid && Same(carryAfterKissWas[index], had.Result) ? had.Base : carryAfterKissWas[index];
            body.Last[index] = new Written { Valid = true, Base = basis, Result = *bone };
        }
        return true;
    }

    private const float CarryPalmDeep = 0.018f;   // (how far off the skin the middle of a holding palm sits, metres of the pose's)
    private const float CarryRestDeep = 0.03f;    // (...and of the carried one's hands resting on the carrier: a little more room - they sank in)
    private static float CarryRestDeepOf(int kind) => kind == CarryData.UpsideDown ? 0.055f : CarryRestDeep;   // (upside down, on the carrier's behind: more room still - they pressed in)
    private const float CarryReachMost = 4f;    // (of the arm's length: further than this from where the pose has the hand, a spot isn't reached for)
    private readonly float[] carryReachOff = new float[4];   // (for the log: how far each hand's spot was from where the pose had it - 0, 1 the carrier's, 2, 3 the carried one's)
    private float carrySeatMoved;

    /// <summary>One arm of a body just posed, reaching for a spot on skin (that body's own model axes): bent and swung
    /// till the palm's middle is there, the hand turned so the palm lies on the skin (facing against the skin's own
    /// facing), and the palm put back on the spot. A hand only ever has a little way to go from where the pose has it -
    /// the body's been seated on the hands already: a spot a long way off is a wrong one, and that hand stays as it is.</summary>
    private unsafe void CarryReach(hkaPose* pose, Body body, HashSet<int> touched, CarrySkeleton info, int count, int side, Vector3 palmTo, Vector3 skinOut, float w, int slot = -1, float most = CarryReachMost) {
        var n = SideName[side];
        if(!info.Named.TryGetValue("j_ude_a_" + n, out var upper) || !info.Named.TryGetValue("j_ude_b_" + n, out var fore) || !info.Named.TryGetValue("j_te_" + n, out var hand)) return;
        if(upper >= count || fore >= count || hand >= count) return;
        if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return;
        if(!handPoser().PalmNormal(body, pose, side, out _, out _, out var palmNow)) return;
        var off = palmTo - palmNow;
        if(slot >= 0 && slot < carryReachOff.Length) carryReachOff[slot] = off.Length();
        var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
        if(!float.IsFinite(off.X) || !float.IsFinite(off.Y) || !float.IsFinite(off.Z) || arm < 0.05f || off.Length() > most * arm) return;
        w = Math.Clamp(w, 0f, 1f);
        var goal = palmNow + off * w;
        CarryReachOnce(pose, body, touched, upper, fore, hand, side, goal);
        // the palm turned onto the skin - never round by more than 75 degrees (a facing that far out is a wrong one)
        if(skinOut.LengthSquared() > 0.25f && handPoser().PalmNormal(body, pose, side, out var facing, out _, out _) && Read(pose, hand, out var wristNow, out _)) {
            var onto = -Vector3.Normalize(skinOut);
            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(facing, onto), -1f, 1f));
            const float mostTurn = 75f * MathF.PI / 180;
            if(angle > 0.02f && float.IsFinite(angle)) {
                var turn = Quaternion.Slerp(Quaternion.Identity, FromTo(facing, onto), w * MathF.Min(1f, mostTurn / angle));
                if(float.IsFinite(turn.W) && float.IsFinite(turn.X)) {
                    RotateSubtree(body, pose, hand, wristNow, turn, touched);
                    CarryReachOnce(pose, body, touched, upper, fore, hand, side, goal);   // (...which took the palm's middle off its spot: back onto it)
                }
            }
        }
    }

    /// <summary>The arm as it is now, bent at the elbow and swung from the shoulder so the palm's middle is at a spot.</summary>
    internal unsafe void CarryReachOnce(hkaPose* pose, Body body, HashSet<int> touched, int upper, int fore, int hand, int side, Vector3 palmTo) {
        if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return;
        if(!handPoser().PalmNormal(body, pose, side, out _, out _, out var palmNow)) return;
        var goal = wrist + (palmTo - palmNow);   // (the wrist goes where that puts the palm)
        float upperLong = Vector3.Distance(shoulder, elbow), foreLong = Vector3.Distance(elbow, wrist);
        if(!Ape.Posing.JointLimits.ArmRange(upperLong, foreLong, 0.995f, ElbowFold, out var nearest, out var furthest) || !float.IsFinite(goal.X) || !float.IsFinite(goal.Y) || !float.IsFinite(goal.Z)) return;
        // (a spot out of the arm's reach: the arm straight out at it, as far as it goes)
        ReachInPlane(body, pose, upper, fore, shoulder, elbow, wrist, goal, touched, near: nearest, far: furthest);
    }

    /// <summary>A pose taken from a posed pair (each bone's turn in the model) made into turns this skeleton's joints
    /// take against their parents, as the other poses have them - each bone's change from its own rest, against its
    /// parent's; the fingers against their hand. Once per skeleton.</summary>
    private unsafe CarryData.Pose CarryRawFor(CarryData.Pose p, hkaPose* pose, CarryScratch s, CarrySkeleton info, int count, bool carrier) {
        var raw = carrier ? p.RawCarrier : p.RawCarried;
        if(raw == null) return p;
        var made = carrier ? info.RawCarrier : info.RawCarried;
        if(made.TryGetValue(p, out var known)) return known;
        if(made.Count > 16) made.Clear();
        var parents = pose->Skeleton->ParentIndices;
        var bones = pose->Skeleton->Bones;
        var nan = new Quaternion(float.NaN, float.NaN, float.NaN, float.NaN);
        bool Change(string name, out Quaternion change) {
            change = Quaternion.Identity;
            if(!raw.TryGetValue(name, out var model) || !info.Named.TryGetValue(name, out var i) || i >= count) return false;
            change = Quaternion.Normalize(model * Quaternion.Inverse(s.Rest[i]));
            return float.IsFinite(change.W);
        }
        var old = carrier ? p.Carrier : p.Carried;
        var body = new Quaternion[CarryData.Bones.Length];
        for(var b = 0; b < body.Length; b++) {
            body[b] = nan;
            // (the hips: the whole body's turn, or the carrier's lean - as given)
            if(b == 0) { body[b] = old.Length > 0 ? old[0] : Quaternion.Identity; continue; }
            var name = CarryData.Bones[b];
            // (the body held straight, only some of it as posed - the rest as at rest)
            if(p.RawOnly != null && !p.RawOnly.Any(start => name.StartsWith(start, StringComparison.Ordinal))) { body[b] = Quaternion.Identity; continue; }
            if(!info.Named.TryGetValue(name, out var i) || i >= count || !Change(name, out var own)) continue;
            int parent = parents[i];
            if(parent < 0 || parent >= count) continue;
            // (on the hips: against the hips as they're turned in the pose itself - that's what the hips are given, the
            // body's whole turn or the carrier's lean - not their change from a rest that may not be the pose's own)
            var parentName = bones[parent].Name.String ?? string.Empty;
            Quaternion up;
            if(parentName == "n_hara") { if(!raw.TryGetValue(parentName, out up)) continue; }
            else if(!Change(parentName, out up)) continue;
            var turn = Quaternion.Normalize(Quaternion.Inverse(up) * own);
            if(float.IsFinite(turn.W)) body[b] = turn;
        }
        var hands = new Quaternion[]?[2];
        for(var side = 0; side < 2; side++) {
            if(!Change("j_te_" + SideName[side], out var hand)) continue;
            var fingers = new Quaternion[CarryData.Fingers.Length];
            for(var f = 0; f < fingers.Length; f++)
                fingers[f] = Change(CarryData.Fingers[f] + "_" + SideName[side], out var finger) ? Quaternion.Normalize(Quaternion.Inverse(hand) * finger) : Quaternion.Identity;
            hands[side] = fingers;
        }
        var copy = p.Copy();
        if(carrier) {
            copy.Carrier = body; copy.CarrierFingers = hands;
            // (sat on an arm: where the hips go from that joint, in its own turned axes - as SeatAt has it)
            if(p.SeatJoint.Length > 0 && Change(p.SeatJoint, out var seat)) copy.SeatAt = Vector3.Transform(p.SeatModel, Quaternion.Inverse(seat));
        }
        else { copy.Carried = body; copy.CarriedFingers = hands; }
        return made[p] = copy;
    }

    /// <summary>Where one of the carried one's joints will be once posed (from their hips, their own model axes) and how
    /// it'll be turned from its rest - worked out down the few bones from the hips to it, as CarryApply will pose them.</summary>
    private unsafe bool CarryPosedJoint(hkaPose* pose, CarryScratch s, CarrySkeleton info, int joint, CarryData.Pose same, CarryData.Pose tall, float t, Quaternion hipsTurn,
        out Vector3 from, out Quaternion turned) {
        from = default; turned = Quaternion.Identity;
        var parents = pose->Skeleton->ParentIndices;
        Span<int> chain = stackalloc int[16];
        var length = 0;
        for(var i = joint; i != info.Hara; i = parents[i]) {
            if(i < 0 || length >= chain.Length) return false;   // (not under the hips, or too deep)
            chain[length++] = i;
        }
        var delta = hipsTurn;
        var at = Vector3.Zero;
        for(var n = length - 1; n >= 0; n--) {
            var bone = chain[n];
            int parent = parents[bone];
            var was = Quaternion.Normalize(Quaternion.Inverse(s.StartDelta[parent]) * s.StartDelta[bone]);
            var own = info.Data[bone];
            var to = own >= 0 && own < same.Carried.Length && own < tall.Carried.Length && !float.IsNaN(same.Carried[own].W) && !float.IsNaN(tall.Carried[own].W)
                ? Quaternion.Slerp(same.Carried[own], tall.Carried[own], t) : info.Rest[bone] ? Quaternion.Identity : was;
            var off = Vector3.Transform(ToVector(s.Starts[bone].Translation) - ToVector(s.Starts[parent].Translation), Quaternion.Inverse(s.StartTurn[parent]));
            at += Vector3.Transform(off, Quaternion.Normalize(delta * s.Rest[parent]));
            delta = Quaternion.Normalize(delta * to);
        }
        from = at;
        turned = delta;
        return float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z) && float.IsFinite(delta.W);
    }

    /// <summary>The nearest two points of two straight pieces (each from its first point to its second).</summary>
    private static void CarryNearest(Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1, out Vector3 onA, out Vector3 onB) {
        Vector3 u = a1 - a0, v = b1 - b0, w = a0 - b0;
        float uu = Vector3.Dot(u, u), uv = Vector3.Dot(u, v), vv = Vector3.Dot(v, v), uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
        var den = uu * vv - uv * uv;
        var s = den > 1e-8f ? Math.Clamp((uv * vw - vv * uw) / den, 0f, 1f) : 0f;
        var r = vv > 1e-8f ? Math.Clamp((uv * s + vw) / vv, 0f, 1f) : 0f;
        s = uu > 1e-8f ? Math.Clamp((uv * r - uw) / uu, 0f, 1f) : 0f;
        onA = a0 + u * s;
        onB = b0 + v * r;
    }

    /// <summary>Dragged: the carried one's hands kept on the carrier's leg as it moves - each arm bent and swung (elbow,
    /// then shoulder) till its palm is at its place by the ankle / the calf, as the pose has it against that joint.</summary>
    private unsafe void CarryGrip(nint carrier, Vector3 kAt, Quaternion kTurn, Vector3 kScale, float kSize, hkaPose* pose, Body body, CarryScratch s, CarrySkeleton info, int count,
        Vector3 cAt, Quaternion cTurn, Vector3 cScale, CarryData.Pose same, CarryData.Pose tall, float t, float w) {
        if(same.GripJoint.Length < 2 || same.GripAt.Length < 2 || tall.GripAt.Length < 2) return;
        var kPose = Pose(carrier, out _);
        if(kPose == null || kPose->ModelInSync == 0 || kPose->Skeleton == null) return;
        var kBody = HandBody(carrier);
        var toModel = Quaternion.Inverse(cTurn);
        for(var side = 0; side < 2; side++) {
            var joint = BoneIndex(kBody, kPose, same.GripJoint[side]);
            if(joint < 0 || !Read(kPose, joint, out var jointAt, out var jointTurn)) continue;
            // (that joint's turn from its rest: the axes the palm's place was measured in)
            var turned = Quaternion.Normalize(jointTurn * Quaternion.Inverse(RestTransform(kPose, joint).Turn));
            var palmFrom = Vector3.Lerp(same.GripAt[side], tall.GripAt[side], t) * kSize;
            var palmWorld = kAt + Vector3.Transform((jointAt + Vector3.Transform(palmFrom, turned)) * kScale, kTurn);
            var palmTo = Vector3.Transform(palmWorld - cAt, toModel) / cScale;
            var n = SideName[side];
            if(!info.Named.TryGetValue("j_ude_a_" + n, out var upper) || !info.Named.TryGetValue("j_ude_b_" + n, out var fore) ||
               !info.Named.TryGetValue("j_te_" + n, out var hand) || !info.Named.TryGetValue("j_naka_a_" + n, out var knuckle)) continue;
            if(upper >= count || fore >= count || hand >= count || knuckle >= count) continue;
            Vector3 shoulder = s.NewAt[upper], elbow = s.NewAt[fore], wrist = s.NewAt[hand];
            // (the palm: 0.6 of the way from the wrist to the middle finger's knuckle - the wrist goes where that puts the palm)
            var palmNow = wrist + (s.NewAt[knuckle] - wrist) * 0.6f;
            var goal = Vector3.Lerp(wrist, palmTo - (palmNow - wrist), Math.Clamp(w, 0f, 1f));
            float upperLong = Vector3.Distance(shoulder, elbow), foreLong = Vector3.Distance(elbow, wrist);
            if(!Ape.Posing.JointLimits.ArmRange(upperLong, foreLong, 0.995f, ElbowFold, out var nearest, out var furthest) || !float.IsFinite(goal.X) || !float.IsFinite(goal.Y) || !float.IsFinite(goal.Z)) continue;
            // the elbow bent as far as the distance takes, then the whole arm swung from the shoulder, so the wrist is there
            ReachInPlane(body, pose, upper, fore, shoulder, elbow, wrist, goal, s.Touched, near: nearest, far: furthest);
        }
    }

    /// <summary>A body about to be posed: every bone back as the game has it (not as we left it last frame), and each
    /// one's turn from its rest worked out.</summary>
    private unsafe bool CarryPrepare(nint actor, CarryScratch s, out hkaPose* pose, out Body body, out int count, out CarrySkeleton info, bool again = false, int keepSide = -1, bool carrier = false) {
        body = null!; count = 0; info = null!;
        s.Kept = null; s.KeptHand = -1;
        pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
        body = HandBody(actor);
        BoneIndex(body, pose, "j_kao");   // (first: a new skeleton forgets what was written on the old one)
        count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(count <= 0 || count > 4096) return false;
        s.Ensure(count);
        s.Before.Clear();
        s.Touched.Clear();
        // (the carrier's hips and legs - never posed by the carry: as they are, not put back to what something else
        // posed them from - that, every other frame, moved the hips under the legs and shook them)
        var ownLegs = carrier ? CarrySkeletonOf(pose, count) : null;
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            // (posed once already this frame - carried, and now carrying: from that pose, as it is)
            s.Was[i] = *bone;
            var leftAlone = ownLegs != null && i < ownLegs.Upper.Length && !ownLegs.Upper[i] && i != ownLegs.Kosi;
            s.Starts[i] = again || leftAlone ? *bone : StartOf(body, i, *bone);
            *bone = s.Starts[i];
            // (what the game had - posed once already: still that, not the first pose. The face's and hair's skeletons are
            // moved from there to where the bone ends up; from the first pose, they were left behind by it)
            s.Before[i] = again && body.Last.TryGetValue(i, out var had) && had.Valid ? had.Base : s.Starts[i];
        }
        info = CarrySkeletonOf(pose, count);
        // (a phone in a hand: that arm, and the head turned to look at it, stay as the phone has them - found so, left so)
        if(keepSide is 0 or 1 && info.Named.TryGetValue("j_te_" + SideName[keepSide], out var keptHand) && keptHand < count) {
            var arm = info.PhoneKeep[keepSide];
            if(arm == null || arm.Length != count) {
                arm = (bool[])CarryArmOf(pose, info, keepSide, count).Clone();
                // (the neck, the head - and all that's on them: the ears, whatever else hangs there)
                var above = pose->Skeleton->ParentIndices;
                for(var i = 0; i < count; i++) { int up = above[i]; if(info.Head[i] || (up >= 0 && up < i && arm[up] && !CarryArmOf(pose, info, keepSide, count)[up])) arm[i] = true; }
                info.PhoneKeep[keepSide] = arm;
            }
            for(var i = 0; i < count; i++) {
                if(!arm[i]) continue;
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                s.Starts[i] = s.Was[i];
                *bone = s.Was[i];
            }
            s.Kept = arm;
            s.KeptHand = keptHand;
        }
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        for(var i = 0; i < count; i++) {
            int parent = parents[i];
            var local = reference[i].Rotation;
            var localTurn = Quaternion.Normalize(new Quaternion(local.X, local.Y, local.Z, local.W));
            s.Rest[i] = parent >= 0 && parent < i ? Quaternion.Normalize(s.Rest[parent] * localTurn) : localTurn;
            var start = s.Starts[i].Rotation;
            s.StartTurn[i] = Quaternion.Normalize(new Quaternion(start.X, start.Y, start.Z, start.W));
            s.StartDelta[i] = Quaternion.Normalize(s.StartTurn[i] * Quaternion.Inverse(s.Rest[i]));
        }
        return true;
    }

    /// <summary>The pose put on: each bone's turn against its parent from what the animation has to the pose's, the
    /// bones kept as far from their parents as they were. The carrier: from the spine up only. The carried: all of
    /// it, the hips put where they hang on the carrier.</summary>
    private unsafe void CarryApply(hkaPose* pose, CarryScratch s, CarrySkeleton info, int count, bool carrier, CarryData.Pose same, CarryData.Pose tall, float t, float w,
        Vector3 hipsAt, Quaternion hipsTurn, DangleRun? dangle = null, bool measureOnly = false, bool[]? free = null, bool[]? only = null) {
        var parents = pose->Skeleton->ParentIndices;
        var data0 = carrier ? same.Carrier : same.Carried;
        var data1 = carrier ? tall.Carrier : tall.Carried;
        var fingers0 = carrier ? same.CarrierFingers : same.CarriedFingers;
        var fingers1 = carrier ? tall.CarrierFingers : tall.CarriedFingers;
        var lean = Quaternion.Slerp(same.CarrierHips, tall.CarrierHips, t);
        s.PureOk = carrier && info.Hara >= 0 && info.Chest >= 0;
        for(var i = 0; i < count; i++) {
            int parent = parents[i];
            var startAt = ToVector(s.Starts[i].Translation);
            s.NewDelta[i] = s.StartDelta[i]; s.NewTurn[i] = s.StartTurn[i]; s.NewAt[i] = startAt;
            if(parent < 0 || parent >= i || !float.IsFinite(s.StartTurn[i].W)) continue;
            // (the carrier's hips and spine as the pose alone has them, standing still: what the carried one's place
            // was measured against - each bone as far from its parent as it is now)
            if(carrier && info.Chain[i]) {
                if(i == info.Hara) { s.PureDelta[i] = lean; s.PureAt[i] = startAt; }
                else if(info.Chain[parent]) {
                    var own = info.Data[i];
                    // (a spine joint the pose leaves to the game - NaN: as it stands, not bent)
                    var poseTurn = info.Spine[i] && own >= 0 && own < data0.Length && own < data1.Length && !float.IsNaN(data0[own].W) && !float.IsNaN(data1[own].W) ? Quaternion.Slerp(data0[own], data1[own], t) : Quaternion.Identity;
                    s.PureDelta[i] = Quaternion.Normalize(s.PureDelta[parent] * poseTurn);
                    var along = Vector3.Transform(startAt - ToVector(s.Starts[parent].Translation), Quaternion.Inverse(s.StartTurn[parent]));
                    s.PureAt[i] = s.PureAt[parent] + Vector3.Transform(along, Quaternion.Normalize(s.PureDelta[parent] * s.Rest[parent]));
                } else s.PureOk = false;
            }
            // (the carrier's tail: the game's alone - posed against a carried body the game animates itself, it shook)
            if(carrier && i < info.Tail.Length && info.Tail[i]) continue;
            if(measureOnly && !(only != null && i < only.Length && only[i])) continue;   // (posed already: only where things are - but for the one arm that's still to hold someone)
            // (the arm with the phone: as it is against what it hangs on - carried along, nothing more)
            if(s.Kept != null && i < s.Kept.Length && s.Kept[i]) {
                var keptDelta = Quaternion.Normalize(s.NewDelta[parent] * Quaternion.Normalize(Quaternion.Inverse(s.StartDelta[parent]) * s.StartDelta[i]));
                var keptTurn = Quaternion.Normalize(keptDelta * s.Rest[i]);
                var keptAt = s.NewAt[parent] + Vector3.Transform(Vector3.Transform(startAt - ToVector(s.Starts[parent].Translation), Quaternion.Inverse(s.StartTurn[parent])), s.NewTurn[parent]);
                if(!float.IsFinite(keptTurn.W) || !float.IsFinite(keptAt.X) || !float.IsFinite(keptAt.Y) || !float.IsFinite(keptAt.Z)) continue;
                s.NewDelta[i] = keptDelta; s.NewTurn[i] = keptTurn; s.NewAt[i] = keptAt;
                var keptBone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(keptBone == null) continue;
                keptBone->Translation.X = keptAt.X; keptBone->Translation.Y = keptAt.Y; keptBone->Translation.Z = keptAt.Z;
                keptBone->Rotation.X = keptTurn.X; keptBone->Rotation.Y = keptTurn.Y; keptBone->Rotation.Z = keptTurn.Z; keptBone->Rotation.W = keptTurn.W;
                s.Touched.Add(i);
                continue;
            }
            if(carrier && !info.Upper[i]) {
                // (the hips: left as they walk - but what hangs on them above leans as the pose's hips do)
                if(i == info.Kosi) {
                    s.NewDelta[i] = Quaternion.Normalize(Quaternion.Slerp(s.StartDelta[i], s.StartDelta[i] * lean, w));
                    s.NewTurn[i] = Quaternion.Normalize(s.NewDelta[i] * s.Rest[i]);
                }
                continue;
            }
            var from = Quaternion.Normalize(Quaternion.Inverse(s.StartDelta[parent]) * s.StartDelta[i]);
            var at = info.Data[i];
            Quaternion to;
            // (a joint the pose says nothing of - NaN: left as the game has it)
            var left = free != null && i < free.Length && free[i];   // (left to the game: as animated against its parent - a look at a target still turns the head)
            if(left) to = from;
            else if(at >= 0 && at < data0.Length && at < data1.Length && !(carrier && info.Head[i]) && !float.IsNaN(data0[at].W) && !float.IsNaN(data1[at].W)) {
                to = Quaternion.Slerp(data0[at], data1[at], t);
                // (the carrier's spine: still moving as it's animated - breathing, the sway of a walk - the pose's lean on top)
                if(carrier && info.Spine[i]) to = Quaternion.Normalize(from * to);
            }
            // (NaN in the pose: the game's, as animated - not the rest pose the joints the poses don't list go to)
            else if(at >= 0 && at < data0.Length && float.IsNaN(data0[at].W)) to = from;
            else to = info.Rest[i] && info.Finger[i] < 0 ? Quaternion.Identity : from;
            var delta = Quaternion.Normalize(s.NewDelta[parent] * Quaternion.Slerp(from, to, w));
            // (the fingers of a hand that holds on: as the pose has them against that hand)
            var finger = info.Finger[i];
            int hand = info.Hand[i], side = info.Side[i];
            if(finger >= 0 && hand >= 0 && hand < i && side < 2 && side < fingers0.Length && fingers0[side] is { } f0 && finger < f0.Length) {
                var f1 = side < fingers1.Length && fingers1[side] is { } other && finger < other.Length ? other : f0;
                var held = Quaternion.Normalize(s.NewDelta[hand] * Quaternion.Slerp(f0[finger], f1[finger], t));
                delta = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Normalize(s.NewDelta[parent] * from), held, w));
            }
            var hips = !carrier && i == info.Hara;
            if(hips) delta = Quaternion.Normalize(Quaternion.Slerp(s.StartDelta[i], hipsTurn, w));
            var turn = Quaternion.Normalize(delta * s.Rest[i]);
            // (its place: as far from its parent as it was - the body's own lengths - turned with the parent)
            var off = Vector3.Transform(startAt - ToVector(s.Starts[parent].Translation), Quaternion.Inverse(s.StartTurn[parent]));
            var newAt = hips ? Vector3.Lerp(startAt, hipsAt, w) : s.NewAt[parent] + Vector3.Transform(off, s.NewTurn[parent]);
            // (hanging loose: swung off the pose to where its weight has got to)
            var slot = dangle != null && i < dangle.Slot.Length ? dangle.Slot[i] : -1;
            if(dangle != null && slot >= 0 && slot < dangle.Parts.Length && slot < dangle.Bones.Length) {
                var tip = dangle.Bones[slot].Tip;
                var posed = Vector3.Transform(Vector3.Transform(ToVector(s.Starts[tip].Translation) - startAt, Quaternion.Inverse(s.StartTurn[i])), turn);
                var pivot = dangle.RootAt + Vector3.Transform(newAt * dangle.RootScale, dangle.RootTurn);
                var goal = dangle.RootAt + Vector3.Transform((newAt + posed) * dangle.RootScale, dangle.RootTurn);
                var length = Vector3.Distance(pivot, goal);
                if(length > 0.02f && float.IsFinite(length)) {
                    var spec = CarryDangles[dangle.Kind][slot];
                    var hangs = DangleStep(ref dangle.Parts[slot], spec, pivot, goal, length, dangle.Dt, dangle);
                    var swung = Vector3.Transform(hangs - pivot, Quaternion.Inverse(dangle.RootTurn));
                    if(swung.LengthSquared() > 1e-8f && posed.LengthSquared() > 1e-8f) {
                        var cos = Math.Clamp(Vector3.Dot(Vector3.Normalize(posed), Vector3.Normalize(swung)), -1f, 1f);
                        var angle = MathF.Acos(cos);
                        var most = spec.Most * MathF.PI / 180;
                        if(angle > 0.002f && float.IsFinite(angle)) {
                            var swing = Quaternion.Slerp(Quaternion.Identity, FromTo(posed, swung), Math.Clamp(w, 0f, 1f) * MathF.Min(1f, most / angle));
                            if(float.IsFinite(swing.W) && float.IsFinite(swing.X)) {
                                delta = Quaternion.Normalize(swing * delta);
                                turn = Quaternion.Normalize(swing * turn);
                            }
                        }
                    }
                }
            }
            if(!float.IsFinite(turn.W) || !float.IsFinite(turn.X) || !float.IsFinite(newAt.X) || !float.IsFinite(newAt.Y) || !float.IsFinite(newAt.Z)) continue;
            s.NewDelta[i] = delta; s.NewTurn[i] = turn; s.NewAt[i] = newAt;
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            bone->Translation.X = newAt.X; bone->Translation.Y = newAt.Y; bone->Translation.Z = newAt.Z;
            bone->Rotation.X = turn.X; bone->Rotation.Y = turn.Y; bone->Rotation.Z = turn.Z; bone->Rotation.W = turn.W;
            s.Touched.Add(i);
        }
    }

    private unsafe void CarryFinish(nint actor, hkaPose* pose, Body body, CarryScratch s, int count, bool again = false) {
        foreach(var index in s.Touched) {
            if(index < 0 || index >= count) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            // (what the game had: on a second pose in one frame, the first one's - not that first pose)
            // (the arm with the phone, found as it was: posed before - what was under that)
            var kept = s.Kept != null && index < s.Kept.Length && s.Kept[index];
            var basis = again && body.Last.TryGetValue(index, out var first) && first.Valid ? first.Base : kept ? StartOf(body, index, s.Was[index]) : s.Starts[index];
            body.Last[index] = new Written { Valid = true, Base = basis, Result = *bone };
        }
        phones.NoteLowered(actor, s.Touched);   // (the phone goes in the hand after: PhoneCarry.cs)
        // (the face's, the hair's, a hat's skeleton: carried along with the bone each hangs on)
        MoveHungSkeletons(actor, pose, s.Before);
    }
}

internal sealed partial class Rig {
    internal CarrySkeleton? Carry;
}
