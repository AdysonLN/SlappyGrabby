using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>What's shown of a card table's terms while it's played: the dare somebody's got, whether you'd insure your bet, that they've changed.</summary>
internal sealed class CardExtrasHud(GameParts parts, GameHub games) : Game(parts, games) {
    private string at = string.Empty; private (long, long, long, int, int, int, CardPace, bool, bool, bool) terms; private int dareNo; private double dareAt = -99; private bool asking; private const double DareStays = 45;

    /// <summary>What's new at the table you're at, or look on at.</summary>
    internal void Reads(CardTables.CardLive live, CardGame g) {
        var x = live.Care?.Extras; var t = x?.Terms; var by = (g.Min, g.Most, g.Big, g.Secs, g.Splits, g.Charlie, t?.Pace ?? CardPace.Normal, t?.ForDares ?? false, t?.Surrender ?? false, t?.Insurance ?? false);
        // (just come to it: what was before isn't news)
        if(at != live.Key) (at, terms, dareNo, dareAt, asking) = (live.Key, by, x?.DareNo ?? 0, -99, false);
        if(terms != by) { terms = by; Games.Cards.Stay.CardNews($"The table's rules have changed: {CardHud.CardStakes(g)}, {(g.Timed ? $"{g.Secs} s to think" : "no time limit")}."); }
        if(x == null) return; if(dareNo != x.DareNo) (dareNo, dareAt) = (x.DareNo, x.Dare.Length > 0 ? RpClock : -99);
        if(asking && !x.Asking && x.Says(g.SeatOf(Games.Cards.CardMe)) is >= 3 and var came) Games.Cards.Stay.CardNews(came == 3 ? "The dealer has blackjack. Your insurance pays 2 to 1." : "No blackjack. The insurance is the dealer's."); asking = x.Asking;
    }
    internal void Leaves() => at = string.Empty;

    /// <summary>Whose dare it is, for everybody to read. It's only said: whether they do it is up to them.</summary>
    internal void DrawDare(ImDrawListPtr draw, GameRoom view, CardTables.CardLive live, float k) {
        var since = RpClock - dareAt; if(since is < 0 or > DareStays || live.Care?.Extras is not { Dare.Length: > 0 } x) return; var a = Games.Cards.Hud.cardIn * MathF.Min(1, (float)Math.Min(since * 5, (DareStays - since) * 2)); var mine = x.DareWho == Games.Cards.CardMe;
        var title = mine ? "Your dare" : "Dare for " + Games.Cards.CardNamed(x.DareWho); const string free = "Only if you'd like to"; var wide = MathF.Max(MathF.Max(GamePanels.Wide(title, 13 * k), GamePanels.Wide(x.Dare, 17 * k)), GamePanels.Wide(free, 11.5f * k)) + 76 * k; var high = (mine ? 74 : 56) * k;
        var mid = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .235f + Games.Cards.StayHud.cardStayLow * k); var min = mid - new Vector2(wide, high) / 2; GamePanels.Panel(draw, min, new(wide, high), k, a); var y = min.Y + 16 * k;
        CardButtons.CardText(draw, title, new(mid.X, y), 13 * k, CardHud.CardWarm with { W = a }); CardButtons.CardText(draw, x.Dare, new(mid.X, y + 21 * k), 17 * k, CardHud.CardWhite with { W = a }); if(mine) CardButtons.CardText(draw, free, new(mid.X, y + 42 * k), 11.5f * k, CardHud.CardDim with { W = .8f * a });
        if(Games.Cards.Buttons.CardSmall(draw, new(min.X + wide - 17 * k, y), FontAwesomeIcon.Times, "Hide", k, a)) dareAt = -99;
    }
    /// <summary>(Blackjack) the dealer shows an ace, and you haven't said yet whether you'd insure. True: that's what there is to do now.</summary>
    internal bool DrawInsure(ImDrawListPtr draw, CardTables.CardLive live, CardGame g, int seat, Vector2 mid, float k, float a) {
        if(live.Care?.Extras is not { Asking: true } x || x.Says(seat) != 0 || g.InsuresFor(seat) is not (> 0 and var much) || Games.Cards.cardMe is not { } me || me.Waits(CardWant.Insure)) return false;
        CardButtons.CardShade(draw, mid + new Vector2(-152, -26) * k, mid + new Vector2(152, 72) * k, k, a); CardButtons.CardText(draw, "The dealer shows an ace", mid + new Vector2(0, -8) * k, 16 * k, CardHud.CardWhite with { W = a }); CardButtons.CardText(draw, "Insurance pays 2 to 1 if it's blackjack", mid + new Vector2(0, 14) * k, 12.5f * k, CardHud.CardDim with { W = .85f * a });
        if(Games.Cards.Buttons.CardPill(draw, "Insure for " + CardRules.Short(much), mid + new Vector2(-58, 46) * k, 160 * k, k, a, true, CardHud.CardWarm, 14, 34)) me.Want(CardWant.Insure, 1, g.Round); if(Games.Cards.Buttons.CardPill(draw, "No thanks", mid + new Vector2(84, 46) * k, 108 * k, k, a, true, CardHud.CardDim, 14, 34)) me.Want(CardWant.Insure, 0, g.Round); return true;
    }
}
