using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

/// <summary>What's played on a board.</summary>
internal enum BoardKind : byte { Chess, Checkers }
/// <summary>How it ended. (Mate, Out: whoever's turn it is has lost; the rest of them say it themselves.)</summary>
internal enum BoardEnd : byte { None, Mate, Out, Stale, Thrice, Dull, Bare, GaveUp, Time, Agreed, Left }

/// <summary>One move as it's seen: from where over what squares to where; what it takes; what it turns into; the rook that goes with a king.</summary>
internal sealed record BoardMove(int Raw, int From, int To, int[] Path, int[] Takes, int Becomes = 0, int RookFrom = -1, int RookTo = -1);

/// <summary>A game on 64 squares, by its rules. Whoever starts has the numbers above 0 and sits at the first row. a1 is 0, h1 7, a8 56.</summary>
internal abstract class BoardRules {
    internal abstract BoardKind Kind { get; } internal sbyte[] At { get; } = new sbyte[64];
    /// <summary>Whose turn it is: 1, or -1.</summary>
    internal int Turn { get; private set; } = 1; internal int Ply { get; private set; } internal BoardEnd End { get; private set; }
    private protected void Sides(int turn) => Turn = turn;
    /// <summary>Everything that may be done, always in the same order: a move's told as its number in here.</summary>
    internal IReadOnlyList<BoardMove> Moves => moves; protected List<BoardMove> moves { get; } = new();
    private readonly Dictionary<ulong, int> seen = new(); private protected int Dull { get; private set; }   // (moves without anything taken, or a pawn)
    private protected void IsDull(int moves) => Dull = moves;
    internal BoardMove? Last { get; private set; } internal abstract bool Checked { get; }
    internal void Do(int number) { var m = moves[number]; Play(m); Last = m; Ply++; Turn = -Turn; Known(); }
    private protected abstract void Play(BoardMove m); private protected abstract void List(); private protected abstract ulong Print(); private protected abstract BoardEnd Over();
    private protected void Known() { moves.Clear(); List(); var print = Print(); seen[print] = seen.GetValueOrDefault(print) + 1; End = Over(); if(End == BoardEnd.None && seen[print] >= 3) End = BoardEnd.Thrice; }
    /// <summary>As it's written down.</summary>
    internal abstract string Says(int number);
    /// <summary>Why the one there can't move, and where it would go but for that. (It can: nothing to say, but still where it can't.)</summary>
    internal virtual (string Why, int[] Not) Stuck(int from) => (string.Empty, []);
    /// <summary>Whoever attacks the king whose turn it is.</summary>
    internal virtual int[] Attackers() => [];
    internal static string Square(int at) => $"{(char)('a' + (at & 7))}{(at >> 3) + 1}";
    internal static BoardRules Make(BoardKind kind, int rules) => kind == BoardKind.Chess ? new Chess() : new Checkers(rules);
    private protected static ulong Mix(ulong h) { h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL; return h ^ h >> 33; }
}

