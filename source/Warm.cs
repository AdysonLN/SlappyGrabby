using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace GrabbySlappy;

// The plugin's code compiled ahead, on a few quiet threads as it loads: .NET compiles a method the first time it's run -
// left to that, the first frame froze the game for up to half a second, and the first use of anything else (a window, a
// kiss, a cigarette...) again. The game's tables looked things up in are read in then too. Our part of the frame waits
// until it's all there (a second or two). A plugin's code is compiled whole the first time, so what's made here is what
// runs. Nothing is run, only compiled (but for the tables, the settings' text, the gates to other plugins and the short sounds); one that can't be is left for its
// first use, as before. (By AdysonLN)
// What the parts of the frame set up when they first run is spread over frames: FirstRuns, FrameSteps.cs.
public sealed partial class Plugin {
    private volatile string warmNote = "not yet";
    private volatile bool warmStop, warmDone, librariesDone;
    private readonly long warmFrom = Stopwatch.GetTimestamp();

    /// <summary>Our part of the frame can run: the constructor's through, and the code's compiled - or that's taking too long (a very busy start).</summary>
    private bool CodeReady => frameLists != null && (warmDone || Stopwatch.GetElapsedTime(warmFrom).TotalSeconds > 20);

    /// <summary>...and the bodies' measuring: its libraries are, or couldn't be - or that's taking too long.</summary>
    private bool LibrariesReady => librariesDone || Stopwatch.GetElapsedTime(warmFrom).TotalSeconds > 30;

