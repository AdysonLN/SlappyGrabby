using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace GrabbySlappy.Tests;

/// <summary>The IPC gates (source/IpcGates.cs): what each answers from the game's thread and from another, in and out of GPose, and when something
/// goes wrong in it - as before they had an owner. Each is there once, and gone once we are.</summary>
internal static class Gates {
    private const string Thread = "IFramework.IsInFrameworkUpdateThread", Posing = "IClientState.IsGPosing", People = "IObjectTable.Length";
    private static readonly (string Name, bool Here, bool Posing, string? Broken)[] Whens = [
        ("another thread", false, false, null), ("another thread, GPose", false, true, null), ("game's thread", true, false, null), ("game's thread, GPose", true, true, null),
        ("which thread fails", true, true, Thread), ("who's there fails", true, true, People),
    ];

    /// <summary>"when | gate = its answer", each with the same made-up arguments.</summary>
    public static SortedDictionary<string, string> Answers() {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach(var (when, here, posing, broken) in Whens) {
            Headless.Around(Headless.Someone("Testa Probe", 0, new(100, 5, 80)), Headless.Someone("Proba Secunda", 1, new(101, 5, 80)));
            var h = Headless.Start();
            h.Setting("Enabled", true);
            h.Setting("DpsOn", true);
            Headless.Answer(Thread, _ => here);
            Headless.Answer(Posing, _ => posing);
            if(broken != null) Headless.Answer(broken, _ => throw new InvalidOperationException("made to fail"));
            foreach(var (name, (_, answers)) in h.Ipc.ToArray()) if(answers != null) found[$"{when} | {name}"] = Ask(answers);
            // (the one that changes something to be seen from outside)
            h.Setting("DpsOn", false);
            Ask(h.Ipc["GrabbySlappy.Dps.TurnOn"].Answers!);
            found[$"{when} | DPS on, after GrabbySlappy.Dps.TurnOn"] = Show.Value(Headless.SettingsType.GetField("DpsOn")!.GetValue(h.Settings));
        }
        Headless.Answer(Thread, _ => false);
        Headless.Answer(Posing, _ => false);
        Headless.Around();
        return found;
    }

    private static string Ask(Delegate gate) {
        try {
            var told = Show.Value(gate.DynamicInvoke(gate.Method.GetParameters().Select(p => Given(p.ParameterType)).ToArray()));
            return told.Length <= 300 ? told : $"{told[..60]}... {Contract.Hash(told)}";
        } catch(TargetInvocationException ex) { return "! " + ex.InnerException!.Message; }
    }

    private static object Given(Type type) => type == typeof(int) ? 1 : type == typeof(float) ? 1.5f : type == typeof(bool) ? true : type == typeof(string) ? "{}"
        : type == typeof(int[]) ? new[] { 0, 1 } : type == typeof(string[]) ? new[] { "TESTAPAL22" } : throw new NotSupportedException(type.Name);

    public static void Run(Action<string, IReadOnlyList<string>, string> check, IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> ipc) {
        var now = Answers();
        check("each IPC gate answers as before, from any thread and with something wrong", before.Keys.Union(now.Keys).Where(k => before.GetValueOrDefault(k, "not there") != now.GetValueOrDefault(k, "gone"))
            .Select(k => $"{k} = {now.GetValueOrDefault(k, "gone")}, was {before.GetValueOrDefault(k, "not there")}").ToArray(), $"{now.Count} answers");

        var h = Headless.Start();
        // (GrabbySlappy.Dps.IsOn = function ..., not what it was asked: GrabbySlappy.Dps.IsOn() = false)
        var known = ipc.Where(i => !i.Key.Contains('(') && !i.Value.StartsWith("event ")).ToDictionary(i => i.Key, i => i.Value.StartsWith("function ") ? "Func" : "Action");
        check("each IPC gate is registered once", h.IpcSaid.Select(s => s.Name).Concat(known.Keys).Distinct().Where(n => (known.ContainsKey(n) && h.IpcSaid.Count(s => s == ("Register" + known[n], n)) != 1) || h.IpcSaid.Count(s => s.Name == n) != 1).ToArray(), $"{known.Count} gates");

        var registered = h.IpcSaid.Select(s => ("Un" + char.ToLowerInvariant(s.How[0]) + s.How[1..], s.Name)).ToArray();
        h.IpcSaid.Clear();
        h.IpcStuck = "GrabbySlappy.Gpose.Links";   // (one that fails: the others go all the same)
        h.Call("StopIpc");
        check("...and taken back once, the last first, also when one of them fails", h.IpcSaid.SequenceEqual(registered.Reverse()) ? [] : [string.Join(", ", h.IpcSaid)], $"{registered.Length} gates");
        h.IpcSaid.Clear();
        h.Call("StopIpc");
        check("...and not again", h.IpcSaid.Select(s => s.ToString()).ToArray(), "none left");

        // (asked every frame by whoever calls it)
        h = Headless.Start();
        var speed = (Func<float>)h.Ipc["GrabbySlappy.Dps.Speed"].Answers!;
        for(var i = 0; i < 100; i++) speed();
        var from = GC.GetAllocatedBytesForCurrentThread();
        for(var i = 0; i < 100; i++) speed();
        var left = GC.GetAllocatedBytesForCurrentThread() - from;
        check("an IPC call leaves nothing for the garbage collector", left == 0 ? [] : [$"{left} bytes in 100 calls"], "0 bytes");
        WithActors(check);
    }

