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
/// Stances, posed hands and carry poses change as the bones are posed. They answer as things stand at that moment.</summary>
/// <param name="stances">How everybody's legs are kept: KissLegs.cs writes it.</param>
/// <param name="posed">Which bones the hands have posed in this frame: Hands.cs writes it, and empties it as they begin (HandPlaceArm and Phone add theirs).</param>
internal sealed class Scene(Dictionary<nint, KissStance> stances, Dictionary<nint, HashSet<int>> posed) {
    // (Actors.cs publishes a new list whole, for readers on any thread - and GuestActors.cs its own, which count as yours)
    private volatile nint[] actorAddresses = Array.Empty<nint>();
    private volatile nint[] ownActors = Array.Empty<nint>(), guestActors = Array.Empty<nint>();
    internal ReadOnlySpan<nint> Actors => actorAddresses;
    internal void PublishActors(nint[] actors) { ownActors = actors; actorAddresses = [.. actors, .. guestActors]; }
    internal void PublishGuests(nint[] guests) { guestActors = guests; actorAddresses = [.. ownActors, .. guests]; }

    internal bool IsActor(nint who) {
        if(who == 0) return false;
        foreach(var a in actorAddresses) if(a == who) return true;
        return false;
    }

    /// <summary>Another plugin's (GuestActors.cs).</summary>
    internal bool IsGuest(nint who) => who != 0 && Array.IndexOf(guestActors, who) >= 0;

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
    internal PosedLegs Stances { get; } = new(stances);
    internal PosedHands Posed { get; } = new(posed);

    // (before "carry: pose" the hands, phones and others still see the last frame's)
    private readonly HashSet<nint> carryPosed = new(), carryCarriers = new();

    internal void BeginCarryPose() {
        carryPosed.Clear();
        carryCarriers.Clear();
    }

    internal bool MarkCarrier(nint who) => carryCarriers.Add(who);   // (the first one they carry gets their arms)
    internal void MarkCarried(nint who) => carryPosed.Add(who);

    /// <summary>Posed as the one carried. They can carry somebody else on top of that.</summary>
    internal bool CarryMoved(nint who) => carryPosed.Contains(who);
    internal bool Carrier(nint who) => carryCarriers.Contains(who);
    internal bool InCarryPose(nint who) => CarryMoved(who) || Carrier(who);
    internal int CarriedCount => carryPosed.Count;
    internal int CarrierCount => carryCarriers.Count;

    internal void AddCarriedTo(HashSet<nint> actors) {
        foreach(var who in carryPosed) actors.Add(who);
    }

    internal void AddCarriersTo(HashSet<nint> actors) {
        foreach(var who in carryCarriers) actors.Add(who);
    }

    /// <summary>Turned off or logged out. Stances, posed hands and carry poses are emptied by their makers.</summary>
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
