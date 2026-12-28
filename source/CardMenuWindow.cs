using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

/// <summary>A card table or a wheel: what it's opened with, and what's to be known before you sit down at one.</summary>
internal sealed class CardMenuWindow(GameParts parts, CardTables cards, TablePeople people) : FitWindow(parts, "Table###GrabbySlappyTable") {
    protected override void Body(float width) { if(cards.Games.Cards.Hud.cardOpens) Opening(width); else Joining(width); }

    private void Opening(float width) {
        if(!cards.cardLives.TryGetValue(cards.Games.Cards.Hud.cardAsks, out var live) || cards.CardItem(cards.Games.Cards.Hud.cardAsks) is not { } item || live.Off > CardTables.CardJoins + 1.5f) { cards.Games.Cards.Hud.CardAsksNoMore(); return; } var jack = CardTables.CardKindOf(item.P) == CardKind.Blackjack; var wheel = CardTables.CardKindOf(item.P) == CardKind.Roulette; var gil = people.Gil();
        Look.PanelHeading(wheel ? "Open a roulette table" : jack ? "Open a blackjack table" : "Open a poker table", FontAwesomeIcon.Coins, width);
        if(wheel) { var by = Picks("by", new[] { "Automatic", "Manual spin" }, config.RpWheelHosted ? 1 : 0, width) == 1; if(by != config.RpWheelHosted) { config.RpWheelHosted = by; live.Scene.Anew(); Save(); } Note(by ? "Spin the wheel for up to five players. You fund the bank." : "The wheel spins automatically. You fund the bank for up to five players."); }
        else if(!jack) { var by = Picks("by", new[] { "No dealer", "You deal" }, config.RpCardHosted ? 1 : 0, width) == 1; if(by != config.RpCardHosted) { config.RpCardHosted = by; live.Scene.Anew(); Save(); } Note(by ? "Deal for up to five players. Their cards stay hidden." : "Automatic dealing for up to six players, including you."); }
        else {
            Note("You deal, up to five play against you."); var had = (config.RpJackSplit, config.RpJackCharlie); var rest_ = Label("Split", width); config.RpJackSplit = Picks("split", new[] { "Same value", "Pairs only", "Never" }, Math.Clamp(config.RpJackSplit, 0, 2), rest_); int[] cards = [0, 5, 6, 7]; rest_ = Label("Charlie", width); config.RpJackCharlie = cards[Picks("charlie", new[] { "Off", "5 cards", "6", "7" }, Math.Max(0, Array.IndexOf(cards, config.RpJackCharlie)), rest_)]; if(had != (config.RpJackSplit, config.RpJackCharlie)) Save();
            Note((config.RpJackSplit switch { 1 => "Only matching ranks can split.", 2 => "Splitting is disabled.", _ => "Equal values can split, including a king and a ten." }) + (config.RpJackCharlie > 0 ? $" {config.RpJackCharlie} cards without going over 21 win at once." : ""));
        } ImGui.Spacing();
        long least = Gil("min", "Minimum buy-in", config.RpCardMin, 1000, 500_000_000, 1000, width), most = Gil("most", "Maximum buy-in", config.RpCardMost, least, CardRules.MostGil, 1000, width, "any amount"), bank = config.RpCardBank; var made = CardGame.Make(CardTables.CardKindOf(item.P), jack || (wheel ? config.RpWheelHosted : config.RpCardHosted), least, most, config.RpCardBig);
        if(made.Banked) { var need = CardTables.CardBankLeast(made); bank = Gil("bank", "Table bank", bank, need, Math.Max(need, gil), 1000, width, CardRules.Short(Math.Min(gil, CardTables.CardBankUsual(made)))); }
        if(least != config.RpCardMin) config.RpCardBig = 0; if(most > 0 && most < least) most = least; if((least, most, bank) != (config.RpCardMin, config.RpCardMost, config.RpCardBank)) { (config.RpCardMin, config.RpCardMost, config.RpCardBank) = (least, most, bank); Save(); }
        var stakes = CardHud.CardStakes(made); var small = made.Banked ? 0 : 3.4f * Em; ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(char.ToUpperInvariant(stakes[0]) + stakes[1..]); if(!made.Banked) { ImGui.SameLine(ImGui.GetStyle().WindowPadding.X + width - 2 * small - Gap); if(Step("½", small, made.Big > 40, "Half the blinds")) config.RpCardBig = CardRules.Round(made.Big / 2.0); ImGui.SameLine(); if(Step("×2", small, made.Big * 2 <= made.Min / 4, "Twice the blinds")) config.RpCardBig = CardRules.Round(made.Big * 2.0); }
        ImGui.Spacing(); Look.ExpressionNotice(width, "Manual settlement", "Settle debts by trade. The plugin never transfers gil. Older clients may show your gil balance.");
        if(Button("Open table", FontAwesomeIcon.Check, width, Look.Teal)) { cards.CardOpen(cards.Games.Cards.Hud.cardAsks); if(live.Keep is { Game.Closed: false }) cards.Games.Cards.Hud.CardAsksNoMore(); }
        static bool Step(string says, float wide, bool can, string tip) { ImGui.BeginDisabled(!can); var hit = Look.ActionButton("##" + says, null, says, new Vector2(wide, ImGui.GetFrameHeight()), false, Look.PanelAccent, Look.PanelSelection); Look.PanelOutline(false); ImGui.EndDisabled(); if(ImGui.IsItemHovered()) PluginTip.Text(tip); return hit && can; }
    }

