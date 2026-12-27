using System;
using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using RenderSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using PartialSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.PartialSkeleton;

namespace GrabbySlappy.Tests;

/// <summary>What a prop's drawn with, made up as the plugin finds it in the game's memory.</summary>
internal static unsafe class PropModel {
    private static T* Room<T>(int count) where T : unmanaged { var at = (T*)NativeMemory.AlignedAlloc((nuint)(sizeof(T) * count), 16); NativeMemory.Clear(at, (nuint)(sizeof(T) * count)); return at; }
    [UnmanagedCallersOnly] private static nint Zero(nint _) => 0;
    [UnmanagedCallersOnly] private static ObjectType IsCharacter(nint _) => ObjectType.CharacterBase;

    /// <summary>A prop's model: 22 bones of a minion's, then so many of ours.</summary>
    internal static nint Make(int ours) {
        const int its = 22;
        var n = its + ours;
        var rig = Room<hkaSkeleton>(1);
        var pose = Room<hkaPose>(1);
        var named = Room<hkaBone>(n);
        var parents = Room<short>(n);
        hkQsTransformf* rest = Room<hkQsTransformf>(n), model = Room<hkQsTransformf>(n), local = Room<hkQsTransformf>(n);
        for(var i = 0; i < n; i++) {
            var name = Encoding.UTF8.GetBytes((i < its ? $"j_tail_{i}" : $"j_leash_{i - its:00}") + "\0");
            var text = Room<byte>(name.Length);
            name.CopyTo(new Span<byte>(text, name.Length));
            *(nint*)&named[i].Name = (nint)text;
            parents[i] = (short)(i < its ? i - 1 : 0);
            rest[i].Translation.X = .01f * i;
            rest[i].Rotation.W = rest[i].Scale.X = rest[i].Scale.Y = rest[i].Scale.Z = 1;
        }
        rig->Bones.Data = named; rig->Bones.Length = n;
        rig->ReferencePose.Data = rest; rig->ReferencePose.Length = n;
        rig->ParentIndices.Data = parents; rig->ParentIndices.Length = n;
        pose->ModelPose.Data = model; pose->ModelPose.Length = n;
        pose->LocalPose.Data = local; pose->LocalPose.Length = n;
        pose->Skeleton = rig;
        pose->ModelInSync = 1;
        var skeleton = Room<RenderSkeleton>(1);
        var partial = Room<PartialSkeleton>(1);
        skeleton->PartialSkeletons = partial;
        skeleton->PartialSkeletonCount = 1;
        partial->HavokPoses[0] = (ulong)pose;
        var drawn = Room<CharacterBase>(1);
        var calls = Room<nint>(256);
        for(var i = 0; i < 256; i++) calls[i] = (nint)(delegate* unmanaged<nint, nint>)&Zero;
        *(nint*)&((CharacterBase.CharacterBaseVirtualTable*)calls)->GetObjectType = (nint)(delegate* unmanaged<nint, ObjectType>)&IsCharacter;
        *(nint**)drawn = calls;
        drawn->Skeleton = skeleton;
        return (nint)drawn;
    }
    internal static hkaPose* PoseOf(nint model) => (hkaPose*)((CharacterBase*)model)->Skeleton->PartialSkeletons[0].HavokPoses[0];
}