/// <summary>Chess, all of it: castling, en passant, a pawn at the far end, mate and stalemate; drawn after three times the same, fifty moves without a pawn or anything taken, or with too little left to mate.</summary>
internal sealed class Chess : BoardRules {
    internal const int Pawn = 1, Knight = 2, Bishop = 3, Rook = 4, Queen = 5, King = 6;
    internal override BoardKind Kind => BoardKind.Chess; private readonly ChessSpot Spot = new(); private readonly int[] raw = new int[256];
    internal Chess() { Spot.Start(); Copies(); Known(); }
    /// <summary>(The tests) from a position written the usual way.</summary>
    internal Chess(string fen) { Spot.Read(fen); Copies(); Sides(Spot.Turn); Known(); }
    private void Copies() { for(var i = 0; i < 64; i++) At[i] = Spot.At[ChessSpot.In(i)]; IsDull(Spot.Dull); }
    internal override bool Checked => Spot.Hit(Spot.KingAt(Spot.Turn), -Spot.Turn);
    private protected override void Play(BoardMove m) { Spot.Do(m.Raw, out _); Copies(); }
    private protected override void List() {
        var n = Spot.All(raw, false); for(var i = 0; i < n; i++) {
            var m = raw[i]; if(!Spot.Fine(m)) continue; int from = ChessSpot.Out(ChessSpot.FromOf(m)), to = ChessSpot.Out(ChessSpot.ToOf(m)), kind = m >> 14 & 7; var p = Math.Abs(At[from]); var takes = At[to] != 0 ? new[] { to } : p == Pawn && ((from ^ to) & 7) != 0 ? new[] { (from & 56) | (to & 7) } : Array.Empty<int>();
            var castles = p == King && Math.Abs(from - to) == 2; moves.Add(new BoardMove(m, from, to, new[] { to }, takes, kind, castles ? to > from ? from + 3 : from - 4 : -1, castles ? (from + to) / 2 : -1));
        }
    }
    private protected override ulong Print() => Spot.Key;
    internal override int[] Attackers() {
        if(!Checked) return []; var by = new List<int>(); var king = Spot.KingAt(Spot.Turn); Spot.Pass(out var back); var n = Spot.All(raw, true);
        for(var i = 0; i < n; i++) if(ChessSpot.ToOf(raw[i]) == king && ChessSpot.Out(ChessSpot.FromOf(raw[i])) is var at && !by.Contains(at)) by.Add(at); Spot.Unpass(back); return by.ToArray();
    }
    internal override (string Why, int[] Not) Stuck(int from) {
        var p = At[from] * Turn; if(p <= 0) return (string.Empty, []); var not = new List<int>(); var may = 0; var n = Spot.All(raw, false);
        for(var i = 0; i < n; i++) { var m = raw[i]; if(ChessSpot.Out(ChessSpot.FromOf(m)) != from) continue; var to = ChessSpot.Out(ChessSpot.ToOf(m)); if(Spot.Fine(m)) may++; else if(!not.Contains(to)) not.Add(to); }
        if(may > 0) return (string.Empty, not.ToArray());
        return (p == King ? not.Count > 0 ? "Your king has nowhere to go: every free square next to it is attacked." : "Your king has nowhere to go: your own pieces are all round it."
            : not.Count == 0 ? "There's nowhere for it to go." : Checked ? "Your king's in check, and this one can't help." : "It has to stay: your king would be open to attack.", not.ToArray());
    }
    /// <summary>What's to be said of castling, for whoever's turn it is, while the king's looked at. Empty: it's moved long ago.</summary>
    internal string Castles() {
        var rights = Turn > 0 ? Spot.Rights & 3 : Spot.Rights >> 2; if(rights == 0) return string.Empty; foreach(var m in moves) if(m.RookFrom >= 0) return "Two squares to the side: castling. The rook comes along.";
        if(Checked) return "No castling out of check."; var row = Turn > 0 ? 0 : 56; bool Free(int a, int b) { for(var i = a; i <= b; i++) if(At[row + i] != 0) return false; return true; }
        return (rights & 1) != 0 && Free(5, 6) || (rights & 2) != 0 && Free(1, 3) ? "No castling now: the king would pass a square that's attacked." : "Castling: once nothing stands between your king and a rook.";
    }
    private protected override BoardEnd Over() {
        if(moves.Count == 0) return Checked ? BoardEnd.Mate : BoardEnd.Stale; if(Dull >= 100) return BoardEnd.Dull;
        // (kings alone; one knight or bishop more; bishops only, all on the same colour)
        int small = 0, knights = 0, light = 0, dark = 0; for(var i = 0; i < 64; i++) switch(Math.Abs(At[i])) { case 0 or King: break; case Knight: small++; knights++; break; case Bishop: small++; if((((i >> 3) + i) & 1) == 0) dark++; else light++; break; default: return BoardEnd.None; }
        return small <= 1 || knights == 0 && (light == 0 || dark == 0) ? BoardEnd.Bare : BoardEnd.None;
    }
    internal override string Says(int number) {
        var m = moves[number]; var p = Math.Abs(At[m.From]); string says; if(m.RookFrom >= 0) says = m.To > m.From ? "O-O" : "O-O-O";
        else {
            var which = string.Empty; if(p == Pawn) which = m.Takes.Length > 0 ? ((char)('a' + (m.From & 7))).ToString() : string.Empty;
            else { bool other = false, file = false, row = false; foreach(var o in moves) if(o != m && o.To == m.To && o.From != m.From && At[o.From] == At[m.From]) { other = true; file |= (o.From & 7) == (m.From & 7); row |= o.From >> 3 == m.From >> 3; } which = "?NBRQK"[Math.Clamp(p - 1, 0, 5)] + (!other ? string.Empty : !file ? Square(m.From)[..1] : !row ? Square(m.From)[1..] : Square(m.From)); }
            says = which + (m.Takes.Length > 0 ? "x" : string.Empty) + Square(m.To) + (m.Becomes > 0 ? "=" + "??NBRQ"[m.Becomes] : string.Empty);
        }
        Spot.Do(m.Raw, out var back); var check = Spot.Hit(Spot.KingAt(Spot.Turn), -Spot.Turn); if(check) { var n = Spot.All(raw, false); var any = false; for(var i = 0; i < n && !any; i++) any = Spot.Fine(raw[i]); says += any ? "+" : "#"; } Spot.Undo(m.Raw, back); return says;
    }
}

