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

// Card tables, in the game: poker and blackjack, a place at them, the hands played. Whoever put the table up keeps it (CardKeeper): their plugin's told what
// each at it would like to do and tells everybody how it stands. It's all on trust: no gil's ever moved by the plugin, it only says who owes whom how much.
/// <summary>The card tables: a place at one, the hand played, who owes whom.</summary>
internal sealed class CardTables(GameParts parts, GameHub games) : Game(parts, games) {
    internal CardWalk Walk { get; } = new(parts, games);
    internal CardWire Wire { get; } = new(parts, games);
    internal CardWheel Wheel { get; } = new(parts, games);
    internal CardBodies Bodies { get; } = new(parts, games);
    internal CardBones Bones { get; } = new(parts, games);
    internal CardCamera Camera { get; } = new(parts, games);
    internal CardButtons Buttons { get; } = new(parts, games);
    internal CardPanel Panel { get; } = new(parts, games);
    internal CardMoves Moves { get; } = new(parts, games);
    internal CardExtrasHud ExtrasHud { get; } = new(parts, games);
    internal CardStayHud StayHud { get; } = new(parts, games);
    internal CardStay Stay { get; } = new(parts, games);
    internal CardHud Hud { get; } = new(parts, games);

    /// <summary>The table you're at. Empty: none.</summary>
    internal string Mine => cardMine;

    internal const float CardSees = 5.5f, CardJoins = 2.4f, CardStays = 1.9f;       // (metres from its edge: what's played there's to be read; near enough to sit down; further off for a while and you've got up)
    internal const double CardLeaves = 8, CardSays = .2; internal const double CardTellsAgain = 6;

    internal sealed class CardLive : CardSide {
        public string Key = string.Empty; public long Item; public bool Mine, Dropped; public string Kept = string.Empty, BankWas = string.Empty; public readonly HashSet<string> Out = new(); public double CareAt;   // (Dropped: whoever's it was didn't come back; Kept, BankWas, Out: what's been said of who keeps it, whose bank it is, who's gone)
        public readonly CardScene Scene = new(); public int Seen; public double SeenAt; public Part[]? Parts; public bool Fair = true, Checked; public int CheckedRound = -1; public byte[]? Print;
        public readonly float[] Peeks = new float[6], Nears = { 1, 1, 1, 1, 1, 1 }; public CardGame? Game => Heard?.Game; public float Off = 99; public int DebtsSeen; public string Me = string.Empty;   // (Me: what you're known by there, while you're at it)
        public readonly CardTable.Fit[] Fits = Enumerable.Repeat(CardTable.FitOf(CardTable.Body.Usual, CardKind.Poker, false), 6).ToArray(); public float Size = 1, FitsAt = 1; public CardKind FitsFor = (CardKind)9;
    }
    internal Dictionary<string, CardLive> cardLives { get; } = new();
    internal CardPlayer? cardMe { get; private set; } internal string cardMine { get; private set; } = string.Empty; internal bool cardSat { get; private set; } internal bool cardIsDealer { get; private set; } private double cardAway; internal double cardAskedAt { get; private set; } internal string cardWarn { get; private set; } = string.Empty; internal double cardWarnAt { get; private set; } = -99;

    internal static string CardKey(RpItem item) => item.Key.Length > 0 ? item.Key : "#" + item.P.Id.ToString(CultureInfo.InvariantCulture);
    internal RpItem? CardItem(string key) { foreach(var i in props.All) if(i.P.Rig.Kind == "cards" && !i.Going && CardKey(i) == key) return i; return null; }
    internal static CardKind CardKindOf(Prop p) => p.Rig.Kind == "board" ? CardKind.Board : p.Type == "rp_roulette" ? CardKind.Roulette : p.Pose == 1 ? CardKind.Blackjack : CardKind.Poker;
    internal static CardFrame CardFrameOf(Prop p) => new(p.Grip.At, p.Grip.Turn, CardTable.HighOf(CardKindOf(p)), p.Size);
    // (who's who there: TablePeople.cs)
    internal string CardMe => Games.People.Me; internal long CardGil() => Games.People.Gil();
    /// <summary>What you may bring to it: all you have on you - or as much as you like, where the chips only keep score.</summary>
    internal long CardPurse(CardLive live) => live.Care?.Extras.Terms.NoGil == true ? CardRules.MostGil : CardGil();
    internal bool CardAround(string who) => Games.People.Around(who);
    private string CardName(string who, bool whole = false) => Games.People.Name(who, whole); internal string CardNamed(string who) => Games.People.Named(who);
    internal void CardWarns(string what) => (cardWarn, cardWarnAt) = (what, RpClock);

