using System;
using System.Collections.Generic;
using System.IO;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;

namespace GrabbySlappy.Tests;

// Where a handle in the world is on the screen, and how the mouse moves it (source/HandleScreen.cs, HandleLens.cs): the built GrabbySlappy.dll
// outside the game (tests/Contracts/Headless.cs), with a lens made up here, and a camera of the game's that's made up too.
internal static class Program {
    private static int failed;
    private static int gameAsked;
    private static bool gameSees = true;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static int Main() {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run();   // (Dalamud's types are there only from here on)
    }

    // ---- the plugin's

    private static Type Of(string type) => Headless.Dll.GetType("GrabbySlappy." + type, true)!;
    private static object Lens(Vector3 eye, Vector3 way, Vector3 up, float degrees, Vector2 at, Vector2 size) {
        way = Vector3.Normalize(way);
        var right = Vector3.Normalize(Vector3.Cross(up, way));
        return Activator.CreateInstance(Of("HandleLens"), eye, way, right, Vector3.Cross(way, right), degrees * MathF.PI / 180, at, size)!;
    }
    /// <summary>Handles seen through this lens. None: by the game's camera.</summary>
    private static object Handles(object? lens) {
        var maybe = typeof(Nullable<>).MakeGenericType(Of("HandleLens"));
        var gives = Expression.Lambda(typeof(Func<>).MakeGenericType(maybe), lens == null ? Expression.Default(maybe) : Expression.Convert(Expression.Constant(lens), maybe)).Compile();
        return Activator.CreateInstance(Of("HandleScreen"), Headless.Any, null, [gives], null)!;
    }
    private static bool Ask(object on, string what, object?[] args) => (bool)on.GetType().GetMethod(what, Headless.Any)!.Invoke(on, args)!;
    private static (bool Ok, Vector2 At, Vector3 Right, Vector3 Down) Seen(object on, Vector3 world) {
        object?[] args = [world, null, null, null];
        var ok = Ask(on, "PhoneHandleProjection", args);
        return (ok, (Vector2)args[1]!, (Vector3)args[2]!, (Vector3)args[3]!);
    }
    private static (bool Ok, Vector3 Right, Vector3 Down) Ways(object on, Vector3 world) {
        object?[] args = [world, null, null];
        var ok = Ask(on, "ScreenWays", args);
        return (ok, (Vector3)args[1]!, (Vector3)args[2]!);
    }
    private static (bool Ok, Vector3 By) Move(object on, Vector3 world, Vector2 mouse) {
        object?[] args = [world, mouse, null];
        var ok = Ask(on, "ScreenMove", args);
        return (ok, (Vector3)args[2]!);
    }

    /// <summary>The game's camera here: far off, seen along no axis, 300 pixels a metre.</summary>
    private static Vector2 GameAt(Vector3 world) => new(400 + 300 * Vector3.Dot(world, GameRight), 300 - 300 * Vector3.Dot(world, GameUp));
    private static readonly Vector3 GameRight = Vector3.Normalize(new(1, 0, -1)), GameUp = Vector3.Normalize(new(-1, 4, -1));

