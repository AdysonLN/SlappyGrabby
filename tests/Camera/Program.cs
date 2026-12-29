using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;
using Control = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using GameCamera = FFXIVClientStructs.FFXIV.Client.Game.Camera;

namespace GrabbySlappy.Tests;

// What's read of the game's camera and written to it (source/GameCamera.cs, CameraZoom.cs, CameraWay.cs), Cammy's free cam (CammyFreeCam.cs: FreeCam.cs here), and your head hidden in first person
// (PovHead.cs, HiddenHead.cs: Head.cs here): the built GrabbySlappy.dll outside the game (tests/Contracts/Headless.cs), on cameras made up here.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one: only the head, which one from before it was a class has too
internal static unsafe partial class Program {
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        var h = Headless.Start();
        h["LoggingOn|loggingOn"] = true;
        Cameras();   // (after it: starting answers for the game itself)
        if(args.Length == 0) {
            Rules();
            Held(h);
            PutBack();
            Borrowed();
            Way();
            FreeCam();
        }
        Head();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---- the game's cameras: two of them, one in front

    private static CameraManager* manager;
    private static GameCamera* world, other;
    private static int warned;

    private static GameCamera* Camera(float distance, float least, float most, float fov) {
        var camera = (GameCamera*)NativeMemory.AllocZeroed(0x1000);
        (camera->Distance, camera->InterpDistance, camera->MinDistance, camera->MaxDistance) = (distance, distance, least, most);
        (Fov(camera, 0), Fov(camera, 1), Fov(camera, 2)) = (fov, .69f, .78f);
        return camera;
    }
    private static ref float Fov(GameCamera* camera, int which) => ref *(float*)((byte*)camera + 0x130 + which * 4);
    private static string Says(GameCamera* camera) => FormattableString.Invariant($"{camera->Distance} {camera->InterpDistance} ({camera->MinDistance} to {camera->MaxDistance}), {Fov(camera, 0)} ({Fov(camera, 1)} to {Fov(camera, 2)})");

    [UnmanagedCallersOnly] private static nint InFront(nint its) => (nint)((CameraManager*)its)->Cameras[((CameraManager*)its)->ActiveCameraIndex].Value;

    private static void Cameras() {
        Headless.Asked(typeof(Control), "Instance", (nint)NativeMemory.AllocZeroed((nuint)sizeof(Control)));
        manager = CameraManager.Instance();
        Headless.Asked(typeof(CameraManager), "GetActiveCamera", (nint)(delegate* unmanaged<nint, nint>)&InFront);
        Headless.Answer("IPluginLog.Warning", args => { if(args.OfType<string>().Any(line => line.Contains("[camera]"))) warned++; return null; });
    }
    private static void Fresh() {
        world = Camera(6, 1.5f, 20, .78f);
        other = Camera(3, 2, 8, .7f);
        manager->Cameras[0] = world;
        manager->Cameras[3] = other;
        manager->ActiveCameraIndex = 0;
    }

    // ---- the plugin's

    private static Type Of(string type) => Headless.Dll.GetType("GrabbySlappy." + type, true)!;
    private static double now;
    private static bool phone;
    private static object Zoom() => Activator.CreateInstance(Of("CameraZoom"), Headless.Any, null, [() => phone, () => now], null)!;
    private static void Do(object on, string what, params object[] args) => on.GetType().GetMethod(what, Headless.Any)!.Invoke(on, args);

    private delegate bool IsOneOf(nint camera, ReadOnlySpan<nint> cameras);
    private static void Rules() {
        Fresh();
        var one = Of("GameCamera").GetMethods(Headless.Any).Single(m => m.Name == "IsOne" && m.GetParameters().Length == 2).CreateDelegate<IsOneOf>();
        Check("a camera is one of the manager's if its address is there", one(0x20, [0x10, 0, 0x20]) && !one(0x30, [0x10, 0, 0x20]) && !one(0x20, []));
        Check("...an empty place is none", !one(0, [0x10, 0, 0x20]));
        var of = Of("GameCamera").GetMethod("IsOne", Headless.Any, [typeof(nint)])!.CreateDelegate<Func<nint, bool>>();
        Check("...asked of the game: any of them, not only the one in front", of((nint)world) && of((nint)other) && !of((nint)world + 8));
        var fov = Of("GameCamera").GetMethod("IsFov", Headless.Any)!.CreateDelegate<Func<float, bool>>();
        Check("a field of view: the game's, a camera plugin's, nothing else", new[] { .69f, .78f, .05f, 2.5f }.All(fov) && !new[] { 0, -1, 3.2f, 1e30f, float.NaN, float.PositiveInfinity }.Any(fov));
    }

