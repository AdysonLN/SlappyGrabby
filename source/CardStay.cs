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
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// Somebody at a card table drops out: a crash, the line gone, whoever put it up too. The table stays, somebody who's still there keeps it on (CardCare.cs says who),
// their seat, chips and cards wait for them. What's shown of it: who's being waited for, the question after half a minute, their way back to their seat.
/// <summary>A card table goes on when somebody's gone from it: who takes it over, your seat kept for when you're back.</summary>
internal sealed class CardStay(GameParts parts, GameHub games) : Game(parts, games) {
    internal const double CardHeldOn = 33;                        // (seconds a table whose owner's gone stays without anybody taking it over)
    internal bool CardOnline(CardGame g) => its.Roster.Uid.Length > 0 || g.Taken == 0;
    internal bool CardIsThere(string who, string key, CardGame g) => who == Games.Cards.CardMe || Games.Cards.CardThere(who, key) || g.Banked && !g.Hosted && who == g.Host && Games.Cards.CardAround(who);

    // ---- the table itself: whose it is doesn't matter for a while

    /// <summary>A table whose owner isn't there any more, a game on at it: it stays, mine to hold up till somebody has it again.</summary>
    internal bool CardCatches(RpItem item) {
        if(item.P.Rig.Kind != "cards" || item.Going || !item.P.Placed || item.From.Length == 0 || !Games.Cards.cardLives.TryGetValue(CardTables.CardKey(item), out var live) || live.Game is not { Closed: false } g || g.Taken == 0 || live.Off > 14) return false;
        if(item.Whose.Caught == 0) { if(SelfActor() is not { } me || !CardHandsTo(item, me.Address)) return false; item.Whose.Catch(); } if(RpClock - item.Whose.Caught < CardHeldOn) return true; live.Dropped = true; return false;
    }
    private bool CardHandsTo(RpItem item, nint to) {
        if(props.Scene is not { } scene || !RpTrack(to)) return false; var (had, was) = ((nint)item.P.Owner, item.Slot); if(had == to) return true; var slot = props.FreeSlot(to); if(slot == 0 || !scene.Adopt(item.P.Id, to)) return false;
        its.Loose.LooseMoves((had, was), (to, slot)); its.Hands.RpForgetEdit(item.P.Id); (item.Slot, item.Near) = (slot, true); return true;
    }
    /// <summary>(As a pair's props are gone through) one of those is theirs now: that one, not a second.</summary>
    internal RpItem? CardCaughtBy(RemotePlayer remote, RpSaid said) {
        if(said.Key.Length == 0 || said.Side >= 0) return null; foreach(var item in props.All) {
            if(item.Whose.Caught == 0 || item.Key != said.Key || item.Going || item.P.Type != said.Type || !CardHandsTo(item, remote.Owner)) continue;
            item.Whose.Handed(string.Empty); its.Hands.RpForgetEdit(item.P.Id); return item;   // (theirs from here on: RpSync.cs)
        }
        return null;
    }
    /// <summary>Mine, as far as everybody's told: minded for whoever put it up (nobody), or mine again.</summary>
    internal void CardMinds(RpItem item, string whose) {
        if(SelfActor() is not { } me || !CardHandsTo(item, me.Address)) return; item.Whose.Is(string.Empty, 0); item.Whose.Handed(whose); (item.Touched, item.Host) = (item.Touched + 1, its.Keys.Host); its.Owners.RpNote(item.Key, (item.Touched, item.Host));
    }
    /// <summary>(Before the props of whoever isn't here any more are taken away)</summary>
    internal void CardCatchThem() { foreach(var item in props.All) if(item.P.Rig.Kind == "cards" && item.From.Length > 0 && !ObjectAlive((nint)item.P.Owner)) CardCatches(item); }

    // ---- who keeps it

