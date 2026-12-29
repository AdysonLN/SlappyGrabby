using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using CameraControlMode = FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;
using SceneObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;

namespace GrabbySlappy.Tests;

// Your own head in first person: shrunk and sunk into the neck in each skeleton that has it, and as it was after.
internal static unsafe partial class Program {
    [UnmanagedCallersOnly] private static hkQsTransformf* ModelBone(hkaPose* pose, int bone, int propagate) => pose->ModelPose.Data + bone;
    [UnmanagedCallersOnly] private static uint IsCharacter(nint one) => (uint)SceneObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static uint IsHuman(nint one) => (uint)CharacterBase.ModelType.Human;

    private static T* Zeros<T>(int many = 1) where T : unmanaged {
        var at = (T*)NativeMemory.AlignedAlloc((nuint)(sizeof(T) * many), 16);
        new Span<T>(at, many).Clear();
        return at;
    }

    /// <summary>A skeleton's pose: its bones by name, the one each hangs on, and where they are.</summary>
    private static hkaPose* Posed(params (string Name, short On, Vector3 At)[] all) {
        var skeleton = Zeros<hkaSkeleton>();
        var pose = Zeros<hkaPose>();
        skeleton->Bones.Data = Zeros<hkaBone>(all.Length);
        skeleton->ParentIndices.Data = Zeros<short>(all.Length);
        skeleton->ReferencePose.Data = Zeros<hkQsTransformf>(all.Length);
        pose->ModelPose.Data = Zeros<hkQsTransformf>(all.Length);
        for(var i = 0; i < all.Length; i++) {
            var text = Encoding.UTF8.GetBytes(all[i].Name + "\0");
            text.CopyTo(new Span<byte>(*(byte**)&skeleton->Bones.Data[i].Name = Zeros<byte>(text.Length), text.Length));
            skeleton->ParentIndices.Data[i] = all[i].On;
            hkQsTransformf t = default;
            (t.Translation.X, t.Translation.Y, t.Translation.Z) = (all[i].At.X, all[i].At.Y, all[i].At.Z);
            t.Rotation.W = t.Scale.X = t.Scale.Y = t.Scale.Z = 1;
            skeleton->ReferencePose.Data[i] = pose->ModelPose.Data[i] = t;
        }
        skeleton->Bones.Length = skeleton->ParentIndices.Length = skeleton->ReferencePose.Length = pose->ModelPose.Length = pose->LocalPose.Length = all.Length;
        pose->Skeleton = skeleton;
        pose->ModelInSync = 1;
        return pose;
    }

    private static hkQsTransformf[] Bones(hkaPose* pose) => new Span<hkQsTransformf>(pose->ModelPose.Data, pose->ModelPose.Length).ToArray();
    private static bool Same(hkQsTransformf[] a, hkQsTransformf[] b) => MemoryMarshal.AsBytes<hkQsTransformf>(a).SequenceEqual(MemoryMarshal.AsBytes<hkQsTransformf>(b));
    private static Vector3 At(hkQsTransformf t) => new(t.Translation.X, t.Translation.Y, t.Translation.Z);

    private const CameraControlMode Behind = (CameraControlMode)1;

