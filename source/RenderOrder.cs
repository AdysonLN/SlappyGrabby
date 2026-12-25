using System;
using System.Collections.Generic;
using System.Diagnostics;
using Dalamud.Hooking;
using static GrabbySlappy.GameHooks;

namespace GrabbySlappy;

// Our place among the plugins on the game's render. Customize+ is on the very same function, and whoever got on it last
// runs first. It has to come after us: it changes the bones as they are. Before us - it was loaded later, as a game start
// may have it - a face put on wiped its moves off (the plain face under every expression), and on a frame the game didn't
// pose the face again its sizes went onto our last result, over and over. So: seen running before us, we get on again, on
// top. Nobody's hook is taken off - our old one stays, only passing the call on.
internal sealed class RenderOrder(Plugin.RenderDelegate OnRender) {
    internal Hook<RenderDelegate>? renderHook;
    private readonly List<Hook<RenderDelegate>> renderHooks = new();   // (every one we've put on, oldest first)
    private nint renderAddress;
    private volatile bool renderBehind;       // (Customize+ was seen running before us)
    /// <summary>Whether Customize+ has changed the bones by the time we pose them.</summary>
    internal bool CustomizeBeforeUs => renderBehind;
    private readonly OrderLooks renderLooks = new();
    private DateTime renderOnAt;
    private const int RenderHooksMost = 12;   // (never on and on: something keeps getting in front - left at that)

    internal void HookRender(nint address) {
        renderAddress = address;
        if(renderHooks.Count == 0) Interface.ActivePluginsChanged += PluginsChanged;
        renderLooks.Again();
        Hook<RenderDelegate>? mine = null;
        var original = new HookOriginal<RenderDelegate>();
        mine = Hooked(original, address, (a1, a2, a3, a4) =>
            mine != null && ReferenceEquals(mine, renderHook) ? OnRender(a1, a2, a3, a4) : original.Wait()?.Invoke(a1, a2, a3, a4) ?? 0);
        renderHooks.Add(mine);
        mine.Enable();
        renderHook = mine;
        renderOnAt = DateTime.UtcNow;
    }

    private void PluginsChanged(Dalamud.Plugin.IActivePluginsChangedEventArgs _) => renderLooks.Again();

    internal void UnhookRender() {
        Interface.ActivePluginsChanged -= PluginsChanged;
        for(var i = renderHooks.Count - 1; i >= 0; i--) {
            try { renderHooks[i].Disable(); renderHooks[i].Dispose(); } catch(Exception ex) { Log.Warning($"[unload] {ex}"); }
        }
        renderHooks.Clear();
    }

    /// <summary>(In the bone update, now and then - OrderLooks.cs:) is Customize+ further up the calls that got here - run before us?</summary>
    internal void LookAtRenderOrder() {
        if(renderBehind || !renderLooks.Due(Environment.TickCount64)) return;
        try {
            var calls = new StackTrace(false);
            for(var i = 0; i < calls.FrameCount; i++)
                if(calls.GetFrame(i)?.GetMethod()?.DeclaringType?.Assembly.GetName().Name == "CustomizePlus") { renderBehind = true; return; }
        } catch(Exception) { }   // (not told: left as it is)
    }

    /// <summary>(Every frame, the game's thread:) Customize+ runs before us - on again, in front of it.</summary>
    internal void KeepRenderOrder() {
        if(!renderBehind || renderHook is not { IsEnabled: true } || (DateTime.UtcNow - renderOnAt).TotalSeconds < 1) return;
        if(renderHooks.Count >= RenderHooksMost) return;   // (left as seen: it does run before us, and SoftSpacingPut goes by that)
        renderBehind = false;
        try {
            HookRender(renderAddress);
            Log.Trace("render", "Customize+ ran before us - now after");
        } catch(Exception ex) { Log.Warning($"[render] couldn't get in front of Customize+: {ex}"); }
    }
}
