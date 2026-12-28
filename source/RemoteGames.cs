using System.Collections.Generic;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>A pair at one of the games, as they say (Games.cs).</summary>
internal struct GamesSide {
    public GamesSide() { }
    // (at a pool table: RpPool.cs)
    internal PoolTables.PoolSaid? Pool;
    internal List<(string Key, PoolGame Game)>? PoolGames;
    internal readonly Dictionary<string, (string Line, PoolGame Game)> PoolLines = new();
    // (at a card table: RpCards.cs)
    internal CardTables.CardPair? Cards;
    internal List<(string Key, string Line, string Care)>? CardTables;
    internal long CardTick;
    internal List<(string Who, long Much)>? CardOwes, CardAcks;
    internal string CardLine = string.Empty;
    internal double CardLineAt = -9;
    // (at a chess board: RpBoards.cs)
    internal List<(string Key, string Line)>? Boards;
    internal (string Key, string Line)? BoardSaid;
    internal string BoardRead = string.Empty;
    internal BoardWish? BoardWish;
    internal bool BoardSat, BoardFresh;
    internal double BoardAt = -9, BoardHeard = -99;
    // (at a race track: RpRaces.cs)
    internal List<(string Key, string Line, string? Stream)>? Races;
    internal List<(string Key, int Left, string Who)>? RaceStarts;   // ("rcs": seconds till each of them starts, whose it is to start it)
    internal (string Key, string Line)? RaceWish;
    internal string RaceRead = string.Empty;
    internal string? RaceStream, RaceStreamed;
    internal RaceWish? RaceSaid;
    internal double RaceAt = -99;
}
