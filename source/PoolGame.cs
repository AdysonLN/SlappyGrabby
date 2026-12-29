using System;
using System.Collections.Generic;
using System.Text;

namespace SlappyProps;

/// <summary>What just happened, to be read off the scoreboard.</summary>
internal enum PoolNews : byte { None, Break, Potted, Missed, White, Wrong, Nothing, Group, BlackSpot, BlackEarly, Won, Skipped }

// A game on a table, all of it: who's playing, whose shot it is, where the balls lie, the score. The same on every screen: the shot's told, and what comes
// of it is worked out by each - so what's told is always all there is to know, and can be told again. Eight-ball by the rules they play it by in a bar.
internal sealed class PoolGame {
    internal const int Seats = 4;                                // (0 and 2 against 1 and 3)
    public int Shots { get; private set; } public int Seq { get; private set; }                                      // (how many have been played on it; changed otherwise since that many times)
    public bool Free { get; private set; } public bool Doubles { get; private set; } public bool Hand { get; private set; } public bool Broken { get; private set; }                     // (no rules, just playing; two against two; the white one's to be put down; the break's been played)
    public int Winner { get; private set; } = -1; public int Turn { get; private set; } private int Group = -1;                    // (Group: what side 0 has: 0 the full ones, 1 the striped. -1: nobody knows yet)
    public int[] Won { get; } = new int[2]; private readonly int[] Last = { 0, 1 };     // (Last: which of a side had its last turn. As it's heard: 0 for the second side too, whoever hit it and those told had two games)
    public string[] Who { get; } = { "", "", "", "" };
    public PoolNews News { get; private set; }
    public PoolBall[] Balls { get; private set; } = new PoolBall[PoolTable.Balls];
    public PoolShot? Shot { get; private set; }                                       // (on its way: Balls are as they lay before it)

    internal static PoolGame Fresh(uint seed) { var g = new PoolGame(); g.Rack(seed); return g; }
    private void Rack(uint seed) { PoolTable.Rack(Balls, seed); (Hand, Broken, Winner, Group, Shot) = (true, false, -1, -1, null); }

    internal PoolGame Copy() {
        var g = new PoolGame { Shots = Shots, Seq = Seq, Free = Free, Doubles = Doubles, Hand = Hand, Broken = Broken, Winner = Winner, Turn = Turn, Group = Group, News = News, Shot = Shot, Balls = (PoolBall[])Balls.Clone() };
        Won.CopyTo(g.Won, 0); Last.CopyTo(g.Last, 0); Who.CopyTo(g.Who, 0); return g;
    }

    // ---- who's in it

    internal int Room => Doubles ? 4 : 2;
    internal int In { get { var n = 0; foreach(var w in Who) if(w.Length > 0) n++; return n; } }
    internal int SeatOf(string who) => who.Length == 0 ? -1 : Array.IndexOf(Who, who);
    internal bool Alone(int side) => Who[1 - side].Length == 0 && Who[3 - side].Length == 0;
    internal PoolGame? Join(string who) {
        if(who.Length != 4 || SeatOf(who) >= 0 || In >= Room) return null;
        var g = Copy(); g.Seq++;
        // (the side with fewer on it)
        foreach(var seat in new[] { 0, 1, 2, 3 }) if(seat < Room && g.Who[seat].Length == 0) { g.Who[seat] = who; break; }
        if(g.Who[g.Turn].Length == 0) g.Turn = g.SeatOf(who);
        return g;
    }
    internal PoolGame? Leave(string who) {
        if(SeatOf(who) is not (>= 0 and var seat)) return null;
        var g = Copy(); g.Seq++; g.Who[seat] = "";
        if(g.In == 0) { var all = Fresh((uint)(Shots * 7919 + Seq + 13)); (all.Shots, all.Seq, all.Free, all.Doubles) = (Shots, Seq + 1, Free, Doubles); return all; }
        if(g.Turn == seat && g.Shot == null) g.Turn = g.NextOf(seat & 1) is >= 0 and var mate ? mate : g.NextOf(1 - (seat & 1));
        return g;
    }
    /// <summary>One against one, or two against two. (Only while there's room for whoever's in it.)</summary>
    internal PoolGame? Set(bool doubles, bool free) {
        if(!doubles && (Who[2].Length > 0 || Who[3].Length > 0) || Shot != null) return null;
        var g = Copy(); g.Seq++; (g.Doubles, g.Free) = (doubles, free); return g;
    }
    /// <summary>All of them on their spots again. The one who lost has the break - or whoever hasn't had it.</summary>
    internal PoolGame Again() {
        var g = Copy(); g.Seq++; g.Rack((uint)(Shots * 104729 + Won[0] * 31 + Won[1] + 7));
        if(Winner >= 0 && g.NextOf(1 - Winner) is >= 0 and var next) g.Turn = next;
        g.News = PoolNews.None; return g;
    }
    internal PoolGame? Skip() { if(Shot != null || Winner >= 0) return null; var g = Copy(); g.Seq++; g.Pass(); g.News = PoolNews.Skipped; return g; }