    private void Joining(float width) {
        if(!cards.cardLives.TryGetValue(cards.Games.Cards.Hud.cardAsks, out var live) || live.Game is not { Closed: false } g || live.Off > CardTables.CardJoins + 1.5f || cards.cardMine.Length > 0) { cards.Games.Cards.Hud.CardAsksNoMore(); return; } var gil = people.Gil(); var fit = CardTable.FitOf(SelfActor() is { } me ? cards.Games.Cards.Bodies.CardBodyOf(me.Address) : CardTable.Body.Usual, g.Kind, false);
        Look.PanelHeading(g.Kind == CardKind.Roulette ? "Play roulette" : g.Kind == CardKind.Blackjack ? "Play blackjack" : "Play poker", FontAwesomeIcon.Coins, width);
        var host = g.Hosted || g.Banked ? people.Named(g.Host) : "";
        ImGui.TextUnformatted(CardHud.CardStakes(g));
        Note($"{g.Seats.Length - g.Room}/{g.Seats.Length} seats taken" + (host.Length == 0 ? " \u00b7 Automatic dealer" :
            g.Kind == CardKind.Roulette ? $" \u00b7 Bank held by {host}" : $" \u00b7 Dealer {host}"));
        if(g.Kind == CardKind.Blackjack) Note(CardPanel.CardHouse(g));
        ImGui.Spacing();
        Look.ExpressionNotice(width, "Manual settlement", "Only play with people you trust. Settle debts by trade. Your gil balance is sent to the table and may be visible on older clients."); ImGui.Spacing();
        long most = Math.Min(gil, g.Most > 0 ? g.Most : CardRules.MostGil); var can = most >= g.Min && fit.Sits; if(cards.Games.Cards.Hud.cardMoney <= 0) cards.Games.Cards.Hud.CardBrings(Math.Clamp(g.Min * (g.Most > 0 && g.Most < g.Min * 2 ? 1 : 2), g.Min, Math.Max(g.Min, most)));
        if(!fit.Sits) Bad(CardTables.CardTooBig(fit, false)); else if(!can) Bad($"You need at least {CardRules.Full(g.Min)} gil to join.");
        else { cards.Games.Cards.Hud.CardBrings(Math.Clamp(Gil("money", "Buy-in", cards.Games.Cards.Hud.cardMoney, g.Min, most, g.Small, width), g.Min, most)); Note("At least " + CardRules.Short(g.Min) + (g.Most > 0 ? ", at most " + CardRules.Short(g.Most) : string.Empty) + "." + (fit.How == CardTable.How.Cushion ? " You're tall: you'll sit on the floor." : string.Empty)); }
        ImGui.Spacing(); var third = (width - Gap) * .36f; if(Button("Not now", FontAwesomeIcon.Times, third, Look.Coral)) cards.Games.Cards.Hud.CardAsksNoMore(); ImGui.SameLine(); if(Button("Join table", FontAwesomeIcon.Check, width - Gap - third, Look.Teal, can)) { var key = cards.Games.Cards.Hud.cardAsks; cards.Games.Cards.Hud.CardAsksNoMore(); cards.CardJoin(key, cards.Games.Cards.Hud.cardPlace, cards.Games.Cards.Hud.cardMoney); }
    }
}
