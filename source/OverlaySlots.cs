using System;
using System.Threading;

namespace GrabbySlappy;

// What there is to draw in the game's picture, for the graphics hooks to read: no game, no graphics card in here (tests/OverlayGate).

/// <summary>What's drawn, each in a slot of its own. The first four are the ghosts: only one of them is seen, the first there is, in this order.
/// Surface: nothing drawn, what's under the mouse looked at.</summary>
internal enum OverlayLayer { Handle, Prop, Lean, Preview, Smoke, Pour, Mood, Surface }

/// <summary>One moment of a layer, whole: once it's shown nothing in it is changed.</summary>
internal interface IOverlayFrame {
    /// <summary>When it was shown (ms).</summary>
    long At { get; }
}

/// <summary>The newest moment of each layer. Shown and hidden by the game's thread, read by the graphics hooks.</summary>
internal sealed class OverlaySlots {
    internal const long FreshFor = 150;   // (ms: what's to be seen is said anew every frame. Older: whoever said it has stopped)
    private const int Ghosts = (int)OverlayLayer.Preview + 1;

    private readonly IOverlayFrame?[] shown = new IOverlayFrame?[(int)OverlayLayer.Surface + 1];

    internal void Show(OverlayLayer layer, IOverlayFrame frame) => Volatile.Write(ref shown[(int)layer], frame);
    internal void Hide(OverlayLayer layer) => Volatile.Write(ref shown[(int)layer], null);
    /// <summary>What was shown there last, however old. Null: hidden since.</summary>
    internal IOverlayFrame? this[OverlayLayer layer] => Volatile.Read(ref shown[(int)layer]);

    /// <summary>What's there to be drawn now. Null: nothing, or an old one.</summary>
    internal IOverlayFrame? Fresh(OverlayLayer layer, long now) => this[layer] is { } frame && frame.At > now - FreshFor ? frame : null;

    /// <summary>The ghost to be drawn now: the first that isn't old. One left behind from a while ago isn't in the way of the next.</summary>
    internal IOverlayFrame? Ghost(long now) {
        for(var layer = 0; layer < Ghosts; layer++) if(Fresh((OverlayLayer)layer, now) is { } frame) return frame;
        return null;
    }

    /// <summary>Is there anything for the hooks to do. (By what's shown, old or not: whoever stops hides theirs.)</summary>
    /// <param name="previews">One of the two hand previews is on: without, nothing's looked at.</param>
    internal bool Any(long now, bool previews) {
        for(var layer = OverlayLayer.Smoke; layer < OverlayLayer.Surface; layer++) if(this[layer] != null) return true;
        return previews && this[OverlayLayer.Surface] != null || Ghost(now) != null;
    }
}