    /// <summary>(Each frame, a table here that isn't mine to keep) whether it's to be, now.</summary>
    internal void CardNext(CardTables.CardLive live, RpItem item, CardGame g, double now) {
        var me = Games.Cards.CardMe; if(me.Length == 0) return; if(live.Due(me, Games.Cards.CardAround, who => Games.Cards.CardThere(who, live.Key), CardOnline(g), now, Games.Cards.CardOthersNo(live.Key))) CardTakesOver(live, item, now);
    }
    private void CardTakesOver(CardTables.CardLive live, RpItem item, double now) {
        var (back, was) = (live.LostAt == 0, live.Care?.Keeper ?? string.Empty); if(!live.Takes(Games.Cards.CardMe, Games.Cards.cardMe, now) || live.Keep is not { } keep) return; var g = keep.Game; live.Kept = Games.Cards.CardMe;
        if(g.Host == Games.Cards.CardMe && g.Hosted && Games.Cards.cardMine != live.Key) { if(Games.Cards.cardMine.Length > 0) Games.Cards.CardGetUp(); Games.Cards.CardIsAt(live.Key, true); }
        Games.Cards.Wire.CardTells(live); if(!back) CardNews(g.Banked && g.Host == was ? $"{Games.Cards.CardNamed(was)}'s gone. It all stays as it is for now." : $"{Games.Cards.CardNamed(was)}'s gone. You keep the table for now.");
    }
    /// <summary>What there's to be said as somebody else keeps it; whoever's back.</summary>
    internal void CardNewsOf(CardTables.CardLive live, CardGame g) {
        if(live.Key != Games.Cards.cardMine) { live.Kept = live.Care?.Keeper ?? string.Empty; live.Out.Clear(); foreach(var s in g.Seats) if(s.There && s.Gone) live.Out.Add(s.Who); return; }
        if(live.Care is { Keeper.Length: > 0 } care && care.Keeper != live.Kept) { if(live.Kept.Length > 0 && care.Keeper != Games.Cards.CardMe && (g.SeatOf(live.Kept) is >= 0 and var i && g.Seats[i].Gone || g.Host == live.Kept)) CardNews(g.Banked && g.Host == live.Kept ? $"{Games.Cards.CardNamed(live.Kept)}'s gone. It all stays as it is for now." : $"{Games.Cards.CardNamed(live.Kept)}'s gone. {Games.Cards.CardNamed(care.Keeper)} keeps the table for now."); live.Kept = care.Keeper; }
        foreach(var s in g.Seats) if(s.There) { if(s.Gone) live.Out.Add(s.Who); else if(live.Out.Remove(s.Who) && s.Who != Games.Cards.CardMe) CardNews($"{Games.Cards.CardNamed(s.Who)}'s back."); }
        if(g.Banked && live.BankWas.Length > 0 && live.BankWas != g.Host) CardNews(g.Host == Games.Cards.CardMe ? "It's your bank now. What it came to before is written down." : $"{Games.Cards.CardNamed(g.Host)} has the bank now. What it came to before is written down."); live.BankWas = g.Banked ? g.Host : string.Empty;
    }
    internal string cardNews { get; private set; } = string.Empty; internal double cardNewsAt { get; private set; } = -99; internal void CardNews(string what) => (cardNews, cardNewsAt) = (what, RpClock);

    // ---- a break: up from your seat, and it stays yours

    /// <summary>The table you've got up from for a while. Empty: none.</summary>
    internal string cardRests { get; private set; } = string.Empty;
    /// <summary>Up, sat out: whoever keeps the table's still told that you're about, an older version too.</summary>
    internal void CardRest() {
        if(Games.Cards.cardIsDealer || Games.Cards.cardMine.Length == 0 || !Games.Cards.cardLives.TryGetValue(Games.Cards.cardMine, out var live) || live.Game?.SeatOf(Games.Cards.CardMe) is null or < 0) return;
        Games.Cards.CardYou().Want(CardWant.Away, 1); cardRests = Games.Cards.cardMine; Games.Cards.CardNotAt(); Games.Cards.Wire.Soon(); CardNews("Your seat and your chips stay here.");
    }
    internal void CardRestsNoMore() => cardRests = string.Empty;
    /// <summary>Not back: what it came to is settled.</summary>
    internal void CardRestEnds(CardTables.CardLive live) { var you = Games.Cards.CardYou(); you.Drop(_ => true); you.Want(CardWant.Leave); Games.Cards.CardGoesFrom(live.Key); CardRestsNoMore(); CardAsksNoMore(); Games.Cards.Wire.Soon(); CardForgets(); }