    // ---- a table, opened and joined

    /// <summary>(Its owner) Open for whoever wants to play: what's played, with a dealer or by itself, for how much.</summary>
    internal void CardOpen(string key) {
        if(CardItem(key) is not { } item || item.From.Length > 0) return; var live = CardLiveOf(key); var kind = CardKindOf(item.P); var hosted = kind == CardKind.Blackjack || (kind == CardKind.Roulette ? config.RpWheelHosted : config.RpCardHosted); if(hosted && CardBusy is { } busy) { CardWarns(busy); return; } var banked = kind != CardKind.Poker;
        var g = CardGame.Make(kind, hosted, config.RpCardMin, config.RpCardMost, config.RpCardBig, config.RpCardSecs); var gil = config.RpCardPlays == CardTerms.OnlyDares ? CardRules.MostGil : CardGil(); g.Opens(live.Keep?.Game.No + 1 ?? 1, CardMe, gil); if(Stay.cardRests.Length > 0 && Stay.cardRests != key && hosted) { CardWarns("You're on a break from another table. Settle up there first."); return; }
        // (what was still owed from before stays written down)
        if(live.Keep != null) g.Debts.AddRange(live.Keep.Game.Debts.Where(d => !d.Got));
        if(banked) { var least = CardBankLeast(g); var bank = Math.Min(config.RpCardBank > 0 ? config.RpCardBank : CardBankUsual(g), gil); if(bank < least) { CardWarns($"You need at least {CardRules.Short(least)} on you to be the bank at these stakes."); return; } g.BankIs(bank); }
        if(hosted) { var fit = CardTable.FitAt(item.P.Size, Bodies.CardBodyOf(SelfActor()?.Address ?? 0), kind, banked); if(!fit.Sits) { CardWarns(CardTooBig(fit, banked)); return; } }
        live.Opens(g, hosted, CardMe); live.Keep!.Care.Extras.Agrees(g, CardTerms.Of(config)); live.Kept = CardMe; cardMe ??= new CardPlayer(CardMe); if(hosted) { if(cardMine.Length > 0 && cardMine != key) CardGetUp(); CardIsAt(key, true); }
        Wire.CardTells(live);
    }
    /// <summary>What whoever's played against has to have on them, at least and as a rule: three of the highest bets at blackjack; at roulette what the highest on a number pays.</summary>
    internal static long CardBankLeast(CardGame g) => g.Kind == CardKind.Roulette ? g.Top * 36 : g.Top * 3;
    internal static long CardBankUsual(CardGame g) => g.Kind == CardKind.Roulette ? g.Top * 180 : g.Top * 20;
    internal static string CardTooBig(CardTable.Fit fit, bool deals) => fit.How == CardTable.How.TooSmall ? "You're too small for this table: you wouldn't see over it, not even on the tallest stool." : deals ? "You're too tall to deal at this table." : "You're too tall for this table, even sat on the floor.";
    internal CardLive CardLiveOf(string key) => cardLives.TryGetValue(key, out var live) ? live : cardLives[key] = new CardLive { Key = key };