/// <summary>A chess position to work with fast: ten wide, twelve high, so what's off the board is found by looking. A move: from, to (7 bits each), what a pawn turns into (3).</summary>
internal sealed class ChessSpot {
    internal sbyte[] At { get; } = new sbyte[120]; internal int Turn { get; private set; } = 1; internal int Rights { get; private set; } private int Past; internal int Dull { get; private set; } internal ulong Key { get; private set; } private readonly int[] king = new int[3];   // (Rights: 1 2 white short, long; 4 8 black's. Past: the square just jumped over by a pawn)
    internal const sbyte Off = 99; private static readonly int[] Knights = { -21, -19, -12, -8, 8, 12, 19, 21 }, Ways = { -11, -9, 9, 11, -10, -1, 1, 10 };
    private static readonly ulong[] keys = Keys(); private static ulong[] Keys() { var k = new ulong[13 * 120 + 16 + 120 + 1]; var h = 0x9E3779B97F4A7C15UL; for(var i = 0; i < k.Length; i++) { h ^= h << 13; h ^= h >> 7; h ^= h << 17; k[i] = h; } return k; }
    private static ulong KeyOf(int piece, int at) => keys[(piece + 6) * 120 + at];
    internal static int In(int at) => 21 + (at >> 3) * 10 + (at & 7); internal static int Out(int at) => (at / 10 - 2) * 8 + at % 10 - 1; internal static int FromOf(int m) => m & 127; internal static int ToOf(int m) => m >> 7 & 127;
    internal int KingAt(int who) => king[who + 1];
    internal readonly record struct Back(sbyte Took, int Rights, int Past, int Dull, ulong Key);
    internal ChessSpot() => Array.Fill(At, Off);
    internal void Start() => Read("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1");
    internal void Read(string fen) {
        var p = fen.Split(' '); int row = 7, file = 0; for(var i = 0; i < 64; i++) At[In(i)] = 0;
        foreach(var c in p[0]) if(c == '/') { row--; file = 0; } else if(char.IsDigit(c)) file += c - '0'; else { var k = "pnbrqk".IndexOf(char.ToLowerInvariant(c)) + 1; At[In(row * 8 + file++)] = (sbyte)(char.IsUpper(c) ? k : -k); }
        Turn = p[1] == "w" ? 1 : -1; Rights = (p[2].Contains('K') ? 1 : 0) | (p[2].Contains('Q') ? 2 : 0) | (p[2].Contains('k') ? 4 : 0) | (p[2].Contains('q') ? 8 : 0); Past = p[3] == "-" ? 0 : In((p[3][1] - '1') * 8 + p[3][0] - 'a'); Dull = p.Length > 4 ? int.Parse(p[4]) : 0; Finds();
    }
    internal void As(ChessSpot o) { Array.Copy(o.At, At, 120); (Turn, Rights, Past, Dull, Key) = (o.Turn, o.Rights, o.Past, o.Dull, o.Key); (king[0], king[2]) = (o.king[0], o.king[2]); }
    private void Finds() { Key = Turn < 0 ? keys[^1] : 0; for(var i = 21; i < 99; i++) if(At[i] is not (0 or Off)) { Key ^= KeyOf(At[i], i); if(At[i] is 6 or -6) king[At[i] / 6 + 1] = i; } Key ^= keys[13 * 120 + Rights]; if(Past > 0 && Takeable()) Key ^= keys[13 * 120 + 16 + Past]; }
    /// <summary>A pawn that may take that one in passing. (Else it's the same position without.)</summary>
    private bool Takeable() { var by = Past - 10 * Turn; return At[by - 1] == Turn || At[by + 1] == Turn; }
    internal bool Hit(int at, int by) {
        if(At[at - 10 * by - 1] == by || At[at - 10 * by + 1] == by) return true; foreach(var s in Knights) if(At[at + s] == 2 * by) return true;
        for(var w = 0; w < 8; w++) { int s = Ways[w], q = at + s; if(At[q] == 6 * by) return true; while(At[q] == 0) q += s; var p = At[q] * by; if(p == 5 || p == (w < 4 ? 3 : 4)) return true; } return false;
    }
    /// <summary>Everything the pieces can do, the king left in check or not. takes: only what takes something (or makes a queen).</summary>
    internal int All(int[] m, bool takes) {
        var n = 0; var t = Turn; void Add(int from, int to) => m[n++] = from | to << 7; void Pawns(int from, int to) { if(At[to + 10 * t] == Off) { m[n++] = from | to << 7 | 5 << 14; if(!takes) for(var k = 4; k >= 2; k--) m[n++] = from | to << 7 | k << 14; } else Add(from, to); }
        for(var i = 21; i < 99; i++) {
            var p = At[i] * t; if(p <= 0 || At[i] == Off) continue;
            switch(p) {
                case 1: { var f = i + 10 * t; if(At[f] == 0) { if(!takes || At[f + 10 * t] == Off) Pawns(i, f); if(!takes && At[i - 20 * t] == Off && At[f + 10 * t] == 0) Add(i, f + 10 * t); } for(var s = -1; s < 2; s += 2) { var q = f + s; if(At[q] != Off && At[q] * t < 0) Pawns(i, q); else if(q == Past && Past > 0) Add(i, q); } break; }
                case 2: foreach(var s in Knights) { var q = At[i + s]; if(q != Off && q * t <= 0 && (q != 0 || !takes)) Add(i, i + s); } break;
                case 6: foreach(var s in Ways) { var q = At[i + s]; if(q != Off && q * t <= 0 && (q != 0 || !takes)) Add(i, i + s); }
                    if(!takes) { var r = t > 0 ? Rights & 3 : Rights >> 2; if(r != 0 && !Hit(i, -t)) { if((r & 1) != 0 && At[i + 1] == 0 && At[i + 2] == 0 && !Hit(i + 1, -t)) Add(i, i + 2); if((r & 2) != 0 && At[i - 1] == 0 && At[i - 2] == 0 && At[i - 3] == 0 && !Hit(i - 1, -t)) Add(i, i - 2); } } break;
                default: for(var w = p == 4 ? 4 : 0; w < (p == 3 ? 4 : 8); w++) { var s = Ways[w]; var q = i + s; while(At[q] == 0) { if(!takes) Add(i, q); q += s; } if(At[q] != Off && At[q] * t < 0) Add(i, q); } break;
            }
        }
        return n;
    }
    internal bool Fine(int m) { Do(m, out var back); var ok = !Hit(king[-Turn + 1], Turn); Undo(m, back); return ok; }
    private static readonly int[] Keeps = MakeKeeps(); private static int[] MakeKeeps() { var k = new int[120]; Array.Fill(k, 15); k[25] = 12; k[28] = 14; k[21] = 13; k[95] = 3; k[98] = 11; k[91] = 7; return k; }
    internal void Do(int m, out Back back) {
        int from = m & 127, to = m >> 7 & 127, turns = m >> 14 & 7; var p = At[from]; var took = At[to]; back = new(took, Rights, Past, Dull, Key); if(Past > 0 && Takeable()) Key ^= keys[13 * 120 + 16 + Past]; Key ^= KeyOf(p, from) ^ keys[13 * 120 + Rights]; if(took != 0) Key ^= KeyOf(took, to);
        At[from] = 0; if(turns != 0) p = (sbyte)(turns * Turn); At[to] = p; Key ^= KeyOf(p, to); Dull = took != 0 || turns != 0 || p == Turn ? 0 : Dull + 1; var past = 0;
        if(p == Turn) { if(to == Past && Past > 0) { var q = to - 10 * Turn; Key ^= KeyOf(-Turn, q); At[q] = 0; } else if(to - from == 20 * Turn) past = from + 10 * Turn; }
        else if(p == 6 * Turn) { king[Turn + 1] = to; if(to - from == 2) Hops(from + 3, from + 1); else if(from - to == 2) Hops(from - 4, from - 1); }
        Rights &= Keeps[from] & Keeps[to]; Past = past; Turn = -Turn; Key ^= keys[^1] ^ keys[13 * 120 + Rights]; if(Past > 0 && Takeable()) Key ^= keys[13 * 120 + 16 + Past];
        void Hops(int a, int b) { var r = At[a]; At[a] = 0; At[b] = r; Key ^= KeyOf(r, a) ^ KeyOf(r, b); }
    }
    internal void Undo(int m, in Back back) {
        int from = m & 127, to = m >> 7 & 127; Turn = -Turn; var p = At[to]; if((m >> 14 & 7) != 0) p = (sbyte)Turn; At[from] = p; At[to] = back.Took; (Rights, Past, Dull, Key) = (back.Rights, back.Past, back.Dull, back.Key);
        if(p == Turn && to == Past && Past > 0) At[to - 10 * Turn] = (sbyte)-Turn; else if(p == 6 * Turn) { king[Turn + 1] = from; if(to - from == 2) { At[from + 3] = At[from + 1]; At[from + 1] = 0; } else if(from - to == 2) { At[from - 4] = At[from - 1]; At[from - 1] = 0; } }
    }
    /// <summary>Nobody moves, the other's turn. (Only while thinking.)</summary>
    internal void Pass(out Back back) { back = new(0, Rights, Past, Dull, Key); if(Past > 0 && Takeable()) Key ^= keys[13 * 120 + 16 + Past]; Past = 0; Turn = -Turn; Key ^= keys[^1]; }
    internal void Unpass(in Back back) { Turn = -Turn; (Rights, Past, Dull, Key) = (back.Rights, back.Past, back.Dull, back.Key); }
}

