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
        if(!cards.cardLives.TryGetValue(cards.Games.Cards.Hud.cardAsks, out var live) || cards.CardItem(cards.Games.Cards.Hud.cardAsks) is not { } item || live.Off > CardTables.CardJoins + 1.5f) { cards.Games.Cards.Hud.CardAsksNoMore(); return; } var jack = CardTables.CardKindOf(item.P) == CardKind.Blackjack; var wheel = CardTables.CardKindOf(item.P) == CardKind.Roulette;
        // (somebody's at it: what can be changed without closing it, from the next round on)
        var on = live.Keep is { Game: { Closed: false } its } && (its.Hosted || its.Taken > 0) ? live.Keep : null; var score = on?.Care.Extras.Terms.NoGil ?? config.RpCardPlays == CardTerms.OnlyDares; var gil = score ? CardRules.MostGil : people.Gil(); var name = wheel ? "roulette" : jack ? "blackjack" : "poker";
        Look.PanelHeading(on != null ? $"Change the {name} rules" : $"Open a {name} table", FontAwesomeIcon.Coins, width);
        if(on != null) Note("Changes start with the next round.");
        else if(wheel) { var by = Picks("by", new[] { "Automatic", "Manual spin" }, config.RpWheelHosted ? 1 : 0, width) == 1; if(by != config.RpWheelHosted) { config.RpWheelHosted = by; live.Scene.Anew(); Save(); } Note(by ? "Spin the wheel for up to five players. You fund the bank." : "The wheel spins automatically. You fund the bank for up to five players."); }
        else if(!jack) { var by = Picks("by", new[] { "No dealer", "You deal" }, config.RpCardHosted ? 1 : 0, width) == 1; if(by != config.RpCardHosted) { config.RpCardHosted = by; live.Scene.Anew(); Save(); } Note(by ? "Deal for up to five players. Their cards stay hidden." : "Automatic dealing for up to six players, including you."); }
        else Note("You deal, up to five play against you.");
        if(jack) Blackjack(width);
        ImGui.Spacing();
        var hosted = on?.Game.Hosted ?? (jack || (wheel ? config.RpWheelHosted : config.RpCardHosted));
        long least = Gil("min", "Minimum buy-in", config.RpCardMin, 1000, 500_000_000, 1000, width), most = Gil("most", "Maximum buy-in", config.RpCardMost, least, CardRules.MostGil, 1000, width, "any amount"), bank = config.RpCardBank; var made = CardGame.Make(CardTables.CardKindOf(item.P), hosted, least, most, config.RpCardBig, config.RpCardSecs);
        if(made.Banked && on == null) { var need = CardTables.CardBankLeast(made); bank = Gil("bank", "Table bank", bank, need, Math.Max(need, gil), 1000, width, CardRules.Short(Math.Min(gil, CardTables.CardBankUsual(made)))); }
        if(least != config.RpCardMin) config.RpCardBig = 0; if(most > 0 && most < least) most = least; if((least, most, bank) != (config.RpCardMin, config.RpCardMost, config.RpCardBank)) { (config.RpCardMin, config.RpCardMost, config.RpCardBank) = (least, most, bank); Save(); }
        var stakes = CardHud.CardStakes(made); var small = made.Banked ? 0 : 3.4f * Em; ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(char.ToUpperInvariant(stakes[0]) + stakes[1..]); if(!made.Banked) { ImGui.SameLine(ImGui.GetStyle().WindowPadding.X + width - 2 * small - Gap); if(Step("\u00bd", small, made.Big > 40, "Half the blinds")) config.RpCardBig = CardRules.Round(made.Big / 2.0); ImGui.SameLine(); if(Step("\u00d72", small, made.Big * 2 <= made.Min / 4, "Twice the blinds")) config.RpCardBig = CardRules.Round(made.Big * 2.0); }
        ImGui.Spacing(); Timer(made, width); Pace(hosted, width); ImGui.Spacing(); PlaysFor(on, width); ImGui.Spacing();
        if(score) Look.ExpressionNotice(width, "No gil", "The chips only keep score, nobody owes anybody. Older clients don't show the dares."); else Look.ExpressionNotice(width, "Manual settlement", "Settle debts by trade. The plugin never transfers gil. Older clients may show your gil balance.");
        if(on != null) {
            var poor = made.Banked && on.Game.Bank < CardTables.CardBankLeast(made); if(poor) Bad($"The bank would need at least {CardRules.Short(CardTables.CardBankLeast(made))} for that.");
            if(Button("Save the rules", FontAwesomeIcon.Check, width, Look.Teal, !poor)) { on.Wants(CardTerms.Of(config, on.Care.Extras.Terms)); cards.Games.Cards.Hud.CardAsksNoMore(); }
        } else if(Button("Open table", FontAwesomeIcon.Check, width, Look.Teal)) { cards.CardOpen(cards.Games.Cards.Hud.cardAsks); if(live.Keep is { Game.Closed: false }) cards.Games.Cards.Hud.CardAsksNoMore(); }
        static bool Step(string says, float wide, bool can, string tip) { ImGui.BeginDisabled(!can); var hit = Look.ActionButton("##" + says, null, says, new Vector2(wide, ImGui.GetFrameHeight()), false, Look.PanelAccent, Look.PanelSelection); Look.PanelOutline(false); ImGui.EndDisabled(); if(ImGui.IsItemHovered()) PluginTip.Text(tip); return hit && can; }
    }
    /// <summary>Its rules that aren't the same everywhere.</summary>
    private void Blackjack(float width) {
        var had = (config.RpJackSplit, config.RpJackCharlie, config.RpJackSurrender, config.RpJackInsure); var rest = Label("Split", width); config.RpJackSplit = Picks("split", new[] { "Same value", "Pairs only", "Never" }, Math.Clamp(config.RpJackSplit, 0, 2), rest); int[] cards = [0, 5, 6, 7]; rest = Label("Charlie", width); config.RpJackCharlie = cards[Picks("charlie", new[] { "Off", "5 cards", "6", "7" }, Math.Max(0, Array.IndexOf(cards, config.RpJackCharlie)), rest)];
        Note((config.RpJackSplit switch { 1 => "Only matching ranks can split.", 2 => "Splitting is disabled.", _ => "Equal values can split, including a king and a ten." }) + (config.RpJackCharlie > 0 ? $" {config.RpJackCharlie} cards without going over 21 win at once." : ""));
        UiToggle("Surrender", ref config.RpJackSurrender); if(ImGui.IsItemHovered()) PluginTip.Text("Give up on your first two cards and get half your bet back. Players on older versions don't get the button.");
        UiToggle("Insurance", ref config.RpJackInsure); if(ImGui.IsItemHovered()) PluginTip.Text("When the dealer shows an ace, players may put half their bet beside it. It pays 2 to 1 if the dealer has blackjack. Players on older versions aren't asked.");
        if(had != (config.RpJackSplit, config.RpJackCharlie, config.RpJackSurrender, config.RpJackInsure)) Save();
    }
    /// <summary>How quickly it goes on between two hands.</summary>
    private void Pace(bool hosted, float width) {
        string[] names = hosted ? ["Normal", "Relaxed", "You decide"] : ["Normal", "Relaxed"]; var rest = Label("Pace", width); var pace = Picks("pace", names, Math.Clamp(config.RpCardPace, 0, names.Length - 1), rest); if(pace != Math.Clamp(config.RpCardPace, 0, names.Length - 1)) { config.RpCardPace = pace; Save(); }
        if(pace > 0) Note(pace == 1 ? "More time between hands to talk." : "Nothing goes on until you click.");
    }
    /// <summary>For gil, for dares, or both - and the dares.</summary>
    private void PlaysFor(CardKeeper? on, float width) {
        // (gil that's been won already isn't dropped, nor owed all of a sudden: that part stays as it was opened)
        var rest = Label("Play for", width); if(on?.Care.Extras.Terms.NoGil == true) { ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted("Dares"); }
        else { int[] which = on != null ? [CardTerms.ForGil, CardTerms.Both] : [CardTerms.ForGil, CardTerms.OnlyDares, CardTerms.Both]; var plays = which[Picks("plays", which.Select(w => w switch { CardTerms.ForGil => "Gil", CardTerms.OnlyDares => "Dares", _ => "Both" }).ToArray(), Math.Max(0, Array.IndexOf(which, config.RpCardPlays)), rest)]; if(plays != config.RpCardPlays && !(on != null && config.RpCardPlays == CardTerms.OnlyDares && plays == CardTerms.ForGil)) { config.RpCardPlays = plays; Save(); } if(plays == CardTerms.ForGil) return; }
        Note("After each round, whoever lost the most gets one of these. Everybody can read the list before sitting down, and anybody may say no."); var dares = CardTerms.Dares(config); var cut = -1;
        for(var i = 0; i < dares.Count; i++) {
            ImGui.PushID(i); var side = ImGui.GetFrameHeight(); ImGui.SetNextItemWidth(width - side - Gap); var one = dares[i]; if(ImGui.InputText("##dare", ref one, TableTerms.DareLong)) dares[i] = one; if(ImGui.IsItemDeactivatedAfterEdit()) Save();
            ImGui.SameLine(); if(Button("##cut", FontAwesomeIcon.Times, side, Look.Coral, hint: "Remove")) cut = i; ImGui.PopID();
        }
        if(cut >= 0) { dares.RemoveAt(cut); Save(); } if(dares.Count < TableTerms.DaresMost && Button("Add a dare", FontAwesomeIcon.Plus, width, Look.Teal)) { dares.Add(string.Empty); Save(); } if(TableTerms.Fit(dares).Length == 0) Bad("Write at least one dare.");
    }
    /// <summary>How long everybody gets: five seconds a step, and one step past the most of it there's no limit.</summary>
    private void Timer(CardGame made, float width) {
        const int step = 5, none = CardGame.MostSeconds / step + 1; var at = made.Timed ? made.Secs / step : none; var rest = Label(TimerFor(made.Kind), width); ImGui.SetNextItemWidth(rest);
        if(ImGui.SliderInt("##secs", ref at, CardGame.LeastSeconds / step, none, Lasts(made.Timed, made.Secs), ImGuiSliderFlags.NoInput)) { config.RpCardSecs = at >= none ? CardGame.NoLimit : at * step; Save(); }
        if(!made.Timed) Note(made.Banked && made.Hosted ? "Nobody's hurried. You can skip whoever isn't there." : "Nobody's hurried. Whoever's away from keyboard is skipped until they're back.");
    }
    private static string TimerFor(CardKind kind) => kind == CardKind.Roulette ? "Betting time" : "Turn timer";
    private static string Lasts(bool timed, int secs) => timed ? $"{secs} s" : "No limit";

    private void Joining(float width) {
        if(!cards.cardLives.TryGetValue(cards.Games.Cards.Hud.cardAsks, out var live) || live.Game is not { Closed: false } g || live.Off > CardTables.CardJoins + 1.5f || cards.cardMine.Length > 0) { cards.Games.Cards.Hud.CardAsksNoMore(); return; } var gil = cards.CardPurse(live); var fit = CardTable.FitAt(live.Size, SelfActor() is { } me ? cards.Games.Cards.Bodies.CardBodyOf(me.Address) : CardTable.Body.Usual, g.Kind, false);
        Look.PanelHeading(g.Kind == CardKind.Roulette ? "Play roulette" : g.Kind == CardKind.Blackjack ? "Play blackjack" : "Play poker", FontAwesomeIcon.Coins, width);
        var host = g.Hosted || g.Banked ? people.Named(g.Host) : "";
        ImGui.TextUnformatted(CardHud.CardStakes(g));
        Note($"{g.Seats.Length - g.Room}/{g.Seats.Length} seats taken" + (host.Length == 0 ? " \u00b7 Automatic dealer" :
            g.Kind == CardKind.Roulette ? $" \u00b7 Bank held by {host}" : $" \u00b7 Dealer {host}"));
        if(g.Kind == CardKind.Blackjack) Note(CardPanel.CardHouse(g, live.Care?.Extras.Terms));
        Note(TimerFor(g.Kind) + ": " + Lasts(g.Timed, g.Secs));
        ImGui.Spacing();
        var by = live.Care?.Extras.Terms; if(by is { ForDares: true, Dares.Length: > 0 }) { Look.PanelHeading(by.NoGil ? "Played for dares" : "Played for gil and dares", FontAwesomeIcon.Heart, width); foreach(var dare in by.Dares) Note("\u2022 " + dare); Note("Whoever loses the most in a round gets one of these. You may always say no."); ImGui.Spacing(); }
        if(by?.NoGil == true) Look.ExpressionNotice(width, "No gil", "The chips only keep score, nobody owes anybody."); else Look.ExpressionNotice(width, "Manual settlement", "Only play with people you trust. Settle debts by trade. Your gil balance is sent to the table and may be visible on older clients."); ImGui.Spacing();
        long most = Math.Min(gil, g.Most > 0 ? g.Most : CardRules.MostGil); var can = most >= g.Min && fit.Sits; if(cards.Games.Cards.Hud.cardMoney <= 0) cards.Games.Cards.Hud.CardBrings(Math.Clamp(g.Min * (g.Most > 0 && g.Most < g.Min * 2 ? 1 : 2), g.Min, Math.Max(g.Min, most)));
        if(!fit.Sits) Bad(CardTables.CardTooBig(fit, false)); else if(!can) Bad($"You need at least {CardRules.Full(g.Min)} gil to join.");
        else { cards.Games.Cards.Hud.CardBrings(Math.Clamp(Gil("money", "Buy-in", cards.Games.Cards.Hud.cardMoney, g.Min, most, g.Small, width), g.Min, most)); Note("At least " + CardRules.Short(g.Min) + (g.Most > 0 ? ", at most " + CardRules.Short(g.Most) : string.Empty) + "." + (fit.How == CardTable.How.Cushion ? " You're tall: you'll sit on the floor." : string.Empty)); }
        ImGui.Spacing(); var third = (width - Gap) * .36f; if(Button("Not now", FontAwesomeIcon.Times, third, Look.Coral)) cards.Games.Cards.Hud.CardAsksNoMore(); ImGui.SameLine(); if(Button("Join table", FontAwesomeIcon.Check, width - Gap - third, Look.Teal, can)) { var key = cards.Games.Cards.Hud.cardAsks; cards.Games.Cards.Hud.CardAsksNoMore(); cards.CardJoin(key, cards.Games.Cards.Hud.cardPlace, cards.Games.Cards.Hud.cardMoney); }
    }
}
