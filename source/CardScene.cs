using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

// What lies on a card table and how it gets there: each card on its way out of the deck, turned up, thrown away; the chips pushed out, into the middle, to
// whoever's won them. Goes only by the game as it's told: everybody's screen works out the same from that, a moment apart. The table's axes, metres over its cloth.
internal enum CardNoise : byte { Slide, Flip, Chip, Chips, Knock, Shuffle, Tap, Ball, Roll }

/// <summary>A card on its way over a table.</summary>
internal sealed class CardPaper {
    public int Key, Face = CardRules.Hidden; public Vector3 At, From, To; public float Turn, TurnFrom, TurnTo; public float Up, UpTo, Tilt, TiltTo;   // (Up: 0 lies on its face, 1 on its back; Tilt: its near edge lifted, radians)
    public float Wait, For, Lasts = .3f, Hop; public bool Going, Out; public int Seat;            // (Going: thrown away, gone once it's there; Out: it's left the deck)
}

/// <summary>A pile of chips on its way over a table.</summary>
internal sealed class CardPile {
    public long Shows, Then; public Vector2 At, From, To; public float Wait, For = 9, Lasts = .5f; public float Turn; public bool Flies => For < Lasts || Wait > 0;
    internal void Go(Vector2 from, Vector2 to, float wait, float lasts) => (From, To, At, Wait, For, Lasts) = (from, to, from, wait, 0, lasts);
}

/// <summary>A pile of chips on a roulette table: where it is, where it goes, how much it shows.</summary>
internal sealed class WheelPile {
    public int On = -1; public long Shows, Will; public Vector2 At, From, To; public float Z, Wait, For = 9, Lasts = .4f, WillAt = -1; public bool Goes;   // (Goes: gone once it's there; Will: what it's to show by then)
    public bool There => On >= 0 && Shows > 0; public bool Flies => For < Lasts || Wait > 0;
    internal void Go(Vector2 from, Vector2 to, float wait, float lasts, bool goes) => (From, To, At, Wait, For, Lasts, Goes) = (from, to, from, wait, 0, lasts, goes);
}

/// <summary>What's to be seen on a card table: every card and pile of chips where it is just now, on its way from where it was.</summary>
internal sealed class CardScene {
    internal const int Pot = 12, Bank = 13, Piles = 14;            // (0 to 5: what's theirs; 6 to 11: what they've bet)
    public Dictionary<int, CardPaper> Papers { get; } = new(); public CardPile[] Chips { get; } = new CardPile[Piles]; public List<(CardNoise What, Vector2 At, float Loud)> Noises { get; } = new();
    public List<(Vector2 To, float In, int Seat)> Dealt { get; } = new();                         // (cards just sent off: for the dealer's hand)
    public Vector2 Button { get; private set; } public bool HasButton { get; private set; } public bool Stirs { get; private set; } = true; internal void Anew() => Stirs = true; internal void Settled() => Stirs = false; private int round = -1, no = -1; private bool fresh = true;
    private readonly float[] near = { 1, 1, 1, 1, 1, 1 }; private readonly long[] money = new long[6], bets = new long[6]; private double paidAt;
    internal CardScene() { for(var i = 0; i < Piles; i++) Chips[i] = new CardPile(); }
    private static int Hole(int seat, int hand, int card) => seat * 32 + hand * 16 + card; private const int Board = 400, Theirs = 440;
    private static Vector3 V(Vector2 a, float z = 0) => new(a.X, a.Y, z);