    private static void WithActors(Action<string, IReadOnlyList<string>, string> check) {
        var me = Headless.Someone("Self", 0, default);
        var pair = Headless.Someone("Other", 1, default);
        var a = Headless.Someone("First", 201, new(100, 5, 80));
        var b = Headless.Someone("Second", 202, new(104, 5, 80));
        Headless.Around(me, pair, a, b);
        var h = Headless.Start();
        Body.Give(a.Address, a.Position);
        Body.Give(b.Address, b.Position);
        (h["Enabled"], h["DpsOn"], h["FaceStrength"]) = (true, true, .5f);
        const int Oral = 2, Rim = 3, LeftStroke = 6, LeftFinger = 8, Carry = 11, Hold = 12, Balloon = 14;
        var wrong = new List<string>();
        void Check(string what) { check(what, wrong, "as asked"); wrong.Clear(); }
        object? Answer(string gate, params object[] args) => h.Ipc["GrabbySlappy." + gate].Answers!.DynamicInvoke(args);
        void Expect(string gate, object expected, params object[] args) {
            var answer = Show.Value(Answer(gate, args));
            if(answer != Show.Value(expected)) wrong.Add($"{gate} {Show.Value(args)} gave {answer}, expected {Show.Value(expected)}");
        }
        void Number(string gate, int actor, string key, float expected) {
            if(Answer(gate, actor) is not string { Length: > 0 } json || !JsonSerializer.Deserialize<JsonElement>(json).TryGetProperty(key, out var value) || value.GetSingle() != expected)
                wrong.Add($"{gate} for {actor} didn't give {key} = {expected}");
        }
        void Timing(bool posed, bool timed) {
            var by = h.Call("animationSync.AnimByOther", a.Address)!;
            if(!Equals(Headless.PairValue(by, "Posed"), posed) || !Equals(Headless.PairValue(by, "Timed"), timed) || !Equals(Headless.PairValue(by, "Speed"), timed))
                wrong.Add($"posed {posed}, timed {timed} gave {by}");
        }

        void Poses() {
            // (both hands on one actor: the pair stays marked until the last goes)
            Expect("Dps.Pose.Add", true, 202, 201, 3);
            Expect("Dps.Pose.Add", true, 202, 201, 4);
            Expect("Dps.Pose.Remove", true, 202, 201, 3);
            Timing(true, false);
            Answer("Dps.Pose.Clear");
            Timing(false, false);

            Expect("Gpose.Link.Add", 0, 201, 202, LeftFinger, 0);
            Expect("Gpose.Links", new[] { (201, 202, LeftFinger, 0) });
            Expect("Dps.Pose.Pairs", new[] { (202, 201, 3) });
            Answer("Gpose.ExternalTiming", true);
            Timing(false, true);
            Answer("Gpose.ExternalTiming", false);
            Timing(false, false);
            Expect("Gpose.Link.Remove", true, 201, 202, LeftFinger);
            Expect("Dps.Pose.Pairs", Array.Empty<(int, int, int)>());
            Check("IPC keeps the two orders of a hand and who times it");

            // (no frame between removing a link and putting the same spot back)
            Expect("Dps.Pose.Add", true, 202, 201, 3);
            Expect("Gpose.Links", new[] { (201, 202, LeftStroke, 0) });
            Expect("Gpose.Link.Add", 0, 201, 202, Rim, 0);
            Expect("Dps.Pose.Add", true, 202, 201, 2);
            Expect("Gpose.Links", new[] { (201, 202, Rim, 0) });
            Answer("Dps.Pose.Clear");
            Expect("Dps.Pose.Add", true, 202, 201, 2);
            Expect("Gpose.Links", new[] { (202, 201, Oral, 0) });
            Answer("Dps.Pose.Clear");
            Check("Dps.Pose.Add keeps the kind only while the link is active");
        }

        void Links() {
            Expect("Gpose.Link.Add", 3, 201, 200, Carry, 0);
            Expect("Gpose.Link.Add", 6, 201, 202, Carry, -1);
            Expect("Gpose.Link.Add", 0, 201, 202, Carry, 1);
            Expect("Gpose.Link.Add", 0, 201, 202, Hold, 1);
            Expect("Gpose.Link.Add", 0, 201, 202, Balloon, 0);
            Expect("Gpose.Link.SetOptions", true, 201, 202, Carry, """{"way":3,"nudgeLeft":5,"unknown":1}""");
            Expect("Gpose.Link.SetOptions", false, 201, 202, Carry, "{");
            Expect("Gpose.Link.SetOptions", false, 201, 202, Carry, """{"way":0,"turn":false}""");
            Expect("Gpose.Link.Options", """{"way":3,"nudgeLeft":2,"nudgeUp":0,"nudgeForward":0,"tip":0,"turn":0,"roll":0}""", 201, 202, Carry);
            Expect("Gpose.Links", new[] { (201, 202, Carry, 3), (201, 202, Hold, 1), (201, 202, Balloon, 0) });
            Answer("Gpose.Link.Clear");
            Expect("Gpose.Links", Array.Empty<(int, int, int, int)>());
            Check("IPC lists every link and rejects a bad edit as a whole");
        }

        void Actors() {
            // (the two palms are only known after the bone update)
            var points = (Func<int, int, int, (bool Ok, float Fx, float Fy, float Fz, float Tx, float Ty, float Tz)>)h.Ipc["GrabbySlappy.Gpose.Link.AlignPoints"].Answers!;
            if(points(201, 202, Hold) != default) wrong.Add("points before measuring");
            var lineup = ((Array)h.Get("frames.frameLists.Bones.steps")!).Cast<object>().Single(s => Equals(Headless.PairValue(s, "Name"), "lineup: bodies"));
            ((Action)Headless.PairValue(lineup, "Run")!)();
            var seen = points(201, 202, Hold);
            if(!seen.Ok || !(Math.Abs(seen.Fx - 100) < 1 && Math.Abs(seen.Tx - 104) < 1)) wrong.Add($"palms came back as {seen}");
            Check("IPC gives each actor's palm after the bone update");

            Expect("Gpose.Actor.Settings", "", 200);
            Expect("Gpose.Actor.SetSettings", false, 200, "{}");
            Expect("Gpose.Actor.SetSettings", true, 201, """{"faceStrength":9}""");
            Expect("Gpose.Actor.SetSettings", false, 201, "{");
            Expect("Gpose.Actor.SetSettings", false, 201, """{"faceStrength":0,"faceDrool":1}""");
            Number("Gpose.Actor.Settings", 201, "faceStrength", 1.5f);
            Number("Gpose.Actor.Settings", 202, "faceStrength", .5f);
            Expect("Gpose.Actor.SetCrouch", true, 201, .375f);
            Expect("Gpose.Actor.SetCrouch", false, 201, float.NaN);
            Number("Gpose.Actor.State", 201, "crouch", .375f);
            Expect("Gpose.Actor.CleanUp", true, 201);
            Expect("Gpose.Actor.CleanUp", false, 200);
            Check("IPC changes only the actor asked for");

            Expect("Gpose.Actor.SetSettings", true, 201, """{"pussyInsideLeft":0.1,"anusInsideLeft":0.1,"measuredSpots":{"anusInside":[0.1,0,0]}}""");
            Number("Gpose.Actor.Settings", 201, "pussyInsideLeft", .1f);
            Number("Gpose.Actor.Settings", 201, "anusInsideLeft", 0f);
            Check("IPC keeps a point set by hand and leaves the measured one to the body");
        }

        void Changes() {
            var notices = 0;
            h["ipcChanged"] = StandIn.Make<Dalamud.Plugin.Ipc.ICallGateProvider<object>>(new Dictionary<string, StandIn.Answer> {
                ["SendMessage"] = (_, _) => { notices++; return null; }
            });
            void Tick(int expected) {
                h.Call("IpcGposeTick");
                if(notices != expected) wrong.Add($"Gpose.Changed sent {notices} times, expected {expected}");
            }
            Headless.Answer(Posing, _ => false);
            Tick(0);
            Headless.Answer(Posing, _ => true);
            Tick(1);
            h.Call("Save");
            Tick(1);
            h["FaceStrength"] = .75f;
            h.Call("Save");
            Tick(2);
            Expect("Gpose.Actor.SetSettings", true, 201, """{"faceStrength":1}""");
            Tick(3);
            Tick(3);
            Check("IPC reports the first GPose settings, then only changes to yours or an actor's");
        }

        void Live() {
            // (both ways at the same spot: the one ended is gone even before the next frame)
            h.Going("Dps", "dpsNow", new object[] { me.Address, pair.Address, 2, Headless.New("DpsHole") }, new object[] { pair.Address, me.Address, 2, Headless.New("DpsHole") });
            Expect("Dps.Live.Pairs", new[] { (0, 1, 2, false), (1, 0, 2, false) });
            Expect("Dps.Live.End", true, 1, 2, true);
            Expect("Dps.Live.End", false, 1, 2, true);
            Expect("Dps.Live.Pairs", new[] { (0, 1, 2, false) });
            Check("IPC ends just one live DPS at once");

            Expect("Dps.SetSpeed", true, 1.236f);
            Expect("Dps.SetSpeed", false, float.NaN);
            Expect("Dps.Speed", 1.24f);
            h["hearts.heartCan"] = 4;
            Expect("Heart.State", 4);
            Expect("Heart.Press", false, 0);
            Expect("Heart.Press", false, 34);
            Expect("Heart.Press", true, 2);
            if(h.Get("hearts.heartPressed") is not 4) wrong.Add("the wrong heart button was queued");
            Check("IPC rounds speed to a percent and queues only an available heart button");
        }

        void Guests() {
            Expect("Dps.Pose.Add", false, 201, 0, 1);
            Expect("Gpose.Actor.CleanUp", false, 201);
            Answer("Actors.Guests", new[] { 201, 1 });
            Expect("Dps.Pose.Add", true, 201, 0, 1);
            Expect("Dps.Pose.Pairs", new[] { (201, 0, 1) });
            Expect("Gpose.Actor.CleanUp", true, 201);
            Expect("Gpose.Actor.CleanUp", false, 0);
            Check("out of GPose, a DPS can be posed with another plugin's own character");

            // (told or not: a real player is asked, never posed)
            Expect("Dps.Pose.Add", false, 201, 1, 1);
            Expect("Dps.Pose.Add", false, 1, 0, 1);
            Expect("Dps.Pose.Add", false, 201, 202, 1);
            Check("...and never with a real player, or one it didn't tell of");

            Answer("Dps.Pose.Clear");
            Answer("Actors.Guests", Array.Empty<int>());
            Expect("Dps.Pose.Add", false, 201, 0, 1);
            Check("...nor once it's let go of");
        }

        Headless.Answer(People, _ => 203);   // (the empty places before GPose count too)
        Headless.Answer(Thread, _ => true);
        try {
            Guests();
            Headless.Answer(Posing, _ => true);
            Poses();
            Links();
            Actors();
            Changes();
            Headless.Answer(Posing, _ => false);
            Live();
        } finally {
            Headless.Answer(Thread, _ => false);
            Headless.Answer(Posing, _ => false);
            Headless.Around();
        }
    }
}
