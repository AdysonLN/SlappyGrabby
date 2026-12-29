using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

// A card table's measures, at its own axes: x along it, y across, its middle at 0; the dealer sits (or stands) at -y. Poker's long with round ends, blackjack's
// a half moon, higher: whoever plays that sits on something tall. How high somebody's seat is goes by themselves: their elbows come to the table's top.
internal static class CardTable {
    internal const float Long = 2.16f, Wide = 1.16f, High = .760f;                 // (poker's)
    internal const float JackWide = 1.92f, JackFlat = -.46f, JackArc = -.34f, JackDeep = .90f, JackHigh = .900f;   // (blackjack's: its straight side, where its round one begins, how deep that is)
    internal const float Rail = .105f, RailUp = .014f, Thick = .085f;              // (the soft edge round it: how wide, how much over the cloth; the top)
    internal const float CardLong = .098f, CardWide = .070f, CardThick = .0008f, Chip = .0215f, ChipHigh = .0036f, ChipGap = .0455f; internal const int ChipMost = 20;
    internal const float Out = .255f;                                              // (a chair's middle, from the edge)
    internal static float HighOf(CardKind kind) => kind == CardKind.Blackjack ? JackHigh : High;

    /// <summary>A place at it: where its edge is, which way's away from it.</summary>
    internal readonly record struct Place(Vector2 Edge, Vector2 Away) {
        public Vector2 Ahead => -Away; public Vector2 Right => new(-Away.Y, Away.X);
        /// <summary>From there: so far to their right, so far in from the soft edge.</summary>
        public Vector2 On(float right, float ahead) => Edge + Right * right - Away * (Rail + ahead);
        /// <summary>...as far in as whoever sits there gets with their arms (near: 1, a grown one's).</summary>
        public Vector2 In(float right, float ahead, float near) => On(right * (.55f + .45f * near), ahead * (.42f + .58f * near));
        public Vector2 Seat => Edge + Away * Out;
        /// <summary>What's turned so lies straight before them (radians, the table's axes: 0 for whoever sits at -y).</summary>
        public float Turn => MathF.Atan2(Away.X, -Away.Y);
    }
    private static Place Round(float x, float degrees) { var (s, c) = MathF.SinCos(degrees * MathF.PI / 180); return new(new(MathF.Sign(x) * (Long - Wide) / 2 + Wide / 2 * c, Wide / 2 * s), new(c, s)); }
    private static Place Side(float x, float y) => new(new(x, y * Wide / 2), new(0, y));
    private static Place Moon(float degrees) { var (s, c) = MathF.SinCos(degrees * MathF.PI / 180); var n = Vector2.Normalize(new(c / (JackWide / 2), s / JackDeep)); return new(new(JackWide / 2 * c, JackArc + JackDeep * s), n); }
    // (clockwise, as it's dealt: from the dealer's left)
    private static readonly Place[] auto = { Side(-.45f, -1), Round(-1, 180), Side(-.45f, 1), Side(.45f, 1), Round(1, 0), Side(.45f, -1) };
    private static readonly Place[] dealt = { Round(-1, 180), Round(-1, 108), Side(0, 1), Round(1, 72), Round(1, 0) };
    private static readonly Place[] jack = { Moon(163), Moon(127), Moon(90), Moon(53), Moon(17) };
    internal static readonly Place Dealer = Side(0, -1), JackDealer = new(new(0, JackFlat), new(0, -1));
    // (roulette's: whoever deals by the wheel, with their back to nobody; three along the field, one at its end, one beside the dealer)
    private static readonly Place[] wheel = { new(new(-.80f, -Wheel.Wide / 2), new(0, -1)), new(new(-Wheel.Long / 2, 0), new(-1, 0)), new(new(-.82f, Wheel.Wide / 2), new(0, 1)), new(new(-.27f, Wheel.Wide / 2), new(0, 1)), new(new(.28f, Wheel.Wide / 2), new(0, 1)) };
    internal static readonly Place WheelDealer = new(new(.30f, -Wheel.Wide / 2), new(0, -1)); internal static readonly Vector2 WheelTray = new(.10f, -.395f);
    private static readonly Place[] board = { new(new(0, -.37f), new(0, -1)), new(new(0, .37f), new(0, 1)) }, boardFloor = { new(new(0, -.31f), new(0, -1)), new(new(0, .31f), new(0, 1)) };   // (a chess board: at its table; on the floor)
    internal static Place[] Places(CardKind kind, bool hosted) => kind == CardKind.Board ? hosted ? boardFloor : board : kind == CardKind.Roulette ? wheel : kind == CardKind.Blackjack ? jack : hosted ? dealt : auto;
    internal static Place At(CardKind kind, bool hosted, int seat) => seat < 0 ? kind == CardKind.Blackjack ? JackDealer : kind == CardKind.Roulette ? WheelDealer : Dealer : Places(kind, hosted)[Math.Clamp(seat, 0, Places(kind, hosted).Length - 1)];