/// <summary>Checkers, on the dark squares. Rules: 1 a king goes as far as it likes; 2 men take backwards too, and go on as a king if they get there on the way; 4 nobody has to take.</summary>
internal sealed class Checkers : BoardRules {
    internal const int Long = 1, Back = 2, Free = 4; internal const int Man = 1, King = 2; internal override BoardKind Kind => BoardKind.Checkers; private readonly int rules; internal int Rules => rules; internal override bool Checked => false; private CheckSpot Spot; private readonly CheckMove[] raw = new CheckMove[256];
    internal Checkers(int rules) { this.rules = rules; Spot = CheckSpot.Start; Copies(); Known(); }
    internal Checkers(int rules, CheckSpot from, int turn) { this.rules = rules; Spot = from; Sides(turn); Copies(); Known(); }
    private void Copies() { for(var i = 0; i < 64; i++) { var b = 1UL << i; At[i] = (sbyte)((Spot.Mine & b) != 0 ? (Spot.Kings & b) != 0 ? 2 : 1 : (Spot.Theirs & b) != 0 ? (Spot.Kings & b) != 0 ? -2 : -1 : 0); } if(Turn < 0) for(var i = 0; i < 64; i++) At[i] = (sbyte)-At[i]; }
    private protected override void List() { var n = Spot.All(raw, Turn, rules); for(var i = 0; i < n; i++) { ref var m = ref raw[i]; var path = new int[m.Count]; for(var k = 0; k < m.Count; k++) path[k] = (int)(m.Path >> k * 6 & 63); var takes = new int[m.TakeCount]; for(var k = 0; k < takes.Length; k++) takes[k] = (int)(m.TakeAt >> k * 6 & 63); moves.Add(new BoardMove(i, m.From, m.To, path, takes, m.Crowns ? King : 0)); } }
    private protected override void Play(BoardMove m) { IsDull(m.Takes.Length > 0 || (Spot.Kings >> m.From & 1) == 0 ? 0 : Dull + 1); Spot = Spot.After(raw[m.Raw]); Sides(-Turn); Copies(); Sides(-Turn); }
    private protected override ulong Print() => Mix(Spot.Mine * 3 + 1) ^ Mix(Spot.Theirs * 5 + 2) ^ Mix(Spot.Kings * 7 + 3) ^ (Turn > 0 ? 0 : 0x5555UL);
    private protected override BoardEnd Over() => moves.Count == 0 ? BoardEnd.Out : Dull >= 80 ? BoardEnd.Dull : BoardEnd.None;
    // (their squares have numbers: 1 to 32, from the top as whoever starts sees it at the bottom... so as it's written everywhere)
    private static int Number(int at) => (at >> 3) * 4 + (at & 7) / 2 + 1;
    internal override (string Why, int[] Not) Stuck(int from) { if(At[from] * Turn <= 0) return (string.Empty, []); foreach(var m in moves) if(m.From == from) return (string.Empty, []); return (moves.Count > 0 && moves[0].Takes.Length > 0 && (rules & Free) == 0 ? "Another one of yours has to take first." : "There's nowhere for it to go.", []); }
    internal override string Says(int number) { var m = moves[number]; return Number(m.From) + (m.Takes.Length > 0 ? "x" : "-") + Number(m.To); }
}

