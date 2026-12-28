using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SlappyProps;

// Chess or checkers between two: who sits there, what they play for, every move made. The moves are all that's told of a game: everybody's plugin plays them out
// by the rules by itself, so nothing but what the rules allow is ever shown. Whoever put the board up keeps it (BoardKeeper); the two say what they'd like.
internal sealed class BoardSeat { public string Who = string.Empty; public int Bot; public bool Ready, Away; public int Won; public double Left; public bool There => Who.Length > 0 || Bot > 0; public void Clear() { (Who, Bot, Ready, Away, Won, Left) = (string.Empty, 0, false, false, 0, 0); } }   // (Bot: 1 to 3, how good it is)

internal sealed class BoardGame {
    internal const int MovesMost = 700;
    public int No, Round, Rules, Minutes, Plus, First, Winner = -1, DrawAt = -1, BackAt = -1, Drawn, Offers; public bool On; public long Stake; public BoardKind Kind; public BoardEnd End; public readonly BoardSeat[] Seats = { new(), new() }; public readonly List<int> Moves = new(); public readonly string[] Played = { string.Empty, string.Empty };   // (Played: who had that game, once it's over - one of them may have left)
    public BoardRules Play = BoardRules.Make(BoardKind.Chess, 0);
    /// <summary>Which seat has the ones that start: turned round after every game. Offers: 1 2 a draw, 4 8 taking it back, 16 32 another one (seat 0, seat 1).</summary>
    public int Turn => !On ? -1 : Play.Turn > 0 ? First : 1 - First;
    public int SeatOf(string who) => who.Length == 0 ? -1 : Seats[0].Who == who ? 0 : Seats[1].Who == who ? 1 : -1;
    /// <summary>1 or -1: whose pieces that seat has.</summary>
    public int Side(int seat) => seat == First ? 1 : -1;
    public bool Timed => Minutes > 0; public bool Full => Seats[0].There && Seats[1].There; public bool Alone => Seats[0].Bot > 0 || Seats[1].Bot > 0;
    public void Fresh() { Moves.Clear(); Played[0] = Played[1] = string.Empty; Play = BoardRules.Make(Kind, Rules); (End, Winner, DrawAt, BackAt, Offers) = (BoardEnd.None, -1, -1, -1, 0); foreach(var s in Seats) { s.Left = Minutes * 60; s.Ready = false; } }
    public void Do(int number) { Moves.Add(number); Play.Do(number); }
    /// <summary>As it was so many moves ago.</summary>
    public void Back(int by) { var keep = Moves.GetRange(0, Math.Max(0, Moves.Count - by)); Moves.Clear(); Play = BoardRules.Make(Kind, Rules); foreach(var m in keep) Do(m); }

