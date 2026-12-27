using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;
using SceneObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;
using SceneDraw = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject;

namespace GrabbySlappy.Tests;

// The hands posed (source/Hands.cs ApplyHandSet), start to end: two made-up characters on a real skeleton's bones (tests/ArmReach/rig.txt), the built
// GrabbySlappy.dll outside the game (tests/Contracts/Headless.cs). Where the arms end up is compared with hands.txt, written by the build from before
// ApplyHandSet was cut into its parts. No skins here: holds on a clicked spot of the skin, and the arms worked out on one, aren't in it. The fingers
// closing onto skin are, by themselves, on a made-up patch of it: those cases and the "seen" ones are from the build before each hand had its own
// Tube and Contact.
//   dotnet run                   today's Debug build
//   dotnet run -- <dll>          another one
//   dotnet run -- write [<dll>]  hands.txt anew
internal static unsafe class Program {
    private static int failed;
    private static Headless h = null!;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static int Main(string[] args) {
        var write = args is ["write", ..];
        if(write) args = args[1..];
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(write);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(bool write) {
        var file = Path.Combine(Headless.Meta("Here"), "hands.txt");
        var startFrames = new Dictionary<string, int>();
        Around();
        var now = Cases().Select(c => (c.Name, Lines: Posed(c.Name, c.Hands, startFrames))).ToList();
        Around(fingers: true);
        now.AddRange(SeenCases().Select(c => (Seen + c.Name, Lines: Posed(Seen + c.Name, c.Hands, startFrames))));
        for(var side = 0; side < 2; side++)
            foreach(var (patch, away, round) in new[] { ("flat", 0.02f, 0f), ("round", 0.015f, 0.06f), ("too near", -0.005f, 0f), ("out of reach", 0.2f, 0f) }) {
                now.Add(($"{Seen}the {(side == 0 ? "left" : "right")} hand's fingers on skin, {patch}", Wrapped(side, away, round)));
            }
        if(write) {
            File.WriteAllText(file, string.Concat(now.Select(c => $"# {c.Name}\n{string.Concat(c.Lines.Select(l => l + "\n"))}")).Replace("\n", "\r\n"));
            Console.WriteLine($"{now.Count} cases written");
            return 0;
        }
        var kept = new Dictionary<string, List<string>>();
        foreach(var line in File.ReadLines(file))
            if(line.StartsWith("# ")) kept[line[2..]] = []; else kept.Last().Value.Add(line);
        foreach(var (name, lines) in now) {
            var was = kept.GetValueOrDefault(name) ?? [];
            var wrong = lines.Count != was.Count ? $"{lines.Count} lines, {was.Count} before" : lines.Zip(was).Where(l => !Same(l.First, l.Second)).Select(l => $"{l.First}   before: {l.Second}").FirstOrDefault();
            Check($"as before: {name}", wrong == null, wrong);
        }
        Check("...and none is missing", kept.Keys.All(k => now.Any(n => n.Name == k)));
        Check("they aren't all the same", now.Select(n => string.Join("\n", n.Lines)).Distinct().Count() > now.Count * 9 / 10);
        Emptied();
        Order();
        Skins();
        OwnSkin();
        CopiedFingers();
        CopiedDepths();
        CopiedCollar();
        PalmContact();
        Taps();
        ShoulderRelease();
        LooseGrips();
        DirectedGrips();
        PhoneArm();
        PhonePutAway();
        ArmObstacles();
        NothingShared();
        GhostKeepsOff();
        ArmRedrawn();
        AfterAMouth();
        Around();
        foreach(var (name, hands) in Cases().Where(c => !c.Name.StartsWith(Ghost))) WithGhost(name, hands);
        Around(fingers: true);
        foreach(var (name, hands) in SeenCases()) WithGhost(Seen + name, hands);
        void WithGhost(string name, Func<object?[]> hands) {
            var (alone, beside) = (now.First(n => n.Name == name).Lines, Posed(name, hands, startFrames, beside: true));
            var wrong = beside.Count != alone.Count ? $"{beside.Count} lines, {alone.Count} without" : beside.Zip(alone).Where(l => l.First != l.Second).Select(l => $"{l.First}   without: {l.Second}").FirstOrDefault();
            Check($"a ghost worked out before the hands in every frame, and they're as without it: {name}", wrong == null, wrong);
        }
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }

    // ---- the parts by themselves

    /// <summary>What's left of the hand before is nothing: every field given something, then emptied.</summary>
    private static void Emptied() {
        var of = Headless.Kind("HandSolve")!;
        var one = Solve();
        var fields = of.GetFields(Headless.Any).Where(f => !f.IsInitOnly && !f.IsStatic).ToList();
        foreach(var f in fields) f.SetValue(one, Something(f.FieldType));
        object? Now(FieldInfo f) => f.FieldType.IsPointer ? (nint)Pointer.Unbox(f.GetValue(one)!) : f.GetValue(one);
        bool None(FieldInfo f) => Now(f) is not { } v || v is nint p && p == 0 || v.GetType().IsValueType && v.Equals(Activator.CreateInstance(v.GetType()));
        var filled = fields.Where(f => !None(f)).ToList();
        of.GetMethod("Empty")!.Invoke(one, null);
        var left = fields.Where(f => !None(f)).Select(f => f.Name).ToList();
        Check($"each of a hand's {fields.Count} fields is emptied before the next", filled.Count == fields.Count && fields.Count > 60 && left.Count == 0,
            $"not filled: {string.Join(" ", fields.Except(filled).Select(f => f.Name))}; left: {string.Join(" ", left)}");
        var both = (Array)of.GetMethod("Both")!.Invoke(null, null)!;
        var set = of.GetField("Set")!;
        Check("both hands have one set", both.Length == 2 && set.GetValue(both.GetValue(0)) == set.GetValue(both.GetValue(1)));
    }
    private static object Solve() => ((Array)Headless.Kind("HandSolve")!.GetMethod("Both")!.Invoke(null, null)!).GetValue(0)!;
    private static object? Something(Type of) {
        of = Nullable.GetUnderlyingType(of) ?? of;
        if(of.IsPointer) return Pointer.Box((void*)16, of);
        if(of.IsArray) return Array.CreateInstance(of.GetElementType()!, 1);
        if(!of.IsValueType) return System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(of);
        var some = Activator.CreateInstance(of)!;
        if(of == typeof(bool)) return true;
        if(of.IsPrimitive) return Convert.ChangeType(1, of);
        foreach(var f in of.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Take(1)) f.SetValue(some, Something(f.FieldType));
        return some;
    }

    /// <summary>Which hand is posed first: the left - unless the body turns with the right one's slap.</summary>
    private static void Order() {
        var set = Headless.Kind("HandSet")!;
        var last = Headless.Kind("HandPoser")!.GetMethod("LeftLast", Headless.Any)!;
        bool LeftLast(int turns, object? left, object? right) {
            var one = Activator.CreateInstance(set, true)!;
            var hands = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
            hands.SetValue(left, 0);
            hands.SetValue(right, 1);
            (Headless.Field(set, "Actor")!).SetValue(one, people[0].Address);
            Headless.Set(one, "Hands", hands);
            Headless.Field(set, "SlapTurns")!.SetValue(one, turns);
            return (bool)last.Invoke(null, [one])!;
        }
        var (left, right) = (Hold(0, "Butt"), Hold(1, "Butt"));
        Check("nobody slaps: the left hand first", !LeftLast(-1, left, right));
        Check("the body turns with the right hand's slap: that one first, the other from its shoulder as turned", LeftLast(1, left, right));
        Check("...with the left one's: that one first", !LeftLast(0, left, right));
    }

    // ---- the holds

    private static object Hold(int side, string kind, params (string Field, object? Value)[] more) {
        // (in front of you, a little to that hand's side: in your own model space, then in the world)
        var hold = Headless.New("HandHold", ("Side", side), ("Actor", people[1].Address), ("Zone", Zone(kind)), ("HasTarget", true),
            ("SurfaceWorld", World(new(side == 0 ? 0.12f : -0.12f, 1.05f, 0.36f))), ("OutwardWorld", Way(new(0, 0.2f, -1))), ("UpWorld", Way(Vector3.UnitY)));
        foreach(var (field, value) in more) Headless.Set(hold, field, value);
        return hold;
    }
    private static object Shaft(int side, string kind, Vector3 dir, params (string Field, object? Value)[] more) {
        var from = new Vector3(side == 0 ? 0.06f : -0.06f, 0.95f, 0.42f);
        dir = Vector3.Normalize(dir);
        return Hold(side, kind, [("HasChain", true), ("ChainBase", World(from)), ("ChainTip", World(from + dir * 0.18f)), ("GripPointWorld", World(from + dir * 0.07f)), ("ShaftDirWorld", Way(dir)), ("RestDirWorld", Way(dir)),
            ("SurfaceWorld", World(from + dir * 0.07f)), ("ShaftLength", 0.18f), .. more]);
    }

    private static IEnumerable<(string Name, Func<object?[]> Hands)> Cases() {
        // (without skins the other kinds are held as one of these)
        foreach(var kind in new[] { "Butt", "Breasts", "Belly", "Hand" }) {
            yield return ($"{kind}, the left hand", () => [Hold(0, kind), null]);
            yield return ($"{kind}, both hands", () => [Hold(0, kind), Hold(1, kind)]);
            yield return ($"{kind}, your own, the right hand", () => [null, Hold(1, kind, ("Actor", people[0].Address), ("SurfaceWorld", World(new(0.08f, 1.05f, 0.12f))), ("OutwardWorld", Way(Vector3.UnitZ)))]);
        }
        var ways = new (string, Vector3)[] { ("up", new(0.1f, 1, -0.2f)), ("at you", new(0, 0.2f, -1)), ("aside", new(1, 0.1f, 0)), ("down", new(0, -1, -0.3f)) };
        foreach(var (way, dir) in ways) {
            yield return ($"a shaft pointing {way}, both hands", () => [Shaft(0, "Penis", dir), Shaft(1, "Penis", dir)]);
            yield return ($"a shaft pointing {way}, stroked", () => [null, Shaft(1, "Penis", dir, ("Stroking", true), ("StrokeSpeed", 60f), ("StrokeAmount", 0.5f))]);
            yield return ($"a tail hanging {way}, held", () => [Shaft(0, "Tail", dir, ("Loose", true)), null]);
            yield return ($"an ear {way}, held", () => [null, Shaft(1, "Ears", dir, ("Loose", true))]);
        }
        yield return ("a pat", () => [Shaft(0, "Penis", new(0, -1, -0.3f), ("Stroking", true), ("Pat", true), ("StrokeSpeed", 60f)), null]);
        yield return ("over the top", () => [Shaft(0, "Penis", new(0, 0.2f, -1), ("Stroking", true), ("GripFrom", 1)), null]);
        yield return ("from underneath, the thumb to the base", () => [Shaft(0, "Penis", new(0, 0.2f, -1), ("Stroking", true), ("GripFrom", 2), ("ThumbToBase", true)), null]);
        yield return ("fingering", () => [null, Shaft(1, "Penis", new(0, 0.3f, -1), ("Stroking", true), ("Finger", true))]);
        yield return ("a slap with the left hand", () => [Hold(0, "Butt", ("Slap", true), ("SlapId", 7)), null]);
        yield return ("a slap with the right hand, the left one holding on", () => [Hold(0, "Breasts"), Hold(1, "Butt", ("Slap", true), ("SlapId", 7))]);
        yield return (Later + "right", () => [Hold(0, "Breasts"), Hold(1, "Butt", ("Slap", true), ("SlapId", 7))]);
        yield return (Later + "left", () => [Hold(0, "Butt", ("Slap", true), ("SlapId", 7)), Hold(1, "Breasts")]);
        yield return ("two slaps", () => [Hold(0, "Butt", ("Slap", true), ("SlapId", 4)), Hold(1, "Butt", ("Slap", true), ("SlapId", 5))]);
        yield return ("a penis slapped", () => [null, Shaft(1, "Penis", new(0.1f, 1, -0.2f), ("Slap", true), ("SlapId", 7))]);
        yield return (Ghost + ", both hands", () => [Hold(0, "Butt"), Hold(1, "Breasts")]);
        yield return (Ghost + ", round a shaft", () => [Shaft(0, "Penis", new(0.1f, 1, -0.2f)), null]);
        yield return ("a leash", () => [Hold(0, "Skin", ("Leash", true)), null]);
        yield return ("let go of", () => [Hold(0, "Butt", ("Weight", 1f), ("Releasing", true)), Hold(1, "Breasts", ("Weight", 1f))]);
        yield return ("out of reach", () => [Hold(0, "Butt", ("Weight", 1f), ("SurfaceWorld", World(new(0.3f, 1.1f, 1.8f)))), null]);
        yield return ("behind you", () => [Hold(0, "Butt", ("Weight", 1f), ("SurfaceWorld", World(new(0.1f, 1.0f, -0.4f)))), null]);
        yield return ("an elbow swung out by hand", () => [Hold(0, "Butt", ("ElbowTwist", 40f)), Hold(1, "Butt", ("ElbowGoal", -30f))]);
        yield return ("an arm moved as its hand's held", () => [Hold(0, "Hand", ("Partner", true), ("MeetLead", true)), Hold(1, "Hand", ("Partner", true))]);
        yield return ("resting on the one you're in a DPS with, no arm for it", () => [Hold(0, "Belly", ("DpsRest", true)), null]);
    }
    /// <summary>Hands on screen, with whole fingers: they look for what they touch. The two hands on something else each time.</summary>
    private static IEnumerable<(string Name, Func<object?[]> Hands)> SeenCases() {
        yield return ("round two shafts, one of them thin", () => [Shaft(0, "Penis", new(0.1f, 1, -0.2f), ("ShaftScale", 0.6f)), Shaft(1, "Penis", new(0, 0.2f, -1))]);
        yield return ("round a shaft and a tail", () => [Shaft(0, "Penis", new(0, 0.2f, -1)), Shaft(1, "Tail", new(0, -1, -0.3f), ("Loose", true))]);
        yield return ("round an ear, the other hand on a butt", () => [Shaft(0, "Ears", new(0.1f, 1, -0.2f), ("Loose", true)), Hold(1, "Butt")]);
        yield return ("on breasts, the other hand round a shaft, stroking", () => [Hold(0, "Breasts"), Shaft(1, "Penis", new(1, 0.1f, 0), ("Stroking", true), ("StrokeSpeed", 60f), ("StrokeAmount", 0.5f))]);
        yield return ("a leash, the other hand round a shaft", () => [Shaft(0, "Penis", new(0, 0.2f, -1)), Hold(1, "Skin", ("Leash", true))]);
    }
    private const string Seen = "seen: ";

    private static void Begin(bool seen) {
        h = Headless.Start();
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone);
        Headless.Asked(typeof(hkaPose), "GetSyncedPoseModelSpace", (nint)(delegate* unmanaged<hkaPose*, nint>)&ModelBones);
        Headless.Asked(typeof(CameraManager), "Instance", noCamera);
        Headless.Answer("IGameGui.WorldToScreen", args => { args[1] = Vector2.Zero; return seen; });
        Headless.Around(people);
        h.Setting("Enabled", true);
        h.Errors.Clear();   // (what it doesn't find without a game)
        h.Call("PreparePlacedArms");
        h.Call("PrepareArmContact", people[1].Address);   // (these holds are given straight to the poser)
    }

