using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace GrabbySlappy.Tests;

/// <summary>What the phone poses, on a body that moves all the while.</summary>
internal static unsafe class Scenes {
    internal const float Lasts = 2.4f;
    /// <summary>The lens this much further off, metres: what a hair's breadth does to the search for an arm out of the picture.</summary>
    internal static float Nudge;
    private const float Degree = MathF.PI / 180;
    private static readonly Vector3 Here = new(10, 2, 5);
    private static SceneCamera* camera;

    internal enum Use { Selfie, Back, Me, Pair }
    /// <param name="Round">Which way round the body the lens is, degrees (+: its left), and how high: at the start and the end of a wide swing.</param>
    /// <param name="Moves">How the body moves meanwhile.</param>
    /// <param name="Held">The hold: one of PhonePose's by name, "twisted": every joint turned by hand. Null: as it comes.</param>
    /// <param name="Also">What happens on the way.</param>
    internal sealed record One(string Name, Use Use, (Vector2 From, Vector2 To) Round, string Moves = "sways", bool Right = false, float Stick = 0, string? Held = null,
        float Size = 1, float Scale = 1, bool Bare = false, float Screen = 16 / 9f, float Fov = .92f, string Also = "", Vector3 Offset = default);

    internal static IEnumerable<One> All() {
        (Vector2, Vector2) Round(float a, float up, float b, float upTo) => (new(a, up), new(b, upTo));
        foreach(var right in new[] { false, true }) {
            var hand = right ? "right" : "left";
            One Selfie(string name, (Vector2, Vector2) round, string moves = "sways") => new($"selfie, {hand}: {name}", Use.Selfie, round, moves, right);
            yield return Selfie("before the face", Round(-15, 0, 15, 8));
            yield return Selfie("from one side to the other", Round(-75, 10, 80, -5));
            yield return Selfie("far round behind", Round(80, 0, 165, 20));
            yield return Selfie("high", Round(-20, 30, 25, 80));
            yield return Selfie("low", Round(20, -15, -25, -75));
            yield return Selfie("dancing", Round(-40, 0, 45, 15), "dances");
            yield return Selfie("lying down", Round(-20, 25, 25, 60), "lies");
            yield return Selfie("crouched", Round(-30, 5, 40, 30), "crouches");
            yield return Selfie("portrait", Round(-35, 5, 35, 0)) with { Screen = 9 / 16f, Fov = 1.3f };
            yield return Selfie("landscape, zoomed in", Round(-35, 5, 35, 0)) with { Screen = 21 / 9f, Fov = .45f };
            yield return Selfie("a small one", Round(-50, 0, 50, 25)) with { Size = .62f };
            yield return Selfie("a tall one, two joints to a finger", Round(-50, 0, 50, 25)) with { Size = 1.08f, Scale = 1.12f, Bare = true };
            yield return Selfie("held as set before", Round(-45, 0, 50, 25)) with { Held = "OldSelfie" };
            yield return Selfie("held as set before, high and far round", Round(60, 20, 140, 75)) with { Held = "OldSelfie" };
            yield return Selfie("put away halfway", Round(-45, 0, 50, 10)) with { Also = "away" };
            yield return Selfie("to the other hand halfway", Round(-30, 0, 30, 10)) with { Also = "swap" };
            yield return Selfie("the other hand on the chest", Round(-60, 0, 70, 10)) with { Also = "chest" };
            yield return Selfie("the other hand on somebody", Round(-60, 0, 70, 10)) with { Also = "somebody" };
            foreach(var (stick, length) in new[] { (.2f, "short"), (.6f, "middling"), (1.2f, "long") }) {
                yield return Selfie($"a {length} stick, round", Round(-100, 0, 110, 25)) with { Stick = stick };
                yield return Selfie($"a {length} stick, from below to above", Round(30, -70, -25, 80)) with { Stick = stick };
            }
            yield return Selfie("a stick, lying down", Round(-20, 20, 30, 60), "lies") with { Stick = .6f };
            yield return Selfie("a stick, dancing", Round(-60, 0, 60, 30), "dances") with { Stick = .8f };
            yield return Selfie("a stick, a small one", Round(-60, 0, 60, 30)) with { Stick = .6f, Size = .62f, Bare = true };
            yield return Selfie("from the hand to the stick", Round(-20, 0, 25, 10)) with { Also = "to stick" };
            yield return Selfie("a stick, to the other hand halfway", Round(-20, 0, 25, 10)) with { Stick = .5f, Also = "swap" };

            yield return new($"back, {hand}", Use.Back, Round(-20, 0, 20, 10), "sways", right, Offset: new(right ? -.1f : .1f, -.05f, .42f));
            yield return new($"back, {hand}: held as set before, dancing", Use.Back, Round(-20, 0, 20, 10), "dances", right, Held: "OldBack", Offset: new(right ? -.1f : .1f, .05f, .5f));
            foreach(var (held, name) in new (string?, string)[] { (null, "as it comes"), ("WireMe", "as set before"), ("RemoteDefault", "low, as a remote"), ("twisted", "every joint turned") }) {
                yield return new($"me, {hand}: {name}", Use.Me, default, "sways", right, Held: held);
                yield return new($"me, {hand}: {name}, dancing", Use.Me, default, "dances", right, Held: held, Size: .8f);
            }
            yield return new($"a pair, {hand}: before the face", Use.Pair, default, "sways", right, Held: "SeenDefault", Offset: new(right ? -.12f : .12f, .02f, .5f));
            yield return new($"a pair, {hand}: as an older one sends it", Use.Pair, default, "sways", right, Held: "WireSeen", Offset: new(right ? -.2f : .2f, .1f, .5f));
            yield return new($"a pair, {hand}: out past the arm, dancing", Use.Pair, default, "dances", right, Held: "SeenDefault", Offset: new(right ? -.6f : .6f, .1f, .5f));
            yield return new($"a pair, {hand}: on a stick", Use.Pair, default, "sways", right, Stick: .6f, Held: "SeenDefault", Offset: new(right ? -.25f : .25f, -.2f, .3f));
            yield return new($"a pair, {hand}: put away halfway, lying", Use.Pair, default, "lies", right, Held: "SeenDefault", Also: "away", Offset: new(right ? -.12f : .12f, .1f, .45f));
        }
        // (many more by chance, so that nothing hangs on the ones thought of)
        var random = new Random(5);
        float R(float a, float b) => a + (b - a) * random.NextSingle();
        for(var i = 0; i < 40; i++) {
            var stick = i % 4 == 1;
            yield return new($"by chance {i}", i % 4 == 3 ? Use.Pair : Use.Selfie, (new(R(-170, 170), R(-70, 80)), new(R(-170, 170), R(-70, 80))), new[] { "sways", "dances", "sways", "lies", "crouches" }[i % 5],
                random.Next(2) == 0, stick ? R(.2f, 1.2f) : 0, new[] { null, "OldSelfie", null, "SeenDefault" }[i % 4], R(.6f, 1.15f), R(.8f, 1.2f), i % 7 == 0, R(.5f, 2.4f), R(.3f, 1.5f),
                Offset: new(R(-.5f, .5f), R(-.4f, .5f), R(.1f, .6f)));
        }
    }

