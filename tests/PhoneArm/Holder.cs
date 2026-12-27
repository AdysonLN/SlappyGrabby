using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy.Tests;

/// <summary>Somebody with a phone, as the plugin finds them in the game's memory: a rig read from the game (tests/ArmReach/rig.txt) with whole
/// fingers, the arms' helpers, legs and a face with eyes added - and moved about, every joint of it, as an animation would.</summary>
internal sealed unsafe class Holder {
    internal readonly nint Address;
    internal readonly hkaPose* Pose;
    private readonly hkaPose* face;
    private readonly Skeleton* skeleton;
    private readonly List<(string Name, int Parent, Vector3 At, Quaternion Turn)> bones = [];
    private readonly List<(string Name, int Parent, Vector3 At, Quaternion Turn)> onFace = [];

    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    private static Vector3 V(string s) { var p = s.Split(','); return new(F(p[0]), F(p[1]), F(p[2])); }
    private static Quaternion Q(string s) { var p = s.Split(','); return Quaternion.Normalize(new Quaternion(F(p[0]), F(p[1]), F(p[2]), F(p[3]))); }
    // (never freed: the plugin may still look)
    private static T* Room<T>(int count) where T : unmanaged { var at = (T*)NativeMemory.AlignedAlloc((nuint)(sizeof(T) * count), 16); NativeMemory.Clear(at, (nuint)(sizeof(T) * count)); return at; }
    private static void Put(ref hkQsTransformf t, Vector3 at, Quaternion turn) {
        (t.Translation.X, t.Translation.Y, t.Translation.Z) = (at.X, at.Y, at.Z);
        (t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
        (t.Scale.X, t.Scale.Y, t.Scale.Z) = (1, 1, 1);
    }

    /// <param name="size">Its bones' lengths against the rig's.</param>
    /// <param name="scale">The whole of it, by its root: how the game makes people taller.</param>
    /// <param name="bare">Two joints to a finger, no helpers, one eye: what an odd skeleton lacks.</param>
    internal Holder(nint address, Vector3 at, float yaw, float size, float scale, bool bare) {
        Address = address;
        var number = new Dictionary<int, int>();
        foreach(var line in File.ReadLines(Path.Combine(Headless.Meta("Here"), "..", "ArmReach", "rig.txt"))) {
            var p = line.Split('|');
            if(p[0] != "bone") continue;
            number[int.Parse(p[1])] = bones.Count;
            bones.Add((p[2], number.TryGetValue(int.Parse(p[3]), out var up) ? up : -1, V(p[4]), Q(p[5])));
        }
        int Of(string name) => bones.FindIndex(b => b.Name == name);
        foreach(var s in new[] { "l", "r" }) {
            var (index, middle, little) = (bones[Of($"j_hito_a_{s}")], bones[Of($"j_naka_a_{s}")], bones[Of($"j_ko_a_{s}")]);
            bones.Add(($"j_kusu_a_{s}", Of($"j_te_{s}"), (middle.At + little.At) / 2, middle.Turn));
            foreach(var f in new[] { "hito", "naka", "kusu", "ko" }) {
                var on = Vector3.Transform(Vector3.Normalize(middle.At), Quaternion.Inverse(bones[Of($"j_{f}_a_{s}")].Turn));
                bones.Add(($"j_{f}_b_{s}", Of($"j_{f}_a_{s}"), on * .034f, Quaternion.Identity));
                if(!bare) bones.Add(($"iv_{f}_c_{s}", Of($"j_{f}_b_{s}"), on * .021f, Quaternion.Identity));
            }
            bones.Add(($"j_oya_a_{s}", Of($"j_te_{s}"), index.At * .3f + (index.At - little.At) * .35f, Quaternion.Identity));
            bones.Add(($"j_oya_b_{s}", Of($"j_oya_a_{s}"), index.At * .35f + (index.At - little.At) * .25f, Quaternion.Identity));
            if(!bare)
                foreach(var (name, on, along) in new[] { ("n_hkata", "j_ude_a_", 0f), ("n_hhiji", "j_ude_b_", 0f), ("n_hte", "j_ude_b_", .19f) })
                    bones.Add(($"{name}_{s}", Of(on + s), new(along, 0, 0), Quaternion.Identity));
            foreach(var (bone, above, along, bend) in new[] { ("b", "a", .356139f, .02166f), ("c", "b", .061938f, .042748f), ("d", "c", .393851f, -.497227f), ("e", "d", .117556f, -.309016f) })
                bones.Add(($"j_asi_{bone}_{s}", Of($"j_asi_{above}_{s}"), new(along, 0, 0), new Quaternion(0, 0, bend, MathF.Sqrt(1 - bend * bend))));
        }
        var rest = Stood(bones, null);
        var head = rest[Of("j_kao")];
        (string, int, Vector3, Quaternion) OnHead(string name, Vector3 off) => (name, 0, Vector3.Transform(off, Quaternion.Inverse(head.Turn)), Quaternion.Normalize(Quaternion.Inverse(head.Turn) * Quaternion.CreateFromYawPitchRoll(.3f, .2f, .1f)));
        onFace.Add(("j_kao", -1, head.At, head.Turn));
        onFace.Add(OnHead("j_f_eye_l", new(.031f, .034f, .062f)));
        if(!bare) onFace.Add(OnHead("j_f_eye_r", new(-.031f, .034f, .062f)));
        onFace.Add(("j_f_iris_l", 1, new(.002f, .001f, .011f), Quaternion.Identity));
        for(var i = 0; i < bones.Count; i++) bones[i] = bones[i] with { At = bones[i].At * size };
        for(var i = 0; i < onFace.Count; i++) onFace[i] = onFace[i] with { At = onFace[i].At * size };

        Pose = Made(bones);
        face = Made(onFace);
        var parts = Room<PartialSkeleton>(2);
        parts[0].HavokPoses[0] = (ulong)Pose;
        parts[1].HavokPoses[0] = (ulong)face;
        parts[1].ConnectedParentBoneIndex = (short)Of("j_kao");
        skeleton = Room<Skeleton>(1);
        skeleton->PartialSkeletons = parts;
        skeleton->PartialSkeletonCount = 2;
        skeleton->Transform.Position = at;
        skeleton->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        skeleton->Transform.Scale = new Vector3(scale);
        var calls = Room<nint>(256);
        for(var i = 0; i < 256; i++) calls[i] = (nint)(delegate* unmanaged<nint, nint>)&Zero;
        var table = (CharacterBase.CharacterBaseVirtualTable*)calls;
        *(nint*)&table->GetObjectType = (nint)(delegate* unmanaged<nint, ObjectType>)&IsCharacter;
        *(nint*)&table->GetModelType = (nint)(delegate* unmanaged<nint, CharacterBase.ModelType>)&IsHuman;
        var drawn = (CharacterBase*)Room<Human>(1);
        *(nint**)drawn = calls;
        drawn->Skeleton = skeleton;
        ((DrawObject*)drawn)->IsVisible = true;
        ((GameObject*)Address)->DrawObject = (DrawObject*)drawn;
        Headless.Asked(typeof(hkaPose), "GetSyncedPoseModelSpace", (nint)(delegate* unmanaged<hkaPose*, nint>)&All);
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone);
        Move(_ => Quaternion.Identity, default);
    }

