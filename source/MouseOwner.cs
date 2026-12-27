using System;

namespace GrabbySlappy;

/// <summary>One handle at a time. The button lets go even if the handle isn't drawn again.</summary>
internal sealed class MouseOwner {
    internal enum Kind { Elbow, Sign, HandDps, Toy, PropHand, Foot, Lean, HoldElbow }
    internal readonly record struct Handle(Kind Kind, nint Who, int Side, string? Of = null);

    private Handle? held;
    private bool right, fresh;
    private int? handButton;

    /// <summary>One taken by a hand's button is over, whatever ended it.</summary>
    internal event Action<Handle>? HandLetGo;

    internal Kind? Dragging => held?.Kind;
    internal int Side(Kind kind) => held is { } h && h.Kind == kind ? h.Side : -1;
    internal bool ByHand => held != null && handButton != null;
    internal bool Right => held != null && right;
    internal bool Allows(Handle handle, bool busy = false) => held == null ? !busy : Owns(handle);
    internal bool Owns(Handle handle) => held == handle;
    internal bool Owns(Kind kind, nint who, int side) => held is { } h && h.Kind == kind && h.Who == who && h.Side == side;

    // The phone asks before this frame's handles. Letting go doesn't clear a hover.
    internal bool BlocksGrab { get; private set; }
    internal void BlockGrab() => BlocksGrab = true;
    internal void ResetHover() => BlocksGrab = false;
    internal bool AllowsHover(Handle handle) => Allows(handle, BlocksGrab);

    /// <param name="right">The button that was clicked: the right one. (Not whether that's down: it may have been before.)</param>
    internal bool TryTake(Handle handle, bool right = false) {
        if(held != null) return false;
        held = handle;
        handButton = null;
        this.right = right;
        fresh = true;
        return true;
    }

    // Either button can work the free hand while the phone's out.
    internal bool TryTakeByHand(Handle handle, int button) {
        if(!TryTake(handle)) return false;
        handButton = button;
        return true;
    }

    // The starting pose belongs to this drag, even if the same handle is taken again.
    internal bool HasMoved(Handle handle) => !fresh && Owns(handle);

    internal bool TakeFirstMove(Handle handle) {
        if(!fresh || !Owns(handle)) return false;
        fresh = false;
        return true;
    }

    internal void End(Handle handle) {
        if(Owns(handle)) Release();
    }

    internal void End(Kind kind) {
        if(Dragging == kind) Release();
    }

    internal void Buttons(bool leftDown, bool rightDown) {
        if(!ByHand && !(right ? rightDown : leftDown)) Release();
    }

    internal void HandButtons(bool leftDown, bool rightDown) {
        if(ByHand && !(handButton == 0 ? leftDown : rightDown)) Release();
    }

    internal void Follow(Kind kind, nint from, nint to) {
        if(held is { } h && h.Kind == kind && h.Who == from) held = h with { Who = to };
    }

    internal void Gone(nint who) {
        if(held?.Who == who) Release();
    }

    private void Release() {
        var up = ByHand ? held : null;
        held = null;
        if(up is { } hand) HandLetGo?.Invoke(hand);
    }

    internal void Clear() {
        Release();
        ResetHover();
    }
}
