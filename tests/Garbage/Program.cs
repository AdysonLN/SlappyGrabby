using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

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
        FontAfterThrow();
        ZoomAfterThrow();
        BubbleWithPopup();
        return failed == 0 ? 0 : 1;
    }

    private static void BubbleWithPopup() {
        var free = Headless.Kind("PropBubbles")!.GetMethod("BubbleWindowFree", Headless.Any)!.CreateDelegate<Func<bool, Func<ImGuiHoveredFlags, bool>, bool>>();
        // (the mouse stays over the bubble. Until it takes input its window has NoInputs)
        var input = false;
        var covered = false;
        bool Hovered(ImGuiHoveredFlags flags) => (flags & ImGuiHoveredFlags.AllowWhenBlockedByPopup) != 0 &&
            (covered ? (flags & ImGuiHoveredFlags.AnyWindow) != 0 : input);
        var changes = 0;
        for(var frame = 0; frame < 6; frame++) {
            var next = free(true, Hovered);
            if(next != input) changes++;
            input = next;
        }
        Case("Effects open, the bubble takes input once and keeps it", input && changes == 1);
        covered = true;
        Case("Effects open, another window over the bubble keeps the mouse", !free(true, Hovered));
    }

    private static void FontAfterThrow() {
        // (the icon font's scope, with the font we have outside the game)
        var scope = Headless.Kind("SharpFonts")!.GetMethod("Icon", Headless.Any)!.ReturnType;
        var ui = ImGui.GetCurrentContext();
        var before = ui.FontStack.Size;
        var pushed = false;
        try {
            using var font = (IDisposable)Activator.CreateInstance(scope, new object[] { ImGui.GetFont() })!;
            pushed = ui.FontStack.Size == before + 1;
            throw new InvalidOperationException();
        } catch(InvalidOperationException) { }
        Case("a throw while drawing gives back the font", pushed && ui.FontStack.Size == before);
    }

    private static void ZoomAfterThrow() {
        var scale = Headless.Kind("WindowScale")!;
        var current = Headless.Field(scale, "uiZoom")!;
        IDisposable At(float zoom) => (IDisposable)Activator.CreateInstance(scale.GetNestedType("WindowZoom", Headless.Any)!, new object[] { zoom })!;
        using var outer = At(1.25f);
        var changed = false;
        try {
            using var inner = At(1.5f);
            changed = (float)current.GetValue(null)! == 1.5f;
            throw new InvalidOperationException();
        } catch(InvalidOperationException) { }
        Case("a throw while drawing restores the previous zoom", changed && (float)current.GetValue(null)! == 1.25f);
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
        Standing(all);
        Out(all);
        return all;
    }

    /// <summary>Forty props put down, half of them a pair's, nobody throwing: what's thrown and falls looks at them, and leaves nothing. And told
    /// where they are, as in each frame that something's on its way.</summary>
    private static void Standing(List<(string Part, long Bytes)> all) {
        var at = new Vector3(100, 5, 80);
        var h = Headless.Start();
        IPlayerCharacter me = Headless.Someone("Testa Probe", 0, at);
        Headless.Around(me);
        Body.Give(me.Address, at);
        for(var until = Environment.TickCount64 + 20_000; !(bool)h.Call("propPack.Ready")! && Environment.TickCount64 < until;) System.Threading.Thread.Sleep(20);
        var (take, scene) = (h.Its("props").GetType().GetMethod("Equip", Headless.Any)!, h.Call("props.SceneNow")!);
        var put = scene.GetType().GetMethod("Put", [typeof(long), typeof(Vector3), typeof(float)])!;
        var types = new[] { "rp_highball", "rp_cup", "rp_can_cola", "rp_whiskey", "rp_lighter" };
        for(var i = 0; i < 40; i++) {
            object?[] a = [me.Address, -1, types[i % types.Length], 1f, null, (nint)Convert.ToInt64(h.Call("propBench.RpTestFree"))];
            var item = take.Invoke(h.Its("props"), a) ?? throw new InvalidOperationException($"{a[2]}: {a[4]}");
            put.Invoke(scene, [Convert.ToInt64(Of(Of(item, "P"), "Id")), at + new Vector3(i % 8 * .4f, 0, 1 + i / 8 * .4f), 0f]);
            if(i % 2 == 1) { Headless.Set(item, "Test", false); Headless.Set(item, "From", "TESTPAL22"); Headless.Set(item, "Key", $"theirs{i}"); }
        }
        h["lastDt"] = 1 / 60f;
        foreach(var (list, name, method, on) in new[] { ("UiOn", "rp tumble", "UpdateRpTumble", h.Its("throwing")), ("one flies", "what stands there", "RpRunSet", h.Its("tumbling")) })
            all.Add(($"40 props | {list} | {name}", Count(on.GetType().GetMethod(method, Headless.Any)!.CreateDelegate<Action>(on))));
        // (it leaves before all that while you aren't drawn)
        Case("40 props: you're there, all of it's looked at", h.Get("tumbling.rpStoodWas") is Vector3 stood && stood == at && ((IDictionary)h.Get("tumbling.rpRun.Things")!).Count == 40);
    }

    /// <summary>Eight of yours out: a glass in one hand, a cigarette burning in the other, six put down. What looks at them in the UI's part of a frame.
    /// (Posing them: tests/Props, that has a body, models and a camera for it.)</summary>
    private static unsafe void Out(List<(string Part, long Bytes)> all) {
        var at = new Vector3(100, 5, 80);
        // (the game's camera: what it's asked for is where that's kept)
        var place = (nint*)NativeMemory.AllocZeroed(16);
        *place = (nint)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
        var camera = (Camera*)NativeMemory.AllocZeroed((nuint)sizeof(Camera));
        CameraManager.Instance()->Cameras[0] = camera;
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position = at + new Vector3(0, 2.2f, -3.5f);
        Headless.Answer("IGameGui.ScreenToWorld", args => { args[1] = at + new Vector3(0, .1f, 1); return true; });   // (the mouse on what's put down)
        var h = Headless.Start();
        IPlayerCharacter me = Headless.Someone("Testa Probe", 0, at);
        Headless.Around(me);
        Body.Give(me.Address, at);
        for(var until = Environment.TickCount64 + 20_000; !(bool)h.Call("propPack.Ready")! && Environment.TickCount64 < until;) System.Threading.Thread.Sleep(20);
        h["lastDt"] = 1 / 60f;
        var (take, scene) = (h.Its("props").GetType().GetMethod("Equip", Headless.Any)!, h.Call("props.SceneNow")!);
        var put = scene.GetType().GetMethod("Put", [typeof(long), typeof(Vector3), typeof(float)])!;
        object Taken(int side, string type) {
            object?[] a = [me.Address, side, type, 1f, null, (nint)0];
            return take.Invoke(h.Its("props"), a) ?? throw new InvalidOperationException($"{type}: {a[4]}");
        }
        Taken(0, "rp_wine");
        Headless.Set(Of(Taken(1, "rp_burn_cigarette"), "P"), "Lit", true);
        foreach(var (type, i) in new[] { "rp_highball", "rp_cup", "rp_can_cola", "rp_whiskey", "rp_lighter", "rp_ashtray" }.Select((t, i) => (t, i)))
            put.Invoke(scene, [Convert.ToInt64(Of(Of(Taken(-1, type), "P"), "Id")), at + new Vector3(i * .4f - 1, 0, 1), 0f]);
        string[] steps = ["rp props", "rp tumble", "leans and tipsy", "sign handles", "prop bubbles", "prop offers"];
        // (a bubble comes up by the clock, and what's written of it then goes by how far it is: counted once it stands)
        try { Frame("8 props", h, [], ["prop bubbles"]); } catch(Exception) { }
        System.Threading.Thread.Sleep(2500);
        var from = all.Count;
        Frame("8 props", h, all, steps);
        Case("8 props: all there still, each step ran", ((ICollection)h.Get("props.items")!).Count == 8 && all.Count - from == steps.Length, $"{((ICollection)h.Get("props.items")!).Count} there, {string.Join(", ", all.Skip(from).Select(a => a.Part))}");
    }
    private static object Of(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on)!;

    private static void Frame(string scene, Headless h, List<(string, long)> all, string[]? only = null) {
        var lists = h.Get("frames.frameLists")!;
        foreach(var list in new[] { "Tick", "Bones", "Drawn", "UiFirst", "UiOn" }) {
            var its = lists.GetType().GetProperty(list, Headless.Any)!;
            foreach(var step in (Array)Headless.Field(its.PropertyType, "steps")!.GetValue(its.GetValue(lists))!) {
                if(only != null && !only.Contains((string)Headless.Field(step.GetType(), "Name")!.GetValue(step)!)) continue;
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