    private static hkaPose* Made(List<(string Name, int Parent, Vector3 At, Quaternion Turn)> bones) {
        var n = bones.Count;
        var rig = Room<hkaSkeleton>(1);
        var pose = Room<hkaPose>(1);
        var named = Room<hkaBone>(n);
        var parents = Room<short>(n);
        hkQsTransformf* rest = Room<hkQsTransformf>(n), model = Room<hkQsTransformf>(n), local = Room<hkQsTransformf>(n);
        for(var i = 0; i < n; i++) {
            var text = Encoding.UTF8.GetBytes(bones[i].Name + "\0");
            var there = Room<byte>(text.Length);
            text.CopyTo(new Span<byte>(there, text.Length));
            *(nint*)&named[i].Name = (nint)there;
            parents[i] = (short)bones[i].Parent;
            Put(ref rest[i], bones[i].At, bones[i].Turn);
            local[i] = rest[i];
        }
        rig->Bones.Data = named; rig->Bones.Length = n;
        rig->ReferencePose.Data = rest; rig->ReferencePose.Length = n;
        rig->ParentIndices.Data = parents; rig->ParentIndices.Length = n;
        pose->ModelPose.Data = model; pose->ModelPose.Length = n;
        pose->LocalPose.Data = local; pose->LocalPose.Length = n;
        pose->Skeleton = rig;
        pose->ModelInSync = 1;
        return pose;
    }

