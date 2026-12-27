using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using static GrabbySlappy.HoldPoseData;

namespace GrabbySlappy;

// Which way of holding hands a pair of characters is in (HoldPoseData.cs), and where each hand goes for it.
// Either can change it with /slappy cpose. Both hands have to come to the same answer, either way round.
internal sealed class HoldPoses(Holds holds, Func<nint, nint> gposeOriginalOf, Func<nint, nint> pairOfCopy,
    Func<nint, RemotePlayer?> remoteFor, Func<nint, string> identOf) {
    private int holdPoseStep;

    private double holdPoseAt;   // (old: one way for everyone - kept for pairs on older versions)
    // the way you hold each one's hand: your pick for them (step, when) - each hand its own; the last one picked,
    // yours or theirs, is the one
    private readonly Dictionary<nint, (int Step, double At)> myHoldPoses = ByAddress.Map<(int Step, double At)>();
    // (the way a posed pair holds hands, picked in the row: the giver's pick for the receiver)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Giver, nint Receiver), int> sceneHoldPicks = ByAddress.Shared<(nint Giver, nint Receiver), int>(k => k.Giver, k => k.Receiver);

    /// <summary>What <paramref name="a"/> picked for holding <paramref name="b"/>'s hand (At 0: nothing picked).</summary>
    private (int Step, double At) HoldPickOf(nint a, nint b) {
        if(sceneHoldPicks.TryGetValue((a, b), out var posed)) return (posed, 1);   // (GPose: picked in the row)
        if(Client.IsGPosing) { a = gposeOriginalOf(a); b = gposeOriginalOf(b); }
        if(Objects.LocalPlayer is { } meReal && a == meReal.Address) a = SelfActor()?.Address ?? a;
        var realB = pairOfCopy(b) is var rb and not 0 ? rb : b;
        if(SelfActor() is { } self && (self.Address == a || pairOfCopy(a) == self.Address))
            return myHoldPoses.TryGetValue(realB, out var mine) ? mine : (holdPoseStep, 0);
        var realA = pairOfCopy(a) is var ra and not 0 ? ra : a;
        if(remoteFor(realA) is { } remote) {
            if(remote.Holding.HoldPoses != null && identOf(realB) is { Length: > 0 } ident && remote.Holding.HoldPoses.TryGetValue(ident, out var theirs)) return theirs;
            return (remote.Holding.HoldPoseStep, remote.Holding.HoldPoseAt);
        }
        return (0, 0);
    }

    internal static string[] SceneHoldNames => sceneHoldNames ??= SideKinds.Select(k => HoldName(k, false)).ToArray();
    private static string[]? sceneHoldNames;
    internal int SceneHoldPick(nint giver, nint receiver) => sceneHoldPicks.TryGetValue((giver, receiver), out var step) ? Math.Clamp(step, 0, SideKinds.Length - 1) : 0;
    internal void SceneHoldPickSet(nint giver, nint receiver, int step) {
        ByAddress.MakeRoom(sceneHoldPicks, 32, (giver, receiver));
        sceneHoldPicks.TryRemove((receiver, giver), out _);   // (the same two, picked in the other's row: the last pick has it)
        sceneHoldPicks[(giver, receiver)] = step;
    }
    internal void ClearScene() => sceneHoldPicks.Clear();

    /// <summary>The way these two hold hands: an index into HoldKinds, or -1 for the plain one. Whoever picked last has
    /// it; nobody picked yet: the two counts together.</summary>
    internal int KindFor(nint a, nint b, bool facing) {
        var list = facing ? FaceKinds : SideKinds;
        var (stepA, atA) = HoldPickOf(a, b);
        var (stepB, atB) = HoldPickOf(b, a);
        int step;
        if(atA <= 0 && atB <= 0) step = stepA + stepB;
        else if(atA == atB) step = Math.Max(stepA, stepB);   // (same millisecond: neither hand comes first)
        else step = atA > atB ? stepA : stepB;
        return list[((step % list.Length) + list.Length) % list.Length];
    }

    /// <summary>This way (an index into the side or face list) for you two: your step set so the two counts add up to it.</summary>
    internal void Pick(nint partner, int index, bool facing) {
        var list = facing ? FaceKinds : SideKinds;
        PickHoldStep(partner, index);
        Log.Trace("hands", $"hold pose: {HoldName(list[index], facing)}");
    }

    private void PickHoldStep(nint partner, int step) {
        var real = pairOfCopy(partner) is var r and not 0 ? r : partner;
        ByAddress.MakeRoom(myHoldPoses, 16, real);
        myHoldPoses[real] = (step, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
    }

    internal void State(StringBuilder text) {
        // (older pairs have one pick for everyone)
        if(holdPoseStep != 0 || holdPoseAt > 0) text.Append(",\"hps\":").Append(holdPoseStep);
        if(holdPoseAt > 0) text.Append(CultureInfo.InvariantCulture, $",\"hpa\":{holdPoseAt:0.###}");

        var from = text.Length;
        foreach(var (who, pick) in myHoldPoses) {
            if(identOf(who) is not { Length: > 0 } ident) continue;
            text.Append(text.Length == from ? ",\"hpp\":{" : ",").Append(CultureInfo.InvariantCulture, $"\"{ident}\":[{pick.Step},{pick.At:0.###}]");
        }
        if(text.Length != from) text.Append('}');
    }

    internal static void Receive(RemotePlayer remote, JsonElement d) {
        remote.Holding.HoldPoseStep = Math.Clamp(Int(d, "hps", 0), 0, 1000);
        remote.Holding.HoldPoses = null;
        try {
            if(!d.TryGetProperty("hpp", out var all) || all.ValueKind != JsonValueKind.Object) return;
            var got = new Dictionary<string, (int, double)>();
            foreach(var one in all.EnumerateObject()) {
                if(got.Count >= 8 || one.Name.Length is 0 or > 96 || one.Value.ValueKind != JsonValueKind.Array || one.Value.GetArrayLength() != 2) continue;
                if(!one.Value[0].NumInt32(out var step) || !one.Value[1].NumDouble(out var at) || !double.IsFinite(at)) continue;
                got[one.Name] = (Math.Clamp(step, 0, 1000), remote.Holding.PickedAt(one.Name, at));
            }
            remote.Holding.HoldPoses = got;
        } finally {
            // (their old pick still counts if a name in "hpp" can't be read)
            remote.Holding.HoldPoseAt = d.TryGetProperty("hpa", out var hpa) && hpa.ValueKind == JsonValueKind.Number && hpa.NumDouble(out var hpaAt) && double.IsFinite(hpaAt) ? remote.Holding.PickedAt("hpa", hpaAt) : 0;
        }
    }

    internal bool OnBody(nint a, nint b) => KindFor(a, b, false) is var kind && kind >= 0 && HoldKinds[kind].OnBody;

    /// <summary>(Every frame.) No hand held any more: the next one starts from the first way again.</summary>
    internal void Tick() {
        if((holdPoseStep != 0 || holdPoseAt > 0) && holds.HandPartner() == 0) { holdPoseStep = 0; holdPoseAt = 0; }
        // (a pick for someone whose hand you don't hold any more: gone - the next time starts from the first way)
        if(myHoldPoses.Count > 0) {
            List<nint>? gone = null;
            foreach(var who in myHoldPoses.Keys) if(holds.HoldSideOf(who) < 0) (gone ??= new()).Add(who);
            if(gone != null) foreach(var who in gone) myHoldPoses.Remove(who);
        }
    }

    /// <summary>/slappy cpose with a hand held: the next way of holding it. False: no hand held.</summary>
    internal bool Next() => holds.HandPartner() is var partner and not 0 && Next(partner);

    /// <summary>The next way of holding this one's hand (the window: a click on their name).</summary>
    internal bool Next(nint partner) {
        if(SelfActor() is not { } self || partner == 0) return false;
        var facing = holds.FacingPair(self.Address, partner);
        // (hand in hand's ways, then both hands, then back round: the last of a list goes on to the other)
        var list = facing ? FaceKinds : SideKinds;
        var at = Array.IndexOf(list, KindFor(self.Address, partner, facing));
        // (both hands: only with your other hand free - else straight round to the first way)
        var bothFree = holds.MyHandOn(partner) is var on and >= 0 && (holds.HoldSlotOf(1 - on) is var otherHand && (otherHand == 0 || otherHand == partner));
        if(at == list.Length - 1 && holds.MyHandOn(partner) >= 0 && (facing || bothFree)) {
            if(!facing) { if(holds.SetBothHands(partner, true)) { Pick(partner, 0, true); Say("[Slappy & Grabby] holding hands: both hands."); } return true; }
            if(holds.SetBothHands(partner, false)) { Pick(partner, 0, false); Say($"[Slappy & Grabby] holding hands: {HoldName(SideKinds[0], false).ToLowerInvariant()}."); }
            return true;
        }
        if(list.Length < 2) { Say("[Slappy & Grabby] holding both hands: there's only the one way for now."); return true; }
        PickHoldStep(partner, (at + 1) % list.Length);
        var kind = KindFor(self.Address, partner, facing);
        var name = kind >= 0 ? HoldKinds[kind].Name : facing ? "both hands held, the plain way" : "hand in hand";
        Say($"[Slappy & Grabby] holding hands: {name}.");
        Log.Trace("hands", $"hold pose: {name}");
        return true;
    }

    /// <summary>A character's shoulder (world), its arm's length (world) and where it faces.</summary>
    internal static unsafe bool ShoulderNow(nint actor, int side, out Vector3 shoulder, out float arm, out Vector3 forward, Stance? stance = null) {
        shoulder = forward = default;
        arm = 0;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, stance, out var at, out var turn, out var scale)) return false;
        // A redraw can get here before the UI has prepared the arms. Leave the name table to the UI.
        var rig = FindRig(pose->Skeleton, make: false);
        int Bone(string name) {
            if(rig?.PlacedArms != null) return rig.Names.GetValueOrDefault(name, -1);
            for(var i = 0; i < pose->Skeleton->Bones.Length; i++) if(StillBone(pose, i, name)) return i;
            return -1;
        }
        if(!Read(pose, Bone(side == 0 ? "j_ude_a_l" : "j_ude_a_r"), out var upper, out _) ||
           !Read(pose, Bone(side == 0 ? "j_ude_b_l" : "j_ude_b_r"), out var elbow, out _) ||
           !Read(pose, Bone(side == 0 ? "j_te_l" : "j_te_r"), out var wrist, out _)) return false;
        shoulder = at + Vector3.Transform(upper * scale, turn);
        arm = (Vector3.Distance(upper, elbow) + Vector3.Distance(elbow, wrist)) * scale.Y;
        forward = Vector3.Transform(Vector3.UnitZ, turn);
        return true;
    }

    /// <summary>As HandMeet, for one of the further ways: where this one's palm goes, its facing, its fingers' way
    /// (world) and every finger joint. The same answer for both characters, either way round.</summary>
    internal unsafe bool Meet(int kindIndex, nint me, int mySide, nint other, int otherSide, Stance? stance, out Vector3 palm, out Vector3 face, out Vector3 fingers, out bool lead, out (string Joint, Quaternion K)[] shape, out Vector3? elbow) {
        palm = face = fingers = default;
        lead = false;
        elbow = null;
        shape = Array.Empty<(string, Quaternion)>();
        if(kindIndex < 0 || kindIndex >= HoldKinds.Length) return false;
        if(!ShoulderNow(me, mySide, out var myShoulder, out var myArm, out var myForward, stance) ||
           !ShoulderNow(other, otherSide, out var otherShoulder, out var otherArm, out var otherForward)) return false;
        lead = LeadOf(HoldKinds[kindIndex], me, myArm, other, otherArm);
        var (shoulderA, armA, forwardA, leaderSide) = lead ? (myShoulder, myArm, myForward, mySide) : (otherShoulder, otherArm, otherForward, otherSide);
        var (shoulderB, armB) = lead ? (otherShoulder, otherArm) : (myShoulder, myArm);
        var kind = HoldKinds[kindIndex];
        if(kind.OnBody) return BodyMeet(kindIndex, lead, me, mySide, other, stance, shoulderA, shoulderB, armA, armB, forwardA, leaderSide, out palm, out face, out fingers, out shape, out elbow);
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
    private unsafe bool BodyMeet(int kindIndex, bool lead, nint me, int mySide, nint other, Stance? stance, Vector3 shoulderA, Vector3 shoulderB, float armA, float armB, Vector3 forwardA, int leaderSide,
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
        if(pose == null || !Root(on, stance, out var at, out var turn, out var scale)) return false;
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

    /// <summary>Which of the two holds for it: the smaller one - or, for the further ways, the taller one.</summary>
    internal static bool LeadOf(HoldKind kind, nint me, float myArm, nint other, float otherArm) =>
        MathF.Abs(myArm - otherArm) > 0.002f ? (kind.Exact ? myArm > otherArm : myArm < otherArm) : me < other;

    /// <summary>In a neck hold only the leader reaches. Either one can have started the hold.</summary>
    internal (bool Owner, bool Other) LeftFree(nint actor, int side, HandHold hold) {
        var other = hold.Actor;
        if(hold.Releasing || other == actor || ZoneDef.All[hold.Zone].Kind != ZoneKind.Hand || !ObjectAlive(other)) return default;
        var kindIndex = KindFor(actor, other, holds.FacingPair(actor, other));
        if(kindIndex < 0 || !HoldKinds[kindIndex].BFree) return default;
        var otherSide = ZoneDef.HandSideOf(hold.Zone);
        if(!ShoulderNow(actor, side, out _, out var myArm, out _) || !ShoulderNow(other, otherSide, out _, out var otherArm, out _)) return default;
        var lead = LeadOf(HoldKinds[kindIndex], actor, myArm, other, otherArm);
        return (!lead, lead);
    }

    /// <summary>How far apart they stand for the way they hold hands now (centre to centre) - 0: as ever.</summary>
    internal float Apart(nint me, nint other, float myArm, float otherArm, bool facing = false) {
        var index = KindFor(me, other, facing);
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
