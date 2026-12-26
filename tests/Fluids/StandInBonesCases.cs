using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>What's written to a stand-in's bones, on a made-up one: the numbers are those of 6d5c4de2, where each liquid had its own writer.</summary>
internal static unsafe class StandInBonesCases {
    private const int Bones = 249;   // (n_root, j_leash_00 to j_leash_247)
    private static readonly Vector3 Stood = new(10, 2, -5), At = new(10.3f, 1.4f, -4.8f);
    private static readonly Quaternion Turned = Quaternion.CreateFromYawPitchRoll(.7f, .2f, -.1f), Turn = Quaternion.CreateFromYawPitchRoll(-.4f, 1.1f, .3f);
    private const float Size = 2.5f;

    private static Headless h = null!;
    private static nint stand;
    private static hkaPose* pose;
    private static Skeleton* skeleton;

    private static void Run() {
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", ModelBoneAt);
        var me = Headless.Someone("Testa Probe", 0, new(100, 5, 80));
        var other = Headless.Someone("", 2, new(100, 7, 80));
        Headless.Around(me, other);
        h = Headless.Start();
        stand = other.Address;
        Make(stand, out pose, out skeleton);

        Placed();
        var draw = ((GameObjectStruct*)stand)->DrawObject;
        Check("a stand-in put somewhere: it, what it draws and its skeleton are there, at that size", ((Vector3)((GameObjectStruct*)stand)->Position).Equals(Stood)
            && ((Vector3)draw->Object.Position).Equals(Stood) && ((Vector3)draw->Object.Scale).Equals(new(Size)) && ((Vector3)skeleton->Transform.Position).Equals(Stood) && ((Vector3)skeleton->Transform.Scale).Equals(new(Size)));

        Blob(3, At, Turn, new(1.2f, .3f, 2.1f));
        Is("a blob: turned and stretched as given", 3, "0.0441391 -0.240455 0.2193723 0.3274253 -0.4510441 0.4625269 0.6895076 0.48 0.12 0.84");
        Blob(4, At, Turn, new(1.2f, -1f, 0f));
        Is("...never thinner than a tenth of a millimetre", 4, "0.0647762 -0.1943588 0.205802 0.3274253 -0.4510441 0.4625269 0.6895076 0.48 0.00004 0.00004");
        Strand(7, At, Turn, 1.3f, 2);
        Is("a strand's ring: past the 128 blobs, 2 cm apart", 128 + 7, "0.0659578 -0.1892154 0.1842613 0.3759705 -0.3575031 0.5274712 0.6727644 0.52 0.52 0.52");
        Fluid(111, At, Turn, .6f, 4);
        Is("a jet's ring: where its model has it, 2 cm apart", 111, "0.06509 -0.1892608 0.1857733 0.3450712 -0.3419351 0.6092098 0.6267933 0.24 0.24 0.24");
        Drool(21, At, Turn, .8f, 5);
        Is("a drool strand's ring: 1.25 cm apart", 21, "0.0648271 -0.1904558 0.1872208 0.3441567 -0.3896988 0.5446193 0.6580887 0.32 0.32 0.32");

        // (nothing written where there's no such bone, or no such place)
        Clear();
        Blob(300, At, Turn, Vector3.One);
        Blob(5, new(float.NaN, 0, 0), Turn, Vector3.One);
        Fluid(6, new(0, float.PositiveInfinity, 0), Turn, 1, 0);
        Check("no such bone, or nowhere: nothing written", Written() == "", Written());

        Clear();
        Fold(true, 100);
        Check("blobs folded from the 100th on: those and no others", Written() == "100-127", Written());
        Is("...next to nothing, at the spot", 100, "0.0607782 -0.2026461 0.1834141 -0.0766115 -0.3454454 0.0809044 0.9318008 0.00004 0.00004 0.00004");
        Clear();
        Fold(false, 22);
        Check("tubes folded from the 22nd on: those and no others", Written() == "238-247", Written());
        Is("...these too", 241, "0.06078 -0.2026461 0.1834131 -0.0078965 -0.2895924 0.1564101 0.9442509 0.00004 0.00004 0.00004");

        // (as it's worked out by hand: along the tube the model's z, up its wide side)
        var side = Vector3.Normalize(new(1, 0, 1));
        var full = Toward(new(1, 2, 3), Vector3.UnitY, new Vector3(1, 7, 3) + side, Vector3.UnitZ);
        Check("a tube's turn: its length along its way, its wide side to the camera, however far above that is", Near(Vector3.Transform(Vector3.UnitZ, full), Vector3.UnitY) && Near(Vector3.Transform(Vector3.UnitY, full), side)
            && Near(Vector3.Transform(Vector3.UnitX, full), Vector3.Cross(side, Vector3.UnitY)), full);
        var on = Toward(new(1, 2, 3), Vector3.UnitY, new(1, 7, 3), Vector3.UnitZ);
        Check("...the camera right along it: the side it's told", Near(Vector3.Transform(Vector3.UnitZ, on), Vector3.UnitY) && Near(Vector3.Transform(Vector3.UnitY, on), Vector3.UnitZ), on);

        Frame(me.Address);
    }