    private static void Held(Headless h) {
        Fresh();
        var zoom = Zoom();
        bool OverLeash() => (bool)h.Call("leashMouse.OverLeash")!;
        string Tick(bool ctrl = true, bool over = true, bool may = true) { Do(zoom, "Tick", ctrl, over, may); return Says(world); }
        var free = Says(world);
        now = 100;
        Check("Ctrl elsewhere: the camera's left alone", Tick(over: false) == free && Tick(ctrl: false) == free, Says(world));
        h.Call("leashMouse.BeginFrame", false, false);
        h.Call("leashMouse.WheelHere", 0f);
        Check("over somebody on a leash: it can't zoom, neither by distance nor by view", Tick(over: OverLeash()) == "6 6 (6 to 6), 0.78 (0.78 to 0.78)", Says(world));
        (world->Distance, world->InterpDistance, Fov(world, 0)) = (7, 9, .7f);
        Check("...what a wheel turn moved is back in the next frame", Tick() == "6 6 (6 to 6), 0.78 (0.78 to 0.78)", Says(world));
        now += .3;
        h.Call("leashMouse.BeginFrame", false, false);   // (a handle takes the mouse, the leash pickers don't run)
        Check("...a moment off them it's held on", Tick(over: OverLeash()) == "6 6 (6 to 6), 0.78 (0.78 to 0.78)", Says(world));
        now += .2;
        h.Call("leashMouse.BeginFrame", false, false);
        Check("...a skipped picker doesn't renew the hold", Tick(over: OverLeash()) == free, Says(world));
        Tick();
        Check("Ctrl let go: at once", Tick(ctrl: false) == free, Says(world));
        Tick();
        Check("typing, or the plugin off: at once too", Tick(may: false) == free, Says(world));
        Tick();
        phone = true;
        Check("the phone takes the camera: not held any more", Tick() == free, Says(world));
        phone = false;

        Tick();
        manager->ActiveCameraIndex = 3;
        Do(zoom, "Tick", true, true, true);
        Check("another one in front meanwhile: the first as it was, that one held", Says(world) == free && Says(other) == "3 3 (3 to 3), 0.7 (0.7 to 0.7)", $"{Says(world)}; {Says(other)}");
        // (gone, and something else in its place in memory)
        manager->ActiveCameraIndex = 0;
        manager->Cameras[3] = null;
        var left = Says(other);
        Do(zoom, "LetGo");
        Check("the one it was held on isn't the manager's any more: not written to", Says(other) == left, Says(other));
        Tick();
        Check("...and the one in front is held as ever", Tick(ctrl: false) == free && Tick() == "6 6 (6 to 6), 0.78 (0.78 to 0.78)", Says(world));
        Tick(ctrl: false);

        manager->ActiveCameraIndex = 1;   // (an empty place)
        Do(zoom, "Tick", true, true, true);
        Check("no camera in front: nothing's done", Says(world) == free, Says(world));
        Fresh();

        // (a game patch has moved them: something else is where the view was)
        warned = 0;
        Fov(world, 1) = 50;
        free = Says(world);
        Tick();
        Check("no field of view where it was: only the distance is held", Tick() == "6 6 (6 to 6), 0.78 (50 to 0.78)", Says(world));
        Tick(ctrl: false);
        Check("...and put back", Says(world) == free, Says(world));
        Tick();
        Tick(ctrl: false);
        Check("...told once", warned == 1, warned);
    }

