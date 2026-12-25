using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Sounds read beside the frames: one that couldn't be is tried again.</summary>
internal static class ReadCases {
    private static void Run() {
        var said = new List<string>();
        var sets = new ReadAgain<string>((name, ex) => said.Add($"{name} {ex?.Message ?? "none"}"));
        var reads = 0;
        Func<string?> read = () => { reads++; throw new IOException("invented"); };
        string? Of(double now) => sets.Of("one", now, () => read());
        Of(0);
        Check("can't be read: said", Soon(() => { Of(0); return said.Count > 0; }) && said is ["one invented"], string.Join(", ", said));
        for(var t = 0.0; t < 5; t += 0.5) Of(t);
        Check("...left alone for a while", reads == 1, reads);
        read = () => null;
        Check("...tried again: not there, said too", Soon(() => { Of(5); return said.Count > 1; }) && said[1] == "one none", string.Join(", ", said));
        read = () => "it";
        for(var t = 5.0; t < 15; t += 0.5) if(Of(t) != null) Check("...for twice as long", false, t);
        Check("...and there: kept from then on", Soon(() => Of(15) == "it") && Of(16) == "it" && said.Count == 2);

        // (the plugin's own, out of the dll)
        var h = Headless.Start();
        var set = Headless.Dll.GetManifestResourceNames().First(n => n.StartsWith("GrabbySlappy.Sounds.dps_") && n.EndsWith(".txt"))["GrabbySlappy.Sounds.".Length..^4];
        var sound = Headless.New("DemoSound", ("Id", "res:" + set), ("Label", "invented"));
        Check($"a set of the plugin's own ({set}): read", Soon(() => h.Call("DemoTakesOf", sound) != null));
        var none = Headless.New("DemoSound", ("Id", "res:invented"), ("Label", "invented"));
        h.Call("DemoTakesOf", none);
        Check("one that isn't there: nothing", h.Call("DemoTakesOf", none) == null);
    }
}