    private static void PhoneArm() {
        Begin(false);
        Rest();
        // Lying down, up along Z. A low phone takes the shoulder down a quarter as far before the turn.
        var chest = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
        float Turn(Vector3 goal, bool onStick) {
            var delta = (Quaternion)h.Call("arms.PhoneCollar", chest, Vector3.UnitX, goal, .4f, 31f, true, onStick)!;
            var way = Vector3.Transform(Vector3.UnitX, delta);
            return MathF.Atan2(way.Z, way.X);
        }
        var low = Turn(Vector3.UnitX - Vector3.UnitZ, false);
        var high = Turn(Vector3.UnitZ, false);
        var stick = Turn(Vector3.UnitZ, true);
        Check("the phone follows the chest's drop, caps the lift and takes a quarter on the stick",
            MathF.Abs(low + .4f * MathF.Atan(.25f)) < .0001f && MathF.Abs(high - 31 * MathF.PI / 180) < .0001f &&
            MathF.Abs(stick - .4f * 1.15f * .25f * MathF.PI / 2) < .0001f, (low, high, stick));

        // Two 25 cm bones put the elbow halfway along the reach, with 1 mm to spare at either end.
        var shoulder = new Vector3(0, 1.5f, 0);
        var elbow = shoulder + .25f * Vector3.UnitZ;
        foreach(var (reach, along) in new[] { (0f, .002f), (.4f, .8f), (.7f, .998f) }) {
            var fore = (Vector3)h.Call("StickForearm", shoulder, elbow, elbow + .25f * Vector3.UnitY, shoulder + reach * Vector3.UnitX, Vector3.UnitX, -Vector3.UnitY)!;
            var expected = new Vector3(along, MathF.Sqrt(1 - along * along), 0);
            Check($"stick forearm at {reach} m with the elbow down", Vector3.Distance(fore, expected) < .0001f, fore);
        }

        int BoneAt(string name) => Array.FindIndex(rig, b => b.Name == name);
        var hips = model[0][BoneAt("j_kosi")].Translation;
        var grip = new Vector3(hips.X, hips.Y + .1f, hips.Z);
        var own = (Vector3)h.Call("arms.StickGrip", h.Call("HandBody", people[0].Address), Pointer.Box(ghost, typeof(hkaPose*)), grip, .9f, -Vector3.UnitX)!;
        Check("on the hip line the fist goes out to its own side, even without knees", Vector3.Distance(own, grip - .22f * .9f * Vector3.UnitX) < .0001f, own);

        // The other faces us. The torso pushes the fist up past the end of the head, which pushes it up again.
        foreach(var (name, y) in new[] { ("j_kosi", 1f), ("j_kubi", 1.3f), ("j_kao", 1.4f) }) {
            ref var at = ref model[1][BoneAt(name)].Translation;
            (at.X, at.Y, at.Z) = (.1f, y, .1f);
        }
        h.Going("Carries", "", [new object?[] { people[1].Address, people[0].Address, 0, 1f, 1f, 1f, false, Vector3.Zero, Quaternion.Identity, false, null }]);
        var carried = (Vector3)h.Call("StickGripInCarry", people[0].Address, new Vector3(-.05f, 1.4f, .8f), 1f, MyPlace, MyTurn, new Vector3(2, 1, .5f), Vector3.UnitX)!;
        Check("the fist clears the carrier's torso before the head in the holder's space", Vector3.Distance(carried, new(-.05f, 1.65f, .8f)) < .0001f, carried);
        Rest();
    }

    private static void PhonePutAway() {
        Begin(false);
        Rest();
        Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
        h.Call("BoneUpdate");
        h["lastDt"] = .1f;
        var (me, other) = (people[0].Address, people[1].Address);
        h.Put("phoneBodies.holders", me, .05f, other, 1f);
        object Holder(nint who) => h.Call("phoneBodies.Want", who)!;
        var swing = Headless.Field(Headless.Kind("PhoneHolder")!, "Swing")!;
        swing.SetValue(Holder(me), .7f);
        swing.SetValue(Holder(other), .4f);
        (Vector3, Vector3, float) Stick(nint who, float reach) =>
            ((Vector3, Vector3, float))h.Call("StickAtPace", Holder(who), Vector3.UnitX * reach, Vector3.UnitZ * reach, reach)!;
        var touched = new HashSet<int>();
        var upper = Array.FindIndex(rig, b => b.Name == "j_ude_a_l");
        void Arm(bool stick) => h.Call("EaseArmSwitch", Holder(me), h.Call("HandBody", me), Pointer.Box(ghost, typeof(hkaPose*)), upper, stick, touched);
        (float Head, float Back) Turn(nint who) => ((float, float))h.Call("PhoneLookShare", who, Holder(who))!;
        Stick(me, .2f);
        var theirs = Stick(other, .4f);
        Arm(true);
        Turn(me);
        Turn(other);

        h.Call("BoneUpdate");
        h.Call("ApplyPhone", me, new List<nint>(), null);
        h.Call("BoneUpdate");
        Check("putting my phone away forgets only my elbow's swing", swing.GetValue(Holder(me)) == null && swing.GetValue(Holder(other)) is .4f);
        Arm(false);
        Check("taken out again by hand, the arm doesn't ease from the old stick", touched.Count == 0);
        h["placedHands.tick60"] = false;
        Check("between body updates only the stick still out keeps its grip",
            Stick(me, .6f) == (Vector3.UnitX * .6f, Vector3.UnitZ * .6f, .6f) && Stick(other, .6f) == theirs);

        h.Put("kissing.kissWeight", me, 1f, other, 1f);
        var (fresh, kept) = (Turn(me), Turn(other));
        Check("taking the phone out during a kiss leaves my head and back alone while theirs ease away",
            fresh == (0f, 0f) && kept.Head is > 0 and < 1 && kept.Back == kept.Head, (fresh, kept));
    }

