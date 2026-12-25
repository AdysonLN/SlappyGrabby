using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

/// <summary>The connection turned off: what it ran on is let go of, once it's done with it, and nothing asked of it after that throws.</summary>
internal static class SyncOff {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var of = Headless.PluginType.GetNestedType("SyncClient", Headless.Any)!;
        object? Do(object client, string method, params object?[] args) => of.GetMethod(method, Headless.Any)!.Invoke(client, args);
        bool LetGo(object client) {
            for(var from = Stopwatch.StartNew(); from.ElapsedMilliseconds < 10_000; Thread.Sleep(5))
                try { _ = ((CancellationTokenSource)Headless.Field(of, "cancel")!.GetValue(client)!).Token; } catch(ObjectDisposedException) { return true; }
            return false;
        }
        foreach(var started in new[] { false, true }) {
            var what = started ? "started" : "never started";
            var client = Activator.CreateInstance(of)!;
            // (nobody listens there: it's refused, and tried again)
            if(started) Do(client, "Start", Headless.Dll.GetType("GrabbySlappy.SyncEndpoint")!.GetMethod("Parse", Headless.Any)!.Invoke(null, ["wss://127.0.0.1:1/ws"]), "invented");
            Do(client, "Send", "{}");
            Do(client, "Dispose");
            try { Do(client, "Send", "{}"); Do(client, "Dispose"); } catch(TargetInvocationException ex) { wrong.Add($"{what}: asked again: {ex.InnerException!.Message}"); }
            if(!LetGo(client)) wrong.Add($"{what}: not let go of");
            else try { Do(client, "Send", "{}"); Do(client, "Dispose"); } catch(TargetInvocationException ex) { wrong.Add($"{what}: asked after that: {ex.InnerException!.Message}"); }
            if(!((Task)Headless.Field(of, "running")!.GetValue(client)!).IsCompletedSuccessfully) wrong.Add($"{what}: it ended with an error, or not at all");
        }
        check("the sync connection turned off lets go of all it had", wrong, "so it does");
    }
}