using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy.Tests;

/// <summary>Somebody drawn, as the plugin finds them in the game's memory: a body stood up, the face hung on its head. The proportions are made up.</summary>
internal sealed unsafe class Figure {
    internal readonly nint Address;
    private readonly hkaPose* body, face;
    internal hkaPose* Pose => body;
    private readonly hkQsTransformf[] stands, faceStands;
    private readonly string[] names;
    private readonly Skeleton* skeleton;

    // (each bone's name, what it hangs on, where it is - m, y up, z ahead; the left side's: the right side is its mirror)
    private static readonly (string Name, string On, Vector3 At)[] Table = [
        ("n_root", "", new(0, 0, 0)), ("n_hara", "n_root", new(0, .95f, 0)), ("j_kosi", "n_hara", new(0, .96f, -.005f)),
        ("j_sebo_a", "n_hara", new(0, .99f, -.005f)), ("j_sebo_b", "j_sebo_a", new(0, 1.09f, -.01f)), ("j_sebo_c", "j_sebo_b", new(0, 1.22f, -.025f)),
        ("j_kubi", "j_sebo_c", new(0, 1.40f, -.03f)), ("j_kao", "j_kubi", new(0, 1.48f, -.005f)),
        ("j_asi_a_l", "j_kosi", new(.085f, .88f, .005f)), ("j_asi_b_l", "j_asi_a_l", new(.09f, .47f, .015f)), ("j_asi_d_l", "j_asi_b_l", new(.095f, .075f, -.02f)), ("j_asi_e_l", "j_asi_d_l", new(.1f, .02f, .095f)),
        ("j_sako_l", "j_sebo_c", new(.03f, 1.36f, -.015f)), ("j_ude_a_l", "j_sako_l", new(.14f, 1.34f, -.03f)), ("j_ude_b_l", "j_ude_a_l", new(.27f, 1.12f, -.035f)), ("j_te_l", "j_ude_b_l", new(.35f, .92f, .02f)),
        ("j_hito_a_l", "j_te_l", new(.375f, .845f, .055f)), ("j_naka_a_l", "j_te_l", new(.38f, .84f, .035f)), ("j_ko_a_l", "j_te_l", new(.375f, .845f, -.005f)),
    ];
    // (the shin's own bone, which the phone's turn takes for the knee: only with "whole")
    private static readonly (string Name, string On, Vector3 At) Shin = ("j_asi_c_l", "j_asi_b_l", new(.0905f, .45f, .013f));
    // (the lips off the head's joint)
    private static readonly (string Name, Vector3 Off)[] Lips = [
        ("j_f_ulip_01_l", new(.008f, -.028f, .092f)), ("j_f_ulip_01_r", new(-.008f, -.028f, .092f)), ("j_f_dlip_01_l", new(.008f, -.04f, .088f)), ("j_f_dlip_01_r", new(-.008f, -.04f, .088f))];

