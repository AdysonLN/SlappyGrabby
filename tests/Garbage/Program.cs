using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace GrabbySlappy.Tests;

// What each part of a frame (source/Frame.cs) leaves for the garbage collector when there's little or nothing to do: the built
// GrabbySlappy.dll, started outside the game (tests/Contracts/Headless.cs), its parts run one by one, their own bytes counted - not what
// the stand-ins for Dalamud make. Nobody has a skeleton here, so what's done with one isn't in it: that's the game's to show.
//   dotnet run            today's Debug build against garbage.txt: no part may leave more than is written there
//   dotnet run -- write   writes garbage.txt: once a part leaves less
//   dotnet run -- show <dll>   the numbers of another build
internal static class Program {
    private const int Before = 40, Frames = 41;   // (run first, then counted: the middle one of them - what's done once a second isn't every frame's)
    private static int failed;

    internal static void Case(string what, bool good, string why = "") {
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(good || why == "" ? "" : ": " + why)}");
        if(!good) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(args is ["show", var other] ? other : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        var now = Everything();
        if(args is ["show", ..]) { foreach(var (part, bytes) in now) Console.WriteLine($"{part} | {bytes}"); return 0; }
        var file = Path.Combine(Headless.Meta("Here"), "garbage.txt");
        if(args is ["write"]) {
            File.WriteAllLines(file, new[] { "# What each part of a frame may leave for the garbage collector, bytes a frame: scene | list | step | bytes. Not in here: nothing.",
                "# Written by \"dotnet run --project tests/Garbage -- write\", once one leaves less. \"parts\": how many ran." }
                .Concat(now.GroupBy(n => n.Part.Split(" | ")[0]).Select(g => $"{g.Key} | parts | {g.Count()}")).Concat(now.Where(n => n.Bytes > 0).Select(n => $"{n.Part} | {n.Bytes}")));
            return 0;
        }
        var most = File.ReadAllLines(file).Where(l => l.Length > 0 && l[0] != '#').ToDictionary(l => l[..l.LastIndexOf(" | ")], l => long.Parse(l[(l.LastIndexOf(" | ") + 3)..]));
        foreach(var scene in now.GroupBy(n => n.Part.Split(" | ")[0])) {
            var more = scene.Where(n => n.Bytes > most.GetValueOrDefault(n.Part)).Select(n => $"{n.Part} leaves {n.Bytes} bytes, {most.GetValueOrDefault(n.Part)} at most").ToList();
            Case($"{scene.Key}: {scene.Count()} parts of a frame, {scene.Sum(n => n.Bytes)} bytes", more.Count == 0, string.Join("; ", more));
            // (one that has begun to throw isn't counted any more, and would pass whatever it leaves)
            var ran = most.GetValueOrDefault($"{scene.Key} | parts");
            Case($"{scene.Key}: none of them has dropped out", scene.Count() >= ran && ran > 0, $"{scene.Count()} ran, {ran} in garbage.txt - one throws now, or is gone (then: write)");
        }
        foreach(var n in now) if(n.Bytes < most.GetValueOrDefault(n.Part)) Console.WriteLine($"{n.Part} is below its limit: {n.Bytes}, {most[n.Part]} in garbage.txt");
        Pieces.Look();
        return failed == 0 ? 0 : 1;
    }

    private static List<(string Part, long Bytes)> Everything() {
        IPlayerCharacter me = Headless.Someone("Testa Probe", 0, new(100, 5, 80)), pal = Headless.Someone("Proba Secunda", 2, new(101, 5, 80));
        Headless.Around(me, pal);
        Gui();
        var all = new List<(string, long)>();
        Frame("alone", Headless.Start(), all);
        // (a pair there, in a DPS with you: nothing of theirs held, no sign, no prop)
        var h = Headless.Start();
        ((IDictionary)h.Get("remotes")!)["TESTAPAL22"] = Headless.New("RemotePlayer", ("Uid", "TESTAPAL22"), ("Owner", pal.Address));
        h.Going("Dps", "dpsNow", [new object[] { pal.Address, me.Address, 0, Headless.New("DpsHole") }]);
        Frame("a pair", h, all);
        // (what that pair's told of you, by who writes it: looked at some 30 times a second, mostly with nothing new in it.
        // Each number costs 24 bytes till what writes it has been compiled for good, as in the game: DPS leaves nothing by then)
        var text = new System.Text.StringBuilder(4096);
        foreach(var part in (Array)Headless.Field(h.Its("stateOut").GetType(), "<parts>P")!.GetValue(h.Its("stateOut"))!) {
            var write = (Action<System.Text.StringBuilder, int>)part.GetType().GetProperty("Write")!.GetValue(part)!;
            all.Add(($"your state | {part.GetType().GetProperty("Name")!.GetValue(part)}", Math.Max(0, Count(() => write(text.Clear(), 0)))));
        }
        return all;
    }

    private static void Frame(string scene, Headless h, List<(string, long)> all) {
        var lists = h.Get("frameLists")!;
        foreach(var list in new[] { "Tick", "Skins", "Bones", "Drawn", "UiFirst", "UiOn" }) {
            var its = lists.GetType().GetProperty(list, Headless.Any)!;
            foreach(var step in (Array)Headless.Field(its.PropertyType, "steps")!.GetValue(its.GetValue(lists))!) {
                var run = (Action)Headless.Field(step.GetType(), "Run")!.GetValue(step)!;
                // (what asks the game itself for something throws: there's none. Nothing to count)
                try { all.Add(($"{scene} | {list} | {Headless.Field(step.GetType(), "Name")!.GetValue(step)}", Count(run))); } catch(Exception) { }
            }
        }
    }

    private static long Count(Action run) {
        for(var i = 0; i < Before; i++) run();
        var each = new long[Frames];
        for(var i = 0; i < Frames; i++) {
            var (from, others) = (GC.GetAllocatedBytesForCurrentThread(), StandIn.Bytes);
            run();
            each[i] = GC.GetAllocatedBytesForCurrentThread() - from - (StandIn.Bytes - others);
        }
        Array.Sort(each);
        return each[Frames / 2];
    }

    /// <summary>Somewhere to draw: nothing of it is seen.</summary>
    private static unsafe void Gui() {
        ImGui.SetCurrentContext(ImGui.CreateContext());
        var io = ImGui.GetIO();
        (io.DisplaySize, io.DeltaTime) = (new(1920, 1080), 1 / 60f);
        io.Handle->IniFilename = null;
        byte* pixels = null;
        int width = 0, height = 0;
        io.Fonts.AddFontDefault();
        io.Fonts.GetTexDataAsRGBA32(0, &pixels, &width, &height);
        ImGui.NewFrame();
    }
}
