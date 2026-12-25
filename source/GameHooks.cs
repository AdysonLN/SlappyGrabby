using System;
using Dalamud.Hooking;

namespace GrabbySlappy;

// Our hooks on the game's functions.
internal static class GameHooks {
    /// <summary>A hook on what another thread may be calling right now (we're loaded beside the game's own, the drawing has
    /// its own): the game's function is told to <paramref name="original"/>, for a detour that's run before this returns.</summary>
    internal static Hook<T> Hooked<T>(HookOriginal<T> original, nint address, T detour) where T : Delegate {
        original.Begin(text => Log.Warning($"{new OurText(text)}"));
        try {
            var hook = Interop.HookFromAddress(address, detour);
            original.Set(hook.Original);
            return hook;
        } catch {
            original.Fail();
            throw;
        }
    }
}
