using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SlappyProps;

/// <summary>Somebody to play against when there's nobody. Thinks beside the game, on a thread that lets everything else go first.</summary>
internal static class BoardThinker {
    internal static readonly string[] Levels = { "Easy", "Fair", "Hard" };
    /// <summary>Which of its moves (its number), or -1 if it was stopped.</summary>
    internal static Task<int> Ask(BoardRules at, int level, uint seed, CancellationToken stop) {
        // (its own copy, made here: the game goes on)
        var random = new Random((int)seed); Func<int> think; var raws = new int[at.Moves.Count]; for(var i = 0; i < raws.Length; i++) raws[i] = at.Moves[i].Raw;
        if(at is Chess c) { var spot = new ChessSpot(); spot.As(c.Spot); think = () => { var raw = new ChessMind(spot, stop).Think(level, random); return Array.IndexOf(raws, raw); }; }
        else { var spot = ((Checkers)at).Spot; var (turn, rules) = (at.Turn, at.Moves.Count > 0 ? ((Checkers)at).Rules : 0); think = () => new CheckMind(rules, stop).Think(spot, turn, level, random); }
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously); var thread = new Thread(() => { try { done.SetResult(think()); } catch(Exception) { done.TrySetResult(-1); } }, 1 << 20) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "slappy board" }; thread.Start(); return done.Task;
    }
}

internal sealed class ChessMind {
    private readonly ChessSpot s; private readonly CancellationToken stop; private readonly Stopwatch watch = new(); private long most; private int nodes; private bool ends; private const int Mate = 30000, Deep = 40;
    private readonly int[][] lists = new int[Deep + 24][], worth = new int[Deep + 24][]; private readonly int[,] killers = new int[Deep + 24, 2]; private readonly int[] history = new int[120 * 13]; private readonly ulong[] been = new ulong[Deep + 24];
    private struct Kept { public ulong Key; public int Move; public short Score; public sbyte Depth; public byte Kind; } private readonly Kept[] table = new Kept[1 << 17];
    internal ChessMind(ChessSpot spot, CancellationToken stop) { s = spot; this.stop = stop; for(var i = 0; i < lists.Length; i++) { lists[i] = new int[256]; worth[i] = new int[256]; } }
    internal int Nodes => nodes; internal int Reached;

