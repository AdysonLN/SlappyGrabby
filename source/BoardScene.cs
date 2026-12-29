using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

/// <summary>What's heard of a board.</summary>
internal enum BoardNoise : byte { Down, Take, Slide }

// What's seen on a board: every piece where it stands, on its way in somebody's hand, or put aside. Metres on the board: x along it to the right of whoever sits at
// seat 0, y away from them, z over the squares. It's told the game, not what to show: everybody's own plugin gets the same out of it.
internal sealed class BoardScene {
    internal const float TableHigh = .740f, Square = .054f, Half = 4 * Square, Frame = .020f, Tray = .078f, High = .024f, TrayAt = Half + Frame + .035f, TrayLow = -.0125f, ManHigh = .0105f; internal const int Pieces = 38, Men = 24, Bones = 75, Piece0 = 3, Man0 = 41;
    internal static readonly float[] Tall = { 0, .050f, .066f, .074f, .057f, .088f, .100f };
    internal sealed class Piece { public int Bone, Kind, Side, On = -1, Slot = -1; public Vector3 At, Came; public float Turn, Flip, Size = 1, Up; public double Goes = -9, Picked = -9; public float Waits; public bool Man, Spare; public Vector3 Rest; public float Head => Man ? ManHigh * .62f : Tall[Kind] * .90f; }   // (Slot: put aside, as the so-manieth; Up: lifted off its square; Goes: since when it's been on its way by itself)
    private sealed class Leg { public Piece P = null!; public Vector3 From, To; public Vector3[]? Via; public double T0, T1; public float Lift; public int Seat, Hand; public bool Turns, Done, Began, Shows, Hides; public BoardNoise Noise; public float Waits; }
    private readonly List<Leg> legs = new(); internal List<Piece> All { get; } = new(); private BoardRules? view; private int round = -1, shown; private int[] told = Array.Empty<int>(); private double Busy = -9; internal int First { get; private set; } internal List<(BoardNoise What, Vector3 At, float Loud)> Noises { get; } = new(); internal bool Stirs { get; private set; } = true; internal void Anew() => Stirs = true; internal void Settled() => Stirs = false;
    internal int From { get; private set; } = -1; internal int To { get; private set; } = -1; private int[]? Path; internal BoardRules? View => view;   // (the last move that's been shown)

    internal static Vector3 PieceRest(int i) => new((i % 10 - 4.5f) * .075f, -.62f - i / 10 * .075f, 1.20f); internal static Vector3 ManRest(int i) => new((i % 12 - 5.5f) * .060f, .60f + i / 12 * .060f, 1.20f); internal static Vector3 ChairRest(int s) => new((s - .5f) * .70f, -1.45f, 0); internal static Vector3 CushionRest(int s) => new((s - .5f) * .70f, -2.05f, .08f);
    private static readonly int[] order = { 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 4, 4, 5, 6 }, spare = { 5, 5, 2, -5, -5, -2 };
    internal Vector3 Spot(int square) { var at = new Vector3(((square & 7) - 3.5f) * Square, ((square >> 3) - 3.5f) * Square, 0); return First == 0 ? at : new(-at.X, -at.Y, 0); }
    /// <summary>The square that's there, or -1.</summary>
    internal int SquareAt(Vector2 on) { if(First != 0) on = -on; int f = (int)MathF.Floor(on.X / Square + 4), r = (int)MathF.Floor(on.Y / Square + 4); return f is < 0 or > 7 || r is < 0 or > 7 ? -1 : r * 8 + f; }
    /// <summary>What one side's lost lies at the right hand of whoever took it, from their edge on.</summary>
    private Vector3 Aside(int side, int slot) { var seat = side > 0 ? 1 - First : First; var s = seat == 0 ? 1 : -1; return new(s * (TrayAt + (slot % 2 == 0 ? .0165f : -.0165f)), s * (-.196f + slot / 2 * .0535f), TrayLow); }
    private Vector3 Home(Piece p) => p.On >= 0 ? Spot(p.On) : Aside(p.Side, Math.Max(0, p.Slot)); private float Faces(Piece p) => (p.Side > 0) == (First == 0) ? 0 : MathF.PI;