    private static void PutBack() {
        Fresh();
        var zoom = Zoom();
        now = 200;
        Do(zoom, "Keep");
        (world->Distance, world->InterpDistance) = (6, 7);
        Do(zoom, "Turned");
        Check("a turn of the wheel for something else: the camera's back where it was", world->Distance == 6 && world->InterpDistance == 6, Says(world));
        now += .3;
        world->Distance = 6.5f;
        Do(zoom, "Keep");
        Do(zoom, "Forget");
        Do(zoom, "PutBack");
        Check("...and for a moment after", world->Distance == 6, Says(world));
        now += .3;
        world->Distance = 8;
        Do(zoom, "PutBack");
        Check("...then the wheel's the camera's again", world->Distance == 8, Says(world));
        Do(zoom, "Forget");
        Do(zoom, "Turned");
        Check("nothing kept, nothing put back", world->Distance == 8, Says(world));
    }

    // ---- a game's: BorrowedCamera

    private static bool Take(object on, GameCamera* camera) => (bool)on.GetType().GetMethod("Take", Headless.Any)!.Invoke(on, [Pointer.Box(camera, typeof(GameCamera*))])!;
    private static void Borrowed() {
        Fresh();
        var its = Activator.CreateInstance(Of("BorrowedCamera"), true)!;
        (world->DirH, world->DirV, world->DirVMin, world->DirVMax) = (1.2f, -.3f, -1.4f, .8f);
        bool Moved() {
            var fresh = Take(its, world);
            (world->DirH, world->DirV, world->DirVMin, world->DirVMax) = (-2, -1.5f, -1.5f, -1.5f);
            world->MinDistance = world->MaxDistance = world->Distance = world->InterpDistance = .2f;
            return fresh;
        }
        string Way(GameCamera* camera) => FormattableString.Invariant($"{camera->DirH} {camera->DirV} ({camera->DirVMin} to {camera->DirVMax})");
        Check("a game's camera: only now taken, then held", Moved() && !Moved());
        Do(its, "Back");
        Check("...done with, it's as it was: how far, which way, and what the wheel and the mouse may", Says(world) == "6 6 (1.5 to 20), 0.78 (0.69 to 0.78)" && Way(world) == "1.2 -0.3 (-1.4 to 0.8)", $"{Says(world)}, {Way(world)}");
        Moved();
        Take(its, other);
        Check("...another one in front: the first's given back", world->Distance == 6 && world->DirH == 1.2f, $"{Says(world)}, {Way(world)}");
        Do(its, "Back");
        Moved();
        manager->Cameras[0] = null;
        Do(its, "Back");
        Check("...one the game hasn't got any more isn't written to", world->Distance == .2f && world->DirH == -2, $"{Says(world)}, {Way(world)}");
        manager->Cameras[0] = world;
        Check("...and it can be taken again", Moved());
        manager->Cameras[0] = null;
        Do(its, "Turn", 1f);
        Check("...nor turned", world->DirH == -2, Way(world));
    }

    // ---- which way it looks

    private static void Way() {
        var ask = Of("CameraWay").GetMethod("Yaw", Headless.Any, [typeof(float?), typeof(float)])!;
        var facing = Of("CameraWay").GetMethod("Facing", Headless.Any)!.CreateDelegate<Func<int, float, float>>();
        for(var way = 1; way <= 4; way++) {
            var on = Activator.CreateInstance(Of("CameraWay"), true)!;
            float Yaw(float? seen, float turn) => (float)ask.Invoke(on, [seen, turn])!;
            bool Near(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, MathF.Tau)) < 1e-3f;
            var before = Near(Yaw(null, .4f), facing(1, .4f));
            var seen = true;
            for(var i = 0; i < 9; i++) seen &= Yaw(facing(way, .3f), .3f) == facing(way, .3f);
            var early = Near(Yaw(null, .4f), facing(1, .4f));
            Yaw(facing(way, .3f), .3f);
            Check($"way {way} round: as seen while it can be, and learned after ten times", before && seen && early && Near(Yaw(null, .4f), facing(way, .4f)), $"{before} {seen} {early} {Yaw(null, .4f)}");
        }
    }
}
