using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>The bones of the card tables' models, and where each goes for what's on the table.</summary>
internal static class CardModel {
    // (the model's own bones, by their number: j_leash_01 is the poker table, _02 blackjack's; _00 has nothing on it)
    internal const int CardBones = 176, CardPokerBone = 1, CardJackBone = 2, CardFaces0 = 3, CardBacks0 = 55, CardBacks = 16, CardDeck = 71, CardShoeBone = 72, CardButtonBone = 73, CardChips0 = 74, CardChairs0 = 144, CardStepBone = 174, CardWords = 175;
    internal static readonly Part CardHidden = Part.Identity with { Scale = new(.0001f) };
    internal static Vector3 CardFaceRest(int i) => new((i % 13 - 6) * .080f, (i / 13 - 1.5f) * .110f, 1.30f);
    internal static Vector3 CardBackRest(int i) => new((i - 7.5f) * .080f, .33f, 1.30f);
    internal static Vector3 CardChipRest(int group, int colour) => new((group % 7 - 3) * .30f + (colour - 2) * .050f, .50f + group / 7 * .07f, 1.20f);
    internal static readonly Vector3 CardDeckRest = new(-.30f, -.36f, 1.30f), CardShoeRest = new(.20f, -.50f, 1.30f), CardButtonRest = new(0, -.33f, 1.30f), CardStepRest = new(0, 1.40f, .10f), CardWordsRest = new(0, 0, CardTable.JackHigh);
    internal static Vector3 CardChairRest(int seat) => new((seat - 2.5f) * .55f, -1.20f, 0); internal static Vector3 CardCushionRest(int seat) => new((seat - 2.5f) * .55f, -1.80f, .08f);

