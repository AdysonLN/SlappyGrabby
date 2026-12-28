using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

// What's to be seen on a roulette table: everybody's chips on their way out to what they bet on, raked in or paid, the wheel, the ball, what's put on the
// number that came. Goes only by the game as it's told, as the cards do (CardScene.cs).
internal sealed class WheelPile {
    public int On = -1; public long Shows, Will; public Vector2 At, From, To; public float Z, Wait, For = 9, Lasts = .4f, WillAt = -1; public bool Goes;   // (Goes: gone once it's there; Will: what it's to show by then)
    public bool There => On >= 0 && Shows > 0; public bool Flies => For < Lasts || Wait > 0;
    internal void Go(Vector2 from, Vector2 to, float wait, float lasts, bool goes) => (From, To, At, Wait, For, Lasts, Goes) = (from, to, from, wait, 0, lasts, goes);
}
internal sealed partial class CardScene {
    internal const int WheelSeats = 5;
    public readonly WheelPile[] Lays = new WheelPile[WheelSeats * Wheel.SpotsEach]; public float WheelTurn; public Vector3 Ball; public bool HasBall; public int Marked = -1; public float MarkUp; public bool WheelRuns;
    /// <summary>How long ago it was set off. Below 0: it isn't running.</summary>
    public float Spun = -1; private float wheelFrom; private int lands = -1, lay = -1, spunRound = -1, paidRound = -1, knocked; private float paidFor;
    private Vector2 WheelMoney(CardGame g, int seat) => CardTable.MoneyAt(CardTable.At(g.Kind, g.Hosted, seat), g.Kind);
    /// <summary>How many chips a pile's made of, for so much: a few for a few, then higher more slowly.</summary>
    internal static int ChipsFor(long much, long one) { var n = much / Math.Max(1, one); return n <= 0 ? much > 0 ? 1 : 0 : n <= 5 ? (int)n : Math.Min(16, 5 + (int)(1.9 * Math.Log2(n / 5.0))); }
    /// <summary>What's in front of somebody, over so many piles.</summary>
    internal static void MoneyPiles(long much, long one, Span<int> piles) { var n = much / Math.Max(1, one); var all = n <= 0 ? 0 : Math.Min(56, (int)(1 + 5.2 * Math.Log2(1 + n))); for(var i = 0; i < piles.Length; i++) { var h = Math.Min(all, 14 - (i & 1) * 2); piles[i] = h; all -= h; } }

