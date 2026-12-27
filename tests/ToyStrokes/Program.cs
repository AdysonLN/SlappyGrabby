using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

// A stroker's strokes (ToyStroke, source/ToyMixer.cs) on made-up motions, 60 frames a second. No game needed.
internal static class Program {
    private const double Frame = 1 / 60.0;
    private static int failed;

    private static void Check(string what, bool ok, string saw) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {saw}");
        if(!ok) failed++;
    }

    /// <summary>The least and most it goes to between two times, and the biggest step from frame to frame.</summary>
    private static (float Low, float High, float Step) Run(ToyStroke stroke, Func<double, double> metres, double from, double to, double countFrom) {
        float low = 1f, high = 0f, step = 0f, last = float.NaN;
        for(var t = from; t < to; t += Frame) {
            var at = stroke.Follow((float)metres(t), t);
            if(t >= countFrom) {
                low = MathF.Min(low, at);
                high = MathF.Max(high, at);
                if(!float.IsNaN(last)) step = MathF.Max(step, MathF.Abs(at - last));
            }
            last = at;
        }
        return (low, high, step);
    }

    private static Func<double, double> Wave(double middle, double range, double perMinute) => t => middle + range / 2 * Math.Sin(t * perMinute / 60 * 2 * Math.PI);

    private static int Main() {
        // (the one reported: an animation moving 3 cm of the shaft)
        foreach(var (cm, rate) in new[] { (3.0, 60.0), (3.0, 120.0), (12.0, 60.0), (3.0, 10.0) }) {
            var (low, high, _) = Run(new ToyStroke(0), Wave(0.09, cm / 100, rate), 0, 30, 10);
            Check($"{cm:0} cm at {rate:0} a minute goes the whole length", low < 0.03f && high > 0.97f, $"{low:0.00} to {high:0.00}");
        }
        {
            var (low, high, _) = Run(new ToyStroke(0), Wave(0.09, 0.002, 180), 0, 20, 10);
            Check("a 2 mm tremble stays one", high - low < 0.15f, $"{low:0.00} to {high:0.00}");
        }
        {
            var (low, _, _) = Run(new ToyStroke(0), _ => 0.09, 0, 20, 10);
            Check("kept still, in: deep", low > 0.99f, $"{low:0.00}");
        }
        {
            var stroke = new ToyStroke(0);
            var (_, high, _) = Run(stroke, _ => 0, 0, 5, 0);
            Check("never in: out, and not going", high == 0f && !stroke.In, $"{high:0.00}, in {stroke.In}");
        }
        {
            var stroke = new ToyStroke(0);
            Run(stroke, Wave(0.09, 0.12, 60), 0, 15, 0);
            var (low, high, _) = Run(stroke, Wave(0.09, 0.03, 60), 15, 30, 21);
            Check("from long strokes to short ones: the whole length again", low < 0.03f && high > 0.97f, $"{low:0.00} to {high:0.00}");
        }
        {
            // (the first strokes: no quicker than the ones once it's going)
            var going = Run(new ToyStroke(0), Wave(0.09, 0.03, 60), 0, 20, 10).Step;
            var first = Run(new ToyStroke(0), Wave(0.09, 0.03, 60), 0, 5, 0).Step;
            Check("the start: no jump", first <= going * 1.6f, $"{first:0.000} a frame, {going:0.000} once going");
        }
        {
            var bad = new ToyStroke(0);
            Check("not a number: out", bad.Follow(float.NaN, 0) == 0f && float.IsFinite(bad.Follow(0.05f, 0.1)), "0");
        }
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        var opening = Headless.Kind("ToyMaths")!.GetMethod("SleeveOpening", Headless.Any)!.CreateDelegate<Func<float, float, float>>();
        foreach(var (length, travel, want) in new[] { (0, 0, 0), (8, -3, 8), (35, 10, 12), (42, 40, 12), (120, 0, 90), (120, 50, 70), (120, 150, 12) }) {
            var at = opening(length / 1000f, travel / 1000f) * 1000f;
            Check($"sleeve on {length} mm, travel {travel} mm", MathF.Abs(at - want) < .001f, $"{at} mm (wanted {want})");
        }
        OwnToys();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed;
    }

    // (a bad address: the link has its mixer, but there's no way to a server)
    private static void OwnToys() {
        var self = Headless.Someone("Me", 0, default);
        var other = Headless.Someone("Other", 2, default);
        Headless.Around(self, other);
        var h = Headless.Start();
        h["Enabled"] = h["ToysOn"] = true;
        h["ToysUrl"] = "no server";
        h["ToysMax"] = 0.5f;
        h["ToysDepthStrength"] = 0.6f;
        h["ToysPlapsStrength"] = 0.8f;
        h["ToysSlapsStrength"] = 0.4f;
        h.Call("toysFrame.Update");
        var link = h.Get("ownToys.toyLink")!;
        object Of(string name) => Headless.Field(link.GetType(), name)!.GetValue(link)!;
        var loop = (Task)Of("loop");
        var ended = loop.Wait(TimeSpan.FromSeconds(5));
        var (connected, status) = ((bool, string))h.Call("ownToys.ToyStatus")!;
        Check("a bad address ends the loop quietly", ended && !connected && status.StartsWith("Not connected"), status);

        // (keep the notes fresh and the pulses at their first level, however long the checks take)
        var clock = (Stopwatch)h.Get("clock")!;
        clock.Stop();
        ((Stopwatch)Of("clock")).Reset();
        var mixer = Of("mixer");
        float Level(bool impact = false, bool depth = false, bool slap = false, bool remote = false) =>
            (float)mixer.GetType().GetMethod("Level")!.Invoke(mixer, [0d, impact, depth, slap, remote])!;
        float Position() => (float)mixer.GetType().GetMethod("Depth")!.Invoke(mixer, [0d])!;
        void Is(string what, float saw, float want) => Check(what, MathF.Abs(saw - want) < 1e-5f, $"{saw} (wanted {want})");

        var (me, pal) = (self.Address, other.Address);
        var impact = Enum.Parse(Headless.Kind("ToyHit")!, "Plap");
        var slap = Enum.Parse(Headless.Kind("ToyHit")!, "Slap");
        h.Call("ownToys.ToyHitNote", impact, me, pal, 1.5f);   // (given is off)
        h.Call("ownToys.ToyHitNote", impact, pal, me, 0.75f);
        h.Call("ownToys.ToyHitNote", slap, pal, me, 1f);
        h.Call("ownToys.ToyDepthNote", pal, me, 0.8f);
        h.Call("ownToys.ToyDepthNote", pal, me, 0.2f);
        h.Call("ownToys.ToyStrokeNote", pal, me, 0, 0.05f);
        h["remoteToyFelt"] = 0.7f;
        h["toyPosing.wand.wandToyTaken"] = 0.9f;
        h["toyPosing.wand.wandToyTicks"] = clock.ElapsedTicks;
        h.Call("toysFrame.Update");
        Is("only the impact taken, at half speed", Level(impact: true), 0.27f);
        Is("the slap on its own", Level(slap: true), 0.14f);
        Is("deepest this frame", Level(depth: true), 0.24f);
        Is("the stroke goes unscaled", Position(), 0.5f);
        Is("the wand over the remote", Level(remote: true), 0.45f);
        Is("all together, the strongest", Level(true, true, true, true), 0.45f);

        h["toyPosing.wand.wandToyTicks"] = clock.ElapsedTicks - Stopwatch.Frequency;
        h["ToysDepthGiven"] = true;
        nint prop = 123;
        var holders = (ConcurrentDictionary<nint, nint>)h.Get("toyPosing.toyPropHolders")!;
        holders[prop] = me;
        h.Call("ownToys.ToyStrokeNote", prop, pal, 2, 0.09f);
        holders[prop] = pal;
        h.Call("toysFrame.Update");
        Is("the remote once the wand is quiet", Level(remote: true), 0.35f);
        Is("the stroke counts for whoever held the toy then", Level(depth: true), 0.27f);
        Is("the first spot still drives the stroker", Position(), 0.5f);

        holders[prop] = me;
        h.Call("ownToys.ToyDepthNote", prop, pal, 1f);
        holders[prop] = pal;
        h["ToysWandTaken"] = false;
        h["toyPosing.wand.wandToyGiven"] = 0.8f;
        h["toyPosing.wand.wandToyTicks"] = clock.ElapsedTicks;
        h.Call("toysFrame.Update");
        Is("the depth counts for the holder then too", Level(depth: true), 0.3f);
        Is("with both wand directions off, the remote alone", Level(remote: true), 0.35f);
        h["ToysWandGiven"] = true;
        h.Call("toysFrame.Update");
        Is("only the wand given", Level(remote: true), 0.4f);

        h.Call("ownToys.TestToys");
        Is("the test button reaches every route at the maximum", Level(), 0.5f);
        Is("the test button drives the stroker too", Position(), 1f);
        h.Call("ownToys.ToyHitNote", impact, pal, me, 1.5f);
        h.Call("ownToys.StopToys");
        Is("stop clears the mixer", Level(true, true, true, true), 0f);
        Is("stop clears the position", Position(), 0f);
        h.Call("toysFrame.Update");
        Is("stop discarded the hit still in the queue", Level(impact: true), 0f);

        // (stand in for a loop that takes a moment to finish once asked to stop)
        var cancel = (CancellationTokenSource)Of("cancel");
        var leaving = Task.Delay(Timeout.Infinite, cancel.Token).ContinueWith(_ => Task.Delay(50), TaskScheduler.Default).Unwrap();
        Headless.Set(link, "loop", leaving);
        h.Call("ownToys.ShutdownToys");
        Check("unloading waits for the link", leaving.IsCompletedSuccessfully && h.Get("ownToys.toyLink") == null, leaving.Status.ToString());
        CommandKeys(h);
        PressedOnce(h);
        StopKey(h);
    }

    private static void CommandKeys(Headless h) {
        const int a = (int)Dalamud.Game.ClientState.Keys.VirtualKey.A;
        const int ctrl = (int)Dalamud.Game.ClientState.Keys.VirtualKey.CONTROL;
        const int shift = (int)Dalamud.Game.ClientState.Keys.VirtualKey.SHIFT;
        h["CarryKey"] = a;
        h["TailDragKey"] = ctrl;
        h["GroupKey"] = 0x300;   // (Ctrl + Shift)
        h.Call("keys.NoteCombos");
        var asked = 0;   // (with no target, both commands ask for one and stop)
        Headless.Answer("ITargetManager.Target", _ => { asked++; return null; });
        Headless.Answer("IKeyState.IsVirtualKeyValid", _ => true);
        void Frame(params int[] held) {
            Headless.Answer("IKeyState.Item", args => held.Contains(Convert.ToInt32(args[0])));
            h.Call("commandKeys.Update");
        }
        foreach(var off in new[] { "keys.typingNow", "keys.keysOff" }) {
            asked = 0;
            h[off] = true;
            Frame(a, ctrl);
            h[off] = false;
            Frame(a, ctrl);
            Check($"held through {off}: no command", asked == 0, $"{asked}");
            Frame();
            Frame(a, ctrl);
            Frame(a, ctrl);
            Check("pressed again: both commands once", asked == 2, $"{asked}");
            Frame();
        }
        asked = 0;
        Frame(ctrl, shift);
        Check("Ctrl + Shift leaves the command on Ctrl alone", asked == 0, $"{asked}");
        Frame();
        h["CarryKey"] = 0;
        h["keys.Capturing"] = 13;
        Frame();
        Frame(a);
        h["CarryKey"] = a;
        h["keys.Capturing"] = 0;
        Frame(a);
        Check("a command's key just set, still held: no command", asked == 0, $"{asked}");
        Frame();
        Frame(a);
        Check("...let go of and pressed: the command", asked == 1, $"{asked}");
        Frame();
        StandIn.Answers.TryRemove("ITargetManager.Target", out _);
    }

    /// <summary>The keys that do something once a press: held as typing ends, or as they've just been set, that's no press.</summary>
    private static void PressedOnce(Headless h) {
        const int key = (int)Dalamud.Game.ClientState.Keys.VirtualKey.B;
        var (down, told) = (false, 0);
        Headless.Answer("ITargetManager.Target", _ => null);
        Headless.Answer("IKeyState.IsVirtualKeyValid", _ => true);
        Headless.Answer("IKeyState.Item", args => down && Convert.ToInt32(args[0]) == key);
        foreach(var print in new[] { "IChatGui.Print", "IChatGui.PrintError" }) Headless.Answer(print, _ => { told++; return null; });
        h["LipKissToggle"] = h["ToyMotionToggle"] = true;
        foreach(var (setting, tick, state) in new (string, Action, Func<object?>)[] {
            ("HandLockKey", () => h.Call("handModes.UpdateHandLock"), () => h.Get("handModes.handLock")),
            ("UpDownMirrorKey", () => h.Call("handModes.UpdateUpDownMirror"), () => h.Get("handModes.upDownMirror")),
            ("HoldHandsKey", () => h.Call("holdHandsKey.Tick"), () => told),
            ("LetGoKey", () => h.Call("letGo.UpdateKey"), () => h.Get("letGo.Count")),
            ("UndressKey", () => h.Call("undressControls.UpdateUndressKey"), () => told),
            ("LipKissKey", () => h.Call("kissControls.LipKissKeyHeld"), () => h.Get("kissControls.lipKissOn")),
            ("ToyMotionKey", () => { ((int[])h.Get("toybox.toyInHand")!)[0] = 0; h.Call("toybox.UpdateToybox", false); }, () => h.Get("toybox.toyMotionLatched")),
        }) {
            void Frame(bool held) { down = held; tick(); }
            h[setting] = key;
            Frame(false);
            foreach(var (what, name, on, off) in new (string, string, object, object)[] { ("typing ends", "keys.typingNow", true, false), ("it's been set", "keys.Capturing", 1, 0), ("keys work again", "keys.keysOff", true, false) }) {
                var before = state();
                h[name] = on;
                Frame(true);
                h[name] = off;
                Frame(true);
                Check($"{setting}, held as {what}: no press", Equals(state(), before), $"{before} -> {state()}");
                before = state();
                Frame(false);
                Frame(true);
                Check("...pressed again: once", !Equals(state(), before), $"{before} -> {state()}");
                Frame(false);
            }
            h[setting] = 0;
        }
        ((int[])h.Get("toybox.toyInHand")!)[0] = -1;
        foreach(var answer in new[] { "ITargetManager.Target", "IChatGui.Print", "IChatGui.PrintError" }) StandIn.Answers.TryRemove(answer, out _);
    }

    private static void StopKey(Headless h) {
        const int key = (int)Dalamud.Game.ClientState.Keys.VirtualKey.A;
        const int aim = 0x100 | key;   // (Ctrl + A)
        const int plain = (int)Dalamud.Game.ClientState.Keys.VirtualKey.F9;
        var (down, held) = (true, key);
        Headless.Answer("IKeyState.IsVirtualKeyValid", _ => true);
        Headless.Answer("IKeyState.Item", args => down && Convert.ToInt32(args[0]) == held);
        h["ToysStopKey"] = key;
        bool On() => (bool)Headless.Field(Headless.SettingsType, "ToysOn")!.GetValue(h.Settings)!;
        bool Ordinary() => (bool)h.Call("keys.Down", key)!;
        Check("the key on its own", Ordinary(), "A");
        h["keys.typingNow"] = true;
        Check("typing keeps ordinary keys off", !Ordinary(), "A");
        h["keys.Capturing"] = 17;
        h.Call("toysFrame.Update");
        var captured = On();
        h["keys.Capturing"] = 0;
        h.Call("toysFrame.Update");
        Check("setting the stop key and keeping it held leaves toys on", captured && On(), $"on {On()}");
        down = false;
        h.Call("toysFrame.Update");
        down = true;
        h.Call("toysFrame.Update");
        Check("a letter that's typed is no press", On(), $"on {On()}");
        h["keys.typingNow"] = false;
        h.Call("toysFrame.Update");
        Check("nor is it, still held as the typing ends", On(), $"on {On()}");
        h["keys.typingNow"] = true;
        var counts = new[] { key, 0x200, 0x200 | key, 0x0D, 0x25, 0x100, 0x400, aim, 0x400 | key, plain, 0x200 | plain, 0x05 }.Select(combo => (bool)h.Call("keys.StopsWhileTyping", combo, 0)! ? 1 : 0);
        Check("typing: A, Shift, Shift + A, Enter, Left don't count, Ctrl, Alt, with either, F9 and a side button do", string.Concat(counts) == "000001111111", string.Concat(counts));
        var altGr = new[] { 0x100, 0x400, 0x100 | key, 0x400 | key, 0x500, 0x500 | key }.Select(combo => (bool)h.Call("keys.StopsWhileTyping", combo, 0x500)! ? 1 : 0);
        Check("typing with Ctrl and Alt both down (AltGr): only a key that has both counts", string.Concat(altGr) == "000011", string.Concat(altGr));
        (down, held) = (false, plain);
        h["ToysStopKey"] = plain;
        h.Call("toysFrame.Update");
        down = true;
        Headless.Answer("IClientState.IsGPosing", _ => true);
        h.Call("toysFrame.Update");
        Check("a fresh press of a key that types nothing stops toys while typing in GPose", !On(), $"on {On()}");
        h["ToysStopKey"] = held = key;

        h["keys.typingNow"] = false;
        h["keys.phoneAimClaim"] = aim;
        Check("the phone keeps the ordinary key off", !Ordinary(), "Ctrl + A");
        h["keys.keysOff"] = true;
        h["Enabled"] = false;
        h["ToysOn"] = true;
        down = false;
        h.Call("toysFrame.Update");
        Check("plugin off, no press: disconnected, toys still wanted", On() && h.Get("ownToys.toyLink") == null, $"on {On()}");
        var kept = true;
        Headless.Answer("IKeyState.Item", args => {
            kept &= (bool)h.Get("keys.keysOff")! && (int)h.Get("keys.phoneAimClaim")! == aim;
            return Convert.ToInt32(args[0]) == key;
        });
        h.Call("toysFrame.Update");
        Check("the stop key works with the plugin off and leaves the other keys alone", !On() && kept && h.Get("ownToys.toyLink") == null, $"on {On()}, kept {kept}");
        h.Call("ownToys.ShutdownToys");
    }
}