    /// <summary>Easy looks two moves ahead and takes what isn't quite the best quite often. Hard takes its time.</summary>
    internal int Think(int level, Random random) {
        watch.Start(); most = level switch { 0 => 300, 1 => 500, _ => 1600 }; var depth = level switch { 0 => 2, 1 => 4, _ => Deep }; var list = new int[256]; var n = s.All(list, false); var fine = 0; for(var i = 0; i < n; i++) if(s.Fine(list[i])) list[fine++] = list[i]; if(fine == 0) return -1; var best = list[random.Next(fine)]; var scores = new int[fine];
        // (what it might do, a little one way or the other: so it's never the same game twice)
        var blur = level switch { 0 => 90, 1 => 22, _ => 6 }; var by = new int[fine]; for(var i = 0; i < fine; i++) by[i] = random.Next(-blur, blur + 1); if(level == 0 && random.Next(7) == 0) blur = 320;
        for(var d = 1; d <= depth; d++) {
            int top = -Mate * 2, topAt = -1; for(var i = 0; i < fine; i++) { s.Do(list[i], out var back); var v = -Search(d - 1, -Mate * 2, level == 2 && topAt >= 0 && d > 3 ? -(top - by[i] - 1) : Mate * 2, 1, true); s.Undo(list[i], back); if(ends) break; if(Math.Abs(v) < Mate - 200) v += by[i]; scores[i] = v; if(v > top) (top, topAt) = (v, i); }
            if(ends) { if(topAt > 0 && level == 2) best = list[topAt]; break; } best = list[topAt]; Reached = d;
            // (the best first, next time round)
            Array.Sort(scores, list, 0, fine); Array.Reverse(list, 0, fine); Array.Clear(by); for(var i = 0; i < fine; i++) by[i] = random.Next(-blur, blur + 1); if(Math.Abs(top) > Mate - 200 || fine == 1) break; if(watch.ElapsedMilliseconds > most / 2) break;
        }
        return stop.IsCancellationRequested ? -1 : best;
    }
    private int Search(int depth, int a, int b, int ply, bool pass) {
        if((++nodes & 1023) == 0 && (stop.IsCancellationRequested || watch.ElapsedMilliseconds > most)) ends = true; if(ends) return 0;
        var checks = s.Hit(s.KingAt(s.Turn), -s.Turn); if(checks) depth++; if(depth <= 0) return Quiet(a, b, ply); if(ply >= Deep) return Worth(); if(s.Dull >= 100) return 0;
        been[ply] = s.Key; for(var i = ply - 4; i > 0 && i >= ply - s.Dull; i -= 2) if(been[i] == s.Key) return 0;
        ref var kept = ref table[s.Key & (ulong)(table.Length - 1)]; var first = 0; if(kept.Key == s.Key) { first = kept.Move; if(kept.Depth >= depth && Math.Abs((int)kept.Score) < Mate - 200) { if(kept.Kind == 0 || kept.Kind == 1 && kept.Score >= b || kept.Kind == 2 && kept.Score <= a) return kept.Score; } }
        if(pass && !checks && depth >= 3 && Pieces()) { s.Pass(out var was); var v = -Search(depth - 3, -b, -b + 1, ply + 1, false); s.Unpass(was); if(ends) return 0; if(v >= b) return b; }
        var m = lists[ply]; var w = worth[ply]; var n = s.All(m, false); for(var i = 0; i < n; i++) w[i] = m[i] == first ? 1 << 28 : Order(m[i], ply); int best = -Mate * 2, move = 0, a0 = a, done = 0;
        for(var i = 0; i < n; i++) {
            Pick(m, w, i, n); var x = m[i]; var takes = s.At[x >> 7 & 127] != 0 || (x >> 14) != 0; s.Do(x, out var back); if(s.Hit(s.KingAt(-s.Turn), s.Turn)) { s.Undo(x, back); continue; } done++; int v;
            if(done == 1) v = -Search(depth - 1, -b, -a, ply + 1, true); else { var less = done > 4 && depth >= 3 && !takes && !checks ? 1 : 0; v = -Search(depth - 1 - less, -a - 1, -a, ply + 1, true); if(v > a && (less > 0 || v < b)) v = -Search(depth - 1, -b, -a, ply + 1, true); }
            s.Undo(x, back); if(ends) return 0; if(v > best) (best, move) = (v, x); if(v > a) a = v; if(a >= b) { if(!takes) { if(killers[ply, 0] != x) (killers[ply, 1], killers[ply, 0]) = (killers[ply, 0], x); history[(s.At[x & 127] + 6) * 120 + (x >> 7 & 127)] += depth * depth; } break; }
        }
        if(done == 0) return checks ? -Mate + ply : 0; if(kept.Key != s.Key || kept.Depth <= depth) kept = new() { Key = s.Key, Move = move, Score = (short)best, Depth = (sbyte)depth, Kind = (byte)(best >= b ? 1 : best <= a0 ? 2 : 0) }; return best;
    }
    private int Quiet(int a, int b, int ply) {
        if((++nodes & 1023) == 0 && (stop.IsCancellationRequested || watch.ElapsedMilliseconds > most)) ends = true; if(ends) return 0; var stands = Worth(); if(stands >= b || ply >= lists.Length - 1) return stands; if(stands > a) a = stands; var m = lists[ply]; var w = worth[ply]; var n = s.All(m, true); for(var i = 0; i < n; i++) w[i] = Order(m[i], ply);
        for(var i = 0; i < n; i++) { Pick(m, w, i, n); var x = m[i]; if(stands + Value[Math.Abs(s.At[x >> 7 & 127])] + ((x >> 14) != 0 ? 850 : 0) + 160 < a) continue; s.Do(x, out var back); if(s.Hit(s.KingAt(-s.Turn), s.Turn)) { s.Undo(x, back); continue; } var v = -Quiet(-b, -a, ply + 1); s.Undo(x, back); if(ends) return 0; if(v >= b) return v; if(v > stands) stands = v; if(v > a) a = v; } return stands;
    }
    private int Order(int x, int ply) { int from = x & 127, to = x >> 7 & 127; var t = Math.Abs(s.At[to]); if(t != 0) return (1 << 24) + Value[t] * 16 - Value[Math.Abs(s.At[from])]; if((x >> 14) != 0) return 1 << 23; return x == killers[ply, 0] ? 1 << 22 : x == killers[ply, 1] ? 1 << 21 : Math.Min(history[(s.At[from] + 6) * 120 + to], 1 << 20); }
    private static void Pick(int[] m, int[] w, int i, int n) { var k = i; for(var j = i + 1; j < n; j++) if(w[j] > w[k]) k = j; if(k != i) { (m[i], m[k]) = (m[k], m[i]); (w[i], w[k]) = (w[k], w[i]); } }
    private bool Pieces() { for(var i = 21; i < 99; i++) if(s.At[i] * s.Turn is > 1 and < 6 && s.At[i] != ChessSpot.Off) return true; return false; }