    /// <summary>Who of that side is on: the two of them in turns. -1: nobody's there.</summary>
    private int NextOf(int side) { int a = side, b = side + 2; if(Who[a].Length == 0) return Who[b].Length > 0 ? b : -1; if(Who[b].Length == 0) return a; return Last[side] == a ? b : a; }
    private void Pass() { var side = Turn & 1; Last[side] = Turn; if(NextOf(1 - side) is >= 0 and var next) Turn = next; else if(NextOf(side) is >= 0 and var mate) Turn = mate; }

    // ---- the rules

    internal static int Kind(int ball) => ball is 0 or 8 ? -1 : ball < 8 ? 0 : 1;
    /// <summary>What a side has to get in: 0 the full ones, 1 the striped, 2 the black one. -1: whichever.</summary>
    internal int Aims(int side) => Group < 0 ? -1 : Left(GroupOf(side)) == 0 ? 2 : GroupOf(side);
    internal int GroupOf(int side) => Group < 0 ? -1 : side == 0 ? Group : 1 - Group;
    internal int Left(int kind) { var n = 0; for(var i = 1; i < PoolTable.Balls; i++) if(i != 8 && Balls[i].On && Kind(i) == kind) n++; return n; }

    internal PoolGame Played(PoolShot shot, int x, int y) { var g = Copy(); g.Seq++; g.Shot = shot.Fair; if(Hand) { g.Balls[0] = new PoolBall { X = x * PoolTable.Grid, Y = y * PoolTable.Grid, On = true }; } g.News = PoolNews.None; return g; }

    /// <summary>How it is once that shot's come to rest.</summary>
    internal PoolGame After(PoolRun run) {
        var g = Copy(); (g.Shots, g.Seq, g.Shot) = (Shots + 1, 0, null);
        g.Balls = (PoolBall[])run.Ends.Clone(); g.Hand = false;
        int side = Turn & 1, aims = Aims(side); bool white = false, black = false, own = false, any = false; var firstKind = -1;
        foreach(var (ball, _) in run.In) { if(ball == 0) white = true; else if(ball == 8) black = true; else { any = true; if(firstKind < 0) firstKind = Kind(ball); if(aims is 0 or 1 && Kind(ball) == aims) own = true; } }
        var first = Broken; g.Broken = true;
        if(Free) {
            g.News = white ? PoolNews.White : any || black ? PoolNews.Potted : PoolNews.Missed;
            var left = 0; for(var i = 1; i < PoolTable.Balls; i++) if(g.Balls[i].On) left++;
            if(left == 0) { var turn = g.Turn; g.Rack((uint)(Shots * 104729 + 3)); g.Turn = turn; }
            else if(white) g.Lift();
            if(white || !(any || black)) g.Pass();
            return g;
        }
        var foul = white ? PoolNews.White : run.First < 0 ? PoolNews.Nothing : first && Off(aims, run.First) ? PoolNews.Wrong : PoolNews.None;
        if(black) {
            // (off the break: back on its spot, and on it goes)
            if(!first) { g.Spot(8); g.News = PoolNews.BlackSpot; }
            else {
                g.Winner = aims == 2 && foul == PoolNews.None ? side : 1 - side; g.Won[g.Winner] = Math.Min(63, g.Won[g.Winner] + 1);
                g.News = g.Winner == side ? PoolNews.Won : PoolNews.BlackEarly; if(white) g.Lift(); return g;
            }
        }
        // (whose are whose: by the first that goes in after the break)
        var decided = false;
        if(first && Group < 0 && foul == PoolNews.None && firstKind >= 0) { g.Group = side == 0 ? firstKind : 1 - firstKind; decided = own = true; }
        if(foul != PoolNews.None) { g.News = foul; g.Lift(); g.Pass(); return g; }
        var stays = own || !first && (any || black);
        g.News = black ? g.News : decided ? PoolNews.Group : !first && !any ? PoolNews.Break : any && (own || !first) ? PoolNews.Potted : PoolNews.Missed;
        if(!stays) g.Pass();
        return g;
    }
    /// <summary>Not one of theirs to touch first.</summary>
    private static bool Off(int aims, int ball) => aims switch { -1 => ball == 8, 2 => ball != 8, _ => Kind(ball) != aims };

