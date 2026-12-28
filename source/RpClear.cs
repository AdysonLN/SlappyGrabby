using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using SlappyProps;

namespace SlappyProps {
    /// <summary>How far someone's body comes out, height by height, off the middle of their shoulders and the way their chest faces: for a box, a
    /// pack of six to be held clear of it. In their model's own size.</summary>
    public sealed class BodyRoom {
        internal const int Bins = 32;
        internal const float Tall = .035f, Top = .12f;       // (each bin; where the first one starts, over the shoulders)
        internal readonly float[] Front = new float[Bins], Left = new float[Bins], Right = new float[Bins];   // (nothing there: 0)
        internal const float Gap = .012f;

        internal static int Bin(float y) => (int)MathF.Floor((Top - y) / Tall);
        private static float Most(float[] of, float low, float high) {
            var most = 0f;
            for(var i = Math.Max(0, Bin(high)); i <= Math.Min(Bins - 1, Bin(low)); i++) most = MathF.Max(most, of[i]);
            return most;
        }

        /// <summary>How far they come out ahead between those heights (metres, off the middle of the shoulders).</summary>
        internal float Ahead(float low, float high, float scale) => scale <= 0 ? 0 : Most(Front, low / scale, high / scale) * scale;

        /// <summary>How far out to that side, in the model's own size.</summary>
        internal float Wide(int side, float low, float high) => Most(side == 0 ? Left : Right, low, high);

        /// <summary>Where something held there is to be, to be clear of them (metres, off the middle of the shoulders). side: ahead of them
        /// (-1), or off their left (0) or right (1).</summary>
        internal Vector3 Clear(PropRig rig, float size, Quaternion turn, Vector3 at, float scale, int side) {
            if(rig.Box.Length != 6 || scale <= 0) return at;
            Vector3 low = new(float.MaxValue), high = new(float.MinValue);
            for(var i = 0; i < 8; i++) {
                var corner = new Vector3(rig.Box[(i & 1) * 3], rig.Box[(i >> 1 & 1) * 3 + 1], rig.Box[(i >> 2) * 3 + 2]);
                var is_ = at + Vector3.Transform((corner - rig.Anchor) * size, turn);
                (low, high) = (Vector3.Min(low, is_), Vector3.Max(high, is_));
            }
            float bottom = low.Y / scale, top = high.Y / scale;
            // (+X: their left)
            if(side < 0) return at with { Z = at.Z + MathF.Max(0, (Most(Front, bottom, top) + Gap) * scale - low.Z) };
            return side == 0 ? at with { X = at.X + MathF.Max(0, (Most(Left, bottom, top) + Gap) * scale - low.X) }
                : at with { X = at.X - MathF.Max(0, (Most(Right, bottom, top) + Gap) * scale + high.X) };
        }
    }
}

namespace GrabbySlappy {
    // What's big is held clear of whoever holds it, however they're built: their skin looked over now and then for how far it comes out.
    internal sealed partial class PropHands {
        internal delegate bool SkinMeasure(nint who, SkinCloud cloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> points,
            Func<SkinVertex, bool> keep, List<SkinVertex>? which = null);

        private readonly ConcurrentDictionary<nint, BodyRoom> rpRooms = ByAddress.Shared<BodyRoom>();
        private readonly Dictionary<nint, long> rpBulkAt = ByAddress.Map<long>();
        private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> rpRoomSkin = new();
        private readonly List<SkinVertex> rpRoomVertices = new();

        internal BodyRoom? RpRoomFor(nint who) => rpRooms.GetValueOrDefault(who);

        /// <summary>Held ahead of them on a hand (-1), down at their side (1); neither: 0.</summary>
        internal static int RpBulky(PropRig rig) => rig.Box.Length != 6 ? 0 : rig.Kind switch { "box" or "ashtray" or "gift" => -1, "crate" or "purse" or "dumbbell" or "towel" or "ball" => 1, _ => 0 };

        /// <summary>Small, but had before them in both hands: those go clear of their chest too.</summary>
        internal static bool RpBothHands(Prop p) => p.Rig.Kind is "cutter" or "matchbox" or "match" or "bag" || p.Rig.Burns.Length == 3 && !p.Cut;

        /// <summary>(The UI, every frame) everyone who holds something big, once a second.</summary>
        internal void RpRoomsStep() {
            var now = Environment.TickCount64;
            var (who, limbs, torso) = RpNextRoom(now);
            if(who == 0) return;
            ByAddress.MakeRoom(rpBulkAt, 64, who);
            ByAddress.MakeRoom(rpRooms, 64, who);
            rpBulkAt[who] = now;
            RequestSkin(who);
            if(Skin(who) is { } cloud) RpMeasure(who, cloud, limbs, torso);
        }

        // (one person a frame: both hands and whatever's on their shoulders share that one look)
        private (nint Who, bool Limbs, bool Torso) RpNextRoom(long now) {
            nint who = 0;
            var limbs = false;
            foreach(var item in props.All) {
                var p = item.P;
                if(who != 0 && p.Owner != who) continue;
                if(p.Side == null && p.Worn == 0 || RpBulky(p.Rig) == 0 && !RpBothHands(p)) continue;
                if(who == 0) {
                    var owner = (nint)p.Owner;
                    if(now - rpBulkAt.GetValueOrDefault(owner) < 1000 || !Presence.Has(owner)) continue;
                    who = owner;
                }
                if(p.Rig.Kind == "towel" || p.Rig.Kind == "purse" && (p.Worn > 0 || p.Pose >= PropScene.OverShoulder)) return (who, true, true);
                if(p.Rig.Kind is "purse" or "ball") limbs = true;
            }
            return (who, limbs, false);
        }

