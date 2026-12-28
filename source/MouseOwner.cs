using System;

namespace GrabbySlappy;

/// <summary>One handle at a time, or one drag for each hand's button. The button lets go even if the handle isn't drawn again.</summary>
internal sealed class MouseOwner {
    internal enum Kind { Elbow, Sign, HandDps, Toy, PropHand, Foot, Lean, HoldElbow }
    internal readonly record struct Handle(Kind Kind, nint Who, int Side, string? Of = null);

    private Handle? held;                                  // (by its handle: nothing beside it)
    private readonly Handle?[] byHand = new Handle?[2];    // (by the left, the right hand's button)
    private bool right, fresh;

    /// <summary>One taken by a hand's button is over, whatever ended it.</summary>
    internal event Action<Handle>? HandLetGo;

    // (by the hands' buttons there may be two: Drags asks for one of them)
    internal Kind? Dragging => (held ?? byHand[0] ?? byHand[1])?.Kind;
    internal bool Drags(Kind kind) => Of(kind) != null;
    internal int Side(Kind kind) => Of(kind)?.Side ?? -1;
    internal nint Who(Kind kind) => Of(kind)?.Who ?? 0;
    internal bool ByHand => byHand[0] != null || byHand[1] != null;
    internal bool Right => held != null && right;
    internal bool Allows(Handle handle, bool busy = false) => Dragging == null ? !busy : Owns(handle);
    internal bool Owns(Handle handle) => Of(handle.Kind) == handle;
    internal bool Owns(Kind kind, nint who, int side) => Of(kind) is { } h && h.Who == who && h.Side == side;

    private Handle? Of(Kind kind) => held?.Kind == kind ? held : byHand[0]?.Kind == kind ? byHand[0] : byHand[1]?.Kind == kind ? byHand[1] : null;

    // The phone asks before this frame's handles. Letting go doesn't clear a hover.
    internal bool BlocksGrab { get; private set; }
    internal void BlockGrab() => BlocksGrab = true;
    internal void ResetHover() => BlocksGrab = false;
    internal bool AllowsHover(Handle handle) => Allows(handle, BlocksGrab);

    /// <param name="right">The button that was clicked: the right one. (Not whether that's down: it may have been before.)</param>
    internal bool TryTake(Handle handle, bool right = false) {
        if(Dragging != null) return false;
        held = handle;
        this.right = right;
        fresh = true;
        return true;
    }

    // Either button can work the free hand while the phone's out. The other hand's drag goes on, if it's of another kind.
    internal bool TryTakeByHand(Handle handle, int button) {
        if(held != null || byHand[button] != null || Drags(handle.Kind)) return false;
        byHand[button] = handle;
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
        if(Owns(handle)) End(handle.Kind);
    }

    internal void End(Kind kind) {
        if(held?.Kind == kind) held = null;
        for(var button = 0; button < 2; button++) if(byHand[button]?.Kind == kind) LetGo(button);
    }

    internal void Buttons(bool leftDown, bool rightDown) {
        if(!(right ? rightDown : leftDown)) held = null;
    }

    internal void HandButtons(bool leftDown, bool rightDown) {
        if(!leftDown) LetGo(0);
        if(!rightDown) LetGo(1);
    }

    internal void Follow(Kind kind, nint from, nint to) {
        if(held is { } h && h.Kind == kind && h.Who == from) held = h with { Who = to };
        for(var button = 0; button < 2; button++) if(byHand[button] is { } its && its.Kind == kind && its.Who == from) byHand[button] = its with { Who = to };
    }

    internal void Gone(nint who) {
        if(held?.Who == who) held = null;
        for(var button = 0; button < 2; button++) if(byHand[button]?.Who == who) LetGo(button);
    }

    private void LetGo(int button) {
        if(byHand[button] is not { } up) return;
        byHand[button] = null;
        HandLetGo?.Invoke(up);
    }

    internal void Clear() {
        held = null;
        LetGo(0);
        LetGo(1);
        ResetHover();
    }
}
