using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace GrabbySlappy.Tests;

// Hooks put on and taken off with the game's drawing on another thread (source/HookOriginal.cs): the crash of 23 Dec 2026, a
// cigarette's last smoke. A made-up hook that goes through Dalamud's own steps, each call let in at the worst moment - the real
// one rewrites code that's running, and now and then that alone brings the test down. No game needed.
internal static class Program {
    private const int Soon = 100, Late = 5000;   // (ms: long enough to see it wait; it's stuck)
    private static int failed;

    private static void Check(string what, bool ok, string saw) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {saw}");
        if(!ok) failed++;
    }

    /// <summary>What the game calls: its own function, or the hook's while that's on.</summary>
    private sealed class GameFunction {
        public int Reached;
        public volatile Action? Hook;
        public void Own() => Interlocked.Increment(ref Reached);
        public void Call() => (Hook ?? Own)();
    }

    /// <summary>As Dalamud's (ReloadedHook): on and off again in the constructor, and no asking it for the game's own once it's gone.</summary>
    private sealed class DalamudHook : IDisposable {
        private readonly GameFunction function;
        private bool gone;
        public Action Original => gone ? throw new ObjectDisposedException(nameof(DalamudHook)) : function.Own;

        public DalamudHook(GameFunction function, Action detour, Action whileOn, bool fails = false) {
            this.function = function;
            function.Hook = detour;
            whileOn();
            function.Hook = null;
            if(fails) throw new InvalidOperationException("couldn't be made");
        }

        public void Dispose() { function.Hook = null; gone = true; }
    }

    /// <summary>One call of the game's from its own thread.</summary>
    private sealed class DrawingCall {
        private readonly Thread thread;
        public Exception? Error;
        public DrawingCall(GameFunction function) {
            thread = new Thread(() => { try { function.Call(); } catch(Exception ex) { Error = ex; } }) { IsBackground = true };
            thread.Start();
        }
        public bool Through(int ms) => thread.Join(ms);
    }

    private static string Say(DrawingCall call, GameFunction function) => $"{(call.Error == null ? "no error" : call.Error.GetType().Name)}, the game's own ran {function.Reached} times";

    private static int Main(string[] args) {
        {
            // (as it was: the crash itself. This one not failing, the ones after it would show nothing)
            var game = new GameFunction();
            DalamudHook? hook = null;
            DrawingCall? call = null;
            hook = new DalamudHook(game, () => hook!.Original(), () => { call = new DrawingCall(game); call.Through(Late); });
            Check("(asking the hook itself, as before, crashes)", call!.Error is NullReferenceException, Say(call, game));
        }
        {
            var game = new GameFunction();
            var original = new HookOriginal<Action>();
            DrawingCall? call = null;
            var early = false;
            var hook = new DalamudHook(game, () => original.Wait()!(), () => { call = new DrawingCall(game); early = call.Through(Soon); });
            original.Set(hook.Original);
            var through = call!.Through(Late);
            Check("a call while the hook's being made waits for it, and goes through once", !early && through && call.Error == null && game.Reached == 1, Say(call, game));
        }
        {
            // (in our code when the hook's taken off: the game's own is still there for it)
            var game = new GameFunction();
            var original = new HookOriginal<Action>();
            using ManualResetEventSlim inside = new(), go = new();
            Action detour = () => { inside.Set(); go.Wait(); original.Wait()!(); };
            var hook = new DalamudHook(game, detour, () => { });
            original.Set(hook.Original);
            game.Hook = detour;   // (enabled)
            var call = new DrawingCall(game);
            var met = inside.Wait(Late);
            hook.Dispose();
            go.Set();
            var through = call.Through(Late);
            Check("a call on its way as the hook's taken off still goes through", met && through && call.Error == null && game.Reached == 1, Say(call, game));
        }
        {
            var game = new GameFunction();
            var original = new HookOriginal<Action>();
            DrawingCall? call = null;
            try { _ = new DalamudHook(game, () => original.Wait()?.Invoke(), () => { call = new DrawingCall(game); call.Through(Soon); }, fails: true); }
            catch(InvalidOperationException) { original.Fail(); }
            Check("a hook that couldn't be made leaves nobody waiting", call!.Through(Late) && call.Error == null, Say(call, game));
        }
        Source(args.Length > 0 ? args[0] : typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Source").Value!);
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed;
    }

    /// <summary>(What needs the game to run: only read, so it doesn't come back unseen.)</summary>
    private static void Source(string folder) {
        foreach(var name in new[] { "HandPreviewNative.cs", "RenderOrder.cs", "WalkWithPair.cs", "PhoneLookAt.cs" }) {
            var bad = File.ReadLines(Path.Combine(folder, name)).Where(line => line.Contains("Hook!.Original") || line.Contains("mine!.Original") || line.Contains("Interop.HookFromAddress<") || line.Contains("Interop.HookFromSignature<")).ToArray();
            Check($"{name}: hooks made with Hooked(), the game's own from HookOriginal", bad.Length == 0, bad.Length == 0 ? "all" : bad[0].Trim());
        }
        // (taken off when unused, a smoke's last wisps put them on and took them off every frame)
        var off = Directory.GetFiles(folder, "*.cs").SelectMany(file => File.ReadLines(file)
            .Where(line => line.Contains("nativeGhostHost?.Dispose(") || line.Contains("nativeGhostHost.Dispose(") || line.Contains("nativeGhostHost = null"))
            .Select(line => $"{Path.GetFileName(file)}: {line.Trim()}")).ToArray();
        Check("the graphics hooks are taken off only as the plugin's unloaded", off is ["Plugin.cs: Step(() => nativeGhostHost?.Dispose());"], string.Join(" | ", off));
    }
}
