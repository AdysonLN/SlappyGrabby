using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Which way of holding hands a pair of characters is in (HoldPoseData.cs), and where each hand goes for it.
// Each player has a step count (/slappy cpose while a hand is held - back to nothing once no hand is); a pair's way
// is the two counts together, so either of them can change it and everyone works out the same one.
public sealed partial class Plugin {
    private int holdPoseStep;

    private double holdPoseAt;   // (old: one way for everyone - kept for pairs on older versions)
    // the way you hold each one's hand: your pick for them (step, when) - each hand its own; the last one picked,
    // yours or theirs, is the one
    private readonly Dictionary<nint, (int Step, double At)> myHoldPoses = new();

    private int HoldStepOf(nint actor) {
        if(SelfActor() is { } self && self.Address == actor) return holdPoseStep;
        return RemoteFor(actor)?.HoldPoseStep ?? 0;   // (a pair - or their copy)
    }

    /// <summary>What <paramref name="a"/> picked for holding <paramref name="b"/>'s hand (At 0: nothing picked).</summary>
    private (int Step, double At) HoldPickOf(nint a, nint b) {
        if(Client.IsGPosing) { a = GposeOriginalOf(a); b = GposeOriginalOf(b); }
        if(Objects.LocalPlayer is { } meReal && a == meReal.Address) a = SelfActor()?.Address ?? a;
        var realB = PairOfCopy(b) is var rb and not 0 ? rb : b;
        if(SelfActor() is { } self && (self.Address == a || PairOfCopy(a) == self.Address))
            return myHoldPoses.TryGetValue(realB, out var mine) ? mine : (holdPoseStep, 0);
        var realA = PairOfCopy(a) is var ra and not 0 ? ra : a;
        if(RemoteFor(realA) is { } remote) {
            if(remote.HoldPoses != null && IdentOf(realB) is { Length: > 0 } ident && remote.HoldPoses.TryGetValue(ident, out var theirs)) return theirs;
            return (remote.HoldPoseStep, remote.HoldPoseAt);
        }
        return (0, 0);
    }

    /// <summary>The way these two hold hands: an index into HoldKinds, or -1 for the plain one. Whoever picked last has
    /// it; nobody picked yet: the two counts together.</summary>
    private int HoldKindFor(nint a, nint b, bool facing) {
        var list = facing ? FaceKinds : SideKinds;
        var (stepA, atA) = HoldPickOf(a, b);
        var (stepB, atB) = HoldPickOf(b, a);
        var step = atA <= 0 && atB <= 0 ? stepA + stepB : atA >= atB ? stepA : stepB;
        return list[((step % list.Length) + list.Length) % list.Length];
    }