    /// <summary>The hand turns faster than 180 degrees a second while the wrist hardly moves.</summary>
    private static void Taps() {
        Vector3 Point(string name) {
            var p = model[0][Array.FindIndex(rig, b => b.Name == name)].Translation;
            return new(p.X, p.Y, p.Z);
        }
        var wrist = new Vector3(.2f, .89f, .15f);
        foreach(var local in new[] { true, false }) foreach(var speed in new[] { 60f, 200f }) {
            Begin(false);
            h.Setting("ShoulderHelp", 0f);
            var hold = Hold(0, "Penis", ("Pat", true), ("Stroking", true), ("Weight", 1f), ("SurfaceWorld", World(wrist)),
                ("OutwardWorld", Way(Vector3.UnitZ)), ("StrokeRunHere", !local), ("StrokeSpeed", speed), ("StrokeAmount", .5f));
            var set = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
            set.SetValue(hold, 0);
            var landed = false;
            for(var frame = 0; frame < 60 && !landed; frame++) {
                Rest();
                Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
                h.Call("BoneUpdate");
                h["lastDt"] = h["lastDtReal"] = 1 / 60f;
                var phase = frame * speed * Math.Tau / 3600;
                Headless.Set(hold, "StrokePhase", phase);
                landed = (bool)h.Call("patHands.PatLanded", (people[1].Address, people[0].Address, 0), phase)!;
                h["inBoneUpdate"] = true;
                h.Call("handPoser.ApplyHandSet", people[0].Address, set, local, new List<nint>(), false, false, false);
                h["inBoneUpdate"] = false;
            }
            object?[] goal = [hold, wrist, Vector3.UnitZ, Vector3.UnitY, Point("j_ude_a_l"), 1f, null, null, null];
            h.Call("patHands.PatHandPose", goal);
            var (hand, middle) = (Point("j_te_l"), Point("j_naka_a_l"));
            var miss = Vector3.Distance(Vector3.Lerp(hand, middle, .6f), (Vector3)goal[6]!);
            var aim = Vector3.Dot(Vector3.Normalize(middle - hand), (Vector3)goal[8]!);
            Check($"{(local ? "your" : "a pair's")} tap at {speed} a minute lands on the beat", landed && miss < .001f && aim > .9999f, (landed, miss, aim));
        }
    }

    /// <summary>Across the body at shoulder height, one way round bends the wrist back on itself.</summary>
    private static void LooseGrips() {
        Begin(false);
        h.Setting("ShoulderHelp", 0f);
        var set = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
        foreach(var side in new[] { 0, 1 }) foreach(var kind in new[] { "Ears", "Tail", "Hair" }) {
            Vector3 Joint(string name) {
                var p = model[0][Array.FindIndex(rig, b => b.Name == name + (side == 0 ? "_l" : "_r"))].Translation;
                return new(p.X, p.Y, p.Z);
            }
            int Wrap(int start, bool local, bool stretched = false) {
                // The rig has no loose chains. Keep the point supplied here as if just read from one.
                var hold = Shaft(side, kind, Vector3.UnitX, ("Loose", true), ("LooseAt", DateTime.MaxValue),
                    ("LooseFingers", start), ("Weight", 1f), ("Test", true));
                set.SetValue(hold, side);
                var kept = 0;
                foreach(var rise in new[] { 0f, .002f, -.002f, 0f }) {
                    Rest();
                    Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
                    h.Call("BoneUpdate");
                    h["lastDt"] = h["lastDtReal"] = 1 / 60f;
                    Headless.Set(hold, "GripPointWorld", World(new(side == 0 ? .22f : -.22f, 1.28f + rise, stretched ? .53f : .27f)));
                    h["inBoneUpdate"] = true;
                    h.Call("handPoser.ApplyHandSet", people[0].Address, set, local, new List<nint>(), false, false, false);
                    h["inBoneUpdate"] = false;
                    if(stretched) {
                        var (shoulder, elbow, wrist) = (Joint("j_ude_a"), Joint("j_ude_b"), Joint("j_te"));
                        var length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
                        if(!(Vector3.Distance(shoulder, wrist) >= .999f * length)) return 0;
                    }
                    var sign = (int)Headless.HandValue(hold, "LooseFingers")!;
                    var fingers = (Vector3)Headless.HandValue(hold, "SmoothFingers")!;
                    if((kept != 0 && kept != sign) || !(fingers.Y * sign >= .99f)) return 0;
                    kept = sign;
                }
                return kept;
            }
            var (one, other) = (Wrap(1, true), Wrap(-1, true));
            Check($"{kind}, hand {side}: both starts settle the same way through a sway", one != 0 && one == other, (one, other));
            // A few millimetres nearer an unreachable point aren't worth turning the hand over.
            Check($"{kind}, hand {side}: a straight arm keeps the fingers down through a sway", Wrap(-1, true, stretched: true) == -1);
            Check($"{kind}, hand {side}: a pair starts down and keeps either way", Wrap(0, false) == -1 && Wrap(1, false) == 1);
            set.SetValue(null, side);
        }
    }

    /// <summary>Placed strokes, even when the measured hand would still be waiting for its body.</summary>
    private static void DirectedGrips() {
        Begin(false);
        var set = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
        var otherHand = Array.FindIndex(rig, b => b.Name == "j_te_l");
        // (what's inside APE: whether it began round the shaft, whether the thumb's turning over)
        System.Reflection.FieldInfo Inside(string name) => typeof(Ape.Posing.GripTurnHistory).GetField(name, Headless.Any)!;
        void Set(object hold, string name, object value) {
            object turning = Turning(hold);
            if(typeof(Ape.Posing.GripTurnHistory).GetProperty(name) is { } p) p.SetValue(turning, value); else Inside(name).SetValue(turning, value);
            Headless.Set(hold, "Turning", turning);
        }
        Vector3 Pose(object hold, int side, bool local = true, float otherRise = 0) {
            Rest();
            model[1][otherHand].Translation.Y += otherRise;
            Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            h.Call("BoneUpdate");
            h["lastDt"] = h["lastDtReal"] = 1 / 60f;
            set.SetValue(hold, side);
            h["inBoneUpdate"] = true;
            h.Call("handPoser.ApplyHandSet", people[0].Address, set, local, new List<nint>(), false, false, false);
            h["inBoneUpdate"] = false;
            set.SetValue(null, side);
            return Turning(hold).Last.Facing;
        }
        object Grip(int side, Vector3 dir, int from, Vector3 point, bool flip = false) =>
            Shaft(side, "Penis", dir, ("Test", true), ("Stroking", true), ("Weight", 1f), ("GripFrom", from),
                ("ThumbToBase", flip), ("GripPointWorld", World(point)));

        // Actor Hands poses both as local, but only your hand gets a measured arm.
        h.Setting("MeasuredSpots", true);
        var mine = Shaft(0, "Penis", -Vector3.UnitZ, ("Stroking", true));
        var theirs = Shaft(0, "Penis", -Vector3.UnitZ, ("Stroking", true));
        Pose(mine, 0);
        var acting = Headless.New("Acting", ("Hands", new object?[] { theirs, null }), ("Actor", people[1]));
        h["inBoneUpdate"] = true;
        h.Call("handPoser.ApplyActorHands", people[1].Address, acting, new List<nint>(), false);
        h["inBoneUpdate"] = false;
        Check("while your grip waits for a measured body the actor's hand sets off at once",
            Headless.HandValue(mine, "GraspWaited") is > 0f && Headless.HandValue(theirs, "GraspWaited") is 0f && Headless.HandValue(theirs, "Weight") is > 0f);

        var (full, part, rightWay) = (0, 0, true);
        var atLimit = 0;
        var (keptFull, letGo) = (true, false);
        foreach(var (dir, up) in new[] { (-Vector3.UnitZ, Vector3.UnitY), (Vector3.UnitY, Vector3.UnitZ) })
        foreach(var side in new[] { 0, 1 }) foreach(var from in new[] { 1, 2 }) foreach(var flip in new[] { false, true })
        foreach(var at in new Vector3[] { new(.12f, 1.04f, .22f), new(.26f, 1.22f, .3f), new(-.07f, 1.26f, .25f), new(.06f, 1.37f, .3f) }) {
            var hold = Grip(side, dir, from, side == 0 ? at : at with { X = -at.X }, flip);
            var face = Pose(hold, side);
            var turned = Turning(hold).Turn;
            var wanted = from == 1 ? -up : up;
            var left = MathF.Atan2(Vector3.Dot(dir, Vector3.Cross(face, wanted)), Vector3.Dot(face, wanted));
            rightWay &= turned * left >= -.0001f && MathF.Abs(turned + left) <= MathF.PI + .0001f;
            var fingers = Turning(hold).Last.Fingers;
            rightWay &= Vector3.Dot(Vector3.Cross(fingers, face), dir) * (side == 1 ? 1 : -1) * (flip ? -1 : 1) > .85f;
            if(MathF.Abs(left) < .001f && MathF.Abs(turned) > MathF.PI / 4) full++;
            if(MathF.Abs(left) > .05f && MathF.Abs(turned) > .01f) part++;

            // A full turn the arm can keep but couldn't take on the first reach.
            if(MathF.Abs(left) < .05f) continue;
            var toward = turned + left;
            bool StaysFull(float sway) {
                Set(hold, "Turn", toward + sway * MathF.PI / 180);
                Pose(hold, side);
                return MathF.Abs(Turning(hold).Turn - toward) < .0001f;
            }
            // (not one that's only there because it fits nowhere: that's looked for again however little it sways)
            if(!StaysFull(-.5f)) continue;
            atLimit++;
            keptFull &= StaysFull(-1.5f) && StaysFull(1.5f);
            letGo |= !StaysFull(2.5f);
        }
        Check("upright and horizontal, either thumb: all the way past 45 degrees where there's room, partway elsewhere",
            rightWay && full > 0 && part > 0, (rightWay, full, part));
        Check("a full grip near the limit keeps its room through a sway under two degrees", atLimit > 0 && keptFull && letGo, (atLimit, keptFull, letGo));
        var point = new Vector3(.12f, 1.03f, .22f);
        // The measured arm searches for the chosen grip while the plain palm is still turning to it.
        var aim = Headless.Kind("IGraspAim")!.GetMethod("Facing")!;
        Vector3 Facing() => (Vector3)aim.Invoke(h.Get("handPoser"), [0])!;
        foreach(var from in new[] { 1, 2 }) {
            var grip = Grip(0, -Vector3.UnitZ, from, point, flip: from == 2);
            h.Call("handPoser.PrepareGrip", grip);
            Pose(grip, 0);
            Rest();
            Set(grip, "Known", false);
            Facing();
            var wanted = Turning(grip).Last.Facing;
            Set(grip, "Around", Turning(grip).Around + MathF.PI / 4);
            var chosen = Facing();
            var eased = Turning(grip).Last.Facing;
            Check($"grip {from}: easing keeps the same search", Vector3.Dot(chosen, wanted) > .9999f && Vector3.Dot(chosen, eased) < .95f);
        }
        var one = Grip(0, -Vector3.UnitZ, 1, point);
        var start = Pose(one, 0);
        Headless.Set(one, "ThumbToBase", true);
        Check("the thumb turns over from the grip just shown", Vector3.Dot(start, Pose(one, 0)) > .9999f && Inside("TurningFor").GetValue(Turning(one)) != null);
        var pair = Pose(Grip(0, -Vector3.UnitZ, 1, point), 0, false);
        var plain = Pose(Grip(0, -Vector3.UnitZ, 0, point), 0, false);
        Check("a pair's placed grip still turns 45 degrees from the side", pair.Y < plain.Y && MathF.Abs(Vector3.Dot(pair, plain) - MathF.Sqrt(.5f)) < .001f);

        h.Setting("ShoulderHelp", 0f);
        var edge = new Vector3(.26f, 1.16f, .45f);
        var stretched = Grip(0, -Vector3.UnitZ, 1, edge);
        h.Call("holds.handsOwn.Take", 0, stretched);
        h.Call("PreparePlacedArms");
        float Kept() => Turning(stretched).Turn;
        // (a search starts by noting where it's at. Moved a hair from there, it's still the same place to it)
        var origin = typeof(Ape.Posing.GripSearch).GetField("origin", Headless.Any)!;
        bool Searched(float rise, float otherRise = 0) {
            var search = ((System.Runtime.CompilerServices.ITuple)Headless.HandValue(stretched, "Search")!)[0]!;
            var moved = (Vector3)origin.GetValue(search)! + 1e-5f * Vector3.UnitX;
            origin.SetValue(search, moved);
            Headless.Set(stretched, "GripPointWorld", World(edge + Vector3.UnitY * rise));
            Pose(stretched, 0, otherRise: otherRise);
            if((Vector3)origin.GetValue(search)! != moved) return true;
            origin.SetValue(search, moved - 1e-5f * Vector3.UnitX);
            return false;
        }
        var (first, again, still) = (Searched(0), Searched(0), Searched(0));
        var picked = Kept();
        Check("at full stretch, it's searched once standing still", first && !again && !still, (first, again, still));
        Check("a sway keeps the turn, a slow drift adds up from the last search",
            !Searched(-.002f) && Kept() == picked && !Searched(.002f) && Kept() == picked &&
            !Searched(.004f) && Searched(.006f));
        // A previous turn between the steps of the search. Moving their far hand asks again without freeing the reach.
        var between = Kept() > .001f ? Kept() - .001f : Kept() + .001f;
        Set(stretched, "Turn", between);
        Check("when no turn fits, a fresh search keeps a turn just as good", Searched(.006f, .01f) && Kept() == between, (between, Kept()));
        Headless.Set(stretched, "ShaftDirWorld", Way(new(.1f, 0, -1)));
        Check("the shaft turned on the spot, one search again", Searched(.006f, .01f) && !Searched(.006f, .01f));
        var copy = stretched.GetType().GetMethod("Copy", Headless.Any)!.Invoke(stretched, null)!;
        h.Call("handPoser.PrepareGrip", copy);
        Pose(copy, 0);
        Check("a copy in GPose leaves the original search alone", !Searched(.006f, .01f));
    }

    /// <summary>Round the shaft: how the grip's turned, and which end its thumb's at.</summary>
    private static Ape.Posing.GripTurnHistory Turning(object hold) => (Ape.Posing.GripTurnHistory)Headless.HandValue(hold, "Turning")!;

    /// <summary>Only the shoulder takes the grip out of reach. The collar has turned with it.</summary>
    private static void ShoulderRelease() {
        Begin(false);
        Rest();
        var solve = Solve();
        var set = Headless.Field(solve.GetType(), "Set")!.GetValue(solve)!;
        var body = h.Call("HandBody", people[0].Address);
        var pose = Headless.View(Pointer.Box(ghost, typeof(hkaPose*)));
        Headless.Set(set, "Body", body);
        Headless.Set(set, "Pose", pose);
        Headless.Set(set, "Actor", people[0].Address);
        Headless.Set(set, "Dt", .1f);
        var chest = model[0][Array.FindIndex(rig, b => b.Name == "j_sebo_c")].Translation;
        Headless.Set(solve, "PalmTarget", new Vector3(chest.X, chest.Y, chest.Z));
        Headless.Set(solve, "Reach", 1f);
        var zones = (Array)Headless.Field(Headless.Kind("ZoneDef")!, "All")!.GetValue(null)!;
        Headless.Set(solve, "Def", zones.GetValue(Zone("Penis")));
        static void Turn(int bone, Quaternion q) {
            ref var r = ref model[0][bone].Rotation;
            (r.X, r.Y, r.Z, r.W) = (q.X, q.Y, q.Z, q.W);
        }
        foreach(var (side, axis, edge, kind) in new[] {
            (0, Vector3.UnitX, 96.7f, "grip"), (1, -Vector3.UnitY, 70.1f, "pat"), (0, Vector3.UnitZ, 67.2f, "fingering")
        }) {
            h.Call("arms.ArmBonesOf", body, pose, side);
            var upper = Array.FindIndex(rig, b => b.Name == (side == 0 ? "j_ude_a_l" : "j_ude_a_r"));
            var hold = Hold(side, "Penis", ("Finger", kind == "fingering"), ("Pat", kind == "pat"));
            Headless.Set(solve, "Hold", hold);
            Headless.Set(solve, "Side", side);
            Headless.Set(solve, "Upper", upper);
            Headless.Set(solve, "Grip", kind == "grip");
            Headless.Set(solve, "Fingering", kind == "fingering");
            var collar = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, .4f);
            Turn(rig[upper].Parent, collar);
            var r = rig[upper].Local.Rotation;
            var rest = collar * new Quaternion(r.X, r.Y, r.Z, r.W);
            bool Away(float past, int frames = 1) {
                Turn(upper, rest * Quaternion.CreateFromAxisAngle(axis, (edge + past) * MathF.PI / 180));
                for(var i = 0; i < frames; i++) h.Call("handReach.KeepOrLetGo", solve);
                return (bool)Headless.HandValue(hold, "Away")!;
            }
            Check($"{kind}, shoulder {side} about {axis}: let go past 15° for over .3 s, back inside 5°",
                !Away(14, 4) && !Away(16, 3) && Away(16) && Away(6) && !Away(4));
            if(kind == "grip") Headless.Set(solve, "Grip", false);
            if(kind == "pat") Headless.Set(hold, "ElbowTwist", 5f);
            if(kind == "fingering") Headless.Set(hold, "Actor", people[0].Address);
            Check($"{kind}: a plain hold, a swung elbow or your own body stays in reach", !Away(16, 4));
        }
    }

