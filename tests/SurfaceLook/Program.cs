using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace GrabbySlappy.Tests;

// Where a prop can be put down, by what's seen under the mouse: a table, its edge, a slope, a cup in the way, a wall, somebody's knee. The built
// dll outside the game (tests/Contracts/Headless.cs). numbers.txt was written by the build before any of it was taken out of Plugin (10f09e41).
//   dotnet run            today's Debug build
//   dotnet run -- write   numbers.txt anew: only for a new case, never to make this pass
internal static partial class Program {
    private static readonly List<(string Name, string Said)> seen = new();
    private static int failed;

    private static void Check(bool right, string what, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args is ["write"]);   // (Dalamud's types are there only from here on)
    }

    private static int Run(bool write) {
        Spots();
        Standing();
        People();
        Asked();
        var file = Path.Combine(Headless.Meta("Here"), "numbers.txt");
        if(write) File.WriteAllLines(file, seen.Select(s => $"{s.Name}: {s.Said}"));
        var were = File.ReadAllLines(file).Select(l => l.Split(": ", 2)).ToDictionary(l => l[0], l => l[1]);
        Check(were.Keys.Order().SequenceEqual(seen.Select(s => s.Name).Order()), "the cases are those of numbers.txt");
        foreach(var part in seen.GroupBy(s => s.Name.Split(',')[0])) {
            var off = part.Where(s => !were.TryGetValue(s.Name, out var was) || !Same(was, s.Said)).Select(s => s.Name).ToList();
            Check(off.Count == 0, $"{part.Key}: as it was, {part.Count()} of them", string.Join("; ", off.Take(5)));
        }
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>The same, but for what another processor rounds otherwise.</summary>
    private static bool Same(string was, string now) {
        if(was == now) return true;
        string[] a = was.Split(' '), b = now.Split(' ');
        return a.Length == b.Length && a.Zip(b).All(p => p.First == p.Second || float.TryParse(p.First, CultureInfo.InvariantCulture, out var x) && float.TryParse(p.Second, CultureInfo.InvariantCulture, out var y) && MathF.Abs(x - y) < 2e-5f);
    }

    private static string Said(object? of) => of switch {
        null => "none",
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        bool b => b ? "1" : "0",
        Vector3 v => $"{Said(v.X)} {Said(v.Y)} {Said(v.Z)}",
        _ => of.ToString()!,
    };
    private static void See(string name, params object?[] of) => seen.Add((name, string.Join(' ', of.Select(Said))));

    // ---- by name, wherever it is

    private static MethodInfo Plain(string name, Type? first = null) => new[] { "Plugin", "SurfaceSpots", "SurfaceLook" }.Select(n => Headless.Dll.GetType($"GrabbySlappy.{n}")).Where(t => t != null)
        .SelectMany(t => t!.GetMethods(Headless.Any | BindingFlags.DeclaredOnly)).Single(m => m.Name == name && m.IsStatic && (first == null || m.GetParameters()[0].ParameterType == first));

    // ---- what's seen: a camera's look at boxes and slopes

    private const int Side = 32;
    /// <summary>What a ray meets first: how far along it.</summary>
    private delegate float? Thing(Vector3 from, Vector3 way);

    private static Thing Block(Vector3 least, Vector3 most) => (from, way) => {
        float near = 0, far = float.MaxValue;
        for(var i = 0; i < 3; i++) {
            if(MathF.Abs(way[i]) < 1e-9f) { if(from[i] < least[i] || from[i] > most[i]) return null; continue; }
            float a = (least[i] - from[i]) / way[i], b = (most[i] - from[i]) / way[i];
            (near, far) = (MathF.Max(near, MathF.Min(a, b)), MathF.Min(far, MathF.Max(a, b)));
        }
        return near <= far && near > 0 ? near : null;
    };
    private static Thing Slope(Vector3 on, float degrees) {
        var (s, c) = MathF.SinCos(degrees * MathF.PI / 180);
        var up = new Vector3(s, c, 0);
        return (from, way) => Vector3.Dot(way, up) is < -1e-6f and var down && Vector3.Dot(on - from, up) / down is > 0 and var t ? t : null;
    }
    private static Thing Cup(Vector3 foot, float wide, float high) => (from, way) => {
        // (a round one: its side, or its top)
        Vector2 o = new(from.X - foot.X, from.Z - foot.Z), d = new(way.X, way.Z);
        float a = d.LengthSquared(), b = Vector2.Dot(o, d), e = b * b - a * (o.LengthSquared() - wide * wide);
        float? best = null;
        if(e > 0 && (-b - MathF.Sqrt(e)) / a is > 0 and var t && from.Y + way.Y * t - foot.Y is var y && y > 0 && y < high) best = t;
        if((foot.Y + high - from.Y) / way.Y is > 0 and var top && (o + d * top).Length() < wide && (best == null || top < best)) best = top;
        return best;
    };

    /// <summary>The places of a look at something, as the depth probe gives them: from the top left. Wavering by so much, always the same way.</summary>
    private static Vector3?[] Look(Vector3 eye, Vector3 at, float round, float waver, params Thing[] things) {
        var ahead = Vector3.Normalize(at - eye);
        var right = Vector3.Normalize(Vector3.Cross(ahead, Vector3.UnitY));
        var up = Vector3.Cross(right, ahead);
        var random = new Random(7);
        var places = new Vector3?[Side * Side];
        for(var y = 0; y < Side; y++) for(var x = 0; x < Side; x++) {
            var way = Vector3.Normalize(ahead + right * (((x + .5f) / Side * 2 - 1) * round) - up * (((y + .5f) / Side * 2 - 1) * round));
            var off = (random.NextSingle() - .5f) * 2 * waver;
            if(things.Select(t => t(eye, way)).Where(t => t != null).Min() is { } far) places[y * Side + x] = eye + way * (far + off);
        }
        return places;
    }

    private static readonly Vector3 Eye = new(102.1f, 6.9f, 77.6f), Top = new(100, 5.8f, 80);
    private static readonly Thing Table = Block(new(99.4f, 5.74f, 79.6f), new(100.6f, 5.8f, 80.4f)), Floor = Block(new(80, 4, 60), new(120, 5, 100));

    private static IEnumerable<(string Name, Vector3 Eye, Vector3?[] Places)> Looks() {
        foreach(var (how, eye, round) in new[] { ("near", Vector3.Lerp(Top, Eye, .4f), .11f), ("across the room", Eye, .05f), ("from low down", new Vector3(101.8f, 6.0f, 79.2f), .05f) }) foreach(var waver in new[] { 0, .0015f }) {
            (string, Vector3, Vector3?[]) Of(string what, Vector3 at, params Thing[] things) => ($"{what} {how}{(waver > 0 ? ", wavering" : "")}", eye, Look(eye, at, round, waver, things));
            yield return Of("a table", Top, Table, Floor);
            yield return Of("next to its edge", Top with { X = 100.585f }, Table, Floor);
            yield return Of("over its edge", Top with { X = 100.598f }, Table, Floor);
            yield return Of("its corner", new(100.59f, 5.8f, 79.61f), Table, Floor);
            yield return Of("the edge at the back", Top with { Z = 80.39f }, Table, Floor);
            foreach(var steep in new[] { 5, 15, 25, 60 }) yield return Of($"a slope of {steep}", Top, Slope(Top, steep));
            yield return Of("a cup", Top + new Vector3(0, .05f, 0), Table, Floor, Cup(Top, .035f, .1f));
            yield return Of("beside a cup", Top + new Vector3(.055f, 0, -.02f), Table, Floor, Cup(Top, .035f, .1f));
            yield return Of("before a wall", Top, Table, Floor, Block(new(99, 5.8f, 80.03f), new(101, 7, 80.2f)));
            yield return Of("a wall", Top, Block(new(99, 4, 80), new(101, 8, 80.2f)));
            yield return Of("small steps", Top, Block(new(99.4f, 5.7f, 79.6f), new(100, 5.8f, 80.4f)), Block(new(100, 5.7f, 79.6f), new(100.6f, 5.812f, 80.4f)));
            yield return Of("the end of the world", Top, Block(new(99.4f, 5.74f, 79.6f), new(100.01f, 5.8f, 80.4f)));
            yield return Of("the sky", Top);
        }
    }

    private static (object? How, Vector3 Spot) SpotAt(Vector3?[] places, float foot, Func<Vector3, bool>? own, Vector3? at, Vector3 eye) {
        object?[] a = [places, Side, foot, null, own, at, eye];
        var how = Plain("SurfaceAt").Invoke(null, a);
        return (how, (Vector3)a[3]!);
    }

    private static void Spots() {
        foreach(var (name, eye, places) in Looks()) {
            foreach(var foot in new[] { .012f, .025f, .04f }) {
                var (how, spot) = SpotAt(places, foot, null, null, eye);
                See($"a spot, {name}, a foot of {Said(foot)}", how, spot);
            }
            var level = (bool[])Plain("Level").Invoke(null, [places, Side])!;
            See($"what's level, {name}", string.Concat(level.Chunk(4).Select(four => ((four[0] ? 8 : 0) + (four[1] ? 4 : 0) + (four[2] ? 2 : 0) + (four[3] ? 1 : 0)).ToString("X"))));
            See($"how high, {name}", Plain("Height").Invoke(null, [places, Top + new Vector3(.01f, 0, .01f), .02f, null]));
        }
        // (one that's down already, slid along: what's seen of itself isn't in its way)
        foreach(var (name, x) in new[] { ("the middle", 100f), ("near the edge", 100.55f), ("over the edge", 100.59f) }) foreach(var by in new[] { 0, .02f, .06f }) {
            var (put, eye) = (Top with { X = x }, Vector3.Lerp(Top, Eye, .5f));
            var places = Look(eye, put + new Vector3(by, 0, 0), .09f, .001f, Table, Floor, Cup(put, .03f, .12f));
            bool Own(Vector3 q) => q.Y > put.Y + .004f && q.Y < put.Y + .14f && new Vector2(q.X - put.X, q.Z - put.Z).Length() < .04f;
            var (how, spot) = SpotAt(places, .025f, Own, put + new Vector3(by, 0, 0), eye);
            See($"slid along, {name}, {Said(by)} on", how, spot);
            See($"behind itself, {name}, {Said(by)} on", Plain("Behind").Invoke(null, [put + new Vector3(-.03f, 0, .03f), eye, (Func<Vector3, bool>)Own]), Plain("Behind").Invoke(null, [put + new Vector3(.08f, 0, 0), eye, (Func<Vector3, bool>)Own]));
        }
    }

    // ---- how much room a prop takes

    private static object Rig(float[] box, bool lies) {
        var rig = Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.PropRig")!, true)!;
        rig.GetType().GetProperty("Box")!.SetValue(rig, box);
        rig.GetType().GetProperty("Lies")!.SetValue(rig, lies);
        return rig;
    }
    private static object Prop(object rig, float size, long id = 7) {
        var kind = Headless.Dll.GetType("SlappyProps.Prop")!;
        return kind.GetConstructors(Headless.Any).Single().Invoke([id, "made up", rig, 1L, Enum.ToObject(Headless.Dll.GetType("SlappyProps.Hand")!, 0), size, 0f]);
    }

    private static void Standing() {
        foreach(var lies in new[] { false, true }) foreach(var (name, box) in new[] { ("a glass", new[] { -.04f, -.035f, -.01f, .04f, .035f, .15f }), ("a needle", new[] { -.002f, -.002f, 0, .002f, .002f, .1f }), ("a crate", new[] { -.3f, -.2f, 0, .3f, .2f, .4f }), ("no size known", Array.Empty<float>()) }) foreach(var size in new[] { 1, 1.4f }) {
            var rig = Rig(box, lies);
            var p = Prop(rig, size);
            See($"room, {name}{(lies ? " lying" : "")}, size {Said(size)}", Plain("RpFoot").Invoke(null, [rig, size]), Plain("RpWide").Invoke(null, [p]), Plain("RpTall").Invoke(null, [p]));
        }
    }

    // ---- on somebody

    private static readonly Vector3 Stood = new(100, 5, 80);
    private static Headless h = null!;
    private static nint them;

    private static unsafe Vector3 BoneAt(string name) {
        for(var i = 0; i < Body.Pose->Skeleton->Bones.Length; i++) if(Body.Pose->Skeleton->Bones[i].Name.String == name) { var b = Body.Pose->ModelPose[i].Translation; return Stood + new Vector3(b.X, b.Y, b.Z); }
        throw new KeyNotFoundException(name);
    }

    private static void People() {
        h = Headless.Start();
        Vector3 away = new(100, 5, 87);
        var (me, other) = (Headless.Someone("Testa Probe", 0, away), Headless.Someone("Testa Other", 2, Stood));
        them = other.Address;
        Headless.Around(me, other);
        Body.Give(them, Stood);
        var near = Plain("NearBones", typeof(nint));
        foreach(var bone in new[] { "j_kao", "j_ude_b_l", "j_te_r", "j_kosi" }) foreach(var off in new[] { 0, .05f, .088f, .092f, .2f }) foreach(var (to, way) in new[] { ("ahead", Vector3.UnitZ), ("up", Vector3.UnitY), ("aside", Vector3.UnitX) })
            See($"on somebody, {bone} {Said(off)} {to}", near.Invoke(null, [them, BoneAt(bone) + way * off, .09f]));
        See("on somebody, who isn't drawn", near.Invoke(null, [me.Address, away, .09f]));
    }

    // ---- one look after another, as the mouse is asked about each frame

    private static object look = null!;                       // (the plugin's own SurfaceLook)
    private static MethodInfo SaidOf => look.GetType().GetMethod("SaidOf", Headless.Any)!;
    private static float HowFar => (float)look.GetType().GetProperty("HowFar", Headless.Any)!.GetValue(look)!;

    /// <summary>What the depth probe hands out, with those places in it.</summary>
    private static object Patch(Vector3?[] places) {
        var kind = SaidOf.GetParameters()[0].ParameterType;
        var patch = RuntimeHelpers.GetUninitializedObject(kind);
        kind.GetField("places", Headless.Any)!.SetValue(patch, places);
        return patch;
    }
    private static (bool? Can, Vector3 Spot, string Why) SaidAt(object patch, Vector3 camera, object p, bool slid, long now = 1000) {
        object?[] a = [patch, camera, p, slid, now, null, null];
        var can = (bool?)SaidOf.Invoke(look, a);
        return (can, (Vector3)a[5]!, (string)a[6]!);
    }

    /// <summary>What a hundred times the same question leave behind.</summary>
    private static long Left(object patch, Vector3 camera, object p, bool slid) {
        var (spot, why) = (Expression.Variable(typeof(Vector3)), Expression.Variable(typeof(string)));
        var ask = Expression.Lambda<Action>(Expression.Block([spot, why], Expression.Call(Expression.Constant(look), SaidOf, Expression.Constant(patch), Expression.Constant(camera), Expression.Constant(p), Expression.Constant(slid), Expression.Constant(1000L), spot, why))).Compile();
        ask();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for(var i = 0; i < 100; i++) ask();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static readonly Dictionary<string, string> Whys = new() { ["Good"] = "", ["NotFlat"] = "That isn't flat enough.", ["Edge"] = "Too close to the edge.", ["Crowded"] = "Something's in the way.", ["Nothing"] = "" };

    private static void Asked() {
        Headless.Around(Headless.Someone("Testa Probe", 0, new(100, 5, 87)));   // (nobody near)
        look = Headless.Field(Headless.PluginType, "surfaceLook")!.GetValue(h.Plugin)!;
        var glass = Prop(Rig([-.04f, -.035f, -.01f, .04f, .035f, .15f], false), 1);
        const float foot = .028f;
        var (wrong, far) = (new List<string>(), new List<string>());
        foreach(var (name, eye, places) in Looks()) {
            var (how, spot) = SpotAt(places, foot, null, null, eye);
            var said = SaidAt(Patch(places), eye, glass, false);
            if(said != (how!.ToString() is var h && h == "Nothing" ? null : h == "Good", spot, Whys[h!])) wrong.Add($"{name}: {how} {spot}, said {said}");
            if(places[Side / 2 * Side + Side / 2] is { } m && MathF.Abs(HowFar - Vector3.Distance(eye, m)) > 1e-5f) far.Add(name);
        }
        Check(wrong.Count == 0, "each look: the spot and the reason are those of its places", string.Join("; ", wrong.Take(3)));
        Check(far.Count == 0, "...and how far it is to what's in the middle", string.Join("; ", far));

        var near = Vector3.Lerp(Top, Eye, .5f);
        var seenThere = Look(near, Top, .09f, 0, Table, Floor);
        var patch = Patch(seenThere);
        var was = SaidAt(patch, near, glass, false);
        var again = SaidAt(patch, near + new Vector3(0, .5f, 0), glass, false);
        Check(was.Can == true && again == was, "the same look from a camera that's gone on: the same spot", again);
        Check(MathF.Abs(HowFar - Vector3.Distance(near + new Vector3(0, .5f, 0), seenThere[Side / 2 * Side + Side / 2]!.Value)) < 1e-5f, "...but it's that much further", HowFar);
        Check(Left(patch, near, glass, false) is var left && left == 0, "the mouse at rest on one look: nothing left behind", $"{left} bytes in a hundred frames");

        // (one that's down there itself, seen: slid along it stands, put anew it doesn't)
        var withCup = Look(near, Top, .09f, 0, Table, Floor, Cup(Top, .03f, .12f));
        var cup = Patch(withCup);
        var down = Prop(Rig([-.03f, -.03f, 0, .03f, .03f, .12f], false), 1, 8);
        down.GetType().GetProperty("PutAt", Headless.Any)!.SetValue(down, Top);
        var slid = SaidAt(cup, near, down, true);
        Check(slid.Can == true && Vector3.Distance(slid.Spot, Top) < .03f, "one slid along isn't in its own way", slid);
        Check(Left(cup, near, down, true) is var kept && kept == 0, "...nothing left behind either", $"{kept} bytes in a hundred frames");
        Check(SaidAt(cup, near, glass, false).Spot is var beside && beside == SpotAt(withCup, foot, null, null, near).Spot && Vector3.Distance(beside, slid.Spot) > .01f, "another prop, the same look: worked out for that one", beside);
        Check(SaidAt(Patch(Look(near, Top, .09f, 0)), near, glass, false) == (null, Vector3.Zero, ""), "nothing seen: nothing said of it, by the game's collision then");

        // somebody there, then not: they're walking
        var other = Headless.Someone("Testa Other", 2, Stood);
        Body.Give(other.Address, Stood);
        var hip = BoneAt("j_kosi");
        var above = hip + new Vector3(.3f, 1, .3f);
        object On(Vector3 at) => Patch(Look(above, at, .09f, 0, Block(at - new Vector3(1, .05f, 1), at + new Vector3(1, 0, 1))));
        void Around(bool both) { if(both) Headless.Around(Headless.Someone("Testa Probe", 0, new(100, 5, 87)), other); else Headless.Around(Headless.Someone("Testa Probe", 0, new(100, 5, 87))); }
        var there = On(hip);
        Check(SaidAt(there, above, glass, false, 2000).Can == true, "a spot nobody's at");
        Around(true);
        Check(SaidAt(there, above, glass, false, 2099).Can == true, "...asked again within a tenth of a second: as it was");
        Check(SaidAt(there, above, glass, false, 2100) is { Can: false, Why: "Not on someone." }, "...after that somebody's come there");
        Around(false);
        Check(SaidAt(On(hip + new Vector3(.004f, 0, 0)), above, glass, false, 2150).Can == false, "a new look at the same spot, near enough: as it was");
        Check(SaidAt(On(hip + new Vector3(.02f, 0, 0)), above, glass, false, 2160).Can == true, "another spot: asked at once");
    }
}