    private void PickHoldStep(nint partner, int step) {
        var real = PairOfCopy(partner) is var r and not 0 ? r : partner;
        if(myHoldPoses.Count > 16) myHoldPoses.Clear();
        myHoldPoses[real] = (step, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
    }

    private string HoldPosesState() {
        if(myHoldPoses.Count == 0) return string.Empty;
        var text = new System.Text.StringBuilder();
        foreach(var (who, pick) in myHoldPoses) {
            if(IdentOf(who) is not { Length: > 0 } ident) continue;
            text.Append(text.Length == 0 ? "" : ",").Append(FormattableString.Invariant($"\"{ident}\":[{pick.Step},{pick.At:0.###}]"));
        }
        return text.Length == 0 ? string.Empty : ",\"hpp\":{" + text + "}";
    }

    private static void ReceiveHoldPoses(RemotePlayer remote, System.Text.Json.JsonElement d) {
        remote.HoldPoses = null;
        if(!d.TryGetProperty("hpp", out var all) || all.ValueKind != System.Text.Json.JsonValueKind.Object) return;
        var got = new Dictionary<string, (int, double)>();
        foreach(var one in all.EnumerateObject()) {
            if(got.Count >= 8 || one.Name.Length is 0 or > 96 || one.Value.ValueKind != System.Text.Json.JsonValueKind.Array || one.Value.GetArrayLength() != 2) continue;
            if(!one.Value[0].TryGetInt32(out var step) || !one.Value[1].TryGetDouble(out var at) || !double.IsFinite(at)) continue;
            got[one.Name] = (Math.Clamp(step, 0, 1000), at);
        }
        remote.HoldPoses = got;
    }

    /// <summary>These two hold each other with an arm round (a hand on the other's body), not hand in hand.</summary>
    private bool HoldKindExact(nint a, nint b, bool facing) => HoldKindFor(a, b, facing) is var kind && kind >= 0 && HoldKinds[kind].Exact;
    private bool HoldKindOnBody(nint a, nint b) => HoldKindFor(a, b, false) is var kind && kind >= 0 && HoldKinds[kind].OnBody;

    /// <summary>The one whose hand you hold, or who holds yours (0: nobody).</summary>
    private nint HandPartner() {
        if(SelfActor() is not { } self) return 0;
        foreach(var h in hands)
            if(h is { Releasing: false, Leash: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor != self.Address) return h.Actor;
        foreach(var p in parkedHands) if(p != null && p.Actor != self.Address) return p.Actor;
        foreach(var remote in remotes.Values) if(remote.Owner != 0 && HoldsMyHandOnly(remote, self.Address)) return remote.Owner;
        return 0;
    }

    /// <summary>(Every frame.) No hand held any more: the next one starts from the first way again.</summary>
    private void HoldPoseTick() {
        if((holdPoseStep != 0 || holdPoseAt > 0) && HandPartner() == 0) { holdPoseStep = 0; holdPoseAt = 0; }
        // (a pick for someone whose hand you don't hold any more: gone - the next time starts from the first way)
        if(myHoldPoses.Count > 0) {
            List<nint>? gone = null;
            foreach(var who in myHoldPoses.Keys) if(HoldSideOf(who) < 0) (gone ??= new()).Add(who);
            if(gone != null) foreach(var who in gone) myHoldPoses.Remove(who);
        }
    }

    /// <summary>/slappy cpose with a hand held: the next way of holding it. False: no hand held.</summary>
    private bool NextHoldPose() => HandPartner() is var partner and not 0 && NextHoldPose(partner);

    /// <summary>The next way of holding this one's hand (the window: a click on their name).</summary>
    private bool NextHoldPose(nint partner) {
        if(SelfActor() is not { } self || partner == 0) return false;
        var facing = FacingPair(self.Address, partner);
        // (hand in hand's ways, then both hands, then back round: the last of a list goes on to the other)
        var list = facing ? FaceKinds : SideKinds;
        var at = Array.IndexOf(list, HoldKindFor(self.Address, partner, facing));
        // (both hands: only with your other hand free - else straight round to the first way)
        var bothFree = MyHandOn(partner) is var on and >= 0 && (HoldSlotOf(1 - on) is var otherHand && (otherHand == 0 || otherHand == partner));
        if(at == list.Length - 1 && MyHandOn(partner) >= 0 && (facing || bothFree)) {
            if(!facing) { if(SetBothHands(partner, true)) { SetHoldPose(partner, 0, true); Say("[Slappy & Grabby] holding hands: both hands."); } return true; }
            if(SetBothHands(partner, false)) { SetHoldPose(partner, 0, false); Say($"[Slappy & Grabby] holding hands: {HoldName(SideKinds[0], false).ToLowerInvariant()}."); }
            return true;
        }
        if(list.Length < 2) { Say("[Slappy & Grabby] holding both hands: there's only the one way for now."); return true; }
        PickHoldStep(partner, (at + 1) % list.Length);
        var kind = HoldKindFor(self.Address, partner, facing);
        var name = kind >= 0 ? HoldKinds[kind].Name : facing ? "both hands held, the plain way" : "hand in hand";
        Say($"[Slappy & Grabby] holding hands: {name}.");
        Log.Warning($"[hands] hold pose: {name}");
        return true;
    }

    /// <summary>As HandMeet, for one of the further ways: where this one's palm goes, its facing, its fingers' way
    /// (world) and every finger joint. The same answer for both characters, either way round.</summary>
    private unsafe bool PoseMeet(int kindIndex, nint me, int mySide, nint other, int otherSide, out Vector3 palm, out Vector3 face, out Vector3 fingers, out bool lead, out (string Joint, Quaternion K)[] shape, out Vector3? elbow) {
        palm = face = fingers = default;
        lead = false;
        elbow = null;
        shape = Array.Empty<(string, Quaternion)>();
        if(kindIndex < 0 || kindIndex >= HoldKinds.Length) return false;
        if(!ShoulderNow(me, mySide, out var myShoulder, out var myArm, out var myForward) ||
           !ShoulderNow(other, otherSide, out var otherShoulder, out var otherArm, out var otherForward)) return false;
        lead = LeadOf(HoldKinds[kindIndex], me, myArm, other, otherArm);
        var (shoulderA, armA, forwardA, leaderSide) = lead ? (myShoulder, myArm, myForward, mySide) : (otherShoulder, otherArm, otherForward, otherSide);
        var (shoulderB, armB) = lead ? (otherShoulder, otherArm) : (myShoulder, myArm);
        var kind = HoldKinds[kindIndex];
        if(kind.OnBody) return BodyMeet(kindIndex, lead, me, mySide, other, shoulderA, shoulderB, armA, armB, forwardA, leaderSide, out palm, out face, out fingers, out shape, out elbow);
        // the hand it was solved for: the leader's own (both hands: one each) - else the other one's, mirrored
        var entry = 0;
        for(var i = 0; i < kind.Same.Length; i++) if(kind.Same[i].ASide == leaderSide) entry = i;
        HoldHand same = kind.Same[entry], tall = kind.Tall[Math.Min(entry, kind.Tall.Length - 1)];
        var t = Math.Clamp((armB / MathF.Max(armA, 0.01f) - 1) / 0.3f, 0, 1);
        var x = shoulderB - shoulderA;
        x.Y = 0;
        var apart = x.Length();
        var mirrored = leaderSide == 0;
        if(apart > 0.05f) x /= apart;
        else x = SafeNormal(Vector3.Cross(forwardA, Vector3.UnitY) * (mirrored ? -1 : 1), Vector3.UnitX);
        var forward = SafeNormal(Vector3.Cross(Vector3.UnitY, x) * (mirrored ? -1 : 1), Vector3.UnitZ);
        var arm = (armA + armB) / 2;
        float F(float a, float b) => a + (b - a) * t;
        var meet = shoulderA + x * apart * F(same.Along, tall.Along);
        meet.Y = ((shoulderA.Y - F(same.BelowA, tall.BelowA) * armA) + (shoulderB.Y - F(same.BelowB, tall.BelowB) * armB)) / 2;
        meet += forward * F(same.Forward, tall.Forward) * arm;
        // (further apart than it was solved at: as little nearer each as it takes for both arms to reach)
        float reachA = armA * 0.96f, reachB = armB * 0.96f;
        var between = shoulderB - shoulderA;
        if(between.Length() >= reachA + reachB) meet = shoulderA + between * (reachA / (reachA + reachB));
        else
            for(var i = 0; i < 12; i++) {
                var fromA = meet - shoulderA;
                if(fromA.Length() > reachA) meet = shoulderA + fromA * (reachA / fromA.Length());
                var fromB = meet - shoulderB;
                if(fromB.Length() > reachB) meet = shoulderB + fromB * (reachB / fromB.Length());
                if(Vector3.Distance(meet, shoulderA) <= reachA * 1.001f && Vector3.Distance(meet, shoulderB) <= reachB * 1.001f) break;
            }
        Vector3 Pair(Vector3 a, Vector3 b) { var v = Vector3.Lerp(a, b, t); return x * v.X + Vector3.UnitY * v.Y - forward * v.Z; }
        if(lead) {
            palm = meet + Pair(same.APalm, tall.APalm) * arm;
            face = SafeNormal(Pair(same.AFace, tall.AFace), forward);
            fingers = SafeNormal(Pair(same.AFingers, tall.AFingers), -Vector3.UnitY);
        } else {
            palm = meet + Pair(same.BPalm, tall.BPalm) * arm;
            face = SafeNormal(Pair(same.BFace, tall.BFace), -forward);
            fingers = SafeNormal(Pair(same.BFingers, tall.BFingers), -Vector3.UnitY);
        }
        shape = HoldShapeOf(kindIndex, entry, lead, mySide, t);
        return true;
    }

    /// <summary>On the body: this one's hand on the other's body (the smaller one's round the other's waist, the
    /// other's over the smaller one's shoulders) - by the other's joint, in the other's own axes and arm lengths.</summary>
    private unsafe bool BodyMeet(int kindIndex, bool lead, nint me, int mySide, nint other, Vector3 shoulderA, Vector3 shoulderB, float armA, float armB, Vector3 forwardA, int leaderSide,
        out Vector3 palm, out Vector3 face, out Vector3 fingers, out (string Joint, Quaternion K)[] shape, out Vector3? elbow) {
        palm = face = fingers = default;
        elbow = null;
        shape = Array.Empty<(string, Quaternion)>();
        var kind = HoldKinds[kindIndex];
        // (both hands - face to face: an entry for each, by which hand it is; one hand: solved for the right, mirrored for the left)
        var entry = 0;
        if(kind.Same.Length > 1)
            for(var i = 0; i < kind.Same.Length; i++) if((lead ? kind.Same[i].ASide : kind.Same[i].BSide) == mySide) entry = i;
        HoldHand same = kind.Same[entry], tall = kind.Tall[Math.Min(entry, kind.Tall.Length - 1)];
        var t = Math.Clamp((armB / MathF.Max(armA, 0.01f) - 1) / 0.3f, 0, 1);
        var flip = kind.Same.Length == 1 && leaderSide == 0;   // (solved with the smaller one's right hand, the other on its right: the other way round, all of it mirrored)
        var mirrored = kind.Same.Length == 1 ? leaderSide == 0 : same.ASide == 0;   // (the pair's frame as it was solved in)
        var joint = lead ? same.AOnJoint : same.BOnJoint;
        if(flip) joint = joint.EndsWith("_l") ? joint[..^1] + "r" : joint.EndsWith("_r") ? joint[..^1] + "l" : joint;
        // (B's own: its hand by a joint of its own - left hanging at its side)
        var on = !lead && same.BOwn ? me : other;
        var pose = Pose(on, out _);
        if(pose == null || !Root(on, out var at, out var turn, out var scale)) return false;
        var jointBone = BoneIndex(BodyFor(on), pose, joint);
        if(!Read(pose, jointBone, out var jointAt, out _)) return false;
        // (Exact: kept on the part as it moves - in that joint's own turned axes, not the body's; an arm's joint by the
        // chest's turn - the arm's posed by its own hold, and following it, each one's hands chased the other's)
        var turnBone = joint.StartsWith("j_ude_") || joint.StartsWith("j_sako_") || joint.StartsWith("j_te_") ? BoneIndex(BodyFor(on), pose, "j_sebo_c") : jointBone;
        var partTurn = Quaternion.Identity;
        if(kind.Exact && Read(pose, turnBone, out _, out var jointTurn)) partTurn = Quaternion.Normalize(jointTurn * Quaternion.Inverse(RestTurn(pose, turnBone)));
        var from = Vector3.Lerp(lead ? same.APalm : same.BPalm, lead ? tall.APalm : tall.BPalm, t);
        if(flip) from.X = -from.X;   // (model +X: a character's left)
        palm = at + Vector3.Transform(jointAt * scale, turn) + Vector3.Transform(Vector3.Transform(from * (lead || same.BOwn ? armB : armA), partTurn), turn);
        if(kind.Exact) {
            Vector3 OnPart(Vector3 a, Vector3 b) { var v = Vector3.Lerp(a, b, t); if(flip) v.X = -v.X; return Vector3.Transform(Vector3.Transform(v, partTurn), turn); }
            face = SafeNormal(lead ? OnPart(same.AFace, tall.AFace) : OnPart(same.BFace, tall.BFace), Vector3.UnitZ);
            fingers = SafeNormal(lead ? OnPart(same.AFingers, tall.AFingers) : OnPart(same.BFingers, tall.BFingers), -Vector3.UnitY);
            var way = lead ? same.AElbow : same.BElbow;
            if(flip) way.X = -way.X;
            elbow = way;
            shape = HoldShapeOf(kindIndex, entry, lead, mySide, t, kind.Same.Length > 1);
            return true;
        }
        var x = shoulderB - shoulderA;
        x.Y = 0;
        x = x.Length() > 0.05f ? Vector3.Normalize(x) : SafeNormal(Vector3.Cross(forwardA, Vector3.UnitY) * (mirrored ? -1 : 1), Vector3.UnitX);
        var forward = SafeNormal(Vector3.Cross(Vector3.UnitY, x) * (mirrored ? -1 : 1), Vector3.UnitZ);
        Vector3 Pair(Vector3 a, Vector3 b) { var v = Vector3.Lerp(a, b, t); return x * v.X + Vector3.UnitY * v.Y - forward * v.Z; }
        face = SafeNormal(lead ? Pair(same.AFace, tall.AFace) : Pair(same.BFace, tall.BFace), forward);
        fingers = SafeNormal(lead ? Pair(same.AFingers, tall.AFingers) : Pair(same.BFingers, tall.BFingers), -Vector3.UnitY);
        shape = HoldShapeOf(kindIndex, entry, lead, mySide, t, kind.Same.Length > 1);
        return true;
    }

    /// <summary>After a kiss bent either of two holding hands (done after it in the frame - as a carry's hands are):
    /// each held hand's arm reaches again for where the hold has it, on the other as they are now - the arm only bent
    /// and swung there, what the game had noted as it was (so nothing's put back wrong next frame).</summary>
    private unsafe void HoldHandsAfterKiss(HashSet<nint> moved) {
        if(moved.Count == 0 || SelfActor() is not { } self) return;
        var sets = new List<(nint Who, HandHold?[] Set)>();
        if(hands[0] != null || hands[1] != null) sets.Add((self.Address, hands));
        foreach(var (who, set) in partners) if(set[0] != null || set[1] != null) sets.Add((who, set));
        foreach(var (actor, set) in sets) {
            var any = moved.Contains(actor);
            for(var side = 0; side < 2 && !any; side++) if(set[side] is { } h && moved.Contains(h.Actor)) any = true;
            if(!any || !ObjectAlive(actor)) continue;
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) continue;
            var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
            if(count <= 0 || count > 4096) continue;
            var info = CarrySkeletonOf(pose, count);
            var body = HandBody(actor);
            var s = carryScratchCarrier;
            s.Touched.Clear();
            if(carryAfterKissWas.Length < count) carryAfterKissWas = new hkQsTransformf[count];
            for(var i = 0; i < count; i++) { var b = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate); if(b != null) carryAfterKissWas[i] = *b; }
            var toMine = Quaternion.Inverse(rootTurn);
            for(var side = 0; side < 2; side++) {
                if(set[side] is not { Releasing: false } hold || hold.Weight <= 0.001f || ZoneDef.All[hold.Zone].Kind != ZoneKind.Hand || hold.Actor == actor || !ObjectAlive(hold.Actor)) continue;
                var otherSide = ZoneDef.HandSideOf(hold.Zone);
                if(HoldHandLeftFree(actor, side, hold.Actor, otherSide)) continue;
                var facing = FacingPair(actor, hold.Actor);
                var kind = HoldKindFor(actor, hold.Actor, facing);
                Vector3 palm = default;
                var met = kind >= 0 && PoseMeet(kind, actor, side, hold.Actor, otherSide, out palm, out _, out _, out _, out _, out _);
                if(!met) met = facing ? FaceMeet(actor, side, hold.Actor, otherSide, out palm, out _, out _, out _) : HandMeet(actor, side, hold.Actor, otherSide, out palm, out _, out _, out _);
                if(!met) continue;
                var palmTo = Vector3.Transform(palm - rootAt, toMine) / rootScale;
                // (the arm only - the hand kept turned as the hold has it: turned again onto a facing here, it flipped back and
                // forth between the two every frame)
                CarryReach(pose, body, s, info, count, side, palmTo, Vector3.Zero, SmoothStep(hold.Weight));
            }
            // (noted: what the game had stays what the hands noted it as - the arm only moved along by the kiss's bend wasn't
            // noted by the kiss, and taken as the game's it was posed from its own last pose next frame: it flipped about)
            if(s.Touched.Count > 0) {
                foreach(var index in s.Touched) {
                    if(index < 0 || index >= count) continue;
                    var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                    if(bone == null) continue;
                    var basis = body.Last.TryGetValue(index, out var had) && had.Valid ? had.Base : carryAfterKissWas[index];
                    body.Last[index] = new Written { Valid = true, Base = basis, Result = *bone };
                }
                kissDone.Add(actor);
                s.Touched.Clear();
            }
        }
    }

