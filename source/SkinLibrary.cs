using System;

namespace GrabbySlappy;

/// <summary>Whose skin is there, and for how long: read from the models they're drawn with, kept as points and as a surface.</summary>
internal static unsafe partial class SkinLibrary {
    // (what it's told by the rest)
    internal static Func<bool> surfacesOn = () => false;
    internal static Func<nint, bool> heldBy = _ => false;

    /// <summary>Before any skin's asked for.</summary>
    /// <param name="surfaces">Whether the skin's wanted as a surface too.</param>
    /// <param name="held">Whether one of your hands holds them (or is reaching to).</param>
    internal static void UseSkins(Func<bool> surfaces, Func<nint, bool> held) => (surfacesOn, heldBy) = (surfaces, held);

    /// <summary>That one's skin has been let go of: what was made from it goes too, it would keep it.</summary>
    internal static event Action<nint>? SkinDropped;

    internal static void SkinLetGo(nint who) => SkinDropped?.Invoke(who);
}
