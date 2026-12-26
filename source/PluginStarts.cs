using System;
using Dalamud.Plugin.Ipc;

namespace GrabbySlappy;

// Another plugin started again - updated, reloaded: what we'd made in it is gone, and has to be made again. Told on
// whatever thread, asked about in the frame: each start once.
internal static class PluginStarts {
    private static ICallGateSubscriber<object?>? penumbraStart;
    private static volatile bool penumbraStarted;
    private static void OnPenumbraStart() => penumbraStarted = true;

    internal static void Listen() {
        try {
            penumbraStart = Interface.GetIpcSubscriber<object?>("Penumbra.Initialized");
            penumbraStart.Subscribe(OnPenumbraStart);
        } catch(Exception ex) { penumbraStart = null; Log.Warning($"[leash] Penumbra starting can't be listened to: {ex}"); }
    }

    internal static void Unlisten() {
        try { penumbraStart?.Unsubscribe(OnPenumbraStart); } catch(Exception) { }
        penumbraStart = null;
    }

    /// <summary>Penumbra has started since this was last asked.</summary>
    internal static bool Penumbra() {
        if(!penumbraStarted) return false;
        penumbraStarted = false;
        return true;
    }
}