    private void WheelStep(CardGame g, float dt) {
        if(Lays[0] == null) for(var i = 0; i < Lays.Length; i++) Lays[i] = new WheelPile(); var pays = g.Stage == CardStage.Pay; var stirs = false;
        // the wheel: turning slowly as long as there's anybody, set off, the ball in it
        if(g.Stage == CardStage.Play && g.Table.Count > 0 && spunRound != g.Round) { spunRound = g.Round; lay = lands; lands = g.Table[0]; wheelFrom = WheelTurn; Spun = fresh ? Wheel.Rests : 0; knocked = fresh ? 99 : 0; Marked = -1; }
        else if(pays && spunRound != g.Round && g.Table.Count > 0) { spunRound = g.Round; lands = g.Table[0]; wheelFrom = WheelTurn; Spun = Wheel.Rests; knocked = 99; }
        if(Spun >= 0) { Spun += dt; WheelTurn = wheelFrom + Wheel.TurnedBy(Spun); Ball = Wheel.BallAt(lands, lay, wheelFrom, Spun); HasBall = true; if(Spun >= Wheel.Thrown && Spun - dt < Wheel.Thrown) Noises.Add((CardNoise.Roll, Wheel.Middle, .8f)); while(knocked < Wheel.Knocks.Length && Spun >= Wheel.Knocks[knocked].At) Noises.Add((CardNoise.Ball, Wheel.Middle + new Vector2(Ball.X, Ball.Y), Wheel.Knocks[knocked++].Loud)); }
        else { if(g.Taken > 0 || g.Hosted) WheelTurn += Wheel.Idle * dt; HasBall = false; }
        WheelRuns = Spun >= Wheel.Thrown && Spun < Wheel.Lands; if(Spun > 90) { Spun = 90; wheelFrom = WheelTurn - Wheel.TurnedBy(90); } if(g.Taken > 0 || g.Hosted || Spun is >= 0 and < 20) stirs = true;
        if(pays) { if(paidRound != g.Round) { paidRound = g.Round; paidFor = 0; Marked = lands; MarkUp = 0; WheelPays(g); } paidFor += dt; } else if(g.Stage == CardStage.Bets && Marked >= 0 && MarkUp >= 1) { Marked = -1; }
        if(Marked >= 0 && MarkUp < 1) MarkUp = MathF.Min(1, MarkUp + dt / .8f);
        // the bets: those that are new go out, what's more is put on top, what's taken back comes back
        if(!pays) for(var i = 0; i < g.Seats.Length; i++) {
            var s = g.Seats[i]; var home = WheelMoney(g, i); var first = i * Wheel.SpotsEach;
            for(var k = 0; k < Wheel.SpotsEach; k++) { var p = Lays[first + k]; if(p.On < 0 || p.Goes) continue; var still = false; foreach(var b in s.Lays) still |= b.On == p.On; if(!still) { p.Go(p.At, home, 0, .30f, true); stirs = true; } }
            foreach(var b in s.Lays) {
                WheelPile? had = null, free = null; for(var k = 0; k < Wheel.SpotsEach; k++) { var p = Lays[first + k]; if(p.On == b.On && !p.Goes) had = p; else if(p.On < 0) free ??= p; }
                if(had != null) { if(had.Shows != b.Much) { had.Shows = b.Much; Noises.Add((CardNoise.Chip, Wheel.Spots[b.On].At, .5f)); stirs = true; } continue; }
                if(free == null) continue; free.On = b.On; free.Shows = b.Much; free.WillAt = -1; var to = Wheel.Spots[b.On].At; if(fresh) { free.At = to; free.For = 9; free.Wait = 0; free.Goes = false; } else free.Go(home, to, .28f, .30f + .25f * Vector2.Distance(home, to), false); stirs = true;
            }
        }
        foreach(var p in Lays) {
            if(p.On < 0) continue; if(p.WillAt >= 0) { p.WillAt -= dt; if(p.WillAt < 0) { p.Shows = p.Will; Noises.Add((CardNoise.Chips, p.At, .45f)); } stirs = true; }
            if(p.Wait > 0) { p.Wait -= dt; stirs = true; continue; } if(p.For >= p.Lasts) continue; p.For = MathF.Min(p.For + dt, p.Lasts); var t = p.For / p.Lasts; p.At = Vector2.Lerp(p.From, p.To, t * t * (3 - 2 * t)); stirs = true;
            if(p.For >= p.Lasts) { if(p.Goes) { p.On = -1; p.Shows = 0; p.Goes = false; } else Noises.Add((CardNoise.Chip, p.To, .55f)); }
        }
        // (one on the other, where there's more than one of them on the same)
        for(var a = 0; a < Lays.Length; a++) { var p = Lays[a]; if(p.On < 0) continue; var z = 0f; for(var b = 0; b < a; b++) if(Lays[b].On == p.On && !Lays[b].Flies && Lays[b].There && Vector2.DistanceSquared(Lays[b].At, p.At) < .0006f) z += ChipsFor(Lays[b].Shows, g.Small) * CardTable.ChipHigh; p.Z += (z - p.Z) * (p.Flies ? 1 : MathF.Min(1, dt * 14)); }
        // what they've left, what the bank has: once what's coming is there
        for(var i = 0; i < 6; i++) { var own = Chips[i]; var there = i < g.Seats.Length && g.Seats[i].There; if(there) (own.At, own.Turn) = (WheelMoney(g, i), CardTable.At(g.Kind, g.Hosted, i).Turn); var holds = there ? g.Seats[i].Money : 0; if(pays && there && paidFor < WheelHome) holds -= g.Seats[i].Won; if(own.Shows != holds) { own.Shows = holds; stirs = true; } (own.For, own.Wait) = (9, 0); Chips[6 + i].Shows = 0; }
        var tray = Chips[Bank]; tray.At = CardTable.WheelTray; if(tray.Shows != g.Bank && !(pays && paidFor < 1.9f)) { tray.Shows = g.Bank; stirs = true; } Chips[Pot].Shows = 0; HasButton = false; Stirs |= stirs;
    }
    internal const float WheelRaked = 1.15f, WheelPaid = 2.5f, WheelHome = 4.0f;               // (seconds from when it's called: what's lost goes; what's won is put to it; that goes home)
    private void WheelPays(CardGame g) {
        var n = 0; for(var i = 0; i < g.Seats.Length; i++) for(var k = 0; k < Wheel.SpotsEach; k++) {
            var p = Lays[i * Wheel.SpotsEach + k]; if(p.On < 0 || p.Goes) continue; var spot = Wheel.Spots[p.On];
            if(!spot.Has(lands)) p.Go(p.At, CardTable.WheelTray, WheelRaked + .025f * (n++ % 12), .55f, true); else { p.Will = p.Shows * (spot.Pays + 1); p.WillAt = WheelPaid; p.Go(p.At, WheelMoney(g, i), WheelHome - .6f, .6f, true); }
        }
    }
}