    private static void PreviewBesideWaitingArm(int theirHand, int expectedLinks) {
        // Stop where the preview runs. Calling the marker ourselves would hide a late mark.
        static string Name(object step) => (string)Headless.Field(step.GetType(), "Name")!.GetValue(step)!;
        var steps = ((Array)h.Get("frameLists.Bones.steps")!).Cast<object>();
        foreach(var step in steps.SkipWhile(s => Name(s) != "holds gone").TakeWhile(s => Name(s) != "hand preview"))
            ((Action)Headless.Field(step.GetType(), "Run")!.GetValue(step)!)();

        (Vector3 Elbow, Vector3 Wrist, int Links) Reach(bool preview) {
            Rest();
            // Their animated hand across the reach, until their turn to pose it.
            ref var hand = ref model[1][theirHand].Translation;
            (hand.X, hand.Y, hand.Z) = (-.15f, 1.08f, .36f);
            var set = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
            set.SetValue(Hold(0, "Belly", ("Test", true), ("Weight", 1f)), 0);
            if(preview) h.Call("ghostPoser.PoseGhost", Headless.View(Pointer.Box(ghost, typeof(hkaPose*)), copy: true), people[0].Address, set, new List<nint>(), Headless.New("GhostMesh"), 1 / 60f);
            else h.Call("handPoser.ApplyHandSet", people[0].Address, set, true, new List<nint>(), false, false, false);
            Vector3 Point(string name) { var p = model[0][Array.FindIndex(rig, b => b.Name == name)].Translation; return new(p.X, p.Y, p.Z); }
            return (Point("j_ude_b_l"), Point("j_te_l"), (int)h.Get(preview ? "ghostPoser.obstacles.count" : "handPoser.obstacles.count")!);
        }
        var shown = Reach(true);
        var real = Reach(false);
        Check("the ghost and the real arm reach the same way beside a waiting arm",
            shown == real && shown.Links == expectedLinks && shown.Wrist.Z > .1f, (shown, real));
        Rest();
    }