    /// <param name="mine">Your own two, if you've any; peeks: how far each seat's lifted theirs to look.</param>
    internal void Step(CardGame g, int me, int[]? mine, ReadOnlySpan<float> peeks, float dt, double now, float[]? near = null) {
        if(g.Kind == CardKind.Roulette) { Papers.Clear(); WheelStep(g, dt); fresh = false; return; }
        if(near != null && !near.AsSpan().SequenceEqual(this.near)) { near.CopyTo(this.near, 0); foreach(var p in Papers.Values) if(p.Key < Board && g.Kind == CardKind.Poker && !p.Going && p.Seat < g.Seats.Length) { var (at, turn) = CardTable.HoleAt(CardTable.At(g.Kind, g.Hosted, p.Seat), p.Key & 1, this.near[p.Seat]); if(Vector2.Distance(at, new(p.To.X, p.To.Y)) > .002f) Move(p, at, p.To.Z, turn, 0, .3f, 0); } Stirs = true; }
        var jack = g.Kind == CardKind.Blackjack; var from = V(CardTable.DeckOf(g), jack ? .05f : .02f);
        if(g.No != no || fresh) { no = g.No; Changed(g, jack, from, now); fresh = false; }
        // what's known of them by now: yours, and what's been turned up
        foreach(var p in Papers.Values) {
            if(p.Going) continue; var tilt = 0f;
            if(p.Key < Board && !jack) {
                var s = g.Seats[Math.Min(p.Seat, g.Seats.Length - 1)]; var card = p.Key & 1; var c = s.Hands[0].Count > card ? s.Hands[0][card] : CardRules.Hidden;
                if(c >= 0) { p.Face = c; p.UpTo = 1; } else if(p.Seat == me && mine != null) p.Face = mine[card]; tilt = p.UpTo > .5f || p.Seat >= peeks.Length ? 0 : peeks[p.Seat] * .72f;
            } else if(p.Key is >= Theirs and < Theirs + 32 && g.Table.Count > p.Key - Theirs && g.Table[p.Key - Theirs] is >= 0 and var his) { if(p.UpTo < .5f && p.Out) Noises.Add((CardNoise.Flip, new(p.At.X, p.At.Y), .7f)); (p.Face, p.UpTo) = (his, 1); }
            p.TiltTo = tilt;
        }
        var stirs = false; List<int>? gone = null;
        foreach(var p in Papers.Values) {
            if(p.Wait > 0) { p.Wait -= dt; if(p.Wait <= 0) { if(!p.Going) Noises.Add((CardNoise.Slide, new(p.To.X, p.To.Y), .55f)); } stirs = true; continue; }
            p.Out = true;
            if(p.For < p.Lasts) {
                p.For = MathF.Min(p.For + dt, p.Lasts); var t = p.For / p.Lasts; var u = 1 - MathF.Pow(1 - t, 2.4f);   // (thrown: fast, then it slides out)
                p.At = Vector3.Lerp(p.From, p.To, u); p.At.Z += p.Hop * 4 * t * (1 - t); p.Turn = p.TurnFrom + (p.TurnTo - p.TurnFrom) * u; stirs = true; if(p.For >= p.Lasts && p.Going) (gone ??= new()).Add(p.Key);
            }
            if(p.Up != p.UpTo && (p.For >= p.Lasts * .55f || p.Hop > .03f)) { p.Up += Math.Clamp(p.UpTo - p.Up, -dt / .26f, dt / .26f); stirs = true; }
            if(p.Tilt != p.TiltTo) { var d = p.TiltTo - p.Tilt; p.Tilt = MathF.Abs(d) < .002f ? p.TiltTo : p.Tilt + d * (1 - MathF.Exp(-dt * 10)); stirs = true; }
        }
        if(gone != null) foreach(var k in gone) Papers.Remove(k);
        foreach(var c in Chips) {
            if(c.Wait > 0) { c.Wait -= dt; stirs = true; if(c.Wait > 0) continue; if(c.Shows > 0) Noises.Add((CardNoise.Chips, c.From, .5f)); }
            if(c.For >= c.Lasts) continue; c.For = MathF.Min(c.For + dt, c.Lasts); var t = c.For / c.Lasts; c.At = Vector2.Lerp(c.From, c.To, t * t * (3 - 2 * t)); stirs = true;
            if(c.For >= c.Lasts) { Noises.Add((CardNoise.Chips, c.To, .35f)); if(c.Then != 0) { c.Shows = Math.Max(0, c.Then - 1); c.Then = 0; } }
        }
        After(g, jack, now); Stirs |= stirs;
    }
    private void Send(int key, int seat, int face, Vector3 from, float turnFrom, Vector2 to, float z, float turn, float wait, float lasts, float hop, float up, float upTo) {
        if(!Papers.TryGetValue(key, out var p)) { p = new CardPaper { Key = key, Seat = seat }; Papers[key] = p; }
        (p.Face, p.From, p.At, p.To, p.TurnFrom, p.Turn, p.TurnTo, p.Wait, p.For, p.Lasts, p.Hop, p.Up, p.UpTo, p.Going, p.Out) = (face, from, from, V(to, z), turnFrom, turnFrom, turn, Math.Max(wait, .001f), 0, lasts, hop, up, upTo, false, false);
        Dealt.Add((to, wait, seat));
    }
    private static float Near(float a, float to) { while(a - to > MathF.PI) a -= MathF.Tau; while(to - a > MathF.PI) a += MathF.Tau; return a; }
    private void Move(CardPaper p, Vector2 to, float z, float turn, float wait, float lasts, float hop) { (p.From, p.To, p.TurnFrom, p.TurnTo, p.Wait, p.For, p.Lasts, p.Hop) = (p.At, V(to, z), p.Turn, Near(turn, p.Turn), wait, 0, lasts, hop); }
    private void Away(CardPaper p, Vector2 to, float wait) { if(p.Going) return; Move(p, to, .003f, p.Turn + .9f + .3f * (p.Key % 3), wait, .42f, .012f); p.Going = true; p.UpTo = p.Up > .5f && p.Face >= 0 ? 0 : p.UpTo; }