    /// <summary>A pile that would stand on the soft edge: in on the cloth, straight ahead from who it's before.</summary>
    internal static Vector2 OnCloth(CardKind kind, Vector2 at, Vector2 ahead) { for(var i = 0; i < 24 && Off(kind, at) > -(Rail + Chip + .003f); i++) at += ahead * .005f; return at; }
    /// <summary>How far outside of it that is (below 0: over it).</summary>
    internal static float Off(CardKind kind, Vector2 at) {
        if(kind == CardKind.Poker) { var x = MathF.Max(MathF.Abs(at.X) - (Long - Wide) / 2, 0); return new Vector2(x, at.Y).Length() - Wide / 2; }
        if(kind == CardKind.Board) { var o = Vector2.Abs(at) - new Vector2(.45f, .37f); return Vector2.Max(o, Vector2.Zero).Length() + MathF.Min(MathF.Max(o.X, o.Y), 0); }
        if(kind == CardKind.Roulette) { const float round = .17f; var q = Vector2.Abs(at) - new Vector2(Wheel.Long / 2 - round, Wheel.Wide / 2 - round); return Vector2.Max(q, Vector2.Zero).Length() + MathF.Min(MathF.Max(q.X, q.Y), 0) - round; }
        if(at.Y < JackArc) return MathF.Max(JackFlat - at.Y, MathF.Abs(at.X) - JackWide / 2);
        var on = new Vector2(at.X / (JackWide / 2), (at.Y - JackArc) / JackDeep); var far = on.Length(); return far < 1e-4f ? -JackDeep : at.Length() * 0 + (far - 1) * (at - new Vector2(0, JackArc)).Length() / far;
    }

    // ---- what lies where

    /// <summary>Their two cards; at blackjack a hand's, one over the other.</summary>
    internal static (Vector2 At, float Turn) HoleAt(in Place p, int card, float near = 1) => (p.On(card == 0 ? -.027f : .027f, MathF.Max(.058f, .118f * (.42f + .58f * near)) + (card == 0 ? 0 : .004f)), p.Turn + (card == 0 ? .10f : -.06f));
    internal static (Vector2 At, float Turn) JackAt(in Place p, int hand, int card, bool split) => (p.On((split ? hand == 0 ? .075f : -.095f : -.012f) + (card - 1) * .024f, .245f + card * .020f), p.Turn);
    internal static (Vector2 At, float Turn) DealersAt(int card) => (new(card == 0 ? -.040f : card == 1 ? .040f : .040f + (card - 1) * .062f, JackFlat + Rail + .175f), 0);
    internal static (Vector2 At, float Turn) BoardAt(int card) => (new((card - 2) * .080f + .010f, .022f), 0);
    internal static readonly Vector2 PotAt = new(-.33f, .022f), DeckAt = new(.36f, .022f), MuckAt = new(.36f, -.10f), ShoeAt = new(-.44f, JackFlat + Rail + .10f), JackMuck = new(.46f, JackFlat + Rail + .10f), TrayAt = new(0, JackFlat + Rail + .040f);
    /// <summary>From one card to the next as they're dealt, seconds: as fast as hands do it, where hands do.</summary>
    internal static float DealEvery(CardGame g) => g.Kind == CardKind.Blackjack ? .30f : g.Hosted ? .21f : .14f;
    /// <summary>The pack and what's been thrown away: in the middle where nobody deals, else before whoever does.</summary>
    internal static Vector2 DeckOf(CardGame g) => g.Kind == CardKind.Blackjack ? ShoeAt : g.Hosted ? Dealer.On(.215f, .120f) : DeckAt;
    internal static Vector2 MuckOf(CardGame g) => g.Kind == CardKind.Blackjack ? JackMuck : g.Hosted ? Dealer.On(-.235f, .130f) : MuckAt;
    internal static Vector2 MoneyAt(in Place p, CardKind kind, float near = 1) => kind == CardKind.Roulette ? p.On(.06f, .050f) : kind == CardKind.Blackjack ? p.On(.02f, .045f) : p.In(.225f, .085f, near);
    internal static Vector2 BetAt(in Place p, CardKind kind, float near = 1) => kind == CardKind.Blackjack ? p.On(.01f, .142f) : p.In(-.01f, .262f, .5f + .5f * near);
    /// <summary>The dealer's button, by their cards; a drink, out of the way.</summary>
    internal static Vector2 ButtonAt(in Place p) => p.On(-.120f, .215f);
    internal static Vector2 DrinkAt(in Place p) => p.On(-.235f, .060f);