    // ---- the body

    private static Quaternion Turn(float x, float y, float z) => Quaternion.CreateFromYawPitchRoll(y * Degree, x * Degree, z * Degree);
    private static Quaternion Wave(float t, float x, float y, float z, float speed, float from) => Turn(x * MathF.Sin(t * speed + from), y * MathF.Sin(t * speed * .8f + from + 1), z * MathF.Sin(t * speed * 1.2f + from + 2));

    /// <summary>...at that time. The one arm a hand is kept in place with is left still.</summary>
    private static (Func<string, Quaternion> Turned, Vector3 Hips) Moved(One scene, float t, bool still) {
        var much = scene.Moves switch { "dances" => 1f, "lies" => .3f, _ => .3f };
        var speed = scene.Moves == "dances" ? 5.5f : 2.2f;
        Quaternion Of(string name) {
            var own = name switch {
                "n_hara" => scene.Moves switch { "lies" => Turn(-82, 12 * MathF.Sin(t), 0), "dances" => Turn(6 * MathF.Sin(t * 5), 60 * MathF.Sin(t * 1.3f), 0), _ => Turn(0, 5 * MathF.Sin(t), 0) },
                "j_sebo_a" or "j_sebo_b" or "j_sebo_c" => Wave(t, 9, 10, 8, speed, name[^1]),
                "j_kubi" or "j_kao" => Wave(t, 14, 20, 10, speed, name[^1]),
                _ when still => Quaternion.Identity,
                _ when name.StartsWith("j_sako_") => Wave(t, 5, 5, 8, speed, name[^1]),
                _ when name.StartsWith("j_ude_a_") => Wave(t, 40, 30, 35, speed, name[^1]),
                _ when name.StartsWith("j_ude_b_") => Wave(t, 30, 30, 30, speed, name[^1] + 2),
                _ when name.StartsWith("j_te_") => Wave(t, 40, 20, 30, speed, name[^1] + 4),
                _ when name.StartsWith("j_asi_a_") => scene.Moves == "crouches" ? Turn(-50, 0, 0) : Turn(-4 + 3 * MathF.Sin(t * speed + name[^1]), 0, 0),
                _ when name.StartsWith("j_asi_b_") => scene.Moves == "crouches" ? Turn(100, 0, 0) : Turn(8, 0, 0),
                _ when name.StartsWith("j_asi_d_") => scene.Moves == "crouches" ? Turn(-50, 0, 0) : Turn(-4, 0, 0),
                _ => Quaternion.Identity,
            };
            return name == "n_hara" || name.StartsWith("j_asi_") ? own : Quaternion.Slerp(Quaternion.Identity, own, much);
        }
        var hips = new Vector3(.03f * MathF.Sin(t * speed), scene.Moves switch { "lies" => -.8f, "crouches" => -.3f, _ => -.01f }, .02f * MathF.Cos(t * speed)) * scene.Size;
        return (Of, hips);
    }

