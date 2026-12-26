global using static GrabbySlappy.Plugin;   // (as source/Globals.cs has it)
using System;
using System.Collections.Generic;
using System.Linq;

// The game and Dalamud as far as source/GameHooks.cs and RenderOrder.cs ask them: functions at addresses, and hooks on them, as strict
// as the real ones (nothing may be asked of one that's been disposed).

namespace Dalamud.Hooking {
    internal sealed class Hook<T>(nint address, T detour, T original) where T : Delegate {
        internal readonly nint Address = address;
        internal readonly T Detour = detour;
        internal bool On, Gone;
        internal bool EnableFails, DisableFails, DisposeFails;
        public T Original => Gone ? throw new ObjectDisposedException("hook") : original;
        public void Enable() { if(Gone) throw new ObjectDisposedException("hook"); if(EnableFails) throw new InvalidOperationException("not to be enabled"); On = true; }
        public void Disable() { if(Gone) throw new ObjectDisposedException("hook"); if(DisableFails) throw new InvalidOperationException("not to be disabled"); On = false; }
        public void Dispose() { if(DisposeFails) throw new InvalidOperationException("not to be disposed"); (On, Gone) = (false, true); }
    }
}

namespace Dalamud.Plugin {
    internal interface IActivePluginsChangedEventArgs;
}

namespace GrabbySlappy {
    internal static class Plugin {
        internal delegate nint RenderDelegate(nint a1, nint a2, nint a3, int a4);
        internal const string RenderSignature = "render";
        internal static readonly Tests.Dalamud Interop = new(), Scanner = Interop, Interface = Interop;
        internal static readonly Tests.Said Log = new();
    }
}

namespace GrabbySlappy.Tests {
    internal sealed class Said {
        internal readonly List<string> Errors = new(), Warnings = new();
        internal void Error(Exception ex, string line) { lock(Errors) Errors.Add($"{line}: {ex.Message}"); }
        internal void Error(string line) { lock(Errors) Errors.Add(line); }
        internal void Warning(string line) { lock(Warnings) Warnings.Add(line); }
        internal void Trace(string area, string line) { }
    }

    internal sealed class Dalamud {
        /// <summary>Every hook made, on whatever address.</summary>
        internal readonly List<object> Made = new();
        /// <summary>Said by the next ones made: why they can't be.</summary>
        internal string? Fails;
        /// <summary>Run while a hook's made: it's on for a moment then, and not given to us yet.</summary>
        internal Action<Delegate>? During;
        internal Action<object>? Then;
        internal bool Found = true;
        internal int Looked;
        internal event Action<global::Dalamud.Plugin.IActivePluginsChangedEventArgs>? ActivePluginsChanged;
        internal int Listening => ActivePluginsChanged?.GetInvocationList().Length ?? 0;

        internal IEnumerable<global::Dalamud.Hooking.Hook<T>> On<T>(nint address) where T : Delegate => Made.OfType<global::Dalamud.Hooking.Hook<T>>().Where(h => h.Address == address);

        internal nint ScanText(string signature) {
            Looked++;
            return Found ? 0x1000 : throw new KeyNotFoundException($"Can't find a signature of {signature}");
        }

        internal global::Dalamud.Hooking.Hook<T> HookFromAddress<T>(nint address, T detour) where T : Delegate {
            if(Fails is { } why) throw new InvalidOperationException(why);
            During?.Invoke(detour);
            // (its original: whoever was on there before it, else the game's own)
            var below = On<T>(address).LastOrDefault();
            var hook = new global::Dalamud.Hooking.Hook<T>(address, detour, (T)Game.Under(address, below));
            Made.Add(hook);
            Then?.Invoke(hook);
            return hook;
        }
    }

    /// <summary>The game's functions: each gives back what it's asked, and counts how often it ran.</summary>
    internal static class Game {
        internal static int Ran;
        private static readonly Func<int> plain = () => { Ran++; return 7; };
        private static readonly Plugin.RenderDelegate render = (_, _, _, _) => { Ran++; return 7; };
        /// <summary>More functions of its own, each at its address.</summary>
        internal static readonly Dictionary<nint, Delegate> More = new();

        internal static Delegate Under(nint address, object? below) => below switch {
            global::Dalamud.Hooking.Hook<Func<int>> f => new Func<int>(() => Through(f)),
            global::Dalamud.Hooking.Hook<Plugin.RenderDelegate> r => new Plugin.RenderDelegate((_, _, _, _) => Through(r)),
            _ => More.TryGetValue(address, out var own) ? own : address == 0x1000 ? render : plain,
        };

        private static int Through(global::Dalamud.Hooking.Hook<Func<int>> hook) => hook.On ? hook.Detour() : hook.Gone ? plain() : hook.Original();
        private static nint Through(global::Dalamud.Hooking.Hook<Plugin.RenderDelegate> hook) => hook.On ? hook.Detour(0, 0, 0, 0) : hook.Gone ? render(0, 0, 0, 0) : hook.Original(0, 0, 0, 0);

        /// <summary>The game calls it: whoever got on it last runs first.</summary>
        internal static int Call(nint address) => Plugin.Interop.On<Func<int>>(address).LastOrDefault() is { } last ? Through(last) : plain();
        internal static nint Render() => Plugin.Interop.On<Plugin.RenderDelegate>(0x1000).LastOrDefault() is { } last ? Through(last) : render(0, 0, 0, 0);
    }
}