    // ---- how high somebody sits

    /// <summary>Somebody's own measures, metres as they're drawn: how high their hips stand; their elbow, their eyes, over those; their legs; how broad they are; an arm.</summary>
    /// <param name="Flesh">How far down what they sit on is from their hip joints, as they're drawn (Customize+, a bigger body): 0, not known yet. Wide: how far out it goes to either side.</param>
    internal readonly record struct Body(float Hips, float Elbow, float Eyes, float Thigh, float Shin, float Broad, float Arm, float Flesh = 0, float Wide = 0) {
        public float Tall => Hips + Eyes * 1.13f; public float Usually => .088f * Hips; public float Sinks => Flesh > 0 ? Flesh : Usually;   // (the hip joints over what they sit on)
        internal static readonly Body Usual = new(.94f, .165f, .66f, .43f, .47f, .36f, .53f);
        internal Body Times(float k) => new(Hips * k, Elbow * k, Eyes * k, Thigh * k, Shin * k, Broad * k, Arm * k, Flesh * k, Wide * k);
    }
    /// <summary>So far in from the soft edge's outer side, for a hand that lies on it: as far as it's a hand's, however big the table is. ahead: from the soft edge's inner side, at one of the usual size.</summary>
    internal static float OnEdge(float ahead, float size) => (Rail + ahead) / size - Rail;
    /// <summary>As near to there as they get, bent over for it, from their place at a table of that size: a hand that's told further than that hangs in the air.</summary>
    internal static Vector2 Reached(in Place p, Vector2 at, float side, in Body b, float size) {
        var from = p.On(side * .18f * b.Hips, OnEdge(-.20f, size)); var way = at - from; var most = .06f / size + .72f * b.Arm + .21f * b.Hips; var far = way.Length(); return far > most ? from + way * (most / far) : at;
    }
    internal enum How { Stool, Cushion, Stands, Own, TooTall, TooSmall }   // (Own: sat, or standing, as they were)
    /// <param name="Seat">How high it is, what they sit on (or stand on).</param>
    /// <param name="Foot">Where their feet are: the bar of a tall one. 0: the floor.</param>
    /// <param name="Broad">How much wider than usual it's made for them.</param>
    /// <param name="Out">How far their middle is from the table's edge; Near: how far in they reach, a grown one's arms being 1.</param>
    internal readonly record struct Fit(How How, float Seat, float Foot, float Broad, float Out, float Near) { public bool Sits => How <= How.Own; }
    internal const float Least = 1, Most = 2;                                       // (how big one may be: as they're made, or twice that)
    internal const float SeatLeast = .13f, SeatWide = .195f, StoolLeast = .24f, StoolMost = .80f, StepMost = .72f, Tallest = 4.0f, DealsTallest = 3.0f, Smallest = .42f;

