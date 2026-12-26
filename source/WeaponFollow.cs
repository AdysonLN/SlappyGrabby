using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// A weapon goes with the limb it's on: the game puts it on its bone (in the hand, on the back, at the hip) before we move
// that bone, so it was left hanging where the hand had been. So: how each sits on its limb, noted before anything of ours
// - and once all of ours is done, sat just so on that limb where it's ended up. Whatever moved it: a grab, a drink, a slap,
// a carry, a lean; drawn or put away; yours and everyone's.
public sealed partial class Plugin {
    internal sealed class WeaponSeat {
        public nint Owner;
        public int Bone = -1;                                // (the limb's)
        public Vector3 At, LeftAt;                           // (on the limb: in its own frame, the world's metres. Left: where we last put it)
        public Quaternion Turn = Quaternion.Identity, LeftTurn = Quaternion.Identity;
        public bool Left;
        public int Frame;
    }
    private readonly Dictionary<nint, WeaponSeat> weaponSeats = new();
    private Action<nint>? weaponsNoted;
    private readonly List<nint> weaponModels = new();

    // (NPCs being carried: their weapons out of sight - put back once they're down)
    private readonly HashSet<nint> weaponsHidden = ByAddress.Set();

    private unsafe void HideCarriedWeapons() {
        if(carryNow.Length == 0 && weaponsHidden.Count == 0) return;
        using var lent = Spare.Set(out HashSet<nint> now);
        foreach(var c in carryNow) {
            var who = c.Carried;
            if(who == 0 || !ObjectAlive(who)) continue;
            if(((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc) continue;
            now.Add(who);
            SetWeaponsShown(who, false);
        }
        foreach(var who in weaponsHidden) if(!now.Contains(who) && ObjectAlive(who)) SetWeaponsShown(who, true);
        weaponsHidden.Clear();
        weaponsHidden.UnionWith(now);
    }

    internal static unsafe void SetWeaponsShown(nint actor, bool shown) {
        var character = (GameCharacter*)actor;
        foreach(var slot in character->DrawData.WeaponData)
            if(slot.Weapon != null) slot.Weapon->CharacterBase.DrawObject.IsVisible = shown;
    }

    /// <summary>What's hung on them: the weapons in their slots, and whatever else is on their model the same way.</summary>
    internal static unsafe void WeaponsOf(nint actor, List<nint> models) {
        models.Clear();
        var character = (GameCharacter*)actor;
        foreach(var slot in character->DrawData.WeaponData) if(slot.Weapon != null) models.Add((nint)(&slot.Weapon->CharacterBase));
        if(character->GameObject.DrawObject == null) return;
        var owner = &character->GameObject.DrawObject->Object;
        var seen = 0;
        foreach(var child in owner->ChildObjects) {
            if(++seen > 32) break;
            if(child->ParentObject == owner && child->GetObjectType() == ObjectType.CharacterBase && !models.Contains((nint)child)) models.Add((nint)child);
        }
    }

    /// <summary>The limb it's on: the bone the game hung it on - or, that being one just for weapons, what that one's on.</summary>
    internal static unsafe int WeaponLimb(CharacterBase* model, FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton* owner, hkaPose* pose) {
        ref var hung = ref model->Attach;
        if(hung.ExecuteType == 0 || hung.OwnerSkeleton != owner || owner == null || hung.AttachmentCount is < 1 or > 8 || hung.SkeletonBoneAttachments == null) return -1;
        var on = hung.SkeletonBoneAttachments[0].BoneIndexMask;
        int bone = on.BoneIdx, count = Math.Min(pose->Skeleton->Bones.Length, pose->Skeleton->ParentIndices.Length);
        if(on.PartialSkeletonIdx != 0 || bone >= count) return -1;
        for(var k = 0; k < 4 && BoneName.Has(BoneText(pose, bone), "buki"); k++) {
            int parent = pose->Skeleton->ParentIndices[bone];
            if(parent < 0 || parent >= count) break;
            bone = parent;
        }
        return bone;
    }

    private static readonly string[] WeaponLimbs = { "j_te_r", "j_te_l", "j_ude_b_r", "j_ude_b_l", "j_sebo_c", "j_kosi" };
    internal static unsafe byte* BoneText(hkaPose* pose, int bone) => (byte*)((nint)pose->Skeleton->Bones[bone].Name.StringAndFlag & ~1);

    /// <summary>Which bones those are in that skeleton: looked for once.</summary>
    private unsafe int[] WeaponLimbsOf(hkaPose* pose) {
        var rig = Skeletons.Of(pose);
        if(rig.WeaponLimbs is { } known) return known;
        var limbs = new List<int>();
        for(var i = 0; i < pose->Skeleton->Bones.Length; i++) if(BoneName.IsOne(BoneText(pose, i), WeaponLimbs)) limbs.Add(i);
        return rig.WeaponLimbs = limbs.ToArray();
    }
    private unsafe int WeaponNearest(nint actor, hkaPose* pose, Vector3 at) {
        var (best, least) = (-1, .45f);
        foreach(var i in WeaponLimbsOf(pose))
            if(WeaponLimbAt(actor, pose, i, out var limb, out _) && Vector3.Distance(limb, at) is var far && far < least) (best, least) = (i, far);
        return best;
    }

    /// <summary>Where that limb is (the world's).</summary>
    internal static unsafe bool WeaponLimbAt(nint actor, hkaPose* pose, int bone, out Vector3 at, out Quaternion turn) {
        (at, turn) = (default, Quaternion.Identity);
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale) || !Read(pose, bone, out var own, out var ownTurn)) return false;
        (at, turn) = (rootAt + Vector3.Transform(own * rootScale, rootTurn), Quaternion.Normalize(rootTurn * ownTurn));
        return float.IsFinite(at.X + at.Y + at.Z) && float.IsFinite(turn.X + turn.Y + turn.Z + turn.W);
    }

