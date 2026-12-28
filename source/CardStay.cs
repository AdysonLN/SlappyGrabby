using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using CardOwe = GrabbySlappy.Plugin.CardOwe;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// Somebody at a card table drops out: a crash, the line gone, whoever put it up too. The table stays, somebody who's still there keeps it on (CardCare.cs says who),
// their seat, chips and cards wait for them. What's shown of it: who's being waited for, the question after half a minute, their way back to their seat.
internal sealed partial class CardTables {
    internal const double CardHeldOn = 33;                        // (seconds a table whose owner's gone stays without anybody taking it over)
    private bool CardOnline(CardGame g) => its.Roster.Uid.Length > 0 || g.Taken == 0;
    /// <summary>Whether that one of the pairs is about at all, at the table or not.</summary>
    private bool CardAround(string who) { foreach(var r in pairs.All) if(r.Owner != 0 && Environment.TickCount64 - r.Games.CardTick < 40_000 && CardLetters.Ident(r.Ident) == who) return true; return false; }
    private bool CardIsThere(string who, string key, CardGame g) => who == CardMe || CardThere(who, key) || g.Banked && !g.Hosted && who == g.Host && CardAround(who);

    // ---- the table itself: whose it is doesn't matter for a while

    /// <summary>A table whose owner isn't there any more, a game on at it: it stays, mine to hold up till somebody has it again.</summary>
    private bool CardCatches(RpItem item) {
        if(item.P.Rig.Kind != "cards" || item.Going || !item.P.Placed || item.From.Length == 0 || !cardLives.TryGetValue(CardKey(item), out var live) || live.Game is not { Closed: false } g || g.Taken == 0 || live.Off > 14) return false;
        if(item.Caught == 0) { if(SelfActor() is not { } me || !CardHandsTo(item, me.Address)) return false; item.Caught = RpClock; } if(RpClock - item.Caught < CardHeldOn) return true; live.Dropped = true; return false;
    }
    private bool CardHandsTo(RpItem item, nint to) {
        if(props.Scene is not { } scene || !RpTrack(to)) return false; var (had, was) = ((nint)item.P.Owner, item.Slot); if(had == to) return true; var slot = props.FreeSlot(to); if(slot == 0 || !scene.Adopt(item.P.Id, to)) return false;
        its.Loose.LooseMoves((had, was), (to, slot)); its.Hands.RpForgetEdit(item.P.Id); (item.Slot, item.Near) = (slot, true); return true;
    }
    /// <summary>(As a pair's props are gone through) one of those is theirs now: that one, not a second.</summary>
    private RpItem? CardCaughtBy(RemotePlayer remote, RpSaid said) {
        if(said.Key.Length == 0 || said.Side >= 0) return null; foreach(var item in props.All) {
            if(item.Caught == 0 || item.Key != said.Key || item.Going || item.P.Type != said.Type || !CardHandsTo(item, remote.Owner)) continue;
            item.Handed(string.Empty); its.Hands.RpForgetEdit(item.P.Id); return item;   // (theirs from here on: RpSync.cs)
        }
        return null;
    }
    /// <summary>Mine, as far as everybody's told: minded for whoever put it up (nobody), or mine again.</summary>
    private void CardMinds(RpItem item, string whose) {
        if(SelfActor() is not { } me || !CardHandsTo(item, me.Address)) return; item.BelongsTo(string.Empty, 0); item.Handed(whose); (item.Touched, item.Host) = (item.Touched + 1, its.Keys.Host); its.Owners.RpNote(item.Key, (item.Touched, item.Host));
    }
    /// <summary>(Before the props of whoever isn't here any more are taken away)</summary>
    internal void CardCatchThem() { foreach(var item in props.All) if(item.P.Rig.Kind == "cards" && item.From.Length > 0 && !ObjectAlive((nint)item.P.Owner)) CardCatches(item); }

    // ---- who keeps it