    /// <summary>One found, shown, faded and put somewhere: the same for every liquid.</summary>
    private static void Frame(nint me) {
        var draw = (DrawObject*)((GameObjectStruct*)stand)->DrawObject;
        void There(string look, bool its) => h.Put("standIns.leashActors", new object[] { me, Slot }, Headless.New("StandIns+LeashActor", ("Address", stand), ("Stage", 2), ("Skin", look), ("DrawnAt", DateTime.UtcNow), ("FileChecked", its), ("ModelOk", its), ("Dumped", true), ("VerifiedAt", DateTime.UtcNow)));
        (bool There, object Its) For(float? fade) {
            object?[] asked = [me, (nint)Slot, null, Stood, Size, fade, null, "test"];
            return ((bool)h.Call("StandInFor", asked)!, asked[6]!);
        }
        object? Of(object frame, string what) => frame.GetType().GetProperty(what, Headless.Any)!.GetValue(frame);

        h.Put("standIns.leashActors");
        var none = For(.5f);
        Check("a stand-in that isn't there: said so", !none.There && (nint)Of(none.Its, "Actor")! == 0);

        There("cumshot/silver", true);
        draw->IsVisible = false;
        (solid, faded) = (1f, 0);
        skeleton->Transform.Rotation = Turned;
        var one = For(.5f);
        Check("...there, its model its own: seen", one.There && draw->IsVisible && (bool)Of(one.Its, "Shown")!);
        Check("...as see-through as asked", solid == .5f && faded == 1, $"{solid}, {faded} times");
        Check("...where and as big as asked, its bones to be written from there", ((Vector3)Of(one.Its, "At")!).Equals(Stood) && (float)Of(one.Its, "Scale")! == Size && ((Quaternion)Of(one.Its, "ToModel")!).Equals(Quaternion.Inverse(Turned))
            && (nint)Pointer.Unbox(Of(one.Its, "Pose")!) == (nint)pose);
        For(.504f);
        Check("...hardly another fade: left", solid == .5f && faded == 1, $"{solid}, {faded} times");
        For(null);
        Check("...none asked for: left", solid == .5f && faded == 1, $"{solid}, {faded} times");

        There("cumshot/silver", false);
        one = For(.5f);
        Check("...with another's model: hidden, and its bones are written all the same", one.There && !draw->IsVisible && !(bool)Of(one.Its, "Shown")!);
        ((GameObjectStruct*)stand)->DrawObject = null;
        Check("...not drawn: said so", !For(.5f).There);
        ((GameObjectStruct*)stand)->DrawObject = draw;

        // what's kept: faded in over half a second, from when it's there and shown
        var since = (Dictionary<nint, double>)h.Get("keptFluid.drawing.keptSlotSince")!;
        var whole = (float)h.Get("fluidLooks.CumSolid")!;
        bool Kept(double now) => (bool)h.Call("keptFluid.drawing.KeptStandIn", me, (nint)Slot, "cumshot/silver", Stood, Size, now, null)!;
        bool Faded(float to) => MathF.Abs(solid - whole * to) < 1e-5f;
        since.Clear();
        h.Put("standIns.leashActors");
        Check("a kept one that isn't there: its fade begins when it is", !Kept(100) && since[Slot] == 100);
        There("cumshot/silver", true);
        solid = -1;
        Check("...there: half way in after a quarter of a second", Kept(100.25) && Faded(.5f) && since[Slot] == 100, solid);
        ((GameObjectStruct*)stand)->DrawObject = null;
        Check("...not drawn for a moment: no new fade", !Kept(100.3) && since[Slot] == 100);
        ((GameObjectStruct*)stand)->DrawObject = draw;
        Check("...all of it after half a second", Kept(101) && Faded(1), solid);
        There("cumshot/silver", false);
        Check("...with another's model: from the start again", Kept(102) && Faded(.02f) && since[Slot] == 102, solid);
        since.Clear();
        There("cumshot/silver", true);
        Check("...one that's new: from the start", Kept(103) && Faded(.02f) && since[Slot] == 103, solid);
    }
    private const int Slot = 8;
    private static float solid;
    private static int faded;
    // ---- what's asked of the plugin

