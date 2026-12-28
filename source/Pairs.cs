using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace GrabbySlappy;

/// <summary>Who around you is a pair, and whose a character is: by their sync code, by their character's hash, by where it is. A pair is here
/// from their first state on, till RemoteStates lets go of them; who may be one at all, the PairRoster knows.</summary>
/// <param name="pairOfCopy">The real pair a copy is of (0: not a pair's copy).</param>
internal sealed class Pairs(Func<nint, nint> pairOfCopy) {
    private readonly Dictionary<string, RemotePlayer> remotes = new();   // (by their sync code)
    private readonly Dictionary<string, nint> byIdent = new();           // (every player around, pair or not)

    internal Dictionary<string, RemotePlayer> ByCode => remotes;
    internal Dictionary<string, RemotePlayer>.ValueCollection All => remotes.Values;
    internal Dictionary<string, nint> ByIdent => byIdent;

    /// <summary>The real pair a copy is of (0: not a pair's copy).</summary>
    internal nint PairOfCopy(nint actor) => pairOfCopy(actor);

    /// <summary>A pair's copy: who it's a copy of. Anyone else: themselves.</summary>
    internal nint RealOf(nint actor) => pairOfCopy(actor) is var real and not 0 ? real : actor;

    internal RemotePlayer? For(nint actor) {
        if(actor == 0) return null;
        var real = RealOf(actor);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && (remote.Owner == actor || remote.Owner == real || pairOfCopy(remote.Owner) == real)) return remote;
        return null;
    }

    /// <summary>The players around, by their character hash (what pairs call each other by).</summary>
    internal void RefreshIdents() {
        byIdent.Clear();
        foreach(var obj in Objects) {
            if(obj.ObjectIndex >= 200 || obj.ObjectKind != ObjectKind.Pc || obj is not IPlayerCharacter pc) continue;
            byIdent[Presence.IdentOf(pc).Ident] = pc.Address;
        }
    }

    internal string IdentOf(nint actor) {
        actor = RealOf(actor);   // (a pair's copy: who it's a copy of)
        if(ObjectPlace(actor) is >= 0 and var place && Objects[place] is { } obj && obj.Address == actor) {
            if(obj.ObjectIndex >= 200 || obj is not IPlayerCharacter pc) return string.Empty;   // (GPose copies, NPCs: not shared)
            return Presence.IdentOf(pc).Ident;
        }
        return string.Empty;
    }

    internal string NameOf(nint actor) {
        var real = RealOf(actor);
        foreach(var obj in Objects) if(obj.Address == real) return obj.Name.TextValue;
        return "Someone";
    }
    internal static string FirstName(string name) => name.Split(' ')[0];

    internal bool IsPlayer(nint actor) {
        var real = RealOf(actor);
        foreach(var obj in Objects) if(obj.Address == real) return obj.ObjectKind == ObjectKind.Pc;
        return false;
    }
}