    private static void ArmObstacles() {
        Begin(false);
        Rest();
        var solve = Solve();
        var set = Headless.Field(solve.GetType(), "Set")!.GetValue(solve)!;
        var left = Hold(0, "Belly");
        var hands = Array.CreateInstance(left.GetType(), 2);
        hands.SetValue(left, 0);
        hands.SetValue(Hold(1, "Belly"), 1);
        var zones = (Array)Headless.Field(Headless.Kind("ZoneDef")!, "All")!.GetValue(null)!;
        Headless.Set(solve, "Def", zones.GetValue(Zone("Belly")));
        Headless.Set(solve, "Hold", left);
        Headless.Set(solve, "HandUndo", Matrix4x4.Identity);
        Headless.Set(solve, "Hand", Array.FindIndex(rig, b => b.Name == "j_te_l"));
        Headless.Set(set, "Hands", hands);
        Headless.Set(set, "Actor", people[0].Address);
        Headless.Set(set, "Body", h.Call("HandBody", people[0].Address));
        Headless.Set(set, "Pose", Headless.View(Pointer.Box(ghost, typeof(hkaPose*)), copy: true));
        Headless.Set(set, "RootAt", MyPlace);
        Headless.Set(set, "RootTurn", MyTurn);
        Headless.Set(set, "RootScale", new Vector3(2, 1, .5f));
        const string path = "handPoser.obstacles.";
        int Gather() {
            h.Call(path + "Gather", solve, true);
            return (int)h.Get(path + "count")!;
        }
        static object Get(object on, string name) => on.GetType().GetProperty(name)!.GetValue(on)!;
        object? Link(int who, Vector3 at) => ((Array)h.Get(path + "links")!).Cast<object>().Take((int)h.Get(path + "count")!).FirstOrDefault(link =>
            (int)Get(Get(link, "Part"), "Actor") == who && Vector3.Distance((Vector3)Get(Get(link, "Shape"), "B"), at) < 1e-5f);
        bool End(int who, Vector3 at) => Link(who, at) != null;
        float Radius(Vector3 at) => Link(2, at) is { } link ? (float)Get(Get(link, "Shape"), "RadiusB") : float.NaN;
        Vector3 Wrist(int index) {
            var p = model[1][index].Translation;
            return new(-p.X / 2, p.Y, (.5f - p.Z) * 2);
        }
        var hand = Array.FindIndex(rig, b => b.Name == "j_te_r");
        var free = Array.FindIndex(rig, b => b.Name == "j_te_l");
        var before = Wrist(hand);
        // Their forearm ends 25 cm from our wrist. Only the shift at the palm goes with it.
        var wrist = before - .25f * Vector3.UnitX;
        ref var joint = ref model[0][free].Translation;
        (joint.X, joint.Y, joint.Z) = (wrist.X, wrist.Y, wrist.Z);
        var both = Gather();
        Check("the other person's wrist through both roots, even while our second arm waits",
            (bool)h.Get(path + "pending")! && End(2, before));
        var palm = wrist + .06f * Vector3.UnitY;
        var radius = Radius(before);
        foreach(var (change, undo, shift) in new[] {
            ("shifted", Matrix4x4.CreateTranslation(-.05f * Vector3.UnitX), -.05f * Vector3.UnitX),
            ("scaled to 1.2", Matrix4x4.CreateScale(1 / 1.2f, wrist), -.01f * Vector3.UnitY),
            ("turned", Matrix4x4.CreateRotationZ(-MathF.PI / 2, wrist), .06f * (Vector3.UnitX - Vector3.UnitY))
        }) {
            Headless.Set(solve, "HandUndo", undo);
            var count = Gather();
            Vector3 Aim(Vector3 at) {
                var before = new Ape.Posing.PalmContact(at, Vector3.UnitZ, Vector3.UnitY).BeforeDrawn(undo, out var by);
                h.Call(path + "ShiftOther", by);
                return before.Point;
            }
            Aim(wrist + .04f * Vector3.UnitX);   // (a different turn tried first)
            var posed = Aim(palm);
            Check($"hand {change}: their forearm keeps its size and clearance through both roots",
                count == both && End(1, wrist) && Vector3.Distance(posed, palm + shift) < 1e-5f && Radius(before + shift) == radius);
        }
        Rest();
        Headless.Set(solve, "HandUndo", Matrix4x4.Identity);
        Headless.Set(solve, "Nth", 1);
        model[0][hand].Translation.X += .1f;
        var moved = model[0][hand].Translation;
        Headless.Around(people[0]);
        var own = Gather();
        Check("the first arm as just posed, nothing left of a body gone", own > 0 && both == 2 * own &&
            !(bool)h.Get(path + "pending")! && End(1, new(moved.X, moved.Y, moved.Z)));
        Headless.Around(people);
        Check("the body is back in the same hold", Gather() == both);

        Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
        h.Call("BoneUpdate");
        h["lastDt"] = h["lastDtReal"] = 1 / 60f;
        var pair = Headless.New("RemotePlayer", ("Owner", people[1].Address));
        ((IDictionary)h.Get("remotes")!)["pair"] = pair;
        var other = Headless.HandValue(pair, "Hands")!;
        var right = Hold(1, "Belly", ("Actor", people[0].Address), ("Test", true), ("Weight", 1f));
        other.GetType().GetMethod("Take", Headless.Any)!.Invoke(other, [1, right]);
        h["inBoneUpdate"] = true;
        PreviewBesideWaitingArm(hand, both - 3);
        Check("only the pair's right arm waits", Gather() == both - 3 && !End(2, before) && End(2, Wrist(free)));
        h.Call("handPoser.ApplyHandSet", people[1].Address, other, false, new List<nint>(), false, false, false);
        Check("the pair's arm comes back where it was posed", Gather() == both && Wrist(hand) != before && End(2, Wrist(hand)));
        h["inBoneUpdate"] = false;

        Rest();
        Headless.Set(right, "Away", true);
        foreach(var weight in new[] { .25f, 0f }) {
            h.Call("BoneUpdate");
            Headless.Set(right, "Weight", weight);
            h.Call("MarkWaitingArms");
            Check($"out of reach at weight {weight}: the arm waits only while easing back",
                Gather() == (weight > 0 ? both - 3 : both) && End(2, before) == (weight == 0));
        }

        h.Call("BoneUpdate");
        Headless.Set(right, "Away", false);
        Headless.Set(right, "Weight", 1f);
        Headless.Set(right, "Leash", true);
        h.Call("holds.handsOwn.Take", 0, Hold(0, "Hand"));
        h.Call("MarkWaitingArms");
        Check("the hand coming to meet yours waits from the first frame, the leash arm stays",
            Gather() == both - 3 && !End(2, Wrist(free)) && End(2, Wrist(hand)));
        h.Call("BoneUpdate");
        Check("nothing stays marked into the next frame", Gather() == both);

        h.Call("holdPoses.SceneHoldPickSet", people[0].Address, people[1].Address, 3);   // (by the neck)
        model[1][free].Translation.Y -= .05f;
        h.Call("MarkWaitingArms");
        Check("their longer arm leads the neck hold even though you started it", Gather() == both - 3 && !End(2, Wrist(free)));
        Rest();
        h.Call("BoneUpdate");
        h.Call("MarkWaitingArms");
        Check("held by the neck, their hand hangs free from the first frame", Gather() == both && End(2, Wrist(free)));
        h.Call("holds.UpdatePartners", h.Call("holds.get_ActingNow"), h.Get("remotes"));
        h.Call("BoneUpdate");
        h.Call("MarkWaitingArms");
        Check("their hand still hangs free once it has its own hold",
            ((IDictionary)h.Get("holds.partners")!).Contains(people[1].Address) && Gather() == both && End(2, Wrist(free)));

        Headless.Set(left, "Zone", Zone("Hand"));
        Headless.Set(solve, "Def", zones.GetValue(Zone("Hand")));
        Check("holding hands leaves the chosen elbow alone", Gather() == 0);

        // Customize+ lifts the body after the hands. On the next reach only the difference between the two lifts counts.
        foreach(var (mine, theirs) in new[] { (.05f, 0f), (0f, .05f), (.05f, .05f) }) {
            Begin(false);
            Rest();
            h.Setting("CancelArmChanges", false);
            Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            h.Call("BoneUpdate");
            void Lift(int who, float by) {
                if(by == 0) return;
                h.Call("RecordPre", people[who].Address);
                for(var i = 0; i < rig.Length; i++) model[who][i].Translation.Y += by;
                h.Call("UpdateDelta", people[who].Address);
            }
            Lift(0, mine);
            Lift(1, theirs);
            Rest();
            h.Call("BoneUpdate");
            h["lastDt"] = h["lastDtReal"] = 1 / 60f;
            hands.SetValue(Hold(0, "Belly", ("Test", true)), 0);
            hands.SetValue(null, 1);
            h["inBoneUpdate"] = true;
            h.Call("handPoser.ApplyHandSet", people[0].Address, hands, true, new List<nint>(), false, false, false);
            h["inBoneUpdate"] = false;
            var p = rig[hand].Model.Translation;
            Check($"Customize+ lifts you {mine * 100} cm and them {theirs * 100} cm",
                End(1, new(p.X, p.Y, p.Z)) && End(2, new(-p.X, p.Y + theirs - mine, .5f - p.Z)));
        }
    }

    /// <summary>Hands that wait for a mouth: once a frame each, for as long as it has the body, and the same way as before it.</summary>
    private static void AfterAMouth() {
        Begin(false);
        var (me, pal) = (people[0].Address, people[1].Address);
        var set = (Array)h.Get(Headless.OwnHands)!;
        object Taken() {
            Array.Clear(set);
            set.SetValue(Hold(0, "Penis", ("Actor", me), ("Stroking", true), ("Weight", .5f)), 0);
            return set.GetValue(0)!;
        }
        var waiting = (ICollection)h.Get("liveHands.handsAfterKiss")!;
        var runs = (IDictionary)h.Get("oral.oralRuns")!;
        // How far the hand came on before the kiss's place in the frame, how many waited for it, and how far it has come after it.
        (float Early, int Waited, float Late, int Left) Frame() {
            var hold = Taken();
            float Weight() => set.GetValue(0) is null ? -1 : (float)Headless.HandValue(hold, "Weight")!;
            Rest();
            Headless.Dll.GetType("GrabbySlappy.Presence", true)!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            h.Call("BoneUpdate");
            h["lastDt"] = h["lastDtReal"] = 1 / 60f;
            h["inBoneUpdate"] = true;
            h.Call("liveHands.ApplyHands");
            var (early, waited) = (Weight(), waiting.Count);
            h.Call("liveHands.HandsAfterKiss");
            h["inBoneUpdate"] = false;
            return (early, waited, Weight(), waiting.Count);
        }
        const float once = .5f + 1 / 60f / .25f;
        bool Near(float a, float b) => MathF.Abs(a - b) < 1e-5f;
        var free = Frame();
        Check("a hand with no mouth about is posed in its own place, once", Near(free.Early, once) && free.Waited == 0 && Near(free.Late, once), free);
        h.Going("Mouths", "", [new object?[] { me, pal, false, null, null }]);
        var during = Frame();
        Check("on the shaft a mouth is on it waits for that, and is posed once", Near(during.Early, .5f) && during.Waited == 1 && Near(during.Late, once) && during.Left == 0, during);
        h.Going("Mouths", "");
        runs[(me, pal)] = Activator.CreateInstance(runs.GetType().GetGenericArguments()[1], true);
        var fading = Frame();
        Check("...and still while the mouth eases out", Near(fading.Early, .5f) && fading.Waited == 1 && Near(fading.Late, once) && fading.Left == 0, fading);
        runs.Clear();
        Check("...no longer once it's gone", Frame() == free);
        Array.Clear(set);

        // The way a hand's arm is worked out doesn't go by when in the frame that's done. Only a phone turning the body rules the others out.
        // (Nobody has their skeleton ready here: by the arm they told, the hand is off till it is. The plain way takes it on.)
        bool GoesByTold(bool late, bool phone) {
            var hold = Hold(1, "Skin", ("Weight", .5f), ("NewArm", true), ("Told", Headless.Field(Headless.Kind("ToldArm")!, "None")!.GetValue(null)));
            var theirs = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
            theirs.SetValue(hold, 1);
            Rest();
            h["inBoneUpdate"] = true;
            if(phone) h.Call("handPoser.ApplyBesidePhone", me, theirs, false, new List<nint>(), false);
            else h.Call("handPoser.ApplyHandSet", me, theirs, false, new List<nint>(), false, late, false);
            h["inBoneUpdate"] = false;
            return Headless.HandValue(hold, "Away") is true && Headless.HandValue(hold, "Weight") is 0f;
        }
        Check("a pair's told arm is kept, posed before a kiss or after", GoesByTold(false, false) && GoesByTold(true, false));
        Check("...but not beside a phone", !GoesByTold(true, true));
        Check("no errors", h.Errors.IsEmpty, h.Errors.FirstOrDefault());
    }

    private static void ArmRedrawn() {
        Begin(false);
        var body = h.Call("HandBody", people[0].Address);
        object? Arm(int side, bool copy = false) => h.Call("arms.ArmBonesOf", body, Headless.View(Pointer.Box(ghost, typeof(hkaPose*)), copy), side);
        var left = Arm(0);
        Check("both arms ready, the ghost reads the same bones", left != null && Arm(1) is { } right && left != right && Arm(0, true) == left);

        // Same address, another rest. No longer your actor: only the request in the bone update can get it ready.
        ghost->Skeleton->ReferencePose.Data[0].Translation.X += .01f;
        Headless.Around(people[1], people[0]);
        Check("a redraw waits for the UI", Arm(0) == null);
        Headless.Around(people[1]);
        h.Call("PreparePlacedArms");
        Headless.Around(people[1], people[0]);
        Check("nothing made for a body gone meanwhile", Arm(0) == null);
        h.Call("PreparePlacedArms");
        Check("the next request gets the new arms", Arm(0) is { } fresh && fresh != left && Arm(0, true) == fresh);
    }

    private static void Bones(List<string> said, int frame) {
        for(var b = 0; b < rig.Length; b++) {
            var (now, rest) = (model[0][b], rig[b].Model);
            if(MemoryMarshal.AsBytes(new Span<hkQsTransformf>(ref now)).SequenceEqual(MemoryMarshal.AsBytes(new Span<hkQsTransformf>(ref rest)))) continue;
            said.Add($"{frame}|{rig[b].Name}|{Text(now.Translation.X, now.Translation.Y, now.Translation.Z)}|{Text(now.Rotation.X, now.Rotation.Y, now.Rotation.Z, now.Rotation.W)}");
        }
    }