    /// <summary>The stand-in as it's found and put there.</summary>
    private static object Its() {
        var frame = Headless.Dll.GetType("GrabbySlappy.StandInFrame", true)!;
        object?[] asked = [stand, null, "test"];
        if(!(bool)frame.GetMethod("Find", Headless.Any)!.Invoke(null, asked)!) throw new InvalidOperationException("the made-up stand-in isn't found");
        frame.GetMethod("Place", Headless.Any)!.Invoke(asked[1], [Stood, Size]);
        return asked[1]!;
    }
    private static void Placed() => h.Call("PlaceStandIn", stand, Pointer.Box(skeleton, typeof(Skeleton*)), Stood, Size);
    private static void Blob(int bone, Vector3 at, Quaternion turn, Vector3 stretch) => h.Call("PutShotBone", Its(), bone, at, turn, stretch);
    private static void Strand(int bone, Vector3 at, Quaternion turn, float grow, int ring) => h.Call("PutTubeBone", Its(), 128 + bone, h.Get("StrandModelSpacing"), at, turn, grow, ring);
    private static void Fluid(int bone, Vector3 at, Quaternion turn, float grow, int ring) => h.Call("PutTubeBone", Its(), bone, h.Get("FluidTubeSpacing"), at, turn, grow, ring);
    private static void Drool(int bone, Vector3 at, Quaternion turn, float grow, int ring) => h.Call("PutTubeBone", Its(), bone, h.Get("DroolSpacing"), at, turn, grow, ring);
    private static void Fold(bool blobs, int from) => h.Call(blobs ? "FoldBlobs" : "FoldTubes", Its(), from, At);