    /// <summary>Which of the two holds for it: the smaller one - or, for the further ways, the taller one.</summary>
    private static bool LeadOf(HoldKind kind, nint me, float myArm, nint other, float otherArm) =>
        MathF.Abs(myArm - otherArm) > 0.002f ? (kind.Exact ? myArm > otherArm : myArm < otherArm) : me < other;

    /// <summary>This hand's left as the game has it: held by a way where the one held does nothing with their hands (by the neck).</summary>
    private bool HoldHandLeftFree(nint actor, int side, nint other, int otherSide) {
        var kindIndex = HoldKindFor(actor, other, FacingPair(actor, other));
        if(kindIndex < 0 || !HoldKinds[kindIndex].BFree) return false;
        if(!ShoulderNow(actor, side, out _, out var myArm, out _) || !ShoulderNow(other, otherSide, out _, out var otherArm, out _)) return false;
        return !LeadOf(HoldKinds[kindIndex], actor, myArm, other, otherArm);
    }

    /// <summary>How far apart they stand for the way they hold hands now (centre to centre) - 0: as ever.</summary>
    private float HoldKindApart(nint me, nint other, float myArm, float otherArm, bool facing = false) {
        var index = HoldKindFor(me, other, facing);
        if(index < 0 || HoldKinds[index].ApartSame <= 0) return 0;
        float small = MathF.Min(myArm, otherArm), big = MathF.Max(myArm, otherArm);
        var t = Math.Clamp((big / MathF.Max(small, 0.01f) - 1) / 0.3f, 0, 1);
        // (solved with a 0.46 m arm: by the smaller one's - the further ways, by the taller one's, the one holding)
        return (HoldKinds[index].ApartSame + (HoldKinds[index].ApartTall - HoldKinds[index].ApartSame) * t) * (HoldKinds[index].Exact ? big : small) / 0.4604f;
    }

