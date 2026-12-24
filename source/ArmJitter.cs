using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// (Debug logging on) arms shaking: each held hand's arm watched frame to frame as the hands leave it, in its chest's own
// frame (the body's sway doesn't count) - the elbow, the palm's spot wanted and the palm as posed going back and forth,
// how far the palm misses, how often the wrist is at its limit, how far the arm sinks into a torso (a capsule round the
// spine, sized by the shoulders), and how much each step choosing the elbow's way turns it from one frame to the next.
// Logged every 3 seconds for every hand held the whole time.
public sealed partial class Plugin {
    private static readonly string[] ArmPoleStages = { "base", "examples", "grip", "clear-grip", "palm-friendly", "swing", "eased", "swung" };

    private sealed partial class ArmTrack {
        public Vector3 Elbow, ElbowMove, Target, TargetMove, Palm, PalmMove;
        public bool Known;
        public int Frames, ElbowFlips, TargetFlips, PalmFlips, Limited, Sunk;
        public float ElbowSize, TargetSize, PalmSize, ElbowTravel, TargetTravel, PalmTravel, MissSum, MissMost, SinkMost, FaceOffSum, FaceOffMost, Distance, Reach, Nearest, SwingCostSum, SwingDeg, ShoulderOverMost, ReachMost;
        public Vector3 SwingParts;
        public readonly Vector3[] Poles = new Vector3[8];
        public readonly bool[] PoleKnown = new bool[8];
        public readonly float[] PoleTurn = new float[8], PoleMost = new float[8];
        public readonly int[] PoleFrames = new int[8], PoleJumps = new int[8];
        public string What = string.Empty;
    }

    private readonly Dictionary<(nint Actor, int Side), ArmTrack> armTracks = new();
    private DateTime armTracksSaidAt = DateTime.UtcNow;
    private readonly Vector3[][] armProbePoles = { new Vector3[8], new Vector3[8] };

    /// <summary>Where this frame's elbow ways are noted, step by step (null: logging off).</summary>
    private Vector3[]? ArmPolesNow(int side) {
        if(!LoggingOn) return null;
        Array.Clear(armProbePoles[side]);
        return armProbePoles[side];
    }

    private static void ArmStep(ref Vector3 last, ref Vector3 lastMove, Vector3 now, bool known, ref int flips, ref float size, ref float travel) {
        if(known) {
            var move = now - last;
            travel += move.Length();
            // (back the way it just came, both moves more than half a millimetre)
            if(move.Length() > 0.0005f && lastMove.Length() > 0.0005f && Vector3.Dot(move, lastMove) < 0) { flips++; size += move.Length(); }
            lastMove = move;
        }
        last = now;
    }