    /// <summary>(Each frame, a table here that isn't mine to keep) whether it's to be, now.</summary>
    private void CardNext(CardLive live, RpItem item, CardGame g, double now) {
        var me = CardMe; if(me.Length == 0) return; if(live.Due(me, CardAround, who => CardThere(who, live.Key), CardOnline(g), now, CardOthersNo(live.Key))) CardTakesOver(live, item, now);
    }
    private void CardTakesOver(CardLive live, RpItem item, double now) {
        var (back, was) = (live.LostAt == 0, live.Care?.Keeper ?? string.Empty); if(!live.Takes(CardMe, cardMe, now) || live.Keep is not { } keep) return; var g = keep.Game; live.Kept = CardMe;
        if(g.Host == CardMe && g.Hosted && cardMine != live.Key) { if(cardMine.Length > 0) CardGetUp(); (cardMine, cardIsDealer, cardSat, cardAway) = (live.Key, true, false, 0); }
        CardTells(live); if(!back) CardNews(g.Banked && g.Host == was ? $"{CardNamed(was)}'s gone. It all stays as it is for now." : $"{CardNamed(was)}'s gone. You keep the table for now.");
    }
    /// <summary>What there's to be said as somebody else keeps it; whoever's back.</summary>
    private void CardNewsOf(CardLive live, CardGame g) {
        if(live.Key != cardMine) { live.Kept = live.Care?.Keeper ?? string.Empty; live.Out.Clear(); foreach(var s in g.Seats) if(s.There && s.Gone) live.Out.Add(s.Who); return; }
        if(live.Care is { Keeper.Length: > 0 } care && care.Keeper != live.Kept) { if(live.Kept.Length > 0 && care.Keeper != CardMe && (g.SeatOf(live.Kept) is >= 0 and var i && g.Seats[i].Gone || g.Host == live.Kept)) CardNews(g.Banked && g.Host == live.Kept ? $"{CardNamed(live.Kept)}'s gone. It all stays as it is for now." : $"{CardNamed(live.Kept)}'s gone. {CardNamed(care.Keeper)} keeps the table for now."); live.Kept = care.Keeper; }
        foreach(var s in g.Seats) if(s.There) { if(s.Gone) live.Out.Add(s.Who); else if(live.Out.Remove(s.Who) && s.Who != CardMe) CardNews($"{CardNamed(s.Who)}'s back."); }
        if(g.Banked && live.BankWas.Length > 0 && live.BankWas != g.Host) CardNews(g.Host == CardMe ? "It's your bank now. What it came to before is written down." : $"{CardNamed(g.Host)} has the bank now. What it came to before is written down."); live.BankWas = g.Banked ? g.Host : string.Empty;
    }
    private string cardNews = string.Empty; private double cardNewsAt = -99; private void CardNews(string what) => (cardNews, cardNewsAt) = (what, RpClock);

    // ---- back again

    internal string cardBackAsk = string.Empty, cardBackNo = string.Empty; private bool cardBankAsk; private CardWas? cardSaved; private bool cardWasRead;
    /// <summary>What was on when the game went: on your own computer only, so that it's yours again after a crash. Your two cards are in it - nobody else's.</summary>
    internal sealed class CardWas { public string Me = string.Empty, Key = string.Empty, Player = string.Empty, Bank = string.Empty; public Dictionary<string, string> Names = new(); public DateTime At; }
    internal static string CardWasFile => Path.Combine(Interface.GetPluginConfigDirectory(), "card_seat.json"); private double cardWasAt; private string cardWasOf = string.Empty; private Task? cardWasTask;

