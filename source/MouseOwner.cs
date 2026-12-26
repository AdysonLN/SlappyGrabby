namespace GrabbySlappy;

/// <summary>One handle at a time. The button lets go even if the handle isn't drawn again.</summary>
internal sealed class MouseOwner {
    internal enum Kind { Elbow, Sign, HandDps, Toy, PropHand, Foot }
    internal readonly record struct Handle(Kind Kind, nint Who, int Side, string? Of = null);

    private Handle? held;
    private bool right, fresh;

    internal Kind? Dragging => held?.Kind;
    internal bool Right => held != null && right;
    internal bool Allows(Handle handle, bool busy = false) => held == null ? !busy : Owns(handle);
    internal bool Owns(Handle handle) => held == handle;
    internal bool Owns(Kind kind, nint who, int side) => held is { } h && h.Kind == kind && h.Who == who && h.Side == side;

    internal bool TryTake(Handle handle, bool right = false) {
        if(held != null) return false;
        held = handle;
        this.right = right;
        fresh = true;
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
        if(Owns(handle)) Clear();
    }

    internal void End(Kind kind) {
        if(Dragging == kind) Clear();
    }

    internal void Buttons(bool leftDown, bool rightDown) {
        if(!(right ? rightDown : leftDown)) Clear();
    }

    internal void Gone(nint who) {
        if(held?.Who == who) Clear();
    }

    internal void Clear() => held = null;
}