    /// <summary>...at a table of that size: all of it in the table's own metres again.</summary>
    internal static Fit FitAt(float size, in Body b, CardKind kind, bool stands, float over = 0) => FitOf(b.Times(1 / size), kind, stands, over, size);
    internal static Fit FitOf(in Body b, CardKind kind, bool stands, float over = 0, float size = 1) {
        var high = over > 0 || kind == CardKind.Board ? MathF.Max(over, 0) : HighOf(kind); var broad = Math.Clamp(MathF.Max(b.Broad / Body.Usual.Broad, b.Wide / SeatWide), .62f, 1.75f); var near = Math.Clamp((b.Arm - .10f) / .38f, .30f, 1); var out_ = Math.Clamp(.09f / size + .176f * b.Hips, .15f / size, .46f);
        if(b.Tall < Smallest / MathF.Sqrt(size)) return new(How.TooSmall, 0, 0, broad, out_, near); if(b.Tall > (stands ? DealsTallest : Tallest)) return new(How.TooTall, 0, 0, broad, out_, near);
        // (standing: the elbows a hand over it)
        if(stands) return new(How.Stands, Math.Clamp(high + .10f * b.Hips - (b.Hips + b.Elbow), 0, StepMost), 0, broad, .12f / size + .10f * b.Hips, near);
        // (the elbows to the top of it; with long legs higher than that, as far as they go under it)
        // (their hips as high as that has them, whatever they sit on: more of that, and it's the seat that's lower)
        float hips = Math.Min(MathF.Max(high - .045f * b.Hips - b.Elbow, .66f * b.Shin), high - Thick - .068f * b.Hips), usual = Math.Min(hips - b.Usually, StoolMost), seat = Math.Clamp(hips - b.Sinks, SeatLeast, StoolMost);
        // (no way to fold those under a chair: on the floor)
        if(usual < StoolLeast || usual + b.Usually < .56f * b.Shin) return new(How.Cushion, Math.Clamp(high - .045f * b.Hips - b.Elbow - b.Usually, .07f, .15f), 0, broad, out_, near);
        var foot = seat + b.Sinks - b.Shin; return new(How.Stool, seat, foot > .055f ? foot : 0, broad, out_, near);
    }

    /// <summary>From there to there, round the table and not through it: straight, or by the next corner on the way.</summary>
    internal static Vector2 Way(CardKind kind, Vector2 from, Vector2 to, float clear) => Way(kind, from, to, clear, 0, out _);
    /// <summary>notBy: not round that way (1 or 11: there's something there). by: which way round it goes.</summary>
    internal static Vector2 Way(CardKind kind, Vector2 from, Vector2 to, float clear, int notBy, out int by) {
        by = 0;
        // (eight corners round it, a step outside)
        Span<Vector2> c = stackalloc Vector2[12]; for(var i = 0; i < 12; i++) { var (s, k) = MathF.SinCos(i * MathF.Tau / 12 + .26f); var way = new Vector2(k, s); var t = 0f; for(var n = 0; n < 40 && Off(kind, way * t) < clear + Out; n++) t += .05f; c[i] = way * t; }
        bool Through(Vector2 a, Vector2 b) { for(var i = 1; i < 14; i++) if(Off(kind, Vector2.Lerp(a, b, i / 14f)) < clear * .55f && Off(kind, Vector2.Lerp(a, b, i / 14f)) < MathF.Min(Off(kind, a), Off(kind, b)) - .02f) return true; return false; }
        if(!Through(from, to)) return to; var best = to; var least = float.MaxValue;
        for(var i = 0; i < 12; i++) {
            if(Through(from, c[i]) || Vector2.Distance(from, c[i]) < .14f) continue; var far = Vector2.Distance(from, c[i]); var k = i;
            // (on from that one, either way round, till it's straight there)
            foreach(var step in new[] { 1, 11 }) { if(step == notBy) continue; var sum = far; k = i; for(var n = 0; n < 7 && Through(c[k], to); n++) { var next = (k + step) % 12; sum += Vector2.Distance(c[k], c[next]); k = next; } sum += Vector2.Distance(c[k], to); if(sum < least) (least, best, by) = (sum, c[i], step); }
        }
        return best;
    }
}