        private static bool RoomPoint(SkinVertex v) {
            static bool Leg(SkinVertex v) => v.PartBone.StartsWith("j_asi_a", StringComparison.Ordinal) || v.PartBone.StartsWith("j_asi_b", StringComparison.Ordinal) || v.PartBone.StartsWith("j_kosi", StringComparison.Ordinal) || v.Area is TouchArea.Hips or TouchArea.Legs;
            return v.Kind is ZoneKind.Breasts or ZoneKind.Belly or ZoneKind.Body or ZoneKind.Thighs or ZoneKind.Butt || v.Kind == ZoneKind.Skin && Leg(v);
        }

        // (one look at the clothes as they're worn now, for the room around them and whatever hangs on them)
        private void RpMeasure(nint who, SkinCloud cloud, bool limbs, bool torso) {
            Func<SkinVertex, bool> keep = torso ? static v => RoomPoint(v) || LimbPoint(v) || UpperPoint(v)
                : limbs ? static v => RoomPoint(v) || LimbPoint(v) : RoomPoint;
            if(!others.SkinPoints(who, cloud, rpRoomSkin, keep, rpRoomVertices)) return;
            if(limbs) RpPurseRoom(who);

            var body = BodyFor(who);
            if(!others.CurrentTransform(who, body, "j_ude_a_l", out var left, out _, out _) || !others.CurrentTransform(who, body, "j_ude_a_r", out var right, out _, out _) ||
               !others.CurrentTransform(who, body, "j_sebo_c", out _, out var chest, out _) || !cloud.Rest.TryGetValue("j_sebo_c", out var rest)) return;
            var back = Quaternion.Inverse(Quaternion.Normalize(chest * Quaternion.Inverse(rest.Turn)));
            var middle = (left + right) / 2;
            RpRoomOf(who, middle, back);
            if(torso) RpTorsoOf(who, middle, back);
        }

        private void RpRoomOf(nint who, Vector3 middle, Quaternion back) {
            BodyRoom? room = null;
            for(var i = 0; i < rpRoomSkin.Count; i++) {
                if(!RoomPoint(rpRoomVertices[i])) continue;
                room ??= new BodyRoom();
                var point = rpRoomSkin[i];
                var at = Vector3.Transform(point.Model - middle, back);
                var bin = BodyRoom.Bin(at.Y);
                if(bin is < 0 or >= BodyRoom.Bins || !float.IsFinite(at.X + at.Z)) continue;
                if(point.Kind is ZoneKind.Breasts or ZoneKind.Belly or ZoneKind.Body) room.Front[bin] = MathF.Max(room.Front[bin], at.Z);
                else if(MathF.Abs(at.Z) < .24f) {
                    room.Left[bin] = MathF.Max(room.Left[bin], at.X);
                    room.Right[bin] = MathF.Max(room.Right[bin], -at.X);
                }
            }
            if(room == null) return;
            // (out at once, back in slowly: they breathe, and walk)
            static void Ease(float[] now, float[] was) {
                for(var i = 0; i < now.Length; i++) now[i] = MathF.Max(now[i], was[i] - .012f);
            }
            if(rpRooms.TryGetValue(who, out var had)) {
                Ease(room.Front, had.Front);
                Ease(room.Left, had.Left);
                Ease(room.Right, had.Right);
            }
            rpRooms[who] = room;
        }

        /// <summary>Half way between their shoulders (model).</summary>
        internal static unsafe Vector3 RpMidShoulders(Body body, hkaPose* pose, Vector3 one) =>
            Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var left, out _) && Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var right, out _) ? (left + right) / 2 : one with { X = 0 };

        /// <summary>Where one that's only held is held - off the shoulder, arm lengths, x to its own side - clear of them.</summary>
        private Vector3 RpHeldClear(nint who, int side, Prop p, Vector3 put, float outward, float arm, float scale, Vector3 shoulder) {
            if(p.Rig.Kind == "purse") return RpPurseClear(who, side, p, put, outward, arm, scale, shoulder);
            var how = RpBulky(p.Rig);
            if(how == 0 || p.Held != null || !rpRooms.TryGetValue(who, out var room)) return put;
            var turn = PropScene.IdleTurn(p, outward);
            var at = shoulder + put * arm;                   // (the model's size)
            var clear = room.Clear(p.Rig, p.Size / scale, turn, at, 1, how < 0 ? -1 : side);
            put += (clear - at) / arm;
            // (no further than an arm: what's down at the side comes up a little for it, what's ahead isn't so far out to the side)
            const float most = .955f;
            if(put.Length() <= most) return put;
            if(how > 0) return put with { X = Math.Clamp(put.X, -.6f, .6f), Y = -MathF.Sqrt(MathF.Max(.05f, most * most - MathF.Min(.36f, put.X * put.X) - put.Z * put.Z)) };
            return put with { Z = MathF.Sqrt(MathF.Max(.05f, most * most - put.X * put.X - put.Y * put.Y)) };
        }
    }
}
