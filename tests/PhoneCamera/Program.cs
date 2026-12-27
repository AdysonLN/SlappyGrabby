using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Camera = FFXIVClientStructs.FFXIV.Client.Game.Camera;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;
using Control = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;

namespace GrabbySlappy.Tests;

// The phone's hold on the game's camera (CameraHold.cs, PhoneCamera.cs): what was before comes back, and only what's still ours is put back. What's kept
// of the mouse from the game (PhoneMouse.cs), and Space held for a photo (PhotoKey.cs). The built GrabbySlappy.dll outside the game, the camera a piece of memory.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static unsafe class Program {
    private static int failed;

    /// <summary>A class of the plugin's, made and asked by name.</summary>
    private sealed class One(string type, params object?[] with) {
        private static readonly BindingFlags Any = Headless.Any;
        private readonly object it = Headless.Dll.GetType("GrabbySlappy." + type, true)!.GetConstructors(Any).Single(c => !c.IsStatic).Invoke(with);
        internal object? Do(string method, params object?[] args) =>
            it.GetType().GetMethods(Any).Single(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(it, args);
        internal T Is<T>(string property) => (T)it.GetType().GetProperty(property, Any)!.GetValue(it)!;
        internal void Set(string field, object value) => Headless.Set(it, field, value);
    }

    private static void Cameras() => Headless.Asked(typeof(Control), "Instance", (nint)NativeMemory.AllocZeroed((nuint)sizeof(Control)));
    private static int made;
    /// <summary>One of the game's cameras (it has the last few made here).</summary>
    private static Camera* NewCamera() {
        var camera = (Camera*)NativeMemory.AllocZeroed((nuint)sizeof(Camera) + 0x100);
        (camera->MinDistance, camera->MaxDistance, camera->Distance, camera->InterpDistance) = (1.5f, 20, 6, 6);
        camera->TiltOffset = .1f;
        (camera->DirH, camera->DirV, camera->DirVMin, camera->DirVMax) = (.7f, -.2f, -1.4f, .7f);
        *(int*)&camera->ZoomMode = 1;
        for(var i = 0; i < 4; i++) Fov(camera, i) = new[] { .78f, .69f, .8f, .05f }[i];
        CameraManager.Instance()->Cameras[made++ % CameraManager.Instance()->Cameras.Length] = camera;
        return camera;
    }
    private static void Gone(Camera* camera) {
        foreach(ref var one in CameraManager.Instance()->Cameras) if(one.Value == camera) one = null;
    }
    private static ref float Fov(Camera* camera, int which) => ref *(float*)((byte*)camera + 0x130 + which * 4);
    private static string Said(Camera* c) => FormattableString.Invariant(
        $"{c->MinDistance} {c->MaxDistance} {c->Distance} {c->InterpDistance} tilt {c->TiltOffset} way {c->DirH} {c->DirV} mode {*(int*)&c->ZoomMode} fov {Fov(c, 0)} {Fov(c, 1)} {Fov(c, 2)} {Fov(c, 3)}");

    private sealed class Hold {
        internal int First;
        internal readonly One It;
        internal Hold() => It = new("CameraHold", (Action)(() => First++));
        internal bool At(Camera* camera, float distance, float fov) {
            var fresh = (bool)It.Do("At", Pointer.Box(camera, typeof(Camera*)), distance, null)!;
            It.Do("Zoom", fov);
            return fresh;
        }
        internal bool Held => It.Is<bool>("Held");
    }

    private static void Case(string what, Action<List<string>> check) {
        List<string> wrong = [];
        try { check(wrong); } catch(Exception ex) { wrong.Add((ex as TargetInvocationException)?.InnerException?.ToString() ?? ex.ToString()); }
        if(wrong.Count > 0) failed++;
        Console.WriteLine($"{(wrong.Count == 0 ? "ok  " : "FAIL")} {what}{(wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong))}");
    }
    private static void Is<T>(List<string> wrong, string what, T now, T wanted) { if(!Equals(now, wanted)) wrong.Add($"{what}: {now}, not {wanted}"); }

    private static int Main(string[] args) {
        Headless.Load(args.FirstOrDefault() ?? Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        var plugin = Headless.Start();
        Cameras();   // (after it: starting answers for the game itself)

        Case("the camera held: as far out and as wide as the phone says, level, and what was before comes back", wrong => {
            var (camera, hold) = ((nint)NewCamera(), new Hold());
            var c = (Camera*)camera;
            var before = Said(c);
            Is(wrong, "the first time", hold.At(c, .6f, 1.1f), true);
            Is(wrong, "the leash's let go once", hold.First, 1);
            Is(wrong, "held", Said(c), "0.6 0.6 0.6 0.6 tilt 0 way 0.7 -0.2 mode 1 fov 1.1 1.1 1.1 0");
            (c->DirH, c->DirV) = (2, .4f);   // (turned meanwhile)
            hold.It.Do("LetGo");
            Is(wrong, "after", Said(c), before);
            Is(wrong, "still held", hold.Held, false);
        });

        Case("held twice is held once, let go twice is let go once", wrong => {
            var c = NewCamera();
            var hold = new Hold();
            var before = Said(c);
            hold.At(c, .6f, 1.1f);
            for(var i = 0; i < 3; i++) Is(wrong, "again", hold.At(c, .5f + i * .1f, 1 + i * .1f), false);
            Is(wrong, "the leash's let go once", hold.First, 1);
            hold.It.Do("LetGo");
            Is(wrong, "after", Said(c), before);
            c->Distance = 9;   // (yours again)
            Fov(c, 0) = .7f;
            var yours = Said(c);
            hold.It.Do("LetGo");
            Is(wrong, "let go again", Said(c), yours);
            hold.It.Do("Zoom", 1.3f);
            Is(wrong, "a zoom with nothing held", Said(c), yours);
        });

        Case("out and away ten times: no different from before", wrong => {
            var c = NewCamera();
            var hold = new Hold();
            var before = Said(c);
            for(var i = 0; i < 10; i++) { hold.At(c, .4f + i * .05f, .9f); hold.At(c, .45f, 1); hold.It.Do("LetGo"); }
            Is(wrong, "after", Said(c), before);
        });

        Case("what something else set meanwhile is what's put back", wrong => {
            var c = NewCamera();
            var hold = new Hold();
            hold.At(c, .6f, 1.1f);
            (c->MinDistance, c->MaxDistance, c->TiltOffset) = (2, 40, .2f);
            (Fov(c, 1), Fov(c, 2), Fov(c, 3)) = (.5f, .9f, .1f);
            hold.At(c, .6f, 1.1f);
            Is(wrong, "held all the same", Said(c), "0.6 0.6 0.6 0.6 tilt 0 way 0.7 -0.2 mode 1 fov 1.1 1.1 1.1 0");
            hold.It.Do("LetGo");
            Is(wrong, "after", Said(c), "2 40 6 6 tilt 0.2 way 0.7 -0.2 mode 1 fov 0.78 0.5 0.9 0.1");
        });

        Case("changed after we last held it: left as that is", wrong => {
            var c = NewCamera();
            var hold = new Hold();
            hold.At(c, .6f, 1.1f);
            (c->MinDistance, c->MaxDistance) = (3, 5);
            Fov(c, 2) = .95f;
            hold.It.Do("LetGo");
            Is(wrong, "after", Said(c), "3 5 5 5 tilt 0.1 way 0.7 -0.2 mode 1 fov 0.78 0.69 0.95 0.05");
        });

        Case("first person before: first person again", wrong => {
            var c = NewCamera();
            *(int*)&c->ZoomMode = 0;
            var before = Said(c);
            var hold = new Hold();
            hold.At(c, .6f, 1.1f);
            *(int*)&c->ZoomMode = 1;   // (PhoneCamera's, each frame)
            hold.It.Do("LetGo");
            Is(wrong, "after", Said(c), before);
        });

        Case("another camera meanwhile: the last one's as it was, this one's held", wrong => {
            Camera* c = NewCamera(), other = NewCamera();
            other->Distance = other->InterpDistance = 12;
            var (before, its) = (Said(c), Said(other));
            var hold = new Hold();
            hold.At(c, .6f, 1.1f);
            Is(wrong, "the other: only now", hold.At(other, .6f, 1.1f), true);
            Is(wrong, "the first", Said(c), before);
            hold.It.Do("LetGo");
            Is(wrong, "the other", Said(other), its);
        });

        Case("a camera the game hasn't got any more isn't written to, and the next one's held as ever", wrong => {
            Camera* c = NewCamera(), other = NewCamera();
            var its = Said(other);
            var hold = new Hold();
            hold.At(c, .6f, 1.1f);
            Gone(c);
            var left = Said(c);
            hold.At(other, .6f, 1.1f);
            Is(wrong, "the one that's gone", Said(c), left);
            hold.It.Do("LetGo");
            Is(wrong, "the next one", Said(other), its);
            hold.At(other, .6f, 1.1f);
            Gone(other);
            left = Said(other);
            hold.It.Do("LetGo");
            Is(wrong, "gone while held", Said(other), left);
            Is(wrong, "still held", hold.Held, false);
        });

        Case("no field of view where it was: only the distance is held, and put back", wrong => {
            var c = NewCamera();
            Fov(c, 1) = 50;
            var before = Said(c);
            var hold = new Hold();
            hold.At(c, .6f, 1.1f);
            Is(wrong, "held", Said(c), "0.6 0.6 0.6 0.6 tilt 0 way 0.7 -0.2 mode 1 fov 0.78 50 0.8 0.05");
            hold.It.Do("LetGo");
            Is(wrong, "after", Said(c), before);
        });

        Case("stopping the toy remote puts away only the phone it took out", wrong => {
            Headless.Around(Headless.Someone(string.Empty, 0, default));
            plugin["DpsOn"] = plugin["RemoteToyPhone"] = true;
            plugin["RemoteToys"] = new[] { Headless.New("RemoteToyGear", ("On", true)) };
            plugin.Call("toyRemote.RemoteStart");
            Is(wrong, "the remote's phone", plugin.Call("phone.get_ForRemote"), true);
            plugin.Call("toyRemote.Stop", (object?)null);
            Is(wrong, "put away with the remote", plugin.Call("phone.get_IsOut"), false);

            plugin.Call("toyRemote.RemoteStart");
            plugin.Call("phone.Toggle");   // (away and out again before the remote's next update)
            plugin.Call("phone.Toggle");
            plugin.Call("phone.WishMode", 2);
            plugin.Call("phone.ApplyPhoneMode");
            Is(wrong, "your own hold in Me", plugin.Call("phone.get_ForRemote"), false);
            plugin.Call("toyRemote.Stop", (object?)null);
            Is(wrong, "still in your hand", plugin.Call("phone.get_IsOut"), true);
            plugin.Call("phone.PutAway");
            Headless.Around();
        });

        Case("from Selfie or Back to Me, the arm comes back with the camera", wrong => {
            plugin["phoneUse"] = "Mine";
            plugin["PhoneHideHand"] = true;
            (int Mode, bool OnPhone, bool HideHand) Shot() =>
                ((int)plugin.Get("phoneCam")!, (bool)plugin.Call("phoneCamera.get_OnPhone")!, (bool)plugin.Call("phone.get_HideHand")!);
            foreach(var mode in new[] { 0, 1 }) {
                plugin["phoneCam"] = plugin["phoneCamera.mode"] = mode;
                plugin["phoneCamera.pivotKnown"] = true;
                plugin.Call("phone.WishMode", 2);
                Is(wrong, "after the click", Shot(), (mode, true, true));
                plugin.Call("phone.ApplyPhoneMode");
                Is(wrong, "at the camera update", Shot(), (2, false, false));
            }
        });

        Case("selfie limits follow the camera, even when there's none at first", wrong => {
            var phone = new One("PhoneCamera", plugin.Settings, null, (Action)(() => { }));
            void Limit(Camera* c) => phone.Do("LimitSelfiePitch", Pointer.Box(c, typeof(Camera*)), false, 0f, 0f);
            static (float, float) Limits(Camera* c) => (c->DirVMin, c->DirVMax);
            var selfie = (Min: -phone.Is<float>("SelfieMostUp"), Max: phone.Is<float>("SelfieMostDown"));
            Camera* first = NewCamera(), other = NewCamera();
            (other->DirVMin, other->DirVMax) = (selfie.Min, 1.2f);   // (one limit already the phone's)
            var before = Limits(other);
            Limit(null);
            Limit(first);
            Is(wrong, "the first camera", Limits(first), selfie);
            first->DirVMin = -.9f;   // (a camera profile changed it)
            Limit(first);
            Limit(other);
            Is(wrong, "the first given back", Limits(first), (-.9f, .7f));
            Is(wrong, "the next held", Limits(other), selfie);
            Limit(null);
            Is(wrong, "neither active", Limits(other), before);
            Limit(first);
            Gone(first);
            Limit(null);
            Is(wrong, "the one that's gone left alone", Limits(first), selfie);
        });

        Case("opening a selfie outside its limits gives the camera back at the original pitch", wrong => {
            var phone = new One("PhoneCamera", Headless.New("Settings", ("PhoneSelfieUp", 0f)), null, (Action)(() => { }));
            foreach(var held in new[] { false, true }) {
                var c = NewCamera();
                var camera = Pointer.Box(c, typeof(Camera*));
                var before = c->DirV;
                phone.Do("LimitSelfiePitch", camera, false, 0f, 0f);
                Is(wrong, "inside the selfie", c->DirV, 0f);
                phone.Do("LimitSelfiePitch", camera, false, 0f, 0f);
                if(held) phone.Do("HoldCamera", camera, .6f);
                phone.Do("RestoreSelfieLimits");
                if(held) Is(wrong, "still on the phone", c->DirV, 0f);
                phone.Do("Release");
                Is(wrong, held ? "after the hold" : "away before the hold", c->DirV, before);
            }
        });

        Case("tapping back to your face while the camera's pitch limits are reversed", wrong => {
            var phone = new One("PhoneCamera", plugin.Settings, null, (Action)(() => { }));
            var c = NewCamera();
            var camera = Pointer.Box(c, typeof(Camera*));
            (c->DirVMin, c->DirVMax) = (.5f, -.5f);
            phone.Do("TurnBackToFace", camera, .7f, .8f);
            Is(wrong, "only the horizontal turn", (c->DirH, c->DirV), (0f, -.2f));
            (c->DirVMin, c->DirVMax) = (-.5f, .5f);
            phone.Do("TurnBackToFace", camera, 0f, .8f);
            Is(wrong, "pitch limited again", c->DirV, .5f);
        });

        Case("the phone's camera let go of: the game's look-at height back, once", wrong => {
            var c = NewCamera();
            ref var lift = ref *(float*)((byte*)c + 0x234);
            var phone = new One("PhoneCamera", plugin.Settings, null, (Action)(() => { }));
            phone.Set("liftWas", .4f);
            phone.Set("liftCamera", (nint)c);
            phone.Set("pivotKnown", true);
            phone.Do("Release");
            Is(wrong, "height", lift, .4f);
            Is(wrong, "on the phone", phone.Is<bool>("OnPhone"), false);
            lift = .9f;
            phone.Do("Release");
            Is(wrong, "let go again", lift, .9f);
            phone.Set("liftWas", .4f);
            Gone(c);
            phone.Do("Release");
            Is(wrong, "a camera that's gone", lift, .9f);
        });

        const uint move = 0x0200, down = 0x0204, up = 0x0205, twice = 0x0206, wheel = 0x020A;
        static nint Turn(int notches) => (nint)((long)(ushort)(short)(notches * 120) << 16);
        static bool Kept(One mouse, uint message, ref nint with) {
            object?[] args = [message, with];
            var kept = (bool)mouse.Do("Keeps", args)!;
            with = (nint)args[1]!;
            return kept;
        }
        static bool Sent(One mouse, uint message, nint with = 0) => Kept(mouse, message, ref with);

        Case("the wheel: the crouch's is kept from the game, the phone's isn't, each has its own count", wrong => {
            var mouse = new One("PhoneMouse");
            Is(wrong, "nobody's kept", Sent(mouse, wheel, Turn(1)), false);
            mouse.Do("WheelForPhone", true);
            Is(wrong, "the phone's kept", Sent(mouse, wheel, Turn(2)), false);
            Sent(mouse, wheel, Turn(-3));
            mouse.Do("WheelForCrouch", true);
            Is(wrong, "the crouch's kept", Sent(mouse, wheel, Turn(1)), true);
            Is(wrong, "the phone's", mouse.Do("TakePhoneWheel"), -1f);
            Is(wrong, "the crouch's", mouse.Do("TakeCrouchWheel"), 1f);
            Is(wrong, "the crouch's, taken", mouse.Do("TakeCrouchWheel"), 0f);
            mouse.Do("WheelForCrouch", false);
            Sent(mouse, wheel, Turn(1));
            mouse.Do("WheelForPhone", true);
            Is(wrong, "from before it came out", mouse.Do("TakePhoneWheel"), 0f);
            mouse.Do("WheelForPhone", false);
            Sent(mouse, wheel, Turn(1));
            Is(wrong, "away", mouse.Do("TakePhoneWheel"), 0f);
        });

        Case("the right button in Selfie: its press, its release and that it's held are kept from the game", wrong => {
            var mouse = new One("PhoneMouse");
            nint held = 2 | 8;
            Is(wrong, "passed on before", Sent(mouse, down), false);
            mouse.Do("KeepRight", true);
            Is(wrong, "held from before: its move", Kept(mouse, move, ref held) || held != (2 | 8), false);
            Is(wrong, "...and its release", Sent(mouse, up), false);
            Is(wrong, "a press", Sent(mouse, down), true);
            Is(wrong, "a move", Kept(mouse, move, ref held), false);
            Is(wrong, "...with the right held", held, (nint)8);
            mouse.Do("KeepRight", false);
            Is(wrong, "its release, Selfie gone meanwhile", Sent(mouse, up), true);
            Is(wrong, "the next release", Sent(mouse, up), false);
            mouse.Do("KeepRight", true);
            Is(wrong, "a double click", Sent(mouse, twice), true);
            Is(wrong, "clicks", mouse.Do("TakeRightClicks"), 2);
            Is(wrong, "clicks, taken", mouse.Do("TakeRightClicks"), 0);
        });

        Case("Space held a second is one photo; let go sooner, or not the phone's: none", wrong => {
            var (ours, photos) = (true, 0);
            var key = new One("PhotoKey", (Func<bool>)(() => ours), (Func<bool>)(() => false), (Action)(() => photos++));
            void At(double now, bool pressed) => key.Do("Tick", pressed, now);
            At(0, false); At(1, true); At(1.65, true);
            Is(wrong, "halfway", MathF.Round(key.Is<float>("Held"), 3), .5f);
            At(1.9, false);
            Is(wrong, "let go", (photos, key.Is<float>("Held")), (0, 0f));
            At(3, true); At(4, true); At(5, true); At(9, true); At(9.1, false);
            Is(wrong, "held", photos, 1);
            ours = false; At(10, true); ours = true; At(12, true); At(14, true);
            Is(wrong, "held from before it was ours", photos, 1);
        });

        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