    private void WarmUp() {
        static Thread Quiet(ThreadStart work) {
            var thread = new Thread(work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Slappy & Grabby warm-up" };
            thread.Start();
            return thread;
        }
        Quiet(() => {
            try {
                var methods = WarmMethods(typeof(Plugin).Assembly);
                WarmMeasuring(methods);
                int next = -1, failed = 0;
                void Compile() {
                    for(int i; !warmStop && (i = Interlocked.Increment(ref next)) < methods.Count;)
                        try { RuntimeHelpers.PrepareMethod(methods[i].Method.MethodHandle, methods[i].With); } catch(Exception) { Interlocked.Increment(ref failed); }
                }
                var others = new Thread[Math.Clamp(Environment.ProcessorCount / 2, 1, 4) - 1];
                for(var i = 0; i < others.Length; i++) others[i] = Quiet(Compile);
                HandPlace.Load();
                WarmTables();
                WarmSaving();
                WarmGates();
                Compile();
                foreach(var other in others) other.Join();
                warmNote = FormattableString.Invariant($"{methods.Count} methods in {Stopwatch.GetElapsedTime(warmFrom).TotalMilliseconds:0} ms, on {others.Length + 1} other threads{(failed > 0 ? $" ({failed} left for later)" : "")}");
                Log.Warning($"[warm] {new OurText(warmNote)}");
            } catch(Exception ex) { warmNote = $"stopped ({ex.GetType().Name})"; Log.Warning(ex, "[warm] stopped"); }
            finally { warmDone = true; }
            try { WarmSounds(); } catch(Exception ex) { Log.Warning($"[warm] the sounds left for later: {ex}"); }
            // (what comes with us - the drawing into the picture, the bodies' measuring: only that waits for it, on this one thread)
            try { WarmLibraries(); } catch(Exception ex) { Log.Warning($"[warm] the libraries left for later: {ex}"); }
            finally { librariesDone = true; }
        });
    }

    /// <summary>The game's tables gone through whole at the first look (30 - 80 ms each): done before anything asks.
    /// (Nothing else uses them yet: our part of the frame isn't running.)</summary>
    private void WarmTables() {
        if(warmStop) return;
        // (each on its own: one that can't be read yet is read when it's asked for, as before)
        void One(Action read) { try { read(); } catch(Exception ex) { Log.Warning($"[warm] a table left for later: {ex}"); } }
        One(() => TimelineKey(0));
        One(() => SweepTimelines());
        One(() => Faces());
        One(() => KeyJobs());
        One(LoadWearables);
        One(() => { if(mainConfig.Cages.Exists(c => c.On)) _ = invisibleModels.Value; });   // (the English names: read only for a cage)
        One(FindCameraSweep);   // (not a table: where the phone turns the camera's collision off)
    }

    /// <summary>The first save: what makes the texts writes code of its own as it first runs, so compiling ours isn't enough.</summary>
    private void WarmSaving() {
        if(warmStop) return;
        try {
            store.Warm();
            System.Text.Json.JsonSerializer.Serialize(new CharacterSync { Pairs = { new SyncPair() } }, SyncFileJson);
        } catch(Exception ex) { Log.Warning($"[warm] saving left for later: {ex}"); }
    }

    /// <summary>The first look put on an actor (UpdateActorLook): Dalamud makes a call to another plugin anew for each set of types, the first time
    /// it's called with them. Called here on a name of our own with ourselves behind it: no other plugin is asked for anything, theirs answer only
    /// on the game's thread. What they compile of their own the first time is still theirs to do then.</summary>
    private void WarmGates() {
        if(warmStop) return;
        try { CallOurselves("GrabbySlappy.Warm"); } catch(Exception ex) { Log.Warning($"[warm] the calls to other plugins left for later: {ex}"); }
    }

    /// <summary>Each set of types the look's calls have, called under this name.</summary>
    private static void CallOurselves(string name) {
        try {
            for(var i = 0; i < 2; i++) {   // (the second call makes a quicker way in of its own)
                // (Penumbra: a collection made, a mod added to it, given to somebody, whose somebody has)
                Interface.GetIpcProvider<string, string, (int, Guid)>(name).RegisterFunc((_, _) => default);
                PenumbraFunc<string, string, (int, Guid)>(name, "", "");
                Interface.GetIpcProvider<string, Guid, Dictionary<string, string>, string, int, int>(name).RegisterFunc((_, _, _, _, _) => 0);
                PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>(name, "", default, [], "", 0);
                Interface.GetIpcProvider<Guid, int, bool, int>(name).RegisterFunc((_, _, _) => 0);
                PenumbraFunc<Guid, int, bool, int>(name, default, 0, true);
                Interface.GetIpcProvider<int, (bool, bool, (Guid, string))>(name).RegisterFunc(_ => (false, false, (default, "")));
                Interface.GetIpcSubscriber<int, (bool, bool, (Guid, string))>(name).InvokeFunc(0);
                // (Glamourer: a look put on - a text, taken as an object: Dalamud puts it through JSON)
                Interface.GetIpcProvider<object, int, uint, ulong, int>(name).RegisterFunc((_, _, _, _) => 0);
                Interface.GetIpcSubscriber<object, int, uint, ulong, int>(name).InvokeFunc("look", 0, 0u, 0ul);
                // (Customize+: sizes put on, and whose somebody has)
                Interface.GetIpcProvider<ushort, string, (int, Guid?)>(name).RegisterFunc((_, _) => default);
                Interface.GetIpcSubscriber<ushort, string, (int, Guid?)>(name).InvokeFunc(0, "");
                Interface.GetIpcProvider<ushort, (int, Guid?)>(name).RegisterFunc(_ => default);
                Interface.GetIpcSubscriber<ushort, (int, Guid?)>(name).InvokeFunc(0);
            }
        } finally { Interface.GetIpcProvider<int, int>(name).UnregisterFunc(); }   // (one gate behind the name, whatever the types)
    }

    /// <summary>The short sounds read: one that isn't there yet isn't heard, and each take has its own first time. (The voices and the DPS's sets
    /// are long: read when someone's first in it.)</summary>
    private void WarmSounds() {
        foreach(var name in SoundClips.Names()) {
            if(warmStop) return;
            if(!MoanCues.ContainsKey(name) && !name.StartsWith("dps_", StringComparison.Ordinal)) sounds.Clips.Ahead(name);
        }
    }

    /// <summary>What of the measuring is run on the game's own thread, with ours.</summary>
    private void WarmMeasuring(List<(MethodBase Method, RuntimeTypeHandle[]? With)> methods) {
        try { methods.AddRange(WarmMethods(typeof(Ape.Game.LiveBody).Assembly)); } catch(Exception ex) { Log.Warning($"[warm] the measuring left for later: {ex}"); }
    }

    /// <summary>The libraries' code compiled too.</summary>
    private void WarmLibraries() {
        foreach(var library in new[] { typeof(Aftertouch.Render.ScenePasses).Assembly, typeof(Ape.BodyShape).Assembly })
            foreach(var (method, with) in WarmMethods(library)) {
                if(warmStop) return;
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle, with); } catch(Exception) { }
            }
    }

    /// <summary>Every method of an assembly, and what it uses of generic ones made with structs (List&lt;Target&gt;.Add): no assembly has those compiled.</summary>
    /// <returns>With the types a generic one is made with.</returns>
    internal static List<(MethodBase Method, RuntimeTypeHandle[]? With)> WarmMethods(Assembly of) {
        var found = new List<(MethodBase Method, RuntimeTypeHandle[]? With, int Size)>();
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach(var type in of.GetTypes()) {
            if(type.ContainsGenericParameters) continue;
            foreach(var member in type.GetMembers(all))
                if(member is MethodBase { IsAbstract: false, ContainsGenericParameters: false } method && method.GetMethodBody()?.GetILAsByteArray() is { } code)
                    found.Add((method, null, code.Length));
        }
        static bool Struct(Type t) => t.IsValueType && !t.IsPrimitive && !t.IsEnum;
        var generic = new HashSet<Type>();
        void Made(MethodBase method, Type? type) {
            Type[] with = [.. type is { IsConstructedGenericType: true } ? type.GetGenericArguments() : [], .. method.IsGenericMethod ? method.GetGenericArguments() : []];
            if(!method.IsAbstract && !method.ContainsGenericParameters && Array.Exists(with, Struct)) found.Add((method, Array.ConvertAll(with, w => w.TypeHandle), 0));
        }
        // (the metadata's tables of what's used of other types, MemberRef, and of generic methods, MethodSpec: each to its end)
        foreach(var table in new[] { 0x0A000000, 0x2B000000 })
            for(var row = 1; ; row++) {
                MemberInfo? used;
                try { used = of.ManifestModule.ResolveMember(table + row); } catch(ArgumentOutOfRangeException) { break; } catch(Exception) { continue; }
                if(used is not MethodBase method) continue;
                Made(method, method.DeclaringType);
                if(method.DeclaringType is { IsConstructedGenericType: true, ContainsGenericParameters: false } type) generic.Add(type);
            }
        // (and what those call of their own)
        foreach(var type in generic)
            foreach(var member in type.GetMembers(all & ~BindingFlags.Public))
                if(member is MethodBase { IsGenericMethodDefinition: false } method && !method.Name.Contains('.')) Made(method, type);
        // (the biggest first: the threads end together)
        found.Sort((a, b) => b.Size.CompareTo(a.Size));
        return found.ConvertAll(f => (f.Method, f.With));
    }
}