    private static (Vector3 At, Quaternion Turn)[] Stood(List<(string Name, int Parent, Vector3 At, Quaternion Turn)> bones, Func<string, Quaternion>? turned) {
        var all = new (Vector3 At, Quaternion Turn)[bones.Count];
        for(var i = 0; i < all.Length; i++) {
            var (name, up, at, turn) = bones[i];
            var (upAt, upTurn) = up < 0 ? (Vector3.Zero, Quaternion.Identity) : all[up];
            turn = upTurn * turn;
            if(turned != null) turn = turned(name) * turn;
            all[i] = (upAt + Vector3.Transform(at, upTurn), Quaternion.Normalize(turn));
        }
        return all;
    }

    /// <summary>As the game poses it, anew each frame: each bone turned so off its rest (the model's own axes), the hips moved so far.</summary>
    internal void Move(Func<string, Quaternion> turned, Vector3 hips) {
        var all = Stood(bones, turned);
        for(var i = 0; i < all.Length; i++) Put(ref Pose->ModelPose.Data[i], all[i].At + (i == 0 ? default : hips), all[i].Turn);
        var head = all[bones.FindIndex(b => b.Name == "j_kao")];
        var faceNow = onFace.ToList();
        faceNow[0] = faceNow[0] with { At = head.At + hips, Turn = head.Turn };
        var there = Stood(faceNow, null);
        for(var i = 0; i < there.Length; i++) Put(ref face->ModelPose.Data[i], there[i].At, there[i].Turn);
    }

    private static (Vector3, Quaternion) Read(in hkQsTransformf t) => (new(t.Translation.X, t.Translation.Y, t.Translation.Z), new(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W));
    /// <summary>All of them as they are now, off where they stand.</summary>
    internal IEnumerable<(string Name, Vector3 At, Quaternion Turn)> Now() {
        for(var i = 0; i < bones.Count; i++) { var (at, turn) = Bone(false, i); yield return (bones[i].Name, at, turn); }
        for(var i = 1; i < onFace.Count; i++) { var (at, turn) = Bone(true, i); yield return (onFace[i].Name, at, turn); }
    }
    private (Vector3, Quaternion) Bone(bool onIt, int i) => Read((onIt ? face : Pose)->ModelPose.Data[i]);
    internal int Of(string bone) => bones.FindIndex(b => b.Name == bone);
    internal Vector3 Model(string bone) => Bone(false, Of(bone)).Item1;
    internal Vector3 World(Vector3 model) => (Vector3)skeleton->Transform.Position + Vector3.Transform(model * (Vector3)skeleton->Transform.Scale, skeleton->Transform.Rotation);
    internal Quaternion Facing => skeleton->Transform.Rotation;

    [UnmanagedCallersOnly] private static hkQsTransformf* ModelBone(hkaPose* pose, int bone, int propagate) => pose->ModelPose.Data + bone;
    [UnmanagedCallersOnly] private static nint All(hkaPose* pose) => (nint)(&pose->ModelPose);
    [UnmanagedCallersOnly] private static nint Zero(nint _) => 0;
    [UnmanagedCallersOnly] private static ObjectType IsCharacter(nint _) => ObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static CharacterBase.ModelType IsHuman(nint _) => CharacterBase.ModelType.Human;
}
