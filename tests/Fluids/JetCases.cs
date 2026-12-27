using System.Diagnostics;
using System.Linq;
using System.Text;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

internal static class JetCases {
    private static void Run() {
        var people = Enumerable.Range(0, 17).Select(i => Headless.Someone($"Actor {i}", i * 2, default)).ToArray();
        Headless.Around(people);
        var h = Headless.Start();
        h["CumOn"] = true;
        var actor = people[1].Address;
        h["scene.actorAddresses"] = new[] { actor };
        var clock = (Stopwatch)h.Get("clock")!;
        clock.Stop();
        try {
            var now = clock.Elapsed.TotalSeconds;
            bool Milk(nint who, double after = 0) => (bool)h.Call("jets.JetFlowing", who, true, now + after)!;
            string Said() {
                var text = new StringBuilder();
                h.Call("jets.FluidSyncState", text);
                return text.ToString();
            }

            var before = Said();
            h.Call("jets.StartJet", actor, true);
            h.Call("jets.RunStart", people[2].Address, true);   // (a pair's start)
            Check("their jets leave your message alone", Milk(actor) && Milk(people[2].Address) && !Milk(0) && Said() == before);
            h.Call("jets.MilkByHand", (nint)0, 1);
            Check("by hand sends the side", Said().EndsWith(",1]"), Said());
            h.Call("jets.StartJet", (nint)0, true);
            foreach(var p in people.Skip(3)) h.Call("jets.RunStart", p.Address, false);
            Check("making room keeps yours, counted once and on both sides", Milk(0) && Said().StartsWith(",\"lq\":[0,1,0,0,") && Said().EndsWith(",0]"), Said());
            Check("all three stop flowing at the same time", new[] { (nint)0, actor, people[2].Address }.All(w => Milk(w, 4.5) && !Milk(w, 4.7)));
            h.Call("jets.FluidStop");
            Check("stopping yours leaves theirs alone", !Milk(0) && Milk(actor) && Milk(people[2].Address));
        } finally {
            clock.Start();
            foreach(var what in new[] { "IEnumerable`1.GetEnumerator", "IEnumerable.GetEnumerator" }) StandIn.Answers.TryRemove(what, out _);
        }
    }
}