    // ---- the plugin

    private static object Known(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on)!;
    private static object? Do(object on, string method, params object?[] args) => on.GetType().GetMethods(Headless.Any).Single(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(on, args);

    private static void Camera(Vector3 at, Vector3 looks) {
        if(camera == null) {
            camera = (SceneCamera*)NativeMemory.AllocZeroed((nuint)sizeof(SceneCamera));
            var place = (nint*)NativeMemory.AllocZeroed(16);
            *place = (nint)NativeMemory.AllocZeroed(0x1000);
            Headless.Asked(typeof(SceneCameraManager), "Instance", (nint)place);
        }
        SceneCameraManager.Instance()->Cameras[0] = camera;
        ((SceneObject*)camera)->Position = at;
        camera->LookAtVector = looks;
    }

    /// <summary>How far into the shot the deepest joint of the phone's hand is, metres (a minus: that far out of it).</summary>
    private static float InPicture(One scene, IEnumerable<(string Name, Vector3 At, Quaternion Turn)> all, Vector3 looks, Vector3 from) {
        var back = Vector3.Transform(Vector3.Normalize(from - looks), Quaternion.Inverse(standing));
        var right = Vector3.Normalize(Vector3.Cross(-back, Vector3.UnitY));
        var up = Vector3.Cross(right, -back);
        var lens = Vector3.Transform(from - Here, Quaternion.Inverse(standing)) / scene.Scale;
        var slope = MathF.Tan(scene.Fov / 2);
        var side = scene.Right ? "_r" : "_l";
        var worst = float.MinValue;
        foreach(var (name, at, _) in all) {
            if(!name.EndsWith(side) || !new[] { "j_te_", "j_hito_", "j_naka_", "j_kusu_", "j_ko_", "j_oya_", "iv_" }.Any(name.StartsWith)) continue;
            var off = at - lens;
            float Side(Vector3 way, float wide) => Vector3.Dot(off, Vector3.Normalize(way + back * (slope * wide)));
            var most = MathF.Min(scene.Screen, 16 / 9f);
            worst = MathF.Max(worst, -new[] { Side(right, most), Side(-right, most), Side(up, 1), Side(-up, 1) }.Max());
        }
        return worst;
    }
    private static Quaternion standing;

    internal delegate void Frame(One scene, int frame, Holder body, IEnumerable<(string Name, Vector3 At, Quaternion Turn)> all);

    internal static void Play(One scene, float dt, Frame seen) {
        var h = Headless.Start();
        var pair = scene.Use == Use.Pair;
        var me = Headless.Someone("Testa Probe", 0, Here + (pair ? new Vector3(3, 0, 3) : default));
        var other = Headless.Someone("Proba Secunda", 2, Here + (pair ? default : new Vector3(3, 0, 3)));
        Headless.Around(me, other);
        var who = pair ? other.Address : me.Address;
        var body = new Holder(who, Here, .6f, scene.Size, scene.Scale, scene.Bare);
        standing = body.Facing;
        ((Character*)who)->Mode = CharacterModes.Normal;
        h.Setting("Enabled", true);
        h.Setting("PhoneRightHand", scene.Right);
        h.Setting("PhoneStick", scene.Stick > 0);
        if(scene.Stick > 0) h.Setting("PhoneStickLength", scene.Stick);
        var side = scene.Right ? 1 : 0;

        object? held = null;
        if(scene.Held != null) {
            var type = Headless.Dll.GetType("GrabbySlappy.PhonePose", true)!;
            held = type.GetMethod(scene.Held == "twisted" ? "SeenDefault" : scene.Held, Headless.Any)!.Invoke(null, null)!;
            if(scene.Held == "twisted")
                foreach(var (name, value) in new[] { ("WristBend", -16f), ("WristSide", 34f), ("WristTwist", 27f), ("UpperTwist", -34f), ("ForeTwist", 51f), ("HandTilt", 12f), ("ElbowOut", 1.4f) }) Headless.Set(held, name, value);
            h.Setting(scene.Use switch { Use.Selfie => "PhoneSelfie", Use.Back => "PhoneBack", _ => "PhoneMe" }, held);
        }
        var pal = pair ? Headless.New("RemotePlayer", ("Uid", "TESTAPAL22"), ("Owner", who)) : null;
        if(pal != null) {
            ((IDictionary)h.Get("remotes")!)["TESTAPAL22"] = pal;
            Headless.Set(pal, "PhoneUp", true);
            Headless.Set(pal, "PhoneHeld", held);
            Headless.Set(pal, "PhoneHand", side);
            Headless.Set(pal, "PhoneSize", 1f);
        } else {
            h["phone.phoneCam"] = scene.Use switch { Use.Selfie => 0, Use.Back => 1, _ => 2 };
            h["phoneUp"] = true;
            h["phone.phoneFovNow"] = scene.Fov;
            h["phoneShape.screen"] = scene.Screen;
            h["phoneCamera.pivotKnown"] = scene.Use != Use.Me;
            h["phone.phoneOffset"] = scene.Use == Use.Me ? h.Call("phone.get_MeSpot") : scene.Offset;
        }
        var standIns = Headless.New("HeldStandIns");
        var holders = (IDictionary)Known(h.Its("phoneBodies"), "holders");
        var otherArm = new[] { "j_ude_a_", "j_ude_b_", "j_te_" }.Select(b => body.Of(b + (scene.Right ? "l" : "r"))).ToHashSet();
        double Clock() => (double)Headless.Kind("Phone")!.GetProperty("Clock", Headless.Any)!.GetValue(null)!;
        var before = Clock();

        var frames = (int)(Lasts / dt);
        for(var i = 0; i < frames; i++) {
            var t = i * dt;
            var half = t >= Lasts * .5f;
            if(half && scene.Also == "swap") h.Setting("PhoneRightHand", !scene.Right);
            if(half && scene.Also == "to stick") { h.Setting("PhoneStick", true); h.Setting("PhoneStickLength", .4f); }
            if(half && scene.Also == "away") { if(pal != null) Headless.Set(pal, "PhoneUp", false); else h["phoneUp"] = false; }
            Headless.Dll.GetType("GrabbySlappy.Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            h.Call("BoneUpdate");
            h["lastDt"] = dt;
            h.Call("placedHands.Tick60", dt);
            h.Call("PreparePlacedArms");
            var (turned, hips) = Moved(scene, t, scene.Also is "chest" or "somebody");
            body.Move(turned, hips);
            if(scene.Also is "chest" or "somebody") {
                h.Put("handsPosedNow", who, otherArm);
                var hand = Headless.New("HandHold", ("Actor", scene.Also == "chest" ? who : other.Address), ("Zone", 0));
                ((Array)h.Get(Headless.OwnHands)!).SetValue(hand, 1 - side);
            }

            // (the lens: out from the face, the way the picture's taken from)
            var share = .5f - .5f * MathF.Cos(t / Lasts * MathF.PI);
            var round = Vector2.Lerp(scene.Round.From, scene.Round.To, share) * Degree;
            var way = Vector3.Transform(new Vector3(MathF.Sin(round.X) * MathF.Cos(round.Y), MathF.Sin(round.Y), MathF.Cos(round.X) * MathF.Cos(round.Y)), body.Facing);
            var face = body.World(body.Model("j_kao") + new Vector3(0, .05f, .06f) * scene.Size);
            var stick = scene.Stick > 0 ? scene.Stick : scene.Also == "to stick" && half ? .4f : 0;
            Camera(face + way * ((.5f + stick) * scene.Size * scene.Scale + Nudge), face);
            if(!pair) h["phone.selfieRound"] = round.X;
            if(pal != null) {
                var glide = Headless.PairValue(pal, "PhoneGlide")!;
                var swung = new Vector3(.12f * MathF.Sin(t * 1.9f), .08f * MathF.Sin(t * 1.4f), .05f * MathF.Cos(t * 1.7f));
                var spot = Activator.CreateInstance(glide.GetType().GetNestedType("Spot", Headless.Any)!, scene.Offset + swung,
                    scene.Stick > 0 ? Vector3.Normalize(new(.3f + swung.X * 4, .6f, .7f)) * scene.Stick : null, .5f + swung.Y * 3, scene.Held == "SeenDefault" ? Vector3.Normalize(new(swung.X * 3, .1f, -1)) : null);
                Do(glide, "Clear");
                Do(glide, "Say", spot, Clock(), double.NaN);
            }
            // (what goes by the wall's clock: told that this frame came just when it should have)
            var now = Clock();
            foreach(var holder in holders.Values) {
                foreach(var name in new[] { "SwitchedAt", "ArmSeenAt" }) {
                    var field = Headless.Field(holder!.GetType(), name)!;
                    if((double)field.GetValue(holder)! is > 0 and var at) field.SetValue(holder, at + (now - before) - dt);
                }
                Headless.Set(Known(holder!, "Life"), "still", -1e9f);   // (what the arm does by itself goes by the hour of the day: held still)
            }
            before = now;
            var poser = h.Its("phonePoser");
            // (only builds from before arms.txt have this one)
            if(Headless.Field(poser.GetType(), "ownArmAt") is { } arm && (long)arm.GetValue(poser)! != 0)
                arm.SetValue(poser, System.Diagnostics.Stopwatch.GetTimestamp() - (long)(dt * System.Diagnostics.Stopwatch.Frequency));
            Do(standIns, "Begin");
            Do(poser, "ApplyPhones", standIns);
            if(h.Errors.FirstOrDefault(e => !e.Contains("[hook]")) is { } wrong) throw new InvalidOperationException($"{scene.Name}: {wrong}");

            var all = body.Now().ToList();
            var its = holders.Count > 0 && holders.Contains(who) ? holders[who] : null;
            if(its != null && Known2(its, "Phone") is ValueTuple<Vector3, Quaternion> phone) all.Add(("phone", phone.Item1, phone.Item2));
            if(!pair) {
                // (what the picture's taken by)
                all.Add(("picture: hold", (Vector3)h.Call("phone.get_Offset")!, Quaternion.Identity));
                all.Add(("picture: shoulder", (Vector3)h.Get("phone.myShoulderAt")! - Here, Quaternion.Identity));
                if(scene.Use == Use.Selfie && scene.Stick == 0 && !half) all.Add(("hand in the picture", new(InPicture(scene, all, camera->LookAtVector, ((SceneObject*)camera)->Position), 0, 0), Quaternion.Identity));
                all.Add(("picture: reach", new((float)h.Get("phone.myArmReach")!, 0, 0), Quaternion.Identity));
            }
            var sticks = (IDictionary)Known(poser, "stickEnds");
            if(sticks.Contains(who) && sticks[who] is ValueTuple<Vector3, Vector3, Quaternion> end) {
                all.Add(("stick's end", end.Item1 - Here, Quaternion.Identity));
                all.Add(("stick's phone", end.Item2 - Here, end.Item3));
            }
            seen(scene, i, body, all);
        }
        static object? Known2(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on);
    }
}