    /// <summary>One game at a time: what you've to leave first. Null: nothing.</summary>
    internal string? CardBusy => Games.Pool.poolMine.Length > 0 ? "You're in a game of pool. Leave that first." : Games.Boards.boardMine.Length > 0 ? "You're at a board. Get up from that first." : Games.Races.raceMine.Length > 0 ? "You're in a race. Get out of the kart first." : null;
    /// <summary>Sits down there, with so much. What's said if they can't.</summary>
    internal void CardJoin(string key, int place, long money) {
        if(CardItem(key) is not { } item || CardLiveOf(key).Game is not { } g || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out _)) return; var own = CardFrameOf(item.P).Own(at);
        if(CardTable.Off(g.Kind, new(own.X, own.Y)) * item.P.Size > CardJoins) { CardWarns("Come up to the table."); return; }
        var watch = g.AutomaticWheel && g.Host == CardMe && !g.Closed;
        var fit = CardTable.FitAt(item.P.Size, Bodies.CardBodyOf(me.Address), g.Kind, watch); if(!fit.Sits) { CardWarns(CardTooBig(fit, watch)); return; }
        if(Mounted(me.Address)) { CardWarns("Get off your mount first."); return; } if(CardBusy is { } busy) { CardWarns(busy); return; }
        // The bank can observe from the dealer spot without occupying a betting seat or enabling manual spins.
        if(watch) {
            if(cardMine.Length != 0) return;
            cardMe ??= new CardPlayer(CardMe);
            CardIsAt(key, true); Hud.CardLeavesNot();
            return;
        }
        if(Stay.cardRests == key) { Stay.CardSitsAgain(CardLiveOf(key), g.SeatOf(CardMe)); return; } if(Stay.cardRests.Length > 0) { CardWarns("You're on a break from another table. Settle up there first."); return; }
        if(CardPurse(CardLiveOf(key)) < money) { CardWarns("You don't have that much on you."); return; } if(money < g.Min) { CardWarns($"You need at least {CardRules.Short(g.Min)}."); return; }
        if(cardMine.Length > 0 && cardMine != key) CardGetUp(); if(cardMe?.Me != CardMe) cardMe = new CardPlayer(CardMe);
        // (nearest of the free ones, if none's been picked)
        if(place < 0) { var least = 99f; for(var i = 0; i < g.Seats.Length; i++) if(!g.Seats[i].There && Vector2.Distance(CardTable.At(g.Kind, g.Hosted, i).Seat, new(own.X, own.Y)) is var far && far < least) (least, place) = (far, i); }
        if(place < 0 && g.Room > 0) place = 99;   // (all of them somebody's, but one of those has gone: that seat, whoever keeps the table frees it)
        if(place < 0) { CardWarns("It's full."); return; }
        var you = CardYou(); you.Drop(_ => true); you.Want(CardWant.Sit, place, money); CardWaitsFor(key, false);
    }
    /// <summary>Gets up. What's between them and the others is written down by the table; the dealer's going closes it.</summary>
    internal void CardGetUp() {
        Hud.CardLeavesNot();
        if(cardMine.Length == 0) return; if(cardLives.TryGetValue(cardMine, out var live)) {
            if(cardIsDealer) { if(live.Keep is { } keep && !keep.Game.AutomaticWheel) CardCloses(live, keep); }
            else if(live.Keep != null) { live.Keep.Game.Leave(CardMe); live.Keep.Game.Changed(); Wire.CardTells(live); }
            else if(cardMe != null) { cardMe.Drop(_ => true); cardMe.Want(CardWant.Leave); CardGoesFrom(cardMine); }
        }
        CardNotAt(); Wire.Soon();
    }
    internal string cardGoes { get; private set; } = string.Empty; internal double cardGoesTill { get; private set; }            // (got up from there: said till it's heard)
    internal void CardGoesFrom(string key) => (cardGoes, cardGoesTill) = (key, RpClock + 25);
    /// <summary>(It's been heard, or long enough) that's behind you.</summary>
    internal void CardGone() { cardGoes = string.Empty; if(cardMine.Length == 0) cardMe?.Drop(_ => true); }

    // ---- where you are with it
    /// <summary>At that one, not sat down yet.</summary>
    internal void CardIsAt(string key, bool deals) => (cardMine, cardIsDealer, cardSat, cardAway) = (key, deals, false, 0);
    /// <summary>...and the table's still to say yes.</summary>
    internal void CardWaitsFor(string key, bool deals) { CardIsAt(key, deals); (cardAskedAt, cardWarn) = (RpClock, string.Empty); }
    internal void CardNotAt() { (cardMine, cardIsDealer, cardSat) = (string.Empty, false, false); Camera.CardLook(false); }
    internal void CardSits(bool sat) => cardSat = sat;
    /// <summary>Whether you've been off for so long that you've left it.</summary>
    internal bool CardOff(bool off, float dt) { cardAway = off ? cardAway + dt : 0; return cardAway > CardLeaves; }
    /// <summary>What you say to a table, as whoever you are now.</summary>
    internal CardPlayer CardYou() => cardMe?.Me == CardMe ? cardMe! : cardMe = new CardPlayer(CardMe);
    /// <summary>...as it was before the game went.</summary>
    internal void CardWere(CardPlayer you) => cardMe = you;
    private void CardCloses(CardLive live, CardKeeper keep) { CardEnds(keep.Game); Wire.CardTells(live); }
    /// <summary>Over: a hand that's on doesn't count, everybody has their bets back; what it all came to is written down.</summary>
    internal static void CardEnds(CardGame g) {
        if(g.Kind == CardKind.Poker) { if(!g.Quiet) g.PokerVoid(); } else foreach(var s in g.Seats) { if(s.In || s.Bets[0] > 0) { s.Money += s.Bets[0] + s.Bets[1]; s.Bets[0] = s.Bets[1] = 0; s.Lays.Clear(); } }
        g.SettleAll(); g.Between(); g.Closes();
    }
    internal const double CardLost = 20;                          // (seconds: not there any more)
    /// <summary>A table that's gone while you were at it - whoever put it up left, crashed, went elsewhere. Everybody works out for themselves what it came to, from what they heard last: all the same.</summary>
    internal void CardOrphaned(CardLive live) {
        var mine = live.Key == cardMine || live.Key == cardGoes || live.Key == Stay.cardRests; if(live.Key == Stay.cardRests) Stay.CardRestsNoMore(); CardGame? g = null;
        // (somebody's still there who keeps it on: it isn't over, only you aren't at it any more)
        if(mine && !live.Dropped && Stay.CardLeftThem(live)) { if(live.Key == cardMine) { CardNotAt(); } if(live.Key == cardGoes) cardGoes = string.Empty; return; }
        if(live.Keep is { Game.Closed: false } keep) { CardCloses(live, keep); g = live.Game; }
        else if(mine && live.Me.Length > 0 && CardHeard.Of(live.Line)?.Game is { Closed: false } last && last.SeatOf(live.Me) >= 0) { last.Debts.OnlyCounts(live.Care?.Extras.Terms.NoGil ?? false); CardEnds(last); g = last; }
        if(g != null) { if(g.No == live.DebtsSeen) g.Changed(); CardOwes(live, g); CardWarns(live.Keep != null ? "Your table's gone, so it's closed. What it came to is written down." : "The table's gone: whoever put it up isn't here any more. A hand that was on doesn't count, the rest is written down."); }
        if(live.Key == cardMine) { CardNotAt(); } if(live.Key == cardGoes) cardGoes = string.Empty;
    }

    // ---- going on

    /// <summary>(The UI, every frame.)</summary>
    internal void CardStep(float dt) {
        if(props.Count == 0 && cardLives.Count == 0) { if(TableTops.All.Count > 0) CardTops(); if(cardMine.Length > 0) { CardNotAt(); } if(Bodies.cardSits.Count > 0) Bodies.CardSitters(SelfActor()?.Address ?? 0, dt, RpClock); return; } var now = RpClock; var frame = renderFrame; var me = SelfActor()?.Address ?? 0; Vector3 at = default; var there = me != 0 && Root(me, out at, out _, out _);
        foreach(var item in props.All) if(item.P.Rig.Kind == "cards" && !item.Going && item.P.Placed) {
            var live = CardLiveOf(CardKey(item)); (live.Item, live.Seen, live.SeenAt, live.Mine) = (item.P.Id, frame, now, item.From.Length == 0); var own = CardFrameOf(item.P).Own(at); live.Off = there ? CardTable.Off(CardKindOf(item.P), new(own.X, own.Y)) * item.P.Size : 99; if(live.Size != item.P.Size) { live.Size = item.P.Size; live.Scene.Anew(); }
            // (turned into the other kind, with nobody at it: closed till it's opened again)
            if(live.Keep is { } keep && keep.Game.Kind != CardKindOf(item.P)) { if(keep.Game.Taken == 0) { keep.Game.Closes(); Wire.CardTells(live); live.Shuts(); } }
        }
        CardTops(); Wire.CardHears(now); List<string>? gone = null;
        foreach(var (key, live) in cardLives) {
            if(now - live.SeenAt > (live.Dropped ? .5 : live.Mine ? 4 : CardLost)) { (gone ??= new()).Add(key); continue; } if(live.Seen != frame || !props.Find(live.Item, out var on)) continue;   // (gone, in a loading screen: no bone update that'd count on)
            if(live.Keep is { } keep && !keep.Game.Closed) { if(now - live.CareAt > .25) keep.Hears(CardMe, Wire.CardHeardHere(key)); keep.Step(now, who => Stay.CardIsThere(who, key, keep.Game), Stay.CardOnline(keep.Game), Games.People.Elsewhere, Games.People.Afk); if(keep.Game.No != live.Game?.No || live.Line.Length == 0 || now - live.CareAt > .25 && keep.SayCare(now) != live.CareLine) Wire.CardTells(live); else if(now - live.CareAt > .25) live.CareAt = now; if(on is { Whose.Caught: > 0 }) Stay.CardMinds(on, keep.Care.First == CardMe ? string.Empty : keep.Care.First); }
            else if(on != null && live.Game is { } its) Stay.CardNext(live, on, its, now);
            // (whoever put it up has it again: theirs to move and to put away)
            if(on is { From.Length: > 0, Whose.Caught: 0 } && live.Care is { } care && care.First == CardMe && care.Keeper != CardMe && live.Off < 14 && now - live.HeardAt < 5) Stay.CardMinds(on, string.Empty);
            if(live.Game is { } g) { Stay.CardComesBack(live, g, now); Stay.CardNewsOf(live, g); Wire.CardMineAt(live, g, now); if(live.Off < 14) CardShown(live, g, dt, now); CardOwes(live, g); }
        }
        if(gone != null) foreach(var key in gone) { CardOrphaned(cardLives[key]); cardLives.Remove(key); }
        if(me == 0 || !there) return; Walk.CardSelf(me, at, dt, now); Bodies.CardSitters(me, dt, now); Stay.CardRemembers(now);
    }
    /// <summary>Whether one of the pairs is here, and says so: at that table.</summary>
    internal bool CardThere(string who, string key) { foreach(var r in pairs.All) if(r.Owner != 0 && r.Games.Cards is { } said && said.Key == key && Environment.TickCount64 - r.Games.CardTick < CardSide.Silent * 1000 && CardLetters.Ident(r.Ident) == who) return true; return false; }
    /// <summary>How far the others at it have heard.</summary>
    internal int CardOthersNo(string key) { var most = 0; foreach(var r in pairs.All) if(r.Owner != 0 && r.Games.Cards is { } said && said.Key == key && Environment.TickCount64 - r.Games.CardTick < 6000) most = Math.Max(most, said.No); return most; }
    internal const float CardGivesUp = 1.2f;   // (seconds without getting on)

    internal const float CardLoud = .9f, CardHeardTo = 11;        // (metres from the camera)
    /// <summary>The table you're sat at: not lit, nothing to click on it. (Its menu: a right click on the strip)</summary>
    internal bool CardMineIs(RpItem item) => cardMine.Length > 0 && item.P.Rig.Kind == "cards" && cardMine == CardKey(item);
    /// <summary>Opened, or somebody's still at it: it stays where it is.</summary>
    internal bool CardPlayed(RpItem item) => item.P.Rig.Kind == "cards" && (CardMineIs(item) || cardLives.TryGetValue(CardKey(item), out var live) && live.Game is { Closed: false } g && (g.Taken > 0 || g.Hosted));
    /// <summary>What lies there, on its way: and what's heard of it.</summary>
    private void CardShown(CardLive live, CardGame g, float dt, double now) {
        var seat = g.SeatOf(CardMe); var mine = live.Key == cardMine && cardMe != null && live.Heard != null ? cardMe.Cards(live.Heard) : null; Array.Clear(live.Peeks); foreach(var s in Bodies.cardSits.Values) if(s.Key == live.Key && s.Seat is >= 0 and < 6) live.Peeks[s.Seat] = s.Peeks;
        for(var i = 0; i < 6; i++) live.Nears[i] = live.Fits[i].Near; live.Scene.Step(g, seat, mine, live.Peeks, dt, now, live.Nears); var item = props.At(live.Item); var table = CardFrameOf(item.P); var many = 0;
        foreach(var (what, on, loud) in live.Scene.Noises) if(many++ < 4 && live.Off < 9) PlaySound(what switch { CardNoise.Slide => "rp_card_slide", CardNoise.Flip => "rp_card_flip", CardNoise.Chip => "rp_chip", CardNoise.Chips => "rp_chips", CardNoise.Knock => "rp_card_knock", CardNoise.Shuffle => "rp_card_shuffle", CardNoise.Ball => "rp_wheel_tick", CardNoise.Roll => "rp_wheel_roll", _ => "rp_card_tap" }, table.World(on, .02f), loud * CardLoud, far: CardHeardTo, source: (nint)item.P.Owner);
        live.Scene.Noises.Clear();
        foreach(var s in Bodies.cardSits.Values) if(s.Key == live.Key && s.Seat < 0) foreach(var (to, wait, _) in live.Scene.Dealt) if(s.Throws.Count < 40) s.Throws.Add((now + wait, to)); live.Scene.Dealt.Clear();
    }

    // ---- who owes whom: kept here too, till it's paid - whatever becomes of the table

    internal void CardOwes(CardLive live, CardGame g) {
        if(live.Off < 14 && renderFrame % 30 == 0) { if(g.Hosted || g.Kind == CardKind.Roulette) Games.People.Meets(g.Host); foreach(var q in g.Seats) if(q.There) Games.People.Meets(q.Who); }   // (while they're there: who it was, if they go)
        if(g.No == live.DebtsSeen) return; live.DebtsSeen = g.No; var me = CardMe is { Length: > 0 } now ? now : live.Me; if(me.Length > 0) Games.Owes.Reads(live.Key, g.Debts, me, live.Key == cardMine || live.Off < 12);
    }
    /// <summary>Paid, or got: told the table it's from if that's still there.</summary>
    internal void CardPaid(string who, bool mine, string table) {
        foreach(var live in cardLives.Values) if((table.Length == 0 || live.Key == table) && live.Game is { } g && g.Debts.Exists(d => !d.Got && (mine ? d.From == CardMe && d.To == who : d.To == CardMe && d.From == who))) {
            if(cardMe?.Me != CardMe) cardMe = new CardPlayer(CardMe); var what = mine ? CardWant.Paid : CardWant.Got;
            if(live.Keep != null) { g = live.Keep.Game; g.Debts.Paid(CardMe, who, !mine); g.Changed(); Wire.CardTells(live); } else { cardMe!.Want(what, 0, 0, who); if(cardMine.Length == 0) (cardGoes, cardGoesTill) = (live.Key, RpClock + 10); }
        }
    }

    internal bool CardStirs(RpItem item) => cardLives.TryGetValue(CardKey(item), out var live) && (live.Scene.Stirs || live.Parts == null || live.Game is { Closed: false, Taken: > 0 });   // (a game on at it: not left alone, nor made into a plain one)

    // ---- put up

    internal static readonly string[] RpCardPoses = { "Poker", "Blackjack" };
    internal static readonly string[] RpCardTips = { "Up to six, or five and a dealer. Texas hold'em, no limit.", "Five against the dealer: you, for whoever put it up deals." };
    internal static readonly string[] RpCardDyes = { "Cloth", "Wood", "Leather", "Metal" };
    internal static readonly (string Name, string Dyes)[] RpCardSets = {
        ("Green", "1b5a3f3b1f141c1719c9a562"), ("Wine", "6d1b2b2a18141b1517c9a562"), ("Blue", "1e4478241813161a22b9bec6"), ("Pink", "e07ba4efe6dcf6b9ccd9a441"), ("Lilac", "7356ab231c2a2a2033c3b1ea"), ("Black", "1c1d21171415100f11c9a562"), ("Cream", "c7b48f8a5f3d5a3a28d9a441"),
    };
    private void CardTops() { var many = 0; foreach(var i in props.All) if(On(i)) many++; var tops = TableTops.All; var same = many == tops.Count; if(same) { var n = 0; foreach(var i in props.All) if(On(i)) same &= tops[n++] == (CardFrameOf(i.P), CardKindOf(i.P), i.P.Id); } if(!same) TableTops.Are(props.All.Where(On).Select(i => (CardFrameOf(i.P), CardKindOf(i.P), i.P.Id)).ToArray()); bool On(RpItem i) => i.P.Rig.Kind == "cards" && !i.Going && i.P.Placed && !its.Placed.Sliding(i.P.Id) && !its.Placed.Placing(i.P.Id); }
    /// <summary>(Its menu) Closed; how you'd like it.</summary>
    internal void CardMenu(RpItem item, nint me) {
        var live = CardLiveOf(CardKey(item)); var mine = item.From.Length == 0;
        if(mine && live.Keep is { Game.Closed: false } keep && ImGui.MenuItem("Close table and settle bets")) { if(cardMine == live.Key && cardIsDealer && !keep.Game.AutomaticWheel) CardGetUp(); else { CardCloses(live, keep); if(cardMine == live.Key) CardGetUp(); } }
        Look.PanelHeading("Player", Dalamud.Interface.FontAwesomeIcon.User, 234 * UiScale);
        if(UiToggle("Walk to seat", ref config.RpCardWalks)) Save();
        if(UiToggle("First person", ref config.RpCardEye)) {
            config.RpCardAbove = false;
            Save();
            if(cardMine.Length > 0) Camera.CardLook(config.RpCardEye);
        }
        if(UiToggle("Top down", ref config.RpCardAbove)) {
            if(config.RpCardAbove) config.RpCardEye = false;
            Save();
            if(cardMine.Length > 0) Camera.CardLook(config.RpCardEye, config.RpCardAbove);
        }
    }
}
