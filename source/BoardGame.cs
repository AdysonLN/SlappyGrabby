using System;
using System.Collections.Generic;
using System.Text;

namespace SlappyProps;

// Chess or checkers between two: who sits there, what they play for, every move made. The moves are all that's told of a game: everybody's plugin plays them out
// by the rules by itself, so nothing but what the rules allow is ever shown. Whoever put the board up keeps it (BoardKeeper); the two say what they'd like.
internal sealed class BoardSeat { public string Who = string.Empty; public bool Ready, Away; public int Won; public double Left; public bool There => Who.Length > 0; public void Clear() { (Who, Ready, Away, Won, Left) = (string.Empty, false, false, 0, 0); } }

/// <summary>A game of chess or checkers as everybody at the board knows it: who sits there, the moves so far, the clocks, how it ended.</summary>
internal sealed class BoardGame {
    internal const int MovesMost = 700;
    public int No { get; private set; } public int Round { get; private set; } public int Rules { get; private set; } public int Minutes { get; private set; }
    public int Plus { get; private set; } public int First { get; private set; } public int Winner { get; private set; } = -1; public int DrawAt { get; private set; } = -1;
    public int BackAt { get; private set; } = -1; public int Drawn { get; private set; } public int Offers { get; private set; } public bool On { get; private set; } public long Stake { get; private set; } public BoardKind Kind { get; private set; } public BoardEnd End { get; private set; } public BoardSeat[] Seats { get; } = { new(), new() }; public List<int> Moves { get; } = new(); public string[] Played { get; } = { string.Empty, string.Empty };   // (Played: who had that game, once it's over - one of them may have left)
    public BoardRules Play { get; private set; } = BoardRules.Make(BoardKind.Chess, 0);
    /// <summary>Which seat has the ones that start: turned round after every game. Offers: 1 2 a draw, 4 8 taking it back, 16 32 another one (seat 0, seat 1).</summary>
    public int Turn => !On ? -1 : Play.Turn > 0 ? First : 1 - First;
    public int SeatOf(string who) => who.Length == 0 ? -1 : Seats[0].Who == who ? 0 : Seats[1].Who == who ? 1 : -1;
    /// <summary>1 or -1: whose pieces that seat has.</summary>
    public int Side(int seat) => seat == First ? 1 : -1;
    public bool Timed => Minutes > 0; public bool Full => Seats[0].There && Seats[1].There;
    public void Fresh() { Moves.Clear(); Played[0] = Played[1] = string.Empty; Play = BoardRules.Make(Kind, Rules); (End, Winner, DrawAt, BackAt, Offers) = (BoardEnd.None, -1, -1, -1, 0); foreach(var s in Seats) { s.Left = Minutes * 60; s.Ready = false; } }
    public void Do(int number) { Moves.Add(number); Play.Do(number); }
    /// <summary>As it was so many moves ago.</summary>
    public void Back(int by) { var keep = Moves.GetRange(0, Math.Max(0, Moves.Count - by)); Moves.Clear(); Play = BoardRules.Make(Kind, Rules); foreach(var m in keep) Do(m); }

    // ---- what whoever keeps it does with it (BoardKeeper)
    internal void Sets(BoardKind kind, int rules, int minutes, int plus, long stake) => (Kind, Rules, Minutes, Plus, Stake) = (kind, rules, minutes, plus, stake);
    /// <summary>Something's another way: told anew.</summary>
    internal void Changed() => No = (No + 1) & 0x3FFFFFFF;
    /// <summary>The next one, nothing moved yet.</summary>
    internal void Next() { Round++; Fresh(); }
    internal void Starts(int seat) => First = seat;
    internal void Begins() => On = true;
    internal void Stops() => On = false;
    internal void Offer(int bit) => Offers |= bit;
    internal void AsksDraw(int seat) { Offer(1 << seat); DrawAt = Moves.Count; }
    internal void AsksBack(int seat) { Offer(4 << seat); BackAt = Moves.Count; }
    /// <summary>To what that seat asked: no.</summary>
    internal void SaysNo(int asker) => Offers &= ~(5 << asker);
    /// <summary>Answered, or moved on: nothing's asked any more.</summary>
    internal void Settled() { Offers &= ~15; (DrawAt, BackAt) = (-1, -1); }
    internal void NoneDrawn() => Drawn = 0;
    internal void Ends(BoardEnd how, int winner) { (On, End, Winner) = (false, how, winner); (Played[0], Played[1]) = (Seats[0].Who, Seats[1].Who); Offers = 0; if(winner is 0 or 1) Seats[winner].Won++; else Drawn++; }