    /// <summary>The white one taken up: the next one puts it where they like. (Till then on its first spot, or beside that.)</summary>
    private void Lift() { Balls[0].On = false; Spot(0); Hand = true; }
    private void Spot(int ball) {
        double x = ball == 0 ? PoolTable.Head : PoolTable.Foot, step = ball == 0 ? -.004 : .004;
        for(var i = 0; i < 400; i++, x += step) { if(Math.Abs(x) > PoolTable.Length / 2 - PoolTable.Ball) step = -step; if(Room_(x, 0, ball)) break; }
        Balls[ball] = new PoolBall { X = PoolTable.Snap(x), Y = 0, On = true };
    }
    /// <summary>Whether that one can lie there: on the cloth, and not on another.</summary>
    internal bool Room_(double x, double y, int ball) {
        const double r = PoolTable.Ball;
        if(!(Math.Abs(x) <= PoolTable.Length / 2 - r && Math.Abs(y) <= PoolTable.Width / 2 - r)) return false;
        for(var i = 0; i < PoolTable.Balls; i++) if(i != ball && Balls[i].On) { double dx = Balls[i].X - x, dy = Balls[i].Y - y; if(dx * dx + dy * dy < 4 * r * r + 1e-7) return false; }
        return true;
    }

    // ---- told, and heard. A line of letters: a pair's plugin reads it, or leaves it

