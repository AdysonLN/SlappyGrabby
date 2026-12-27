using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>The ghost of one hand (or elbow, foot, knee), for the card to pose: its mesh made once and kept, its bones each time. One that can't be
/// made isn't tried again, till the skin's another. By one thread at a time.</summary>
/// <param name="name">What it's for, as the work beside the frame is called.</param>
/// <param name="grow">How far past the skin (metres).</param>
internal sealed class GhostKept(string name, float grow = 0f) {
    /// <summary>One mesh made beside the frame. A hand may change skins. A prop keeps one mesh for each shape.</summary>
    internal sealed class Shape(string what, Func<CancellationToken, GhostSkinMesh?> make) {
        private Task<GhostSkinMesh?>? making = Background.Run(what, make);
        private GhostSkinMesh? mesh;
        private GhostSkinPose? pose;

        /// <summary>True when the work has ended, even if it yielded no mesh.</summary>
        internal bool Finished(out GhostSkinMesh? result, out AggregateException? error) {
            error = null;
            if(making is { IsCompleted: true } made) {
                making = null;
                if(made.IsCompletedSuccessfully) mesh = made.Result;
                else error = made.Exception;
            }
            result = mesh;
            return making == null;
        }

        // (a turn or a change of size leaves the pose already shown alone)
        internal GhostSkinPose? OnBone(Matrix4x4 bone) {
            if(!Finished(out var ready, out _) || ready == null) return null;
            if(pose == null || pose.Bones[0] != bone) pose = new GhostSkinPose(ready, [bone]);
            return pose;
        }
    }

    private GhostSkinMesh? mesh;
    private Shape? work;
    private (GhostHandMesh[][] From, int[] Known) workOf, none = ([], []);   // (whose mesh is being made; whose can't be)
    private readonly GhostMesh capture = new();
    private readonly Dictionary<string, Matrix4x4> captureBones = new();

    /// <summary>The bones as they are in a pose now. False: none of them there.</summary>
    internal unsafe bool Capture(GhostHandMesh[] meshes, SkinCloud cloud, Body body, PoseView pose, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) {
        capture.Clear();
        return CaptureGhostSkin(capture, meshes, cloud, body, pose, rootAt, rootTurn, rootScale, Matrix4x4.Identity, true, captureBones);
    }

    /// <summary>What was captured last, round a point in the world. Null: its mesh isn't there - being made, or it can't be - or there's no number for a bone.</summary>
    internal GhostSkinPose? Posed(Vector3 anchor) => Beside(capture.Skins) is { } its && GhostSkinBonesOf(its, capture.Skins, anchor, out var bones) ? new GhostSkinPose(its, bones) : null;

    /// <summary>The mesh for these, made beside the frame. Null: not yet, or never.</summary>
    internal GhostSkinMesh? Beside(IReadOnlyList<GhostSkin> skins) {
        if(work != null && work.Finished(out var made, out var error)) {
            work = null;
            if(made != null) mesh = made;
            else {
                none = workOf;
                if(error != null) Log.Warning(error, $"[hands] {new OurText(name)} couldn't be made");
            }
        }
        if(mesh != null && GhostSkinFits(mesh, skins)) return mesh;
        if(work == null && !Is(none, skins)) {
            workOf = Of(skins);
            // (its own copy: the bones here are the next pose's by then)
            var now = new GhostSkin[skins.Count];
            for(var i = 0; i < now.Length; i++) {
                var skin = skins[i];
                now[i] = skin with { Bones = new(skin.Bones) };
            }
            work = new Shape(name, _ => MakeGhostSkin(now, grow));
        }
        return null;
    }

    /// <summary>The mesh for these, made here and now. Null: it can't be.</summary>
    internal GhostSkinMesh? Here(IReadOnlyList<GhostSkin> skins) {
        if(mesh != null && GhostSkinFits(mesh, skins)) return mesh;
        if(Is(none, skins)) return null;
        if(MakeGhostSkin(skins, grow) is { } made) return mesh = made;
        none = Of(skins);
        return null;
    }

    private static (GhostHandMesh[][], int[]) Of(IReadOnlyList<GhostSkin> skins) => (skins.Select(skin => skin.Meshes).ToArray(), skins.Select(skin => skin.Bones.Count).ToArray());
    private static bool Is((GhostHandMesh[][] From, int[] Known) one, IReadOnlyList<GhostSkin> skins) {
        if(one.From.Length != skins.Count || skins.Count == 0) return false;
        for(var h = 0; h < skins.Count; h++) if(!ReferenceEquals(one.From[h], skins[h].Meshes) || one.Known[h] != skins[h].Bones.Count) return false;
        return true;
    }
}
