using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

/// <summary>Somebody's body for the arms, seconds of work on several cores: what's being made of it for the mouse alone is stopped once the grab keys
/// are up or the mouse has gone to somebody else, and only then. Stopped, it's asked for anew.</summary>
internal static class ArmBodiesStop {
    private const nint Them = 5, Another = 6;

    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Headless.Start();
        var arms = h.Get("arms")!;
        var asked = (IDictionary)h.Get("arms.armScenesAsked")!;
        var pair = asked.GetType().GetGenericArguments()[1];

        // (one step of the frame at a time: what the mouse is on, the keys, whose bodies the hands need)
        void Case(string what, bool stops, bool ahead, (nint On, bool Keys, bool Hand, int Wait)[] steps) {
            using var stop = new CancellationTokenSource();
            var making = new TaskCompletionSource();
            asked[Them] = Activator.CreateInstance(pair);
            Headless.Set(arms, "armPointed", ((nint)Them, Environment.TickCount64 - 1000));
            Headless.Set(arms, "armAhead", ahead ? ((nint)Them, stop) : null);
            Headless.Set(arms, "armMaking", making.Task);
            void Frame(nint on, bool keys, bool hand) => h.Call("arms.UpdateArmBodies", (nint)0, hand ? new List<(nint, bool)> { (Them, false) } : new List<(nint, bool)>(), on, keys);
            foreach(var (on, keys, hand, wait) in steps) {
                Frame(on, keys, hand);
                Thread.Sleep(wait);
            }
            var stopped = stop.IsCancellationRequested;
            if(stopped != stops) wrong.Add($"{what}: {(stopped ? "stopped" : "goes on")}");
            making.SetResult();
            Frame(0, false, false);
            if(asked.Contains(Them) == stopped) wrong.Add($"{what}: {(stopped ? "stopped, and never asked for again" : "made, and made once more")}");
            if(Headless.Field(arms.GetType(), "armAhead")!.GetValue(arms) != null) wrong.Add($"{what}: still taken for one that's being made");
            asked.Remove(Them);
        }

        Case("the mouse stays on them", false, true, [(Them, true, false, 0), (Them, true, false, 0)]);
        Case("the keys go up", true, true, [(Them, true, false, 0), (Them, false, false, 0)]);
        Case("the keys go up, a hand on them", false, true, [(Them, false, true, 0)]);
        Case("the keys go up, it's for a hand from the start", false, false, [(Them, false, false, 0)]);
        Case("the mouse on nobody", false, true, [(0, true, false, 300), (0, true, false, 0)]);
        Case("the mouse passes over another", false, true, [(Another, true, false, 0), (Them, true, false, 0)]);
        Case("the mouse stays on another", true, true, [(Another, true, false, 300), (Another, true, false, 0)]);
        check("a body made for the mouse alone is stopped when that's no longer on them", wrong, "7 cases");
    }
}