    private static readonly double[] none = { 0, 0 };
    public string Say() {
        var t = new StringBuilder(80 + Moves.Count * 2); t.Append('1'); void P(long v) => CardLetters.Put(t, v); void B(int v) => CardLetters.PutBits(t, v);
        P(No); B((int)Kind | (On ? 2 : 0) | First << 2 | Rules << 3); P(Round); P(Minutes); P(Plus); P(Stake); B((int)End); B(Winner + 1); P(DrawAt + 1); P(BackAt + 1); B(Offers); P(Drawn); foreach(var p in Played) CardLetters.PutName(t, p);
        foreach(var s in Seats) { CardLetters.PutName(t, s.Who); B(s.Bot | (s.Ready ? 4 : 0) | (s.Away ? 8 : 0)); P(s.Won); P((long)Math.Max(0, Math.Round(s.Left * 10))); }
        P(Moves.Count); foreach(var m in Moves) { B(m & 63); B(m >> 6); } return t.ToString();
    }
    /// <summary>Read back; had: what was known before, so a game that only went on isn't played through again. Null: nonsense, or a move the rules don't have.</summary>
    public static BoardGame? Hear(string t, BoardGame? had) {
        if(t.Length < 20 || t[0] != '1') return null; var at = 1; var ok = true; int I(int most) { if(!ok || !CardLetters.Get(t, ref at, out int v, most)) { ok = false; return 0; } return v; } int B() { if(!ok || !CardLetters.Bits(t, ref at, out var v)) { ok = false; return 0; } return v; }
        var g = new BoardGame { No = I(1 << 30) }; var f = B(); g.Kind = (BoardKind)(f & 1); g.On = (f & 2) != 0; g.First = f >> 2 & 1; g.Rules = f >> 3; g.Round = I(1 << 30); g.Minutes = I(180); g.Plus = I(180); if(!CardLetters.Get(t, ref at, out long stake, CardRules.MostGil)) return null; g.Stake = stake; g.End = (BoardEnd)Math.Min(B(), (int)BoardEnd.Left); g.Winner = Math.Min(B(), 3) - 1; g.DrawAt = I(MovesMost + 1) - 1; g.BackAt = I(MovesMost + 1) - 1; g.Offers = B(); g.Drawn = I(9999); for(var i = 0; i < 2; i++) if(!ok || !CardLetters.Name(t, ref at, out g.Played[i])) return null;
        foreach(var s in g.Seats) { if(!ok || !CardLetters.Name(t, ref at, out s.Who)) return null; var b = B(); (s.Bot, s.Ready, s.Away) = (b & 3, (b & 4) != 0, (b & 8) != 0); s.Won = I(9999); s.Left = I(180 * 60 * 10 + 180 * 10 * MovesMost) / 10.0; }
        var n = I(MovesMost); if(!ok || at + n * 2 != t.Length) return null; var moves = new int[n]; for(var i = 0; i < n; i++) moves[i] = B() | B() << 6; if(!ok) return null;
        var same = had != null && had.Kind == g.Kind && had.Rules == g.Rules && had.Round == g.Round && had.Moves.Count <= n; for(var i = 0; same && i < had!.Moves.Count; i++) same = had.Moves[i] == moves[i];
        if(same) { g.Play = had!.Play; g.Moves.AddRange(had.Moves); } else g.Play = BoardRules.Make(g.Kind, g.Rules);
        for(var i = g.Moves.Count; i < n; i++) { if(moves[i] >= g.Play.Moves.Count || g.Play.End != BoardEnd.None) return null; g.Do(moves[i]); } return g;
    }
}

/// <summary>What somebody at a board says to it, all of it every time: where they sit, what they'd like. Seat: 0 none, 1 whichever's free, 2 and 3 that one.</summary>
internal sealed class BoardWish {
    public int Seat, Round, Ply = -1, Move = -1, DrawAt = -1, BackAt = -1, NoAt = -1, YesAt = -1, Up = -1, Bot; public bool Ready, Gives, Again;   // (NoAt, YesAt: to what the other one asked at that move; Up: the square of the piece they've in their hand)
    public string Say() { var t = new StringBuilder(24); t.Append('1'); void P(long v) => CardLetters.Put(t, v); CardLetters.PutBits(t, Seat | (Ready ? 4 : 0) | (Gives ? 8 : 0) | (Again ? 16 : 0)); CardLetters.PutBits(t, Bot); P(Round); P(Ply + 1); P(Move + 1); P(DrawAt + 1); P(BackAt + 1); P(NoAt + 1); P(YesAt + 1); P(Up + 1); return t.ToString(); }
    public static BoardWish? Hear(string t) {
        if(t.Length is < 10 or > 60 || t[0] != '1') return null; var at = 1; var w = new BoardWish(); if(!CardLetters.Bits(t, ref at, out var f) || !CardLetters.Bits(t, ref at, out w.Bot) || !CardLetters.Get(t, ref at, out w.Round, 1 << 30)) return null; (w.Seat, w.Ready, w.Gives, w.Again) = (f & 3, (f & 4) != 0, (f & 8) != 0, (f & 16) != 0); w.Bot = Math.Min(w.Bot, 3); var ok = true;
        int G(int most) { ok &= CardLetters.Get(t, ref at, out int v, most); return v - 1; } (w.Ply, w.Move, w.DrawAt, w.BackAt, w.NoAt, w.YesAt, w.Up) = (G(800), G(4096), G(800), G(800), G(800), G(800), G(64)); return ok ? w : null;
    }
}

internal sealed class BoardKeeper {
    public readonly BoardGame Game = new(); private readonly Dictionary<string, (BoardWish Said, double At)> heard = new(); private double startAt = -1, wasAt = -1, againAt = -1; private Task<int>? thinks; private CancellationTokenSource? stop; private int thinksAt = -1; private double thinkFrom; private readonly Random random = new();
    internal const double Gone = 25, Leaves = 60;                // (seconds not heard of: marked as away; taken for gone)
    /// <summary>Settings, while nothing's on.</summary>
    public bool Set(BoardKind kind, int rules, int minutes, int plus, long stake) { var g = Game; if(g.On) return false; if((g.Kind, g.Rules, g.Minutes, g.Plus, g.Stake) == (kind, rules, minutes, plus, stake)) return true; (g.Kind, g.Rules, g.Minutes, g.Plus, g.Stake) = (kind, rules, minutes, plus, stake); g.Round++; g.Fresh(); New(); return true; }
    private void New() => Game.No = (Game.No + 1) & 0x3FFFFFFF;
    public BoardWish? Said(string who) => heard.TryGetValue(who, out var h) ? h.Said : null;

