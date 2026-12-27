using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Enums;

namespace GrabbySlappy;

/// <summary>Who somebody is in the two logs.</summary>
internal sealed class Names(Pairs pairs, ActorSettings actorSettings, Func<nint, bool> testCopy, Func<IReadOnlyList<ActorOne>> actors) {
    private static string Numbered(string kind, object who) => SupportLog.Now?.Named(kind, who) ?? kind;

    /// <summary>Someone in a log line, by their address.</summary>
    internal Someone Who(nint actor) => new(pairs.NameOf(actor), AsOf(actor));
    internal Someone Who(RemotePlayer remote) => Who(remote.Owner != 0 ? remote.Owner : remote.BoundActor, remote.Uid);
    internal Someone Who(nint actor, string uid) => new(actor != 0 ? pairs.NameOf(actor) : "a pair", APair(uid).As);
    /// <summary>A pair by their code. (Any thread.)</summary>
    internal static Someone APair(string uid) => new(uid, Numbered("pair", uid));
    internal static Someone AnActor(ActorOne actor) => new(actor.Label, Numbered("actor", actor));

    internal string AsOf(nint actor) {
        if(actor == 0) return "nobody";
        var real = pairs.RealOf(actor);
        var local = Local(real);
        if(local.You) return "you";
        if(local.Test) return "the test copy";
        if(local.Actor is { } a) return AnActor(a).As;
        if(pairs.For(real)?.Uid is { } uid) return APair(uid).As;
        foreach(var obj in Objects) {
            if(obj.Address != real) continue;
            // (GPose's copies have no id of their own: by where they are)
            object id = obj.GameObjectId is not (0 or 0xE0000000) ? obj.GameObjectId : real;
            return Numbered(obj.ObjectKind == ObjectKind.Pc ? "player" : "NPC", id);
        }
        return "somebody gone";
    }

    private (bool You, bool Test, ActorOne? Actor) Local(nint who) {
        if(who == Objects.LocalPlayer?.Address || Client.IsGPosing && who == actorSettings.GposeSelfCopy()?.Address) return (true, false, null);
        if(testCopy(who)) return (false, true, null);
        foreach(var a in actors()) if(a.Address == who) return (false, false, a);
        return default;
    }
}
