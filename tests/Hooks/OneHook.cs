using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using Dalamud.Hooking;

namespace GrabbySlappy.Tests;

// One hook of ours (GameHook in source/GameHooks.cs), and those on the bone update, one in front of the other (RenderOrder.cs), on a
// game of a few lines (Game.cs).
internal static class OneHook {
    private static Dalamud Interop => Plugin.Interop;
    private static Said Log => Plugin.Log;
    private static nint free = 0x2000;

    /// <summary>A hook, the function it's for, and a detour that adds a hundred to what the game says.</summary>
    private sealed class Ours {
        internal readonly GameHook<Func<int>> Hook = new("a test");
        internal readonly nint At = free++;
        internal int Mine;
        internal int Detour() { Mine++; return 100 + (Hook.Original?.Invoke() ?? 0); }
        internal bool Ready(double now) => Hook.Ready(now, () => At, Detour);
        internal int Hooks => Interop.On<Func<int>>(At).Count();
        internal Hook<Func<int>> Last => Interop.On<Func<int>>(At).Last();
        internal int Call() => Game.Call(At);
    }

    internal static void Run(Action<string, bool, object?> check) {
        void Check(string what, bool ok, object? saw = null) => check(what, ok, saw);
        {
            var one = new Ours();
            Check("a hook made: on, ours is run, the game's own through it", one.Ready(0) && one.Hook.IsOn && one.Call() == 107);
            Check("made twice: there once", one.Ready(0) && one.Hooks == 1, one.Hooks);
            one.Hook.Rest();
            Check("off for now: the game's own alone, the hook still there", !one.Hook.IsOn && one.Call() == 7 && !one.Last.Gone);
            Check("...on again: the same one", one.Ready(0) && one.Hooks == 1 && one.Call() == 107);
            one.Hook.Off();
            Check("given back: gone", one.Last.Gone && !one.Hook.IsOn && one.Call() == 7);
            one.Hook.Off();
            one.Hook.Rest();
            Check("...twice: nothing more to it", one.Last.Gone);
            Check("...a call still on its way through gets the game's own", one.Detour() == 107);
            Check("...made anew", one.Ready(0) && one.Hooks == 2 && one.Call() == 107);
            one.Hook.Off();
        }
        {
            var one = new Ours();
            var there = false;
            bool Ready(double now) => one.Hook.Ready(now, () => there ? one.At : 0, one.Detour);
            Check("no address yet: not now, nothing said, asked again at once", !Ready(0) && Log.Errors.Count == 0 && (there = true) && Ready(0));
            one.Hook.Off();
        }
        {
            var one = new Ours();
            Interop.Fails = "no room";
            Check("it can't be made: not now", !one.Ready(0) && !one.Hook.IsOn);
            Check("...said once, with its name and why", Log.Errors.Count == 1 && Log.Errors[0] == "[hook] a test couldn't be hooked, tried again in 5 s: no room", string.Join(" / ", Log.Errors));
            Interop.Fails = null;
            Check("...left alone for a while", !one.Ready(4.9) && one.Hooks == 0 && Log.Errors.Count == 1);
            Check("...then made", one.Ready(5) && one.Call() == 107);
            one.Hook.Off();
        }
        {
            var one = new Ours();
            Log.Errors.Clear();
            var looked = 0;
            bool Ready(double now, bool found) => one.Hook.Ready(now, () => { looked++; return found ? one.At : throw new InvalidOperationException("moved"); }, one.Detour);
            Check("the function isn't found: looked for again after an hour, not before", !Ready(0, false) && !Ready(3599, true) && looked == 1 && Ready(3600, true), $"{looked} looks");
            one.Hook.Off();
        }
        {
            var one = new Ours();
            Log.Errors.Clear();
            Interop.Then = hook => ((Hook<Func<int>>)hook).EnableFails = true;
            Check("made, and can't be turned on: given back, not left half there", !one.Ready(0) && one.Last.Gone && Log.Errors.Count == 1);
            Interop.Then = null;
            Check("...made anew later", one.Ready(5) && one.Hooks == 2 && one.Call() == 107);
            one.Hook.Off();
        }
        {
            var one = new Ours();
            Log.Errors.Clear();
            Interop.Then = made => { var hook = (Hook<Func<int>>)made; hook.EnableFails = hook.DisableFails = true; };
            Check("can't be turned on, nor off: given back all the same", !one.Ready(0) && one.Last.Gone);
            Interop.Then = null;
            Check("...made anew later, not off for good", one.Ready(5) && one.Hooks == 2 && one.Call() == 107, string.Join(" / ", Log.Errors));
            one.Hook.Off();
        }
        {
            // (Dalamud turns it on for a moment while it makes it, and the game calls it on another thread)
            var one = new Ours();
            var got = 0;
            Thread? game = null;
            var waited = false;
            Interop.During = detour => {
                game = new Thread(() => got = ((Func<int>)detour)()) { IsBackground = true };
                game.Start();
                waited = !game.Join(100);
                one.Hook.Off();   // (given back while that call waits: nothing's there yet)
            };
            Check("a call while it's made waits for the game's own", one.Ready(0) && waited);
            Interop.During = null;
            Check("...given back meanwhile: it still gets it", game!.Join(5000) && got == 107, got);
            one.Hook.Off();
            Check("...and nothing's left on the game", one.Last.Gone);
        }
        {
            var one = new Ours();
            using ManualResetEventSlim inside = new(), on = new();
            var hook = new GameHook<Func<int>>("another test");
            hook.Ready(0, () => one.At, () => { inside.Set(); on.Wait(5000); return hook.Original?.Invoke() ?? 0; });
            var got = 0;
            var game = new Thread(() => got = Game.Call(one.At)) { IsBackground = true };
            game.Start();
            inside.Wait(5000);
            hook.Off();
            on.Set();
            Check("given back while a call's in it: that one goes on to the game's own", game.Join(5000) && got == 7, got);
        }
        {
            // (the picture's: the game goes over to other functions - Overlay.cs)
            var (one, next) = (new Ours(), new Ours());
            one.Ready(0);
            one.Hook.Off();
            Check("off one function, a new one on another: each goes on to its own, a call still in the first too", next.Ready(0) && next.Call() == 107 && one.Call() == 7 && one.Detour() == 107);
            next.Hook.Off();
        }
        Order(Check);
        HeldInPlace.Run(Check);
        {
            // (last: from then on none is made any more)
            var one = new Ours();
            var on = new Ours();
            on.Ready(0);
            var stuck = new Ours();
            stuck.Ready(0);
            Log.Errors.Clear();
            Interop.During = _ => GameHooks.Close();
            Check("unloading begins while one's made: given back at once, no trouble said", !one.Ready(0) && one.Last.Gone && Log.Errors.Count == 0, string.Join(" / ", Log.Errors));
            Interop.During = null;
            var late = new Ours();
            Check("...and none is made after that", !late.Ready(0) && late.Hooks == 0);
            var threw = false;
            try { late.Hook.Make(late.At, late.Detour); } catch(InvalidOperationException) { threw = true; }
            Check("...by nobody", threw && late.Hooks == 0);
            Check("...those there go on till they're given back", on.Ready(0) && on.Call() == 107);
            on.Hook.Off();
            Check("...and don't come back", !on.Ready(100) && on.Last.Gone);
            // (all made in here but that one have been given back by whoever made them)
            Log.Errors.Clear();
            stuck.Last.DisposeFails = true;
            threw = false;
            try { stuck.Hook.Off(); } catch(InvalidOperationException) { threw = true; }
            stuck.Last.DisposeFails = false;
            GameHooks.GiveBackLeft();
            Check("the end of unloading: one that couldn't be given back is, and only it is named", threw && stuck.Last.Gone && Log.Errors.Count == 1 && Log.Errors[0].StartsWith("[hook] a test was still there"), string.Join(" / ", Log.Errors));
            GameHooks.GiveBackLeft();
            Check("...then none is left", Log.Errors.Count == 1 && Interop.Made.OfType<Hook<Func<int>>>().All(h => h.Gone) && Interop.Made.OfType<Hook<RenderOrder.RenderDelegate>>().All(h => h.Gone));
        }
    }

