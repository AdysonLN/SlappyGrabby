using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aftertouch.Render;
using Dalamud.Bindings.ImGui;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;
using static GrabbySlappy.LeanSpots;

namespace GrabbySlappy;

// Where to look, and what of someone's skin can be in the way. Shared with props and the body that steps up.
internal sealed class LeanView(Overlay overlay, StandIns standIns) {
    private long leanLooks;                                      // (when it was last looked for)
    internal long LastLook => leanLooks;
    internal void Look(long now) => leanLooks = now;
    internal void LookedAt(long at) => leanLooks = Math.Max(leanLooks, at);
    internal void LeanReached() => LookedAt(Environment.TickCount64 - 250);

    private static Vector2 SurfaceUv(Vector2 mouse) { var view = ImGui.GetMainViewport(); return (mouse - view.Pos) / view.Size; }

    /// <summary>The wider look asked for: from you to the spot.</summary>
    private static (Vector2 At, float Radius)? LeanWideWish(nint me, Vector3 at, float tall, Vector3 camera) {
        if(!Root(me, out var rootAt, out _, out var rootScale)) return null;
        var middle = new Vector3((rootAt.X + at.X) / 2, rootAt.Y + .65f * rootScale.Y, (rootAt.Z + at.Z) / 2);
        if(!GameGui.WorldToScreen(middle, out var on)) return null;
        return (SurfaceUv(on), Math.Clamp((new Vector2(rootAt.X - at.X, rootAt.Z - at.Z).Length() / 2 + .28f) * tall / MathF.Max(Vector3.Distance(camera, middle), .5f), .04f, .6f));
    }

    /// <summary>A place that's there without the mouse on it, and what's between you and it.</summary>
    internal void LookAt(nint me, Vector3 at, Vector2 on) {
        overlay.Show(OverlayLayer.Surface, new SurfaceWish(SurfaceUv(on), .05f, at, leanLooks, OverlayView()));
        LeanLookWide(me, at);
    }

    internal void LeanLookWide(nint me, Vector3 at) {
        if(overlay.Wish is not { } wish || RpViewNow() is not { } through || !CameraPosition(out var camera)) return;
        if(LeanWideWish(me, at, new Vector3(through.M12, through.M22, through.M32).Length() / 2, camera) is { } wide) overlay.Show(OverlayLayer.Surface, wish with { Wide = wide });
    }

    /// <summary>Someone, as they stand there: from each bone to the next (the world's), and how thick round it.</summary>
    internal (Vector3 A, Vector3 B, float Thick)[] LeanSkinOf(nint who) {
        if(!leanSkins.TryGetValue(who, out var its)) {
            ByAddress.MakeRoom(leanSkins, 64, who);
            leanSkins[who] = its = new LeanSkin();
        }
        if(its.Frame != renderFrame) (its.Frame, its.Skin) = (renderFrame, LeanSkinMade(who, its));
        return its.Skin;
    }
    private readonly Dictionary<nint, LeanSkin> leanSkins = ByAddress.Map<LeanSkin>();   // (asked for more than once a frame)

    /// <summary>Someone's skin, and what of it stays as it is from frame to frame: which bones there's flesh between, and how thick. By their skeleton.</summary>
    private sealed class LeanSkin {
        public int Frame = -1;
        public (Vector3 A, Vector3 B, float Thick)[] Skin = Array.Empty<(Vector3, Vector3, float)>(), Room = Array.Empty<(Vector3, Vector3, float)>();   // (written over each frame: nobody keeps it)
        private nint draw, skeleton, named;
        private short[] parents = Array.Empty<short>();
        public (int Parent, int Bone, float Flesh)[] Between = Array.Empty<(int, int, float)>();
        /// <summary>It's still that skeleton: drawn anew, or another one made where that was, it isn't.</summary>
        public bool Of(nint draw, nint skeleton, nint named, ReadOnlySpan<short> parents) => draw == this.draw && skeleton == this.skeleton && named == this.named && parents.SequenceEqual(this.parents);
        public void Take(nint draw, nint skeleton, nint named, ReadOnlySpan<short> parents, (int, int, float)[] between) => (this.draw, this.skeleton, this.named, this.parents, Between) = (draw, skeleton, named, parents.ToArray(), between);
    }

    private static unsafe (Vector3 A, Vector3 B, float Thick)[] LeanSkinMade(nint who, LeanSkin its) {
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase || ModelPose((nint)draw, out var skeleton) is var pose && pose == null) return Array.Empty<(Vector3, Vector3, float)>();
        var root = skeleton->Transform;
        var (at, turn, scale) = ((Vector3)root.Position, (Quaternion)root.Rotation, (Vector3)root.Scale);
        var bones = Math.Min(Math.Min(pose->Skeleton->ParentIndices.Length, pose->ModelPose.Length), pose->Skeleton->Bones.Length);
        if(bones <= 0) return Array.Empty<(Vector3, Vector3, float)>();
        var parents = new ReadOnlySpan<short>(pose->Skeleton->ParentIndices.Data, bones);
        if(!its.Of((nint)draw, (nint)pose->Skeleton, (nint)pose->Skeleton->Bones.Data, parents)) {
            var between = new List<(int, int, float)>(bones);
            for(var i = 1; i < bones; i++) {
                if(parents[i] < 0) continue;
                // (as thick as the one it goes from: the forearm's from the elbow's bone to the hand's. A face is in the head)
                var flesh = LeanFlesh(pose->Skeleton->Bones[parents[i]].Name.String ?? string.Empty);
                if(flesh > 0) between.Add((parents[i], i, flesh));
            }
            its.Take((nint)draw, (nint)pose->Skeleton, (nint)pose->Skeleton->Bones.Data, parents, between.ToArray());
        }
        Vector3 Bone(int i) { var b = pose->ModelPose[i].Translation; return at + Vector3.Transform(new Vector3(b.X, b.Y, b.Z) * scale, turn); }
        var all = LeanRoomFor(ref its.Room, its.Between.Length);
        var n = 0;
        foreach(var (parent, bone, flesh) in its.Between) {
            Vector3 a = Bone(parent), b = Bone(bone);
            if(Vector3.DistanceSquared(a, b) <= .6f) all[n++] = (a, b, flesh * MathF.Max(scale.Y, .05f));
        }
        // (as many as last frame, nearly always)
        var skin = LeanRoomFor(ref its.Skin, n);
        Array.Copy(all, skin, n);
        return skin;
    }

    /// <summary>On somebody else: not where they are, near enough. The one whose hand it is isn't in their own way.</summary>
    internal bool LeanOnSomeone(nint me, Vector3 spot) {
        foreach(var who in Objects) {
            if(who.Address == me || who.ObjectKind is not (ObjectKind.Pc or ObjectKind.BattleNpc or ObjectKind.EventNpc or ObjectKind.Companion or ObjectKind.Mount) || Vector3.DistanceSquared(who.Position, spot) > 9 || standIns.IsOne(who.Address)) continue;
            foreach(var (a, b, thick) in LeanSkinOf(who.Address)) if(SegmentTo(spot, a, b) < thick) return true;
        }
        return false;
    }
}
