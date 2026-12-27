using System;

namespace GrabbySlappy;

/// <summary>Somebody's two hands and what each of them has. The same two slots follow an actor into the list of hands to pose.</summary>
internal sealed class HandSlots {
    private readonly HandHold?[] items = new HandHold?[2];
    internal int PairDetail { get; set; }   // (decided before the first hand reaches)
    internal HandHold? this[int side] => items[side];
    internal int Length => items.Length;
    public ReadOnlySpan<HandHold?>.Enumerator GetEnumerator() => ((ReadOnlySpan<HandHold?>)items).GetEnumerator();
    internal bool Exists(Predicate<HandHold?> match) => Array.Exists(items, match);

    internal void Take(int side, HandHold? hold) => items[side] = hold;
    internal void Drop(int side) => items[side] = null;
    internal void Clear() => items[0] = items[1] = null;

    internal void CopyFrom(HandSlots other) => other.items.CopyTo(items, 0);
    internal HandSlots Copy() {
        var copy = new HandSlots();
        copy.CopyFrom(this);
        return copy;
    }
}
