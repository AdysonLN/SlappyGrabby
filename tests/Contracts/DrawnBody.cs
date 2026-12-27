using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Model = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Model;
using PartialSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.PartialSkeleton;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy.Tests;

/// <summary>Somebody made up, drawn: a person with one skeleton and a file in each gear slot, as the plugin looks at them in the game's memory.
/// (Never freed: a handful, and the plugin may still look.)</summary>
internal sealed unsafe class DrawnBody : IDisposable {
    private const int Slots = 5;
    private readonly GameObject* who;
    private readonly CharacterBase* body;

    [UnmanagedCallersOnly] private static nint Person() => (nint)FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static CharacterBase.ModelType Human(CharacterBase* _) => CharacterBase.ModelType.Human;

    private static T* Room<T>(int count = 1) where T : unmanaged {
        var at = (T*)NativeMemory.AlignedAlloc((nuint)(sizeof(T) * count), 16);
        NativeMemory.Clear(at, (nuint)(sizeof(T) * count));
        return at;
    }

    private static byte* Text(string text) {
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        var at = Room<byte>(bytes.Length);
        bytes.CopyTo(new Span<byte>(at, bytes.Length));
        return at;
    }

    /// <param name="files">What's worn, from the head down. A shorter list: the last slots are empty.</param>
    /// <param name="bones">Its skeleton, each bone with its parent's number. None: no skeleton yet, so nothing to be read.</param>
    public DrawnBody(nint who, string?[] files, params (string Name, int Parent, Vector3 At)[] bones) {
        this.who = (GameObject*)who;
        body = (CharacterBase*)Room<byte>(0x4000);
        var table = Room<nint>(256);
        for(var i = 0; i < 256; i++) table[i] = (nint)(delegate* unmanaged<nint>)&Person;
        *(nint**)body = table;
        body->VirtualTable->GetModelType = &Human;
        ((Human*)body)->RaceSexId = 201;
        body->SlotCount = Slots;
        body->Models = (Model**)Room<nint>(Slots);
        for(var i = 0; i < files.Length; i++) if(files[i] is { } file) {
            var model = Room<Model>();
            var handle = Room<ModelResourceHandle>();
            // (a text of the game's: where it is, how long, and how long it could be)
            var name = (nint*)&handle->ResourceHandle.FileName;
            (name[0], name[2], name[3]) = ((nint)Text(file), Encoding.UTF8.GetByteCount(file), Math.Max(16, Encoding.UTF8.GetByteCount(file)));
            model->ModelResourceHandle = handle;
            model->EnabledAttributeIndexMask = uint.MaxValue;
            *(uint*)((byte*)model + 0x28) = 1;   // (shown)
            body->Models[i] = model;
        }
        if(bones.Length > 0) body->Skeleton = Bones(bones);
        Redraw();
    }

    private static Skeleton* Bones((string Name, int Parent, Vector3 At)[] bones) {
        var n = bones.Length;
        var havok = Room<hkaSkeleton>();
        havok->Bones.Data = Room<hkaBone>(n);
        havok->ParentIndices.Data = Room<short>(n);
        havok->ReferencePose.Data = Room<hkQsTransformf>(n);
        havok->Bones.Length = havok->ParentIndices.Length = havok->ReferencePose.Length = n;
        for(var i = 0; i < n; i++) {
            *(nint*)&havok->Bones.Data[i].Name = (nint)Text(bones[i].Name);
            havok->ParentIndices.Data[i] = (short)bones[i].Parent;
            hkQsTransformf t = default;
            (t.Translation.X, t.Translation.Y, t.Translation.Z, t.Rotation.W, t.Scale.X, t.Scale.Y, t.Scale.Z) = (bones[i].At.X, bones[i].At.Y, bones[i].At.Z, 1, 1, 1, 1);
            havok->ReferencePose.Data[i] = t;
        }
        var pose = Room<hkaPose>();
        pose->Skeleton = havok;
        var partial = Room<PartialSkeleton>();
        partial->HavokPoses[0] = (ulong)pose;
        var skeleton = Room<Skeleton>();
        skeleton->PartialSkeletons = partial;
        skeleton->PartialSkeletonCount = 1;
        return skeleton;
    }

    /// <summary>Drawn anew: the same clothes and bones, another object of the game's.</summary>
    public nint Redraw() {
        var again = (CharacterBase*)Room<byte>(0x4000);
        Buffer.MemoryCopy(body, again, 0x4000, 0x4000);
        who->DrawObject = (DrawObject*)again;
        return (nint)again;
    }

    public void Dispose() => who->DrawObject = null;

    /// <summary>The frames the skins go by, with this in each, till it says yes or the time's up.</summary>
    public static bool Frames(Headless h, int ms, Func<bool> done) {
        for(var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms;) {
            h.Call("ResolveSkinPaths");
            h.Call("TidySkins");
            if(done()) return true;
            Thread.Sleep(5);
        }
        return false;
    }
}