    private readonly Dictionary<int, (string Joint, Quaternion K)[]> holdShapes = new();

    /// <summary>The fingers for it: between the two sizes' (in eighths), mirrored for the other hand than it was solved for.</summary>
    private (string Joint, Quaternion K)[] HoldShapeOf(int kindIndex, int entry, bool lead, int side, float t, bool exact = false) {
        var step = (int)MathF.Round(t * 8);
        var key = ((((kindIndex * 4 + entry) * 2 + (lead ? 1 : 0)) * 2 + side) * 16) + step;
        lock(holdShapes) {
            if(holdShapes.TryGetValue(key, out var made)) return made;
            var kind = HoldKinds[kindIndex];
            HoldHand same = kind.Same[entry], tall = kind.Tall[Math.Min(entry, kind.Tall.Length - 1)];
            var (a, b, solvedSide) = lead ? (same.AJoints, tall.AJoints, same.ASide) : (same.BJoints, tall.BJoints, same.BSide);
            made = new (string, Quaternion)[HoldJoints.Length];
            for(var j = 0; j < HoldJoints.Length; j++) {
                var from = a[j];
                var to = Quaternion.Dot(from, b[j]) < 0 ? Quaternion.Negate(b[j]) : b[j];
                var k = Quaternion.Normalize(Quaternion.Lerp(from, to, step / 8f));
                if(side != solvedSide && !exact) k = new Quaternion(k.X, -k.Y, -k.Z, k.W);
                made[j] = (HoldJoints[j], k);
            }
            holdShapes[key] = made;
            return made;
        }
    }
}