    private static int Run() {
        Headless.Answer("IGameGui.WorldToScreen", args => { gameAsked++; args[1] = GameAt((Vector3)args[0]!); return gameSees; });
        var h = Headless.Start();

        // (90 degrees high at 5 m: 10 m are the picture's height)
        var straight = Handles(Lens(new(0, 0, 5), Vector3.UnitZ, Vector3.UnitY, 90, new(100, 50), new(1600, 1000)));
        var middle = Seen(straight, default);
        Check("the lens: what it looks at is in the picture's middle", middle.Ok && Vector2.Distance(middle.At, new(900, 550)) < .01f, middle);
        var off = Seen(straight, new(1, 2, 0));
        Check("...a metre to the right is to the right, two up are up", off.Ok && Vector2.Distance(off.At, new(1000, 350)) < .01f, off);
        var nearer = Seen(straight, new(1, 2, 2.5f));
        Check("...and at half the distance twice as far off", nearer.Ok && Vector2.Distance(nearer.At, new(1100, 150)) < .01f, nearer);
        var beyond = Seen(straight, new(40, 0, 0));
        Check("...beyond the picture's edge it's still told where", beyond.Ok && Vector2.Distance(beyond.At, new(4900, 550)) < .1f, beyond);
        var behind = Seen(straight, new(0, 1, 9));
        Check("...behind the lens too: a number, not nothing", behind.Ok && float.IsFinite(behind.At.X + behind.At.Y), behind);
        var over = Seen(Handles(Lens(new(0, 0, 5), Vector3.UnitZ, -Vector3.UnitY, 90, new(100, 50), new(1600, 1000))), new(1, 2, 0));
        Check("...the phone held upside down: the picture is, too", over.Ok && Vector2.Distance(over.At, new(800, 750)) < .01f, over);

        var random = new Random(3);
        float Some(float most) => (random.NextSingle() * 2 - 1) * most;
        var (far, deep) = (0f, 0f);
        for(var i = 0; i < 200; i++) {
            var way = Vector3.Normalize(new Vector3(Some(1), Some(.8f), Some(1)) + new Vector3(0, 0, 1.5f));
            var eye = new Vector3(Some(50), Some(5), Some(50));
            var at = eye - way * (.4f + random.NextSingle() * 3) + new Vector3(Some(.3f), Some(.3f), 0);
            var lens = Handles(Lens(eye, way, new(Some(.3f), 1, Some(.3f)), 30 + random.NextSingle() * 60, new(Some(200), Some(200)), new(1920, 1080)));
            var mouse = new Vector2(Some(60), Some(60));
            var (ok, by) = Move(lens, at, mouse);
            far = MathF.Max(far, ok ? Vector2.Distance(Seen(lens, at + by).At, Seen(lens, at).At + mouse) : float.MaxValue);
            deep = MathF.Max(deep, MathF.Abs(Vector3.Dot(by, way)));
        }
        Check("a handle dragged through the lens stays under the mouse, 200 made up", far < .1f, $"{far} pixels off");
        Check("...neither nearer nor further", deep < 1e-4f, $"{deep} m");
        Check("the lens there: the game's camera isn't asked", gameAsked == 0, gameAsked);

        var game = Handles(null);
        Check("no lens: nothing is seen through it", !Seen(game, default).Ok);
        var ways = Ways(game, new(.2f, 1, .1f));
        Check("...the ways are the game's camera's", ways.Ok && Vector3.Distance(ways.Right, GameRight * 300) < .1f && Vector3.Distance(ways.Down, GameUp * -300) < .1f, ways);
        var moved = Move(game, new(.2f, 1, .1f), new(24, -9));
        var to = GameAt(new Vector3(.2f, 1, .1f) + moved.By) - GameAt(new(.2f, 1, .1f));
        Check("...and a handle dragged stays under the mouse", moved.Ok && Vector2.Distance(to, new(24, -9)) < .05f, to);
        gameSees = false;
        Check("...one the game's camera doesn't see: no ways, no move", !Ways(game, default).Ok && Move(game, default, new(5, 5)) is { Ok: false, By: var none } && none == default);

        LeashSpots(h);
        LeashGrid();
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void LeashSpots(Headless h) {
        int Pick(string part, params (float Pixels, float Depth)[] points) {
            h.Call("leashMouse.spots.Begin", Enum.Parse(Of("SkinSpotPicker+Part"), part), Vector2.Zero, Vector3.Zero, 2f);
            // A cell gives back its last point first.
            for(var i = points.Length - 1; i >= 0; i--)
                h.Call("leashMouse.spots.Offer", (nint)(i + 1), null, new Vector3(0, 0, points[i].Depth),
                    new Vector2(points[i].Pixels, 0), Vector3.Zero, null, null, (long)i);
            var hit = h.Call("leashMouse.spots.Best", (object?)null);
            return hit == null ? 0 : (int)(nint)Headless.Field(hit.GetType(), "Actor")!.GetValue(hit)!;
        }
        Check("clip at double scale: 60 px is outside, 32 mm behind the front is in", Pick("Body", (2, 1.032f), (50, 1), (60, .5f)) == 1);
        Check("minion: 32 mm is behind the front layer, first of two equally close wins", Pick("Minion", (2, 1.032f), (50, 1), (50, 1), (60, .5f)) == 2);
        Check("clamps: just inside 80 px counts, the front layer ends at 35 mm", Pick("Clamps", (79, 1), (1, 1.036f), (65, 1.035f), (80, .5f)) == 3);
    }

    private static void LeashGrid() {
        var type = Of("SkinSpotPicker+Grid");
        var grid = Activator.CreateInstance(type, true)!;
        var found = new List<(Vector3 World, int Index, Vector2 Dot)>();
        void Call(string method, params object[] args) => type.GetMethod(method, Headless.Any)!.Invoke(grid, args);
        object View(Matrix4x4 matrix) => Activator.CreateInstance(Of("ScreenProjection"), matrix, new Vector2(100, 50), new Vector2(128))!;
        void Look(float x, float shift = 0) => Call("Near", View(Matrix4x4.CreateTranslation(shift, 0, 0)), new Vector2(x, 178), 3f, found);
        Call("Add", new Vector3(-1f / 128, 0, 1), 1);
        Call("Add", new Vector3(1f / 128, 0, 1), 2);
        Call("Add", new Vector3(-.9375f, 0, 1), 3);
        Call("Add", new Vector3(1.25f, 0, 1), 4);
        Look(228);
        Check("clip either side of a cell edge, far cells left out", found.Count == 2 && found.Exists(p => p.Index == 1) && found.Exists(p => p.Index == 2));
        Look(108);
        Check("only the mouse moved", found.Count == 1 && found[0].Index == 3);
        Look(260, -1);
        Check("the camera brought a point into view", found.Count == 1 && found[0].Index == 4 && found[0].Dot == new Vector2(260, 178));
        Call("Clear");
        Call("Add", new Vector3(1.375f, 0, 1), 5);
        Look(276, -1);
        Check("the skin moved under the same camera", found.Count == 1 && found[0].Index == 5 && found[0].Dot.X == 276);

        var root = Activator.CreateInstance(Of("SkinSpotPicker+Transform"), new Vector3(.25f, 0, 0),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), new Vector3(2, 1, 1))!;
        var half = new Vector3(.125f, .0625f, .125f);
        bool Near(float y) => Ask(root, "NearBox", [View(Matrix4x4.Identity), -half, half, new Vector2(260, y), 3f]);
        Check("a turned and scaled minion reaches the pick radius", Near(144) && !Near(141));
        var through = Matrix4x4.Identity;
        through.M34 = 1; through.M44 = 0;
        Check("keep a box across the camera, skip one behind it",
            Ask(root, "NearBox", [View(through), -half, half, Vector2.Zero, 3f]) &&
            !Ask(root, "NearBox", [View(through), -half - Vector3.UnitZ, half - Vector3.UnitZ, Vector2.Zero, 3f]));
    }
}
