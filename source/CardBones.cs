using System;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>What a card table shows with its bones: the cards and chips on it, and a chair as high as whoever sits there needs it.</summary>
internal sealed class CardBones(GameParts parts, GameHub games) : Game(parts, games) {
    internal Part[] Of(RpItem item) {
        var kind = CardTables.CardKindOf(item.P); var wheel = kind == CardKind.Roulette; var live = Games.Cards.CardLiveOf(CardTables.CardKey(item)); var many = wheel ? CardModel.WheelBones : CardModel.CardBones;
        var parts = item.DrinkParts; var made = parts?.Length == many; if(!made) item.DrinkParts = parts = new Part[many]; if(made && !live.Scene.Stirs && live.Parts == parts) return parts!;
        live.Parts = parts; live.Scene.Settled(); var g = live.Game is { Closed: false } open ? open : null; Fits(live, kind, g);
        if(wheel) CardModel.Roulette(parts!, live.Scene, g, Dealt(live, g), live.Fits);
        else CardModel.Cards(parts!, live.Scene, g, kind, g?.Hosted ?? (kind == CardKind.Blackjack || config.RpCardHosted), g?.Seats.Length ?? CardTable.Places(kind, config.RpCardHosted).Length, live.Fits);
        return parts!;
    }
    /// <summary>There's somebody dealing at that wheel, or there would be.</summary>
    private bool Dealt(CardTables.CardLive live, CardGame? g) {
        var dealer = g?.Hosted ?? config.RpWheelHosted;
        if(!dealer && live.Fits[5].Seat > .02f && g is { AutomaticWheel: true })
            foreach(var sitter in Games.Cards.Bodies.cardSits.Values)
                if(sitter.Key == live.Key && sitter.Seat < 0) { dealer = true; break; }
        return dealer;
    }
    /// <summary>Each chair for whoever sits there; a free one as most need it. The last one's the dealer's.</summary>
    private void Fits(CardTables.CardLive live, CardKind kind, CardGame? g) {
        if(live.FitsFor != kind || live.FitsAt != live.Size) { (live.FitsFor, live.FitsAt) = (kind, live.Size); Array.Fill(live.Fits, CardTable.FitAt(live.Size, CardTable.Body.Usual, kind, false)); live.Fits[5] = kind != CardKind.Poker ? new(CardTable.How.Stands, 0, 0, 1, .21f, 1) : live.Fits[0]; }
        foreach(var s in Games.Cards.Bodies.cardSits.Values) if(s.Key == live.Key && s.Fit.Sits) live.Fits[s.Seat < 0 ? 5 : Math.Min(s.Seat, 5)] = s.Fit;
    }
}