    private void Sets(BoardGame g) {
        var men = g.Kind == BoardKind.Checkers; if(All.Count == 0 || All[0].Man != men) { All.Clear(); if(men) for(var i = 0; i < Men; i++) All.Add(new() { Man = true, Kind = 1, Side = i < 12 ? 1 : -1, Bone = Man0 + i, Rest = ManRest(i) }); else for(var i = 0; i < Pieces; i++) { var k = i < 32 ? order[i % 16] : Math.Abs(spare[i - 32]); All.Add(new() { Kind = k, Side = i < 16 || i is >= 32 and < 35 ? 1 : -1, Bone = Piece0 + i, Rest = PieceRest(i), Spare = i >= 32 }); } }
    }
    private bool Fits(Piece p, sbyte at) => p.Man ? Math.Sign(at) == p.Side : at == p.Kind * p.Side;
    /// <summary>Every piece to where it belongs now: those that stand right stay, the others hop there by themselves.</summary>
    private void Settle(BoardRules now_, double now, bool atOnce) {
        var at = now_.At; legs.Clear(); var free = new List<Piece>(); var need = new List<int>(); var taken = new bool[64]; foreach(var p in All) { if(p.On >= 0 && Fits(p, at[p.On]) && !taken[p.On]) taken[p.On] = true; else free.Add(p); } for(var i = 0; i < 64; i++) if(at[i] != 0 && !taken[i]) need.Add(i);
        foreach(var q in need) { Piece? best = null; var least = float.MaxValue; foreach(var p in free) { if(!Fits(p, at[q])) continue; var d = Vector3.Distance(p.At, Spot(q)) + (p.Spare ? 9 : 0) + (p.On < 0 ? 1 : 0); if(d < least) (least, best) = (d, p); } if(best == null) continue; free.Remove(best); (best.On, best.Slot) = (q, -1); }
        foreach(var p in free) { p.On = -1; if(p.Spare) p.Slot = -1; } foreach(var side in new[] { 1, -1 }) Slots(side); var n = 0; foreach(var p in All) { p.Flip = p.Man && p.On >= 0 && Math.Abs((int)at[p.On]) == 2 ? 1 : 0; p.Turn = Faces(p); p.Size = p.On >= 0 || p.Slot >= 0 ? 1 : 0; p.Up = 0; var to = Home(p); if(atOnce || Vector3.Distance(p.At, to) < .004f || p.Size == 0) { p.At = to; p.Goes = -9; } else { p.Came = p.At; p.Goes = now + .035 * n++; } }
        Busy = now + (n > 0 ? .035 * n + .55 : 0); Stirs = true;
    }
    private void Slots(int side) { var used = new HashSet<int>(); foreach(var p in All) if(p.Side == side && p.On < 0 && !p.Spare && p.Slot >= 0) used.Add(p.Slot); else if(p.On >= 0) p.Slot = -1; foreach(var p in All) if(p.Side == side && p.On < 0 && !p.Spare && p.Slot < 0) { var s = 0; while(used.Contains(s)) s++; used.Add(s); p.Slot = s; } }
    private int FreeSlot(int side) { for(var s = 0; ; s++) { var any = false; foreach(var p in All) any |= p.Side == side && p.On < 0 && p.Slot == s; if(!any) return s; } }
    private Piece? Of(int square) { foreach(var p in All) if(p.On == square) return p; return null; }