    /// <summary>(Before anything of ours) from here on each body is noted before it's first posed: WeaponsNoteOf.</summary>
    private void WeaponsNote() {
        // (put away, or whoever had it gone: only those let go of. All of them at once, past so many, and with more than that about nobody's
        // weapon went with their hand any more)
        if(weaponSeats.Count > 256) foreach(var (pointer, seat) in weaponSeats) if(seat.Frame != renderFrame - 1) weaponSeats.Remove(pointer);
        FirstTouch.Begin(weaponsNoted ??= WeaponsNoteOf);
    }

    /// <summary>(In whatever asks for their pose first: a failure here isn't its.) Our loose models are nobody, they've no weapons to read.</summary>
    private void WeaponsNoteOf(nint who) {
        if(LooseModels.IsLooseBody(who)) return;
        using var _ = Time("weapons: noted");
        var stance = previewStance;   // (where they stand, not where a hand's tried from: HandPreview.cs)
        previewStance = null;
        try { WeaponsSeat(who); } catch(Exception ex) { frameLists?.Bones.Say("weapons couldn't be noted", "weapons", ex); } finally { previewStance = stance; }
    }

    /// <summary>How each of their weapons sits on its limb, as the game's put it.</summary>
    private unsafe void WeaponsSeat(nint who) {
        var pose = Pose(who, out var skeleton);
        if(pose == null || pose->ModelInSync == 0) return;
        WeaponsOf(who, weaponModels);
        foreach(var pointer in weaponModels) {
            var model = (CharacterBase*)pointer;
            if(model->Skeleton == null) continue;
            Vector3 at = model->Skeleton->Transform.Position;
            Quaternion turn = model->Skeleton->Transform.Rotation;
            var bone = WeaponLimb(model, skeleton, pose);
            // (it doesn't say: the one it was on, left as we put it - or the nearest)
            if(bone < 0) bone = weaponSeats.TryGetValue(pointer, out var was) && was.Owner == who && was.Left ? was.Bone : WeaponNearest(who, pose, at);
            if(bone < 0 || !float.IsFinite(at.X + at.Y + at.Z + turn.W) || !WeaponLimbAt(who, pose, bone, out var limbAt, out var limbTurn)) { weaponSeats.Remove(pointer); continue; }
            if(LoggingOn && !weaponSeats.ContainsKey(pointer)) Log.Trace("weapon", $"{pointer:X} on {pose->Skeleton->Bones[bone].Name.String}, {Vector3.Distance(at, limbAt):0.00} m from it (type {model->Attach.ExecuteType}, {model->Attach.AttachmentCount} bones)");
            if(!weaponSeats.TryGetValue(pointer, out var seat) || seat.Owner != who || seat.Bone != bone) weaponSeats[pointer] = seat = new WeaponSeat { Owner = who, Bone = bone };
            seat.Frame = renderFrame;
            // (just as we left it: the game hasn't put it anywhere since. It sits as it sat)
            if(seat.Left && Vector3.DistanceSquared(at, seat.LeftAt) < 1e-10f && MathF.Abs(Quaternion.Dot(turn, seat.LeftTurn)) > .999999f) continue;
            var back = Quaternion.Inverse(limbTurn);
            (seat.At, seat.Turn, seat.Left) = (Vector3.Transform(at - limbAt, back), Quaternion.Normalize(back * turn), false);
        }
    }

    /// <summary>(After all of ours) each sat on its limb as it was, where that is by now.</summary>
    private unsafe void WeaponsFollow() {
        FirstTouch.End();
        foreach(var (pointer, seat) in weaponSeats) {
            if(seat.Frame != renderFrame) continue;
            var pose = Pose(seat.Owner, out _);
            var model = (CharacterBase*)pointer;
            if(pose == null || pose->ModelInSync == 0 || model->Skeleton == null || !WeaponLimbAt(seat.Owner, pose, seat.Bone, out var limbAt, out var limbTurn)) continue;
            var at = limbAt + Vector3.Transform(seat.At, limbTurn);
            var turn = Quaternion.Normalize(limbTurn * seat.Turn);
            Vector3 isAt = model->Skeleton->Transform.Position;
            Quaternion isTurn = model->Skeleton->Transform.Rotation;
            // (nothing of ours moved that limb: left alone)
            if(Vector3.DistanceSquared(at, isAt) < 1e-8f && MathF.Abs(Quaternion.Dot(turn, isTurn)) > .99999f) continue;
            model->Skeleton->Transform.Position = at;
            model->Skeleton->Transform.Rotation = turn;
            model->DrawObject.Object.Position = at;
            model->DrawObject.Object.Rotation = turn;
            (seat.LeftAt, seat.LeftTurn, seat.Left) = (at, turn, true);
        }
    }
}

internal sealed partial class Rig {
    internal int[]? WeaponLimbs;
}