    private static readonly double[] none = { 0, 0 };
    public string Say() {
        var t = new StringBuilder(80 + Moves.Count * 2); t.Append('1'); void P(long v) => CardLetters.Put(t, v); void B(int v) => CardLetters.PutBits(t, v);
        P(No); B((int)Kind | (On ? 2 : 0) | First << 2 | Rules << 3); P(Round); P(Minutes); P(Plus); P(Stake); B((int)End); B(Winner + 1); P(DrawAt + 1); P(BackAt + 1); B(Offers); P(Drawn); foreach(var p in Played) CardLetters.PutName(t, p);
        foreach(var s in Seats) { CardLetters.PutName(t, s.Who); B((s.Ready ? 4 : 0) | (s.Away ? 8 : 0)); P(s.Won); P((long)Math.Max(0, Math.Round(s.Left * 10))); }
        P(Moves.Count); foreach(var m in Moves) { B(m & 63); B(m >> 6); } return t.ToString();
    }
    /// <summary>Read back; had: what was known before, so a game that only went on isn't played through again. Null: nonsense, or a move the rules don't have.</summary>
    public static BoardGame? Hear(string t, BoardGame? had) {
        if(t.Length < 20 || t[0] != '1') return null; var at = 1; var ok = true; int I(int most) { if(!ok || !CardLetters.Get(t, ref at, out int v, most)) { ok = false; return 0; } return v; } int B() { if(!ok || !CardLetters.Bits(t, ref at, out var v)) { ok = false; return 0; } return v; }
        var g = new BoardGame { No = I(1 << 30) }; var f = B(); g.Kind = (BoardKind)(f & 1); g.On = (f & 2) != 0; g.First = f >> 2 & 1; g.Rules = f >> 3; g.Round = I(1 << 30); g.Minutes = I(180); g.Plus = I(180); if(!CardLetters.Get(t, ref at, out long stake, CardRules.MostGil)) return null; g.Stake = stake; g.End = (BoardEnd)Math.Min(B(), (int)BoardEnd.Left); g.Winner = Math.Min(B(), 3) - 1; g.DrawAt = I(MovesMost + 1) - 1; g.BackAt = I(MovesMost + 1) - 1; g.Offers = B(); g.Drawn = I(9999); for(var i = 0; i < 2; i++) if(!ok || !CardLetters.Name(t, ref at, out g.Played[i])) return null;
        foreach(var s in g.Seats) { if(!ok || !CardLetters.Name(t, ref at, out s.Who)) return null; var b = B(); (s.Ready, s.Away) = ((b & 4) != 0, (b & 8) != 0); s.Won = I(9999); s.Left = I(180 * 60 * 10 + 180 * 10 * MovesMost) / 10.0; }
        var n = I(MovesMost); if(!ok || at + n * 2 != t.Length) return null; var moves = new int[n]; for(var i = 0; i < n; i++) moves[i] = B() | B() << 6; if(!ok) return null;
        var same = had != null && had.Kind == g.Kind && had.Rules == g.Rules && had.Round == g.Round && had.Moves.Count <= n; for(var i = 0; same && i < had!.Moves.Count; i++) same = had.Moves[i] == moves[i];
        if(same) { g.Play = had!.Play; g.Moves.AddRange(had.Moves); } else g.Play = BoardRules.Make(g.Kind, g.Rules);
        for(var i = g.Moves.Count; i < n; i++) { if(moves[i] >= g.Play.Moves.Count || g.Play.End != BoardEnd.None) return null; g.Do(moves[i]); } return g;
    }
}

