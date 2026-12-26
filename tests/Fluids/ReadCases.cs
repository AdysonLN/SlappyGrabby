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

        // (which device they go to)
        (string, bool) Goes(string ours, string wanted, string standard) => ((string, bool))Headless.Dll.GetType("GrabbySlappy.AudioSessions", true)!.GetMethod("From", Headless.Any)!
            .Invoke(null, [ours, wanted, new HashSet<string> { "pad", "headset called Xbox" }, () => standard])!;
        Check("the game's sound on another device: there", Goes("a", "b", "a") == ("b", true) && Goes("pad", "b", "a") == ("b", true));
        Check("...on ours, not found, or none of ours open: no move", Goes("a", "a", "b") == ("a", false) && Goes("a", "", "b") == ("", false) && Goes("", "b", "a") == ("b", false));
        Check("ours on a controller: to the default", Goes("pad", "", "a") == ("a", true));
        Check("...which is that one itself: it stays, not opened again every few seconds", !Goes("headset called Xbox", "", "headset called Xbox").Item2 && !Goes("pad", "", "").Item2);

        // (its clips)
        var clips = Headless.Field(h.Get("sounds")!.GetType(), "Clips")!.GetValue(h.Get("sounds"))!;
        float[]? Clip(string method, string name) => (float[]?)clips.GetType().GetMethod(method, Headless.Any)!.Invoke(clips, [name]);
        Check("a clip asked for: not in this frame", Clip("Of", "clip_click") == null);
        Check("...there soon, and kept", Soon(() => Clip("Of", "clip_click") is { Length: > 0 }) && ReferenceEquals(Clip("Of", "clip_click"), Clip("Of", "clip_click")));
        clips.GetType().GetMethod("Ahead", Headless.Any)!.Invoke(clips, ["shutter"]);
        Check("one read ahead: there the first time", Clip("Of", "shutter") is { Length: > 0 });
        clips.GetType().GetMethod("Ahead", Headless.Any)!.Invoke(clips, ["invented"]);
        Check("one that isn't there: nothing, read ahead or asked for", Clip("Of", "invented") == null);
        object? Take() { var player = h.Get("soundPlayer")!; return player.GetType().GetMethod("SoundClip", Headless.Any)!.Invoke(player, ["moan_soft_2"]); }
        Check("a voice's take: once its voice is read, as long as it says", Take() == null && Soon(() => Take() is float[] { Length: 37044 }));
        var names = ((IEnumerable<string>)clips.GetType().GetMethod("Names", Headless.Any)!.Invoke(null, null)!).ToList();
        var empty = names.Where(n => clips.GetType().GetMethod("ReadClip", Headless.Any)!.Invoke(null, [n]) is not float[] { Length: > 0 }).ToList();
        Check($"all {names.Count} clips in the dll can be read", names.Count > 0 && empty.Count == 0, string.Join(", ", empty));
    }
}
