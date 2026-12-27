using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Objects.SubKinds;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;

namespace GrabbySlappy.Tests;

// What ends when the plugin's unloaded, turned off, or you log out (source/Unload.cs, StopAll): which parts, in which order, each on its own.
// The built GrabbySlappy.dll, started outside the game (tests/Contracts/Headless.cs).
//   dotnet run             today's Debug build
//   dotnet run -- <dll>    another one
//   dotnet run -- write    the order as it is goes into order.txt - only when it's meant to change
internal static class Program {
    private const string Unloaded = "Unloaded", TurnedOff = "TurnedOff", LoggedOut = "LoggedOut";
    private static readonly string[] Reasons = [Unloaded, TurnedOff, LoggedOut];
    private static readonly IPlayerCharacter Me = Headless.Someone("Testa Probe", 0, new(100, 5, 80)), Pal = Headless.Someone("Proba Secunda", 2, new(101, 5, 80));
    private static int failed;

    private static void Check(string what, bool good, object? saw = null) {
        if(!good) failed++;
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(good || saw == null ? "" : $": {saw}")}");
    }

    [UnmanagedCallersOnly] private static nint NoCamera(nint manager) => 0;

    private static unsafe Headless Start() {
        ((InteropGenerator.Runtime.Address)typeof(CameraManager).GetNestedType("Addresses", Headless.Any)!.GetField("GetActiveCamera", Headless.Any)!.GetValue(null)!).Value = (nint)(delegate* unmanaged<nint, nint>)&NoCamera;
        Headless.Around(Me, Pal);
        var h = Headless.Start();
        h.Errors.Clear();   // (starting says some: there's no game to hook)
        return h;
    }

    /// <summary>Each part: its name, and what for.</summary>
    private static List<(string Name, string[] For)> Stops(Headless h) => ((Array)h.Call("Stops", Enum.Parse(Headless.Dll.GetType("GrabbySlappy.LeftWhy", true)!, Unloaded))!).Cast<object>()
        .Select(s => ((string)Of(s, "Name")!, ((Array)Of(s, "For")!).Cast<object>().Select(w => w.ToString()!).ToArray())).ToList();
    private static object? Of(object it, string property) => it.GetType().GetProperty(property, Headless.Any)!.GetValue(it);

    /// <summary>What's said to have failed meanwhile.</summary>
    private static List<string> Failing(Action what) {
        var told = new ConcurrentQueue<string>();
        Headless.Answer("IPluginLog.Warning", args => { if(args.OfType<string>().FirstOrDefault() is { } line && (line.StartsWith("[stop]") || line.StartsWith("[let go]") || line.StartsWith("[background]"))) told.Enqueue($"{line} - {args.OfType<Exception>().FirstOrDefault()?.Message}"); return null; });
        what();
        return told.ToList();
    }

    /// <summary>Who lets go when everything's let go of (source/LetGoOfAll.cs).</summary>
    private static List<(string Name, Action Do)> LettingGo(Headless h) => (List<(string, Action)>)h.Get("letGo.owners")!;

    private static IEnumerable<string> Lines(List<(string Name, string[] For)> stops, List<(string Name, Action Do)> lettingGo) {
        yield return "# What ends, in order: why | part.";
        yield return "# Written by \"dotnet run --project tests/StopAll -- write\", only when it's meant to change.";
        foreach(var why in Reasons) foreach(var stop in stops) if(stop.For.Contains(why)) yield return $"{why} | {stop.Name}";
        foreach(var (name, _) in lettingGo) yield return $"let go | {name}";
    }

    private static int Main(string[] args) {
        var write = args is ["write"];
        Headless.Load(args.Length > 0 && !write ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        Headless.Older = args.Length > 0 && !write;   // (what an older one hasn't got is left out)
        var order = Path.Combine(Headless.Meta("Here"), "order.txt");
        var h = Start();
        var (stops, lettingGo) = (Stops(h), LettingGo(h));
        if(write) { File.WriteAllLines(order, Lines(stops, lettingGo)); return 0; }

        Order(stops, lettingGo, File.ReadAllLines(order));
        OnItsOwn();
        LetGoOnItsOwn();
        Ends();
        SceneOver();
        Kneels();
        Forgets();

        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Order(List<(string Name, string[] For)> stops, List<(string Name, Action Do)> lettingGo, string[] kept) {
        var now = Lines(stops, lettingGo).ToArray();
        var at = Enumerable.Range(0, Math.Max(now.Length, kept.Length)).Where(i => i >= now.Length || i >= kept.Length || now[i] != kept[i]).DefaultIfEmpty(-1).First();
        Check("the parts are in the order kept in order.txt", at < 0, at < 0 ? null : $"line {at + 1} is '{now.ElementAtOrDefault(at)}', kept as '{kept.ElementAtOrDefault(at)}'");
        Check("each is there for something", stops.All(s => s.For.Length > 0 && s.For.All(Reasons.Contains)), string.Join(", ", stops.Where(s => !s.For.All(Reasons.Contains)).Select(s => s.Name)));
        Check("each has one place", stops.Select(s => s.Name).Distinct().Count() == stops.Count, string.Join(", ", stops.GroupBy(s => s.Name).Where(g => g.Count() > 1).Select(g => g.Key)));
        void Before(string why, string first, string then) {
            var names = stops.Where(s => s.For.Contains(why)).Select(s => s.Name).ToList();
            Check($"{why}: '{first}' before '{then}'", names.IndexOf(first) >= 0 && names.IndexOf(first) < names.IndexOf(then));
        }
        Before(Unloaded, "drawing in the picture", "picture hooks");      // (none made any more)
        Before(Unloaded, "picture hooks", "picture's frames");            // (the last frame has to end)
        Before(Unloaded, "picture hooks", "picture resized");
        Before(Unloaded, "hooks made", "bone update");                    // (nor any other hook, once the first is given back)
        foreach(var hook in new[] { "picture hooks", "walk hook", "phone camera hook", "flip camera hook", "hold hooks", "tick" }) Before(Unloaded, hook, "hooks left");
        Before(Unloaded, "hooks left", "support log");                    // (it's told there)
        foreach(var part in new[] { "loose models", "picture hooks", "undressed parts", "tick", "counts", "actors" }) Before(Unloaded, "background work stopped", part);
        foreach(var part in new[] { "picture hooks", "tick", "counts", "settings store", "sync", "toy links", "actors", "leash objects" }) Before(Unloaded, part, "background work");   // (they begin the last of it, or end it)
        Before(Unloaded, "background work", "support log");               // (who's still at it is told there)
        Before(Unloaded, "loose models", "tick");                         // (on the game's thread)
        Before(Unloaded, "bone update", "actors");                        // (nothing poses what goes)
        Before(Unloaded, "actors", "objects still waiting");
        Before(Unloaded, "leash objects", "objects still waiting");
        Before(Unloaded, "hold hooks", "led and copies");                 // (while someone's held, where they're put isn't taken)
        Before(TurnedOff, "held people", "led");
        Before(TurnedOff, "let go", "props");                             // (a hand on something is let go of first)
        Before(LoggedOut, "character effects", "phone");                  // (it puts back the face from before it)
        Before(Unloaded, "tick", "settings store");
        Before(Unloaded, "walking", "settings store");                    // (what they change is still written)
        Before(LoggedOut, "pairs' hands", "who was there");               // (they let go of a part of one)
        Before(TurnedOff, "sequence", "scene");                           // (it plays on whoever's in one)
        Check("unloading: the crash note goes last", stops.Last(s => s.For.Contains(Unloaded)).Name == "crash note");
        Check("logged out: the settings are written last", stops.Last(s => s.For.Contains(LoggedOut)).Name == "settings written");
    }

    /// <summary>The DPS going, as the line-ups have them (source/LineUp.cs). A build from before that: the plugin.</summary>
    private static IDictionary WereOn(Headless h) => (IDictionary)(Headless.Field(h.Its("lineUps").GetType(), "wereOn") ?? Headless.Field(Headless.PluginType, "dpsWereOn"))!.GetValue(h.Its("lineUps"))!;

    /// <summary>One that throws: said, with its name - and all after it done.</summary>
    private static void OnItsOwn() {
        foreach(var (why, call) in new (string, Action<Headless>)[] { (TurnedOff, h => h.Call("endings.TurnOffEverything")), (LoggedOut, h => h.Call("endings.OnLogout", 0, 0)) }) {
            var h = Start();
            var left = new List<string>();
            var on = Headless.Dll.GetType("GrabbySlappy.Presence", true)!.GetEvent("Left", Headless.Any)!;
            var listener = Delegate.CreateDelegate(on.EventHandlerType!, left, typeof(Program).GetMethod(nameof(Note), Headless.Any)!.MakeGenericMethod(on.EventHandlerType!.GetGenericArguments()));
            on.GetAddMethod(true)!.Invoke(null, [listener]);
            WereOn(h).Add(((nint)0x10, (nint)0x20), 1.0);
            h["holds.hugHands|hugHands"] = null;
            var told = Failing(() => call(h));
            on.GetRemoveMethod(true)!.Invoke(null, [listener]);
            Check($"{why}, one part throws: named in the log, it alone", told.Count == 1 && told[0].StartsWith($"[stop] {why}: 'hug' failed"), string.Join(" / ", told));
            Check("...those after it are done, the last one too", WereOn(h).Count == 0 && left.SequenceEqual([why]), string.Join(", ", left));
        }
    }

    /// <summary>Everything let go of, and one can't: said, with its name - the rest let go all the same, and the pairs are told.</summary>
    private static void LetGoOnItsOwn() {
        var h = Start();
        var done = new List<string>();
        var owners = LettingGo(h);
        for(var i = 0; i < owners.Count; i++) {
            var (name, letGo) = owners[i];
            owners[i] = (name, () => { if(name == "a kiss") throw new InvalidOperationException("stuck"); letGo(); done.Add(name); });
        }
        var before = (int)h.Get("letGo.Count")!;
        var told = Failing(() => h.Call("letGo.Now", "test"));
        Check("everything let go of, one throws: named in the log, it alone", told.Count == 1 && told[0].StartsWith("[let go] 'a kiss' failed"), string.Join(" / ", told));
        Check("...all the others let go", done.SequenceEqual(owners.Select(o => o.Name).Where(n => n != "a kiss")), string.Join(", ", done));
        Check("...pairs are told, and nobody's walked with for a moment", (int)h.Get("letGo.Count")! == before + 1 && (bool)Of(h.Its("letGo"), "JustNow")!);
    }

    /// <summary>What was going on - a DPS, a stroke, a kiss, a mouth, somebody carried - is over with it, each of them.</summary>
    private static void SceneOver() {
        if(Headless.Dll.GetType("GrabbySlappy.Scene") == null) return;   // (a build from before it)
        foreach(var (why, call) in new (string, Action<Headless>)[] { (TurnedOff, h => h.Call("endings.TurnOffEverything")), (LoggedOut, h => h.Call("endings.OnLogout", 0, 0)) }) {
            var h = Start();
            var facts = h.Get("scene")!.GetType().GetFields(Headless.Any).Where(f => f.FieldType.GetMethod("Of", Headless.Any) is { IsStatic: true }).ToArray();
            string Going() => string.Join(", ", facts.Where(f => (int)f.FieldType.GetProperty("Count", Headless.Any)!.GetValue(f.GetValue(h.Get("scene")))! > 0).Select(f => f.FieldType.Name).Order());
            foreach(var f in facts) {
                var of = f.FieldType.GetMethod("Of", Headless.Any)!;
                var list = (IList)Activator.CreateInstance(of.GetParameters()[1].ParameterType)!;
                list.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(list.GetType().GetGenericArguments()[0]));
                f.SetValue(h.Get("scene"), of.Invoke(null, [f.GetValue(h.Get("scene")), list]));
            }
            h["dpsBeforeGpose"] = Headless.Field(h.Get("scene")!.GetType(), "Dps")!.GetValue(h.Get("scene"));
            int BeforeGpose() => (int)h.Get("dpsBeforeGpose")!.GetType().GetProperty("Count", Headless.Any)!.GetValue(h.Get("dpsBeforeGpose"))!;
            var (before, kept) = (Going(), BeforeGpose());
            if(!Headless.Older) h.Call("drool.PickIdleDrool", Me.Address, false, false);
            var picking = !Headless.Older && (bool)h.Call("drool.PickingOn", Me.Address)!;
            var told = Failing(() => call(h));
            if(!Headless.Older) Check($"{why}: the drool pick ends even without the UI reset", picking && !(bool)h.Call("drool.PickingOn", Me.Address)!);
            Check($"{why}: nothing's going on any more", before == "Carries, DpsLinks, Kisses, Mouths, Strokes" && Going() == "" && told.Count == 0, $"{before} -> {Going()} {string.Join(" / ", told)}");
            Check($"{why}: ...nor is there a DPS to take into GPose", kept == 1 && BeforeGpose() == 0, $"{kept} -> {BeforeGpose()}");
        }
    }
    private static void Note<T>(List<string> to, T why) => to.Add(why!.ToString()!);

    /// <summary>Somebody kept down on their knees: let up as it's turned off, for as long as the bones are still posed, and not down again when it's on
    /// once more. Logged out: forgotten at once.</summary>
    private static void Kneels() {
        var h = Start();
        var kept = (IDictionary)h.Get("stances.kissStances")!;
        object Kneel() { var one = Headless.New("KissStance", ("Held", true), ("W", 1f), ("KissedFrame", 7)); kept[(nint)0x10] = one; return one; }
        var stance = Kneel();
        void Bones() => h.Call("frames.BonesBefore", h.Get("frames.frameLists"));
        bool Held() => (bool)Headless.Field(stance.GetType(), "Held")!.GetValue(stance)!;
        int Kissed() => (int)Headless.Field(stance.GetType(), "KissedFrame")!.GetValue(stance)!;
        var on = (kept.Count, Held());
        Bones();
        Check("on: whoever kneels stays down", on == (1, true) && kept.Count == 1 && Held());
        h["Enabled"] = false;
        h["frames.offAt"] = DateTime.UtcNow;
        var crouching = h.Its("crouching");
        float Level() => (float)Headless.Field(crouching.GetType(), "yours")!.GetValue(crouching)!;
        Headless.Set(crouching, "yours", .6f);
        var posed = (IDictionary)Headless.Field(crouching.GetType(), "gposeLevels")!.GetValue(crouching)!;
        posed[(nint)0x20] = .6f;   // (your own copy in GPose, somebody else picked there: handed back to you on the way out)
        var told = Failing(() => h.Call("endings.TurnOffEverything"));
        Check("turned off: a crouch by the wheel is over", Level() == 0 && posed.Count == 0, $"{Level()} {posed.Count}");
        Bones();
        Check("turned off: not held down any more, and still there to be let up", told.Count == 0 && kept.Count == 1 && !Held() && Kissed() < 0, $"{kept.Count} {Held()} {Kissed()} {string.Join(" / ", told)}");
        h["frames.offAt"] = DateTime.UtcNow.AddSeconds(-2);
        Bones();
        Check("...the bones not posed any more: nobody's left to be down when it's on again", kept.Count == 0, kept.Count);
        h["Enabled"] = true;
        Kneel();
        told = Failing(() => h.Call("endings.OnLogout", 0, 0));
        Check("logged out: nobody kneels", kept.Count == 0 && told.Count == 0, $"{kept.Count} {string.Join(" / ", told)}");
    }

    /// <summary>Logged out: nothing's kept by the address of somebody who was there.</summary>
    private static void Forgets() {
        var h = Start();
        nint who = 0x10, copy = 0x20;
        h.Put("bodies", who, Headless.New("Body", ("Actor", who)));
        ((IDictionary)h.Get("leashes.leashBodyScales")!).Add(who, 1.2f);
        h.Put("openHoles.clits", new object[] { who, new object[] { default(System.Numerics.Vector3), 1 } });
        ((IDictionary)h.Get("actorSettings.gposeSettings")!).Add(who, h.Settings);
        ((IDictionary)h.Get("actorSettings.gposeStyles")!).Add(who, Headless.New("RemotePlayer", ("Owner", who)));
        ((IDictionary)h.Get("actorSettings.gposePairs")!).Add(who, Headless.New("RemotePlayer", ("Owner", who)));
        h.Put("gposeStanceMoved", who, copy);
        h["actorSettings.gposeEditing"] = who;
        h.Put("otherClimaxes", Headless.New("OtherClimax", ("Actor", who)));
        foreach(var (queue, item) in new (string, object)[] { ("stanceMoves", (who, copy)), ("otherClimaxAsked", (who, true)) }) h.Get(queue)!.GetType().GetMethod("Enqueue")!.Invoke(h.Get(queue), [item]);
        h["actorSettings.gposeMineBefore"] = "{}";
        string[] kept = ["bodies", "leashes.leashBodyScales", "openHoles.clits", "actorSettings.gposeSettings", "actorSettings.gposeStyles", "actorSettings.gposePairs", "gposeStanceMoved", "stanceMoves", "otherClimaxAsked", "otherClimaxes"];
        string Left() => string.Join(", ", kept.Where(k => ((ICollection)h.Get(k)!).Count > 0));
        Check("(somebody in each)", Left() == string.Join(", ", kept), Left());
        var told = Failing(() => h.Call("endings.OnLogout", 0, 0));
        Check("logged out: forgotten in each", Left().Length == 0 && told.Count == 0 && (nint)h.Get("actorSettings.gposeEditing")! == 0, Left() + string.Join(" / ", told));
        Check("...yours from before GPose are not", h.Get("actorSettings.gposeMineBefore") is "{}");
    }

    private sealed class FullDisk : MemoryStream {
        public override void Flush() => throw new IOException("disk full");
    }

    private static void Captures(Headless h) {
        using var disk = new FullDisk();
        var writer = new StreamWriter(disk);
        writer.WriteLine("one frame");
        h["captureWriter"] = writer;
        h.Call("CaptureStop");
        Check("climax capture: the last flush failed, the file is closed", !disk.CanWrite && h.Get("captureWriter") == null);

        var said = new List<string>();
        Headless.Answer("IChatGui.Print", args => { said.Add(args[0]!.ToString()!); return null; });
        try {
            using(var locked = File.Open(Path.Combine(h.Folder, "climax_capture.jsonl"), FileMode.Create, FileAccess.Write, FileShare.None))
                h.Call("CaptureCommand");
            Check("a locked capture file isn't reported as started", said.Count == 1 && said[0].Contains("couldn't open"), string.Join(" / ", said));
            foreach(var (end, timeline) in new[] { ("FaceCaptureStop", 0), ("FaceCaptureEnd", 1) }) {
                said.Clear();
                using var face = new FullDisk();
                var session = new StreamWriter(face);
                session.WriteLine("one frame");
                h["faceCapture"] = session;
                h["faceCaptureTimeline"] = (ushort)timeline;
                h.Call(end);
                Check($"{end}: a failed flush closes the file", !face.CanWrite && h.Get("faceCapture") == null);
                Check("...the failure is said once", said.Count == 1 && said[0].Contains("writing failed - disk full"), string.Join(" / ", said));
            }
        } finally { StandIn.Answers.TryRemove("IChatGui.Print", out _); }
        h.Call("CaptureStart", 60d);
        h.Call("FaceCaptureStart");
        Check("both captures can start again", h.Get("captureWriter") != null && h.Get("faceCapture") != null);
    }

    private static object? FaceFile(Headless h) {
        var recorder = h.Get("faceRecorder")!;
        return Headless.Field(recorder.GetType(), "writer")!.GetValue(recorder);
    }

    private static void FaceRecording(Headless h) {
        using var disk = new FullDisk();
        var writer = new StreamWriter(disk);
        writer.WriteLine("one frame");
        var recorder = h.Get("faceRecorder")!;
        Headless.Set(recorder, "writer", writer);
        void Toggle() => recorder.GetType().GetMethod("Toggle", Headless.Any)!.Invoke(recorder, null);
        var said = new List<string>();
        Headless.Answer("IChatGui.Print", args => { said.Add(args[0]!.ToString()!); return null; });
        try { Toggle(); }
        finally { StandIn.Answers.TryRemove("IChatGui.Print", out _); }
        Check("face record: the last flush failed, the file is closed all the same", !disk.CanWrite && FaceFile(h) == null);
        Check("...the failure is said once", said.Count == 1 && said[0].Contains("writing failed - disk full"), string.Join(" / ", said));
        Toggle();   // (started again, still recording when unloaded)
    }

    /// <summary>With nothing going on, none of it fails: what a part goes by is there.</summary>
    private static void Ends() {
        var h = Start();
        var told = Failing(() => { h.Call("endings.OnLogout", 0, 0); h.Call("endings.TurnOffEverything"); h.Call("endings.TurnOffEverything"); });
        Check("logged out, turned off and once more: nothing fails", told.Count == 0, string.Join(" / ", told));
        Check("...nor is an error said", h.Errors.IsEmpty, string.Join(" / ", h.Errors));
        FaceRecording(h);
        Captures(h);
        var stats = (string)Headless.Dll.GetType("GrabbySlappy.StatCounts", true)!.GetProperty("StatsFile", Headless.Any)!.GetValue(null)!;
        File.Delete(stats);
        h["statCounts.dirty"] = true;
        using var goes = new System.Threading.ManualResetEventSlim();
        var files = h.Get("filesAhead")!;
        // (a leash's texture still being written, longer than all of the rest takes)
        files.GetType().GetMethod("Later", Headless.Any)!.MakeGenericMethod(typeof(bool)).Invoke(files, [(Func<bool>)(() => goes.Wait(500))]);
        told = Failing(() => h.Call("Dispose"));
        Check("then unloaded: nothing fails, nobody's still at work", told.Count == 0, string.Join(" / ", told));
        Check("...the counts are written, behind a file that took its time", File.Exists(stats));
        using var face = File.Open(Path.Combine(h.Folder, "face_record.jsonl"), FileMode.Open, FileAccess.Read, FileShare.None);
        using var read = new StreamReader(face);
        Check("...the next face recording is flushed and closed", read.ReadLine()?.StartsWith("{\"session\":") == true && FaceFile(h) == null);
        using var capture = File.Open(Path.Combine(h.Folder, "climax_capture.jsonl"), FileMode.Open, FileAccess.Read, FileShare.None);
        using var faces = File.Open(Path.Combine(h.Folder, "face_capture.jsonl"), FileMode.Open, FileAccess.Read, FileShare.None);
        Check("...both captures closed on unload", h.Get("captureWriter") == null && h.Get("faceCapture") == null && faces.Length > 0);
    }
}