    private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
    private static void Put(StringBuilder t, int v, int many) { for(var i = many - 1; i >= 0; i--) t.Append(Letters[v >> 6 * i & 63]); }
    private static bool Get(string t, ref int at, int many, out int v) {
        v = 0; if(at + many > t.Length) return false;
        for(var i = 0; i < many; i++) { var c = Letters.IndexOf(t[at++]); if(c < 0) return false; v = v << 6 | c; }
        return true;
    }
    private const int Shift = 1 << 17;
    private string? said;
    internal string Say() {
        if(said != null) return said;
        var t = new StringBuilder(150); t.Append('1'); Put(t, Shots & 0x3FFFF, 3); Put(t, Math.Min(Seq, 4095), 2);
        Put(t, (Free ? 1 : 0) | (Doubles ? 2 : 0) | (Hand ? 4 : 0) | (Broken ? 8 : 0) | Winner + 1 << 4, 1); Put(t, Turn | Group + 1 << 2 | (Last[0] == 2 ? 16 : 0) | (Last[1] == 3 ? 32 : 0), 1);
        Put(t, (int)News, 1); Put(t, Won[0], 1); Put(t, Won[1], 1);
        var there = 0; for(var i = 0; i < Seats; i++) if(Who[i].Length == 4) there |= 1 << i; Put(t, there, 1); foreach(var w in Who) if(w.Length == 4) t.Append(w);
        var on = 0; for(var i = 0; i < PoolTable.Balls; i++) if(Balls[i].On) on |= 1 << i; Put(t, on, 3);
        foreach(var b in Balls) if(b.On) { Put(t, (int)Math.Round(b.X / PoolTable.Grid) + Shift, 3); Put(t, (int)Math.Round(b.Y / PoolTable.Grid) + Shift, 3); }
        if(Shot is { } s) { t.Append('*'); Put(t, s.Way, 4); Put(t, s.Speed, 3); Put(t, s.Aside + 32, 1); Put(t, s.Up + 32, 1); }
        return said = t.ToString();
    }
    /// <summary>One that's been told. Null: that's not a game.</summary>
    internal static PoolGame? Hear(string t) {
        if(t.Length is < 16 or > 200 || t[0] != '1') return null;
        var at = 1; var g = new PoolGame();
        if(!Get(t, ref at, 3, out var shots) || !Get(t, ref at, 2, out var seq) || !Get(t, ref at, 1, out var flags) || !Get(t, ref at, 1, out var turn) || !Get(t, ref at, 1, out var news) || !Get(t, ref at, 1, out g.Won[0]) || !Get(t, ref at, 1, out g.Won[1]) || !Get(t, ref at, 1, out var there)) return null; (g.Shots, g.Seq) = (shots, seq);
        (g.Free, g.Doubles, g.Hand, g.Broken, g.Winner) = ((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (flags >> 4) - 1);
        (g.Turn, g.Group, g.Last[0], g.Last[1], g.News) = (turn & 3, (turn >> 2 & 3) - 1, (turn & 16) != 0 ? 2 : 0, (turn & 32) != 0 ? 3 : 1, (PoolNews)news);
        if(g.Winner > 1 || g.Group > 1 || news > (int)PoolNews.Skipped || there > 15) return null;
        for(var i = 0; i < Seats; i++) if((there >> i & 1) != 0) { if(at + 4 > t.Length) return null; g.Who[i] = t.Substring(at, 4); at += 4; foreach(var c in g.Who[i]) if(Letters.IndexOf(c) < 0) return null; }
        if(!Get(t, ref at, 3, out var on) || on >> PoolTable.Balls != 0) return null;
        for(var i = 0; i < PoolTable.Balls; i++) if((on >> i & 1) != 0) {
            if(!Get(t, ref at, 3, out var x) || !Get(t, ref at, 3, out var y)) return null;
            g.Balls[i] = new PoolBall { X = (x - Shift) * PoolTable.Grid, Y = (y - Shift) * PoolTable.Grid, On = true };
            if(Math.Abs(g.Balls[i].X) > PoolTable.Length / 2 + .05 || Math.Abs(g.Balls[i].Y) > PoolTable.Width / 2 + .05) return null;
        }
        if(at < t.Length) {
            if(t[at++] != '*' || !Get(t, ref at, 4, out var way) || !Get(t, ref at, 3, out var speed) || !Get(t, ref at, 1, out var aside) || !Get(t, ref at, 1, out var up) || at != t.Length) return null;
            g.Shot = new PoolShot(way, speed, aside - 32, up - 32).Fair;
        }
        g.said = t; return g;
    }
    /// <summary>Which of two tells of later. (Both the same far, and not the same: the same one for everybody.)</summary>
    internal bool Newer(PoolGame than) {
        if(Shots != than.Shots) return (Shots - than.Shots & 0x3FFFF) < 0x20000;
        if(Shot != null != (than.Shot != null)) return Shot != null;
        if(Seq != than.Seq) return Seq > than.Seq;
        return string.CompareOrdinal(Say(), than.Say()) > 0;
    }
    /// <summary>Who someone is on a scoreboard: four letters, of what the plugin knows them by.</summary>
    internal static string Ident(string ident) { if(ident.Length == 0) return ""; var h = 2166136261u; foreach(var c in ident) h = (h ^ c) * 16777619u; h ^= h >> 15; var t = new StringBuilder(4); Put(t, (int)(h & 0xFFFFFF), 4); return t.ToString(); }
}
