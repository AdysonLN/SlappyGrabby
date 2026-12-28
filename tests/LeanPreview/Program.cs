using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy.Tests;

/// <summary>A hand looked for on a floor, a table, a rail with the grab key held: what's worked out for it, and when. No game.
/// dotnet run --project tests/LeanPreview                    the checks
/// ... -- plans [a built GrabbySlappy.dll, its folder whole]  every plan as text and how long they took: two builds told apart by diff.</summary>
internal static unsafe partial class Program {
    private const int Side = 32;
    private static readonly Vector3 Eye = new(100, 7.2f, 76.5f), Stood = new(100, 5, 80);
    private static Headless h = null!;
    private static nint me;
    private static int frame = 100, failed;

    private static int Main(string[] args) {
        var plans = args.Length > 0 && args[0] == "plans";
        Headless.Load(plans && args.Length > 1 ? args[1] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(plans);   // (Dalamud's types are there only from here on)
    }

    private static void Check(bool right, string what) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}");
        if(!right) failed++;
    }

    private static int Run(bool plans) {
        Start();
        if(plans) { Plans(); return 0; }
        ArmsDown();
        Elbows();
        Bounds();
        Looks();
        Unread();
        Choosing();
        ShortOfBar();
        Ghost();
        TurnedAway();
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Start() {
        h = Headless.Start();
        // (the game's camera: what it's asked for is where that's kept)
        var place = (nint*)NativeMemory.AllocZeroed(16);
        *place = (nint)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager), "Instance", (nint)place);
        var camera = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera*)NativeMemory.AllocZeroed((nuint)sizeof(FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera));
        FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager.Instance()->Cameras[0] = camera;
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position = Eye;
        var who = Headless.Someone("Testa Probe", 0, Stood);
        me = who.Address;
        Headless.Around(who);
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        Body.Give(me, Stood);
        var rigs = Headless.Field(h.Its("propPack").GetType(), "rigs")!;
        rigs.SetValue(h.Its("propPack"), Activator.CreateInstance(rigs.FieldType.IsInterface ? typeof(Dictionary<,>).MakeGenericType(rigs.FieldType.GetGenericArguments()) : rigs.FieldType));
        h["grips.<atOnce>P"] = true;   // (the same grips the arms and the preview already have)
        h.Call("props.SceneNow");
        h.Call("propHands.RpTrack", me, false);
        h.Call("standing.LeanRead|LeanRead", me);
        h.Call("armsAhead.PreparePlacedArms");   // (the UI: no arm is posed before its skeleton is known)
    }

    private static object Of(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on)!;
    private static object Key(int side) => Activator.CreateInstance(typeof(ValueTuple<nint, int>), me, side)!;
    private static IDictionary Arms => (IDictionary)h.Get("propHands.rpArms")!;
    private static object Static(string name, params object?[] args) =>
        (Headless.Dll.GetType("GrabbySlappy.LeanSpots") ?? Headless.PluginType).GetMethods(Headless.Any).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(null, args)!;

    /// <summary>What a look sees of a plane through there.</summary>
    private static Vector3?[] Seen(Vector3 at, Vector3 out_) {
        var look = Vector3.Normalize(at - Eye);
        var across = Vector3.Normalize(Vector3.Cross(look, Vector3.UnitY));
        var up = Vector3.Cross(across, look);
        var places = new Vector3?[Side * Side];
        for(var y = 0; y < Side; y++) for(var x = 0; x < Side; x++) {
            var way = look * Vector3.Distance(at, Eye) + across * ((x + .5f) / Side * 2 - 1) * .15f + up * (1 - (y + .5f) / Side * 2) * .15f;
            places[y * Side + x] = Eye + way * (Vector3.Dot(at - Eye, out_) / Vector3.Dot(way, out_));
        }
        return places;
    }
    private static object Spot(Vector3 at, Vector3 out_) => Static("LeanFrom", Seen(at, out_), Side, Eye, null);

    /// <summary>A bone update's props, the body posed anew by the game before it.</summary>
    private static void Pose() {
        h["renderFrame"] = ++frame;
        Body.Stand();
        ((IDictionary)h.Get("handsPosedNow")!).Clear();
        h.Call("propsFrame.Pose");
    }

    // ---- arms with nothing to do

    private static void ArmsDown() {
        Arms.Clear();
        h.Call("propHands.RpTrack", me, false);
        Check(Arms.Count == 2, "looked for, both arms are known");
        Pose();
        Check(Body.Stands(), "arms down with nothing to do aren't posed: the body's as the game has it");
        Check(Arms.Count == 0, "...nor kept");
        Check(!((IDictionary)h.Get("handsPosedNow")!).Contains(me), "...nor said to be posed");

        // (on its way down: gone on with till it's there)
        h.Call("propHands.RpTrack", me, false);
        var arm = Arms[Key(0)]!;
        Headless.Field(arm.GetType(), "WristOwn")!.SetValue(arm, new Vector3(.1f, -.4f, .6f));
        Headless.Field(arm.GetType(), "Weight")!.SetValue(arm, .5f);
        Pose();
        Check(!Body.Stands() && Arms.Contains(Key(0)) && !Arms.Contains(Key(1)), "an arm on its way down is posed still, the other one isn't");

        // (put on something, not risen yet)
        Arms.Clear();
        h.Call("propHands.RpTrack", me, false);
        var leans = (IDictionary)h.Get("leans.resting|leans")!;
        leans[Key(1)] = h.Call("LeanPlan", me, 1, h.Call("propHands.RpArmOf", me, 1), Spot(new(99.7f, 5.85f, 80.45f), Vector3.UnitY), 0f);
        Pose();
        Check(Arms.Contains(Key(1)) && !Arms.Contains(Key(0)), "a hand just put on something keeps its arm");
        leans.Clear();
        Arms.Clear();
        Body.Stand();
    }

    // A table 12 cm below the shoulder. In close the arm can only fold 156 degrees.
    private static void Elbows() {
        h.Call("propHands.RpTrack", me, false);
        var body = h.Call("HandBody", me);
        var pose = Headless.View(Pointer.Box(Body.Pose, typeof(hkaPose*)));
        var leans = (IDictionary)h.Get("leans.resting|leans")!;
        var dt = h.Get("lastDt");
        h["lastDt"] = .05f;
        for(var side = 0; side < 2; side++) {
            var shoulder = (Vector3)Of(Arms[Key(side)]!, "Shoulder");
            foreach(var (reach, degrees) in new[] { (.35f, 63), (.05f, 72) }) {
                var wrist = shoulder + Vector3.UnitZ * reach;
                leans[Key(side)] = Headless.New("LeanHand", ("At", Stood + wrist - Vector3.UnitY * .12f), ("Out", Vector3.UnitY), ("Way", Vector3.UnitZ), ("Keep", .5f));
                var pole = (Vector3)h.Call("leanPoses.LeanElbow", me, side, body, pose, wrist, -Vector3.UnitY)!;
                var swung = MathF.Atan2(side == 0 ? pole.X : -pole.X, -pole.Y);
                Check(MathF.Abs(swung - degrees * MathF.PI / 180 * (1 - MathF.Exp(-.45f))) < .001f, $"arm {side} at {reach} m swings out toward {degrees} degrees");
            }
        }
        h["lastDt"] = dt;
        leans.Clear();
        Arms.Clear();
    }

    // ---- an arm tried only as far as it's of use

    private static void Bounds() {
        h.Call("propHands.RpTrack", me, false);
        var place = Headless.Kind("HandPlace")!;
        var guide = place.GetProperty("Guide", Headless.Any)!.GetValue(null)!;
        var goal = guide.GetType().Assembly.GetType("Ape.Posing.ArmGuideGoal")!;
        var estimate = guide.GetType().GetMethod("Estimate")!;
        float Try(Vector3 at, Vector3 f, Vector3 n, float most) => (float)estimate.Invoke(guide, [Activator.CreateInstance(goal, at, f, n), -1, most])!;
        var random = new Random(7);
        Vector3 Way() => Vector3.Normalize(new Vector3(random.NextSingle() - .5f, random.NextSingle() - .5f, random.NextSingle() - .5f));
        int below = 0, above = 0, wrong = 0;
        for(var i = 0; i < 400; i++) {
            var at = new Vector3(random.NextSingle() * .9f - .4f, random.NextSingle() - .5f, random.NextSingle() * .8f - .2f);
            Vector3 f = Way(), n = Vector3.Normalize(Vector3.Cross(f, Way()));
            var all = Try(at, f, n, 1e30f);
            var most = all * (.4f + 1.2f * random.NextSingle());
            var got = Try(at, f, n, most);
            if(all < most) { below++; if(got != all) wrong++; } else { above++; if(got < most) wrong++; }
        }
        Check(wrong == 0 && below > 50 && above > 50, $"an arm tried up to a cost: the same below it ({below}), never less than it above ({above})");
    }

    // ---- a look like the last one

    private static void Looks() {
        bool Alike(Vector3?[] a, Vector3?[] b) => (bool)Static("LeanAlike", a, b, Eye);
        Vector3 at = new(100.3f, 5, 80.45f);
        var was = Seen(at, Vector3.UnitY);
        var random = new Random(3);
        Check(Alike(Seen(at, Vector3.UnitY), was), "the same look is alike");
        Check(Alike(Array.ConvertAll(was, p => p + new Vector3(random.NextSingle() - .5f, 0, random.NextSingle() - .5f) * .006f), was), "one that wavers by millimetres is");
        Check(!Alike(Seen(at + new Vector3(.015f, 0, 0), Vector3.UnitY), was), "one centimetre and a half on isn't");
        Vector3?[] Without(int n) { var some = (Vector3?[])was.Clone(); for(var i = 0; i < n; i++) some[i * 7] = null; return some; }
        Check(Alike(Without(20), was) && Alike(was, Without(20)), "a few pixels at an edge don't count");
        Check(!Alike(Without(80), was) && !Alike(was, Without(80)), "something there, or gone, does");
        // (a slow mouse: told from the look the spot's of, not from the one before)
        var n = 0;
        while(n < 100 && Alike(Seen(at + new Vector3(.001f * n, 0, 0), Vector3.UnitY), was)) n++;
        Check(n is > 2 and < 12, $"a slow mouse has a new spot after {n} mm");

        object spot = Spot(at, Vector3.UnitY);
        bool Same(object other) => (bool)Static("LeanSame", spot, other, Eye);
        Check(Same(Spot(at + new Vector3(.002f, 0, 0), Vector3.UnitY)) && !Same(Spot(at + new Vector3(.02f, 0, 0), Vector3.UnitY)) && !Same(Spot(at, Vector3.Normalize(new(.1f, 1, 0)))), "a spot next to it is the same one, further on or tilted isn't");
    }

    // ---- a hand planned before anything has read how you stand

    private static void Unread() {
        var known = (IDictionary)h.Get("standing.leanBodies")!;
        h.Call("propHands.RpTrack", me, false);
        foreach(var (what, y) in new[] { ("a table", 5.85f), ("a low table", 5.5f) }) {
            var spot = Spot(new(99.8f, y, 80.4f), Vector3.UnitY);
            (float Short, Vector3 Wrist) Plan() {
                var plan = h.Call("LeanPlan", me, 1, h.Call("propHands.RpArmOf", me, 1), spot, 0f)!;
                return ((float)Of(plan, "Short"), (Vector3)Of(plan, "Wrist"));
            }
            known.Clear();
            var first = Plan();
            h.Call("standing.LeanRead", me);
            var then = Plan();
            Check(then.Short < .001f && first == then, $"{what}: the very first plan is the one there is from then on ({first.Short * 1000:0} mm short, then {then.Short * 1000:0})");
        }
    }

    // ---- which hand, a hand a frame

    private static void Choosing() {
        var ask = h.Get("leanAsk")!;
        long now = 100000;
        // (how many hands were planned for in one: by whose turn it is)
        int Frame(object spot, Vector3 stood, int ms = 16) {
            now += ms;
            h.Call("propHands.RpTrack", me, false);
            var before = Of2(ask, "For") == null ? 0 : (int)Of(ask, "Next");
            var began = (long)Of(ask, "Began");
            var planned = Planned();
            h.Call("LeanChoose", me, spot, stood, Quaternion.Identity, Eye, now);
            var next = (int)Of(ask, "Next");
            var anew = (long)Of(ask, "Began") != began;
            return anew ? next : Of2(ask, "For") != null || Planned() != planned ? next - before : 0;
        }
        long Planned() => h.Get("leanWish") is { } wish ? (long)Of(wish, "Planned") : -1;
        h["leanWish"] = null;
        foreach(var (x, z) in new[] { (-.35f, .45f), (.35f, .45f) }) {
            var spot = Spot(new(100 + x, 5.85f, 80 + z), Vector3.UnitY);
            h["leanWish"] = null;
            int first = Frame(spot, Stood), second = Frame(spot, Stood);
            var costs = new float[2];
            var planOf = new object[2];
            for(var s = 0; s < 2; s++) costs[s] = (float)Of(planOf[s] = h.Call("LeanPlan", me, s, h.Call("propHands.RpArmOf", me, s), spot, 0f)!, "Cost") + ((float)Of(planOf[s], "Short") > .03f ? 200 : 0);
            var side = costs[0] <= costs[1] ? 0 : 1;
            var wish = h.Get("leanWish");
            Check(first == 1 && second == 1 && wish != null, $"a hand a frame, shown after both ({x:0.00} aside)");
            Check(wish != null && (int)Of(wish, "Side") == side && (Vector3)Of(Of(wish, "Plan"), "Wrist") == (Vector3)Of(planOf[side], "Wrist"), $"...the easier one's, the {(side == 0 ? "left" : "right")}, lying as it's planned");
        }

        // (hardly any frames at all)
        h["leanWish"] = null;
        for(var i = 0; i < 2; i++) Frame(Spot(new(100.3f + i * .1f, 5.85f, 80.45f), Vector3.UnitY), Stood, 200);
        Check(h.Get("leanWish") != null, "at five frames a second it's shown after two just the same");

        // (off it after the first hand, and back somewhere else: not the second one for where it was)
        h["leanWish"] = null;
        var there = Spot(new(100.1f, 5.85f, 80.6f), Vector3.UnitY);
        Frame(Spot(new(99.7f, 5.85f, 80.45f), Vector3.UnitY), Stood);
        h["renderFrame"] = frame += 10;
        for(var i = 0; i < 2; i++) Frame(there, Stood);
        Check(h.Get("leanWish") is { } back && ReferenceEquals(Of(back, "Spot"), there), "looked away between the two hands: worked out for where the mouse is now");

        // (nothing moves: sixty looks a second, each a spot of its own)
        var still = new Vector3(100.35f, 5.85f, 80.45f);
        for(var i = 0; i < 4; i++) Frame(Spot(still, Vector3.UnitY), Stood);
        var random = new Random(5);
        var hands = 0;
        for(var i = 0; i < 125; i++) hands += Frame(Spot(still + new Vector3(random.NextSingle() - .5f, 0, random.NextSingle() - .5f) * .004f, Vector3.UnitY), Stood);
        Check(hands is > 0 and <= 10, $"nothing moving, two seconds: {hands} hands planned (was some 80)");
        Check((long)Of(h.Get("leanWish")!, "At") == now, "...and it's shown all along");

        // (the mouse on its way)
        int most = 0, all = 0, changed = 0;
        for(var i = 0; i < 60; i++) {
            var planned = Planned();
            var n = Frame(Spot(still + new Vector3(-.01f * i, 0, 0), Vector3.UnitY), Stood);
            (most, all) = (Math.Max(most, n), all + n);
            if(Planned() != planned) changed++;
        }
        Check(most == 1 && all > 20 && changed > 10, $"the mouse moving, 60 frames: at most {most} hand in one, shown anew {changed} times");

        // (you move, the mouse doesn't)
        for(var i = 0; i < 8; i++) Frame(Spot(still, Vector3.UnitY), Stood);
        hands = 0;
        for(var i = 0; i < 8; i++) hands += Frame(Spot(still, Vector3.UnitY), Stood + new Vector3(0, 0, .02f * i));
        Check(hands >= 3, "you moving, it's planned anew");
    }
    private static object? Of2(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on);

    private static void ShortOfBar() {
        var spot = Headless.New("LeanSpot", ("At", Stood + new Vector3(.3f, .95f, 4)), ("Out", Vector3.UnitY),
            ("Points", Array.Empty<Vector3>()), ("Facing", Array.Empty<Vector3>()), ("Thick", .018f), ("Along", Vector3.UnitX));
        var hand = Headless.New("LeanHand");
        object?[] attempt = [me, 0, h.Call("propHands.RpArmOf", me, 0), hand, spot, null];
        Check(h.Call("leanPlans.LeanPut", attempt) is false && attempt[5] is { } plan && (float)Of(plan, "Short") > .03f &&
            (Vector3)Of(hand, "At") == Vector3.Zero, "a rail out of reach gives the preview its plan and leaves the hand alone");
    }

    private static void Ghost() {
        var hand = ((Array)h.Get("leanPreview.leanGhosts")!).GetValue(0)!;
        var capture = hand.GetType().GetMethod("Capture", Headless.Any)!;
        var body = h.Call("HandBody", me);
        var pose = Headless.View(Pointer.Box(Body.Pose, typeof(hkaPose*)));
        var cloud = Headless.New("SkinCloud");
        ((IDictionary)Of(cloud, "Rest"))["j_te_l"] = (Vector3.Zero, Quaternion.Identity, Vector3.One);
        var meshes = Array.CreateInstance(Headless.Kind("GhostHandMesh")!, 1);
        meshes.SetValue(Headless.New("GhostHandMesh", ("Bones", new[] { "j_te_l" })), 0);
        var hands = (Array)Of(Of(cloud, "Ghosts"), "Hand");
        hands.SetValue(meshes, 0);
        object Taken(Vector3 at) {
            capture.Invoke(hand, [cloud, body, pose, at, Quaternion.Identity, Vector3.One]);
            return ((IList)Of(Of(Of(hand, "ghost"), "capture"), "skins"))[0]!;
        }
        var first = Taken(Stood);
        Body.Pose->ModelPose.Data[0].Translation.X += .1f;
        Check(ReferenceEquals(first, Taken(Stood)), "a bone outside the hand leaves the capture alone");
        var wrist = (int)h.Call("BoneIndex", body, pose, "j_te_l")!;
        Body.Pose->ModelPose.Data[wrist].Translation.X += .01f;
        var moved = Taken(Stood);
        Check(!ReferenceEquals(first, moved) && ReferenceEquals(moved, Taken(Stood)), "a moved wrist is captured once");
        var shifted = Taken(Stood + Vector3.UnitZ);
        hands.SetValue(meshes.Clone(), 0);
        Check(!ReferenceEquals(moved, shifted) && !ReferenceEquals(shifted, Taken(Stood + Vector3.UnitZ)), "moving the body or changing the skin renews the capture");
        Body.Stand();
    }

    // ---- two builds next to each other

    private static void Plans() {
        // (mean, and the worst by how long each takes at its quickest: another program's in the way now and then)
        var times = new List<double>();
        double Ms(int n, Action a) { var least = double.MaxValue; for(var i = 0; i < n; i++) { var w = Stopwatch.StartNew(); a(); least = Math.Min(least, w.Elapsed.TotalMilliseconds); } return least; }
        void Say(string what, object spot) {
            for(var s = 0; s < 2; s++) {
                h.Call("propHands.RpTrack", me, false);
                object? plan = null;
                var arm = Arms[Key(s)]!;
                var view = arm.GetType().GetProperty("View", Headless.Any)?.GetValue(arm) ?? arm;   // (also run against the older build)
                times.Add(Ms(5, () => plan = h.Call("LeanPlan", me, s, view, spot, 0f)));
                string Text(string f) => Of(plan!, f) is var v && v is float[] all ? string.Join(",", all) : v.ToString()!;
                Console.WriteLine($"PLAN {what} {s}: {(plan == null ? "none" : string.Join(" ", new[] { "Short", "Cost", "At", "Along", "Fingers", "Wrist", "HandWay", "PalmWay", "Bends" }.Select(Text)))}");
            }
        }
        void Took(string what) { Console.WriteLine($"{what}, ms: mean {times.Average():0.00}, worst {times.Max():0.00} of {times.Count}"); times.Clear(); }
        var places = from x in new[] { -.6f, -.25f, 0, .3f, .7f } from z in new[] { -.4f, .2f, .45f, .9f, 2f } select (x, z);
        foreach(var (x, z) in places) {
            Say($"floor {x} {z}", Spot(new(100 + x, 5, 80 + z), Vector3.UnitY));
            Say($"table {x} {z}", Spot(new(100 + x, 5.85f, 80 + z), Vector3.UnitY));
            Say($"slope {x} {z}", Spot(new(100 + x, 5.7f, 80 + z), Vector3.Normalize(new(.2f, 1, -.6f))));
            if(z > 0) Say($"wall {x} {z}", Spot(new(100 + x, 6.2f, 80 + z), -Vector3.UnitZ));
        }
        Took("a hand planned on a face");
        var bar = Headless.Kind("LeanSpot")!.GetConstructors().First(c => c.GetParameters().Length == 6);
        foreach(var (x, z) in places) foreach(var along in new[] { Vector3.UnitX, Vector3.UnitY })
            Say($"bar {x} {z} {along}", bar.Invoke([new Vector3(100 + x, 5.95f, 80 + z), Vector3.UnitY, Array.Empty<Vector3>(), Array.Empty<Vector3>(), .018f, along]));
        Took("a hand planned round a bar");
        object? spot = null;
        foreach(var (x, z) in places) times.Add(Ms(10, () => spot = Spot(new(100 + x, 5, 80 + z), Vector3.UnitY)));
        Took("a look gone through (and made up)");
        for(var i = 0; i < 100; i++) times.Add(Ms(1, () => { h.Call("propHands.RpTrack", me, false); }));
        Took("your arms known");
        for(var i = 0; i < 100; i++) { h.Call("propHands.RpTrack", me, false); times.Add(Ms(1, Pose)); }
        Took("props posed, nothing held");
        Moved();
    }

    // A hand on the move over a table's edge, up a wall and along a rail, jumping once and let go of halfway through.
    private static void Moved() {
        h.Call("propHands.RpTrack", me, false);
        var hands = h.Call("HandBody", me);
        var pose = Headless.View(Pointer.Box(Body.Pose, typeof(hkaPose*)));
        var leans = (IDictionary)h.Get("leans.resting|leans")!;
        var body = ((IDictionary)h.Get("standing.leanBodies")!)[me]!;
        void Put(object on, string name, object to) => Headless.Field(on.GetType(), name)!.SetValue(on, to);
        foreach(var fps in new[] { 30, 60, 144 }) for(var side = 0; side < 2; side++) {
            var shoulder = (Vector3)Of(Arms[Key(side)]!, "Shoulder");
            float dt = 1f / fps, outward = side == 0 ? 1 : -1;
            h["lastDt"] = dt;
            foreach(var (what, up, keep) in new[] { ("a table", Vector3.UnitY, .24f), ("a deep table", Vector3.UnitY, .6f), ("a wall", -Vector3.UnitZ, .4f) }) {
                object lean = Headless.New("LeanHand", ("Out", up), ("Way", Vector3.UnitZ), ("Keep", keep));
                leans[Key(side)] = lean;
                for(var i = 0; i <= 3 * fps; i++) {
                    var t = (float)i / fps;
                    var wrist = shoulder + new Vector3(outward * .05f * MathF.Sin(3 * t), -.02f + .05f * MathF.Sin(1.7f * t), .24f + .22f * MathF.Cos(2.2f * t) + (t is > 1 and < 1.4f ? .05f : 0));
                    Put(lean, "At", Stood + wrist - up * .09f);
                    if(t > 2.5f) Put(lean, "Going", true);
                    var pole = (Vector3)h.Call("leanPoses.LeanElbow", me, side, hands, pose, wrist, -Vector3.UnitY)!;
                    if(i % (fps / 10) == 0) Console.WriteLine($"MOVED elbow {what} {fps} {side} {t:0.00}: {pole.X:0.00000} {pole.Y:0.00000} {pole.Z:0.00000}");
                }
            }
            foreach(var (what, thick, up, at) in new[] { ("a table", 0f, Vector3.UnitY, new Vector3(0, -.45f, .40f)), ("a wall", 0f, -Vector3.UnitZ, new Vector3(0, .05f, .32f)), ("a rail", .02f, Vector3.UnitY, new Vector3(.05f, -.2f, .30f)) }) {
                object lean = Headless.New("LeanHand", ("At", Stood + shoulder + at), ("Wrist", Stood + shoulder + at + up * .03f), ("Out", up), ("Way", Vector3.UnitZ), ("Keep", .5f), ("Thick", thick), ("Along", Vector3.UnitX));
                leans[Key(side)] = lean;
                for(var i = 0; i <= 4 * fps; i++) {
                    var t = (float)i / fps;
                    var spot = (Vector3)Of(lean, "At");
                    if(i % (fps / 10) == 0) Console.WriteLine($"MOVED slide {what} {fps} {side} {t:0.00}: {spot.X:0.00000} {spot.Y:0.00000} {spot.Z:0.00000}");
                    // (away along the rail and back, the body with it)
                    Body.Skeleton->Transform.Position = Stood + new Vector3(thick > 0 ? -.45f * MathF.Sin(MathF.Min(t, 3) * MathF.PI / 3) : 0, 0, 0);
                    h.Call("standing.LeanSlides", me, body, thick > 0 ? 0f : MathF.Min(1, MathF.Max(0, 1.5f * MathF.Sin(MathF.Min(t, 3) * MathF.PI / 3))), dt);
                }
            }
            Body.Skeleton->Transform.Position = Stood;
            leans.Clear();
        }
    }
}
