using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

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
        check("each IPC gate is registered once", h.IpcSaid.Select(s => s.Name).Concat(known.Keys).Distinct().Where(n => h.IpcSaid.Count(s => s == ("Register" + known.GetValueOrDefault(n), n)) != 1 || h.IpcSaid.Count(s => s.Name == n) != 1).ToArray(), $"{known.Count} gates");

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
    }
}
