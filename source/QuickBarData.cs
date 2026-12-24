using System;

namespace GrabbySlappy;

/// <summary>The Quick Action Bar as it's kept (Settings.QuickBar). A slot keeps an action's id and nothing else: what the id
/// does is the catalog's (QuickBarCatalog.cs). One nobody knows (yet, or any more) stays where it is, never thrown away.</summary>
public sealed class QuickBarSettings {
    internal const int Columns = 5, MostRows = 2, SlotCount = Columns * MostRows;
    internal const float SizeLeast = 0.8f, SizeMost = 1.6f, FadeLeast = 0.15f;

    public bool On;
    public int Rows = 1;               // (one row: the second one's slots are kept, only not shown)
    public bool Vertical;
    public bool Locked;
    public bool ShowInCombat;
    public float Size = 1f;
    public bool WheelSize = true;      // (Ctrl + the mouse wheel over it: bigger or smaller)
    public float Fade = 0.55f;         // (how solid it is with the mouse off it)
    public float X = 0.5f, Y = 0.78f;  // (its middle, as a fraction of the screen)
    // (an array: a list would have the kept ones added after the default ones as it's read)
    public string?[] Slots = DefaultSlots();

    internal static string?[] DefaultSlots() =>
        new string?[] { "main:kiss", "main:hug", "main:hold", "prop:rp_cigarette", "main:phone", null, null, null, null, null };

    internal int Shown => Math.Clamp(Rows, 1, MostRows) * Columns;

    /// <summary>Read from a file anyone can write in: everything back within what's possible.</summary>
    internal QuickBarSettings Tidy() {
        Rows = Math.Clamp(Rows, 1, MostRows);
        Size = float.IsFinite(Size) ? Math.Clamp(Size, SizeLeast, SizeMost) : 1f;
        Fade = float.IsFinite(Fade) ? Math.Clamp(Fade, FadeLeast, 1f) : 0.55f;
        X = float.IsFinite(X) ? Math.Clamp(X, 0f, 1f) : 0.5f;
        Y = float.IsFinite(Y) ? Math.Clamp(Y, 0f, 1f) : 0.78f;
        Slots ??= DefaultSlots();
        if(Slots.Length != SlotCount) Array.Resize(ref Slots, SlotCount);
        for(var i = 0; i < Slots.Length; i++) if(string.IsNullOrWhiteSpace(Slots[i])) Slots[i] = null;
        return this;
    }

    internal QuickBarSettings Copy() {
        var copy = (QuickBarSettings)MemberwiseClone();
        copy.Slots = (string?[])Slots.Clone();
        return copy;
    }

    internal bool Same(QuickBarSettings other) =>
        On == other.On && Rows == other.Rows && Vertical == other.Vertical && Locked == other.Locked && ShowInCombat == other.ShowInCombat &&
        Size == other.Size && WheelSize == other.WheelSize && Fade == other.Fade && X == other.X && Y == other.Y && Slots.AsSpan().SequenceEqual(other.Slots);

    /// <summary>One slot onto another: the two change places.</summary>
    internal void Swap(int from, int to) {
        if((uint)from >= Slots.Length || (uint)to >= Slots.Length || from == to) return;
        (Slots[from], Slots[to]) = (Slots[to], Slots[from]);
    }

    internal void Put(int slot, string? id) {
        if((uint)slot < Slots.Length) Slots[slot] = string.IsNullOrWhiteSpace(id) ? null : id;
    }

    /// <summary>Where a slot sits: across and down, in slots.</summary>
    internal (int Column, int Row) Cell(int slot) => Vertical ? (slot / Columns, slot % Columns) : (slot % Columns, slot / Columns);
    internal (int Columns, int Rows) Grid => Vertical ? (Math.Clamp(Rows, 1, MostRows), Columns) : (Columns, Math.Clamp(Rows, 1, MostRows));
}
