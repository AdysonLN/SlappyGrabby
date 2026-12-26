namespace GrabbySlappy;

/// <summary>One handle at a time. The button lets go even if the handle isn't drawn again.</summary>
internal sealed class MouseOwner {
    internal enum Kind { Elbow }
    internal readonly record struct Handle(Kind Kind, nint Who, int Side, string? Of = null);

    private Handle? held;
    private bool right;

    internal Kind? Dragging => held?.Kind;
    internal bool Owns(Handle handle) => held == handle;
    internal bool Owns(Kind kind, nint who, int side) => held is { } h && h.Kind == kind && h.Who == who && h.Side == side;

    internal bool TryTake(Handle handle, bool right = false) {
        if(held != null) return false;
        held = handle;
        this.right = right;
        return true;
    }

    internal void End(Handle handle) {
        if(Owns(handle)) Clear();
    }

    internal void Buttons(bool leftDown, bool rightDown) {
        if(!(right ? rightDown : leftDown)) Clear();
    }

    internal void Gone(nint who) {
        if(held?.Who == who) Clear();
    }

    internal void Clear() => held = null;
}
