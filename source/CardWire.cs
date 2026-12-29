using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.BoardTables;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

/// <summary>What's told of the card tables, and what's heard from the others at them.</summary>
internal sealed class CardWire(GameParts parts, GameHub games) : Game(parts, games) {
    private double cardSaidAt; private string cardSaid = string.Empty; 
    internal void CardTells(CardTables.CardLive live) { if(live.Keep == null) return; live.Tells(RpClock); live.CareAt = RpClock; Soon(); }
    /// <summary>Said again with the next frame, not only once it's time.</summary>
    internal void Soon() => cardSaidAt = 0;
    /// <summary>Everybody at that table you're paired with.</summary>
    internal string[] CardHeardHere(string key) { var l = new List<string>(6); foreach(var r in pairs.All) if(l.Count < 8 && r.Owner != 0 && r.Games.Cards is { } said && said.Key == key && CardLetters.Ident(r.Ident) is { Length: 4 } who) l.Add(who); l.Sort(StringComparer.Ordinal); return l.ToArray(); }

    /// <summary>What you say to it, and it to you.</summary>
    internal void CardMineAt(CardTables.CardLive live, CardGame g, double now) {
        if(Games.Cards.cardMe == null) return; if(live.Key == Games.Cards.cardMine || live.Key == Games.Cards.cardGoes) {
            // (not sat there any more, so it can't say what it's heard: seen by what it shows)
            var me = Games.Cards.CardMe; if(g.SeatOf(me) < 0) Games.Cards.cardMe.Drop(w => w.What == CardWant.Leave || w.What == CardWant.Bank && g.Host == me || w.What is CardWant.Paid or CardWant.Got && !g.Debts.Exists(d => !d.Got && (w.What == CardWant.Paid ? !d.Sent && d.From == me && d.To == w.Who : d.To == me && d.From == w.Who)));
            if(live.Key == Games.Cards.cardGoes && (now > Games.Cards.cardGoesTill || !Games.Cards.cardMe.Waits(CardWant.Leave) && !Games.Cards.cardMe.Waits(CardWant.Paid) && !Games.Cards.cardMe.Waits(CardWant.Got) && !Games.Cards.cardMe.Waits(CardWant.Bank))) { Games.Cards.CardGone(); Soon(); }
        }
        if(live.Key != Games.Cards.cardMine && live.Key != Games.Cards.cardGoes && live.Key != Games.Cards.Stay.cardRests) return;
        var told = Games.Cards.cardMe.Step(live.Heard!, Games.Cards.CardPurse(live), live.Care); if(live.Keep != null) { live.Keep.Take(Games.Cards.CardMe, told, now); cardTells = string.Empty; if(Games.Cards.cardIsDealer) Games.Cards.cardMe.Drop(_ => true); } else cardTells = told.Say();
        // (whether blackjack's cards were what had been promised)
        if(live.Heard!.Print != null) live.Print = live.Heard.Print; if(live.Heard.Told.Length > 0 && g.Stage == CardStage.Pay && live.CheckedRound != g.Round) { live.CheckedRound = g.Round; live.Checked = true; live.Fair = CardPromise.Check(live.Print, live.Heard.Told, g, Games.Cards.cardMe != null && live.Print != null ? Games.Cards.CardMe + Games.Cards.cardMe.Part(live.Print) : string.Empty) ?? true; if(!live.Fair) Games.Cards.CardWarns(g.Kind == CardKind.Roulette ? "That number isn't what the bank promised before the bets. Best stop here and ask." : "Those cards aren't what the dealer promised before the bets. Best stop here and ask."); }
    }
    private string cardTells = string.Empty;

    // ---- told and heard

