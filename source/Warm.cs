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
// until it's all there or the startup timeout expires. A plugin's code is compiled whole the first time, so what's made here is what
// runs. Nothing is run, only compiled (but for the tables, the settings' text, the gates to other plugins and the short sounds); one that can't be is left for its
// first use, as before. (By AdysonLN)
// What the parts of the frame set up when they first run is spread over frames: FirstRuns, FrameSteps.cs.
internal sealed class WarmUp(Settings mainConfig, SettingsStore store, SoundEngine sounds, LedAnimation ledAnimation, Sweeps sweeps, HeldFaces heldFaces, KeyConditions keyConditions,
    Wearables clothes, PhoneCollision phoneCollision) {
    private volatile string warmNote = "not yet";
    private volatile bool warmStop, warmDone, librariesDone;
    private readonly long warmFrom = Stopwatch.GetTimestamp();

    /// <summary>How it went, for the log.</summary>
    internal string Note => warmNote;
    internal void Stop() => warmStop = true;

    /// <summary>The code's compiled - or that's taking too long (a very busy start).</summary>
    internal bool CodeReady => warmDone || Stopwatch.GetElapsedTime(warmFrom).TotalSeconds > 20;

    /// <summary>...and the bodies' measuring: its libraries are, or couldn't be - or that's taking too long.</summary>
    internal bool LibrariesReady => librariesDone || Stopwatch.GetElapsedTime(warmFrom).TotalSeconds > 30;

    // Only the warm-up threads pause. Leave time to finish before the frame and library timeouts,
    // even on systems whose timer rounds a short sleep up to a full tick.
    private void Pace(ref long slice, int untilSeconds) {
        if(slice == 0 || Stopwatch.GetElapsedTime(slice).TotalMilliseconds < 10) return;
        if(Stopwatch.GetElapsedTime(warmFrom).TotalSeconds >= untilSeconds) { slice = 0; return; }
        Thread.Sleep(10);
        slice = Stopwatch.GetTimestamp();
    }

    internal void Start() {
        static Thread Quiet(ThreadStart work) {
            var thread = new Thread(work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Slappy & Grabby warm-up" };
            thread.Start();
            return thread;
        }
        Quiet(() => {
            try {
                var scan = Stopwatch.GetTimestamp();
                var methods = WarmMethods(typeof(Plugin).Assembly);
                WarmMeasuring(methods);
                var batch = Stopwatch.GetTimestamp();
                int next = -1, failed = 0;
                void Compile() {
                    var slice = Stopwatch.GetTimestamp();
                    for(int i; !warmStop && (i = Interlocked.Increment(ref next)) < methods.Count;) {
                        try { RuntimeHelpers.PrepareMethod(methods[i].Method.MethodHandle, methods[i].With); } catch(Exception) { Interlocked.Increment(ref failed); }
                        Pace(ref slice, 12);
                    }
                }
                // This thread also compiles once the tables and gates are ready.
                var others = new Thread[Background.WarmWorkers(Environment.ProcessorCount) - 1];
                for(var i = 0; i < others.Length; i++) others[i] = Quiet(Compile);
                _ = HandPlace.Guide;
                WarmTables();
                WarmSaving();
                WarmGates();
                var setup = Stopwatch.GetTimestamp();
                Compile();
                foreach(var other in others) other.Join();
                var done = Stopwatch.GetTimestamp();
                warmNote = FormattableString.Invariant($"{Math.Min(next + 1, methods.Count)} methods in {Stopwatch.GetElapsedTime(warmFrom, done).TotalMilliseconds:0} ms, on {others.Length + 1} other threads{(failed > 0 ? $" ({failed} left for later)" : "")}, scan {Stopwatch.GetElapsedTime(scan, batch).TotalMilliseconds:0} ms, batch {Stopwatch.GetElapsedTime(batch, done).TotalMilliseconds:0} ms (includes setup {Stopwatch.GetElapsedTime(batch, setup).TotalMilliseconds:0} ms)");
                Log.Warning($"[warm] {new OurText(warmNote)}");
            } catch(Exception ex) { warmNote = $"stopped ({ex.GetType().Name})"; Log.Warning(ex, "[warm] stopped"); }
            finally { warmDone = true; }
            if(warmStop) { librariesDone = true; return; }
            var libraries = Stopwatch.GetTimestamp();
            // Drawing and measuring need these first. Audio has its own first-use path.
            try { WarmLibraries(); } catch(Exception ex) { Log.Warning($"[warm] the libraries left for later: {ex}"); }
            finally { librariesDone = true; }
            if(warmStop) return;
            var clips = Stopwatch.GetTimestamp();
            try { WarmSounds(); } catch(Exception ex) { Log.Warning($"[warm] the sounds left for later: {ex}"); }
            if(!warmStop) Log.Event("warm", $"sounds {Stopwatch.GetElapsedTime(clips).TotalMilliseconds:0} ms, libraries {Stopwatch.GetElapsedTime(libraries, clips).TotalMilliseconds:0} ms");
        });
    }

    /// <summary>The game's tables gone through whole at the first look (30 - 80 ms each): done before anything asks.
    /// (Nothing else uses them yet: our part of the frame isn't running.)</summary>
    private void WarmTables() {
        if(warmStop) return;
        // (each on its own: one that can't be read yet is read when it's asked for, as before)
        void One(Action read) { try { read(); } catch(Exception ex) { Log.Warning($"[warm] a table left for later: {ex}"); } }
        One(() => ledAnimation.TimelineKey(0));
        One(() => sweeps.SweepTimelines());
        One(() => heldFaces.All());
        One(keyConditions.Warm);
        One(clothes.LoadWearables);
        One(() => { if(mainConfig.Cages.Exists(c => c.On)) Cages.Warm(); });   // (the English names: read only for a cage)
        One(phoneCollision.Find);   // (not a table: where the phone turns the camera's collision off)
    }

    /// <summary>The first save: what makes the texts writes code of its own as it first runs, so compiling ours isn't enough.</summary>
    private void WarmSaving() {
        if(warmStop) return;
        try {
            store.Warm();
            System.Text.Json.JsonSerializer.Serialize(new CharacterSync { Pairs = { new SyncPair() } }, SyncFileJson);
        } catch(Exception ex) { Log.Warning($"[warm] saving left for later: {ex}"); }
    }

    /// <summary>The first look put on an actor (ActorLooks): Dalamud makes a call to another plugin anew for each set of types, the first time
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
            if(!VoiceTakes.Has(name) && !name.StartsWith("dps_", StringComparison.Ordinal)) sounds.Clips.Ahead(name);
        }
    }

    /// <summary>What of the measuring is run on the game's own thread, with ours.</summary>
    private void WarmMeasuring(List<(MethodBase Method, RuntimeTypeHandle[]? With)> methods) {
        try { methods.AddRange(WarmMethods(typeof(Ape.Game.LiveBody).Assembly)); } catch(Exception ex) { Log.Warning($"[warm] the measuring left for later: {ex}"); }
        try { methods.AddRange(WarmMethods(typeof(Ape.BodyShape).Assembly)); } catch(Exception ex) { Log.Warning($"[warm] posing left for later: {ex}"); }
    }

    /// <summary>Rendering can wait for LibrariesReady. The bone hook only waits for CodeReady.</summary>
    private void WarmLibraries() {
        var slice = Stopwatch.GetTimestamp();
        var library = typeof(Aftertouch.Render.ScenePasses).Assembly;
        if(warmStop) return;
        var methods = WarmMethods(library);
        var start = Stopwatch.GetTimestamp();
        foreach(var (method, with) in methods) {
            if(warmStop) return;
            try { RuntimeHelpers.PrepareMethod(method.MethodHandle, with); } catch(Exception) { }
            Pace(ref slice, 24);
        }
        if(!warmStop) Log.Event("warm", $"{library.GetName().Name} {methods.Count} methods in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
    }
}
