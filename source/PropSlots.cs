namespace GrabbySlappy;

/// <summary>Whose model is whose: a prop is drawn as its owner's "leashed" number so-and-so, each kind with numbers of its own.</summary>
internal static class PropSlots {
    internal const int RpMost = 40;                         // (one character's at once: two in hand, the rest put down - a bar's worth)
    internal const int RpSlotFirst = 100, RpSlots = 64;    // (theirs)
    internal const int RpFlashSlot = 170;                  // (a camera's flash)
    internal const int RpWreckFirst = 200, RpWreckSlots = 24;   // (what's left of one that broke)
    internal const int RpTestSlot = 1000, RpTestMost = 10000;   // (lots of them, to try with)

    internal static bool RpSlot(nint leashed) => leashed is >= RpSlotFirst and < RpSlotFirst + RpSlots or RpFlashSlot or >= RpWreckFirst and < RpWreckFirst + RpWreckSlots or >= RpTestSlot and < RpTestSlot + RpTestMost + RpMost;
}