    // ---- back again

    internal string cardBackAsk { get; private set; } = string.Empty; private string cardBackNo = string.Empty; internal bool cardBankAsk { get; private set; } private CardWas? cardSaved; private bool cardWasRead;
    /// <summary>What was on when the game went: on your own computer only, so that it's yours again after a crash. Your two cards are in it - nobody else's.</summary>
    internal sealed class CardWas { public string Me = string.Empty, Key = string.Empty, Player = string.Empty, Bank = string.Empty; public Dictionary<string, string> Names = new(); public DateTime At; }
    internal static string CardWasFile => Path.Combine(Interface.GetPluginConfigDirectory(), "card_seat.json"); private double cardWasAt; private string cardWasOf = string.Empty; internal Task? cardWasTask { get; private set; }

    internal void CardAsksNoMore() => cardBackAsk = string.Empty;
    /// <summary>The bank's to stay with whoever has it: not asked again.</summary>
    internal void CardLeavesBank(CardTables.CardLive live, CardGame g) { cardBackNo = live.Key + g.Host; CardAsksNoMore(); }
    /// <summary>A seat of yours at a table that you aren't at: you've come back. Straight to it while they wait for you, else you're asked.</summary>
    internal void CardComesBack(CardTables.CardLive live, CardGame g, double now) {
        if(cardRests == live.Key) { if(g.Closed || g.SeatOf(Games.Cards.CardMe) < 0) { CardRestsNoMore(); if(g.Closed) CardNews("The table's closed. What it came to is written down."); } return; }
        if(Games.Cards.cardMine.Length > 0 || Games.Cards.cardGoes == live.Key || g.Closed || Games.Cards.CardMe is not { Length: > 0 } me) { if(cardBackAsk == live.Key) cardBackAsk = string.Empty; return; } var seat = g.SeatOf(me); var bank = g.Host == me && live.Keep == null && (g.Hosted || g.Banked);
        if(seat < 0 && !bank) { if(cardBackAsk == live.Key && !cardBankAsk) cardBackAsk = string.Empty; if(g.Banked && live.Keep == null && live.Care?.First == me && live.Off < CardTables.CardSees && cardBackNo != live.Key + g.Host) (cardBackAsk, cardBankAsk) = (live.Key, true); return; } if(seat >= 0 && g.Seats[seat].Leaves) return;
        if(CardWasThere(me) is { } was && was.Key == live.Key) { if(CardPlayer.Kept(was.Player) is { } mine && mine.Me == me) Games.Cards.CardWere(mine); if(was.Bank.Length > 0) live.Banks(was.Bank); foreach(var (who, name) in was.Names) Games.People.Remember(who, name); cardSaved = null; }
        if(seat < 0 && !g.Hosted) return;                        // (a wheel that spins by itself, your bank: you needn't be at it. It's given back by itself)
        if(seat < 0 && Games.Cards.CardBusy != null) return; if(live.Care?.Of(me) != null && live.Off < 8 && Games.Cards.CardBusy == null || seat < 0) CardSitsAgain(live, seat); else if(live.Off < 14) (cardBackAsk, cardBankAsk) = (live.Key, false);
    }
    internal void CardSitsAgain(CardTables.CardLive live, int seat) {
        if(Games.Cards.CardBusy is { } busy) { Games.Cards.CardWarns(busy); return; }
        var you = Games.Cards.CardYou(); if(cardRests == live.Key) { you.Want(CardWant.Away, 0); CardRestsNoMore(); } Games.Cards.CardWaitsFor(live.Key, seat < 0); Games.Cards.Wire.Soon(); CardAsksNoMore(); live.Me = Games.Cards.CardMe; CardNews(seat < 0 ? "You're back. They kept the table for you." : "You're back. Your seat's still yours.");
    }
    private CardWas? CardWasThere(string me) {
        if(!cardWasRead) { cardWasRead = true; try { if(File.Exists(CardWasFile) && JsonSerializer.Deserialize<CardWas>(File.ReadAllText(CardWasFile), new JsonSerializerOptions { IncludeFields = true }) is { } was && DateTime.UtcNow - was.At < TimeSpan.FromHours(3)) cardSaved = was; } catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException) { } }
        return cardSaved?.Me == me ? cardSaved : null;
    }
    /// <summary>(Now and then, while you're at one, or it's your bank)</summary>
    internal void CardRemembers(double now) {
        if(now - cardWasAt < 2 || cardWasTask is { IsCompleted: false }) return; cardWasAt = now; CardTables.CardLive? at = null; if((Games.Cards.cardMine.Length > 0 ? Games.Cards.cardMine : cardRests) is { Length: > 0 } yours) Games.Cards.cardLives.TryGetValue(yours, out at); else foreach(var l in Games.Cards.cardLives.Values) if(l.Keep is { Game: { Banked: true, Closed: false, Taken: > 0 } }) at = l;
        if(at?.Game is not { Closed: false } g || Games.Cards.CardMe.Length == 0) { if(cardWasOf.Length > 0) { cardWasOf = string.Empty; CardForgets(); } return; }
        var of = $"{at.Key}|{g.Round}|{(int)g.Stage}|{at.Heard?.Now?.Id}|{at.Heard?.Next?.Id}|{at.Heard?.Next?.Pass}|{at.Heard?.Next?.HasPack}|{at.Heard?.Now?.HasCards}|{at.Keep?.BankKeeps?.At}|{g.Taken}"; if(of == cardWasOf) return; cardWasOf = of;
        var was = new CardWas { Me = Games.Cards.CardMe, Key = at.Key, Player = Games.Cards.cardMe?.Keep() ?? string.Empty, Bank = at.Keep?.BankKeeps?.Say() ?? string.Empty, At = DateTime.UtcNow }; foreach(var s in g.Seats) if(s.There && Games.People.WasCalled(s.Who) is { } name) was.Names[s.Who] = name; if(g.Host.Length > 0 && Games.People.WasCalled(g.Host) is { } hosts) was.Names[g.Host] = hosts;
        var to = CardWasFile; cardWasTask = Background.Surely("a card table remembered", () => { try { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.WriteAllText(to + ".new", JsonSerializer.Serialize(was, new JsonSerializerOptions { IncludeFields = true })); File.Move(to + ".new", to, true); } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { } });
    }
    /// <summary>(The plugin's going) now, and it's waited for.</summary>
    internal void CardRemembersNow() { (cardWasAt, cardWasOf) = (-9, string.Empty); CardRemembers(RpClock); cardWasTask?.Wait(500); }
    internal void CardForgets() { cardSaved = null; var to = CardWasFile; cardWasTask = Background.Surely("a card table forgotten", () => { try { File.Delete(to); } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { } }); }

    /// <summary>Gone from there with the game still on, and somebody's there to keep it: what you had to do with it is theirs to say. Between two hands it's plain already.</summary>
    internal bool CardLeftThem(CardTables.CardLive live) {
        if(live.Care is not { Next.Count: > 0 } care || CardHeard.Of(live.Line)?.Game is not { Closed: false } last) return false; var me = live.Me.Length > 0 ? live.Me : Games.Cards.CardMe; last.Debts.OnlyCounts(care.Extras.Terms.NoGil); var seat = last.SeatOf(me); if(!care.Next.Exists(n => n != me) && care.Keeper == me) return false;
        if(last.Host == me && last.Banked || seat >= 0 && last.Seats[seat].In && !last.Quiet) { CardNews("You've left the table in the middle of it. What it came to shows up once you meet one of them again."); return true; }
        if(seat >= 0) { last.Leave(me); last.Changed(); Games.Cards.CardOwes(live, last); CardNews("You've left the table. What it came to is written down."); } return true;
    }
}