    internal static Quaternion CardSpin(float by) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, by);
    /// <summary>A stool (or a cushion) for whoever sits there: its five pieces, as tall as they need it.</summary>
    internal static void CardStool(Part[] parts, int b, Vector3 rest, Vector3 cushion, in CardTable.Place place, in CardTable.Fit fit) {
        var turn = CardSpin(place.Turn); var on = place.Edge + place.Away * fit.Out; var wide = fit.Broad; if(fit.How == CardTable.How.Cushion) { parts[b + 4] = Part.Map(cushion, new(on.X, on.Y, fit.Seat), turn, new(wide, wide, fit.Seat / .08f)); return; }
        parts[b] = Part.Map(rest + new Vector3(0, 0, .50f), new(on.X, on.Y, fit.Seat), turn, new(wide, wide, 1)); parts[b + 1] = Part.Map(rest, new(on.X, on.Y, 0), turn, new(1, 1, (fit.Seat - .05f) / .45f)); parts[b + 2] = Part.Map(rest, new(on.X, on.Y, 0), turn, new(MathF.Max(1, wide * .9f), MathF.Max(1, wide * .9f), 1));
        if(fit.Foot > 0) parts[b + 3] = Part.Map(rest + new Vector3(0, 0, .20f), new(on.X, on.Y, fit.Foot - .012f), turn, new(MathF.Min(wide, 1.1f), MathF.Min(wide, 1.1f), 1));
    }

    /// <summary>A card table's: the cards, the chips, what they sit on.</summary>
    internal static void Cards(Part[] parts, CardScene scene, CardGame? g, CardKind kind, bool hosted, int seats, CardTable.Fit[] fits) {
        var jack = kind == CardKind.Blackjack; var high = CardTable.HighOf(kind); Array.Fill(parts, CardHidden);
        parts[0] = Part.Identity; parts[CardPokerBone] = jack ? CardHidden : Part.Identity; parts[CardJackBone] = jack ? Part.Identity : CardHidden; parts[CardWords] = jack ? Part.Identity : CardHidden;
        Vector3 Up(Vector2 on, float z) => new(on.X, on.Y, high + z);
        // the cards: whoever's face is known here has its own; the rest are blank
        var back = 0;
        foreach(var c in scene.Papers.Values) {
            if(!c.Out && c.Wait > 0) continue; int bone; Vector3 rest; if(c.Face >= 0) (bone, rest) = (CardFaces0 + c.Face, CardFaceRest(c.Face)); else { if(back >= CardBacks) continue; (bone, rest) = (CardBacks0 + back, CardBackRest(back)); back++; }
            // (turned over along its length; lifted by its near edge, to be looked at: about its far one)
            var over = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * (1 - c.Up)); var turn = CardSpin(c.Turn); var to = c.At + new Vector3(0, 0, CardTable.CardThick * .5f + CardTable.CardWide * .5f * MathF.Sin(MathF.PI * c.Up));
            if(c.Tilt > .001f) { var (s, k) = MathF.SinCos(c.Tilt); var half = CardTable.CardLong / 2; to += Vector3.Transform(new Vector3(0, half - half * k, half * s), turn); turn = Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -c.Tilt)); }
            parts[bone] = Part.Map(rest, to with { Z = to.Z + high }, Quaternion.Normalize(turn * over), Vector3.One);
        }
        if(jack) parts[CardShoeBone] = Part.Map(CardShoeRest, Up(CardTable.ShoeAt, 0), CardSpin(-.35f), Vector3.One); else parts[CardDeck] = Part.Map(CardDeckRest, Up(g == null ? CardTable.DeckAt : CardTable.DeckOf(g), 0), CardSpin(g is { Hosted: true } ? -.25f : 0), Vector3.One);
        if(scene.HasButton) parts[CardButtonBone] = Part.Map(CardButtonRest, Up(scene.Button, 0), Quaternion.Identity, Vector3.One);
        // the chips: each pile sunk into the table but for as many as there are of it
        if(g != null) {
            Span<int> many = stackalloc int[5]; var small = g.Small;
            for(var n = 0; n < CardScene.Piles; n++) {
                var pile = scene.Chips[n]; if(pile.Shows <= 0) continue; CardRules.Piles(pile.Shows, small, many, CardTable.ChipMost, n < 6 || n == CardScene.Bank); var turn = CardSpin(pile.Turn); var kinds = 0; foreach(var m in many) if(m > 0) kinds++; var at = 0; var wide = CardTable.ChipGap; var ahead = n < 6 && !pile.Flies && n < CardTable.Places(kind, g.Hosted).Length ? CardTable.At(kind, g.Hosted, n).Ahead : default;
                for(var c = 4; c >= 0; c--) { if(many[c] == 0) continue; var off = Vector3.Transform(new Vector3((at - (kinds - 1) / 2f) * wide, kinds > 3 && at % 2 == 1 ? -.030f : 0, 0), turn); at++; parts[CardChips0 + n * 5 + c] = Part.Map(CardChipRest(n, c), Up(ahead == default ? pile.At + new Vector2(off.X, off.Y) : CardTable.OnCloth(kind, pile.At + new Vector2(off.X, off.Y), ahead), many[c] * CardTable.ChipHigh), turn, Vector3.One); }
            }
        }
        // what they sit on, as tall as each of them needs it
        for(var i = 0; i < 6; i++) { var deals = i == 5 && hosted; if(i >= seats && !deals || deals && jack) continue; CardStool(parts, CardChairs0 + i * 5, CardChairRest(i), CardCushionRest(i), CardTable.At(kind, hosted, deals ? -1 : i), fits[i]); }
        if(jack && fits[5].Seat > .02f) { var place = CardTable.JackDealer; var on = place.Edge + place.Away * (fits[5].Out + .06f); parts[CardStepBone] = Part.Map(CardStepRest, new(on.X, on.Y, fits[5].Seat), Quaternion.Identity, new(fits[5].Broad, 1, fits[5].Seat / .10f)); }
    }

    // ---- the model: where each of its bones is as it's made (roulette.py)
    internal const int WheelBones = 115, WheelTable = 1, WheelRotor = 2, WheelBall = 3, WheelMark = 4, WheelMoney0 = 5, WheelBank0 = 25, WheelLays0 = 29, WheelChairs0 = 89, WheelStep = 114;
    internal static Vector3 WheelChip(int bone) => new(((bone - 5) % 14 - 6.5f) * .055f, .62f + (bone - 5) / 14 * .055f, 1.20f);
    internal static readonly Vector3 WheelBallRest = new(-.20f, -.85f, 1.30f), WheelMarkRest = new(.10f, -.85f, 1.30f), WheelStepRest = new(0, 1.55f, .10f);

    /// <summary>A roulette table's: the wheel, the ball, everybody's chips, what they sit on.</summary>
    internal static void Roulette(Part[] parts, CardScene scene, CardGame? g, bool dealer, CardTable.Fit[] fits) {
        const float high = CardTable.High; Array.Fill(parts, CardHidden); parts[0] = parts[WheelTable] = Part.Identity;
        var middle = new Vector3(Wheel.Middle.X, Wheel.Middle.Y, 0); parts[WheelRotor] = Part.Map(middle, middle, CardSpin(scene.WheelTurn), Vector3.One);
        if(scene.HasBall) { var roll = Quaternion.CreateFromYawPitchRoll(scene.Ball.X * 60, scene.Ball.Y * 60, 0); parts[WheelBall] = Part.Map(WheelBallRest, middle + scene.Ball + new Vector3(0, 0, high), roll, Vector3.One); }
        if(g != null) {
            Span<int> piles = stackalloc int[4]; int first;
            for(var i = 0; i <= g.Seats.Length; i++) {
                var bank = i == g.Seats.Length; var pile = scene.Chips[bank ? CardScene.Bank : i]; if(pile.Shows <= 0) continue; CardScene.MoneyPiles(pile.Shows, bank ? g.Small * 4 : g.Small, piles); var turn = CardSpin(bank ? 0 : pile.Turn); first = bank ? WheelBank0 : WheelMoney0 + i * 4;
                for(var k = 0; k < 4; k++) if(piles[k] > 0) { var off = Vector3.Transform(new Vector3((k - 1.5f) * CardTable.ChipGap, 0, 0), turn); parts[first + k] = Part.Map(WheelChip(first + k), new(pile.At.X + off.X, pile.At.Y + off.Y, high + piles[k] * CardTable.ChipHigh), turn, Vector3.One); }
            }
            Vector2 mark = default; var top = 0f; if(scene.Marked >= 0) mark = Wheel.At(scene.Marked);
            for(var i = 0; i < scene.Lays.Length && scene.Lays[i] != null; i++) { var p = scene.Lays[i]; if(!p.There || p.Wait > 0 && p.From != p.At) continue; var tall = CardScene.ChipsFor(p.Shows, g.Small) * CardTable.ChipHigh; parts[WheelLays0 + i] = Part.Map(WheelChip(WheelLays0 + i), new(p.At.X, p.At.Y, high + p.Z + tall), CardSpin(i * 1.7f), Vector3.One); if(p.On == scene.Marked && !p.Flies) top = MathF.Max(top, p.Z + tall); }
            if(scene.Marked >= 0) { var down = SmoothStep(MathF.Min(1, scene.MarkUp)); parts[WheelMark] = Part.Map(WheelMarkRest, new(mark.X, mark.Y, high + top + .001f + .09f * (1 - down)), Quaternion.Identity, new(MathF.Min(1, .05f + 3 * scene.MarkUp))); }
        }
        for(var i = 0; i < CardScene.WheelSeats; i++) CardStool(parts, WheelChairs0 + i * 5, new((i - 2) * .60f, -1.45f, 0), new((i - 2) * .60f, -2.05f, .08f), CardTable.At(CardKind.Roulette, true, i), fits[i]);
        if(dealer && fits[5].Seat > .02f) { var on = CardTable.WheelDealer.Edge + CardTable.WheelDealer.Away * (fits[5].Out + .06f); parts[WheelStep] = Part.Map(WheelStepRest, new(on.X, on.Y, fits[5].Seat), Quaternion.Identity, new(fits[5].Broad, 1, fits[5].Seat / .10f)); }
    }
}