/// <summary>A move at checkers while they're being looked for: the squares it goes over, what it takes.</summary>
internal struct CheckMove { public int From, To, Count, TakeCount; public UInt128 Path, TakeAt; public ulong Takes; public bool Crowns; }
/// <summary>A checkers position: whose turn it is, theirs, which of them are kings.</summary>
internal readonly record struct CheckSpot(ulong Mine, ulong Theirs, ulong Kings) {
    internal const ulong Dark = 0xAA55AA55AA55AA55UL; internal static readonly CheckSpot Start = new(Dark & 0xFFFFFFUL, Dark & 0xFFFFFF0000000000UL, 0);
    private static readonly int[] Files = { -1, 1, -1, 1 }, Rows = { 1, 1, -1, -1 };
    internal CheckSpot After(in CheckMove m) { var mine = Mine & ~(1UL << m.From) | 1UL << m.To; var theirs = Theirs & ~m.Takes; var kings = Kings & ~m.Takes; if((kings >> m.From & 1) != 0) kings = kings & ~(1UL << m.From) | 1UL << m.To; if(m.Crowns) kings |= 1UL << m.To; return new(theirs, mine, kings); }
    internal int All(CheckMove[] m, int turn, int rules) {
        var n = 0; for(var i = 0; i < 64; i++) if((Mine >> i & 1) != 0) n = Takes(m, n, i, turn, rules); if(n > 0 && (rules & Checkers.Free) == 0) return n;
        var all = Mine | Theirs; for(var i = 0; i < 64; i++) if((Mine >> i & 1) != 0) {
            var king = (Kings >> i & 1) != 0; for(var w = 0; w < 4; w++) { if(!king && Rows[w] != turn) continue; int f = (i & 7) + Files[w], r = (i >> 3) + Rows[w]; while(f is >= 0 and < 8 && r is >= 0 and < 8 && (all >> r * 8 + f & 1) == 0) { if(n < m.Length) m[n++] = new() { From = i, To = r * 8 + f, Count = 1, Path = (UInt128)(uint)(r * 8 + f), Crowns = !king && r == (turn > 0 ? 7 : 0) }; if(!king || (rules & Checkers.Long) == 0) break; f += Files[w]; r += Rows[w]; } }
        }
        return n;
    }
    private int Takes(CheckMove[] m, int n, int from, int turn, int rules) { var s = new CheckMove { From = from, To = from }; Goes(m, ref n, s, (Kings >> from & 1) != 0, turn, rules); return n; }
    /// <summary>On from there, over one after the other, till there's nothing more to take.</summary>
    private bool Goes(CheckMove[] m, ref int n, CheckMove s, bool king, int turn, int rules) {
        var all = (Mine | Theirs) & ~(1UL << s.From); var any = false;
        for(var w = 0; w < 4; w++) {
            if(!king && Rows[w] != turn && (rules & Checkers.Back) == 0) continue; int f = (s.To & 7) + Files[w], r = (s.To >> 3) + Rows[w]; var far = king && (rules & Checkers.Long) != 0; while(far && f is >= 0 and < 8 && r is >= 0 and < 8 && (all >> r * 8 + f & 1) == 0) { f += Files[w]; r += Rows[w]; }
            if(f is < 0 or > 7 || r is < 0 or > 7) continue; var over = r * 8 + f; if((Theirs >> over & 1) == 0 || (s.Takes >> over & 1) != 0) continue; f += Files[w]; r += Rows[w]; var first = n; var more = false;
            for(var pass = 0; pass < 2; pass++) {
                // (with long kings: where it can go on from there, there it has to land)
                int g = f, h = r; while(g is >= 0 and < 8 && h is >= 0 and < 8 && (all >> h * 8 + g & 1) == 0) {
                    var to = h * 8 + g; var t = s; t.To = to; t.Path |= (UInt128)(uint)to << t.Count * 6; t.Count++; t.TakeAt |= (UInt128)(uint)over << t.TakeCount * 6; t.TakeCount++; t.Takes |= 1UL << over; var end = !king && h == (turn > 0 ? 7 : 0); any = true;
                    if(pass == 0) { if(end && (rules & Checkers.Back) == 0 || t.Count >= 20) { t.Crowns = end; if(n < m.Length) m[n++] = t; more = true; } else { t.Crowns |= end; if(Goes(m, ref n, t, king || end, turn, rules)) more = true; } } else if(n < m.Length) { t.Crowns |= end; m[n++] = t; }
                    if(!far) break; g += Files[w]; h += Rows[w];
                }
                if(more) break;
            }
        }
        return any;
    }
}