    /// <summary>hands: for each seat, whether there's somebody with a hand free to do it with (their better one, the other); up: the square of what they hold up; offs: how far each of those hands still is from where it's wanted.</summary>
    internal void Step(BoardGame g, List<int> moves, bool[] hands, float[] offs, int[] up, float dt, double now) {
        var fresh = view == null || All.Count == 0; if(fresh || view!.Kind != g.Kind || g.Round != round || First != g.First) {
            First = g.First; Sets(g); view = BoardRules.Make(g.Kind, g.Rules); foreach(var m in moves) view.Do(m); shown = moves.Count; told = moves.ToArray(); if(fresh || view.Kind != g.Kind) foreach(var p in All) p.On = -1; if(!fresh && round != g.Round) foreach(var p in All) { p.On = -1; p.Slot = -1; } round = g.Round; Settle(view, now, fresh); Lasts();
        }
        var same = moves.Count >= shown; for(var i = shown - 1; same && i >= Math.Max(0, shown - 3); i--) same = told[i] == moves[i];
        if(!same || moves.Count > shown + 2) { view = BoardRules.Make(g.Kind, g.Rules); foreach(var m in moves) view.Do(m); shown = moves.Count; told = moves.ToArray(); Settle(view, now, false); Lasts(); }
        else if(moves.Count > shown && now >= Busy) { told = moves.ToArray(); var m = view!.Moves[told[shown]]; var seat = view.Turn > 0 ? First : 1 - First; Goes(m, seat, hands[seat * 2], hands[seat * 2 + 1], now); view.Do(told[shown]); shown++; Lasts(); }
        // (nothing's lifted before there's a hand at it: all of the rest waits for that)
        Leg? late = null; foreach(var l in legs) if(!l.Began && l.Hand >= 0 && now >= l.T0 && l.Waits < 1.4f && offs[l.Seat * 2 + l.Hand] > .016f) { late = l; break; } if(late != null) { late.Waits += dt; foreach(var l in legs) if(!l.Began) { l.T0 += dt; l.T1 += dt; } Busy += dt; }
        // on their way: in a hand, or by themselves
        var moving = false; foreach(var l in legs) {
            if(l.Done || now < l.T0) continue; var p = l.P; moving = true; if(!l.Began) { l.Began = true; p.Goes = -9; l.From = p.At; if(l.Shows) p.Size = 1; } var t = (float)Math.Clamp((now - l.T0) / (l.T1 - l.T0), 0, 1); p.At = On(l, t); if(l.Turns) p.Flip = Smooth(Math.Clamp((t - .35f) / .5f, 0, 1)); p.Up = 0;
            if(t >= 1) { l.Done = true; p.At = l.To; if(l.Hides) p.Size = 0; if(!l.Hides) Noises.Add((l.Noise, l.To, l.Noise == BoardNoise.Take ? .55f : .8f)); }
        }
        if(legs.Count > 0 && legs.TrueForAll(l => l.Done)) legs.Clear();
        foreach(var p in All) {
            if(p.Goes > 0 && p.Size > 0) { var t = (float)((now - p.Goes) / .5); moving = true; if(t >= 1) { p.Goes = -9; p.At = Home(p); if(Noises.Count < 3) Noises.Add((BoardNoise.Down, p.At, .35f)); } else if(t > 0) { var s = Smooth(t); p.At = Vector3.Lerp(p.Came, Home(p), s) + new Vector3(0, 0, .055f * 4 * s * (1 - s)); } }
            // held up, while they think where to
            var picked = legs.Count == 0 && p.On >= 0 && (up[0] == p.On && p.Side == g.Side(0) || up[1] == p.On && p.Side == g.Side(1)); var by = (p.Side == g.Side(0) ? 0 : 1) * 2; if(!picked) (p.Picked, p.Waits) = (-9, 0); else if(p.Picked < 0) p.Picked = now + (hands[by] ? Reach : 0); else if(p.Up <= 0 && now >= p.Picked && hands[by] && offs[by] > .016f && p.Waits < 1.4f) { p.Picked += dt; p.Waits += dt; }
            var held = picked && now >= p.Picked ? 1f : 0; var was = p.Up; p.Up += (held - p.Up) * (1 - MathF.Exp(-dt * 9)); if(MathF.Abs(held - p.Up) < .004f) p.Up = held; if(p.Up != was) moving = true;
        }
        if(moving) Stirs = true;
    }
    private void Lasts() { var m = view?.Last; (From, To, Path) = m == null ? (-1, -1, null) : (m.From, m.To, m.Path); }
    internal const float LiftUp = .034f; internal static Vector3 Where(Piece p) => p.At + new Vector3(0, 0, p.Up * LiftUp);
    private static float Smooth(float t) => t * t * (3 - 2 * t);
    private static Vector3 On(Leg l, float t) {
        // (over whatever stands there: up first, along, down; over one after the other, if there's more to jump)
        if(l.Via is { Length: > 1 } via) { var n = via.Length; var u = t * n; var i = Math.Min(n - 1, (int)u); var a = i == 0 ? l.From : via[i - 1]; var f = Math.Clamp((u - i) * 1.22f, 0, 1); var s = Smooth(f); return Vector3.Lerp(a, via[i], s) + new Vector3(0, 0, l.Lift * 4 * s * (1 - s)); }
        var k = Smooth(t); var z = MathF.Min(1, MathF.Min(t, 1 - t) * 3.4f); z = Smooth(z); var at = Vector3.Lerp(l.From, l.To, k); return at with { Z = at.Z + l.Lift * z };
    }
    internal const double Reach = .40;
    /// <summary>A move, as hands make it: the one that moves in the better hand, what's taken in the other; with one hand, one after the other; with none, by themselves.</summary>
    private void Goes(BoardMove m, int seat, bool one, bool two, double now) {
        legs.Clear(); if(Of(m.From) is not { } p) return; var side = p.Side; var t = now + (one || two ? p.Up > .5f ? .10 : p.Picked > 0 ? Math.Clamp(p.Picked - now + .10, .10, Reach) : Reach : .05); var lead = one || !two ? 0 : 1; var other = one && two ? 1 : lead; var by = one || two; Leg Put(Piece x, Vector3 to, double at, double takes, int hand, float lift, BoardNoise noise) { var l = new Leg { P = x, From = Where(x), To = to, T0 = at, T1 = at + takes, Hand = by ? hand : -1, Seat = seat, Lift = lift, Noise = noise }; legs.Add(l); return l; }
        double Takes(Vector3 a, Vector3 b) => (by ? .42 : .34) + Vector3.Distance(a, b) * 1.15; var over = p.Man ? .040f : .070f; var to = Spot(m.To); var taken = new List<Piece>(); foreach(var q in m.Takes) if(Of(q) is { } x) taken.Add(x);
        double ends; if(p.Man) {
            // (from one to the next, then what it's jumped over is taken off)
            var n = m.Path.Length; var l = Put(p, to, t, n > 1 ? .52 * n : Takes(p.At, to), lead, over, BoardNoise.Down); if(n > 1) { l.Via = new Vector3[n]; for(var i = 0; i < n; i++) l.Via[i] = Spot(m.Path[i]); } if(m.Becomes > 0) l.Turns = true; ends = l.T1; var at = by && other != lead ? t + .45 : ends + (by ? .30 : .05); foreach(var x in taken) { var o = Off(x, at); at = o.T1 + (by ? .26 : .02); ends = Math.Max(ends, o.T1); }
        } else if(taken.Count > 0) {
            var x = taken[0]; if(by && other != lead) { var o = Off(x, t - .02); var l = Put(p, to, t + .10, Math.Max(Takes(p.At, to), .62), lead, over, BoardNoise.Down); ends = Math.Max(o.T1, l.T1); }
            else { var o = Off(x, by ? now + Reach : t); var l = Put(p, to, by ? o.T1 + .30 : t + .22, Takes(p.At, to), lead, over, BoardNoise.Down); ends = l.T1; }
        } else { var l = Put(p, to, t, Takes(p.At, to), lead, over, BoardNoise.Down); ends = l.T1; }
        if(m.RookFrom >= 0 && Of(m.RookFrom) is { } r) { r.On = m.RookTo; var l = Put(r, Spot(m.RookTo), ends + (by ? .30 : .05), Takes(r.At, Spot(m.RookTo)), lead, over, BoardNoise.Down); ends = l.T1; }
        p.On = m.To;
        // a pawn that's got there: off with it, and what it turns into in its place
        if(!p.Man && m.Becomes > 0) {
            Piece? next = null; foreach(var x in All) if(x.Side == side && x.Kind == m.Becomes && x.On < 0 && (next == null || next.Spare && !x.Spare)) next = x; if(next == null) foreach(var x in All) if(x.Side == side && x.Spare && x.On < 0) { next = x; break; }
            if(next != null) { var slot = next.Slot; (next.On, next.Slot) = (m.To, -1); if(next.Spare) { next.Size = 0; next.At = Aside(-side, 15) with { Z = .03f }; } p.On = -1; p.Slot = slot >= 0 ? slot : FreeSlot(side); var a = Put(p, Aside(side, p.Slot), ends + (by ? .20 : .05), .55, by ? other : -1, over, BoardNoise.Take); var b = Put(next, to, by && other != lead ? a.T0 + .25 : a.T1 + (by ? .30 : .02), .60, lead, over, BoardNoise.Down); b.Shows = true; b.From = next.At; next.Turn = Faces(next); ends = b.T1; }
        }
        Busy = ends + .08; Stirs = true;
        Leg Off(Piece x, double at) { x.On = -1; x.Slot = FreeSlotBut(x); return Put(x, Aside(x.Side, x.Slot), at, by ? .55 : .42, by ? other : -1, over, BoardNoise.Take); } int FreeSlotBut(Piece x) { x.Slot = -1; return FreeSlot(x.Side); }
    }