    /// <summary>A hand as it hangs, its fingers closing onto skin that far in front of its palm, bent round a line across it (0: flat).</summary>
    private static List<string> Wrapped(int side, float away, float round) {
        Begin(true);
        var skin = Patch(side, away, round);
        var hold = Hold(side, "Skin");
        var said = new List<string>();
        for(var frame = 1; frame <= 45; frame++) {
            Rest();
            Headless.Dll.GetType("GrabbySlappy.Presence", true)!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            h.Call("BoneUpdate");
            h["lastDt"] = h["lastDtReal"] = 1 / 60f;
            h["inBoneUpdate"] = true;
            var body = h.Call("HandBody", people[0].Address);
            var solve = ((Array)Headless.Kind("HandSolve")!.GetMethod("Both")!.Invoke(null, null)!).GetValue(side)!;
            object Get(object of, string field) => Headless.Field(of.GetType(), field)!.GetValue(of)!;
            foreach(var (field, value) in new (string, object?)[] { ("Hold", hold), ("Side", side), ("HandDelta", Matrix4x4.Identity), ("FingerThick", 0.008f) }) Headless.Set(solve, field, value);
            var set = Get(solve, "Set");
            Headless.Set(set, "Body", body);
            Headless.Set(set, "Touched", new HashSet<int>());
            Headless.Set(set, "Pose", Pointer.Box(ghost, typeof(hkaPose*)));
            Fill(Get(solve, "Contact"), hold, skin);
            Headless.Kind("Contact")!.GetMethod("Touch")!.Invoke(Get(solve, "Contact"), null);
            h.Call("handPoser.WrapFingers", solve);
            h["inBoneUpdate"] = false;
            if(frame is 4 or 15 or 45) Bones(said, frame);
        }
        said.Add($"curled|{Text((float[])Headless.HandValue(hold, "Curl")!)}");
        return said;
    }
    private static List<(Vector3 At, Vector3 Facing)> Patch(int side, float away, float round) {
        Vector3 Bone(string name) { var t = rig.First(b => b.Name == $"{name}_{(side == 0 ? "l" : "r")}").Model.Translation; return new(t.X, t.Y, t.Z); }
        var (wrist, middle) = (Bone("j_te"), Bone("j_naka_a"));
        var along = Vector3.Normalize(middle - wrist);
        var palm = Vector3.Normalize(Vector3.Cross(along, Bone("j_hito_a") - Bone("j_ko_a"))) * (side == 0 ? 1 : -1);
        var across = Vector3.Cross(palm, along);
        var skin = new List<(Vector3, Vector3)>();
        for(var i = -12; i <= 12; i++)
            for(var k = -8; k <= 8; k++) {
                var (x, y) = (i * 0.009f, k * 0.009f);
                var (s, c) = round == 0 ? (0, 1) : MathF.SinCos(Math.Clamp(x / round, -1.4f, 1.4f));
                var facing = -palm * c + along * s;
                skin.Add((middle + across * y + (round == 0 ? along * x + palm * away : palm * (away + round) + facing * round), facing));
            }
        return skin;
    }
    private static void Fill(object contact, object hold, IEnumerable<(Vector3 At, Vector3 Facing)> skin) {
        contact.GetType().GetMethod("Begin")!.Invoke(contact, [hold]);
        contact.GetType().GetMethod("Clear")!.Invoke(contact, null);
        foreach(var (at, facing) in skin) contact.GetType().GetMethod("Add")!.Invoke(contact, [at, facing]);
    }

    // ---- the skin round a hand

    private delegate float FingerGap(in Ape.Posing.HandPatch patch, Vector3 at);

    /// <summary>The nearest skin found by its boxes is the nearest there is.</summary>
    private static void Skins() {
        var contact = Activator.CreateInstance(Headless.Kind("Contact")!, true)!;
        var prepare = contact.GetType().GetMethod("Patch")!.CreateDelegate<Func<Ape.Posing.HandPatch>>(contact);
        var skin = Patch(0, 0.02f, 0.06f);
        const float Trust = 0.04f;
        float Slow(Vector3 p) {
            var near = skin.Where(s => Vector3.Distance(s.At, p) <= 0.12f).OrderBy(s => Vector3.DistanceSquared(s.At, p)).Take(5).ToList();
            var (at, facing) = (near.Aggregate(Vector3.Zero, (sum, s) => sum + s.At) / near.Count, near.Aggregate(Vector3.Zero, (sum, s) => sum + s.Facing));
            return (p - at).Length() > Trust ? (p - at).Length() : Vector3.Dot(p - at, Vector3.Normalize(facing));
        }
        var random = new Random(4);
        var asked = Enumerable.Range(0, 2000).Select(_ => skin[random.Next(skin.Count)]).Select(s => s.At + new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 0.05f).ToList();
        float Off() {
            var patch = prepare();
            var worst = 0f;
            foreach(var p in asked) worst = MathF.Max(worst, MathF.Abs(patch.Gap(p) - Slow(p)));
            return worst;
        }
        Fill(contact, Hold(0, "Skin"), skin);
        Check("a point's distance from the skin: by all of its points", Off() < 1e-4f, Off());
        Fill(contact, Hold(0, "Skin"), skin.Append((new Vector3(900, 900, 900), Vector3.UnitZ)));
        Check("...the same with a point miles away among them", Off() < 1e-4f, Off());
        Check("nowhere near the skin: off it", prepare().Gap(new Vector3(5, 5, 5)) > Trust);
        Fill(contact, Hold(0, "Skin"), []);
        Check("no skin at all: off it", prepare().Gap(skin[0].At) > Trust);

        var gap = contact.GetType().GetMethod("FingerGap")!.CreateDelegate<FingerGap>(contact);
        var tip = new Vector3(0, 0, -.125f);
        var clear = gap(prepare(), tip);
        Fill(contact, Hold(0, "Skin"), [(tip + Vector3.UnitX * .06f, Vector3.UnitX)]);
        var measured = gap(prepare(), tip);
        Check("six centimetres to a skin point keeps its own rounding when a finger can't reach",
            clear == Vector3.Distance(tip, tip - Vector3.UnitZ * .06f) && measured == .06f && measured != clear, (clear, measured));
    }

    /// <summary>What a hand touches is its own: not the other hand's, not the ghost's, not that of the hold before.</summary>
    private static void OwnSkin() {
        h = Headless.Start();
        var field = Headless.Field(Headless.Kind("HandSolve")!, "Contact")!;
        var all = new[] { "handPoser.handSolves", "ghostPoser.handSolves" }.SelectMany(name => ((Array)h.Get(name)!).Cast<object>()).Select(s => field.GetValue(s)!).ToList();
        Check("each hand has its own skin round it, the ghost's hands too", all.Distinct().Count() == 4 && all.Select(c => Headless.Field(c.GetType(), "points")!.GetValue(c)).Distinct().Count() == 4);
        var one = all[0];
        int Count() => ((List<Vector3>)Headless.Field(one.GetType(), "points")!.GetValue(one)!).Count;
        bool Touching() => (bool)one.GetType().GetProperty("Touching")!.GetValue(one)!;
        void Begin(object hold) => one.GetType().GetMethod("Begin")!.Invoke(one, [hold]);
        var (hold, next) = (Hold(0, "Skin"), Hold(0, "Skin"));
        Fill(one, hold, Patch(0, 0.02f, 0));
        one.GetType().GetMethod("Touch")!.Invoke(one, null);
        var was = Count();
        Begin(hold);
        Check("the same hold in the next frame: touches nothing yet, but knows the skin it was on", was > 100 && Count() == was && !Touching());
        Begin(next);
        Check("another hold: nothing left of the one before", Count() == 0 && !Touching());
    }

    private static void CopiedFingers() {
        var hold = Headless.New("HandHold");
        foreach(var name in new[] { "Curl", "CurlGoal" }) {
            var kept = (float[])Headless.HandValue(hold, name)!;
            kept[4] = 0.75f;
            var copy = hold.GetType().GetMethod("Copy", Headless.Any)!.Invoke(hold, null)!;
            var there = (float[])Headless.HandValue(copy, name)!;
            var same = there.SequenceEqual(kept);
            there[4] = 0;
            Check($"a hand taken into GPose keeps its {name} and can change it there alone", same && kept[4] == 0.75f);
        }
    }

    private static void CopiedDepths() {
        float[] kept = [0.25f, float.NaN, 0, -0.5f, 0.75f];
        var hold = Headless.New("HandHold", ("Spot", Headless.New("HandSpot", ("SeatDepths", kept))));
        var copy = hold.GetType().GetMethod("Copy", Headless.Any)!.Invoke(hold, null)!;
        var spot = Headless.Field(hold.GetType(), "Spot")!.GetValue(copy)!;
        var there = Headless.Field(spot.GetType(), "SeatDepths")!.GetValue(spot) as float[];
        Check("a hand taken into GPose has its own copy of the five palm depths", there != null && there != kept && there.SequenceEqual(kept));
    }

    private static void CopiedCollar() {
        Begin(false);
        var set = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
        int BoneAt(string name) => Array.FindIndex(rig, b => b.Name == name);
        Quaternion Pose(object hand, bool broken = false) {
            Rest();
            Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            h.Call("BoneUpdate");
            h["lastDt"] = h["lastDtReal"] = .05f;
            h["inBoneUpdate"] = true;
            // Without a palm the arm stays as animated, even though its collar was tried.
            if(broken) model[0][BoneAt("j_hito_a_l")] = model[0][BoneAt("j_ko_a_l")];
            set.SetValue(hand, 0);
            h.Call("ghostPoser.PoseGhost", Headless.View(Pointer.Box(ghost, typeof(hkaPose*)), copy: true), people[0].Address, set, new List<nint>(), Headless.New("GhostMesh"), .05f);
            h["inBoneUpdate"] = false;
            var q = model[0][BoneAt("j_sako_l")].Rotation;
            return new(q.X, q.Y, q.Z, q.W);
        }
        object High() => Hold(0, "Belly", ("SurfaceWorld", World(new(.12f, 1.6f, .32f))));
        var hold = High();
        var first = Pose(hold);
        var copy = hold.GetType().GetMethod("Copy", Headless.Any)!.Invoke(hold, null)!;
        var second = Pose(copy);
        var missed = Pose(hold, broken: true);
        var next = High();
        h.Call("handPreview.EaseGhostFrom", next, hold);
        Check("a fresh ghost and a GPose copy each ease from the last collar shown", first != second && Pose(next) == second && Pose(hold) == second);
        h.Setting("ShoulderHelp", 0f);
        var rest = rig[BoneAt("j_sako_l")].Model.Rotation;
        Check("a failed placement or no shoulder help leaves the collar alone", first != missed && missed == new Quaternion(rest.X, rest.Y, rest.Z, rest.W) && Pose(hold) == missed);
    }

