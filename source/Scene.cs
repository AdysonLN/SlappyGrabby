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
/// only asks. Published where it's worked out, so whoever runs before that in a frame still has the last one's: somebody in it can have gone since.
/// Two aren't published but change under way, while the bones are posed: Stances and Posed answer as it is at that moment.</summary>
/// <param name="stances">How everybody's legs are kept: KissLegs.cs writes it (and Crouch, GposeStance and SurfaceBody, where they have the legs).</param>
/// <param name="posed">Which bones the hands have posed in this frame: Hands.cs writes it, and empties it as they begin (HandPlaceArm and Phone add theirs).</param>
internal sealed class Scene(Dictionary<nint, KissStance> stances, Dictionary<nint, HashSet<int>> posed) {
    // (Actors.cs publishes a new list whole, for readers on any thread)
    private volatile nint[] actorAddresses = Array.Empty<nint>();
    internal ReadOnlySpan<nint> Actors => actorAddresses;
    internal void PublishActors(nint[] actors) => actorAddresses = actors;

    internal bool IsActor(nint who) {
        if(who == 0) return false;
        foreach(var a in actorAddresses) if(a == who) return true;
        return false;
    }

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
    internal Stances Stances { get; } = new(stances);
    internal PosedHands Posed { get; } = new(posed);

    /// <summary>Nothing going any more, till their makers find something: turned off or logged out. (Stances and Posed are their makers' to empty: KissStancesLetGo in KissLegs.cs, and the hands as they begin.)</summary>
    internal void Over() {
        Dps = DpsLinks.None;
        Strokes = Strokes.None;
        Kisses = Kisses.None;
        Mouths = Mouths.None;
        Carries = Carries.None;
    }

    internal void Publish(DpsLinks dps) => Dps = dps;
    internal void Publish(Strokes strokes) => Strokes = strokes;
    internal void Publish(Kisses kisses) => Kisses = kisses;
    internal void Publish(Mouths mouths) => Mouths = mouths;
    internal void Publish(Carries carries) => Carries = carries;
}
