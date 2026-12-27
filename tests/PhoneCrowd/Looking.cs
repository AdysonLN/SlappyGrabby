using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.Havok.Animation.Rig;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Turned to the camera: the head first, then the back, then the hips over feet that stay - and back again.</summary>
internal static class Looking {
    private const float Dt = 1 / 60f;
    private static readonly Vector3 Here = new(10, 2, 5);
    private static readonly IPlayerCharacter Me = Somebody("Testa Probe", 0, () => Here + new Vector3(3, 0, 3)), Her = Somebody("Proba Secunda", 2, () => Here);
    private static unsafe SceneCamera* camera;

    private static string N(Vector3 v) => FormattableString.Invariant($"{MathF.Round(v.X, 3) + 0f:0.000},{MathF.Round(v.Y, 3) + 0f:0.000},{MathF.Round(v.Z, 3) + 0f:0.000}");
    internal static float Off(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * 180 / MathF.PI;

    internal static unsafe void Camera(Vector3? at) {
        if(camera == null) {
            camera = (SceneCamera*)NativeMemory.AllocZeroed((nuint)sizeof(SceneCamera));
            var place = (nint*)NativeMemory.AllocZeroed(16);
            *place = (nint)NativeMemory.AllocZeroed(0x1000);
            Headless.Asked(typeof(SceneCameraManager), "Instance", (nint)place);
        }
        SceneCameraManager.Instance()->Cameras[0] = at == null ? null : camera;
        if(at is { } spot) ((SceneObject*)camera)->Position = spot;
    }

    /// <summary>Her, and the phone out before her.</summary>
    private sealed class One {
        internal readonly Figure Body;
        internal bool Out = true;
        private readonly object her;
        private readonly bool before;   // (a build from before the classes)

        internal One(Vector3 cameraAt, CharacterModes mode = CharacterModes.Normal) {
            H = Headless.Start();
            Headless.Around(Me, Her);
            Body = new(Her, Here, whole: true);
            _ = new Figure(Me, Here + new Vector3(3, 0, 3), whole: true);
            Race(Her.Address, 1);
            Mode(Her.Address, mode);
            Camera(cameraAt);
            before = Headless.Field(Headless.PluginType, "crowdShown") != null;
            Step();
            H["phoneUse"] = "Mine";
            if(before) {
                H["crowdOpen"] = true;
                H.Call("FindCrowd");
                her = All(H.Get("crowdShown")).Single();
                Headless.Set(her, "Look", true);
                H.Call("ShareCrowd");
            } else {
                var crowd = H.Its("phoneCrowd");
                Do(crowd, "Toggle");
                Do(crowd, "Find", true);
                her = All(Of(crowd, "Near")).Single();
                Do(crowd, "TurnLook", her);
            }
        }

        private static void Step() {
            Headless.Dll.GetType("GrabbySlappy.Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            H.Call("BoneUpdate");
            H["lastDt"] = Dt;
        }

        internal void Turn() { if(before) H.Call("ApplyCrowd"); else Do(H.Its("crowdLooks"), "Apply", Out); }

        internal One Go(float seconds, bool posed = true, Action? also = null) {
            for(var i = 0; i < seconds / Dt; i++) {
                Step();
                if(posed) Body.Stand();
                also?.Invoke();
                Turn();
            }
            return this;
        }

        internal void Drop() => Do(H.Its("phoneCrowd"), "TurnLook", her);
        internal float Weight => (float)Do(H.Its("crowdLooks"), "Weight", Her.Address)!;
        internal Vector3 Feet => Body.At("j_asi_d_l") + Body.At("j_asi_d_r");
    }

    private static readonly (string What, Vector3 At, CharacterModes Mode)[] Ways = [
        ("a camera before her", new(.1f, 1.6f, 1.5f), CharacterModes.Normal), ("a little to the side, and lower", new(-.7f, 1, 1.2f), CharacterModes.Normal), ("beside her", new(1.5f, 1.7f, 0), CharacterModes.Normal),
        ("behind her", new(.5f, 1.8f, -1.6f), CharacterModes.Normal), ("sat, a camera to the side", new(1.4f, 1.5f, .2f), CharacterModes.InPositionLoop), ("sat, a camera behind her", new(.1f, 1.5f, -1.5f), CharacterModes.InPositionLoop)];

    /// <summary>How she stands once she's got there.</summary>
    internal static List<string> Settled() {
        var said = new List<string>();
        void Say(string what, Figure f) => said.Add($"{what} | {string.Join(" ", new[] { "n_hara", "j_sebo_c", "j_kao", "j_te_r", "j_asi_c_l", "j_asi_d_l" }.Select(b => N(f.At(b) - Here)))} faces {N(f.Faces("n_hara"))} {N(f.Faces("j_sebo_c"))} {N(f.Faces("j_kao"))} eyes {N(f.Gaze())}");
        foreach(var (what, at, mode) in Ways) Say(what, new One(Here + at, mode).Go(8).Body);
        Say("her hands on something: only the head", new One(Here + new Vector3(1.5f, 1.7f, 0)).Go(8, also: () => H.Put("handsPosedNow", Her.Address, new HashSet<int> { 0 })).Body);
        Say("in a pose the game doesn't move", new One(Here + new Vector3(1.5f, 1.7f, 0)).Go(1).Go(8, posed: false).Body);
        return said;
    }

    internal static void Look() {
        var still = new Figure(Her, Here, whole: true);
        var (feet, rest) = (still.At("j_asi_d_l") + still.At("j_asi_d_r"), still.Faces("j_kao"));
        foreach(var (what, at, mode) in Ways) {
            var one = new One(Here + at, mode).Go(8);
            var far = Off(one.Body.Faces("j_kao"), Here + at - one.Body.At("j_kao"));
            if(mode == CharacterModes.InPositionLoop && at.Z < 0) Check($"{what}: too far round, she stays as she is", Off(one.Body.Faces("j_kao"), rest) < .1f && one.Weight == 0, one.Weight);
            else {
                Check($"{what}: her face is to it", far < 16 && one.Weight == 1, $"{far:0.0} degrees off, {one.Weight}");
                var hips = one.Body.Faces("n_hara");
                var toes = Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(hips.X, hips.Z) * .2f));
                foreach(var side in new[] { "l", "r" }) {
                    var ankle = "j_asi_d_" + side;
                    var miss = Vector3.Distance(one.Body.At(ankle), still.At(ankle));
                    Check($"{what}: {side} foot stays and turns a fifth of the way", miss < .0001f && Off(one.Body.Faces(ankle), toes) < .1f, miss);
                    Check($"{what}: {side} calf keeps its bend", Off(one.Body.Faces("j_asi_b_" + side), one.Body.Faces("j_asi_c_" + side)) < .1f);
                }
            }
        }

        var her = new One(Here + new Vector3(1.5f, 1.7f, 0)).Go(8);
        her.Go(Dt, also: () => H.Call("NoteLowered", Her.Address, new HashSet<int> { 1 }));   // (n_hara)
        Check("a crouch takes the hips even mid-turn", Off(her.Body.Faces("n_hara"), rest) < .1f && her.Weight == 1);
        her.Go(Dt, also: () => her.Body.Unreadable("j_asi_b_l"));
        Check("an unreadable knee leaves the hips and both feet alone", Off(her.Body.Faces("n_hara"), rest) < .1f && Vector3.Distance(her.Feet, feet) < 1e-4f);
        her.Go(8);
        her.Drop();
        her.Go(.1f);
        Check("let go of: she turns back, not at once", her.Weight is > .5f and < 1, her.Weight);
        her.Go(8);
        Check("...till she stands as she did", Off(her.Body.Faces("j_kao"), rest) < .1f && Vector3.Distance(her.Feet, feet) < 1e-4f && her.Weight == 0, Off(her.Body.Faces("j_kao"), rest));

        her = new One(Here + new Vector3(1.5f, 1.7f, 0)).Go(8);
        her.Out = false;
        her.Go(8);
        Check("the phone put away: she turns back too", Off(her.Body.Faces("j_kao"), rest) < .1f && her.Weight == 0);

        her = new One(Here + new Vector3(1.5f, 1.7f, 0)).Go(8);
        var kissed = (System.Collections.IDictionary)H.Get("kissing.kissWeight|kissWeight")!;
        kissed[Her.Address] = 1f;
        her.Go(Dt);
        Check("kissed meanwhile: hers is the kiss's body", her.Weight == 0 && Off(her.Body.Faces("j_kao"), rest) < .1f, her.Weight);

        (float, float) Turn(nint who) => ((float, float))H.Call("PhoneLookShare", who, H.Call("phoneBodies.Want", who))!;
        Turn(Her.Address);
        for(nint i = 1; i <= 65; i++) Turn(i);
        kissed.Remove(Her.Address);
        var (head, back) = Turn(Her.Address);
        Check("after a kiss, the head and back still ease into the turn in a crowd", head is > 0 and < 1 && back == head, (head, back));

        // (what one of them leaves for the garbage collector, a frame: nothing here is made for each)
        her = new One(Here + new Vector3(1.5f, 1.7f, 0)).Go(8);
        long most = 0;
        her.Go(1);
        for(var i = 0; i < 30; i++) {
            her.Go(Dt);
            her.Body.Stand();
            var from = GC.GetAllocatedBytesForCurrentThread();
            her.Turn();
            most = Math.Max(most, GC.GetAllocatedBytesForCurrentThread() - from);
        }
        Console.WriteLine($"     somebody looking leaves {most} bytes a frame");
        Check("somebody looking leaves little", most <= Bytes, $"{most} bytes, {Bytes} at most");
        HungShifts(her.Body);
        HolderInCrowd();
    }