    // (the joints' own axes: turned any way, as a real rig's are)
    private static Quaternion Turned(string name) {
        if(name is "n_root" or "n_hara") return Quaternion.Identity;
        var n = 0;
        foreach(var c in name) n = n * 31 + c;
        return Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(n % 7 * .3f, n % 5 * .25f, n % 3 * .4f));
    }

    // (...and the eyes, only with "whole" too)
    private static readonly (string Name, Vector3 Off)[] EyesOff = [("j_f_eye_l", new(.031f, .034f, .062f)), ("j_f_eye_r", new(-.031f, .034f, .062f))];

    private static T* Room<T>(int count) where T : unmanaged { var at = (T*)NativeMemory.AlignedAlloc((nuint)(sizeof(T) * count), 16); NativeMemory.Clear(at, (nuint)(sizeof(T) * count)); return at; }   // (never freed: the plugin may still look)
    internal static hkQsTransformf Bone(Vector3 at, Quaternion turn) {
        hkQsTransformf t = default;
        (t.Translation.X, t.Translation.Y, t.Translation.Z) = (at.X, at.Y, at.Z);
        (t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
        (t.Scale.X, t.Scale.Y, t.Scale.Z) = (1, 1, 1);
        return t;
    }

    internal static (nint Pose, hkQsTransformf[] Stands) Make(IReadOnlyList<(string Name, int On, Vector3 At, Quaternion Turn)> bones) {
        var n = bones.Count;
        var rig = Room<hkaSkeleton>(1);
        var pose = Room<hkaPose>(1);
        var named = Room<hkaBone>(n);
        var parents = Room<short>(n);
        hkQsTransformf* rest = Room<hkQsTransformf>(n), model = Room<hkQsTransformf>(n), local = Room<hkQsTransformf>(n);
        var stands = new hkQsTransformf[n];
        for(var i = 0; i < n; i++) {
            var (name, on, at, turn) = bones[i];
            var text = Encoding.UTF8.GetBytes(name + "\0");
            var there = Room<byte>(text.Length);
            text.CopyTo(new Span<byte>(there, text.Length));
            *(nint*)&named[i].Name = (nint)there;
            parents[i] = (short)on;
            var up = on < 0 ? (At: Vector3.Zero, Turn: Quaternion.Identity) : (bones[on].At, bones[on].Turn);
            rest[i] = local[i] = Bone(Vector3.Transform(at - up.At, Quaternion.Inverse(up.Turn)), Quaternion.Normalize(Quaternion.Inverse(up.Turn) * turn));
            stands[i] = model[i] = Bone(at, turn);
        }
        rig->Bones.Data = named; rig->Bones.Length = n;
        rig->ReferencePose.Data = rest; rig->ReferencePose.Length = n;
        rig->ParentIndices.Data = parents; rig->ParentIndices.Length = n;
        pose->ModelPose.Data = model; pose->ModelPose.Length = n;
        pose->LocalPose.Data = local; pose->LocalPose.Length = n;
        pose->Skeleton = rig;
        pose->ModelInSync = 1;
        return ((nint)pose, stands);
    }

    private static List<(string Name, int On, Vector3 At, Quaternion Turn)> Rig(string file) {
        float[] Of(string s) => s.Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var all = new List<(string Name, int On, Vector3 At, Quaternion Turn)>();
        var number = new Dictionary<string, int> { ["-1"] = -1 };
        int Called(string name) => all.FindIndex(b => b.Name == name);
        void Add(string name, int on, Vector3 off, Quaternion turn) {
            var (at, turned) = on < 0 ? (Vector3.Zero, Quaternion.Identity) : (all[on].At, all[on].Turn);
            all.Add((name, on, at + Vector3.Transform(off, turned), Quaternion.Normalize(turned * turn)));
        }
        foreach(var p in System.IO.File.ReadLines(file).Where(l => l.StartsWith("bone|", StringComparison.Ordinal)).Select(l => l.Split('|'))) {
            var (off, turn) = (Of(p[4]), Of(p[5]));
            number[p[1]] = all.Count;
            Add(p[2], number[p[3]], new(off), new(turn[0], turn[1], turn[2], turn[3]));
        }
        foreach(var s in new[] { "l", "r" }) {
            var wrist = Called($"j_te_{s}");
            Vector3 Off(string name) => Vector3.Transform(all[Called(name)].At - all[wrist].At, Quaternion.Inverse(all[wrist].Turn));
            var (index, middle, little) = (Off($"j_hito_a_{s}"), Off($"j_naka_a_{s}"), Off($"j_ko_a_{s}"));
            Add($"j_kusu_a_{s}", wrist, (middle + little) / 2, Quaternion.Identity);
            foreach(var f in new[] { "hito", "naka", "kusu", "ko" }) {
                var knuckle = Called($"j_{f}_a_{s}");
                var on = Vector3.Transform(Vector3.Normalize(middle), Quaternion.Inverse(all[knuckle].Turn) * all[wrist].Turn);
                Add($"j_{f}_b_{s}", knuckle, on * .034f, Quaternion.Identity);
            }
            Add($"j_oya_a_{s}", wrist, index * .3f + (index - little) * .35f, Quaternion.Identity);
            Add($"j_oya_b_{s}", all.Count - 1, index * .35f + (index - little) * .25f, Quaternion.Identity);
            foreach(var (bone, above, along, bend) in new[] { ("b", "a", .356139f, .02166f), ("c", "b", .061938f, .042748f), ("d", "c", .393851f, -.497227f), ("e", "d", .117556f, -.309016f) })
                Add($"j_asi_{bone}_{s}", Called($"j_asi_{above}_{s}"), new(along, 0, 0), new Quaternion(0, 0, bend, MathF.Sqrt(1 - bend * bend)));
        }
        return all;
    }

    /// <param name="size">Against somebody as the table has them.</param>
    /// <param name="yaw">Which way they stand, degrees round from the world's +Z.</param>
    /// <param name="whole">Shins and eyes too, and seen: the ones who turn to a camera need them.</param>
    /// <param name="without">Bones a creature hasn't got: what hung on them hangs on the one below.</param>
    /// <param name="rig">The game's own bones and their axes (tests/ArmReach/rig.txt), whole fingers and the legs added: whose arms are placed by them.</param>
    internal Figure(IPlayerCharacter who, Vector3 at, float size = 1, float yaw = 0, bool whole = false, string[]? without = null, string? rig = null) {
        Address = who.Address;
        var all = new List<(string Name, int On, Vector3 At, Quaternion Turn)>();
        void Add(string name, string on, Vector3 spot) {
            if(without?.Contains(name) == true) return;
            while(without?.Contains(on) == true) on = Table.First(b => b.Name == on).On;
            all.Add((name, all.FindIndex(b => b.Name == on), spot * size, Turned(name)));
        }
        if(rig != null) all.AddRange(Rig(rig).Select(b => b with { At = b.At * size }));
        else foreach(var (name, hangs, spot) in whole ? [.. Table.TakeWhile(b => b.Name != "j_asi_d_l"), Shin, .. Table.SkipWhile(b => b.Name != "j_asi_d_l")] : Table) {
            var on = whole && name == "j_asi_d_l" ? Shin.Name : hangs;
            Add(name, on, spot);
            if(!name.EndsWith("_l", StringComparison.Ordinal)) continue;
            Add(name[..^1] + "r", on.EndsWith("_l", StringComparison.Ordinal) ? on[..^1] + "r" : on, spot with { X = -spot.X });
        }
        names = all.Select(b => b.Name).ToArray();
        (var made, stands) = Make(all);
        body = (hkaPose*)made;
        var head = all[all.FindIndex(b => b.Name == "j_kao")];
        (made, faceStands) = Make([("j_kao", -1, head.At, head.Turn), .. (whole ? [.. Lips, .. EyesOff] : Lips).Select(l => (l.Name, 0, head.At + l.Off * size, Turned(l.Name)))]);
        face = (hkaPose*)made;

        var parts = Room<PartialSkeleton>(2);
        parts[0].HavokPoses[0] = (ulong)body;
        parts[1].HavokPoses[0] = (ulong)face;
        parts[1].ConnectedParentBoneIndex = (short)Array.IndexOf(names, "j_kao");
        skeleton = Room<Skeleton>(1);
        skeleton->PartialSkeletons = parts;
        skeleton->PartialSkeletonCount = 2;
        skeleton->Transform.Position = at;
        skeleton->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180);
        skeleton->Transform.Scale = Vector3.One;
        var calls = Room<nint>(256);
        for(var i = 0; i < 256; i++) calls[i] = (nint)(delegate* unmanaged<nint, nint>)&Zero;
        var table = (CharacterBase.CharacterBaseVirtualTable*)calls;
        *(nint*)&table->GetObjectType = (nint)(delegate* unmanaged<nint, ObjectType>)&IsCharacter;
        *(nint*)&table->GetModelType = (nint)(delegate* unmanaged<nint, CharacterBase.ModelType>)&IsHuman;
        var drawn = (CharacterBase*)Room<Human>(1);
        *(nint**)drawn = calls;
        drawn->Skeleton = skeleton;
        if(whole) ((DrawObject*)drawn)->IsVisible = true;
        ((GameObject*)Address)->DrawObject = (DrawObject*)drawn;
    }

    /// <summary>What the game itself is asked of a pose.</summary>
    internal static void Answers() {
        Headless.Asked(typeof(hkaPose), "GetSyncedPoseModelSpace", (nint)(delegate* unmanaged<hkaPose*, nint>)&All);
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone);
    }

    /// <summary>So far down (m), all but where they stand.</summary>
    internal float Lower;
    /// <summary>The left side of the hips so far down (m), the right one so far up.</summary>
    internal float Uneven;
    /// <summary>The right arm's length against the left one's.</summary>
    internal float RightArm = 1;
    /// <summary>As the game poses it, anew each frame.</summary>
    internal void Stand() {
        stands.CopyTo(new Span<hkQsTransformf>(body->ModelPose.Data, stands.Length));
        if(Lower != 0) for(var i = 1; i < stands.Length; i++) body->ModelPose.Data[i].Translation.Y -= Lower;
        if(Uneven != 0)
            for(var i = 1; i < stands.Length; i++)
                if(names[i].StartsWith("j_asi_a_") || names[i].StartsWith("j_asi_b_")) body->ModelPose.Data[i].Translation.Y += names[i].EndsWith('l') ? -Uneven : Uneven;
        if(RightArm != 1) {
            var from = stands[Array.IndexOf(names, "j_ude_a_r")].Translation;
            for(var i = 1; i < stands.Length; i++)
                if(names[i] is "j_ude_b_r" or "j_te_r" or "j_hito_a_r" or "j_naka_a_r" or "j_ko_a_r") {
                    ref var to = ref body->ModelPose.Data[i].Translation;
                    (to.X, to.Y, to.Z) = (from.X + (to.X - from.X) * RightArm, from.Y + (to.Y - from.Y) * RightArm, from.Z + (to.Z - from.Z) * RightArm);
                }
        }
        faceStands.CopyTo(new Span<hkQsTransformf>(face->ModelPose.Data, faceStands.Length));
    }

    /// <summary>A joint turned with everything on it, in the model's axes: the animation's own doing.</summary>
    internal void Turn(string bone, Quaternion by) {
        var first = Array.IndexOf(names, bone);
        var pivot = body->ModelPose.Data[first].Translation;
        var on = new Vector3(pivot.X, pivot.Y, pivot.Z);
        var inside = new bool[stands.Length];
        for(var i = first; i < stands.Length; i++) {
            if(!(inside[i] = i == first || body->Skeleton->ParentIndices[i] is >= 0 and var up && inside[up])) continue;
            ref var t = ref body->ModelPose.Data[i];
            t = Bone(on + Vector3.Transform(new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z) - on, by),
                Quaternion.Normalize(by * new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W)));
        }
    }

    /// <summary>Somewhere else, turned otherwise (degrees).</summary>
    internal void Go(Vector3 at, float yaw = 0) => (skeleton->Transform.Position, skeleton->Transform.Rotation) = (at, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180));

    /// <summary>A bone the pose reader can't use this frame.</summary>
    internal void Unreadable(string bone) {
        var pose = new Span<hkQsTransformf>(body->ModelPose.Data, stands.Length);
        pose[Array.IndexOf(names, bone)].Rotation.W = float.NaN;
    }

    /// <summary>Drawn as it's been left: noted for the plugin's next frame, in these records of theirs.</summary>
    internal void Drawn(System.Reflection.FieldInfo records) {
        var its = ((System.Collections.IDictionary)records.GetValue(null)!)[Address]!;
        Headless.Field(its.GetType(), "Drawn")!.SetValue(its, new Span<hkQsTransformf>(body->ModelPose.Data, stands.Length).ToArray());
    }

    /// <summary>The mouth, moved on the face (m): the game's own animation of it.</summary>
    internal void Mouth(Vector3 by) { for(var i = 1; i <= Lips.Length; i++) { ref var t = ref face->ModelPose.Data[i].Translation; (t.X, t.Y, t.Z) = (t.X + by.X, t.Y + by.Y, t.Z + by.Z); } }

    internal Vector3 World(Vector3 model) => (Vector3)skeleton->Transform.Position + Vector3.Transform(model, skeleton->Transform.Rotation);
    /// <summary>Where a bone of theirs is, in the world.</summary>
    internal Vector3 At(string bone) { var t = body->ModelPose.Data[Array.IndexOf(names, bone)].Translation; return World(new(t.X, t.Y, t.Z)); }
    /// <summary>How a bone of theirs is turned, in the model's own axes.</summary>
    internal Quaternion TurnOf(string bone) { var t = body->ModelPose.Data[Array.IndexOf(names, bone)].Rotation; return new(t.X, t.Y, t.Z, t.W); }
    /// <summary>Which way a bone of theirs faces: ahead, as they stand to start with.</summary>
    internal Vector3 Faces(string bone) => Ahead(body->ModelPose.Data[Array.IndexOf(names, bone)], bone);
    /// <summary>...and an eye ("whole": the left one).</summary>
    internal Vector3 Gaze() => Ahead(face->ModelPose.Data[1 + Lips.Length], EyesOff[0].Name);
    private Vector3 Ahead(hkQsTransformf t, string name) => Vector3.Transform(Vector3.Transform(Vector3.UnitZ, new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) * Quaternion.Inverse(Turned(name))), skeleton->Transform.Rotation);
    /// <summary>Where their mouth is: the middle of the lips.</summary>
    internal Vector3 Lip() {
        var sum = Vector3.Zero;
        for(var i = 1; i <= Lips.Length; i++) { var t = face->ModelPose.Data[i].Translation; sum += new Vector3(t.X, t.Y, t.Z); }
        return World(sum / Lips.Length);
    }

    /// <summary>All of them, to the bit.</summary>
    internal void Into(System.Security.Cryptography.IncrementalHash hash) {
        hash.AppendData(MemoryMarshal.AsBytes(new Span<hkQsTransformf>(body->ModelPose.Data, stands.Length)));
        hash.AppendData(MemoryMarshal.AsBytes(new Span<hkQsTransformf>(face->ModelPose.Data, faceStands.Length)));
    }

    /// <summary>All of them, by name, in the world.</summary>
    internal void Into(System.IO.BinaryWriter file) {
        void Write(string name, in hkQsTransformf t) {
            file.Write(name);
            var at = World(new(t.Translation.X, t.Translation.Y, t.Translation.Z));
            var turn = Quaternion.Normalize((Quaternion)skeleton->Transform.Rotation * new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W));
            foreach(var x in (ReadOnlySpan<float>)[at.X, at.Y, at.Z, turn.X, turn.Y, turn.Z, turn.W]) file.Write(x);
        }
        file.Write(stands.Length + Lips.Length);
        for(var i = 0; i < stands.Length; i++) Write(names[i], body->ModelPose.Data[i]);
        for(var i = 0; i < Lips.Length; i++) Write(Lips[i].Name, face->ModelPose.Data[i + 1]);
    }

    /// <summary>Where every bone of the body is, each so much lower (m): what the plugin's told of how they're drawn.</summary>
    internal Matrix4x4[] Drawn(Func<string, float> lower) {
        var all = new Matrix4x4[stands.Length];
        for(var i = 0; i < all.Length; i++) { var t = body->ModelPose.Data[i].Translation; all[i] = Matrix4x4.CreateTranslation(t.X, t.Y - lower(names[i]), t.Z); }
        return all;
    }

    [UnmanagedCallersOnly] private static hkQsTransformf* ModelBone(hkaPose* pose, int bone, int propagate) => pose->ModelPose.Data + bone;
    [UnmanagedCallersOnly] private static nint All(hkaPose* pose) => (nint)(&pose->ModelPose);
    [UnmanagedCallersOnly] private static nint Zero(nint _) => 0;
    [UnmanagedCallersOnly] private static ObjectType IsCharacter(nint _) => ObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static CharacterBase.ModelType IsHuman(nint _) => CharacterBase.ModelType.Human;
}
