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
// ApplyHandSet was cut into its parts. No skins here: holds on a clicked spot of the skin, and the arms worked out on one, aren't in it.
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
        Around();
        var now = Cases().Select(c => (c.Name, Lines: Posed(c.Name, c.Hands))).ToList();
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
            Check($"as before the cut: {name}", wrong == null, wrong);
        }
        Check("...and none is missing", kept.Keys.All(k => now.Any(n => n.Name == k)));
        Check("they aren't all the same", now.Select(n => string.Join("\n", n.Lines)).Distinct().Count() > now.Count * 9 / 10);
        if(Headless.Kind("HandSolve") != null) { Emptied(); Order(); }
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
        var last = Headless.PluginType.GetMethod("LeftLast", Headless.Any)!;
        bool LeftLast(int turns, object? left, object? right) {
            var one = Activator.CreateInstance(set, true)!;
            var hands = Array.CreateInstance(Headless.Kind("HandHold")!, 2);
            hands.SetValue(left, 0);
            hands.SetValue(right, 1);
            (Headless.Field(set, "Actor")!).SetValue(one, people[0].Address);
            Headless.Field(set, "Hands")!.SetValue(one, hands);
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

    /// <summary>A second of it, frame by frame: where the arms are, and what the hands keep of it.</summary>
    private static List<string> Posed(string name, Func<object?[]> hands) {
        h = Headless.Start();
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone);
        Headless.Asked(typeof(hkaPose), "GetSyncedPoseModelSpace", (nint)(delegate* unmanaged<hkaPose*, nint>)&ModelBones);
        Headless.Asked(typeof(CameraManager), "Instance", noCamera);
        Headless.Answer("IGameGui.WorldToScreen", args => { args[1] = Vector2.Zero; return false; });
        Headless.Around(people);
        h.Setting("Enabled", true);
        h.Errors.Clear();   // (what it doesn't find without a game)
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
            if(name.StartsWith(Ghost)) h.Call("ApplyHandSet", people[0].Address, set, true, followed, false, false, Pointer.Box(ghost, typeof(hkaPose*)), Headless.New("GhostMesh"), 1 / 60f);
            else h.Call("ApplyHandSet", people[0].Address, set, true, followed, false, false);
            h["inBoneUpdate"] = false;
            if(frame is not (4 or 15 or 45)) continue;
            for(var b = 0; b < rig.Length; b++) {
                var (now, rest) = (model[0][b], rig[b].Model);
                if(MemoryMarshal.AsBytes(new Span<hkQsTransformf>(ref now)).SequenceEqual(MemoryMarshal.AsBytes(new Span<hkQsTransformf>(ref rest)))) continue;
                said.Add($"{frame}|{rig[b].Name}|{Text(now.Translation.X, now.Translation.Y, now.Translation.Z)}|{Text(now.Rotation.X, now.Rotation.Y, now.Rotation.Z, now.Rotation.W)}");
            }
            for(var i = 0; i < 2; i++) {
                if(set.GetValue(i) is not { } hold) { said.Add($"{frame}|hand {i}|none"); continue; }
                foreach(var keeps in Keeps) said.Add($"{frame}|hand {i} {keeps}|{Text(Headless.Field(hold.GetType(), keeps)!.GetValue(hold)!)}");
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

    private static string Text(params float[] all) => string.Join(",", all.Select(v => MathF.Round(v, 5).ToString("0.#####", CultureInfo.InvariantCulture)));
    private static string Text(object of) => of switch { float f => Text([f]), Vector3 v => Text(v.X, v.Y, v.Z), _ => Convert.ToString(of, CultureInfo.InvariantCulture)! };
    private static bool Same(string a, string b) {
        if(a == b) return true;
        var (one, other) = (a.Split('|', ','), b.Split('|', ','));
        return one.Length == other.Length && one.Zip(other).All(p => p.First == p.Second || float.TryParse(p.First, CultureInfo.InvariantCulture, out var x) && float.TryParse(p.Second, CultureInfo.InvariantCulture, out var y) && MathF.Abs(x - y) <= 2e-4f);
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

    private static void Around() {
        var lines = File.ReadLines(Path.Combine(Headless.Meta("Here"), "..", "ArmReach", "rig.txt")).Where(l => l.StartsWith("bone|")).Select(l => l.Split('|')).ToList();
        var order = lines.Select(l => int.Parse(l[1])).ToList();
        rig = lines.Select(l => new Bone(l[2], order.IndexOf(int.Parse(l[3])), At(l[4], l[5]), At(l[6], l[7]))).ToArray();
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
