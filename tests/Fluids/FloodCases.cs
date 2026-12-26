using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Who can push out, how much of a falling stream is kept, and whose strings drip together.</summary>
internal static class FloodCases {
    private static void Run() {
        var h = Headless.Start();
        bool Filled(nint who) => (bool)h.Call("HeartFilled", who)!;
        var actor = (nint)42;
        var theirs = new[] { true, false };
        ((IDictionary<nint, bool[]>)h.Get("drips.gposeFilled")!)[actor] = theirs;
        Check("Push out while controlling a filled actor, empty yourself", Filled(actor) && !Filled(0));
        theirs[0] = false;
        ((bool[])h.Get("holeFilled")!)[1] = true;
        Check("Push out when full yourself: yours alone", !Filled(actor) && Filled(0));
        Headless.Answer("IClientState.IsGPosing", _ => true);
        try { Check("GPose without a target: no Push out", !Filled(0)); }
        finally { Headless.Answer("IClientState.IsGPosing", _ => false); }

        var of = Headless.Kind("Flood+FloodPoint")!;
        var stream = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(of))!;
        for(var i = 1; i <= 100; i++) h.Call("flood.FloodOut", stream, Headless.New("Flood+FloodPoint", ("Width", (float)i)));
        var left = stream.Cast<object>().Select(p => (float)Headless.Field(of, "Width")!.GetValue(p)!).ToArray();
        Check("a flood falling a long way: the newest 40 points are left, in their order", left.SequenceEqual(Enumerable.Range(61, 40).Select(i => (float)i)), string.Join(" ", left));
        Strings(h);
    }

    private static unsafe void Strings(Headless h) {
        var people = Enumerable.Range(0, 6).Select(i => Headless.Someone($"Actor {i}", i * 2, new(i, 0, 0))).ToArray();
        foreach(var p in people) GroupCases.Drawn(p.Address, p.Position);
        Headless.Around(people);
        try {
            void Ask(int i) => h.Call("strings.StringDripFor", people[i].Address, 1);
            void Step(double now) => h.Call("strings.UpdateRuns", people[0].Address, now);
            bool On(int i) => (bool)h.Call("strings.On", i == 0 ? (nint)0 : people[i].Address)!;

            Ask(2); Ask(5); Step(1);
            Check("two strings start together", On(2) && On(5));
            Ask(4); Ask(3); Step(2);
            Ask(1); Step(3);
            Check("a nearer fifth takes the farthest one's place", On(1) && On(2) && On(3) && On(4) && !On(5));
            h.Call("strings.StringDripStart", 0);
            Step(4);
            Ask(5); Step(5);
            Check("yours and the nearest three stay", On(0) && On(1) && On(2) && On(3) && !On(4) && !On(5));
            h.Call("strings.StringDripStop");
            Step(15.5);
            Check("Stop ends yours, the others end in their own time", !On(0) && On(1) && !On(2) && On(3) && !On(5));

            h.Call("strings.TipDripAfter", people[2].Address, 20.0);
            h.Call("strings.TipDripAfter", people[3].Address, 21.0);
            Step(20);
            Check("the first tip starts on time", On(2) && !On(3));
            Step(21);
            Check("both tips drip", On(2) && On(3));
            Headless.Around(people[0], people[1], people[2]);
            Step(22);
            Check("only the one who left stops dripping", On(2) && !On(3));
            Ask(1);
            h.Call("strings.TipDripAfter", (nint)0, 23.0);
            h.Call("strings.CleanString");
            Step(24);
            Check("clean clears active and pending strings", !On(0) && !On(1) && !On(2));
        } finally {
            foreach(var what in new[] { "IEnumerable`1.GetEnumerator", "IEnumerable.GetEnumerator" }) StandIn.Answers.TryRemove(what, out _);
        }
    }
}