    // what it thinks of a position: what's on it, how well it stands
    private static readonly int[] Value = { 0, 100, 320, 335, 500, 960, 0 }; private readonly int[] pawns = new int[20];
    private int Worth() {
        int sum = 0, left = 0, late = 0; Array.Clear(pawns); for(var i = 21; i < 99; i++) { var p = s.At[i]; if(p is 0 or ChessSpot.Off) continue; if(p is 1 or -1) pawns[(p > 0 ? 0 : 10) + i % 10]++; else left += Math.Abs((int)p) switch { 2 or 3 => 1, 4 => 2, 5 => 4, _ => 0 }; } var early = Math.Min(24, left); int bishopsA = 0, bishopsB = 0;
        for(var i = 21; i < 99; i++) {
            var p = s.At[i]; if(p is 0 or ChessSpot.Off) continue; var t = p > 0 ? 1 : -1; int f = i % 10 - 1, r = i / 10 - 2; if(t < 0) r = 7 - r; var mid = 7 - (Math.Abs(2 * f - 7) + Math.Abs(2 * r - 7)) / 2; var v = Value[p * t]; int e = 0, l = 0;   // (mid: 7 in the middle, 0 in a corner; e: with much on the board, l: with little)
            switch(p * t) {
                case 1: { var d = f is 3 or 4 ? 1 : 0; e = r switch { 3 => 8 + 16 * d, 2 => 4 + 6 * d, 4 => 14 + 14 * d, 5 => 26, 6 => 50, _ => d * -14 }; l = r * r * 3; var o = t > 0 ? 0 : 10; if(pawns[o + f + 1] > 1) v -= 12; if(pawns[o + f] == 0 && pawns[o + f + 2 - (f == 7 ? 1 : 0)] == 0) v -= 11; if(Free(i, t)) { e += r * 5; l += r * r * 3; } break; }
                case 2: e = l = mid * 9 - 34 - (r == 0 ? 12 : 0); break;
                case 3: e = l = mid * 4 - 10 - (r == 0 ? 12 : 0); if(t > 0) bishopsA++; else bishopsB++; for(var w = 0; w < 4; w++) { var q = i + (w switch { 0 => -11, 1 => -9, 2 => 9, _ => 11 }); while(s.At[q] == 0) { v += 3; q += q > i ? (w == 2 ? 9 : 11) : (w == 0 ? -11 : -9); } } break;
                case 4: { var o = t > 0 ? 0 : 10; e = pawns[o + f + 1] == 0 ? pawns[10 - o + f + 1] == 0 ? 22 : 11 : 0; if(r == 6) { e += 16; l += 20; } if(f is 3 or 4) e += 5; break; }
                case 5: e = r == 0 ? 2 : -4 * Math.Min(r, 3) + (left > 20 ? -8 : 0); l = mid * 4; break;
                case 6: e = (f is 6 or 2 or 1 or 7 ? 26 : f is 3 or 4 ? -12 : 0) - r * 22; if(r == 0) for(var g = -1; g < 2; g++) if(s.At[i + 10 * t + g] == t) e += 11; else if(s.At[i + 20 * t + g] == t) e += 5; l = mid * 9 - 30; break;
            }
            sum += t * v; late += t * (e * early + l * (24 - early));
        }
        sum += late / 24; if(bishopsA > 1) sum += 28; if(bishopsB > 1) sum -= 28; return sum * s.Turn + 9;
    }
    private bool Free(int i, int t) { for(var q = i + 10 * t; q is > 20 and < 99 && s.At[q] != ChessSpot.Off; q += 10 * t) if(s.At[q] == -t || s.At[q - 1] == -t || s.At[q + 1] == -t) return false; return true; }
}

