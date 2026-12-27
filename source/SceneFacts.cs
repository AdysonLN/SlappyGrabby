using System;
using System.Collections.Generic;
using System.Numerics;
using OralSet = (bool Bob, float BobSpeed, float BobFrom, float BobTo, bool Lick, float LickSpeed, float LickLength, bool Tongue, float LickVolume);

namespace GrabbySlappy;

// What else is a fact of the frame (Scene.cs), beside the DPS (DpsLinks.cs). No game in here (tests/Scene).

/// <summary>Whose legs are held for a kiss, a mouth or a grab, and how. Asked while the bones are posed: as it is then, not as it was when the frame
/// began.</summary>
internal readonly struct PosedLegs(Dictionary<nint, KissStance> all) {
    internal int Count => all.Count;
    internal bool Has(nint who) => all.ContainsKey(who);
    /// <summary>For reading only. Null: the game has their legs.</summary>
    internal KissStance? Of(nint who) => all.GetValueOrDefault(who);
}

/// <summary>Whom the hands have posed in this frame, and which bones of theirs. Asked while the bones are posed, as PosedLegs: whoever asks before the
/// hands' turn has the last frame's.</summary>
internal readonly struct PosedHands(Dictionary<nint, HashSet<int>> all) {
    internal Dictionary<nint, HashSet<int>>.KeyCollection Who => all.Keys;
    internal bool Has(nint who) => all.ContainsKey(who);
    internal bool Has(nint who, int bone) => all.TryGetValue(who, out var bones) && bones.Contains(bone);
}

/// <summary>A hand stroking a shaft, or fingering: whose shaft or hole, whose hand, which (as a DPS's).</summary>
internal readonly record struct Stroke(nint From, nint On, int Which, bool Finger) {
    // The hand can still be on its way. The voice waits for contact.
    internal bool FingersIn { get; init; }
}

/// <summary>Every hand stroking or fingering now: the DPS here, and pairs' strokes this game wasn't told a DPS of. Moans and faces go by it.</summary>
internal sealed class Strokes : Fact<Stroke> {
    internal static readonly Strokes None = new([]);
    private Strokes(Stroke[] all) : base(all) { }
    internal static Strokes Of(Strokes was, List<Stroke>? now) => was.Same(now) ? was : now is { Count: > 0 } ? new(now.ToArray()) : None;

    /// <summary>That hand fingers them, not strokes.</summary>
    internal bool Fingers(nint from, nint on, int which) {
        foreach(var s in All) if(s.Finger && s.From == from && s.On == on && s.Which == which) return true;
        return false;
    }

    /// <summary>Somebody is fingering them, even if the hand is still on its way.</summary>
    internal bool Fingered(nint who) {
        foreach(var s in All) if(s.From == who && s.Finger) return true;
        return false;
    }

    /// <summary>Any hand's fingers have been in them lately. A hand too far away to pose counts as in.</summary>
    internal bool FingersIn(nint who) {
        foreach(var s in All) if(s.From == who && s.FingersIn) return true;
        return false;
    }

    /// <summary>Their own hand is on them: fingering, or stroking.</summary>
    internal bool OnSelf(nint who, bool finger) {
        foreach(var s in All) if(s.From == who && s.On == who && s.Finger == finger) return true;
        return false;
    }
}

/// <summary>A kiss: on which point of their skin (below 0: their lips), how the head's turned about on it, which lot of sounds.</summary>
internal readonly record struct KissLink(nint Kisser, nint Target, int Vertex, Vector2 Tilt, int Sounds) {
    internal const int Lips = -2;
}

/// <summary>Every kiss going.</summary>
internal sealed class Kisses : Fact<KissLink> {
    internal static readonly Kisses None = new([]);
    private Kisses(KissLink[] all) : base(all) { }
    internal static Kisses Of(Kisses was, List<KissLink>? now) => was.Same(now) ? was : now is { Count: > 0 } ? new(now.ToArray()) : None;

    internal bool By(nint who) {
        foreach(var k in All) if(k.Kisser == who) return true;
        return false;
    }

    /// <summary>Their lips are in one: kissing, or kissed on them.</summary>
    internal bool Lips(nint who) {
        foreach(var k in All) if(k.Kisser == who || (k.Target == who && k.Vertex == KissLink.Lips)) return true;
        return false;
    }
}

/// <summary>A mouth (<paramref name="On"/>'s) that bobs on somebody or licks them, as its owner has it set.</summary>
internal readonly record struct OralLink(nint From, nint On, bool Lick, DpsHole MouthHole, OralSet Set);

/// <summary>Every mouth that moves in a DPS. One that's told to keep still isn't in it.</summary>
internal sealed class Mouths : Fact<OralLink> {
    internal static readonly Mouths None = new([]);
    private Mouths(OralLink[] all) : base(all) { }
    internal static Mouths Of(Mouths was, List<OralLink>? now) => was.Same(now) ? was : now is { Count: > 0 } ? new(now.ToArray()) : None;

    /// <summary>In one, on either side.</summary>
    internal bool Has(nint who) {
        foreach(var o in All) if(o.On == who || o.From == who) return true;
        return false;
    }

    /// <summary>Theirs is the mouth.</summary>
    internal bool By(nint who) {
        foreach(var o in All) if(o.On == who) return true;
        return false;
    }

    /// <summary>This one's mouth on that one. Null: not moving there.</summary>
    internal OralLink? Between(nint from, nint on) {
        foreach(var o in All) if(o.From == from && o.On == on) return o;
        return null;
    }
}

/// <summary>Everybody carried, whoever's carried by somebody else in it after them.</summary>
internal sealed class Carries : Fact<CarryPair> {
    internal static readonly Carries None = new([]);
    private Carries(CarryPair[] all) : base(all) { }
    internal static Carries Of(Carries was, List<CarryPair>? now) => was.Same(now) ? was : now is { Count: > 0 } ? new(now.ToArray()) : None;

    /// <summary>In one, on either side.</summary>
    internal bool Has(nint who) {
        foreach(var c in All) if(c.Carrier == who || c.Carried == who) return true;
        return false;
    }

    /// <summary>...and it has begun to move them.</summary>
    internal bool Moves(nint who) {
        foreach(var c in All) if(c.Weight > .001f && (c.Carrier == who || c.Carried == who)) return true;
        return false;
    }

    /// <summary>...how far, 0..1.</summary>
    internal float Share(nint who) {
        var most = 0f;
        foreach(var c in All) if(c.Carrier == who || c.Carried == who) most = MathF.Max(most, c.Weight);
        return MathF.Min(most, 1f);
    }
}