/// <summary>What somebody at a board says to it, all of it every time: where they sit, what they'd like. Seat: 0 none, 1 whichever's free, 2 and 3 that one.</summary>
internal sealed class BoardWish {
    public int Seat, Round, Ply = -1, Move = -1, DrawAt = -1, BackAt = -1, NoAt = -1, YesAt = -1, Up = -1; public bool Ready, Gives, Again;   // (NoAt, YesAt: to what the other one asked at that move; Up: the square of the piece they've in their hand)
    public string Say() { var t = new StringBuilder(24); t.Append('1'); void P(long v) => CardLetters.Put(t, v); CardLetters.PutBits(t, Seat | (Ready ? 4 : 0) | (Gives ? 8 : 0) | (Again ? 16 : 0)); CardLetters.PutBits(t, 0); P(Round); P(Ply + 1); P(Move + 1); P(DrawAt + 1); P(BackAt + 1); P(NoAt + 1); P(YesAt + 1); P(Up + 1); return t.ToString(); }
    public static BoardWish? Hear(string t) {
        if(t.Length is < 10 or > 60 || t[0] != '1') return null; var at = 1; var w = new BoardWish(); if(!CardLetters.Bits(t, ref at, out var f) || !CardLetters.Bits(t, ref at, out _) || !CardLetters.Get(t, ref at, out w.Round, 1 << 30)) return null; (w.Seat, w.Ready, w.Gives, w.Again) = (f & 3, (f & 4) != 0, (f & 8) != 0, (f & 16) != 0); var ok = true;
        int G(int most) { ok &= CardLetters.Get(t, ref at, out int v, most); return v - 1; } (w.Ply, w.Move, w.DrawAt, w.BackAt, w.NoAt, w.YesAt, w.Up) = (G(800), G(4096), G(800), G(800), G(800), G(800), G(64)); return ok ? w : null;
    }
}

/// <summary>Whoever put the board up runs its game: takes what the two at it would like, and allows what the rules do.</summary>
internal sealed class BoardKeeper {
    public BoardGame Game { get; } = new(); private readonly Dictionary<string, (BoardWish Said, double At)> heard = new(); private double startAt = -1, wasAt = -1, againAt = -1; private readonly Random random = new();
    internal const double Gone = 25, Leaves = 180, Claims = 60;   // (seconds not heard of: gone, if nothing's on; their seat's kept in the middle of a game; the other one may call it won)
    /// <summary>Settings, while nothing's on.</summary>
    public bool Set(BoardKind kind, int rules, int minutes, int plus, long stake) { var g = Game; if(g.On) return false; if((g.Kind, g.Rules, g.Minutes, g.Plus, g.Stake) == (kind, rules, minutes, plus, stake)) return true; g.Sets(kind, rules, minutes, plus, stake); g.Next(); New(); return true; }
    private void New() => Game.Changed();
    public BoardWish? Said(string who) => heard.TryGetValue(who, out var h) ? h.Said : null;

