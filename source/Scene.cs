using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

/// <summary>Something that's so right now, as its maker last found it. Never changed once made: whoever has it reads on in it while a newer one is
/// put in place, on any thread. Gone through with foreach, nothing left for the garbage collector.</summary>
internal abstract class Fact<T>(T[] all) where T : IEquatable<T> {
    protected T[] All => all;
    internal int Count => all.Length;
    public ReadOnlySpan<T>.Enumerator GetEnumerator() => new ReadOnlySpan<T>(all).GetEnumerator();

    /// <summary>(For the maker) the same as this, in the same order: this one stays.</summary>
    protected bool Same(List<T>? now) => all.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(now));
}

/// <summary>What's going on in this frame that many ask about: who is with whom. Each fact has one maker, who publishes it whole; everybody else
/// only asks. Published where it's worked out, so whoever runs before that in a frame still has the last one's: somebody in it can have gone since.</summary>
internal sealed class Scene {
    /// <summary>Made by UpdateDps (Dps.cs).</summary>
    internal DpsLinks Dps { get; private set; } = DpsLinks.None;
    /// <summary>Made by UpdateHandDps (HandDps.cs), after it.</summary>
    internal Strokes Strokes { get; private set; } = Strokes.None;
    /// <summary>Made by UpdateKiss (Kiss.cs).</summary>
    internal Kisses Kisses { get; private set; } = Kisses.None;
    /// <summary>Made by UpdateOral (Oral.cs), after the DPS.</summary>
    internal Mouths Mouths { get; private set; } = Mouths.None;
    /// <summary>Made by UpdateCarry (Carry.cs).</summary>
    internal Carries Carries { get; private set; } = Carries.None;

    internal void Publish(DpsLinks dps) => Dps = dps;
    internal void Publish(Strokes strokes) => Strokes = strokes;
    internal void Publish(Kisses kisses) => Kisses = kisses;
    internal void Publish(Mouths mouths) => Mouths = mouths;
    internal void Publish(Carries carries) => Carries = carries;
}