    /// <summary>A seat of yours at a table that you aren't at: you've come back. Straight to it while they wait for you, else you're asked.</summary>
    private void CardComesBack(CardLive live, CardGame g, double now) {
        if(cardMine.Length > 0 || cardGoes == live.Key || g.Closed || CardMe is not { Length: > 0 } me) { if(cardBackAsk == live.Key) cardBackAsk = string.Empty; return; } var seat = g.SeatOf(me); var bank = g.Host == me && live.Keep == null && (g.Hosted || g.Banked);
        if(seat < 0 && !bank) { if(cardBackAsk == live.Key && !cardBankAsk) cardBackAsk = string.Empty; if(g.Banked && live.Keep == null && live.Care?.First == me && live.Off < CardSees && cardBackNo != live.Key + g.Host) (cardBackAsk, cardBankAsk) = (live.Key, true); return; } if(seat >= 0 && g.Seats[seat].Leaves) return;
        if(CardWasThere(me) is { } was && was.Key == live.Key) { if(CardPlayer.Kept(was.Player) is { } mine && mine.Me == me) cardMe = mine; if(was.Bank.Length > 0) live.Bank ??= CardBankKeeps.Hear(was.Bank); foreach(var (who, name) in was.Names) cardKnown.TryAdd(who, name); cardSaved = null; }
        if(seat < 0 && !g.Hosted) return;                        // (a wheel that spins by itself, your bank: you needn't be at it. It's given back by itself)
        if(live.Care?.Of(me) != null && live.Off < 8 || seat < 0) CardSitsAgain(live, seat, now); else if(live.Off < 14) (cardBackAsk, cardBankAsk) = (live.Key, false);
    }
    private void CardSitsAgain(CardLive live, int seat, double now) {
        if(cardMe?.Me != CardMe) cardMe = new CardPlayer(CardMe); (cardMine, cardIsDealer, cardSat, cardAway, cardAskedAt, cardWarn, cardSaidAt, cardBackAsk) = (live.Key, seat < 0, false, 0, now, string.Empty, 0, string.Empty); live.Me = CardMe; CardNews(seat < 0 ? "You're back. They kept the table for you." : "You're back. Your seat's still yours.");
    }
    private CardWas? CardWasThere(string me) {
        if(!cardWasRead) { cardWasRead = true; try { if(File.Exists(CardWasFile) && JsonSerializer.Deserialize<CardWas>(File.ReadAllText(CardWasFile), new JsonSerializerOptions { IncludeFields = true }) is { } was && DateTime.UtcNow - was.At < TimeSpan.FromHours(3)) cardSaved = was; } catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException) { } }
        return cardSaved?.Me == me ? cardSaved : null;
    }
    /// <summary>(Now and then, while you're at one, or it's your bank)</summary>
    private void CardRemembers(double now) {
        if(now - cardWasAt < 2 || cardWasTask is { IsCompleted: false }) return; cardWasAt = now; CardLive? at = null; if(cardMine.Length > 0) cardLives.TryGetValue(cardMine, out at); else foreach(var l in cardLives.Values) if(l.Keep is { Game: { Banked: true, Closed: false, Taken: > 0 } }) at = l;
        if(at?.Game is not { Closed: false } g || CardMe.Length == 0) { if(cardWasOf.Length > 0) { cardWasOf = string.Empty; CardForgets(); } return; }
        var of = $"{at.Key}|{g.Round}|{(int)g.Stage}|{at.Heard?.Now?.Id}|{at.Heard?.Next?.Id}|{at.Heard?.Next?.Pass}|{at.Heard?.Next?.HasPack}|{at.Heard?.Now?.HasCards}|{at.Keep?.BankKeeps?.At}|{g.Taken}"; if(of == cardWasOf) return; cardWasOf = of;
        var was = new CardWas { Me = CardMe, Key = at.Key, Player = cardMe?.Keep() ?? string.Empty, Bank = at.Keep?.BankKeeps?.Say() ?? string.Empty, At = DateTime.UtcNow }; foreach(var s in g.Seats) if(s.There && cardKnown.TryGetValue(s.Who, out var name)) was.Names[s.Who] = name; if(g.Host.Length > 0 && cardKnown.TryGetValue(g.Host, out var hosts)) was.Names[g.Host] = hosts;
        var to = CardWasFile; cardWasTask = Background.Surely("a card table remembered", () => { try { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.WriteAllText(to + ".new", JsonSerializer.Serialize(was, new JsonSerializerOptions { IncludeFields = true })); File.Move(to + ".new", to, true); } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { } });
    }
    private void CardForgets() { cardSaved = null; var to = CardWasFile; cardWasTask = Background.Surely("a card table forgotten", () => { try { File.Delete(to); } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { } }); }

    /// <summary>Gone from there with the game still on, and somebody's there to keep it: what you had to do with it is theirs to say. Between two hands it's plain already.</summary>
    private bool CardLeftThem(CardLive live) {
        if(live.Care is not { Next.Count: > 0 } care || CardHeard.Of(live.Line)?.Game is not { Closed: false } last) return false; var me = live.Me.Length > 0 ? live.Me : CardMe; var seat = last.SeatOf(me); if(!care.Next.Exists(n => n != me) && care.Keeper == me) return false;
        if(last.Host == me && last.Banked || seat >= 0 && last.Seats[seat].In && !last.Quiet) { CardNews("You've left the table in the middle of it. What it came to shows up once you meet one of them again."); return true; }
        if(seat >= 0) { last.Leave(me); last.No++; CardOwes(live, last); CardNews("You've left the table. What it came to is written down."); } return true;
    }

    // ---- what somebody who'd dropped out owes, or gets: told them as soon as they're about again

    private readonly Dictionary<string, (long Much, double Till)> cardAcks = new();
    private string CardOwesSay(double now) {
        var text = string.Empty; if(config.RpCardOwed is { } owed) foreach(var o in owed) if(o.Apart && o.Who.Length == 4 && CardAround(o.Who)) text += $"{(text.Length > 0 ? "," : string.Empty)}\"{o.Who}\",{(o.Mine ? -o.Much : o.Much).ToString(CultureInfo.InvariantCulture)}"; if(text.Length > 0) text = $",\"cw\":[{text}]";
        var acks = string.Empty; foreach(var (who, ack) in cardAcks) if(ack.Till > now) acks += $"{(acks.Length > 0 ? "," : string.Empty)}\"{who}\",{ack.Much.ToString(CultureInfo.InvariantCulture)}"; return acks.Length > 0 ? text + $",\"ck\":[{acks}]" : text;
    }
    internal static List<(string Who, long Much)>? CardPairsOf(JsonElement d, string name) {
        if(!d.TryGetProperty(name, out var l) || l.ValueKind != JsonValueKind.Array || l.GetArrayLength() is < 2 or > 48) return null; var all = new List<(string, long)>(); for(var i = 0; i + 1 < l.GetArrayLength(); i += 2) if(l[i].ValueKind == JsonValueKind.String && l[i].GetString() is { Length: 4 } who && l[i + 1].ValueKind == JsonValueKind.Number && l[i + 1].TryGetInt64(out var much) && Math.Abs(much) is > 0 and < 20_000_000_000) all.Add((who, much)); return all;
    }
    private void CardOwesHear(RemotePlayer remote, double now) {
        if(remote.Games.CardOwes == null && remote.Games.CardAcks == null) return; var me = CardMe; var who = CardLetters.Ident(remote.Ident); if(me.Length == 0 || who.Length != 4) return; var owed = config.RpCardOwed ??= new(); var changed = false;
        foreach(var (to, much) in remote.Games.CardAcks ?? new()) if(to == me) foreach(var o in owed) if(o.Apart && o.Who == who && (o.Mine ? -o.Much : o.Much) == much) { o.Apart = false; changed = true; }
        foreach(var (to, much) in remote.Games.CardOwes ?? new()) {
            if(to != me) continue; cardAcks[who] = (much, now + 20); var mine = much > 0; var had = owed.Find(o => o.Who == who && o.Mine == mine); if(had != null) { if(had.Much != Math.Abs(much) && !had.Apart) { had.Much = Math.Abs(much); changed = true; } continue; }
            if(cardHeard.Contains((who, much))) continue; cardHeard.Add((who, much)); owed.Add(new CardOwe { Who = who, Name = CardName(who, true), Uid = remote.Uid, Much = Math.Abs(much), Mine = mine, When = DateTime.Now, GilThen = CardGil(), Theirs = true }); changed = true; cardTold = now; CardNews(mine ? $"While you were gone: you owe {CardNamed(who)} {CardRules.Short(Math.Abs(much))}." : $"While you were gone: {CardNamed(who)} owes you {CardRules.Short(Math.Abs(much))}.");
        }
        (remote.Games.CardOwes, remote.Games.CardAcks) = (null, null); if(changed) Save();
    }
    private readonly HashSet<(string, long)> cardHeard = new();   // (said once is enough: not back again after it's been struck off here)

    // ---- on the screen

    /// <summary>Under the strip: who's waited for and how long yet - and then what to do about it. Or your way back to your seat.</summary>
    private void DrawCardStay(ImDrawListPtr draw, ImGuiViewportPtr view, CardLive? playing, float k) {
        cardStayLow = 0; DrawCardWaits(draw, view, playing, k); var news = (float)(RpClock - cardNewsAt); if(cardNews.Length == 0 || news >= 6) return;
        // (under whatever's up already)
        var a = MathF.Min(1, (6 - news) * 2) * MathF.Min(1, news * 5); var wide = BubbleWide(cardNews, 14 * k) + 40 * k; if(news < .05f) cardNewsLow = cardStayLow; cardNewsLow += (cardStayLow - cardNewsLow) * (1 - MathF.Exp(-Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f) * 9));
        var mid = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .165f + cardNewsLow * k); CardGlass(draw, mid - new Vector2(wide, 32 * k) / 2, new(wide, 32 * k), a, .58f); CardText(draw, cardNews, mid, 14 * k, new(1, 1, 1, a));
    }
    private float cardStayLow, cardNewsLow;
    private void DrawCardWaits(ImDrawListPtr draw, ImGuiViewportPtr view, CardLive? playing, float k) {
        var now = RpClock; if(playing == null) { cardStay = 0; if(cardBackAsk.Length > 0) CardBackPanel(draw, view, k); return; } var g = playing.Game!; var me = CardMe; var keeps = playing.Care; CardWait? asks = null, waits = null; var names = string.Empty; var many = 0; var gone = playing.Keep == null && playing.LostAt > 0 && now - playing.LostAt > CardSide.Blink;
        if(gone && playing.Nobody(me, who => CardThere(who, playing.Key))) { (names, many) = (CardNamed(keeps?.Keeper is { Length: > 0 } by ? by : g.Host), 1); waits = cardAlone; cardAlone.Till = playing.LostAt + CardHeldOn - 2; }
        else if(keeps != null) foreach(var w in keeps.Waits) { if(w.Who == me) continue; if(w.Asked) asks ??= w; else { many++; names += (names.Length > 0 ? " and " : string.Empty) + CardNamed(w.Who); if(waits == null || w.Till < waits.Till) waits = w; } }
        var on = asks != null || waits != null; cardStay += ((on ? 1 : 0) - cardStay) * (1 - MathF.Exp(-Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f) * 11)); if(!on) { cardTakes = false; return; } var a_ = cardIn * SmoothStep(cardStay); cardStayLow = 64; var top = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .165f - (1 - cardStay) * 10 * k);
        if(asks == null) {
            // Waiting for Mira to come back   0:24
            cardTakes = false; var left = Math.Max(0, (int)Math.Ceiling(waits!.Till - now)); var says = $"Waiting for {names} to come back"; var clock = $"{left / 60}:{left % 60:00}"; float size = 15 * k, wide = BubbleWide(says, size) + BubbleWide(clock, 17 * k) + 62 * k, high = 40 * k; var min = top - new Vector2(wide, high) / 2; CardGlass(draw, min, new(wide, high), a_, .62f);
            CardText(draw, says, new(min.X + 20 * k, top.Y - 1 * k), size, new(1, 1, 1, a_), -1); CardText(draw, clock, new(min.X + wide - 20 * k, top.Y - 1 * k), 17 * k, CardWarm with { W = a_ }, 1); var share = Math.Clamp((float)((waits.Till - now) / CardKeeper.Waits), 0, 1); draw.AddRectFilled(new(min.X + 20 * k, min.Y + high - 6 * k), new(min.X + 20 * k + (wide - 40 * k) * share, min.Y + high - 4 * k), ImGui.GetColorU32(CardWarm with { W = .85f * a_ }), k);
            CardText(draw, waits == cardAlone ? "Not everybody here's paired with each other, so nobody can take the table over" : CardStayWhat(g, waits), top + new Vector2(0, high / 2 + 12 * k), 12 * k, CardDim with { W = .8f * a_ }); return;
        }
        // they've had their time
        var name = CardNamed(asks.Who); var seat = g.SeatOf(asks.Who); var bank = asks.Bank; float W = 440 * k, H = (bank ? cardTakes ? 176 : 150 : 132) * k; cardStayLow = H / k + 2; var at = top - new Vector2(W / 2, 20 * k); var mouse = ImGui.GetMousePos(); cardOver |= mouse.X > at.X && mouse.Y > at.Y && mouse.X < at.X + W && mouse.Y < at.Y + H; CardGlass(draw, at, new(W, H), a_, .74f, 20 * k);
        CardText(draw, bank ? $"{name} had the bank, and isn't back yet" : $"{name} isn't back yet", at + new Vector2(22 * k, 24 * k), 17 * k, new(1, 1, 1, a_), -1); var y = CardLines(draw, CardStayAsks(g, asks, seat), at + new Vector2(22 * k, 48 * k), W - 44 * k, 12.5f * k, CardDim with { W = .85f * a_ });
        var bit = cardIsDealer ? 6 : g.SeatOf(me); var said = bit < 0 ? 0 : (asks.Goes >> bit & 1) != 0 ? 1 : (asks.Stays >> bit & 1) != 0 ? 2 : 0; if(cardMe?.Waits(CardWant.Without) == true && said == 0) said = cardStaySaid; var foot = at.Y + H - 26 * k;
        if(bank) {
            var least = CardBankLeast(g); var gil = CardGil(); var can = gil >= least; if(cardTakes) { if(cardTakesBank < least) cardTakesBank = Math.Min(CardBankUsual(g), gil); cardTakesBank = CardSlide(draw, 71, new(at.X + W / 2, foot - 36 * k), W - 60 * k, cardTakesBank, least, Math.Max(least, gil), g.Small, k, a_); CardText(draw, "You play with " + CardRules.Full(cardTakesBank), new(at.X + W / 2, foot - 56 * k), 13.5f * k, new(1, 1, 1, a_)); }
            if(CardPill(draw, cardTakes ? "Take the bank" : "I'll be the bank", new(at.X + 104 * k, foot), 164 * k, k, a_, can, CardWarm, 14, 32)) { if(!cardTakes) (cardTakes, cardTakesBank) = (true, 0); else { cardMe?.Want(CardWant.Bank, 0, cardTakesBank); cardTakes = false; } } if(!can) CardHint(new(at.X + 104 * k, foot), 164 * k, $"You need at least {CardRules.Short(least)} on you for that");
            if(CardPill(draw, cardTakes ? "Back" : "Wait longer", new(at.X + W - 80 * k, foot), 116 * k, k, a_, true, said == 2 ? CardWarm : CardDim, 14, 32)) { if(cardTakes) cardTakes = false; else { cardStaySaid = 2; cardMe?.Want(CardWant.Without, 0, 0, asks.Who); } } if(!cardTakes) CardText(draw, CardStayVotes(g, asks, now), new(at.X + W / 2 + 24 * k, foot), 11.5f * k, CardDim with { W = .8f * a_ });
        } else {
            var go = $"Go on without {name}"; var gw = MathF.Max(164 * k, BubbleWide(go, 14 * k) + 40 * k); if(CardPill(draw, go, new(at.X + 22 * k + gw / 2, foot), gw, k, a_, true, said == 1 ? CardGood : CardWarm, 14, 32)) { cardStaySaid = 1; cardMe?.Want(CardWant.Without, 1, 0, asks.Who); }
            if(CardPill(draw, "Wait longer", new(at.X + W - 80 * k, foot), 116 * k, k, a_, true, said == 2 ? CardGood : CardDim, 14, 32)) { cardStaySaid = 2; cardMe?.Want(CardWant.Without, 0, 0, asks.Who); } CardText(draw, CardStayVotes(g, asks, now), new((at.X + 22 * k + gw + at.X + W - 138 * k) / 2, foot), 11.5f * k, CardDim with { W = .8f * a_ });
        }
        void CardHint(Vector2 on_, float wide, string what) { var m = ImGui.GetMousePos(); if(MathF.Abs(m.X - on_.X) < wide / 2 && MathF.Abs(m.Y - on_.Y) < 16 * k) BubblePill(what, on_ + new Vector2(0, 32 * k), 0, a_, k, false); }
    }
    private float cardStay; private int cardStaySaid; private bool cardTakes; private long cardTakesBank; private readonly CardWait cardAlone = new();
    internal static string CardStayWhat(CardGame g, CardWait w) => w.Bank ? "It's their bank, so it all stands still" : w.Again > 0 ? "Everything of theirs stays where it is" : "Their seat, chips and cards stay theirs";
    internal static string CardStayVotes(CardGame g, CardWait w, double now) { int here = g.Hosted && w.Who != g.Host ? 1 : 0; foreach(var s in g.Seats) if(s is { There: true, Gone: false, Leaves: false }) here++; var goes = BitOperations.PopCount((uint)w.Goes); var stays = BitOperations.PopCount((uint)w.Stays); return w.Bank ? stays > 0 ? $"{stays} of {here} would wait" : string.Empty : goes > 0 ? $"{goes} of {here} go on" : stays > 0 ? $"{stays} of {here} would wait" : $"goes on in {Math.Max(0, (int)Math.Ceiling(w.Till - now))} s"; }
    /// <summary>What it'd mean to go on.</summary>
    internal static string CardStayAsks(CardGame g, CardWait w, int seat) {
        if(w.Bank) return "One of you can be the bank from here. What it came to so far gets written down, and you play on with what's in front of you."; if(seat < 0) return "Going on, the table deals by itself until they're back."; var s = g.Seats[seat]; var has = CardRules.Short(s.Money);
        return g.Kind == CardKind.Poker && s.Plays && s.Money == 0 && g.Stage < CardStage.Show ? "They're all in: this hand's played out with them in it, and what they win is theirs. The next ones are without them." : g.Kind == CardKind.Poker && s.Plays ? $"Going on folds this hand for them. Their seat and {has} stay theirs." : g.Kind == CardKind.Blackjack && s.In && g.Stage is CardStage.Play ? $"Going on, they stand with what they have. Their seat and {has} stay theirs." : $"Going on, the next ones are without them. Their seat and {has} stay theirs.";
    }
    private void CardBackPanel(ImDrawListPtr draw, ImGuiViewportPtr view, float k) {
        if(!cardLives.TryGetValue(cardBackAsk, out var live) || live.Game is not { Closed: false } g || live.Seen != renderFrame) return; float W = 400 * k, H = 116 * k; cardStayLow = 118; var at = view.Pos + new Vector2((view.Size.X - W) / 2, view.Size.Y * .165f - 20 * k); var mouse = ImGui.GetMousePos(); cardOver |= mouse.X > at.X && mouse.Y > at.Y && mouse.X < at.X + W && mouse.Y < at.Y + H; CardGlass(draw, at, new(W, H), 1, .74f, 20 * k); var foot = at.Y + H - 26 * k; var seat = g.SeatOf(CardMe);
        if(cardBankAsk) {
            CardText(draw, $"{CardNamed(g.Host)} has your bank now", at + new Vector2(22 * k, 24 * k), 17 * k, CardWhite, -1); CardText(draw, "You can have it back after this round.", at + new Vector2(22 * k, 50 * k), 12.5f * k, CardDim with { W = .85f }, -1); var least = CardBankLeast(g); var gil = CardGil();
            if(CardPill(draw, "Take it back", new(at.X + 92 * k, foot), 140 * k, k, 1, gil >= least, CardWarm, 14, 32)) { if(cardMe?.Me != CardMe) cardMe = new CardPlayer(CardMe); cardMe!.Want(CardWant.Bank, 0, Math.Min(gil, config.RpCardBank > 0 ? Math.Max(config.RpCardBank, least) : CardBankUsual(g))); (cardGoes, cardGoesTill) = (live.Key, RpClock + 25); cardBackAsk = string.Empty; cardBackNo = live.Key + g.Host; }
            if(CardPill(draw, $"Leave it with {CardNamed(g.Host)}", new(at.X + W - 112 * k, foot), 180 * k, k, 1, true, CardDim, 13, 32)) { cardBackNo = live.Key + g.Host; cardBackAsk = string.Empty; } return;
        }
        if(seat < 0) { cardBackAsk = string.Empty; return; } CardText(draw, "Your seat's still yours", at + new Vector2(22 * k, 24 * k), 17 * k, CardWhite, -1); CardText(draw, $"{CardRules.Short(g.Seats[seat].Money)} in front of you, just as you left it.", at + new Vector2(22 * k, 50 * k), 12.5f * k, CardDim with { W = .85f }, -1);
        if(CardPill(draw, "Sit back down", new(at.X + 98 * k, foot), 152 * k, k, 1, live.Off <= CardJoins + 2, CardWarm, 14, 32)) CardSitsAgain(live, seat, RpClock); if(live.Off > CardJoins + 2) CardText(draw, "Come up to the table", new(at.X + W / 2 + 4 * k, foot), 11.5f * k, CardDim);
        if(CardPill(draw, "Settle up", new(at.X + W - 76 * k, foot), 108 * k, k, 1, true, CardDim, 14, 32)) { if(cardMe?.Me != CardMe) cardMe = new CardPlayer(CardMe); cardMe!.Drop(_ => true); cardMe.Want(CardWant.Leave); (cardGoes, cardGoesTill) = (live.Key, RpClock + 25); cardBackAsk = string.Empty; cardSaidAt = 0; CardForgets(); }
    }
}