    /// <summary>Where that seat's hand is wanted (0: the better one), on the board; how closed; whether it goes with a piece now. Null: nowhere.</summary>
    internal (Vector3 At, float Grip, bool With, Piece P)? HandAt(int seat, int hand, double now) {
        Leg? on = null; foreach(var l in legs) if(l.Seat == seat && l.Hand == hand && now > l.T0 - Reach && now < l.T1 + .16 && (on == null || l.T0 < on.T0 && !on.Began || on.Done && now > on.T1 + .05)) on = l;
        if(on != null) {
            var p = on.P; var head = new Vector3(0, 0, p.Head); if(now < on.T0) { var t = (float)Math.Clamp((on.T0 - now) / .22, 0, 1); return ((on.Began ? p.At : Where(p)) + head + new Vector3(0, 0, .040f * t), 1 - t, false, p); }
            if(now < on.T1) return (p.At + head, 1, true, p); { var t = (float)((now - on.T1) / .16); return (on.To + head + new Vector3(0, 0, .045f * t), 1 - t, false, p); }
        }
        if(hand == 0) foreach(var p in All) if((p.Up > .02f || p.Picked > 0) && p.On >= 0 && p.Side == (seat == First ? 1 : -1)) { var t = (float)Math.Clamp((p.Picked - now) / .22, 0, 1); return (Where(p) + new Vector3(0, 0, p.Head + .040f * t), 1 - t, p.Up > .02f, p); } return null;
    }
    /// <summary>The furthest of all they've to take hold of for that move, or null.</summary>
    internal Vector3? Far(int seat) { Vector3? far = null; var most = -1f; var s = seat == 0 ? 1 : -1; foreach(var l in legs) if(l.Seat == seat && l.Hand >= 0) foreach(var at in new[] { l.From, l.To }) if(at.Y * s > most || far == null) (most, far) = (at.Y * s, at); return far; }
    internal bool Hands(int seat, double now) { foreach(var l in legs) if(l.Seat == seat && l.Hand >= 0 && now < l.T1 + .2) return true; return false; }
}