    private static Quaternion Toward(Vector3 at, Vector3 along, Vector3 camera, Vector3 otherwise) => (Quaternion)h.Call("TowardCamera", at, along, camera, otherwise)!;
    private static bool Near(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 1e-5f;

    // ---- the made-up stand-in

    [UnmanagedCallersOnly] private static hkQsTransformf* ModelBone(hkaPose* pose, int bone, int propagate) => pose->ModelPose.Data + bone;
    [UnmanagedCallersOnly] private static ObjectType IsCharacter(CharacterBase* one) => ObjectType.CharacterBase;

    [UnmanagedCallersOnly] private static float HowSolid(CharacterBase* one) => solid;
    [UnmanagedCallersOnly] private static void Solid(CharacterBase* one, float to) { solid = to; faded++; }

    private static T* Zeroed<T>(int count = 1) where T : unmanaged {
        var size = (nuint)(sizeof(T) * count);
        var at = (T*)NativeMemory.AlignedAlloc(size, 16);   // (never freed: the plugin may still look)
        NativeMemory.Clear(at, size);
        return at;
    }

    internal static nint ModelBoneAt => (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone;
    internal static void Make(nint stand, out hkaPose* pose, out Skeleton* skeleton) {
        var rig = Zeroed<hkaSkeleton>();
        rig->Bones.Data = Zeroed<hkaBone>(Bones);
        rig->ReferencePose.Data = Zeroed<hkQsTransformf>(Bones);
        rig->ParentIndices.Data = Zeroed<short>(Bones);
        rig->Bones.Length = rig->ReferencePose.Length = rig->ParentIndices.Length = Bones;
        for(var i = 0; i < Bones; i++) {
            var k = i - 1;
            var name = Encoding.UTF8.GetBytes((k < 0 ? "n_root" : $"j_leash_{k:00}") + "\0");
            var text = Zeroed<byte>(name.Length);   // (aligned: the lowest bit's a flag)
            name.CopyTo(new Span<byte>(text, name.Length));
            *(nint*)&rig->Bones.Data[i].Name = (nint)text;
            // (fives, one on the other, none of them at rest as the next)
            rig->ParentIndices.Data[i] = (short)(k < 0 ? -1 : k % 5 == 0 ? 0 : i - 1);
            var turn = k < 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(new(1, .5f, k % 3)), .1f + .05f * (k % 4));
            var at = k < 0 ? Vector3.Zero : new Vector3(.01f + .001f * (k % 7), .002f * (k % 5), .015f);
            ref var rest = ref rig->ReferencePose.Data[i];
            (rest.Translation.X, rest.Translation.Y, rest.Translation.Z) = (at.X, at.Y, at.Z);
            (rest.Rotation.X, rest.Rotation.Y, rest.Rotation.Z, rest.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
        }
        pose = Zeroed<hkaPose>();
        pose->Skeleton = rig;
        pose->ModelPose.Data = Zeroed<hkQsTransformf>(Bones);
        pose->ModelPose.Length = pose->LocalPose.Length = Bones;
        pose->ModelInSync = 1;
        skeleton = Zeroed<Skeleton>();
        var part = Zeroed<FFXIVClientStructs.FFXIV.Client.Graphics.Render.PartialSkeleton>();
        part->HavokPoses[0] = (ulong)pose;
        skeleton->PartialSkeletons = part;
        skeleton->PartialSkeletonCount = 1;
        skeleton->Transform.Rotation = Turned;
        skeleton->Transform.Scale = Vector3.One;
        var draw = Zeroed<CharacterBase>();
        var table = Zeroed<CharacterBase.CharacterBaseVirtualTable>();
        table->GetObjectType = (delegate* unmanaged<CharacterBase*, ObjectType>)&IsCharacter;
        table->GetTransparency = (delegate* unmanaged<CharacterBase*, float>)&HowSolid;
        table->SetTransparency = (delegate* unmanaged<CharacterBase*, float, void>)&Solid;
        *(CharacterBase.CharacterBaseVirtualTable**)draw = table;
        draw->Skeleton = skeleton;
        ((GameObjectStruct*)stand)->DrawObject = (DrawObject*)draw;
    }

    // ---- what's on its bones

    private static void Clear() => NativeMemory.Clear(pose->ModelPose.Data, (nuint)(sizeof(hkQsTransformf) * Bones));

    /// <summary>Which bones have something on them, by the number in their name: "3 7-9".</summary>
    private static string Written() {
        var on = Enumerable.Range(0, Bones).Where(i => pose->ModelPose.Data[i].Scale.W != 0).Select(i => i - 1).ToList();
        return string.Join(" ", on.Where(k => !on.Contains(k - 1)).Select(k => { var to = k; while(on.Contains(to + 1)) to++; return to == k ? $"{k}" : $"{k}-{to}"; }));
    }

    /// <summary>Where the bone is, how turned and how big: ten numbers.</summary>
    private static void Is(string what, int bone, string numbers) {
        var b = pose->ModelPose.Data[bone + 1];
        float[] saw = [b.Translation.X, b.Translation.Y, b.Translation.Z, b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W, b.Scale.X, b.Scale.Y, b.Scale.Z];
        var want = numbers.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();
        Check(what, want.Length == saw.Length && b.Translation.W == 1 && b.Scale.W == 1 && want.Zip(saw).All(p => MathF.Abs(p.First - p.Second) < 1e-5f),
            string.Join(" ", saw.Select(n => n.ToString("0.#######", CultureInfo.InvariantCulture))));
    }
}