    /// <summary>The bone update: ours in front of whoever got on it later, a few times.</summary>
    private static void Order(Action<string, bool, object?> check) {
        void Check(string what, bool ok, object? saw = null) => check(what, ok, saw);
        var ran = 0;
        var order = new RenderOrder((hook, a1, a2, a3, a4) => { ran++; return hook.Original!(a1, a2, a3, a4); });
        FieldInfo Field(string name) => typeof(RenderOrder).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(name);
        // (more than a second since the last one, and Customize+ seen before us)
        void Behind() { Field("renderBehind").SetValue(order, true); Field("renderOnAt").SetValue(order, DateTime.UtcNow.AddSeconds(-2)); }
        bool Once() { ran = Game.Ran = 0; return Game.Render() == 7 && Game.Ran == 1; }

        Log.Errors.Clear();
        Interop.Found = false;
        Check("bone update: not found as we're loaded", !order.HookRender(0) && !order.Hooked && Log.Errors.Count == 1 && Interop.Listening == 0, string.Join(" / ", Log.Errors));
        Interop.Found = true;
        order.KeepRenderOrder(10);
        Check("...not looked for every frame", !order.Hooked && Interop.Looked == 1);
        order.KeepRenderOrder(3600);
        Check("...found after an hour: on it", order.Hooked && Once() && ran == 1);
        order.KeepRenderOrder(3601);
        Check("nobody's before us: left at one", Interop.On<RenderOrder.RenderDelegate>(0x1000).Count() == 1);
        Behind();
        order.KeepRenderOrder(3602);
        Check("Customize+ before us: another in front", Interop.On<RenderOrder.RenderDelegate>(0x1000).Count() == 2 && !order.CustomizeBeforeUs && Interop.Looked == 2);
        Check("...ours is run once, and the game's own", Once() && ran == 1, $"{ran}, {Game.Ran}");
        Behind();
        Interop.Fails = "no room";
        order.KeepRenderOrder(3603);
        Check("it can't be put on: still known that we're behind, ours still run", order.CustomizeBeforeUs && order.Hooked && Once() && ran == 1);
        Interop.Fails = null;
        order.KeepRenderOrder(3608);
        Check("...later it can", !order.CustomizeBeforeUs && Interop.On<RenderOrder.RenderDelegate>(0x1000).Count() == 3);
        for(var i = 0; i < 20; i++) { Behind(); order.KeepRenderOrder(3700 + i); }
        Check($"never more than {RenderOrder.RenderHooksMost}", Interop.On<RenderOrder.RenderDelegate>(0x1000).Count() == RenderOrder.RenderHooksMost);
        Check("...and after the last it's still known that we're behind", order.CustomizeBeforeUs);
        Check("...ours is run once through all of them", Once() && ran == 1, $"{ran}, {Game.Ran}");
        order.UnhookRender();
        Check("given back: all of them, and nobody's listened to", Interop.On<RenderOrder.RenderDelegate>(0x1000).All(h => h.Gone) && Interop.Listening == 0 && !order.Hooked);
        Check("...the game's own alone", Once() && ran == 0);
        order.UnhookRender();
    }
}