    private static void Head() {
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone);
        var me = Headless.Someone("Testa Probe", 0, default);
        Headless.Around(me);
        var body = Posed(("j_kosi", -1, new(0, 1, 0)), ("j_kubi", 0, new(0, 1.4f, 0)), ("j_kao", 1, new(0, 1.5f, .02f)), ("j_mimi_l", 2, new(.1f, 1.6f, 0)), ("j_ude_a_l", 0, new(.2f, 1.3f, 0)));
        var face = Posed(("j_kao", -1, new(0, 1.5f, .02f)), ("j_f_eye_l", 0, new(.03f, 1.55f, .1f)));
        var draw = Zeros<CharacterBase>();
        var table = (SceneObject.ObjectVirtualTable*)Zeros<CharacterBase.CharacterBaseVirtualTable>();
        *(nint*)&table->GetObjectType = (nint)(delegate* unmanaged<nint, uint>)&IsCharacter;
        *(nint*)&((CharacterBase.CharacterBaseVirtualTable*)table)->GetModelType = (nint)(delegate* unmanaged<nint, uint>)&IsHuman;
        ((SceneObject*)draw)->VirtualTable = table;
        draw->Skeleton = Zeros<Skeleton>();
        draw->Skeleton->PartialSkeletons = Zeros<PartialSkeleton>(2);
        draw->Skeleton->PartialSkeletons[0].HavokPoses[0] = (ulong)body;
        draw->Skeleton->PartialSkeletons[1].HavokPoses[0] = (ulong)face;
        draw->Skeleton->PartialSkeletonCount = 2;
        ((GameObject*)me.Address)->DrawObject = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)draw;

        var h = Headless.Start();
        Cameras();
        Fresh();
        var scenes = Zeros<FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager>();
        var kept = Zeros<nint>();   // (where the game has the address of it)
        *kept = (nint)scenes;
        Headless.Asked(typeof(FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager), "Instance", (nint)kept);
        var its = Headless.Dll.GetType("GrabbySlappy.PovHead") != null;   // (not: a build from before it was a class)
        h["PovHead"] = true;
        h["PovHeadSink"] = 15f;
        h["PovHeadSize"] = 10f;
        var (bodyWas, faceWas) = (Bones(body), Bones(face));
        void Frame(bool posed = true) {
            Of("Presence").GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            if(posed) bodyWas.CopyTo(new Span<hkQsTransformf>(body->ModelPose.Data, bodyWas.Length));   // (the face's isn't posed anew each frame)
            h.Call(its ? "povHead.Apply" : "ApplyPovHead");
        }
        (bool Hidden, float X) Asked(hkaPose* pose, int bone) {
            var on = its ? Of("HiddenHead") : Of("Plugin");
            object ptr = Pointer.Box(pose, typeof(hkaPose*));
            // (the game's pose; the same question of a copy stands beside it)
            object Ask(string name, params object[] with) => on.GetMethods(Headless.Any).Single(m => m.Name == name && m.GetParameters()[0].ParameterType == typeof(hkaPose*)).Invoke(null, with)!;
            return ((bool)Ask("PovHidden", ptr, bone), ((hkQsTransformf)Ask("PovUnhidden", ptr, bone, pose->ModelPose.Data[bone])).Translation.X);
        }

        world->ControlMode = Behind;
        Frame();
        Check("third person: your head's as it was", Same(Bones(body), bodyWas) && Same(Bones(face), faceWas));
        world->ControlMode = CameraControlMode.FirstPerson;
        for(var i = 0; i < 5; i++) Frame();
        var (small, eye) = (Bones(body), Bones(face));
        Vector3 Sunk(hkQsTransformf was) => new Vector3(0, 1.35f, .02f) + (At(was) - new Vector3(0, 1.5f, .02f)) * .1f;
        Check("first person: the head and what's on it shrunk, into the neck", new[] { 2, 3 }.All(i => Vector3.Distance(At(small[i]), Sunk(bodyWas[i])) < 1e-5f && MathF.Abs(small[i].Scale.X - .1f) < 1e-6f),
            string.Join(" ", small.Select(t => $"{At(t)} {t.Scale.X}")));
        Check("...nothing else", new[] { 0, 1, 4 }.All(i => At(small[i]) == At(bodyWas[i]) && small[i].Scale.X == 1));
        Check("...the face's too, and not again on top each frame", new[] { 0, 1 }.All(i => Vector3.Distance(At(eye[i]), Sunk(faceWas[i])) < 1e-5f && MathF.Abs(eye[i].Scale.X - .1f) < 1e-6f), At(eye[1]));

        Check("asked outside the bone update: nothing's hidden, a bone is as it's read", Asked(face, 1) == (false, eye[1].Translation.X), Asked(face, 1));
        h["inBoneUpdate"] = true;
        Check("...in it: hidden, and as it was before", Asked(face, 1) == (true, faceWas[1].Translation.X) && Asked(body, 3) == (true, bodyWas[3].Translation.X), Asked(face, 1));
        Check("...a bone that isn't your head's isn't", Asked(body, 4) == (false, bodyWas[4].Translation.X), Asked(body, 4));
        face->ModelPose.Data[1].Translation.X = .5f;
        Check("...one posed anew since is as it's read", Asked(face, 1) == (true, .5f), Asked(face, 1));
        h["inBoneUpdate"] = false;
        face->ModelPose.Data[1] = eye[1];

        world->ControlMode = Behind;
        Frame();
        Check("third person again: all as it was", Same(Bones(body), bodyWas) && Same(Bones(face), faceWas), At(Bones(face)[1]));

        world->ControlMode = CameraControlMode.FirstPerson;
        Frame();
        h["PovHead"] = false;
        Frame();
        Check("switched off in first person: all as it was", Same(Bones(body), bodyWas) && Same(Bones(face), faceWas), At(Bones(face)[1]));
        h["PovHead"] = true;
        Frame();
        h.Call(its ? "povHead.Back" : "PovHeadBack");
        Check("the plugin unloaded: put back at once", Same(Bones(body), bodyWas) && Same(Bones(face), faceWas), At(Bones(body)[3]));
        if(!its) return;
        Frame();
        other->ControlMode = Behind;
        manager->ActiveCameraIndex = 3;
        Frame();
        Check("another camera in front, that isn't in your head: not hidden for it", Same(Bones(body), bodyWas) && Same(Bones(face), faceWas), At(Bones(face)[1]));
        manager->ActiveCameraIndex = 0;

        // shown by another camera, with the game's own still in first person: a cutscene, somebody talked to
        bool Whole() => Same(Bones(body), bodyWas) && Same(Bones(face), faceWas);
        var (cutscene, posing) = ((ConditionFlag?)null, false);
        Headless.Answer("ICondition.Item", args => cutscene == (ConditionFlag)args[0]!);
        Headless.Answer("IClientState.IsGPosing", _ => posing);
        var copy = Headless.Someone("Testa Probe", 201, default);   // (you, in GPose)
        ((GameObject*)copy.Address)->DrawObject = ((GameObject*)me.Address)->DrawObject;
        foreach(var flag in new[] { ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.WatchingCutscene, ConditionFlag.WatchingCutscene78 }) {
            (cutscene, posing) = (null, false);
            Headless.Around(me);
            Frame();
            var before = Whole();
            cutscene = flag;
            Frame();
            Check($"a cutscene begins in first person ({flag}): your head's back", !before && Whole(), $"{before} {At(Bones(face)[1])}");
            posing = true;
            Headless.Around(me, copy);
            Frame();
            Check("...in GPose, which counts as one: hidden", !Whole());
            (cutscene, posing) = (null, false);
            Frame();   // (out of it, your copy still there)
        }
        (cutscene, posing) = (null, false);
        Headless.Around(me);
        Frame();
        Check("the cutscene's over: hidden again", !Whole());

        var shows = Zeros<FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera>();
        scenes->Cameras[0] = shows;
        foreach(var tall in new[] { 1f, .5f, 3f }) {
            draw->Skeleton->Transform.Position = new Vector3(10, 2, -4);
            draw->Skeleton->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1);
            draw->Skeleton->Transform.Scale = new Vector3(tall);
            var eyes = new Vector3(10, 2 + 1.5f * tall, -4);
            bool Hides(Vector3 from) { ((SceneObject*)shows)->Position = from; Frame(); return !Whole(); }
            Check($"seen from your head, {tall} as tall: hidden", Hides(eyes) && Hides(eyes + new Vector3(0, 1.2f, 0)));
            Check("...from further off: not", !Hides(eyes + new Vector3(0, 0, 2.7f * MathF.Max(1, tall))));
            Check("...and from your head again", Hides(eyes));
        }
    }
}
