using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using RenderSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using PartialSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.PartialSkeleton;

namespace GrabbySlappy.Tests;

/// <summary>A prop taken in hand, its model there a moment later: what's worked out in those frames. No game.
/// dotnet run --project tests/PropTake                    the checks
/// ... -- times [a built GrabbySlappy.dll, its folder whole]  every take's slow frames, and what was compiled in them: for two builds side by side.</summary>
internal static unsafe class Program {
    private static readonly Vector3 Stood = new(100, 5, 80);
    private static Headless h = null!;
    private static nint me;
    private static int frame = 100, failed;

    private static int Main(string[] args) {
        var times = args.Length > 0 && args[0] == "times";
        Headless.Load(times && args.Length > 1 ? args[1] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(times, args.Length > 0 && args[0] == "smoke");   // (Dalamud's types are there only from here on)
    }

    private static void Check(bool right, string what) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}");
        if(!right) failed++;
    }

    private static int Run(bool times, bool smoke) {
        Start();
        if(!times) Smoke.Look(h, me, smoke, Check);
        if(smoke) return 0;
        if(!times) { h.Call("RpTrack", me, false); Colour.Look(h, me, Model, Check); }
        if(!times) { Bones(); Rolls(); Warmed(); }
        Takes(times);
        if(times) return 0;
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static MethodInfo Method(string name) => Headless.PluginType.GetMethods(Headless.Any).Single(m => m.Name == name);
    private static object? Of(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on);
    private static IDictionary Arms => (IDictionary)h.Get("rpArms")!;
    private static object? Arm(int side) => Arms[Activator.CreateInstance(typeof(ValueTuple<nint, int>), me, side)!];

    private static T* Room<T>(int count) where T : unmanaged { var at = (T*)NativeMemory.AlignedAlloc((nuint)(sizeof(T) * count), 16); NativeMemory.Clear(at, (nuint)(sizeof(T) * count)); return at; }
    [UnmanagedCallersOnly] private static nint Zero(nint _) => 0;
    [UnmanagedCallersOnly] private static ObjectType IsCharacter(nint _) => ObjectType.CharacterBase;

    /// <summary>A prop's model: 22 bones of a minion's, then so many of ours.</summary>
    private static nint Model(int ours) {
        const int its = 22;
        var n = its + ours;
        var rig = Room<hkaSkeleton>(1);
        var pose = Room<hkaPose>(1);
        var named = Room<hkaBone>(n);
        var parents = Room<short>(n);
        hkQsTransformf* rest = Room<hkQsTransformf>(n), model = Room<hkQsTransformf>(n), local = Room<hkQsTransformf>(n);
        for(var i = 0; i < n; i++) {
            var name = Encoding.UTF8.GetBytes((i < its ? $"j_tail_{i}" : $"j_leash_{i - its:00}") + "\0");
            var text = Room<byte>(name.Length);
            name.CopyTo(new Span<byte>(text, name.Length));
            *(nint*)&named[i].Name = (nint)text;
            parents[i] = (short)(i < its ? i - 1 : 0);
            rest[i].Translation.X = .01f * i;
            rest[i].Rotation.W = rest[i].Scale.X = rest[i].Scale.Y = rest[i].Scale.Z = 1;
        }
        rig->Bones.Data = named; rig->Bones.Length = n;
        rig->ReferencePose.Data = rest; rig->ReferencePose.Length = n;
        rig->ParentIndices.Data = parents; rig->ParentIndices.Length = n;
        pose->ModelPose.Data = model; pose->ModelPose.Length = n;
        pose->LocalPose.Data = local; pose->LocalPose.Length = n;
        pose->Skeleton = rig;
        pose->ModelInSync = 1;
        var skeleton = Room<RenderSkeleton>(1);
        var partial = Room<PartialSkeleton>(1);
        skeleton->PartialSkeletons = partial;
        skeleton->PartialSkeletonCount = 1;
        partial->HavokPoses[0] = (ulong)pose;
        var drawn = Room<CharacterBase>(1);
        var calls = Room<nint>(256);
        for(var i = 0; i < 256; i++) calls[i] = (nint)(delegate* unmanaged<nint, nint>)&Zero;
        *(nint*)&((CharacterBase.CharacterBaseVirtualTable*)calls)->GetObjectType = (nint)(delegate* unmanaged<nint, ObjectType>)&IsCharacter;
        *(nint**)drawn = calls;
        drawn->Skeleton = skeleton;
        return (nint)drawn;
    }

    private static Assembly With(string name) => System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(Headless.Dll)!.LoadFromAssemblyName(new AssemblyName(name));

    /// <summary>A model's bones found by name: which they are, and what's made to find them.</summary>
    private static void Bones() {
        const int its = 22;
        var know = Method("RpKnowBones");
        var item = RuntimeHelpers.GetUninitializedObject(Headless.PluginType.GetNestedType("RpItem", Headless.Any)!);
        (bool Known, long Kb) Know(nint model, int count) {
            var pose = Pointer.Box(PoseOf(model), typeof(hkaPose*));
            var before = GC.GetAllocatedBytesForCurrentThread();
            var known = (bool)know.Invoke(null, [item, pose, count])!;
            return (known, (GC.GetAllocatedBytesForCurrentThread() - before) / 1024);
        }
        bool Right(int count) {
            var (bones, rest) = ((int[])Of(item, "Bones")!, (Array)Of(item, "Rest")!);
            return bones.Length == count && rest.Length == count && Enumerable.Range(0, count).All(i => bones[i] == its + i && MathF.Abs(((Vector3)Of(rest.GetValue(i)!, "Offset")!).X - .01f * (its + i)) < 1e-6f);
        }
        Headless.Set(item, "Bones", Array.Empty<int>());
        Headless.Set(item, "Rest", Array.CreateInstance(Headless.Dll.GetType("SlappyProps.Part")!, 0));
        nint one = Model(248), other = Model(248), small = Model(16), short_ = Model(10);
        var first = Know(one, 248);
        Check(first.Known && Right(248), "a drink's 248 bones are found, each by its own number, where they are at rest");
        Check(first.Kb < 100, $"...without a name made for every bone gone past, for every bone looked for ({first.Kb} KB made; it was 1.7 MB)");
        // (one taking over from another: both are placed for a frame or two, by turns)
        long most = 0;
        var right = Know(other, 248).Known;
        for(var i = 0; i < 4; i++) { var (known, kb) = Know(i % 2 == 0 ? one : other, 248); right &= known && Right(248); most = Math.Max(most, kb); }
        Check(right && most < 40, $"two models by turns, as one takes over from the other: right each time, no names made again ({most} KB at most)");
        Check(Know(small, 16).Known && Right(16), "one with sixteen is known too");
        Check(!Know(short_, 16).Known && ((int[])Of(item, "Bones")!).Length == 0, "one that hasn't got them all isn't");
    }

    /// <summary>Which way round a hand has something: no search cut short comes to another answer.</summary>
    private static void Rolls() {
        var (roll, grip, hand) = (Method("RpRollFor"), Headless.Kind("PlacedHands")!.GetMethod("GripOf", Headless.Any)!, Headless.Dll.GetType("GrabbySlappy.RpGripped", true)!);
        var place = Headless.Dll.GetType("GrabbySlappy.HandPlace")!;
        place.GetMethod("Load", Headless.Any)!.Invoke(null, null);
        var shoulder = (Vector3)(Headless.Field(place, "Shoulder")!.GetValue(null))!;
        var arms = Headless.Dll.GetTypes().Single(t => t.Name == "HandPlaceArm");
        var (attempt, holds) = (arms.GetMethod("Try", Headless.Any)!, hand.GetMethod("Hand", Headless.Any)!);
        var how = Activator.CreateInstance(Headless.Dll.GetType("GrabbySlappy.RpHow", true)!);
        var step = 10 * MathF.PI / 180;
        var random = new Random(5);
        Vector3 Any() => Vector3.Normalize(new Vector3(random.NextSingle() - .5f, random.NextSingle() - .5f, random.NextSingle() - .5f));
        int same = 0, turned = 0;
        const int many = 300;
        for(var i = 0; i < many; i++) {
            Vector3 along = Any(), across = Vector3.Normalize(Vector3.Cross(along, Any())), spot = new Vector3(random.NextSingle() * .6f - .3f, random.NextSingle() * .6f - .4f, .15f + random.NextSingle() * .3f), axis = Any(), side = Any();
            var hold = Activator.CreateInstance(hand, how, null, new Vector3(.8f, .2f, 0), along, across)!;
            var arm = Activator.CreateInstance(arms, true)!;
            var from = i % 3 == 0 ? random.NextSingle() * 6 - 3 : 0;
            var all = i % 2 == 0;
            float Cost(float r) {
                var way = (ITuple)holds.Invoke(hold, [spot, axis, Vector3.Transform(side, Quaternion.CreateFromAxisAngle(axis, r)), .09f])!;
                return (float)attempt.Invoke(arm, [grip.Invoke(null, [shoulder + (Vector3)way[0]!, way[1], way[2]]), way[1], way[2], 1e30f])!;
            }
            var (best, least) = (from, Cost(from));
            if(all) for(var k = -5; k <= 6; k++) { var r = k * MathF.PI / 6; var c = Cost(r); if(c < least * .75f - 1) (least, best) = (c, r); }
            for(var way = -1; way <= 1; way += 2) if(Cost(best + way * step) < least - .15f) { best += way * step; break; }
            if((float)roll.Invoke(null, [arm, hold, spot, axis, side, .09f, 1f, from, all])! == best) same++;
            if(best != from) turned++;
        }
        Check(same == many && turned > many / 4, $"which way round the hand has it: the same as with every way worked out to its end, {many} holds, {turned} of them turned");
    }

    /// <summary>What's compiled ahead: generic types made with nothing but plain numbers and addresses as well (no assembly has those of ours compiled).</summary>
    private static void Warmed() {
        var ahead = (List<(MethodBase Method, RuntimeTypeHandle[]? With)>)Headless.Dll.GetType("GrabbySlappy.WarmList")!.GetMethod("WarmMethods", Headless.Any)!.Invoke(null, [Headless.Dll])!;
        var plain = ahead.Count(m => m.Method.DeclaringType == typeof(Dictionary<nint, float>) && m.With != null);
        Check(plain > 10, $"a table of numbers by address is compiled ahead, what it calls of its own too ({plain} methods)");
    }
    private static hkaPose* PoseOf(nint model) => (hkaPose*)((CharacterBase*)model)->Skeleton->PartialSkeletons[0].HavokPoses[0];

    private static void Start() {
        h = Headless.Start();
        // (the game's camera: what it's asked for is where that's kept)
        var place = (nint*)NativeMemory.AllocZeroed(16);
        *place = (nint)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
        var camera = (Camera*)NativeMemory.AllocZeroed((nuint)sizeof(Camera));
        CameraManager.Instance()->Cameras[0] = camera;
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position = Stood + new Vector3(0, 2.2f, -3.5f);
        var who = Headless.Someone("Testa Probe", 0, Stood);
        me = who.Address;
        Headless.Around(who);
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        Body.Give(me, Stood);
        using(var zip = ZipFile.OpenRead(Path.Combine(Path.GetDirectoryName(Headless.Dll.Location)!, "GrabbySlappy.RpProps.zip"))) zip.GetEntry("catalog.json")!.ExtractToFile(Path.Combine(h.Folder, "catalog.json"), true);
        Headless.Set(h.Its("propPack"), "rigs", Headless.Dll.GetType("SlappyProps.PropRig")!.GetMethod("Load", Headless.Any)!.Invoke(null, [Path.Combine(h.Folder, "catalog.json")]));

    }

    private static void Takes(bool times) {
        // (as in the game: our own code's compiled by then)
        var ours = Headless.Dll.GetType("GrabbySlappy.WarmList")!.GetMethod("WarmMethods", Headless.Any)!;
        foreach(var dll in new[] { Headless.Dll, With("Ape.Game"), With("Ape"), typeof(Program).Assembly })
            foreach(var (method, with) in (List<(MethodBase, RuntimeTypeHandle[]?)>)ours.Invoke(null, [dll])!)
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle, with); } catch(Exception) { }
        Headless.Dll.GetType("GrabbySlappy.HandPlace")!.GetMethod("Load", Headless.Any)!.Invoke(null, null);

        var pose = Headless.PluginType.GetMethod("PoseRpProps", Headless.Any)!.CreateDelegate<Action>(h.Plugin);
        var hands = Headless.PluginType.GetMethod("RecordRpHands", Headless.Any)!.CreateDelegate<Action>(h.Plugin);
        var heads = Headless.PluginType.GetMethod("RecordRpHeads", Headless.Any)!.CreateDelegate<Action>(h.Plugin);
        var loose = (IDictionary)Of(h.Get("looseModels")!, "loose")!;
        (double Ms, double Jit, long Methods, long Kb) Frame() {
            h["renderFrame"] = ++frame; h["lastDt"] = 1 / 60f;
            Body.Stand();
            ((IDictionary)h.Get("handsPosedNow")!).Clear();
            var (jit, methods, bytes) = (JitInfo.GetCompilationTime(true), JitInfo.GetCompiledMethodCount(true), GC.GetAllocatedBytesForCurrentThread());
            var w = Stopwatch.StartNew();
            pose();
            var ms = w.Elapsed.TotalMilliseconds;
            var got = (ms, (JitInfo.GetCompilationTime(true) - jit).TotalMilliseconds, JitInfo.GetCompiledMethodCount(true) - methods, (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024);
            heads(); hands();
            return got;
        }
        Frame();
        object? was = null;
        long most = 0;
        var (held, shown) = (0, 0);
        var types = new[] { "rp_highball", "rp_cup", "rp_mug", "rp_lolly", "rp_cup", "rp_mug", "rp_lolly", "rp_highball", "rp_mug", "rp_cigarette", "rp_lolly", "rp_lighter", "rp_lolly" };
        foreach(var type in types) {
            var takes = Headless.PluginType.GetMethods(Headless.Any).Single(m => m.Name == "RpEquip");
            object?[] a = [me, 0, type, 1f, null, .. takes.GetParameters().Skip(5).Select(p => p.DefaultValue)];
            var w = Stopwatch.StartNew();
            var item = takes.Invoke(h.Plugin, a) ?? throw new InvalidOperationException($"{type} couldn't be taken: {a[4]}");
            var equip = w.Elapsed.TotalMilliseconds;
            var key = Activator.CreateInstance(typeof(ValueTuple<nint, nint>), me, Of(item, "Slot"))!;
            object? now = null;
            loose.Remove(key);
            var slow = new List<string>();
            var all = new List<double>();
            for(var i = 0; i < 90; i++) {
                if(i == 12) {
                    var many = Of(Of(item, "P")!, "Rig")!;
                    now = Headless.New("LooseModels+LooseModel", ("Model", Model((string)Of(many, "Kind")! == "drink" ? 248 : 16)), ("Look", type));
                    loose[key] = Headless.New("LooseModels+Loose", ("Look", type), ("Now", now), ("Before", was));
                }
                if(i == 14) Headless.Set(loose[key]!, "Before", null);
                var (ms, jit, methods, kb) = Frame();
                most = Math.Max(most, kb);
                all.Add(ms);
                if(ms > 1) slow.Add($"{i}:{ms:0.0}(jit {jit:0.0}/{methods}, {kb} KB, w{(Arm(0) is { } arm ? (float)Of(arm, "Weight")! : -1):0.00})");
                Thread.Sleep(times ? 8 : 2);   // (a hold is worked out beside the frames)
            }
            was = now;
            if(Arm(0) is { } taking && (float)Of(taking, "Weight")! > .9f) held++;
            if(((int[])Of(item, "Bones")!).Length > 0) shown++;
            if(times) Console.WriteLine($"{type,-13} {a[4]} equip {equip:0.0} worst {all.Max():0.0} median {all.Order().ElementAt(45):0.00}  slow {string.Join(" ", slow)}");
        }
        if(times) return;
        Check(held == types.Length && shown == types.Length, $"{types.Length} things taken one after another: in the hand each time, its model where it is");
        Check(most < 200, $"...and no frame of it makes much ({most} KB at most; a cup's model coming was 3.4 MB)");
        foreach(var e in h.Errors.Where(e => e.Contains("props]"))) Check(false, e[..Math.Min(e.Length, 1500)]);
    }
}