    public void Take(string who, BoardWish w, double now) {
        if(who.Length != 4) return; heard[who] = (w, now); if(heard.Count > 40) foreach(var k in new List<string>(heard.Keys)) if(now - heard[k].At > Leaves) heard.Remove(k); var g = Game; var i = g.SeatOf(who);
        if(w.Seat == 0) { if(i >= 0) Up(i); return; }
        if(i < 0) { i = w.Seat >= 2 ? w.Seat - 2 : g.Seats[0].There ? 1 : 0; if(g.Seats[i].There && w.Seat == 1) i = 1 - i; if(g.Seats[i].There || g.On) return; g.Seats[i].Clear(); g.Seats[i].Who = who; if(g.Seats[1 - i].Bot > 0) g.Seats[1 - i].Clear(); if(g.End != BoardEnd.None) { g.Round++; g.Fresh(); } startAt = -1; New(); }
        var s = g.Seats[i]; var o = g.Seats[1 - i]; if(s.Away) { s.Away = false; New(); }
        if(w.Bot > 0 && !g.On && !o.There) { o.Clear(); o.Bot = w.Bot; if(g.End != BoardEnd.None) g.Round++; g.Fresh(); Begins(now); return; }
        if(w.Bot == 0 && o.Bot > 0 && !g.On && g.End == BoardEnd.None) { o.Clear(); New(); }
        if(w.Round != g.Round) return; if(w.Ready != s.Ready && !g.On) { s.Ready = w.Ready; New(); }
        if(!g.On) { if(g.End != BoardEnd.None && w.Again) { var bit = 16 << i; if((g.Offers & bit) == 0) { g.Offers |= bit; New(); } } return; }
        if(w.Gives) { Ends(BoardEnd.GaveUp, 1 - i); return; } var n = g.Moves.Count;
        if(w.Ply == n && g.Turn == i && w.Move >= 0 && w.Move < g.Play.Moves.Count) { Moves(w.Move, now); return; }
        // a draw? taking it back? Asked once, till it's answered or the next move's made
        if(w.DrawAt == n && (g.Offers & 1 << i) == 0 && g.DrawAt != n) { g.Offers |= 1 << i; g.DrawAt = n; New(); if(o.Bot > 0) { if(n >= 60 || g.Play.At is { } at && Even(at)) Ends(BoardEnd.Agreed, 2); else { g.Offers &= ~3; New(); } return; } }
        if(w.BackAt == n && n > 0 && (g.Offers & 4 << i) == 0 && g.BackAt != n && (n > 1 || g.Turn != i)) { g.BackAt = n; if(o.Bot > 0) Backs(i); else { g.Offers |= 4 << i; New(); } return; }
        if((g.Offers & 1 << 1 - i) != 0 && (w.YesAt == n || w.DrawAt == n)) { Ends(BoardEnd.Agreed, 2); return; } if((g.Offers & 4 << 1 - i) != 0 && w.YesAt == n) { Backs(1 - i); return; }
        if((g.Offers & 5 << 1 - i) != 0 && w.NoAt == n) { g.Offers &= ~(5 << 1 - i); New(); }
    }
    private static bool Even(sbyte[] at) { int sum = 0, all = 0; foreach(var p in at) { var v = Math.Abs((int)p) switch { 2 or 3 => 3, 4 => 5, 5 => 9, 6 => 0, 1 => 1, _ => 0 }; sum += Math.Sign(p) * v; all += v; } return Math.Abs(sum) < 2 && all < 24; }
    private void Backs(int asker) { var g = Game; Quits(); g.Back(g.Turn == asker ? 2 : 1); g.Offers &= ~15; (g.BackAt, g.DrawAt) = (-1, -1); New(); }
    private void Up(int i) { var g = Game; var o = g.Seats[1 - i]; if(g.On) { if(g.Moves.Count >= 2 && o.There) Ends(BoardEnd.Left, 1 - i); else { Quits(); g.On = false; g.Round++; g.Fresh(); } } g.Seats[i].Clear(); if(o.Bot > 0) o.Clear(); if(!g.Seats[0].There && !g.Seats[1].There) (g.Seats[0].Won, g.Seats[1].Won, g.Drawn) = (0, 0, 0); else (o.Won, g.Drawn) = (0, 0); startAt = -1; New(); }
    private void Begins(double now) { var g = Game; g.On = true; wasAt = now; startAt = againAt = -1; New(); }
    private void Moves(int number, double now) {
        var g = Game; var i = g.Turn; Quits(); if(g.Timed && g.Moves.Count >= 2) g.Seats[i].Left += g.Plus; g.Do(number); g.Offers &= ~15; (g.DrawAt, g.BackAt) = (-1, -1); wasAt = now; New();
        if(g.Play.End is not BoardEnd.None and var end) Ends(end, end is BoardEnd.Mate or BoardEnd.Out ? i : 2); else if(g.Moves.Count >= BoardGame.MovesMost) Ends(BoardEnd.Dull, 2);
    }
    private void Ends(BoardEnd how, int winner) { var g = Game; Quits(); (g.On, g.End, g.Winner) = (false, how, winner); (g.Played[0], g.Played[1]) = (g.Seats[0].Who, g.Seats[1].Who); g.Offers = 0; if(winner is 0 or 1) g.Seats[winner].Won++; else g.Drawn++; againAt = -1; New(); }
    private void Quits() { stop?.Cancel(); stop = null; thinks = null; thinksAt = -1; }
    public void Stops() => Quits();
    /// <summary>there: whether they're still here, and say so.</summary>
    public void Step(double now, Func<string, bool> there) {
        var g = Game; for(var i = 0; i < 2; i++) { var s = g.Seats[i]; if(s.Who.Length == 0) continue; var ago = there(s.Who) ? 0 : now - (heard.TryGetValue(s.Who, out var h) ? h.At : now); if(ago > Leaves || ago > Gone && !g.On) { Up(i); continue; } var away = ago > 6; if(away != s.Away) { s.Away = away; New(); } }
        if(!g.On) {
            // (both there: off it goes; for gil, or against the clock, once both have said so)
            if(g.End == BoardEnd.None && g.Full) { if(startAt < 0) startAt = now + 1.6; if(g.Seats[0].Ready && g.Seats[1].Ready || g.Stake == 0 && !g.Timed && now > startAt) { if(g.Seats[0].Won + g.Seats[1].Won + g.Drawn == 0) g.First = random.Next(2); g.Fresh(); Begins(now); } } else startAt = -1;
            if(g.End != BoardEnd.None && g.Full && ((g.Offers & 48) == 48 || g.Alone && (g.Offers & 48) != 0)) { if(againAt < 0) againAt = now + .4; if(now > againAt) { g.First = 1 - g.First; g.Round++; g.Fresh(); if(g.Alone) Begins(now); else if(g.Stake > 0 || g.Timed) Begins(now); else Begins(now); } }
            return;
        }
        var turn = g.Turn; var ran = Math.Clamp(now - wasAt, 0, 5); wasAt = now;
        // (the clocks stand still till each has made a move)
        if(g.Timed && g.Moves.Count >= 2) { var s = g.Seats[turn]; s.Left -= ran; if(s.Left <= 0) { s.Left = 0; Ends(BoardEnd.Time, CanWin(1 - turn) ? 1 - turn : 2); return; } }
        if(g.Seats[turn].Bot is > 0 and var level) {
            if(thinksAt != g.Moves.Count || thinks == null) { stop = new(); thinksAt = g.Moves.Count; thinkFrom = now; thinks = BoardThinker.Ask(g.Play, level - 1, (uint)random.Next(1 << 30), stop.Token); }
            else if(thinks.IsCompleted && now - thinkFrom > (g.Moves.Count == 0 ? 1.4 : 2.2)) { var k = thinks.Result; if(k >= 0 && k < g.Play.Moves.Count) Moves(k, now); else Quits(); }
        }
    }
    /// <summary>Whether that seat could still mate at all (else it's a draw when the other's time is up).</summary>
    private bool CanWin(int seat) { var g = Game; if(g.Kind == BoardKind.Checkers) return true; int side = g.Side(seat), small = 0; foreach(var p in g.Play.At) switch(p * side) { case 1 or 4 or 5: return true; case 2 or 3: small++; break; } return small > 1; }
}