    /// <summary>The hand as drawn is longer than at rest. The wrist can't turn far enough, but it can move.</summary>
    private static void PalmContact() {
        Begin(false);
        h.Setting("ElbowBack", 0f);
        int BoneAt(string name) => Array.FindIndex(rig, b => b.Name == name);
        Vector3 Point(int i) { var p = model[0][i].Translation; return new(p.X, p.Y, p.Z); }
        var (upper, fore, hand, middle) = (BoneAt("j_ude_a_l"), BoneAt("j_ude_b_l"), BoneAt("j_te_l"), BoneAt("j_naka_a_l"));
        foreach(var finger in new[] { false, true }) {
            Rest();
            var along = (Point(middle) - Point(hand)) * 1.2f;
            var end = Point(hand) + along;
            ref var knuckle = ref model[0][middle].Translation;
            (knuckle.X, knuckle.Y, knuckle.Z) = (end.X, end.Y, end.Z);
            var palm = Vector3.Normalize(Vector3.Cross(along, Point(BoneAt("j_hito_a_l")) - Point(BoneAt("j_ko_a_l"))));
            var q = model[0][hand].Rotation;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 75 * MathF.PI / 180) * Quaternion.Inverse(new Quaternion(q.X, q.Y, q.Z, q.W));
            var way = Vector3.Transform(along, turn);
            var goal = Point(upper) + .32f * Vector3.UnitX + way * (finger ? 1 : .6f);
            var solve = Solve();
            var set = Headless.Field(solve.GetType(), "Set")!.GetValue(solve)!;
            Headless.Set(set, "Actor", people[0].Address);
            Headless.Set(set, "Body", h.Call("HandBody", people[0].Address));
            Headless.Set(set, "Pose", Pointer.Box(ghost, typeof(hkaPose*)));
            Headless.Set(set, "Touched", new HashSet<int>());
            Headless.Set(set, "BlendFrom", new Dictionary<int, hkQsTransformf>());
            foreach(var (field, value) in new (string, object)[] { ("Hold", Hold(0, "Hand")), ("Upper", upper), ("Fore", fore), ("Hand", hand),
                ("Asked", true), ("Grip", !finger), ("Fingering", finger), ("ChestTurn", new Quaternion(1, 0, 0, 0)),
                ("PalmTarget", goal), ("PalmFace", Vector3.Transform(palm, turn)), ("FingerWay", Vector3.Normalize(way)) }) Headless.Set(solve, field, value);
            var placed = (bool)h.Call("handPoser.SolveArm", solve)!;
            var asked = (float)Headless.Field(solve.GetType(), "Distance")!.GetValue(solve)!;
            var miss = Vector3.Distance(goal, finger ? Point(middle) : Vector3.Lerp(Point(hand), Point(middle), .6f));
            Check($"the {(finger ? "knuckle" : "palm")} reaches its spot, letting go still goes by the first wrist",
                placed && miss < .002f && MathF.Abs(asked - .32f) < 1e-4f && MathF.Abs(Vector3.Distance(Point(upper), Point(hand)) - asked) > .01f, (miss, asked));
        }
    }

    /// <summary>Nothing of a hand being posed lies about in Plugin, or anywhere for everybody.</summary>
    private static void NothingShared() {
        var names = new[] { "tubeOn", "tubeAt", "tubeDir", "tubeRadius", "tubeSlope", "tubeBelow", "tubeAbove", "fingerThickness", "fingerDelta", "wrapHold", "contactOn", "contactAt", "contactNormal", "contact" };
        var left = names.Where(n => Headless.Field(Headless.PluginType, n) != null).ToList();
        Check("no hand's tube, skin or hold in Plugin", left.Count == 0, string.Join(" ", left));
        var shared = new[] { "Tube", "Contact", "HandSolve", "HandSet" }.SelectMany(k => Headless.Kind(k)!.GetFields(Headless.Any)).Where(f => f.IsStatic && !f.IsLiteral).Select(f => f.Name).ToList();
        Check("no static field in what a hand is posed with", shared.Count == 0, string.Join(" ", shared));
    }

    /// <summary>A ghost's hands as they are: on a copy of your pose, and every other time as if you stood somewhere else.</summary>
    private static bool GhostBeside(bool shaft, int frame) {
        var set = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
        set.SetValue(shaft ? Shaft(0, "Penis", new(0.1f, 1, -0.2f)) : Hold(0, "Breasts"), 0);
        set.SetValue(Hold(1, "Hand"), 1);
        var bones = Yours().ToArray();
        var elsewhere = frame % 2 == 0 ? Headless.New("Stance", ("<Actor>k__BackingField", people[0].Address), ("<At>k__BackingField", World(new(0.4f, 0, -0.3f))), ("<Turn>k__BackingField", Quaternion.Identity)) : null;
        fixed(hkQsTransformf* own = bones) {
            var copy = *ghost;
            copy.ModelPose.Data = own;
            h.Call("ghostPoser.PoseGhost", Headless.View(Pointer.Box(&copy, typeof(hkaPose*)), copy: true, elsewhere), people[0].Address, set, new List<nint>(), Headless.New("GhostMesh"), 0.05f);
        }
        return !MemoryMarshal.AsBytes(bones.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(Yours()));
    }

    private static Span<hkQsTransformf> Yours() => new(model[0], rig.Length);

    /// <summary>All that's known of somebody's real hands, to the last field, is the same after a ghost's been worked out.</summary>
    private static void GhostKeepsOff() {
        Begin(false);
        var set = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
        set.SetValue(Shaft(0, "Penis", new(0.1f, 1, -0.2f), ("Stroking", true), ("StrokeSpeed", 60f), ("StrokeAmount", 0.5f)), 0);
        set.SetValue(Hold(1, "Butt"), 1);
        var shared = Headless.PluginType.GetFields(Headless.Any).Where(f => !f.IsStatic && f.FieldType.IsClass).Select(f => f.GetValue(h.Plugin)).Append(h.Plugin)
            .Append(Headless.Field(Headless.Kind("HandPoser")!, "<spares>P")!.GetValue(h.Get("handPoser")))   // (lent for a moment and emptied: whose it was last says nothing)
            .OfType<object>().ToHashSet(ReferenceEqualityComparer.Instance);
        string All(object of) { var said = new System.Text.StringBuilder(); Told(of, new(ReferenceEqualityComparer.Instance), shared, said, 0); return said.ToString(); }
        object?[] Statics(string of) => [.. Headless.Kind(of)!.GetFields(Headless.Any).Where(f => f.IsStatic && !f.IsLiteral).Select(f => f.GetValue(null))];
        string Bytes() => Convert.ToHexString(MemoryMarshal.AsBytes(Yours()));
        var (worked, moved, own, wrong, size) = (true, 0, "", "", 0);
        for(var frame = 1; frame <= 20; frame++) {
            Rest();
            Headless.Dll.GetType("GrabbySlappy.Presence", true)!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            h.Call("BoneUpdate");
            h["lastDt"] = h["lastDtReal"] = 1 / 60f;
            h["inBoneUpdate"] = true;
            string[] Now() => [.. new[] { "handPoser", "skinNow", "placedHands", "strokeFollow.strokeLinks", "crouching", "grips", "dpsSounds", "openHoles", "measuredSpots", "testToy" }.Select(n => All(h.Get(n)!)), All(Statics("MeasuredBodies")), All(set), All(h.Call("HandBody", people[0].Address)!), Bytes()];
            h.Call("handPoser.ApplyHandSet", people[0].Address, set, true, new List<nint>(), false, false, false);
            var (before, ghosts) = (Now(), All(h.Get("ghostPoser")!));
            worked &= GhostBeside(true, frame);
            var after = Now();
            for(var i = 0; i < before.Length; i++) if(before[i] != after[i] && wrong == "") wrong = $"frame {frame}, {i}: {First(before[i], after[i])}";
            if(ghosts != All(h.Get("ghostPoser")!)) moved++;
            size = before[0].Length;
            h["inBoneUpdate"] = false;
        }
        Check("a ghost worked out: nothing of the hands' own is another for it, nor the pose, the holds or what's known of the body", wrong == "", wrong);
        Check("...and it was worked out, and what it keeps of it is its own", worked && moved > 0 && size > 1000 && h.Errors.IsEmpty, $"{worked} {moved} {size} {h.Errors.FirstOrDefault()}");
        static string First(string a, string b) { var i = a.Zip(b).TakeWhile(x => x.First == x.Second).Count(); string Part(string s) => s[Math.Max(0, Math.Min(i, s.Length) - 60)..Math.Min(s.Length, i + 60)]; return $"{Part(a)} -> {Part(b)}"; }
    }
    private static void Told(object? of, HashSet<object> seen, HashSet<object> shared, System.Text.StringBuilder said, int deep) {
        switch(of) {
            case null: said.Append('-'); return;
            case string or Delegate or Type: said.Append(of); return;
            case Pointer p: said.Append((nint)Pointer.Unbox(p)); return;
        }
        var type = of.GetType();
        if(type.IsPrimitive || type.IsEnum || type == typeof(nint)) { said.Append(Convert.ToString(of, CultureInfo.InvariantCulture)); return; }
        if(!type.IsValueType && (deep > 0 && shared.Contains(of) || !seen.Add(of))) { said.Append('~'); return; }
        if(type.Name == "Rig") return;   // (a skeleton's bones, for whoever asks: the same whenever it's asked)
        if(deep > 12 || type.Namespace is { } where && (where.StartsWith("Dalamud") || where.StartsWith("System.Threading") || where.StartsWith("System.Reflection"))) return;
        if(of is Array all) { foreach(var one in all) { Told(one, seen, shared, said, deep + 1); said.Append(','); } return; }
        for(var t = type; t != null && t != typeof(object); t = t.BaseType)
            foreach(var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) {
                if(type.Name == "HandSet" && f.Name is "Touched" or "Starts" or "BlendFrom") continue;   // (lent for the one solve, and whoever comes next has them)
                if(f.Name == "AskedAt") continue;   // (when a body was last asked for, so that it stays measured: by a ghost on it too)
                if(type.Name == "Body" && f.Name == "Subtrees") continue;   // (which bones hang on which: the same whoever asks first)
                said.Append(f.Name).Append('=');
                Told(f.GetValue(of), seen, shared, said, deep + 1);
                said.Append(';');
            }
    }

    /// <summary>A second of it, frame by frame: where the arms are, and what the hands keep of it.</summary>
    private static List<string> Posed(string name, Func<object?[]> hands, Dictionary<string, int> startFrames, bool beside = false) {
        Begin(name.StartsWith(Seen));
        // The hands take turns checking finger contact. Start the replay on the same hand.
        if(beside) h["renderFrame"] = startFrames[name];
        else startFrames.Add(name, (int)h.Get("renderFrame")!);
        var said = new List<string>();
        var set = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
        var two = hands();
        // (the hand that isn't slapping: there from the 9th frame on)
        var later = name == Later + "right" ? 0 : name == Later + "left" ? 1 : -1;
        for(var i = 0; i < 2; i++) if(i != later) set.SetValue(two[i], i);
        var followed = new List<nint>();
        for(var frame = 1; frame <= 45; frame++) {
            Rest();
            if(frame == 9 && later >= 0) set.SetValue(two[later], later);
            Headless.Dll.GetType("GrabbySlappy.Presence", true)!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            h.Call("BoneUpdate");
            h["lastDt"] = h["lastDtReal"] = 1 / 60f;
            h["inBoneUpdate"] = true;
            if(beside) GhostBeside(name.Length % 2 == 0, frame);
            if(name.StartsWith(Ghost)) h.Call("ghostPoser.PoseGhost", Headless.View(Pointer.Box(ghost, typeof(hkaPose*)), copy: true), people[0].Address, set, followed, Headless.New("GhostMesh"), 1 / 60f);
            else h.Call("handPoser.ApplyHandSet", people[0].Address, set, true, followed, false, false, false);
            h["inBoneUpdate"] = false;
            if(frame is not (4 or 15 or 45)) continue;
            Bones(said, frame);
            for(var i = 0; i < 2; i++) {
                if(set.GetValue(i) is not { } hold) { said.Add($"{frame}|hand {i}|none"); continue; }
                foreach(var keeps in Keeps) said.Add($"{frame}|hand {i} {keeps}|{Text(Kept(hold, keeps)!)}");
            }
        }
        if(!h.Errors.IsEmpty) said.Add($"error|{h.Errors.First().ReplaceLineEndings(" ")}");
        return said;
    }
    /// <summary>(The body turns with the slap, and that arm's posed before the other)</summary>
    private const string Later = "the other hand sets off during a slap with the ";
    /// <summary>(What's shown of a grab before it's made: the same way, on a pose of its own - here yours)</summary>
    private const string Ghost = "the ghost";
    private static hkaPose* ghost;
    private static readonly nint noCamera = (nint)Room<byte>(0x100);
    private static readonly string[] Keeps = ["Weight", "Away", "Releasing", "SlapHit", "GripThumb", "GripAround", "GripT", "ElbowTwist", "Pole", "SmoothFace", "SmoothFingers", "IntendedPalm", "TargetWorld", "FingerDepth"];

    private static object? Kept(object hold, string what) => what switch {
        "GripThumb" => Turning(hold).Thumb, "GripAround" => Turning(hold).Around, _ => Headless.HandValue(hold, what)
    };

    private static string Text(params float[] all) => string.Join(",", all.Select(v => MathF.Round(v, 5).ToString("0.#####", CultureInfo.InvariantCulture)));
    private static string Text(object of) => of switch { float f => Text([f]), Vector3 v => Text(v.X, v.Y, v.Z), _ => Convert.ToString(of, CultureInfo.InvariantCulture)! };
    private static bool Same(string a, string b) {
        if(a == b) return true;
        var (one, other) = (a.Split('|', ','), b.Split('|', ','));
        bool Near(int from, int to, float sign) => one[from..to].Zip(other[from..to]).All(p => p.First == p.Second || float.TryParse(p.First, CultureInfo.InvariantCulture, out var x) && float.TryParse(p.Second, CultureInfo.InvariantCulture, out var y) && MathF.Abs(x - sign * y) <= 2e-4f);
        // (a bone's turn, its last four numbers: the same with all of them the other way round)
        return one.Length == other.Length && (Near(0, one.Length, 1) || one.Length == 9 && a.Count(c => c == '|') == 3 && Near(0, 5, 1) && Near(5, 9, -1));
    }

    private static int Zone(string kind) => Array.FindIndex(((IEnumerable)Headless.Field(Headless.Dll.GetType("GrabbySlappy.ZoneDef", true)!, "All")!.GetValue(null)!).Cast<object>().ToArray(),
        z => (Headless.Field(z.GetType(), "Kind") is { } f ? f.GetValue(z) : z.GetType().GetProperty("Kind")!.GetValue(z))!.ToString() == kind);

    // ---- the two of them, half a metre apart, facing each other

    private readonly record struct Bone(string Name, int Parent, hkQsTransformf Local, hkQsTransformf Model);
    private static Bone[] rig = [];
    private static readonly IPlayerCharacter[] people = new IPlayerCharacter[2];
    private static readonly hkQsTransformf*[] model = new hkQsTransformf*[2];
    private static readonly Vector3 MyPlace = new(12, 3, -7);
    private static readonly Quaternion MyTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f);

    private static Vector3 World(Vector3 mine) => MyPlace + Vector3.Transform(mine, MyTurn);
    private static Vector3 Way(Vector3 mine) => Vector3.Transform(Vector3.Normalize(mine), MyTurn);

    [UnmanagedCallersOnly] private static hkQsTransformf* ModelBone(hkaPose* pose, int bone, int propagate) => pose->ModelPose.Data + bone;
    [UnmanagedCallersOnly] private static nint ModelBones(hkaPose* pose) => (nint)(&pose->ModelPose);
    [UnmanagedCallersOnly] private static uint IsCharacter(nint one) => (uint)SceneObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static uint IsHuman(nint one) => (uint)CharacterBase.ModelType.Human;

    /// <param name="fingers">The rig ends at the knuckles: with the rest of the fingers and a thumb, made up.</param>
    private static void Around(bool fingers = false) {
        var lines = File.ReadLines(Path.Combine(Headless.Meta("Here"), "..", "ArmReach", "rig.txt")).Where(l => l.StartsWith("bone|")).Select(l => l.Split('|')).ToList();
        var order = lines.Select(l => int.Parse(l[1])).ToList();
        rig = lines.Select(l => new Bone(l[2], order.IndexOf(int.Parse(l[3])), At(l[4], l[5]), At(l[6], l[7]))).ToArray();
        if(fingers) {
            var all = rig.ToList();
            void On(string name, string parent, float x, float y, float z) {
                var from = all.FindIndex(b => b.Name == parent);
                var (at, turn) = (all[from].Model.Translation, all[from].Model.Rotation);
                var there = new Vector3(at.X, at.Y, at.Z) + Vector3.Transform(new(x, y, z), new Quaternion(turn.X, turn.Y, turn.Z, turn.W));
                var (local, now) = (all[from].Local, all[from].Model);
                (local.Translation.X, local.Translation.Y, local.Translation.Z) = (x, y, z);
                (local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W) = (0, 0, 0, 1);
                (now.Translation.X, now.Translation.Y, now.Translation.Z) = (there.X, there.Y, there.Z);
                all.Add(new(name, from, local, now));
            }
            foreach(var s in new[] { "l", "r" }) {
                On($"j_kusu_a_{s}", $"j_te_{s}", 0.075f, 0.012f, 0.002f * (s == "l" ? 1 : -1));
                On($"j_oya_a_{s}", $"j_te_{s}", 0.022f, -0.022f, 0.008f * (s == "l" ? 1 : -1));
                foreach(var finger in new[] { "hito", "naka", "kusu", "ko", "oya" }) {
                    On($"j_{finger}_b_{s}", $"j_{finger}_a_{s}", 0.032f, 0, 0);
                    On($"iv_{finger}_c_{s}", $"j_{finger}_b_{s}", 0.022f, 0, 0);
                }
            }
            rig = all.ToArray();
        }
        people[0] = Headless.Someone("Testa Probe", 0, MyPlace);
        // (of two as tall as each other the one at the lower address leads a held hand: always you)
        do people[1] = Headless.Someone("Testb Probe", 1, World(new(0, 0, 0.5f))); while(people[1].Address < people[0].Address);
        foreach(var one in people) ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)one.Address)->Mode = FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.Normal;
        Draw(0, MyPlace, MyTurn);
        Draw(1, World(new(0, 0, 0.5f)), MyTurn * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI));
    }

    private static hkQsTransformf At(string at, string turn) {
        var (a, q) = (at.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray(), turn.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray());
        hkQsTransformf t = default;
        (t.Translation.X, t.Translation.Y, t.Translation.Z) = (a[0], a[1], a[2]);
        (t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) = (q[0], q[1], q[2], q[3]);
        (t.Scale.X, t.Scale.Y, t.Scale.Z) = (1, 1, 1);
        return t;
    }

    /// <summary>The game poses both of them anew.</summary>
    private static void Rest() { for(var who = 0; who < 2; who++) for(var b = 0; b < rig.Length; b++) model[who][b] = rig[b].Model; }

    private static T* Room<T>(int count = 1) where T : unmanaged {
        var size = (nuint)(sizeof(T) * count);
        var at = (T*)NativeMemory.AlignedAlloc(size, 16);
        NativeMemory.Clear(at, size);
        return at;
    }

    private static void Draw(int who, Vector3 at, Quaternion turn) {
        var (skeleton, pose, bones, parents) = (Boxed<hkaSkeleton>(), Boxed<hkaPose>(), Boxed<hkaBone>(rig.Length), Boxed<short>(rig.Length));
        var (locals, rests) = (Boxed<hkQsTransformf>(rig.Length), Boxed<hkQsTransformf>(rig.Length));
        var models = Room<hkQsTransformf>(rig.Length);
        model[who] = models;
        for(var i = 0; i < rig.Length; i++) {
            var name = Encoding.UTF8.GetBytes(rig[i].Name + "\0");
            var to = Room<byte>(name.Length);   // (its lowest bit's a flag)
            name.CopyTo(new Span<byte>(to, name.Length));
            *(byte**)&((hkaBone*)bones)[i].Name = to;
            ((short*)parents)[i] = (short)rig[i].Parent;
            ((hkQsTransformf*)locals)[i] = ((hkQsTransformf*)rests)[i] = rig[i].Local;
        }
        var s = (hkaSkeleton*)skeleton;
        s->Bones.Data = (hkaBone*)bones;
        s->ReferencePose.Data = (hkQsTransformf*)rests;
        s->ParentIndices.Data = (short*)parents;
        s->Bones.Length = s->ReferencePose.Length = s->ParentIndices.Length = rig.Length;
        var p = (hkaPose*)pose;
        p->ModelPose.Data = models;
        p->LocalPose.Data = (hkQsTransformf*)locals;
        p->ModelPose.Length = p->LocalPose.Length = rig.Length;
        if(who == 0) ghost = p;
        p->Skeleton = s;
        p->ModelInSync = 1;

        // (a whole Human: their race and body are read past the end of a CharacterBase, and what lies there made a Lalafell of somebody now and then)
        var draw = (CharacterBase*)Room<Human>();
        var table = (SceneObject.ObjectVirtualTable*)Room<CharacterBase.CharacterBaseVirtualTable>();
        *(nint*)&table->GetObjectType = (nint)(delegate* unmanaged<nint, uint>)&IsCharacter;
        *(nint*)&((CharacterBase.CharacterBaseVirtualTable*)table)->GetModelType = (nint)(delegate* unmanaged<nint, uint>)&IsHuman;
        ((SceneObject*)draw)->VirtualTable = table;
        var part = Room<PartialSkeleton>();
        part->HavokPoses[0] = (ulong)p;
        var drawn = draw->Skeleton = Room<Skeleton>();
        drawn->PartialSkeletons = part;
        drawn->PartialSkeletonCount = 1;
        drawn->Transform.Position = at;
        drawn->Transform.Rotation = turn;
        drawn->Transform.Scale = Vector3.One;
        ((GameObject*)people[who].Address)->DrawObject = (SceneDraw*)draw;
    }
    /// <summary>(A tuple holds no pointers)</summary>
    private static nint Boxed<T>(int count = 1) where T : unmanaged => (nint)Room<T>(count);
}