    /// <summary>One held hand's arm as posed this frame (before Customize+'s turns are undone), noted for the log.</summary>
    private unsafe void ArmProbe(nint actor, int side, HandHold hold, Body body, hkaPose* pose, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale,
        Vector3 palmTarget, Vector3 palmFace, float distance, float reach, bool natural, string what, Vector3[] poles) {
        // (taking hold, letting go, off for now: not shaking)
        if(hold.Weight < 0.9999f || hold.Releasing || hold.Away) return;
        var s = SideName[side];
        if(!Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chestAt, out var chestTurn) || !Read(pose, BoneIndex(body, pose, $"j_ude_a_{s}"), out var shoulder, out _) ||
           !Read(pose, BoneIndex(body, pose, $"j_ude_b_{s}"), out var elbow, out _) || !Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wrist, out _)) return;
        if(!armTracks.TryGetValue((actor, side), out var track)) armTracks[(actor, side)] = track = new ArmTrack();
        var undo = Quaternion.Inverse(Quaternion.Normalize(chestTurn));
        Vector3 InChest(Vector3 p) => Vector3.Transform(p - chestAt, undo);
        var palm = PalmCentre(body, pose, side, wrist);
        track.Frames++;
        var known = track.Known;
        ArmStep(ref track.Elbow, ref track.ElbowMove, InChest(elbow), known, ref track.ElbowFlips, ref track.ElbowSize, ref track.ElbowTravel);
        ArmStep(ref track.Target, ref track.TargetMove, InChest(palmTarget), known, ref track.TargetFlips, ref track.TargetSize, ref track.TargetTravel);
        ArmStep(ref track.Palm, ref track.PalmMove, InChest(palm), known, ref track.PalmFlips, ref track.PalmSize, ref track.PalmTravel);
        track.Known = true;
        var miss = Vector3.Distance(palm, palmTarget) * rootScale.Y;
        track.MissSum += miss;
        track.MissMost = MathF.Max(track.MissMost, miss);
        // (the palm facing the way wanted: how far off, degrees)
        if(PalmNormal(body, pose, side, out var palmNormal, out _, out _) && palmFace != Vector3.Zero) {
            var faceOff = MathF.Acos(Math.Clamp(Vector3.Dot(SafeNormal(palmNormal, Vector3.UnitZ), SafeNormal(palmFace, Vector3.UnitZ)), -1, 1)) * 180 / MathF.PI;
            track.FaceOffSum += faceOff;
            track.FaceOffMost = MathF.Max(track.FaceOffMost, faceOff);
        }
        track.Distance = distance * rootScale.Y;
        track.Reach = reach * rootScale.Y;
        track.Nearest = ElbowNearest(Vector3.Distance(shoulder, elbow), Vector3.Distance(elbow, wrist)) * rootScale.Y;
        var maxRoll = ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand ? MaxHoldingRoll : MaxForearmRoll;
        if(natural ? hold.ArmBad > 1 : hold.WristBend > MaxWristBend + 1e-3f || MathF.Abs(hold.Roll) >= maxRoll - 1e-3f) track.Limited++;
        // the arm in a torso: yours, and theirs when it's someone else's
        var sink = 0f;
        void Into(Vector3 a, Vector3 b, float radius) {
            var arm = radius * 0.3f;   // (Instant Pose's CapsuleBody: the arm a ball 0.3 of the torso thick)
            for(var k = 2; k <= 5; k++) sink = MathF.Max(sink, radius + arm - SegmentDistance(Vector3.Lerp(shoulder, elbow, k / 5f), a, b));
            for(var k = 1; k <= 4; k++) sink = MathF.Max(sink, radius + arm - SegmentDistance(Vector3.Lerp(elbow, wrist, k / 5f), a, b));
        }
        if(Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) && Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var sl, out _) &&
           Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var sr, out _))
            Into(hips, chestAt, 0.6f * Vector3.Distance(sl, sr) / 2);
        if(hold.Actor != actor && ObjectAlive(hold.Actor) && Pose(hold.Actor, out _) is var theirPose && theirPose != null &&
           Root(hold.Actor, out var tAt, out var tTurn, out var tScale)) {
            var theirs = HandBody(hold.Actor);
            Vector3 Mine(Vector3 p) => Vector3.Transform(tAt + Vector3.Transform(p * tScale, tTurn) - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            if(Read(theirPose, BoneIndex(theirs, theirPose, "j_kosi"), out var th, out _) && Read(theirPose, BoneIndex(theirs, theirPose, "j_sebo_c"), out var tc, out _) &&
               Read(theirPose, BoneIndex(theirs, theirPose, "j_ude_a_l"), out var tl, out _) && Read(theirPose, BoneIndex(theirs, theirPose, "j_ude_a_r"), out var tr, out _))
                Into(Mine(th), Mine(tc), 0.6f * Vector3.Distance(Mine(tl), Mine(tr)) / 2);
        }
        sink *= rootScale.Y;
        track.SinkMost = MathF.Max(track.SinkMost, sink);
        if(sink > 0.01f) track.Sunk++;
        for(var k = 0; k < poles.Length; k++) {
            if(poles[k] == Vector3.Zero) { track.PoleKnown[k] = false; continue; }
            var p = Vector3.Normalize(poles[k]);
            if(track.PoleKnown[k]) {
                var turn = MathF.Acos(Math.Clamp(Vector3.Dot(p, track.Poles[k]), -1, 1)) * 180 / MathF.PI;
                track.PoleTurn[k] += turn;
                track.PoleMost[k] = MathF.Max(track.PoleMost[k], turn);
                track.PoleFrames[k]++;
                if(turn > 5) track.PoleJumps[k]++;
            }
            track.Poles[k] = p;
            track.PoleKnown[k] = true;
        }
        track.What = what;
        if(arm96) (track.Spot, track.Rest, track.Price) = (hold.ClickedVertex, hold.SpotVertex, hold.FingerPrice);
        track.SwingCostSum += hold.ElbowSwingCost;
        track.SwingParts += hold.ElbowSwingParts;
        track.SwingDeg = hold.ElbowSwing * 180 / MathF.PI;
        track.ShoulderOverMost = MathF.Max(track.ShoulderOverMost, JointOver(body, pose, "j_ude_a_" + SideName[side], 0));
        if(hold.SwingFrame == renderFrame) track.ReachMost = MathF.Max(track.ReachMost, hold.ReachScore);
    }

    /// <summary>Once a frame, after the hands: the arms noted, logged every 3 seconds.</summary>
    private void ArmJitterSay() {
        if(!LoggingOn) { if(armTracks.Count > 0) armTracks.Clear(); return; }
        if((DateTime.UtcNow - armTracksSaidAt).TotalSeconds < 3) return;
        var seconds = (float)(DateTime.UtcNow - armTracksSaidAt).TotalSeconds;
        armTracksSaidAt = DateTime.UtcNow;
        foreach(var ((actor, side), t) in armTracks) {
            if(t.Frames < 30) continue;
            var poles = new System.Text.StringBuilder();
            for(var k = 0; k < ArmPoleStages.Length; k++)
                if(t.PoleFrames[k] > 0)
                    poles.Append(FormattableString.Invariant($" {ArmPoleStages[k]} {t.PoleTurn[k] / t.PoleFrames[k]:0.00}°/frame (most {t.PoleMost[k]:0.0}°, {t.PoleJumps[k]} over 5°);"));
            float Mm(float size, int flips) => size / Math.Max(flips, 1) * 1000;
            var head = FormattableString.Invariant($"[arm] {NameOf(actor)} {(side == 0 ? "left" : "right")} ({t.What}{(arm96 ? FormattableString.Invariant($", spot {t.Spot}{(t.Rest != t.Spot ? $" resting on {t.Rest}" : "")}, arm {t.Price:0.0}") : "")}): {t.Frames} frames in {seconds:0.0} s; reversals - elbow {t.ElbowFlips} ({Mm(t.ElbowSize, t.ElbowFlips):0.0} mm, travel {t.ElbowTravel * 100 / seconds:0.0} cm/s), ");
            var mid = FormattableString.Invariant($"palm wanted {t.TargetFlips} ({Mm(t.TargetSize, t.TargetFlips):0.0} mm, {t.TargetTravel * 100 / seconds:0.0} cm/s), palm posed {t.PalmFlips} ({Mm(t.PalmSize, t.PalmFlips):0.0} mm, {t.PalmTravel * 100 / seconds:0.0} cm/s); ");
            var tail = FormattableString.Invariant($"palm miss {t.MissSum / t.Frames * 1000:0.0} mm mean, {t.MissMost * 1000:0.0} most, facing off {t.FaceOffSum / t.Frames:0}° mean, {t.FaceOffMost:0} most; wrist aim {t.Distance * 100:0.0} cm from the shoulder (arm {t.Reach * 100:0.0}, folds to {t.Nearest * 100:0.0}); wrist at its limit {t.Limited} frames; arm in a torso {t.SinkMost * 1000:0} mm most ({t.Sunk} frames past 1 cm); elbow swung {t.SwingDeg:0}° (cost {t.SwingCostSum / t.Frames:0.00}: wrist {t.SwingParts.X / t.Frames:0.00} torso {t.SwingParts.Y / t.Frames:0.00} shoulder {t.SwingParts.Z / t.Frames:0.00}), shoulder past its range {t.ShoulderOverMost:0}° most, arm's reach {t.ReachMost:0.00} most (1: its limit); elbow way:");
            Log.Warning(head + mid + tail + poles);
        }
        armTracks.Clear();
    }
}
