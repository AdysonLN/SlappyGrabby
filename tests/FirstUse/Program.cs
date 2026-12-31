using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace GrabbySlappy.Tests;

// The first save, phone and look put on an actor after a load: what they need is made ready by the warm-up (source/Warm.cs), not by them.
// Methods compiled are counted, not time: the times are only told.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static class Program {
    private static int failed;

    private static void Check(string what, bool right, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        FirstSave();   // (first: whatever is made into text before it would have it ready too)
        FirstSyncFile();
        FirstPhone();
        FirstLook();
        WarmQueue();
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }

    // Both forms of generic metadata must survive the scan, including private collection helpers.
    private static void WarmQueue() {
        var warm = Headless.Dll.GetType("GrabbySlappy.WarmList")!.GetMethod("WarmMethods", Headless.Any)!;
        var methods = (List<(MethodBase Method, RuntimeTypeHandle[]? With)>)warm.Invoke(null, new object[] { typeof(Program).Assembly })!;
        Check("warm-up includes constructors", methods.Exists(m => m.Method is ConstructorInfo && m.Method.DeclaringType == typeof(QueueExample)));
        Check("warm-up includes a closed generic call", methods.Exists(m => m.Method.Name == nameof(Array.Empty) &&
            m.Method.DeclaringType == typeof(Array) && m.With is [var t] && t.Equals(typeof(decimal).TypeHandle)));
        Check("warm-up includes collection calls and private helpers", methods.Exists(m => m.Method.DeclaringType == typeof(List<decimal>) &&
            m.Method.Name == nameof(List<decimal>.Add)) && methods.Exists(m => m.Method.DeclaringType == typeof(List<decimal>) && !m.Method.IsPublic));
        bool DictionaryMethod(string name) => methods.Exists(m => m.Method.DeclaringType == typeof(Dictionary<int, decimal>) && m.Method.Name == name);
        Check("warm-up keeps dictionary lookup, insertion and growth", DictionaryMethod("FindValue") && DictionaryMethod("TryInsert") && DictionaryMethod("Resize"));
        Check("warm-up skips unused dictionary bulk copies", !DictionaryMethod("AddRange") && !DictionaryMethod("CopyEntries"));
        Check("warm-up keeps directly referenced collection constructors", methods.Exists(m => m.Method.DeclaringType == typeof(Dictionary<int, decimal>) &&
            m.Method is ConstructorInfo && m.Method.GetParameters().Length == 0));
        bool KeyMethod(string name, Type? argument = null) => methods.Exists(m => m.Method.DeclaringType == typeof(QueueKey) &&
            m.Method.Name == name && (argument == null || m.Method.GetParameters()[0].ParameterType == argument));
        Check("warm-up keeps typed record equality and hashing", KeyMethod("Equals", typeof(QueueKey)) && KeyMethod("GetHashCode"));
        Check("warm-up leaves generated record wrappers for first use", !KeyMethod("Equals", typeof(object)) &&
            !KeyMethod("op_Equality") && !KeyMethod("op_Inequality"));
        var ape = Assembly.Load("Ape");
        var body = (List<(MethodBase Method, RuntimeTypeHandle[]? With)>)warm.Invoke(null, [ape])!;
        Check("warm-up keeps the pose ready", body.Exists(m => m.Method.DeclaringType == ape.GetType("Ape.BodyPose")));
        Check("warm-up includes the first ghost wrist pose", body.Exists(m =>
            m.Method.DeclaringType == ape.GetType("Ape.ArmPose") && m.Method.Name == "Wrist"));
        Check("warm-up leaves surface construction and arm searches for demand", !body.Exists(m =>
            m.Method.DeclaringType?.Name is "PointLayout" or "PointSurface" or "ArmSlide" or "ArmPath"));
        var plugin = (List<(MethodBase Method, RuntimeTypeHandle[]? With)>)warm.Invoke(null, [Headless.Dll])!;
        foreach(var name in new[] { "HandPreview", "HandPoser", "Shafts", "PropHands" })
            Check($"warm-up includes private frame helpers on {name}", plugin.Exists(m => m.Method.DeclaringType?.Name == name &&
                m.Method is MethodInfo && m.Method.IsPrivate && !m.Method.IsStatic && !m.Method.IsSpecialName && !m.Method.Name.StartsWith('<')));
        foreach(var name in new[] { "ArmPlacer", "HandShapes", "LimpLimb", "ArmGuide", "HandShapes+RimSearch", "JumpEase" })
            Check($"warm-up includes frame posing on {name}", body.Exists(m => m.Method.DeclaringType == ape.GetType("Ape.Posing." + name)));
        var beforeFrame = new List<(MethodBase Method, RuntimeTypeHandle[]? With)>();
        Headless.Start().Call("warmUp.WarmMeasuring", beforeFrame);
        Check("frame posing is in the main batch before the bone hook starts", beforeFrame.Exists(m =>
            m.Method.DeclaringType == ape.GetType("Ape.Posing.ArmGuide")));
        var options = Headless.Kind("OptionsWindow")!;
        var helpers = plugin.FindAll(m => m.Method.DeclaringType == options && m.Method.IsPrivate && m.Method is not ConstructorInfo);
        Check("warm-up leaves private options helpers for opening the window", helpers.Count == 0,
            string.Join(", ", helpers.ConvertAll(m => m.Method.Name)));
    }

    private readonly record struct QueueKey(int Value);

    private sealed class QueueExample {
        private readonly List<decimal> values = new(Array.Empty<decimal>());
        public QueueExample() => values.Add(1m);
        public Dictionary<int, decimal> Index() => new() { [0] = values[0] };
    }

    /// <summary>How much of it was compiled on this thread, and how long it all took.</summary>
    private static (long Methods, double Compiling, double Ms) Cost(Action what) {
        var (methods, compiling, from) = (JitInfo.GetCompiledMethodCount(true), JitInfo.GetCompilationTime(true), Stopwatch.GetTimestamp());
        what();
        return (JitInfo.GetCompiledMethodCount(true) - methods, (JitInfo.GetCompilationTime(true) - compiling).TotalMilliseconds, Stopwatch.GetElapsedTime(from).TotalMilliseconds);
    }

    private static void Beside(Action what) {
        var thread = new Thread(() => what());
        thread.Start();
        thread.Join();
    }

    private static void FirstSave() {
        var file = Path.Combine(Path.GetTempPath(), $"slappy-first-use-{Environment.ProcessId}.json");
        // (with one of what new settings have none of: their types are only met in somebody's own)
        File.WriteAllText(file, "{\"Version\":51,\"AutoPairPrefs\":[{}],\"SyncPairs\":[{}],\"DpsPresets\":[{}],\"CharacterSyncs\":{\"1\":{\"Pairs\":[{}]}}}");
        try {
            var type = Headless.Dll.GetType("GrabbySlappy.SettingsStore", true)!;
            var store = type.GetConstructors(Headless.Any)[0].Invoke([file, null, null, null]);
            var mine = Headless.Field(type, "Mine")!.GetValue(store);
            var textOf = type.GetMethod("TextOf", Headless.Any)!;
            if(type.GetMethod("Warm", Headless.Any) is { } warm) Beside(() => warm.Invoke(store, null));
            string first = string.Empty, second = string.Empty;
            var one = Cost(() => first = (string)textOf.Invoke(null, [mine])!);
            var two = Cost(() => second = (string)textOf.Invoke(null, [mine])!);
            Console.WriteLine($"    the first save's text: {one.Methods} methods compiled in {one.Compiling:0.0} of {one.Ms:0.0} ms; the second's: {two.Methods} in {two.Compiling:0.0} of {two.Ms:0.0} ms");
            Check("the first save after a load compiles next to nothing", one.Methods <= 20, $"{one.Methods} methods");
            Check("...and its text is the same as any other's", first == second && first.Contains("AutoPairPref"));
        } finally { File.Delete(file); }
    }

    /// <summary>With every save, too: this character's codes and pairs.</summary>
    private static void FirstSyncFile() {
        var it = Headless.Start();
        it["warmUp.warmStop"] = false;
        Beside(() => it.Call("warmUp.WarmSaving"));
        it["warmUp.warmStop"] = true;
        (it["syncFileFor"], it["SyncOwner"], it["SyncKey"]) = (5, 5, "made up");
        object? file = null;
        var (methods, compiling, ms) = Cost(() => file = it.Call("SyncFileNow"));
        Console.WriteLine($"    the first sync file's text: {methods} methods compiled in {compiling:0.0} of {ms:0.0} ms");
        Check("the character's sync file beside it compiles next to nothing", file != null && methods <= 20, $"{methods} methods");
    }

    private static unsafe void FirstPhone() {
        // (the game's program: this one's, and somewhere in it the call the camera's collision hangs on)
        var module = Process.GetCurrentProcess().MainModule!;
        var call = (byte*)NativeMemory.AllocZeroed(16);
        *call = 0xE8;
        var looked = 0;
        Headless.Answer("ISigScanner.Module", _ => module);
        Headless.Answer("ISigScanner.SearchBase", _ => module.BaseAddress);
        Headless.Answer("ISigScanner.ScanModule", _ => { Interlocked.Increment(ref looked); return (nint)call; });
        var it = Headless.Start();
        it["warmUp.warmStop"] = false;
        Beside(() => it.Call("warmUp.WarmTables"));
        it["warmUp.warmStop"] = true;
        Check("the camera's collision is looked for as we load", looked > 0 && (nint)it.Get("phoneCollision.at")! == (nint)call);
        *call = 0;   // (something else's there by now: not to be written over)
        looked = 0;
        it.Call("phoneCollision.Set", true);
        Check("...so the first phone doesn't go through the whole game for it", looked == 0, $"{looked} times");
        Check("...and what isn't the game's own call is left alone", *call == 0 && it.Get("phoneCollision.ours") is false);
    }

    /// <summary>The first look put on an actor: what Dalamud makes for a call to another plugin the first time it has those types. Dalamud's own
    /// code, with somebody made up behind it: what Penumbra, Glamourer and Customize+ compile of theirs isn't seen here.</summary>
    private static unsafe void FirstLook() {
        var asked = new List<string>();
        var game = Environment.CurrentManagedThreadId;
        var collection = Guid.NewGuid();
        T Say<T>(string what, T answer) { lock(asked) asked.Add(Environment.CurrentManagedThreadId == game ? what : what + " off the game's thread"); return answer; }
        Gates.Answer("Penumbra.CreateTemporaryCollection.V6", (string _, string _) => Say("collection", (0, collection)));
        Gates.Answer("Penumbra.AddTemporaryMod.V5", (string _, Guid _, Dictionary<string, string> _, string _, int _) => Say("mod", 0));
        Gates.Answer("Penumbra.AssignTemporaryCollection.V5", (Guid _, int _, bool _) => Say("assigned", 0));
        Gates.Answer("Penumbra.GetCollectionForObject.V5", (int _) => Say("whose", (true, true, (collection, ""))));
        Gates.Answer("Glamourer.ApplyState", (object state, int _, uint _, ulong _) => Say($"look {state}", 0));
        Gates.Answer("CustomizePlus.Profile.SetTemporaryProfileOnCharacter", (ushort _, string sizes) => Say(sizes, (0, (Guid?)Guid.NewGuid())));
        Gates.Answer("CustomizePlus.Profile.GetActiveProfileIdOnCharacter", (ushort _) => Say("yours", (0, (Guid?)null)));
        Gates.Answer("Test.Any", (string a) => a);

        var it = Headless.Start();
        StandIn.Answers["IDalamudPluginInterface.GetIpcSubscriber"] = StandIn.Answers["IDalamudPluginInterface.GetIpcProvider"] = (method, args) => Gates.Ask((string)args[0]!, method.GetGenericArguments());
        for(var i = 0; i < 3; i++) Gates.Call("Test.Any", "x");   // (Dalamud's gates have been used before, but not with these types)
        var (me, body) = (Headless.Someone("Some One", 0, default), Headless.Someone("Slappy Actor", 201, default));
        Headless.Around(me, body);
        ((GameObject*)body.Address)->ObjectIndex = 201;
        ((GameObject*)body.Address)->DrawObject = (DrawObject*)body.Address;

        // (as in the game: our own code's compiled by then - and this suite's, which isn't what's counted)
        var ours = Headless.Dll.GetType("GrabbySlappy.WarmList")!.GetMethod("WarmMethods", Headless.Any)!;
        foreach(var dll in new[] { Headless.Dll, typeof(Program).Assembly })
            foreach(var (method, with) in (List<(MethodBase, RuntimeTypeHandle[]?)>)ours.Invoke(null, [dll])!)
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle, with); } catch(Exception) { }
        it["warmUp.warmStop"] = false;
        Beside(() => it.Call("warmUp.WarmGates"));
        it["warmUp.warmStop"] = true;
        Check("no other plugin's asked for anything as we load", asked.Count == 0, string.Join(", ", asked));
        Check("...and nothing's left behind on the name used for it", !Gates.Answered("GrabbySlappy.Warm"));

        var looks = it.Get("actorLooks")!;
        var update = looks.GetType().GetMethod("Update", Headless.Any)!;
        (long Methods, double Compiling, double Ms)[] Put() {
            var read = Headless.New("McdfLook");
            Headless.Set(read, "Glamourer", "state");
            Headless.Set(read, "CustomizePlus", "sizes");
            var reading = typeof(System.Threading.Tasks.Task).GetMethod("FromResult")!.MakeGenericMethod(read.GetType()).Invoke(null, [read]);
            var look = Headless.New("ActorLook", ("Stage", 1), ("Reading", reading));
            var actor = Headless.New("ActorOne", ("Index", 201), ("Address", body.Address), ("Name", "Slappy Actor"), ("Look", look));
            var costs = new (long, double, double)[3];
            for(var i = 0; i < 3; i++) {
                Headless.Set(look, "Since", -10.0);   // (long enough ago for the next part)
                costs[i] = Cost(() => update.Invoke(looks, [actor]));
            }
            return costs;
        }
        var (first, again) = (Put(), Put());
        string[] parts = ["given to Penumbra", "what it wears and its sizes", "looked at again"];
        int[] most = [28, 40, 3];   // (what's left isn't the calls': 21, 26 and 0. Not made ready: 36, 61 and 6)
        for(var i = 0; i < 3; i++) {
            Console.WriteLine($"    the first look, {parts[i]}: {first[i].Methods} methods compiled in {first[i].Compiling:0.0} of {first[i].Ms:0.0} ms; the second's: {again[i].Methods} in {again[i].Compiling:0.0} of {again[i].Ms:0.0} ms");
            Check($"the first look put on an actor, {parts[i]}: Dalamud's side of the calls is ready", first[i].Methods <= most[i], $"{first[i].Methods} methods");
        }
        const string one = "collection, mod, assigned, look state, sizes, yours, whose, look state";
        Check("...and each call is made, in its order, on the game's thread", string.Join(", ", asked) == $"{one}, {one}", string.Join(", ", asked));
    }
}