    private void Changed(CardGame g, bool jack, Vector3 from, double now) {
        var muck = CardTable.MuckOf(g); var n = g.Seats.Length;
        if(g.Round != round) { var k = 0; foreach(var p in Papers.Values) Away(p, muck, .03f * k++); if(!fresh && g.Kind == CardKind.Poker && g.Round > 0) Noises.Add((CardNoise.Shuffle, CardTable.DeckOf(g), .5f)); round = g.Round; }
        // (thrown away already: another of the same name comes)
        void Free(int key) { if(Papers.TryGetValue(key, out var p) && p.Going) { Papers.Remove(key); var to = 900; while(Papers.ContainsKey(to)) to++; p.Key = to; Papers[to] = p; } }
        var ends = g.Stage is CardStage.Open or CardStage.Shuffle or CardStage.Bets;
        if(ends) { var k = 0; foreach(var p in Papers.Values) Away(p, muck, .02f * k++); }
        else if(jack) {
            var many = 0; foreach(var s in g.Seats) if(s.In) many++; var deals = g.Stage == CardStage.Deal; var order = 0; var late = 0;
            for(var i = 0; i < n; i++) {
                var s = g.Seats[i]; if(!s.In) { foreach(var p in Papers.Values) if(p.Seat == i) Away(p, muck, 0); continue; } var place = CardTable.At(g.Kind, true, i); var split = s.Hands[1].Count > 0;
                for(var h = 0; h < 2; h++) for(var c = 0; c < s.Hands[h].Count; c++) {
                    var key = Hole(i, h, c); var (at, turn) = CardTable.JackAt(place, h, c, split); Free(key); var z = .0005f + .0009f * c;
                    if(!Papers.TryGetValue(key, out var p)) {
                        // (split: the second one goes over, it isn't dealt again)
                        if(h == 1 && c == 0 && Papers.TryGetValue(Hole(i, 0, 1), out var over) && over.Face == s.Hands[1][0]) { Papers.Remove(over.Key); over.Key = key; Papers[key] = over; Move(over, at, z, turn, 0, .35f, .01f); if(s.Hands[0].Count > 1) { var (a0, t0) = CardTable.JackAt(place, 0, 1, true); Send(Hole(i, 0, 1), i, s.Hands[0][1], from, .6f, a0, .0014f, t0, .5f, .30f, .035f, 0, 1); } continue; }
                        Send(key, i, s.Hands[h][c], from, .6f, at, z, turn, fresh ? 0 : deals ? .25f + (c * (many + 1) + order) * CardTable.DealEvery(g) : .15f + .22f * late++, .30f, .035f, 0, 1);
                    } else if(Vector2.Distance(new(p.To.X, p.To.Y), at) > .004f) Move(p, at, z, turn, 0, .3f, .006f);
                }
                order++;
            }
            for(var c = 0; c < g.Table.Count; c++) { var key = Theirs + c; Free(key); if(Papers.ContainsKey(key)) continue; var (at, turn) = CardTable.DealersAt(c); Send(key, -1, g.Table[c], from, .6f, at, .0005f + .0009f * Math.Max(0, c - 1), turn, fresh ? 0 : deals ? .25f + (c * (many + 1) + many) * CardTable.DealEvery(g) : .12f, .30f, .035f, 0, g.Table[c] >= 0 ? 1 : 0); }
        } else {
            var deals = g.Stage == CardStage.Deal; var many = 0; foreach(var s in g.Seats) if(s.In) many++; var first = g.SmallBlind; var order = 0;
            for(var q = 0; q < n; q++) {
                var i = ((first < 0 ? 0 : first) + q) % n; var s = g.Seats[i]; if(!s.In) { for(var c = 0; c < 2; c++) if(Papers.TryGetValue(Hole(i, 0, c), out var left)) Away(left, muck, 0); continue; } var place = CardTable.At(g.Kind, g.Hosted, i);
                for(var c = 0; c < 2; c++) {
                    var key = Hole(i, 0, c); Free(key); var there = Papers.TryGetValue(key, out var p);
                    if(s.Folded) { if(there) Away(p!, muck, .22f + .05f * c); continue; }
                    if(there) continue; var (at, turn) = CardTable.HoleAt(place, c, near[i]); Send(key, i, CardRules.Hidden, from, .4f, at, .0005f + .0010f * c, turn, fresh ? 0 : deals ? .25f + (c * many + order) * CardTable.DealEvery(g) : 0, .34f, .012f, 0, 0);
                }
                order++;
            }
            var late = 0; for(var c = 0; c < g.Table.Count; c++) { var key = Board + c; Free(key); if(Papers.ContainsKey(key)) continue; var (at, turn) = CardTable.BoardAt(c); Send(key, -1, g.Table[c], from, 0, at, .0005f, turn, fresh ? 0 : .15f + .30f * late++, .36f, .045f, 0, 1); }
        }
        // the button
        if(!jack && g.Button >= 0 && g.Button < n) { var at = CardTable.ButtonAt(CardTable.At(g.Kind, g.Hosted, g.Button)); if(!HasButton) (Button, HasButton) = (at, true); } else HasButton = false;
    }

