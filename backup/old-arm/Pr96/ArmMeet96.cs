using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A hand on your own other arm, that arm hanging at your side: it comes forward a little to meet the hand, as people do. Where it
// hangs - level with your back - this arm has no way to it that isn't through your chest or round behind you: the game's own arms
// never reach there either (its emotes, a wrist past the middle: 8 cm or more in front of the shoulder in 99 of 100). Everything's
// worked out with it where it'll be; it's drawn on its way there, as the hand is.
public sealed partial class Plugin {
    private const float MeetForward = 24f * MathF.PI / 180, MeetMost = 34f * MathF.PI / 180;     // (the upper arm this far forward of straight down, turned this far at most)
    private const float MeetFrom96 = 0.1f, MeetAll96 = 0.7f;        // (a hand on its shoulder needs none of that, one this much of the upper arm further down all of it)
    private const float MeetHang = 0.8f;                        // (...the forearm this much less: it hangs)
    private const float MeetSpring96 = 10f;                       // (1 / s: how it goes there and back)

    // (its turn where the hand has it and as drawn, how fast that goes, and whether it's got there: then they're one)
    private struct MetTurn96 { public float Turn, Drawn, Speed; public bool There; public int Frame; }
    private readonly Dictionary<(nint Actor, int Side), MetTurn96> metArms96 = new();
    private float metBent, metTurned;   // (this one's elbow as animated: what it can straighten - and how far it's turned now)

    private static bool OnOtherArm96(HandHold? hold, nint actor, int side) =>
        hold is { ClickedCloud: { } cloud } && hold.Actor == actor && hold.ClickedVertex >= 0 && hold.ClickedVertex < cloud.Vertices.Count && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin &&
        OfArm(cloud, cloud.Vertices[hold.ClickedVertex], 1 - side);

    // (up by the armpit and the shoulder it's mostly the chest's or the collarbone's skin, and still your arm)
    private static bool OfArm(SkinCloud cloud, SkinVertex v, int side) {
        var share = 0f;
        for(var k = 0; k < v.Bones.Length; k++) if(ArmOrHandSide(cloud.BoneNames[v.Bones[k]]) == side) share += v.Weights[k];
        return share > 0.3f;
    }

    /// <summary>How far down that arm the spot is, as what of the turn it needs: none at the shoulder, bit by bit all of it.</summary>
    private static float MeetShare(SkinCloud cloud, SkinVertex v, int side) {
        if(!cloud.Rest.TryGetValue($"j_ude_a_{SideName[side]}", out var shoulder) || !cloud.Rest.TryGetValue($"j_ude_b_{SideName[side]}", out var elbow)) return 1;
        var arm = elbow.At - shoulder.At;
        return SmoothStep(Math.Clamp((Vector3.Dot(v.Rest - shoulder.At, arm) / MathF.Max(arm.LengthSquared(), 1e-6f) - MeetFrom96) / (MeetAll96 - MeetFrom96), 0, 1));
    }

    /// <summary>The arm that comes forward to a hand on it, or is on its way back from that (-1: neither does).</summary>
    private int MetArm96(nint actor, HandHold?[] hands) {
        for(var side = 0; side < 2; side++)
            if((metArms96.TryGetValue((actor, 1 - side), out var met) && Math.Abs(renderFrame - met.Frame) <= 2) || (hands[1 - side] == null && hands[side] is { Slap: false } hold && OnOtherArm96(hold, actor, side))) return 1 - side;
        return -1;
    }

