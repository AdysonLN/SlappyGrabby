using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace GrabbySlappy.Tests;

// When something may be drawn in the game's picture (source/OverlayGate.cs), how trouble turns that off, how new drawing is proven. And, by
// the source's text, that all who draw there ask the gate, and that the graphics hook calls the game's own once whatever happens. What fails there: Softly.cs. No game needed.
internal static partial class Program {
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static int Main(string[] args) {
        Asking();
        Troubles();
        Resting();
        Proven();
        Source();
        Swapping();
        OwnThread();
        Neighbours();
        Layers();
        SourceSoftly();
        Built(args);
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Asking() {
        var gate = new OverlayGate();
        // (every combination: yes only when nothing's against it, and a look also needs a preview)
        var wrong = new List<string>();
        foreach(var who in Enum.GetValues<PictureFor>())
            for(var bits = 0; bits < 32; bits++) {
                bool loaded = (bits & 1) != 0, setting = (bits & 2) != 0, previews = (bits & 4) != 0, off = (bits & 8) != 0, rests = (bits & 16) != 0;
                gate.TryAgain();
                if(off) gate.TurnOff("why");
                if(rests) gate.RestTill(1001);
                var may = loaded && setting && !off && !rests && (previews || who != PictureFor.Look);
                if(gate.Ask(who, loaded, setting, previews, 1000) == OverlayGate.Answer.Yes != may) wrong.Add($"{who} {bits}");
            }
        Check("yes only when nothing's against it, all combinations", wrong.Count == 0, string.Join(", ", wrong));
        gate.TryAgain();
        Check("both previews off: no look, by the game's collision then", gate.Ask(PictureFor.Look, true, true, false, 0) == OverlayGate.Answer.PreviewsOff);
        Check("...but smoke and pours", gate.Ask(PictureFor.Effect, true, true, false, 0) == OverlayGate.Answer.Yes);
        Check("still loading: that first", gate.Ask(PictureFor.Preview, false, false, false, 0) == OverlayGate.Answer.Loading);
    }

    private static void Troubles() {
        var gate = new OverlayGate();
        long now = 1_000_000;
        OverlayGate.Answer Ask() => gate.Ask(PictureFor.Effect, true, true, true, now);

        Check("one trouble: not off", !gate.Trouble("a", now) && gate.Off == null);
        Check("...a rest after it", Ask() == OverlayGate.Answer.Resting);
        now += OverlayGate.RestFor;
        Check("...then again", Ask() == OverlayGate.Answer.Yes);
        for(var i = 0; i < OverlayGate.TroublesMost - 2; i++, now += OverlayGate.RestFor) gate.Trouble("b", now);
        Check("one short of too many: still on", gate.Off == null && Ask() == OverlayGate.Answer.Yes);
        Check("the last one turns it off, told once", gate.Trouble("c", now) && !gate.Trouble("d", now));
        now += OverlayGate.OneRowFor * 10;
        Check("...till the next start, with the reason", Ask() == OverlayGate.Answer.SessionOff && gate.Off == "c", gate.Off);
        gate.Report("an old one");
        gate.TryAgain();
        Check("try again: on at once, nothing old counted", Ask() == OverlayGate.Answer.Yes && gate.Off == null && gate.Troubles == 0 && gate.TakeProblem() == null);

        for(var i = 0; i < 50; i++, now += OverlayGate.RestFor) { gate.Trouble("e", now); if(i % 3 == 2) gate.Drawn(); }
        Check("one drawn between: never off", gate.Off == null);
        gate.TryAgain();
        for(var i = 0; i < 50; i++, now += OverlayGate.OneRowFor + 1) gate.Trouble("f", now);
        Check("one now and then: never off", gate.Off == null);
        gate.TryAgain();
        Check("one that won't change: off at once", gate.Trouble("g", now, true) && gate.Off == "g");
        Check("...no crash, and it isn't said to be one", !gate.AfterCrash);
        gate.TurnOff(OverlayGate.Crashed);
        Check("the last game went down over it: off, and that's known", gate.Off != null && gate.AfterCrash);
        gate.TryAgain();
        Check("...till it's asked for again", gate.Off == null && !gate.AfterCrash);

        gate = new OverlayGate();
        gate.Report("from the hook");
        Check("what went wrong in the hook is taken once", gate.TakeProblem() == "from the hook." && gate.TakeProblem() == null);
    }

    private static void Resting() {
        var rest = new OverlayGate.Rest();
        Check("never failed: doesn't rest", !rest.On(0) && !rest.On(1));
        rest.Start(1000);
        Check("failed: rests, then it's tried again", rest.On(1000) && rest.On(1000 + OverlayGate.Rest.For - 1) && !rest.On(1000 + OverlayGate.Rest.For) && rest.Times == 1);
        var gate = new OverlayGate();
        gate.Looks.Start(1000);
        Check("one that failed on its own leaves the rest alone", !gate.Screen.On(1000) && !gate.Smoke.On(1000) && gate.Ask(PictureFor.Look, true, true, true, 1000) == OverlayGate.Answer.Yes);
    }

    private static void Proven() {
        var marks = new List<bool>();
        var proving = new OverlayGate.Proving(marks.Add);
        void Frames(int n) { for(var i = 0; i < n; i++) proving.Frame(); }
        Frames(10);
        Check("nothing begun: nothing marked", marks.Count == 0);
        proving.Begin();
        Check("marked at once", marks.SequenceEqual(new[] { true }));
        Frames(OverlayGate.Proving.Frames - 1);
        Check("...still a frame before the last", marks.Count == 1);
        proving.Begin();
        Frames(OverlayGate.Proving.Frames - 1);
        Check("a new one (or one that failed): all of them again", marks.SequenceEqual(new[] { true, true }));
        Frames(1);
        Check("...then it's taken off, once", marks.SequenceEqual(new[] { true, true, false }));
        Frames(1000);
        Check("...for good", marks.Count == 3);
        proving.Begin();
        proving.End();
        Frames(1000);
        Check("couldn't be put in place: taken off", marks.Skip(3).SequenceEqual(new[] { true, false }));

        // (the hooks' threads: the mark never goes off while the last one begun has frames to go)
        var on = false;
        var early = 0;
        var many = new OverlayGate.Proving(value => on = value);
        var stop = false;
        var others = Enumerable.Range(0, 3).Select(_ => new Thread(() => { while(!Volatile.Read(ref stop)) many.Frame(); })).ToArray();
        foreach(var one in others) one.Start();
        for(var i = 0; i < 2000; i++) { many.Begin(); if(i % 10 == 0) Thread.Yield(); }
        Volatile.Write(ref stop, true);
        foreach(var one in others) one.Join();
        many.Begin();
        for(var i = 0; i < OverlayGate.Proving.Frames - 1; i++) { many.Frame(); if(!on) early++; }
        many.Frame();
        Check("on several threads at once: right in the end", early == 0 && !on);
    }

    // ---------------------------------------------------------------- the source's text

    private static string Read(string file, [CallerFilePath] string here = "") => File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "source", file)).Replace("\r\n", "\n");

    /// <summary>A method of the host's, from its name to its closing brace.</summary>
    private static string Method(string text, string name) {
        var from = Regex.Match(text, $@"\n    (?:private|internal) \w+ {name}\(");
        return from.Success ? text[from.Index..(text.IndexOf("\n    }\n", from.Index, StringComparison.Ordinal) + 7)] : string.Empty;
    }

    private static void Source() {
        var host = Read("Overlay.cs");
        Check("no trouble there saves or changes a setting", !Regex.IsMatch(Read("HandPreviewNative.cs") + host, @"\bSave\(|(?:config|mainConfig)\.\w+ = "));

        var asks = new Dictionary<string, string> {
            ["HandPreviewNative.cs"] = "Preview", ["HandleGhost.cs"] = "Preview", ["RpGhost.cs"] = "Preview",
            ["PropSmoke.cs"] = "Effect", ["PropPours.cs"] = "Effect", ["RpMood.cs"] = "Effect", ["RpSurface.cs"] = "Look", ["LeanPicker.cs"] = "Look", ["RpFireworks.cs"] = "Effect",
        };
        var folder = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "source");
        var found = Directory.GetFiles(folder, "*.cs").SelectMany(path => Regex.Matches(File.ReadAllText(path), @"(?<!bool )GhostHostReady\((.*?)\)")
            .Select(call => (File: Path.GetFileName(path), Asks: call.Groups[1].Value))).ToList();
        Check("all who draw or look there ask, each for what it is", found.Count == asks.Count && found.All(one => asks.TryGetValue(one.File, out var who) && one.Asks == $"now, PictureFor.{who}"),
            string.Join("; ", found.Select(one => $"{one.File} {one.Asks}")));
        Check("only the gate makes the hooks", Directory.GetFiles(folder, "*.cs").Sum(path => Regex.Matches(File.ReadAllText(path), @"\boverlay\.Start\(").Count) == 1);

        var plugin = Read("Unload.cs");
        var unload = plugin.IndexOf("    public void Dispose() {", StringComparison.Ordinal);
        var shut = plugin.IndexOf("picture.TurnOff(", Math.Max(unload, 0), StringComparison.Ordinal);
        Check("unloading: turned off before the hooks go, so none are made after", unload > 0 && shut > unload && shut < plugin.IndexOf("overlay.Dispose", unload, StringComparison.Ordinal));

        // (a new kind has one more slot, and nothing else to be told of it)
        Check("the hooks ask nothing of the plugin", !Regex.IsMatch(host + Read("HandPreviewGpu.cs") + Read("OverlaySlots.cs"), @"\bplugin\b\s*[.!?]|\bPlugin\s+\w+\s*[;,)=]"));

        Check("nor the game's camera, drawing: it's on to the next by then", !Regex.IsMatch(host + Read("HandPreviewGpu.cs"), @"ViewProjectionMatrix|CameraPosition|SmokeView|RpViewNow"));

        // (the game's own: called once, and not where an error of ours would pass it by)
        var targets = Method(host, "OnTargets");
        Check("OnTargets: ours in a guard, the game's own once after it", Regex.Matches(targets, @"original\(").Count == 1 &&
            Regex.Match(targets, @"try \{ AtTargets\(.*?\); \} catch\(Exception ex\) \{ Failed\(ex\); \}\n") is { Success: true } guard && targets.IndexOf("original(", StringComparison.Ordinal) > guard.Index + guard.Length);
        // (overlays sit on the functions for showing and resizing the picture: those are never ours. The only hook is the one in Hooks)
        Check("only the setting of targets is hooked", Regex.Matches(host, @"new GameHook<|GameHook<\w+> \w+ = new").Count == 1 && Regex.Matches(host, @"\.Make\(").Count == 1 && host.Contains("mine.Targets.Make(now.Targets,"));
        foreach(var (name, call) in new[] { ("FrameOver", "EndFrame"), ("Resizing", "LetGoOfPictures") })
            Check($"{name}: nothing gets out of it", Method(host, name).EndsWith($"{{\n        ticksSince = 0;\n        try {{ {call}(); }} catch(Exception ex) {{ Failed(ex); }}\n    }}\n"));
        // (not a step of the frame: that rests after an error, and doesn't run while we're loading)
        var start = Read("Plugin.cs");
        Check("Dalamud tells it of both, of the frame before our own drawing", start.Contains("UiBuilder.ResizeBuffers += overlay.Resizing;") &&
            start.IndexOf("UiBuilder.Draw += overlay.FrameOver;", StringComparison.Ordinal) is > 0 and var over && over < start.IndexOf("UiBuilder.Draw += frames.OnDraw;", StringComparison.Ordinal));
        var tick = Read("Frames.cs");
        Check("the tick sees to it that one ends, loading or not", tick.IndexOf("overlay.Ticked();", StringComparison.Ordinal) is > 0 and var ticked &&
            tick.LastIndexOf("void OnFrameworkUpdate(", ticked, StringComparison.Ordinal) is > 0 and var update && !tick[update..ticked].Contains("CodeReady"));
    }

    private static string Here([CallerFilePath] string here = "") => here;
}
