using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy;

// Whose copy somebody in GPose is. The copy has its original's name and nothing else of theirs to go by: no home world (65535, measured
// 2026-12-15), no id. So two with one name are told apart by Penumbra, which notes whom each was made from; what it doesn't know - it isn't
// there, or the copy was only just made - goes by the name alone.
internal static partial class Presence {
    private const int FirstPosed = 200, MostSteps = 4;
    private static readonly Dictionary<int, int> madeFrom = new();
    private static int madeFromAsOf = -1;

    /// <summary>The place in the game's list of who a copy was made from - a copy of a copy: of the first one's. -1: not known.</summary>
    private static int MadeFrom(int copy) {
        if(madeFromAsOf != AsOf) { madeFrom.Clear(); madeFromAsOf = AsOf; }
        if(madeFrom.TryGetValue(copy, out var known)) return known;
        var from = copy;
        try {
            var asked = Interface.GetIpcSubscriber<int, int>("Penumbra.GetCutsceneParentIndex");
            if(!asked.HasFunction) from = -1;
            for(var step = 0; from >= FirstPosed; step++) from = step < MostSteps ? asked.InvokeFunc(from) : -1;
        } catch(Exception) { from = -1; }
        return madeFrom[copy] = from;
    }

    /// <summary>Whether that copy is of who's at that place. Null: it isn't known (or who it was made from has gone, and somebody else has their place).</summary>
    private static bool? MadeFrom(IGameObject copy, string name, int place) {
        var from = MadeFrom(copy.ObjectIndex);
        return from == place ? true : from >= 0 && Objects[from]?.Name.TextValue == name ? false : null;
    }

    /// <summary>Somebody's copy in GPose. Null: there's none.</summary>
    /// <param name="not">Who isn't one, whatever they're called.</param>
    internal static IGameObject? CopyOf(IGameObject who, Func<nint, bool>? not = null) {
        // (looked through once a phase: it's every name there. One "not" is as good as another - there's only the one, your actors)
        if(copiesAsOf != AsOf) { copies.Clear(); copiesAsOf = AsOf; }
        if(copies.TryGetValue((who.Address, not != null), out var known)) return known;
        return copies[(who.Address, not != null)] = LookedFor(who, not);
    }
    private static readonly Dictionary<(nint Who, bool Not), IGameObject?> copies = new();
    private static int copiesAsOf = -1;

    private static IGameObject? LookedFor(IGameObject who, Func<nint, bool>? not) {
        var name = who.Name.TextValue;
        if(name.Length == 0) return null;
        IGameObject? maybe = null;
        foreach(var obj in Objects) {
            if(obj.ObjectIndex < FirstPosed || obj is not ICharacter || obj.Name.TextValue != name || not?.Invoke(obj.Address) == true) continue;
            var theirs = MadeFrom(obj, name, who.ObjectIndex);
            if(theirs == true) return obj;
            if(theirs == null) maybe ??= obj;
        }
        return maybe;
    }

    /// <summary>Whether that's a copy of theirs in GPose.</summary>
    internal static bool IsCopyOf(IGameObject copy, IGameObject who) =>
        copy.ObjectIndex >= FirstPosed && who.Name.TextValue is { Length: > 0 } name && copy.Name.TextValue == name && MadeFrom(copy, name, who.ObjectIndex) != false;

    /// <summary>Who a copy in GPose is of. Null: nobody who's there.</summary>
    internal static IGameObject? OriginalOf(IGameObject copy) {
        var name = copy.Name.TextValue;
        if(name.Length == 0) return null;
        if(MadeFrom(copy.ObjectIndex) is >= 0 and var from && Objects[from] is ICharacter its && its.Name.TextValue == name) return its;
        foreach(var obj in Objects) if(obj.ObjectIndex < FirstPosed && obj is ICharacter && obj.Name.TextValue == name) return obj;
        return null;
    }

    /// <summary>Whoever's at an address, if they're in the game's list.</summary>
    internal static IGameObject? At(nint address) => Place(address) is >= 0 and var place && Objects[place] is { } there && there.Address == address ? there : null;
}