/// <summary>Dalamud's own gates between plugins, without Dalamud running: its types, on channels kept here.</summary>
internal static class Gates {
    private static readonly Assembly Dalamud = typeof(global::Dalamud.Plugin.IDalamudPluginInterface).Assembly;
    private static readonly Type Channel = Dalamud.GetType("Dalamud.Plugin.Ipc.Internal.CallGateChannel", true)!;
    private static readonly Dictionary<string, object> channels = new();

    private static object ChannelOf(string name) { lock(channels) return channels.TryGetValue(name, out var had) ? had : channels[name] = Activator.CreateInstance(Channel, name)!; }

    public static void Answer(string name, Delegate by) => Channel.GetProperty(by.Method.ReturnType == typeof(void) ? "Action" : "Func")!.SetValue(ChannelOf(name), by);

    public static bool Answered(string name) => Channel.GetProperty("Func")!.GetValue(ChannelOf(name)) != null;

    public static object Ask(string name, Type[] types) {
        var gate = RuntimeHelpers.GetUninitializedObject(Dalamud.GetType($"Dalamud.Plugin.Ipc.Internal.CallGatePubSub`{types.Length}", true)!.MakeGenericType(types));
        gate.GetType().BaseType!.GetProperty("Channel", Headless.Any)!.SetValue(gate, ChannelOf(name));
        return gate;
    }

    public static void Call(string name, string with) => ((global::Dalamud.Plugin.Ipc.ICallGateSubscriber<string, string>)Ask(name, [typeof(string), typeof(string)])).InvokeFunc(with);
}
