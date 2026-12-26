using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Your head hidden in first person is drawn down in the neck. What's kept on it, or holds on to it, goes by where it's posed: while
/// it's hidden and from the first frame after, and by what Customize+ really does to it.</summary>
internal static unsafe class HeadCases {
    private const int Head = 5, Arm = 40;
    private static readonly Vector3 Moved = new(0, .1f, 0);   // (what Customize+ does to both)

    private static void Run() {
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", StandInBonesCases.ModelBoneAt);
        Headless.Asked(typeof(hkaPose), "GetSyncedPoseModelSpace", (nint)(delegate* unmanaged<hkaPose*, nint>)&Synced);
        var me = Headless.Someone("Testa Probe", 0, default);
        Headless.Around(me);
        var h = Headless.Start();
        StandInBonesCases.Make(me.Address, out var pose, out _);
        GroupCases.Drawn(me.Address, default)->PartialSkeletons->HavokPoses[0] = (ulong)pose;
        var hidden = (IDictionary)h.Get("povWritten|HiddenHead.povWritten")!;
        var note = hidden.GetType().GetGenericArguments()[1];
        var skin = Headless.New("SkinCloud");   // (its bones at rest where the world begins: a point of it is where the bone is)
        ((List<string>)Headless.Field(skin.GetType(), "BoneNames")!.GetValue(skin)!).AddRange([$"j_leash_{Head - 1:00}", $"j_leash_{Arm - 1:00}"]);
        var body = h.Call("BodyFor", me.Address)!;
        var now = h.Get("skinNow")!;
        var read = now.GetType().GetMethod("SkinBoneNow", Headless.Any)!;
        var frame = (int)h.Get("renderFrame")!;
        float Off(int slot, int bone) {
            object?[] asked = [body, Headless.Fit(Pointer.Box(pose, typeof(hkaPose*)), read.GetParameters()[1].ParameterType), skin, slot, null];
            return (bool)read.Invoke(now, asked)! ? Vector3.Distance(((Matrix4x4)asked[4]!).Translation, Where(bone) + Moved) : float.NaN;
        }
        Vector3 Where(int bone) => new(bone * .1f, 1 + frame * .01f, 0);
        void Put(int bone, Vector3 at, float size) {
            ref var b = ref pose->ModelPose.Data[bone];
            b = default;
            (b.Translation.X, b.Translation.Y, b.Translation.Z, b.Rotation.W) = (at.X, at.Y, at.Z, 1);
            b.Scale.X = b.Scale.Y = b.Scale.Z = size;
        }
        // one frame: posed, asked for, the head hidden or not, then drawn with Customize+'s on it, and measured
        (float Head, float Arm) Frame(bool hide) {
            h["renderFrame"] = ++frame;
            for(var i = 0; i < pose->ModelPose.Length; i++) Put(i, Where(i), 1);
            h["inBoneUpdate"] = true;
            var off = (Off(0, Head), Off(1, Arm));
            h.Call("SkinNow.RecordPre|RecordPre", me.Address);
            hidden.Clear();
            var sunk = Where(Head) - new Vector3(0, .5f, 0);
            if(hide) {
                var before = pose->ModelPose.Data[Head];
                Put(Head, sunk, .01f);
                hidden[((nint)pose, Head)] = Activator.CreateInstance(note, before, pose->ModelPose.Data[Head]);
            }
            h["inBoneUpdate"] = false;
            for(var i = 0; i < pose->ModelPose.Length; i++) Put(i, (hide && i == Head ? sunk : Where(i)) + Moved, hide && i == Head ? .01f : 1);
            h.Call("SkinNow.UpdateDelta|UpdateDelta", me.Address);
            return off;
        }
        for(var i = 0; i < 30; i++) Frame(false);
        var (head, arm) = Frame(false);
        Check("a bone as it's drawn, Customize+'s on it", head < .001f && arm < .001f, (head, arm));
        var during = Enumerable.Range(0, 20).Select(_ => Frame(true)).ToArray();
        Check("your head hidden: what's on it stays where it's posed", during.All(f => f.Head < Moved.Y + .001f && f.Arm < .001f), string.Join(" ", during.Select(f => $"{f.Head:0.000}")));
        var after = Enumerable.Range(0, 20).Select(_ => Frame(false)).ToArray();
        Check("...and doesn't slide out of the neck once it's seen again", after.All(f => f.Head < Moved.Y + .001f && f.Arm < .001f), string.Join(" ", after.Select(f => $"{f.Head:0.000}")));
        Check("...Customize+'s on it again a frame later", after.Skip(1).All(f => f.Head < .001f), string.Join(" ", after.Select(f => $"{f.Head:0.000}")));
        // (nobody measured from in first person till long after: what was measured last is of the hidden head still)
        for(var i = 0; i < 20; i++) Frame(true);
        hidden.Clear();
        h["renderFrame"] = frame += 50;
        var later = Enumerable.Range(0, 20).Select(_ => Frame(false)).ToArray();
        Check("...nor when it's asked for again only later", later.All(f => f.Head < Moved.Y + .001f && f.Arm < .001f) && later.Skip(1).All(f => f.Head < .001f), string.Join(" ", later.Select(f => $"{f.Head:0.000}")));
    }

    [UnmanagedCallersOnly] private static nint Synced(hkaPose* pose) => (nint)(&pose->ModelPose);
}