internal sealed class CheckMind {
    private readonly int rules; private readonly CancellationToken stop; private readonly Stopwatch watch = new(); private long most; private int nodes; private bool ends; private readonly CheckMove[][] lists = new CheckMove[64][];
    private struct Kept { public ulong Key; public short Score; public sbyte Depth; public byte Kind; public byte Best; } private readonly Kept[] table = new Kept[1 << 16]; internal int Nodes => nodes; internal int Reached;
    internal CheckMind(int rules, CancellationToken stop) { this.rules = rules; this.stop = stop; for(var i = 0; i < lists.Length; i++) lists[i] = new CheckMove[128]; }
    internal int Think(CheckSpot s, int turn, int level, Random random) {
        watch.Start(); most = level switch { 0 => 300, 1 => 500, _ => 1300 }; var depth = level switch { 0 => 2, 1 => 5, _ => 40 }; var m = new CheckMove[256]; var n = s.All(m, turn, rules); if(n == 0) return -1; var order = new int[n]; var by = new int[n]; var scores = new int[n]; for(var i = 0; i < n; i++) { order[i] = i; by[i] = random.Next(-Blur(level), Blur(level) + 1); } var best = random.Next(n); if(n == 1) return 0;
        for(var d = 1; d <= depth; d++) {
            int top = -99999, topAt = -1; for(var i = 0; i < n; i++) { var v = -Search(s.After(m[order[i]]), -turn, d - 1, -99999, level == 2 && topAt >= 0 ? -(top - by[order[i]] - 1) : 99999, 1); if(ends) break; if(Math.Abs(v) < 9000) v += by[order[i]]; scores[i] = v; if(v > top) (top, topAt) = (v, i); }
            if(ends) { if(topAt > 0) best = order[topAt]; break; } best = order[topAt]; Reached = d; Array.Sort(scores, order, 0, n); Array.Reverse(order, 0, n); if(Math.Abs(top) > 9000 || watch.ElapsedMilliseconds > most / 2) break;
        }
        return stop.IsCancellationRequested ? -1 : best;
    }
    private static int Blur(int level) => level switch { 0 => 60, 1 => 9, _ => 2 };
    private int Search(CheckSpot s, int turn, int depth, int a, int b, int ply) {
        if((++nodes & 1023) == 0 && (stop.IsCancellationRequested || watch.ElapsedMilliseconds > most)) ends = true; if(ends) return 0; if(ply >= 60) return Worth(s, turn);
        var key = s.Mine * 0x9E3779B97F4A7C15UL ^ s.Theirs * 0xC2B2AE3D27D4EB4FUL ^ s.Kings * 0x165667B19E3779F9UL ^ (turn > 0 ? 0 : 0x55AA55AAUL); key ^= key >> 29; ref var kept = ref table[key & (ulong)(table.Length - 1)]; var first = 0; if(kept.Key == key) { first = kept.Best; if(kept.Depth >= depth && Math.Abs((int)kept.Score) < 9000 && (kept.Kind == 0 || kept.Kind == 1 && kept.Score >= b || kept.Kind == 2 && kept.Score <= a)) return kept.Score; }
        var m = lists[ply]; var n = s.All(m, turn, rules); if(n == 0) return -10000 + ply; if(depth <= 0 && m[0].TakeCount == 0) return Worth(s, turn); int best = -99999, which = 0, a0 = a; if(first >= n) first = 0;
        for(var i = -1; i < n; i++) { if(i == first) continue; var x = i < 0 ? first : i; var v = -Search(s.After(m[x]), -turn, n == 1 && ply < 30 ? depth : depth - 1, -b, -a, ply + 1); if(ends) return 0; if(v > best) (best, which) = (v, x); if(v > a) a = v; if(a >= b) break; }
        kept = new() { Key = key, Score = (short)best, Depth = (sbyte)Math.Max(depth, -1), Kind = (byte)(best >= b ? 1 : best <= a0 ? 2 : 0), Best = (byte)which }; return best;
    }
    private int Worth(CheckSpot s, int turn) {
        var king = (rules & Checkers.Long) != 0 ? 290 : 150; int Side(ulong who, int way) {
            var sum = 0; for(var i = 0; i < 64; i++) if((who >> i & 1) != 0) { int f = i & 7, r = way > 0 ? i >> 3 : 7 - (i >> 3); var mid = f is > 1 and < 6 ? 1 : 0; if((s.Kings >> i & 1) != 0) sum += king + (r is > 1 and < 6 ? 5 : 0) + mid * 5; else sum += 100 + r * 3 + mid * 3 + (r == 0 ? 9 : 0) + (r == 6 ? 12 : 0); } return sum;
        }
        int mine = Side(s.Mine, turn), theirs = Side(s.Theirs, -turn), lead = mine - theirs, all = BitOperations_(s.Mine | s.Theirs); return lead + (lead > 60 ? 24 - all : lead < -60 ? all - 24 : 0) + 3;   // (ahead: the fewer the better)
    }
    private static int BitOperations_(ulong x) => System.Numerics.BitOperations.PopCount(x);
}