    private static unsafe void HolderInCrowd() {
        var one = new One(Here + new Vector3(0, 1.5f, 1));
        H.Put("phoneBodies.holders|phoneWeight", Her.Address, 1f);
        var body = H.Call("HandBody", Her.Address);
        var pose = Pointer.Box(one.Body.Pose, typeof(hkaPose*));
        int Index(string name) => (int)H.Call("BoneIndex", body, pose, name)!;
        int neck = Index("j_kubi"), head = Index("j_kao");
        void Aim(float x) => H.Call("FaceLens", Her.Address, body, pose, neck, head, new Vector3(x, 1.5f, 1), Quaternion.Identity, new HashSet<int>(), 1f);

        one.Go(Dt, also: () => Aim(1));
        var before = one.Body.Faces("j_kao").X;
        one.Go(Dt, also: () => Aim(-1));
        var after = one.Body.Faces("j_kao").X;
        Check("picked in the crowd, she still eases toward her own phone", after > 0 && after < before, (before, after));
    }

    private static unsafe void HungShifts(Figure body) {
        H.Call("Follow", body.Address);
        H.Call("BodyFor", body.Address);
        body.Drawn(Headless.Field(Headless.Kind("Skeletons")!, "bodies")!);
        Matrix4x4 Shift(hkaPose* pose) => (Matrix4x4)H.Call("PhoneHungShift", body.Address, Pointer.Box(pose, typeof(hkaPose*)))!;

        // Different poses sharing the same bones. Only the first saw them before they moved.
        hkaPose* poses = stackalloc hkaPose[66];
        for(var i = 0; i < 66; i++) poses[i] = *body.Pose;
        var first = Shift(poses);
        body.Lower = .1f;
        body.Stand();
        for(var i = 1; i < 66; i++) Shift(poses + i);
        var moved = Shift(poses + 1);
        Check("the first pose keeps its shift past 64 poses", first != moved && Shift(poses) == first);
        H.Call("BoneUpdate");
        H.Call("Follow", body.Address);
        Check("the first pose is measured again next frame", Shift(poses) == moved);
    }

    private const long Bytes = 6000;
}
