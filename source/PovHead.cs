using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Test (/slappy povhead): in first person your own head - hair, face, hat and all - shrunk to nothing, on your screen
// only, so a first-person body view (POV+ and the like) sees the body and not the inside of the head. Nothing sent.
// First person: the game's own - or any camera within 30 cm of your head (a plugin that puts it at your eyes).
public sealed partial class Plugin {
    private bool povHeadTest;
    private bool povHeadShrunk;   // (shrinking now - for the log: said when it starts and stops)

    private void TogglePovHead() {
        povHeadTest = !povHeadTest;
        Chat.Print($"[Slappy & Grabby] head shrunk in first person: {(povHeadTest ? "on" : "off")} (a test - only on your screen)");
    }

    /// <summary>The camera's in your head: the game's first person - or a camera put at your eyes.</summary>
    private static unsafe bool CameraInHead(nint me, hkaPose* pose, int head, out string how) {
        how = string.Empty;
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->Camera : null;
        if(camera != null && camera->ControlMode is FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode.FirstPerson
               or FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode.LockonFirstPerson
               or FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode.FirstPersonUnk) {
            how = "the game's first person";
            return true;
        }
        if(!CameraPosition(out var eye) || !Root(me, out var at, out var turn, out var scale) || !PeekModel(pose, head, out var bone)) return false;
        var headAt = at + Vector3.Transform(ToVector(bone.Translation) * scale, turn);
        var off = Vector3.Distance(eye, headAt);
        how = $"the camera {off * 100:0} cm from your head";
        return off < 0.3f;
    }

    /// <summary>(The bone update, last) the head and all on it shrunk to nothing - round where it sits on the neck.</summary>
    private unsafe void ApplyPovHead() {
        if(!povHeadTest || SelfActor() is not { } self) { SayPovHead(false, string.Empty); return; }
        var me = self.Address;
        var pose = Pose(me, out _);
        if(pose == null) return;
        var body = BodyFor(me);
        var head = BoneIndex(body, pose, "j_kao");
        if(head < 0 || head >= pose->ModelPose.Length) return;
        var inHead = CameraInHead(me, pose, head, out var how);
        SayPovHead(inHead, how);
        if(!inHead) return;
        var root = BoneAt(pose, head, hkaPose.PropagateOrNot.DontPropagate);
        if(root == null) return;
        const float by = 0.01f;
        var pivot = ToVector(root->Translation);
        foreach(var index in Subtree(body, pose, head)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var at = pivot + (ToVector(bone->Translation) - pivot) * by;
            bone->Translation.X = at.X; bone->Translation.Y = at.Y; bone->Translation.Z = at.Z;
            bone->Scale.X *= by; bone->Scale.Y *= by; bone->Scale.Z *= by;
        }
    }

    private void SayPovHead(bool shrunk, string how) {
        if(shrunk == povHeadShrunk) return;
        povHeadShrunk = shrunk;
        if(LoggingOn) Log.Warning(shrunk ? $"[povhead] head shrunk ({how})" : "[povhead] head back");
    }
}
