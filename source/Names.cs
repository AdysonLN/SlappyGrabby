using System;
using Dalamud.Game.ClientState.Objects.Enums;

namespace GrabbySlappy;

/// <summary>Who somebody is in the two logs.</summary>
internal sealed class Names(Func<nint, string> NameOf, Func<nint, nint> PairOfCopy, Func<nint, (bool You, bool Test, ActorOne? Actor)> LogActor, Func<nint, string?> LogPair) {
    private static string Numbered(string kind, object who) => SupportLog.Now?.Named(kind, who) ?? kind;

    /// <summary>Someone in a log line, by their address.</summary>
    internal Someone Who(nint actor) => new(NameOf(actor), AsOf(actor));
    internal Someone Who(nint actor, string uid) => new(actor != 0 ? NameOf(actor) : "a pair", APair(uid).As);
    /// <summary>A pair by their code. (Any thread.)</summary>
    internal static Someone APair(string uid) => new(uid, Numbered("pair", uid));
    internal static Someone AnActor(ActorOne actor) => new(actor.Label, Numbered("actor", actor));

    internal string AsOf(nint actor) {
        if(actor == 0) return "nobody";
        var real = PairOfCopy(actor) is var r and not 0 ? r : actor;
        var local = LogActor(real);
        if(local.You) return "you";
        if(local.Test) return "the test copy";
        if(local.Actor is { } a) return AnActor(a).As;
        if(LogPair(real) is { } uid) return APair(uid).As;
        foreach(var obj in Objects) {
            if(obj.Address != real) continue;
            // (GPose's copies have no id of their own: by where they are)
            object id = obj.GameObjectId is not (0 or 0xE0000000) ? obj.GameObjectId : real;
            return Numbered(obj.ObjectKind == ObjectKind.Pc ? "player" : "NPC", id);
        }
        return "somebody gone";
    }
}
