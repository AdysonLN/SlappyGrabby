using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Who can push out, and how much of a falling stream is kept.</summary>
internal static class FloodCases {
    private static void Run() {
        var h = Headless.Start();
        bool Filled(nint who) => (bool)h.Call("HeartFilled", who)!;
        var actor = (nint)42;
        var theirs = new[] { true, false };
        ((IDictionary<nint, bool[]>)h.Get("gposeFilled")!)[actor] = theirs;
        Check("Push out while controlling a filled actor, empty yourself", Filled(actor) && !Filled(0));
        theirs[0] = false;
        ((bool[])h.Get("holeFilled")!)[1] = true;
        Check("Push out when full yourself: yours alone", !Filled(actor) && Filled(0));
        Headless.Answer("IClientState.IsGPosing", _ => true);
        try { Check("GPose without a target: no Push out", !Filled(0)); }
        finally { Headless.Answer("IClientState.IsGPosing", _ => false); }

        var of = Headless.PluginType.GetNestedType("FloodPoint", Headless.Any)!;
        var stream = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(of))!;
        for(var i = 1; i <= 100; i++) h.Call("FloodOut", stream, Headless.New("FloodPoint", ("Width", (float)i)));
        var left = stream.Cast<object>().Select(p => (float)Headless.Field(of, "Width")!.GetValue(p)!).ToArray();
        Check("a flood falling a long way: the newest 40 points are left, in their order", left.SequenceEqual(Enumerable.Range(61, 40).Select(i => (float)i)), string.Join(" ", left));
    }
}