    /// <summary>,"ct": the tables you keep, what's told with one after who keeps it (TableExtras); "cp": what you say to the one you're at, and whether you sit, look at your cards, which way you look round. A few times a second at most, and only what's new.</summary>
    internal string CardSay() {
        var now = RpClock; if(Games.Cards.cardLives.Count == 0 && !Games.Owes.ToTell) return cardSaid = string.Empty; if(now - cardSaidAt is >= 0 and < CardTables.CardSays) return cardSaid; cardSaidAt = now;
        var text = new StringBuilder(900); var any = false;
        foreach(var live in Games.Cards.cardLives.Values) { if(live.Keep == null || live.Line.Length == 0 || live.Key[0] == '#') continue; text.Append(any ? "," : ",\"ct\":[").Append("[\"").Append(live.Key).Append("\",\"").Append(live.Line).Append("\",").Append((int)(now / 5) & 63).Append(",\"").Append(live.CareLine).Append('"'); if(live.MoreLine.Length > 0) text.Append(",\"").Append(JsonEncodedText.Encode(live.MoreLine).Value).Append('"'); text.Append(']'); any = true; }   // (said again now and then: somebody who missed it isn't left waiting)
        if(any) text.Append(']'); var at = Games.Cards.cardMine.Length > 0 ? Games.Cards.cardMine : Games.Cards.cardGoes.Length > 0 ? Games.Cards.cardGoes : Games.Cards.Stay.cardRests;
        if(at.Length > 0) text.Append(FormattableString.Invariant($",\"cp\":[\"{at}\",\"{(Games.Cards.cardLives.TryGetValue(at, out var mine) && mine.Keep != null ? string.Empty : cardTells)}\",{(Games.Cards.cardSat && Games.Cards.cardMine.Length > 0 ? 1 : 0)},{(Games.Cards.cardIsDealer ? 1 : 0)},{MathF.Round(Games.Cards.Bodies.cardLooks.X, 1):0.#},{MathF.Round(Games.Cards.Bodies.cardLooks.Y, 1):0.#},{(Games.Cards.Bodies.cardPeeks ? 1 : 0)},{(int)(now / 4) & 63},\"1{string.Concat(CardHeardHere(at))}\",{(Games.Cards.cardLives.TryGetValue(at, out var on) ? on.Game?.No ?? 0 : 0)}]")); text.Append(Games.Owes.Say(now));
        return cardSaid = text.ToString();
    }
    internal static void CardHeardFrom(RemotePlayer remote, JsonElement d) {
        remote.Games.CardTables = null; remote.Games.Cards = null; remote.Games.CardTick = Environment.TickCount64; (remote.Games.CardOwes, remote.Games.CardAcks) = (Owed.Read(d, "cw") ?? remote.Games.CardOwes, Owed.Read(d, "ck") ?? remote.Games.CardAcks); if(remote.Games.CardOwes != null) remote.Games.CardOwesAt = Owed.ReadTables(d) ?? remote.Games.CardOwesAt;
        if(d.TryGetProperty("ct", out var list) && list.ValueKind == JsonValueKind.Array) foreach(var one in list.EnumerateArray()) {
            if((remote.Games.CardTables?.Count ?? 0) >= 3) break;   // (one of each)
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() < 2 || one[0].ValueKind != JsonValueKind.String || one[1].ValueKind != JsonValueKind.String || one[0].GetString() is not { Length: > 0 and < 24 } key || one[1].GetString() is not { Length: < 7000 } line) continue;
            (remote.Games.CardTables ??= new()).Add((key, line, one.GetArrayLength() > 3 && one[3].ValueKind == JsonValueKind.String && one[3].GetString() is { Length: < 4000 } care ? care : string.Empty, one.GetArrayLength() > 4 && one[4].ValueKind == JsonValueKind.String && one[4].GetString() is { Length: < 1000 } more ? more : string.Empty));
        }
        if(!d.TryGetProperty("cp", out var at) || at.ValueKind != JsonValueKind.Array || at.GetArrayLength() < 7 || at[0].ValueKind != JsonValueKind.String || at[1].ValueKind != JsonValueKind.String || at[0].GetString() is not { Length: > 0 and < 24 } table || at[1].GetString() is not { Length: < 5200 } said) return;
        Span<float> v = stackalloc float[5]; for(var i = 0; i < 5; i++) if(!at[i + 2].NumSingle(out v[i]) || !float.IsFinite(v[i])) return;
        remote.Games.Cards = new(table, said, v[0] != 0, v[1] != 0, Math.Clamp(v[2], -1.6f, 1.6f), Math.Clamp(v[3], -1.2f, .8f), v[4] != 0, at.GetArrayLength() > 8 && at[8].ValueKind == JsonValueKind.String && at[8].GetString() is { Length: > 0 and < 40 } hears && hears[0] == '1' && hears.Length % 4 == 1 ? Enumerable.Range(0, hears.Length / 4).Select(i => hears.Substring(1 + 4 * i, 4)).ToArray() : null, at.GetArrayLength() > 9 && at[9].NumInt32(out var no) ? no : 0);
    }
    /// <summary>The tables of pairs, as they tell them - each only of its own; what those at yours would like.</summary>
    internal void CardHears(double now) {
        foreach(var (uid, remote) in pairs.ByCode) {
            if(Games.Owes.Hear(remote, now) is { } owes) Games.Cards.Stay.CardNews(owes); var old = (Environment.TickCount64 - remote.Games.CardTick) / 1000.0;
            if(remote.Games.CardTables is { } tables && old < CardSide.Silent) foreach(var (key, line, care, more) in tables) if(Games.Cards.cardLives.TryGetValue(key, out var live) && live.Seen == renderFrame && props.Find(live.Item, out var item)) {
                if(live.Keep == null && line == live.Line && care == live.CareLine && more == live.MoreLine) { live.Still(now - old); continue; } var kept = live.Keep != null; var gave = live.Keep?.Care.Give == CardLetters.Ident(remote.Ident); if(!live.Hears(CardLetters.Ident(remote.Ident), item.From == uid, line, care, now - old, more) || !kept) continue;
                // (I'd kept it, and was off the line: somebody else has since)
                live.Kept = live.Care?.Keeper ?? string.Empty; if(live.Key == Games.Cards.cardMine && !gave) Games.Cards.Stay.CardNews($"You were gone for a moment. {Games.Cards.CardNamed(live.Kept)} keeps the table now, the game went on."); cardSaidAt = 0;
            }
            if(remote.Games.Cards is not { } said || said.Line.Length == 0 || remote.Games.CardLine == said.Line && now - remote.Games.CardLineAt < 2 || !Games.Cards.cardLives.TryGetValue(said.Key, out var mine) || mine.Keep is not { } keep) continue;
            (remote.Games.CardLine, remote.Games.CardLineAt) = (said.Line, now); if(CardSaid.Hear(said.Line) is { } heard2 && CardLetters.Ident(remote.Ident) is { Length: 4 } who && who != Games.Cards.CardMe) { if(said.Hears != null) keep.Hears(who, said.Hears); keep.Take(who, heard2, now); }
        }
    }
}
