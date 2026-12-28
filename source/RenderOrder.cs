using System;
using System.Collections.Generic;
using System.Diagnostics;
using RenderHook = GrabbySlappy.GameHook<GrabbySlappy.RenderOrder.RenderDelegate>;

namespace GrabbySlappy;

// Our place among the plugins on the game's render. Customize+ is on the very same function, and whoever got on it last
// runs first. It has to come after us: it changes the bones as they are. Before us - it was loaded later, as a game start
// may have it - a face put on wiped its moves off (the plain face under every expression), and on a frame the game didn't
// pose the face again its sizes went onto our last result, over and over. So: seen running before us, we get on again, on
// top. Nobody's hook is taken off - our old one stays, only passing the call on.
/// <param name="onRender">Ours, given the hook it's run by: that one knows the game's own.</param>
internal sealed class RenderOrder(Func<RenderHook, nint, nint, nint, int, nint> onRender) {
    // the game's render call, after animation has posed the characters (the same place Customize+ edits bones)
    internal const string RenderSignature = "E8 ?? ?? ?? ?? 48 81 C3 ?? ?? ?? ?? BF ?? ?? ?? ?? 33 ED";
    internal delegate nint RenderDelegate(nint a1, nint a2, nint a3, int a4);

    private readonly List<RenderHook> renderHooks = new();   // (every one we've put on, oldest first)
    private volatile RenderHook? renderHook;  // (the last of them, over the others: ours is run by it alone)
    private RenderHook? nextHook;             // (the one to be put on: kept while it can't be)
    private nint renderAddress;
    private volatile bool renderBehind;       // (Customize+ was seen running before us)
    /// <summary>Whether Customize+ has changed the bones by the time we pose them.</summary>
    internal bool CustomizeBeforeUs => renderBehind;
    private readonly OrderLooks renderLooks = new();
    private DateTime renderOnAt;
    internal const int RenderHooksMost = 12;   // (never on and on: something keeps getting in front - left at that)

    /// <summary>We're on the bone update.</summary>
    internal bool Hooked => renderHook != null;
    /// <summary>What's told of it in the main window. Empty: nothing's wrong.</summary>
    internal string Problem => Hooked ? string.Empty : "Couldn't hook into the game's rendering.\nRestart the game to fix it. If this is still here after that, a game update may have moved it.";

    /// <summary>One more of ours put on, over all that's there. False: not now (GameHook.Ready).</summary>
    internal bool HookRender(double now) {
        var mine = nextHook ??= new RenderHook("the bone update");
        if(!mine.Ready(now, () => renderAddress != 0 ? renderAddress : renderAddress = Scanner.ScanText(RenderSignature), (a1, a2, a3, a4) =>
            ReferenceEquals(mine, renderHook) ? onRender(mine, a1, a2, a3, a4) : mine.Original?.Invoke(a1, a2, a3, a4) ?? 0)) return false;
        nextHook = null;
        if(renderHooks.Count == 0) Interface.ActivePluginsChanged += PluginsChanged;
        renderLooks.Again();
        renderHooks.Add(mine);
        renderHook = mine;
        renderOnAt = DateTime.UtcNow;
        return true;
    }

    private void PluginsChanged(Dalamud.Plugin.IActivePluginsChangedEventArgs _) => renderLooks.Again();

    internal void UnhookRender() {
        Interface.ActivePluginsChanged -= PluginsChanged;
        renderHook = null;
        for(var i = renderHooks.Count - 1; i >= 0; i--) {
            try { renderHooks[i].Off(); } catch(Exception ex) { Log.Warning($"[unload] {ex}"); }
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

    /// <summary>(Every frame, the game's thread:) not on it yet - tried again. Customize+ runs before us - on again, in front of it.</summary>
    internal void KeepRenderOrder(double now) {
        if(nextHook?.Settled(now) == true) return;         // (it couldn't be put on, and rests)
        if(!Hooked) { HookRender(now); return; }
        if(!renderBehind || (DateTime.UtcNow - renderOnAt).TotalSeconds < 1) return;
        if(renderHooks.Count >= RenderHooksMost) return;   // (left as seen: it does run before us, and SoftSpacingPut goes by that)
        if(!HookRender(now)) return;                       // (the same: behind it till we're in front)
        renderBehind = false;
        Log.Trace("render", "Customize+ ran before us - now after");
    }
}