    public void Take(string who, BoardWish w, double now) {
        if(who.Length != 4) return; if(w.Seat != 0 || !heard.ContainsKey(who)) heard[who] = (w, now); if(heard.Count > 40) foreach(var k in new List<string>(heard.Keys)) if(now - heard[k].At > Leaves) heard.Remove(k); var g = Game; var i = g.SeatOf(who);
        // (up in the middle of a game: their seat's kept, they may come back to it)
        if(w.Seat == 0) { if(i >= 0 && !(g.On && g.Moves.Count >= 2)) Up(i); return; }
        if(i < 0) { i = w.Seat >= 2 ? w.Seat - 2 : g.Seats[0].There ? 1 : 0; if(g.Seats[i].There && w.Seat == 1) i = 1 - i; if(g.Seats[i].There || g.On) return; g.Seats[i].Clear(); g.Seats[i].Who = who; if(g.End != BoardEnd.None) g.Next(); startAt = -1; New(); }
        var s = g.Seats[i]; var o = g.Seats[1 - i]; if(s.Away) { s.Away = false; New(); }
        if(w.Round != g.Round) return; if(w.Ready != s.Ready && !g.On) { s.Ready = w.Ready; New(); }
        if(!g.On) { if(g.End != BoardEnd.None && w.Again) { var bit = 16 << i; if((g.Offers & bit) == 0) { g.Offer(bit); New(); } } return; }
        if(w.Gives) { Ends(BoardEnd.GaveUp, 1 - i); return; } var n = g.Moves.Count;
        if(o.Away && w.YesAt == n && now - (heard.TryGetValue(o.Who, out var last) ? last.At : -999) > Claims) { Ends(BoardEnd.Left, i); return; }
        if(w.Ply == n && g.Turn == i && w.Move >= 0 && w.Move < g.Play.Moves.Count) { Moves(w.Move, now); return; }
        // a draw? taking it back? Asked once, till it's answered or the next move's made
        if(w.DrawAt == n && (g.Offers & 1 << i) == 0 && g.DrawAt != n) { g.AsksDraw(i); New(); }
        if(w.BackAt == n && n > 0 && (g.Offers & 4 << i) == 0 && g.BackAt != n && (n > 1 || g.Turn != i)) { g.AsksBack(i); New(); return; }
        if((g.Offers & 1 << 1 - i) != 0 && (w.YesAt == n || w.DrawAt == n)) { Ends(BoardEnd.Agreed, 2); return; } if((g.Offers & 4 << 1 - i) != 0 && w.YesAt == n) { Backs(1 - i); return; }
        if((g.Offers & 5 << 1 - i) != 0 && w.NoAt == n) { g.SaysNo(1 - i); New(); }
    }
    private void Backs(int asker) { var g = Game; g.Back(g.Turn == asker ? 2 : 1); g.Settled(); New(); }
    private void Up(int i) { var g = Game; var o = g.Seats[1 - i]; if(g.On) { if(g.Moves.Count >= 2 && o.There) Ends(BoardEnd.Left, 1 - i); else { g.Stops(); g.Next(); } } g.Seats[i].Clear(); if(!g.Seats[0].There && !g.Seats[1].There) g.Seats[0].Won = g.Seats[1].Won = 0; else o.Won = 0; g.NoneDrawn(); startAt = -1; New(); }
    private void Begins(double now) { Game.Begins(); wasAt = now; startAt = againAt = -1; New(); }
    private void Moves(int number, double now) {
        var g = Game; var i = g.Turn; if(g.Timed && g.Moves.Count >= 2) g.Seats[i].Left += g.Plus; g.Do(number); g.Settled(); wasAt = now; New();
        if(g.Play.End is not BoardEnd.None and var end) Ends(end, end is BoardEnd.Mate or BoardEnd.Out ? i : 2); else if(g.Moves.Count >= BoardGame.MovesMost) Ends(BoardEnd.Dull, 2);
    }
    private void Ends(BoardEnd how, int winner) { Game.Ends(how, winner); againAt = -1; New(); }
    /// <summary>there: whether they're still here, and say so.</summary>
    public void Step(double now, Func<string, bool> there) {
        var g = Game; for(var i = 0; i < 2; i++) { var s = g.Seats[i]; if(s.Who.Length == 0) continue; var ago = there(s.Who) ? 0 : now - (heard.TryGetValue(s.Who, out var h) ? h.At : now); if(ago > Leaves || ago > Gone && !g.On) { Up(i); continue; } var away = ago > 6; if(away != s.Away) { s.Away = away; New(); } }
        if(!g.On) {
            // (both there: off it goes; for gil, or against the clock, once both have said so)
            if(g.End == BoardEnd.None && g.Full) { if(startAt < 0) startAt = now + 1.6; if(g.Seats[0].Ready && g.Seats[1].Ready || g.Stake == 0 && !g.Timed && now > startAt) { if(g.Seats[0].Won + g.Seats[1].Won + g.Drawn == 0) g.Starts(random.Next(2)); g.Fresh(); Begins(now); } } else startAt = -1;
            if(g.End != BoardEnd.None && g.Full && (g.Offers & 48) == 48) { if(againAt < 0) againAt = now + .4; if(now > againAt) { g.Starts(1 - g.First); g.Next(); Begins(now); } }
            return;
        }
        var turn = g.Turn; var ran = Math.Clamp(now - wasAt, 0, 5); wasAt = now;
        // (the clocks stand still till each has made a move)
        if(g.Timed && g.Moves.Count >= 2) { var s = g.Seats[turn]; s.Left -= ran; if(s.Left <= 0) { s.Left = 0; Ends(BoardEnd.Time, CanWin(1 - turn) ? 1 - turn : 2); return; } }
    }
    /// <summary>Whether that seat could still mate at all (else it's a draw when the other's time is up).</summary>
    private bool CanWin(int seat) { var g = Game; if(g.Kind == BoardKind.Checkers) return true; int side = g.Side(seat), small = 0; foreach(var p in g.Play.At) switch(p * side) { case 1 or 4 or 5: return true; case 2 or 3: small++; break; } return small > 1; }
}
