using System;
using System.Linq;
using System.Threading;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace GrabbySlappy;

// Another plugin started again - updated, reloaded: what we'd made in it is gone, and has to be made again. Told on
// whatever thread, asked about in the frame: each start once.
internal static class PluginStarts {
    private static ICallGateSubscriber<object?>? penumbraStart, honorificStart;
    private static bool penumbraStarted, honorificStarted, glamourerStarted, customizeStarted;
    private static void OnPenumbraStart() => Volatile.Write(ref penumbraStarted, true);
    private static void OnHonorificStart() => Volatile.Write(ref honorificStarted, true);
    // (Customize+ doesn't say itself when it's started: Dalamud does, once it's loaded)
    private static void OnPluginsChanged(IActivePluginsChangedEventArgs change) {
        if(change.Kind == PluginListInvalidationKind.Unloaded) return;
        if(change.AffectedInternalNames.Contains("Glamourer")) Volatile.Write(ref glamourerStarted, true);
        if(change.AffectedInternalNames.Contains("CustomizePlus")) Volatile.Write(ref customizeStarted, true);
    }

    internal static void Listen() {
        try {
            penumbraStart = Interface.GetIpcSubscriber<object?>("Penumbra.Initialized");
            penumbraStart.Subscribe(OnPenumbraStart);
        } catch(Exception ex) { penumbraStart = null; Log.Warning($"[leash] Penumbra starting can't be listened to: {ex}"); }
        try {
            honorificStart = Interface.GetIpcSubscriber<object?>("Honorific.Ready");
            honorificStart.Subscribe(OnHonorificStart);
        } catch(Exception ex) { honorificStart = null; Log.Warning($"[title] Honorific starting can't be listened to: {ex}"); }
        Interface.ActivePluginsChanged += OnPluginsChanged;
    }

    internal static void Unlisten() {
        try { penumbraStart?.Unsubscribe(OnPenumbraStart); } catch(Exception) { }
        penumbraStart = null;
        try { honorificStart?.Unsubscribe(OnHonorificStart); } catch(Exception) { }
        honorificStart = null;
        Interface.ActivePluginsChanged -= OnPluginsChanged;
    }

    /// <summary>Penumbra has started since this was last asked.</summary>
    internal static bool Penumbra() => Interlocked.Exchange(ref penumbraStarted, false);
    /// <summary>...Honorific has.</summary>
    internal static bool Honorific() => Interlocked.Exchange(ref honorificStarted, false);
    /// <summary>...Glamourer has.</summary>
    internal static bool Glamourer() => Interlocked.Exchange(ref glamourerStarted, false);
    /// <summary>...Customize+ has.</summary>
    internal static bool Customize() => Interlocked.Exchange(ref customizeStarted, false);
}
