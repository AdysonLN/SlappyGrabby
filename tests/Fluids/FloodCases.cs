using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>The stream of a flood, let out point by point and nothing landing: as long as it may be, it loses its far end.</summary>
internal static class FloodCases {
    private static void Run() {
        var h = Headless.Start();
        var of = Headless.PluginType.GetNestedType("FloodPoint", Headless.Any)!;
        var stream = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(of))!;
        for(var i = 1; i <= 100; i++) h.Call("FloodOut", stream, Headless.New("FloodPoint", ("Width", (float)i)));
        var left = stream.Cast<object>().Select(p => (float)Headless.Field(of, "Width")!.GetValue(p)!).ToArray();
        Check("a flood falling a long way: the newest 40 points are left, in their order", left.SequenceEqual(Enumerable.Range(61, 40).Select(i => (float)i)), string.Join(" ", left));
    }
}
