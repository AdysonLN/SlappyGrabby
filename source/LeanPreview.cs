using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aftertouch.Render;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

    // ---- the preview: your own hand's ghost, put there
/// <summary>Poses and renders a ghost hand preview showing where a hand will rest when leaning on a surface.</summary>
internal sealed class LeanPreview(Settings config, Leans leans, LeanPicker picker, Grips grips, PropHands propHands, HandPoser handPoser,
    Overlay overlay, GhostPicture ghosts) {
    private float leanGhostLit;
    private int leanGhostSide = -1;
    private hkQsTransformf[] leanGhostPose = Array.Empty<hkQsTransformf>();
    private readonly PreviewHand[] leanGhosts = { new(0), new(1) };

    // Only the bones that draw this hand count, after the fingers have been put on the surface.
    private sealed class PreviewHand(int side) {
        private readonly GhostKept ghost = new("leaning hand's ghost");
        private (int Read, GhostHandMesh[] Meshes, Dictionary<string, int> Names) source;
        private (int Index, bool Known, hkQsTransformf Was)[] bones = [];
        private (Vector3 At, Quaternion Turn, Vector3 Scale)? root;
        private Vector3 around;
        private NativeGhostGeometry? shown;

        internal bool Capture(SkinCloud cloud, Body body, PoseView pose, Vector3 at, Quaternion turn, Vector3 scale) {
            var meshes = cloud.GhostHand[side];
            var names = BoneNames(body, pose);
            if(source != (cloud.Read, meshes, names)) {
                var used = new HashSet<int>();
                foreach(var mesh in meshes) foreach(var name in mesh.Bones)
                    if(cloud.Rest.ContainsKey(name) && names.TryGetValue(name, out var index)) used.Add(index);
                bones = used.Select(i => (i, false, default(hkQsTransformf))).ToArray();
                source = (cloud.Read, meshes, names);
                root = null;
            }
            foreach(ref var bone in bones.AsSpan()) {
                var known = PeekModel(pose, bone.Index, out var now);
                if(known == bone.Known && (!known || Skeletons.Same(bone.Was, now))) continue;
                (bone.Known, bone.Was) = (known, now);
                root = null;
            }
            if(root == (at, turn, scale)) return true;
            root = null;
            shown = null;
            if(!ghost.Capture(meshes, cloud, body, pose, at, turn, scale)) return false;
            root = (at, turn, scale);
            return true;
        }

        internal NativeGhostGeometry? Posed(Vector3 anchor) {
            if(shown != null && around == anchor) return shown;
            // The mesh may still be in the making even when the pose hasn't changed.
            if(ghost.Posed(anchor) is not { } skin) return null;
            around = anchor;
            return shown = new NativeGhostGeometry(-2 - side, skin);
        }
    }

    /// <summary>(The bone update) the ghost's bones: a copy of yours, that hand put there.</summary>
    internal void LeanGhost() {
        var now = Environment.TickCount64;
        var wish = picker.Wish;
        var on = wish != null && now - wish.At < 120 && config.ShowHandPreview && ghosts.PictureOn && overlay.Up;
        var dt = Math.Clamp(lastDt, 0, .1f);
        // (one hand to the other: out first)
        if(on && wish!.Side != leanGhostSide) { if(leanGhostLit < .1f) { leanGhostSide = wish.Side; leanGhostLit = 0; } else on = false; }
        leanGhostLit += ((on ? 1 : 0) - leanGhostLit) * (1 - MathF.Exp(-20 * dt));
        if(!on) { if(leanGhostLit < .04f) overlay.Hide(OverlayLayer.Lean); return; }
        try { LeanGhostPose(wish!, now); } catch(Exception ex) { picker.HideWish(); overlay.Hide(OverlayLayer.Lean); Log.Warning(ex, "[hands] the preview on an object"); }
    }

    /// <summary>A hand put there with its whole arm, straight, as one piece: some of its skin hangs from the forearm's bones - left behind, that was
    /// drawn out into an arm. (Past the wrist it fades, as in any preview.)</summary>
    private unsafe bool LeanGhostPut(Body body, PoseView pose, int side, int upper, int hand, Vector3 wristTo, Vector3 fingersTo, Vector3 palmTo, HashSet<int> touched) {
        ResetToReference(body, pose, upper, touched);
        if(!Read(pose, hand, out var wrist, out _) || !handPoser.PalmNormal(body, pose, side, out var palm, out var fingers, out _)) return false;
        RotateSubtree(body, pose, upper, wrist, TurnFrame(Vector3.Normalize(fingers), Vector3.Normalize(palm), fingersTo, palmTo), touched);
        MoveSubtree(body, pose, upper, wristTo - wrist, touched);
        return true;
    }

    private unsafe void LeanGhostPose(LeanPicker.LeanWish wish, long now) {
        if(leans.Self is not { } me || Pose(me.Address, out _) is var source && (source == null || source->ModelInSync == 0) || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale) ||
           Skin(me.Address) is not { } cloud || cloud.GhostHand[wish.Side].Length == 0) return;
        var arm = propHands.RpArmOf(me.Address, wish.Side);
        if(arm == null && wish.Plan.Thick > 0) return;
        var count = source->ModelPose.Length;
        if(count is <= 0 or > 4096) return;
        if(leanGhostPose.Length < count) leanGhostPose = new hkQsTransformf[count];
        new ReadOnlySpan<hkQsTransformf>(source->ModelPose.Data, count).CopyTo(leanGhostPose);
        var body = HandBody(me.Address);
        var (side, plan) = (wish.Side, wish.Plan);
        var s = SideName[side];
        fixed(hkQsTransformf* storage = leanGhostPose) {
            var scratch = *source;
            scratch.ModelPose.Data = storage;
            var copy = PoseView.Copy(&scratch);
            int upper = BoneIndex(body, copy, $"j_ude_a_{s}"), hand = BoneIndex(body, copy, $"j_te_{s}");
            if(upper < 0 || hand < 0) return;
            using var lent = Spare.Set(out HashSet<int> touched);
            var toModel = Quaternion.Inverse(rootTurn);
            if(!LeanGhostPut(body, copy, side, upper, hand, Vector3.Transform(plan.Wrist - rootAt, toModel) / rootScale, Vector3.Transform(plan.HandWay, toModel), Vector3.Transform(plan.PalmWay, toModel), touched)) return;
            if(propHands.RpFormOf(body, copy, side) is { } form) {
                var shape = plan.Thick > 0 && arm is { } held ? grips.For(LeanRoundHow(plan.Thick), held.Form ?? form, held.HandLength * held.WorldScale, 1, 0).Shape : null;
                handPoser.PoseSignFingers(body, copy, side, shape ?? plan.PreviewShape(form), touched);
            }
            if(!leanGhosts[side].Capture(cloud, body, copy, rootAt, rootTurn, rootScale)) return;
        }
        if(leanGhosts[side].Posed(plan.At) is not { } geometry) return;
        var pulse = wish.Far ? .45f + .55f * (.5f + .5f * MathF.Sin(now % 800 / 800f * MathF.Tau)) : 1f;
        ghosts.ShowGhost(OverlayLayer.Lean, geometry, plan.At,
            new Vector4(wish.Far ? config.HandPreviewFarColor : config.HandPreviewColor, .66f * leanGhostLit * pulse), now);
    }
}