    /// <summary>The chips, going by what's changed about whose they are.</summary>
    private void After(CardGame g, bool jack, double now) {
        var pay = g.Stage == CardStage.Pay; var potAt = CardTable.PotAt; var mid = jack ? 0 : pay ? 0 : g.InMiddle;
        for(var i = 0; i < 6; i++) {
            var there = i < g.Seats.Length && g.Seats[i].There; var s = there ? g.Seats[i] : null; var place = CardTable.At(g.Kind, g.Hosted, Math.Min(i, g.Seats.Length - 1)); var own = Chips[i]; var out_ = Chips[6 + i]; var home = CardTable.MoneyAt(place, g.Kind, near[i]); var spot = CardTable.BetAt(place, g.Kind, near[i]);
            var bet = s == null ? 0 : jack ? s.Bets[0] + s.Bets[1] : s.Bet; var holds = s?.Money ?? 0; own.Turn = out_.Turn = place.Turn; if(own.For >= own.Lasts && own.Wait <= 0) own.At = home;
            if(bet > bets[i]) {
                // (out from theirs: once the hand's behind it)
                if(bets[i] == 0) { out_.Shows = bet; out_.Then = 0; out_.Go(home, spot, .30f, .42f); } else { out_.Shows = bet; out_.At = spot; out_.For = out_.Lasts; Noises.Add((CardNoise.Chip, spot, .5f)); }
                own.Shows = holds; Stirs = true;
            } else if(bet < bets[i]) {
                if(s is { Won: > 0 } && (pay || jack)) { out_.Shows = s.Won; out_.Then = 1; out_.Go(jack ? spot : potAt, home, jack ? 1.3f : 1.1f, .8f); own.Shows = Math.Max(0, holds - s.Won); }
                else if(jack && s != null && g.Stage == CardStage.Bets) { out_.Then = 1; out_.Go(spot, home, 0, .35f); }
                else if(jack) { out_.Then = 1; out_.Go(spot, CardTable.TrayAt, .7f, .6f); }
                else { out_.Shows = bets[i] - (holds > money[i] ? holds - money[i] : 0); out_.Then = 1; if(out_.Shows > 0) out_.Go(spot, potAt, .10f + .04f * i, .5f); own.Shows = holds; }   // (what nobody went along with: back where it was)
                Stirs = true;
            } else if(pay && !jack && s is { Won: > 0 } && was2 != CardStage.Pay) { out_.Shows = s.Won; out_.Then = 1; out_.Go(potAt, home, 1.1f, .8f); own.Shows = Math.Max(0, holds - s.Won); Stirs = true; }
            else if(own.Shows != holds && !out_.Flies) { own.Shows = holds; Stirs = true; }
            (bets[i], money[i]) = (bet, holds);
        }
        // the middle: more of it once what's come has got there
        var pot = Chips[Pot]; pot.At = potAt; var coming = false; for(var i = 6; i < 12; i++) coming |= Chips[i].Flies && Chips[i].To == potAt; if(!coming && (pot.Shows != mid) && !(pay && was2 != CardStage.Pay)) { pot.Shows = mid; Stirs = true; } if(pay) { var held = false; for(var i = 6; i < 12; i++) held |= Chips[i].Wait > 0; if(!held && pot.Shows != 0) { pot.Shows = 0; Stirs = true; } }
        var tray = Chips[Bank]; tray.At = CardTable.TrayAt; var has = jack ? g.Bank : 0; if(tray.Shows != has && !(pay && now - paidAt < 1.4)) { tray.Shows = has; Stirs = true; } if(pay && was2 != CardStage.Pay) paidAt = now;
        if(HasButton && g.Button >= 0 && g.Button < g.Seats.Length) { var to = CardTable.ButtonAt(CardTable.At(g.Kind, g.Hosted, g.Button)); if(Vector2.DistanceSquared(Button, to) > 1e-7f) { Button = Vector2.Lerp(Button, to, .10f); Stirs = true; } }
        was2 = g.Stage;
    }
    private CardStage was2 = CardStage.Pay;

    // ---- roulette: everybody's chips on their way out to what they bet on, raked in or paid, the wheel, the ball, what's put on the number that came. Goes only by the game as it's told, as the cards do

    internal const int WheelSeats = 5;
    public WheelPile[] Lays { get; } = new WheelPile[WheelSeats * Wheel.SpotsEach]; public float WheelTurn { get; private set; } public Vector3 Ball { get; private set; } public bool HasBall { get; private set; } public int Marked { get; private set; } = -1; public float MarkUp { get; private set; } private bool WheelRuns;
    /// <summary>How long ago it was set off. Below 0: it isn't running.</summary>
    public float Spun { get; private set; } = -1; private float wheelFrom; private int lands = -1, lay = -1, spunRound = -1, paidRound = -1, knocked; private float paidFor;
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