    /// <summary>Turned forward at the shoulder, all the way to where it'll be. Gives how far back it's to be drawn from there (MeetDrawn96).</summary>
    private unsafe float MeetHand96(nint actor, Body body, hkaPose* pose, HandHold?[] hands, int met, float dt, HashSet<int> touched) {
        var upper = BoneIndex(body, pose, $"j_ude_a_{SideName[met]}");
        if(!Read(pose, upper, out var at, out _) || !Read(pose, BoneIndex(body, pose, $"j_ude_b_{SideName[met]}"), out var elbow, out _) ||
           !MeetAxis96(body, pose, met, out var up, out var front, out var axis)) return 0;
        var isNew = !metArms96.TryGetValue((actor, met), out var now) || Math.Abs(renderFrame - now.Frame) > 2;
        if(isNew) now = default;
        var want = 0f;
        // (it's taken hold of something itself: back as it's drawn, nothing worked out ahead of that)
        var busy = hands[met] != null;
        var hold = hands[1 - met];
        if(!busy && OnOtherArm96(hold, actor, 1 - met) && hold is { Slap: false, Releasing: false, Away: false }) {
            var arm = SafeNormal(elbow - at, -up);
            var down = Vector3.Dot(arm, -up);
            var ahead = Vector3.Dot(arm, front);
            // (one that hangs, or has its elbow back - a hand on the hip: not held up, or out)
            want = Math.Clamp(MeetForward - MathF.Atan2(ahead, down), 0, MeetMost) * SmoothStep(Math.Clamp((down + MathF.Max(0, -ahead) * 0.8f - 0.6f) / 0.25f, 0, 1)) *
                   MeetShare(hold.ClickedCloud!, hold.ClickedCloud!.Vertices[hold.ClickedVertex], met);
        }
        dt = Math.Clamp(dt, 0, 0.1f);
        void Spring(ref float turn, float to) {
            var push = (now.Speed + (turn - to) * MeetSpring96) * dt;
            var fade = MathF.Exp(-MeetSpring96 * dt);
            turn = to + (turn - to + push) * fade;
            now.Speed = (now.Speed - push * MeetSpring96) * fade;
        }
        if(busy && !now.There) { now.Turn = now.Drawn; now.There = true; }
        if(isNew || (hold is { Waiting: true } && !busy && !now.There)) now.Turn = want;
        else if(now.There) { Spring(ref now.Turn, want); now.Drawn = now.Turn; }
        else {
            now.Turn += (want - now.Turn) * (1 - MathF.Exp(-MeetSpring96 * dt));
            Spring(ref now.Drawn, now.Turn);
            now.There = MathF.Abs(now.Drawn - now.Turn) < 0.003f;
        }
        // (let go: back by the time the hand is)
        if(!busy && hold is { Releasing: true }) {
            var most = MeetMost * SmoothStep(hold.Weight);
            (now.Turn, now.Drawn) = (MathF.Min(now.Turn, most), MathF.Min(now.Drawn, most));
        }
        if(want <= 0 && now.Turn < 0.002f && now.Drawn < 0.002f) { metArms96.Remove((actor, met)); return 0; }
        now.Frame = renderFrame;
        if(metArms96.Count > 64) metArms96.Clear();
        metArms96[(actor, met)] = now;
        metBent = 0;
        if(Read(pose, BoneIndex(body, pose, $"j_te_{SideName[met]}"), out var wrist, out _)) {
            Vector3 upperWay = SafeNormal(elbow - at, -up), foreWay = SafeNormal(wrist - elbow, -up);
            metBent = MathF.Atan2(Vector3.Dot(Vector3.Cross(upperWay, foreWay), axis), Vector3.Dot(upperWay, foreWay));
        }
        MeetTurn96(body, pose, met, axis, 0, now.Turn, touched);
        // (the skin's bones, read already this frame: again, with the arm there)
        if(skins.TryGetValue(actor, out var skin) && skin.FrameStamp.Length > 0) Array.Fill(skin.FrameStamp, -1);
        return now.Drawn - now.Turn;
    }

    private unsafe void MeetDrawn96(Body body, hkaPose* pose, int met, float back, HashSet<int> touched) {
        if(MathF.Abs(back) > 1e-4f && MeetAxis96(body, pose, met, out _, out _, out var axis)) MeetTurn96(body, pose, met, axis, metTurned, metTurned + back, touched);
        var s = SideName[met];
        ShoulderHelperFollow(body, pose, met, BoneIndex(body, pose, $"j_ude_a_{s}"), touched);
    }

    /// <summary>The upper arm from one turn forward to another, the forearm left hanging some: what its elbow has to straighten.</summary>
    private unsafe void MeetTurn96(Body body, hkaPose* pose, int met, Vector3 axis, float from, float to, HashSet<int> touched) {
        float Hung(float turn) => MathF.Min(turn * MeetHang, MathF.Max(0, metBent - 0.1f));
        int upper = BoneIndex(body, pose, $"j_ude_a_{SideName[met]}"), fore = BoneIndex(body, pose, $"j_ude_b_{SideName[met]}");
        metTurned = to;
        if(!Read(pose, upper, out var at, out _)) return;
        RotateSubtree(body, pose, upper, at, Quaternion.CreateFromAxisAngle(axis, to - from), touched);
        if(Read(pose, fore, out var elbow, out _)) RotateSubtree(body, pose, fore, elbow, Quaternion.CreateFromAxisAngle(axis, Hung(from) - Hung(to)), touched);
    }

    /// <summary>What an arm's turned round to come forward: across the shoulders.</summary>
    private unsafe bool MeetAxis96(Body body, hkaPose* pose, int met, out Vector3 up, out Vector3 front, out Vector3 axis) {
        up = front = axis = default;
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) || !Read(pose, BoneIndex(body, pose, "j_kubi"), out var neck, out _) ||
           !Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var left, out _) || !Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var right, out _)) return false;
        up = SafeNormal(neck - hips, Vector3.UnitY);
        var toLeft = SafeNormal(left - right - up * Vector3.Dot(left - right, up), Vector3.UnitX);
        front = Vector3.Cross(toLeft, up);
        axis = -toLeft;   // (down goes to the front round it)
        return true;
    }
}
