using System;

namespace GrabbySlappy;

/// <summary>What the arms (Arms) ask about somebody and don't know themselves: what else has hold of them this frame.</summary>
internal sealed class ArmNeeds {
    /// <summary>Nothing else poses that arm of theirs, left or right.</summary>
    internal required Func<nint, int, bool> Free { get; init; }
    /// <summary>Their upper body may lean for a hand.</summary>
    internal required Func<nint, bool> MayLean { get; init; }
    /// <summary>A kiss poses them, on its way in and out too.</summary>
    internal required Func<nint, bool> Kissing { get; init; }
    /// <summary>A hand of theirs is on something: their arms are posed after yours.</summary>
    internal required Func<nint, bool> Holding { get; init; }
    /// <summary>You're on a mount.</summary>
    internal required Func<bool> Riding { get; init; }
    /// <summary>How far past an arm's length a hand still holds on, as a share of it.</summary>
    internal required Func<float> HoldsPast { get; init; }
}
