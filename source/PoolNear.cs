using System;
using SlappyProps;

namespace GrabbySlappy;

// A state goes to everybody around and is a while on its way. Whoever stands at the table and looks on sees every bit of how a cue's aimed: that goes to
// them by itself, small, and only while it moves. A server or a plugin that doesn't know of it has the state, as ever.
/// <summary>The cue as it's aimed, told right away between those who are close to the table.</summary>
internal sealed class PoolNear(GameParts parts, GameHub games) : Game(parts, games) {
    internal const float Looks = 4;                      // (metres from the table's side: near enough to look on)
    private const double Tells = .1, Fresh = .6;         // (seconds: how often at most; for so long what came this way goes before the state)
    private const string Word = "pa|";                   // (races have a table's name there, which is never that)
    private double toldAt;
    private string told = string.Empty;

    /// <summary>(Every frame that you're in a game.) Not once it's hit: the shot itself is in the state, and that shows the stroke.</summary>
    internal void Step(RpItem on, PoolBodies.PoolAct act) {
        var now = RpClock;
        if(!its.Server.Quicker || act.StruckFor >= 0 || now - toldAt is >= 0 and < Tells) return;
        toldAt = now;
        var says = Word + act.Key + "|" + act.Said.Says(); if(says == told) return;
        told = says; var to = WhoeverIsAbout(r => Sees(on, r.Owner)); if(to.Length > 0) Quickly(to, says);
    }
    /// <summary>Whether they're near enough to look on.</summary>
    internal static bool Sees(RpItem on, nint who) => ObjectAlive(who) && Root(who, out var at, out _, out _) && PoolTables.PoolOff(on.P, at) <= Looks;

    /// <summary>(One of those, from a pair.)</summary>
    internal void Hears(string uid, string text) {
        if(!text.StartsWith(Word, StringComparison.Ordinal) || !pairs.ByCode.TryGetValue(uid, out var r) || r.Owner == 0 || PoolSaid.Hear(text[Word.Length..]) is not { } said) return;
        (r.Games.PoolQuick, r.Games.PoolQuickAt) = (said, RpClock);
    }
    /// <summary>What they're at with their cue, by whatever came last. Whether they're at a table at all is only in the state.</summary>
    internal static PoolSaid? CueOf(GamesSide side) => side.Pool is { } pool && side.PoolQuick is { } quick && quick.Key == pool.Key && RpClock - side.PoolQuickAt is >= 0 and < Fresh ? quick : side.Pool;
}
