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
using CardOwe = GrabbySlappy.Plugin.CardOwe;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// Card tables, in the game: poker and blackjack, a place at them, the hands played. Whoever put the table up keeps it (CardKeeper): their plugin's told what
// each at it would like to do and tells everybody how it stands. It's all on trust: no gil's ever moved by the plugin, it only says who owes whom how much.
internal sealed partial class CardTables(GameParts parts) : Game(parts) {
    // ---- what the props ask (Games.cs)
    internal override bool Has(string kind) => kind == "cards";
    internal override float Ahead => 3.0f;
    internal override string PutUpSays(string type) => "Shift + drag moves it, then click what's over it to open it.";
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) =>
        type == "rp_roulette" ? (["Roulette"], ["Up to five against whoever put it up. One nought."], RpCardDyes, RpCardSets) : (RpCardPoses, RpCardTips, RpCardDyes, RpCardSets);
    internal override bool Stirs(RpItem item) => CardStirs(item);
    internal override bool Played(RpItem item) => CardPlayed(item);
    internal override bool MineIs(RpItem item) => CardMineIs(item);
    internal override Part[]? Parts(RpItem item) => CardParts(item);
    internal override void Menu(RpItem item, nint me) => CardMenu(item, me);
    internal override float Comes => 2.4f;
    internal override bool Holds(nint who, int side) => CardHoldOf(who, side) != null;
    internal override bool Aim(nint who, int side, PropHands.RpArm arm) { if(CardHoldOf(who, side) is { } on) CardAim(who, side, arm, on); return true; }
    internal override void Owners(HashSet<nint> owners) { foreach(var who in cardSits.Keys) owners.Add(who); }
    internal override bool Keeps(RpItem item) => CardCatches(item);
    internal override RpItem? KeptFor(RemotePlayer remote, in RpSaid said) => CardCaughtBy(remote, said);
    /// <summary>The table you're at. Empty: none.</summary>
    internal string Mine => cardMine;

    internal const float CardSees = 5.5f, CardJoins = 2.4f, CardStays = 1.9f;       // (metres from its edge: what's played there's to be read; near enough to sit down; further off for a while and you've got up)
    internal const double CardLeaves = 8, CardSays = .2, CardTellsAgain = 6;

    /// <summary>A table's own axes, in the world: metres over its cloth.</summary>
    internal readonly record struct CardFrame(Vector3 At, Quaternion Turn, float High) {
        public Vector3 World(Vector2 on, float up = 0) => At + Vector3.Transform(new Vector3(on.X, on.Y, High + up), Turn);
        public Vector3 World(Vector3 on) => World(new Vector2(on.X, on.Y), on.Z);
        public Vector3 Floor(Vector2 on, float up = 0) => At + Vector3.Transform(new Vector3(on.X, on.Y, up), Turn);
        public Vector3 Way(Vector2 on, float up = 0) => Vector3.Transform(new Vector3(on.X, on.Y, up), Turn);
        public Vector3 Own(Vector3 world) => Vector3.Transform(world - At, Quaternion.Inverse(Turn)) - new Vector3(0, 0, High);
    }
    internal sealed class CardLive : CardSide {
        public string Key = string.Empty; public long Item; public bool Mine, Dropped; public string Kept = string.Empty, BankWas = string.Empty; public readonly HashSet<string> Out = new(); public double CareAt;   // (Dropped: whoever's it was didn't come back; Kept, BankWas, Out: what's been said of who keeps it, whose bank it is, who's gone)
        public readonly CardScene Scene = new(); public int Seen; public double SeenAt; public Part[]? Parts; public bool Fair = true, Checked; public int CheckedRound = -1; public byte[]? Print;
        public readonly float[] Peeks = new float[6], Nears = { 1, 1, 1, 1, 1, 1 }; public CardGame? Game => Heard?.Game; public float Off = 99; public int DebtsSeen; public string Me = string.Empty;   // (Me: what you're known by there, while you're at it)
        public readonly CardTable.Fit[] Fits = Enumerable.Repeat(CardTable.FitOf(CardTable.Body.Usual, CardKind.Poker, false), 6).ToArray(); public CardKind FitsFor = (CardKind)9;
    }
    internal readonly Dictionary<string, CardLive> cardLives = new();
    private CardPlayer? cardMe; internal string cardMine = string.Empty; internal bool cardSat, cardIsDealer; internal double cardAway, cardSaidAt, cardAskedAt, cardTold; private string cardSaid = string.Empty, cardWarn = string.Empty; private double cardWarnAt = -99;
    private int cardFrame = -1; private string cardIdent = string.Empty; private long cardGil; private double cardGilAt = -9;

    internal string CardMe { get { if(cardFrame != renderFrame) (cardFrame, cardIdent) = (renderFrame, SelfActor() is { } me ? CardLetters.Ident(IdentOf(me.Address)) : string.Empty); return cardIdent; } }
    internal static string CardKey(RpItem item) => item.Key.Length > 0 ? item.Key : "#" + item.P.Id.ToString(CultureInfo.InvariantCulture);
    internal RpItem? CardItem(string key) { foreach(var i in props.All) if(i.P.Rig.Kind == "cards" && !i.Going && CardKey(i) == key) return i; return null; }
    internal static CardKind CardKindOf(Prop p) => p.Rig.Kind == "board" ? CardKind.Board : p.Type == "rp_roulette" ? CardKind.Roulette : p.Pose == 1 ? CardKind.Blackjack : CardKind.Poker;
    internal static CardFrame CardFrameOf(Prop p) => new(p.Grip.At, p.Grip.Turn, CardTable.HighOf(CardKindOf(p)));
    /// <summary>What you have on you: only read.</summary>
    internal unsafe long CardGil() {
        if(RpClock - cardGilAt is >= 0 and < .5) return cardGil; cardGilAt = RpClock;
        try { var bags = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance(); cardGil = bags == null ? 0 : Math.Min(bags->GetGil(), CardRules.MostGil); } catch(Exception) { cardGil = 0; } return cardGil;
    }
    /// <summary>Whoever that's with, if they're about. 0: they aren't.</summary>
    internal nint CardHere(CardOwe o) { foreach(var r in pairs.All) if(r.Owner != 0 && (o.Uid.Length > 0 && r.Uid == o.Uid || CardLetters.Ident(r.Ident) == o.Who)) return r.Owner; return 0; }
    /// <summary>The game's own trade window, asked for with them: what goes into it is yours to put there. Not null: why not.</summary>
    internal string? CardTrade(CardOwe o) { var who = CardHere(o); if(who != 0) foreach(var obj in Objects) if(obj.Address == who) { Targets.Target = obj; ChatLines.GameCommand("/trade"); return null; } return "They aren't here."; }
    internal void CardWarns(string what) => (cardWarn, cardWarnAt) = (what, RpClock);

    // ---- a table, opened and joined

    /// <summary>(Its owner) Open for whoever wants to play: what's played, with a dealer or by itself, for how much.</summary>
    internal void CardOpen(string key) {
        if(CardItem(key) is not { } item || item.From.Length > 0) return; var live = CardLiveOf(key); var kind = CardKindOf(item.P); var hosted = kind == CardKind.Blackjack || (kind == CardKind.Roulette ? config.RpWheelHosted : config.RpCardHosted); if(hosted && Games.Pool.poolMine.Length > 0) { CardWarns("You're in a game of pool. Leave that first."); return; } if(hosted && Games.Boards.boardMine.Length > 0) { CardWarns("You're at a board. Get up from that first."); return; } if(hosted && Games.Races.raceMine.Length > 0) { CardWarns("You're in a race. Get out of the kart first."); return; } var banked = kind != CardKind.Poker;
        var g = CardGame.Make(kind, hosted, config.RpCardMin, config.RpCardMost, config.RpCardBig); g.No = live.Keep?.Game.No + 1 ?? 1; g.Host = CardMe; g.HostGil = CardGil(); g.Secs = 30; (g.Splits, g.Charlie) = (config.RpJackSplit, config.RpJackCharlie);
        // (what was still owed from before stays written down)
        if(live.Keep != null) g.Debts.AddRange(live.Keep.Game.Debts.Where(d => !d.Got));
        if(banked) { var least = CardBankLeast(g); var bank = Math.Min(config.RpCardBank > 0 ? config.RpCardBank : CardBankUsual(g), CardGil()); if(bank < least) { CardWarns($"You need at least {CardRules.Short(least)} on you to be the bank at these stakes."); return; } g.Bank = g.BankBought = bank; }
        if(hosted) { var fit = CardTable.FitOf(CardBodyOf(SelfActor()?.Address ?? 0), kind, banked); if(!fit.Sits) { CardWarns(CardTooBig(fit, banked)); return; } }
        var reign = (live.Keep?.Care.Reign ?? live.Care?.Reign ?? 0) + 1; live.Keep = new CardKeeper(g) { HostClicks = hosted, Me = CardMe }; (live.Keep.Care.Reign, live.Keep.Care.First, live.Kept, live.LostAt) = (reign, CardMe, CardMe, 0); cardMe ??= new CardPlayer(CardMe); if(hosted) { if(cardMine.Length > 0 && cardMine != key) CardGetUp(); (cardMine, cardIsDealer, cardSat, cardAway) = (key, true, false, 0); }
        CardTells(live);
    }
    /// <summary>What whoever's played against has to have on them, at least and as a rule: three of the highest bets at blackjack; at roulette what the highest on a number pays.</summary>
    internal static long CardBankLeast(CardGame g) => g.Kind == CardKind.Roulette ? g.Top * 36 : g.Top * 3;
    internal static long CardBankUsual(CardGame g) => g.Kind == CardKind.Roulette ? g.Top * 180 : g.Top * 20;
    internal static string CardTooBig(CardTable.Fit fit, bool deals) => fit.How == CardTable.How.TooSmall ? "You're too small for this table: you wouldn't see over it, not even on the tallest stool." : deals ? "You're too tall to deal at this table." : "You're too tall for this table, even sat on the floor.";
    private CardLive CardLiveOf(string key) => cardLives.TryGetValue(key, out var live) ? live : cardLives[key] = new CardLive { Key = key };

    /// <summary>Sits down there, with so much. What's said if they can't.</summary>
    internal void CardJoin(string key, int place, long money) {
        if(CardItem(key) is not { } item || CardLiveOf(key).Game is not { } g || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out _)) return; var own = CardFrameOf(item.P).Own(at);
        if(CardTable.Off(g.Kind, new(own.X, own.Y)) > CardJoins) { CardWarns("Come up to the table."); return; }
        var fit = CardTable.FitOf(CardBodyOf(me.Address), g.Kind, false); if(!fit.Sits) { CardWarns(CardTooBig(fit, false)); return; }
        if(Mounted(me.Address)) { CardWarns("Get off your mount first."); return; } if(Games.Pool.poolMine.Length > 0) { CardWarns("You're in a game of pool. Leave that first."); return; } if(Games.Boards.boardMine.Length > 0) { CardWarns("You're at a board. Get up from that first."); return; } if(Games.Races.raceMine.Length > 0) { CardWarns("You're in a race. Get out of the kart first."); return; }
        if(CardGil() < money) { CardWarns("You don't have that much on you."); return; } if(money < g.Min) { CardWarns($"You need at least {CardRules.Short(g.Min)}."); return; }
        if(cardMine.Length > 0 && cardMine != key) CardGetUp(); if(cardMe?.Me != CardMe) cardMe = new CardPlayer(CardMe);
        // (nearest of the free ones, if none's been picked)
        if(place < 0) { var least = 99f; for(var i = 0; i < g.Seats.Length; i++) if(!g.Seats[i].There && Vector2.Distance(CardTable.At(g.Kind, g.Hosted, i).Seat, new(own.X, own.Y)) is var far && far < least) (least, place) = (far, i); }
        if(place < 0 && g.Room > 0) place = 99;   // (all of them somebody's, but one of those has gone: that seat, whoever keeps the table frees it)
        if(place < 0) { CardWarns("It's full."); return; }
        cardMe!.Drop(_ => true); cardMe.Want(CardWant.Sit, place, money); (cardMine, cardIsDealer, cardSat, cardAway, cardAskedAt, cardWarn) = (key, false, false, 0, RpClock, string.Empty);
    }
    /// <summary>Gets up. What's between them and the others is written down by the table; the dealer's going closes it.</summary>
    private void CardGetUp() {
        if(cardMine.Length == 0) return; if(cardLives.TryGetValue(cardMine, out var live)) {
            if(cardIsDealer) { if(live.Keep is { } keep) CardCloses(live, keep); }
            else if(live.Keep != null) { live.Keep.Game.Leave(CardMe); live.Keep.Game.No++; CardTells(live); }
            else if(cardMe != null) { cardMe.Drop(_ => true); cardMe.Want(CardWant.Leave); (cardGoes, cardGoesTill) = (cardMine, RpClock + 25); }
        }
        (cardMine, cardIsDealer, cardSat) = (string.Empty, false, false); CardLook(false); cardSaidAt = 0;
    }
    private string cardGoes = string.Empty; private double cardGoesTill;            // (got up from there: said till it's heard)
    private void CardCloses(CardLive live, CardKeeper keep) { CardEnds(keep.Game); CardTells(live); }
    /// <summary>Over: a hand that's on doesn't count, everybody has their bets back; what it all came to is written down.</summary>
    internal static void CardEnds(CardGame g) {
        if(g.Kind == CardKind.Poker) { if(!g.Quiet) g.PokerVoid(); } else foreach(var s in g.Seats) { if(s.In || s.Bets[0] > 0) { s.Money += s.Bets[0] + s.Bets[1]; s.Bets[0] = s.Bets[1] = 0; s.Lays.Clear(); } }
        g.SettleAll(); g.Between(); g.No++; g.Closed = true;
    }
    internal const double CardLost = 20;                          // (seconds: not there any more)
    /// <summary>A table that's gone while you were at it - whoever put it up left, crashed, went elsewhere. Everybody works out for themselves what it came to, from what they heard last: all the same.</summary>
    private void CardOrphaned(CardLive live) {
        var mine = live.Key == cardMine || live.Key == cardGoes; CardGame? g = null;
        // (somebody's still there who keeps it on: it isn't over, only you aren't at it any more)
        if(mine && !live.Dropped && CardLeftThem(live)) { if(live.Key == cardMine) { (cardMine, cardIsDealer, cardSat) = (string.Empty, false, false); CardLook(false); } if(live.Key == cardGoes) cardGoes = string.Empty; return; }
        if(live.Keep is { Game.Closed: false } keep) { CardCloses(live, keep); g = live.Game; }
        else if(mine && live.Me.Length > 0 && CardHeard.Of(live.Line)?.Game is { Closed: false } last && last.SeatOf(live.Me) >= 0) { CardEnds(last); g = last; }
        if(g != null) { if(g.No == live.DebtsSeen) g.No++; CardOwes(live, g); CardWarns(live.Keep != null ? "Your table's gone, so it's closed. What it came to is written down." : "The table's gone: whoever put it up isn't here any more. A hand that was on doesn't count, the rest is written down."); }
        if(live.Key == cardMine) { (cardMine, cardIsDealer, cardSat) = (string.Empty, false, false); CardLook(false); } if(live.Key == cardGoes) cardGoes = string.Empty;
    }
    private void CardTells(CardLive live) { if(live.Keep == null) return; (live.CareLine, live.Care, live.CareAt) = (live.Keep.SayCare(RpClock), live.Keep.Care, RpClock); live.Line = live.Keep.Say(); live.Heard = CardHeard.Of(live.Line); cardSaidAt = 0; }

    // ---- going on

    /// <summary>(The UI, every frame.)</summary>
    internal void CardStep(float dt) {
        if(props.Count == 0 && cardLives.Count == 0) { if(cardTops.Length > 0) CardTops(); if(cardMine.Length > 0) { (cardMine, cardIsDealer, cardSat) = (string.Empty, false, false); CardLook(false); } if(cardSits.Count > 0) CardSitters(SelfActor()?.Address ?? 0, dt, RpClock); return; } var now = RpClock; var frame = renderFrame; var me = SelfActor()?.Address ?? 0; Vector3 at = default; var there = me != 0 && Root(me, out at, out _, out _);
        foreach(var item in props.All) if(item.P.Rig.Kind == "cards" && !item.Going && item.P.Placed) {
            var live = CardLiveOf(CardKey(item)); (live.Item, live.Seen, live.SeenAt, live.Mine) = (item.P.Id, frame, now, item.From.Length == 0); var own = CardFrameOf(item.P).Own(at); live.Off = there ? CardTable.Off(CardKindOf(item.P), new(own.X, own.Y)) : 99;
            // (turned into the other kind, with nobody at it: closed till it's opened again)
            if(live.Keep is { } keep && keep.Game.Kind != CardKindOf(item.P)) { if(keep.Game.Taken == 0) { keep.Game.Closed = true; keep.Game.No++; CardTells(live); live.Keep = null; } }
        }
        CardTops(); CardHears(now); List<string>? gone = null;
        foreach(var (key, live) in cardLives) {
            if(now - live.SeenAt > (live.Dropped ? .5 : live.Mine ? 4 : CardLost)) { (gone ??= new()).Add(key); continue; } if(live.Seen != frame || !props.Find(live.Item, out var on)) continue;   // (gone, in a loading screen: no bone update that'd count on)
            if(live.Keep is { } keep && !keep.Game.Closed) { if(now - live.CareAt > .25) keep.Hears(CardMe, CardHeardHere(key)); keep.Step(now, who => CardIsThere(who, key, keep.Game), CardOnline(keep.Game), CardElsewhere); if(keep.Game.No != live.Game?.No || live.Line.Length == 0 || now - live.CareAt > .25 && keep.SayCare(now) != live.CareLine) CardTells(live); else if(now - live.CareAt > .25) live.CareAt = now; if(on is { Caught: > 0 }) CardMinds(on, keep.Care.First == CardMe ? string.Empty : keep.Care.First); }
            else if(on != null && live.Game is { } its) CardNext(live, on, its, now);
            // (whoever put it up has it again: theirs to move and to put away)
            if(on is { From.Length: > 0, Caught: 0 } && live.Care is { } care && care.First == CardMe && care.Keeper != CardMe && live.Off < 14 && now - live.HeardAt < 5) CardMinds(on, string.Empty);
            if(live.Game is { } g) { CardComesBack(live, g, now); CardNewsOf(live, g); CardMineAt(live, g, now); if(live.Off < 14) CardShown(live, g, dt, now); CardOwes(live, g); }
        }
        if(gone != null) foreach(var key in gone) { CardOrphaned(cardLives[key]); cardLives.Remove(key); }
        if(me == 0 || !there) return; CardSelf(me, at, dt, now); CardSitters(me, dt, now); CardRemembers(now);
    }
    /// <summary>Whether one of the pairs is here, and says so: at that table.</summary>
    private bool CardThere(string who, string key) { foreach(var r in pairs.All) if(r.Owner != 0 && r.Games.Cards is { } said && said.Key == key && Environment.TickCount64 - r.Games.CardTick < CardSide.Silent * 1000 && CardLetters.Ident(r.Ident) == who) return true; return false; }
    /// <summary>Everybody at that table you're paired with.</summary>
    private string[] CardHeardHere(string key) { var l = new List<string>(6); foreach(var r in pairs.All) if(l.Count < 8 && r.Owner != 0 && r.Games.Cards is { } said && said.Key == key && CardLetters.Ident(r.Ident) is { Length: 4 } who) l.Add(who); l.Sort(StringComparer.Ordinal); return l.ToArray(); }
    /// <summary>How far the others at it have heard.</summary>
    private int CardOthersNo(string key) { var most = 0; foreach(var r in pairs.All) if(r.Owner != 0 && r.Games.Cards is { } said && said.Key == key && Environment.TickCount64 - r.Games.CardTick < 6000) most = Math.Max(most, said.No); return most; }
    private readonly Dictionary<string, double> cardElsewhere = new(); private bool CardElsewhere(string who) => cardElsewhere.TryGetValue(who, out var at) && RpClock - at < 120 && !CardAround(who);   // (gone to another place, as they said themselves)

    /// <summary>What you say to it, and it to you.</summary>
    private void CardMineAt(CardLive live, CardGame g, double now) {
        if(cardMe == null) return; if(live.Key == cardMine || live.Key == cardGoes) {
            // (not sat there any more, so it can't say what it's heard: seen by what it shows)
            var me = CardMe; if(g.SeatOf(me) < 0) cardMe.Drop(w => w.What == CardWant.Leave || w.What == CardWant.Bank && g.Host == me || w.What is CardWant.Paid or CardWant.Got && !g.Debts.Exists(d => !d.Got && (w.What == CardWant.Paid ? !d.Sent && d.From == me && d.To == w.Who : d.To == me && d.From == w.Who)));
            if(live.Key == cardGoes && (now > cardGoesTill || !cardMe.Waits(CardWant.Leave) && !cardMe.Waits(CardWant.Paid) && !cardMe.Waits(CardWant.Got) && !cardMe.Waits(CardWant.Bank))) { cardGoes = string.Empty; if(cardMine.Length == 0) cardMe.Drop(_ => true); cardSaidAt = 0; }
        }
        if(live.Key != cardMine && live.Key != cardGoes) return;
        var told = cardMe.Step(live.Heard!, CardGil(), live.Care); if(live.Keep != null) { live.Keep.Take(CardMe, told, now); cardTells = string.Empty; if(cardIsDealer) cardMe.Drop(_ => true); } else cardTells = told.Say();
        // (whether blackjack's cards were what had been promised)
        if(live.Heard!.Print != null) live.Print = live.Heard.Print; if(live.Heard.Told.Length > 0 && g.Stage == CardStage.Pay && live.CheckedRound != g.Round) { live.CheckedRound = g.Round; live.Checked = true; live.Fair = CardKeeper.Check(live.Print, live.Heard.Told, g, cardMe != null && live.Print != null ? CardMe + cardMe.Part(live.Print) : string.Empty) ?? true; if(!live.Fair) CardWarns(g.Kind == CardKind.Roulette ? "That number isn't what the bank promised before the bets. Best stop here and ask." : "Those cards aren't what the dealer promised before the bets. Best stop here and ask."); }
    }
    private string cardTells = string.Empty;

    private void CardSelf(nint me, Vector3 at, float dt, double now) {
        cardRing = null; if(cardMine.Length == 0) return; if(cardLives.TryGetValue(cardMine, out var lost) && lost.Game is { Closed: false } && now - lost.SeenAt < CardLost + 1 && CardItem(cardMine) == null) { cardSat = false; return; }   // (not there just now: a moment, before it's taken for gone)
        if(!cardLives.TryGetValue(cardMine, out var live) || CardItem(cardMine) is not { } item || live.Game is not { } g || g.Closed) { (cardMine, cardIsDealer, cardSat) = (string.Empty, false, false); CardLook(false); return; }
        // (somebody else is the bank by now, or you are)
        if(cardIsDealer && g.Host != CardMe) { (cardMine, cardIsDealer, cardSat) = (string.Empty, false, false); CardLook(false); return; } if(!cardIsDealer && g.Host == CardMe && g.SeatOf(CardMe) < 0 && !(cardMe?.Waits(CardWant.Sit) ?? false)) { if(!g.Hosted) { (cardMine, cardSat) = (string.Empty, false); CardLook(false); return; } (cardIsDealer, cardSat, cardAway) = (true, false, 0); }
        var seat = cardIsDealer ? -1 : g.SeatOf(CardMe);
        if(!cardIsDealer && seat < 0) {
            // (not yet, or not any more: it said why)
            var why = live.Heard!.Refused == CardMe ? live.Heard.Why : string.Empty; if(!cardMe!.Waits(CardWant.Sit)) { if(why.Length > 0 && now - cardAskedAt < 30) CardWarns(why); (cardMine, cardSat) = (string.Empty, false); CardLook(false); }
            else if(now - cardAskedAt > 12) { cardMe.Drop(_ => true); CardWarns("The table doesn't answer. Is its owner still here?"); cardMine = string.Empty; }
            return;
        }
        live.Me = CardMe; var place = CardTable.At(g.Kind, g.Hosted, seat); var spot = CardFrameOf(item.P).Floor(place.Seat); spot.Y = at.Y; var far = Vector2.Distance(new(spot.X, spot.Z), new(at.X, at.Z)); var moves = CardMoving(me, at, dt);
        cardSat = cardSat ? far < CardStays && !moves : !moves && far < (config.RpCardWalks && !cardWalked ? .30f : 1.15f); if(cardSat) (cardWalked, cardStill, cardStucks, cardNotBy) = (false, 0, 0, 0); else if(far > .30f) cardRing = spot;
        // (not getting on: a chair, a wall in the way. Round the other side then; sat down from as near as they've got; or it's left to them)
        if(cardRing != null && config.RpCardWalks && (walkHook || cardTestWalks) && !cardWalked) {
            cardStill = moves ? 0 : cardStill + dt;
            if(cardStill > CardGivesUp) { cardStill = 0; if(far < CardStays - .3f) { cardSat = true; cardRing = null; } else if(cardStucks++ == 0) cardNotBy = cardBy; else { cardWalked = true; CardWarns("Something's in the way. Go to your seat yourself."); } }
        }
        cardAway = far > CardStays ? cardAway + dt : 0; if(cardAway > CardLeaves) { CardGetUp(); CardWarns("You walked off: you've left the table."); }
    }
    private Vector3? cardRing; private bool cardWalked; private float cardStill; private int cardStucks, cardNotBy, cardBy; internal const float CardGivesUp = 1.2f;   // (seconds without getting on)
    private Vector3 cardWas; private float cardMoves; internal bool cardTestWalks;       // (the tests walk them by hand)
    /// <summary>Whether you're walking by your own keys: then you're up at once.</summary>
    private bool CardMoving(nint me, Vector3 at, float dt) { var by = Vector3.Distance(at, cardWas) / MathF.Max(dt, .001f); cardWas = at; cardMoves = by is > .35f and < 30 ? .25f : MathF.Max(0, cardMoves - dt); return cardMoves > 0; }

    /// <summary>(The bone update) whoever's sat at one, with nothing of the props' in hand: how they're drawn is what their seat goes by.</summary>
    internal void CardPosedToo(List<nint> posed) { foreach(var (who, s) in cardSits) if(s.Shown && s.W > .5f && s.Seat >= 0 && !posed.Contains(who) && ObjectAlive(who)) posed.Add(who); }
    /// <summary>A pair's gone somewhere else (not crashed): their table needn't wait for them.</summary>
    internal void CardGoneOff(string ident) => cardElsewhere[CardLetters.Ident(ident)] = RpClock;
    /// <summary>On the way there by itself, round the table. Null: stays where it is.</summary>
    internal Vector3? CardWalks() {
        if(!config.RpCardWalks || cardWalked || cardRing is not { } to || cardSat || cardMine.Length == 0 || CardItem(cardMine) is not { } on || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out _)) return null; var table = CardFrameOf(on.P); Vector3 a = table.Own(at), b = table.Own(to);
        if(Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y)) < .16f) return null; return table.Floor(CardTable.Way(CardKindOf(on.P), new(a.X, a.Y), new(b.X, b.Y), .16f, cardNotBy, out cardBy)) with { Y = at.Y };
    }

    internal const float CardLoud = .9f, CardHeardTo = 11;        // (metres from the camera)
    /// <summary>The table you're sat at: not lit, nothing to click on it. (Its menu: a right click on the strip)</summary>
    private bool CardMineIs(RpItem item) => cardMine.Length > 0 && item.P.Rig.Kind == "cards" && cardMine == CardKey(item);
    /// <summary>Opened, or somebody's still at it: it stays where it is.</summary>
    internal bool CardPlayed(RpItem item) => item.P.Rig.Kind == "cards" && (CardMineIs(item) || cardLives.TryGetValue(CardKey(item), out var live) && live.Game is { Closed: false } g && (g.Taken > 0 || g.Hosted));
    /// <summary>What lies there, on its way: and what's heard of it.</summary>
    private void CardShown(CardLive live, CardGame g, float dt, double now) {
        var seat = g.SeatOf(CardMe); var mine = live.Key == cardMine && cardMe != null && live.Heard != null ? cardMe.Cards(live.Heard) : null; Array.Clear(live.Peeks); foreach(var s in cardSits.Values) if(s.Key == live.Key && s.Seat is >= 0 and < 6) live.Peeks[s.Seat] = s.Peeks;
        for(var i = 0; i < 6; i++) live.Nears[i] = live.Fits[i].Near; live.Scene.Step(g, seat, mine, live.Peeks, dt, now, live.Nears); var item = props.At(live.Item); var table = CardFrameOf(item.P); var many = 0;
        foreach(var (what, on, loud) in live.Scene.Noises) if(many++ < 4 && live.Off < 9) PlaySound(what switch { CardNoise.Slide => "rp_card_slide", CardNoise.Flip => "rp_card_flip", CardNoise.Chip => "rp_chip", CardNoise.Chips => "rp_chips", CardNoise.Knock => "rp_card_knock", CardNoise.Shuffle => "rp_card_shuffle", CardNoise.Ball => "rp_wheel_tick", CardNoise.Roll => "rp_wheel_roll", _ => "rp_card_tap" }, table.World(on, .02f), loud * CardLoud, far: CardHeardTo, source: (nint)item.P.Owner);
        live.Scene.Noises.Clear();
        foreach(var s in cardSits.Values) if(s.Key == live.Key && s.Seat < 0) foreach(var (to, wait, _) in live.Scene.Dealt) if(s.Throws.Count < 40) s.Throws.Add((now + wait, to)); live.Scene.Dealt.Clear();
    }

    // ---- who owes whom: kept here too, till it's paid - whatever becomes of the table

    private void CardOwes(CardLive live, CardGame g) {
        if(live.Off < 14 && renderFrame % 30 == 0) { if((g.Hosted || g.Kind == CardKind.Roulette) && !cardKnown.ContainsKey(g.Host)) CardName(g.Host); foreach(var q in g.Seats) if(q.There && !cardKnown.ContainsKey(q.Who)) CardName(q.Who); }   // (while they're there: who it was, if they go)
        if(g.No == live.DebtsSeen) return; live.DebtsSeen = g.No; var me = CardMe is { Length: > 0 } now ? now : live.Me; if(me.Length == 0) return; var owed = config.RpCardOwed ??= new(); var changed = false;
        foreach(var d in g.Debts) {
            if(d.From != me && d.To != me) continue; var mine = d.From == me; var who = mine ? d.To : d.From; var had = owed.Find(o => o.Who == who && o.Mine == mine);
            if(d.Got) { if(had != null) { owed.Remove(had); changed = true; } continue; }
            if(had == null) { owed.Add(new CardOwe { Who = who, Name = CardName(who, true), Uid = pairs.ByCode.FirstOrDefault(r => CardLetters.Ident(r.Value.Ident) == who).Key ?? string.Empty, Much = d.Much, Mine = mine, When = DateTime.Now, GilThen = CardGil(), Apart = !CardAround(who) }); changed = true; if(live.Key == cardMine || live.Off < 12) cardTold = RpClock; }
            else if(had.Much != d.Much || had.Sent != d.Sent) { (had.Much, had.Sent) = (d.Much, d.Sent); changed = true; }
        }
        if(changed) Save();
    }
    /// <summary>Paid, or got: told the table if it's still there, and struck off here.</summary>
    internal void CardSettled(CardOwe owe) {
        foreach(var live in cardLives.Values) if(live.Game is { } g && g.Debts.Exists(d => !d.Got && (owe.Mine ? d.From == CardMe && d.To == owe.Who : d.To == CardMe && d.From == owe.Who))) {
            if(cardMe?.Me != CardMe) cardMe = new CardPlayer(CardMe); var what = owe.Mine ? CardWant.Paid : CardWant.Got;
            if(live.Keep != null) { g = live.Keep.Game; g.Paid(CardMe, owe.Who, !owe.Mine); g.No++; CardTells(live); } else { cardMe!.Want(what, 0, 0, owe.Who); if(cardMine.Length == 0) (cardGoes, cardGoesTill) = (live.Key, RpClock + 10); }
        }
        if(owe.Mine) owe.Sent = true; else config.RpCardOwed?.Remove(owe); Save();
    }

    // ---- told and heard

    internal sealed record CardPair(string Key, string Line, bool Sat, bool Deals, float Yaw, float Pitch, bool Peeks, string[]? Hears = null, int No = 0);

    /// <summary>,"ct": the tables you keep; "cp": what you say to the one you're at, and whether you sit, look at your cards, which way you look round. A few times a second at most, and only what's new.</summary>
    internal string CardSay() {
        var now = RpClock; if(cardLives.Count == 0 && !(config.RpCardOwed?.Exists(o => o.Apart) ?? false) && cardAcks.Count == 0) return cardSaid = string.Empty; if(now - cardSaidAt is >= 0 and < CardSays) return cardSaid; cardSaidAt = now;
        var text = new StringBuilder(900); var any = false;
        foreach(var live in cardLives.Values) { if(live.Keep == null || live.Line.Length == 0 || live.Key[0] == '#') continue; text.Append(any ? "," : ",\"ct\":[").Append("[\"").Append(live.Key).Append("\",\"").Append(live.Line).Append("\",").Append((int)(now / 5) & 63).Append(",\"").Append(live.CareLine).Append("\"]"); any = true; }   // (said again now and then: somebody who missed it isn't left waiting)
        if(any) text.Append(']'); var at = cardMine.Length > 0 ? cardMine : cardGoes;
        if(at.Length > 0) text.Append(FormattableString.Invariant($",\"cp\":[\"{at}\",\"{(cardLives.TryGetValue(at, out var mine) && mine.Keep != null ? string.Empty : cardTells)}\",{(cardSat && cardMine.Length > 0 ? 1 : 0)},{(cardIsDealer ? 1 : 0)},{MathF.Round(cardLooks.X, 1):0.#},{MathF.Round(cardLooks.Y, 1):0.#},{(cardPeeks ? 1 : 0)},{(int)(now / 4) & 63},\"1{string.Concat(CardHeardHere(at))}\",{(cardLives.TryGetValue(at, out var on) ? on.Game?.No ?? 0 : 0)}]")); text.Append(CardOwesSay(now));
        return cardSaid = text.ToString();
    }
    internal static void CardHeardFrom(RemotePlayer remote, JsonElement d) {
        remote.Games.CardTables = null; remote.Games.Cards = null; remote.Games.CardTick = Environment.TickCount64; (remote.Games.CardOwes, remote.Games.CardAcks) = (CardPairsOf(d, "cw") ?? remote.Games.CardOwes, CardPairsOf(d, "ck") ?? remote.Games.CardAcks);
        if(d.TryGetProperty("ct", out var list) && list.ValueKind == JsonValueKind.Array) foreach(var one in list.EnumerateArray()) {
            if((remote.Games.CardTables?.Count ?? 0) >= 3) break;   // (one of each)
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() < 2 || one[0].ValueKind != JsonValueKind.String || one[1].ValueKind != JsonValueKind.String || one[0].GetString() is not { Length: > 0 and < 24 } key || one[1].GetString() is not { Length: < 7000 } line) continue;
            (remote.Games.CardTables ??= new()).Add((key, line, one.GetArrayLength() > 3 && one[3].ValueKind == JsonValueKind.String && one[3].GetString() is { Length: < 4000 } care ? care : string.Empty));
        }
        if(!d.TryGetProperty("cp", out var at) || at.ValueKind != JsonValueKind.Array || at.GetArrayLength() < 7 || at[0].ValueKind != JsonValueKind.String || at[1].ValueKind != JsonValueKind.String || at[0].GetString() is not { Length: > 0 and < 24 } table || at[1].GetString() is not { Length: < 5200 } said) return;
        Span<float> v = stackalloc float[5]; for(var i = 0; i < 5; i++) if(!at[i + 2].NumSingle(out v[i]) || !float.IsFinite(v[i])) return;
        remote.Games.Cards = new(table, said, v[0] != 0, v[1] != 0, Math.Clamp(v[2], -1.6f, 1.6f), Math.Clamp(v[3], -1.2f, .8f), v[4] != 0, at.GetArrayLength() > 8 && at[8].ValueKind == JsonValueKind.String && at[8].GetString() is { Length: > 0 and < 40 } hears && hears[0] == '1' && hears.Length % 4 == 1 ? Enumerable.Range(0, hears.Length / 4).Select(i => hears.Substring(1 + 4 * i, 4)).ToArray() : null, at.GetArrayLength() > 9 && at[9].NumInt32(out var no) ? no : 0);
    }
    /// <summary>The tables of pairs, as they tell them - each only of its own; what those at yours would like.</summary>
    private void CardHears(double now) {
        foreach(var (uid, remote) in pairs.ByCode) {
            CardOwesHear(remote, now); var old = (Environment.TickCount64 - remote.Games.CardTick) / 1000.0;
            if(remote.Games.CardTables is { } tables && old < CardSide.Silent) foreach(var (key, line, care) in tables) if(cardLives.TryGetValue(key, out var live) && live.Seen == renderFrame && props.Find(live.Item, out var item)) {
                if(live.Keep == null && line == live.Line && care == live.CareLine) { live.HeardAt = Math.Max(live.HeardAt, now - old); continue; } var kept = live.Keep != null; var gave = live.Keep?.Care.Give == CardLetters.Ident(remote.Ident); if(!live.Hears(CardLetters.Ident(remote.Ident), item.From == uid, line, care, now - old) || !kept) continue;
                // (I'd kept it, and was off the line: somebody else has since)
                live.Kept = live.Care?.Keeper ?? string.Empty; if(live.Key == cardMine && !gave) CardNews($"You were gone for a moment. {CardNamed(live.Kept)} keeps the table now, the game went on."); cardSaidAt = 0;
            }
            if(remote.Games.Cards is not { } said || said.Line.Length == 0 || remote.Games.CardLine == said.Line && now - remote.Games.CardLineAt < 2 || !cardLives.TryGetValue(said.Key, out var mine) || mine.Keep is not { } keep) continue;
            (remote.Games.CardLine, remote.Games.CardLineAt) = (said.Line, now); if(CardSaid.Hear(said.Line) is { } heard2 && CardLetters.Ident(remote.Ident) is { Length: 4 } who && who != CardMe) { if(said.Hears != null) keep.Hears(who, said.Hears); keep.Take(who, heard2, now); }
        }
    }

    // ---- its bones

    // (the model's own bones, by their number: j_leash_01 is the poker table, _02 blackjack's; _00 has nothing on it)
    internal const int CardBones = 176, CardPokerBone = 1, CardJackBone = 2, CardFaces0 = 3, CardBacks0 = 55, CardBacks = 16, CardDeck = 71, CardShoeBone = 72, CardButtonBone = 73, CardChips0 = 74, CardChairs0 = 144, CardStepBone = 174, CardWords = 175;
    internal static readonly Part CardHidden = Part.Identity with { Scale = new(.0001f) };
    internal static Vector3 CardFaceRest(int i) => new((i % 13 - 6) * .080f, (i / 13 - 1.5f) * .110f, 1.30f);
    internal static Vector3 CardBackRest(int i) => new((i - 7.5f) * .080f, .33f, 1.30f);
    internal static Vector3 CardChipRest(int group, int colour) => new((group % 7 - 3) * .30f + (colour - 2) * .050f, .50f + group / 7 * .07f, 1.20f);
    internal static readonly Vector3 CardDeckRest = new(-.30f, -.36f, 1.30f), CardShoeRest = new(.20f, -.50f, 1.30f), CardButtonRest = new(0, -.33f, 1.30f), CardStepRest = new(0, 1.40f, .10f), CardWordsRest = new(0, 0, CardTable.JackHigh);
    internal static Vector3 CardChairRest(int seat) => new((seat - 2.5f) * .55f, -1.20f, 0); internal static Vector3 CardCushionRest(int seat) => new((seat - 2.5f) * .55f, -1.80f, .08f);

    private bool CardStirs(RpItem item) => cardLives.TryGetValue(CardKey(item), out var live) && (live.Scene.Stirs || live.Parts == null || live.Game is { Closed: false, Taken: > 0 });   // (a game on at it: not left alone, nor made into a plain one)
    internal static Quaternion CardSpin(float by) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, by);
    private Part[] CardParts(RpItem item) {
        if(CardKindOf(item.P) == CardKind.Roulette) return WheelParts(item);
        var p = item.P; var live = CardLiveOf(CardKey(item)); var parts = item.DrinkParts; var made = parts?.Length == CardBones; if(!made) item.DrinkParts = parts = new Part[CardBones]; if(made && !live.Scene.Stirs && live.Parts == parts) return parts!;
        live.Parts = parts; live.Scene.Stirs = false; var kind = CardKindOf(p); var jack = kind == CardKind.Blackjack; var high = CardTable.HighOf(kind); var g = live.Game is { Closed: false } open ? open : null; Array.Fill(parts!, CardHidden);
        parts![0] = Part.Identity; parts[CardPokerBone] = jack ? CardHidden : Part.Identity; parts[CardJackBone] = jack ? Part.Identity : CardHidden; parts[CardWords] = jack ? Part.Identity : CardHidden;
        Vector3 Up(Vector2 on, float z) => new(on.X, on.Y, high + z);
        // the cards: whoever's face is known here has its own; the rest are blank
        var back = 0;
        foreach(var c in live.Scene.Papers.Values) {
            if(!c.Out && c.Wait > 0) continue; int bone; Vector3 rest; if(c.Face >= 0) (bone, rest) = (CardFaces0 + c.Face, CardFaceRest(c.Face)); else { if(back >= CardBacks) continue; (bone, rest) = (CardBacks0 + back, CardBackRest(back)); back++; }
            // (turned over along its length; lifted by its near edge, to be looked at: about its far one)
            var over = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * (1 - c.Up)); var turn = CardSpin(c.Turn); var to = c.At + new Vector3(0, 0, CardTable.CardThick * .5f + CardTable.CardWide * .5f * MathF.Sin(MathF.PI * c.Up));
            if(c.Tilt > .001f) { var (s, k) = MathF.SinCos(c.Tilt); var half = CardTable.CardLong / 2; to += Vector3.Transform(new Vector3(0, half - half * k, half * s), turn); turn = Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -c.Tilt)); }
            parts[bone] = Part.Map(rest, to with { Z = to.Z + high }, Quaternion.Normalize(turn * over), Vector3.One);
        }
        if(jack) parts[CardShoeBone] = Part.Map(CardShoeRest, Up(CardTable.ShoeAt, 0), CardSpin(-.35f), Vector3.One); else parts[CardDeck] = Part.Map(CardDeckRest, Up(g == null ? CardTable.DeckAt : CardTable.DeckOf(g), 0), CardSpin(g is { Hosted: true } ? -.25f : 0), Vector3.One);
        if(live.Scene.HasButton) parts[CardButtonBone] = Part.Map(CardButtonRest, Up(live.Scene.Button, 0), Quaternion.Identity, Vector3.One);
        // the chips: each pile sunk into the table but for as many as there are of it
        if(g != null) {
            Span<int> many = stackalloc int[5]; var small = g.Small;
            for(var n = 0; n < CardScene.Piles; n++) {
                var pile = live.Scene.Chips[n]; if(pile.Shows <= 0) continue; CardRules.Piles(pile.Shows, small, many, CardTable.ChipMost, n < 6 || n == CardScene.Bank); var turn = CardSpin(pile.Turn); var kinds = 0; foreach(var m in many) if(m > 0) kinds++; var at = 0; var wide = CardTable.ChipGap; var ahead = n < 6 && !pile.Flies && n < CardTable.Places(kind, g.Hosted).Length ? CardTable.At(kind, g.Hosted, n).Ahead : default;
                for(var c = 4; c >= 0; c--) { if(many[c] == 0) continue; var off = Vector3.Transform(new Vector3((at - (kinds - 1) / 2f) * wide, kinds > 3 && at % 2 == 1 ? -.030f : 0, 0), turn); at++; parts[CardChips0 + n * 5 + c] = Part.Map(CardChipRest(n, c), Up(ahead == default ? pile.At + new Vector2(off.X, off.Y) : CardTable.OnCloth(kind, pile.At + new Vector2(off.X, off.Y), ahead), many[c] * CardTable.ChipHigh), turn, Vector3.One); }
            }
        }
        // what they sit on, as tall as each of them needs it
        CardFits(live, kind, g); var seats = g?.Seats.Length ?? CardTable.Places(kind, config.RpCardHosted).Length; var hosted = g?.Hosted ?? (jack || config.RpCardHosted);
        for(var i = 0; i < 6; i++) {
            var deals = i == 5 && hosted; if(i >= seats && !deals || deals && jack) continue; var place = CardTable.At(kind, hosted, deals ? -1 : i); var fit = live.Fits[i]; var turn = CardSpin(place.Turn); var rest = CardChairRest(i); var on = place.Edge + place.Away * fit.Out; var b = CardChairs0 + i * 5; var wide = fit.Broad;
            if(fit.How == CardTable.How.Cushion) { parts[b + 4] = Part.Map(CardCushionRest(i), new(on.X, on.Y, fit.Seat), turn, new(wide, wide, fit.Seat / .08f)); continue; }
            parts[b] = Part.Map(rest + new Vector3(0, 0, .50f), new(on.X, on.Y, fit.Seat), turn, new(wide, wide, 1)); parts[b + 1] = Part.Map(rest, new(on.X, on.Y, 0), turn, new(1, 1, (fit.Seat - .05f) / .45f)); parts[b + 2] = Part.Map(rest, new(on.X, on.Y, 0), turn, new(MathF.Max(1, wide * .9f), MathF.Max(1, wide * .9f), 1));
            if(fit.Foot > 0) parts[b + 3] = Part.Map(rest + new Vector3(0, 0, .20f), new(on.X, on.Y, fit.Foot - .012f), turn, new(MathF.Min(wide, 1.1f), MathF.Min(wide, 1.1f), 1));
        }
        if(jack && live.Fits[5].Seat > .02f) { var place = CardTable.JackDealer; var on = place.Edge + place.Away * (live.Fits[5].Out + .06f); parts[CardStepBone] = Part.Map(CardStepRest, new(on.X, on.Y, live.Fits[5].Seat), Quaternion.Identity, new(live.Fits[5].Broad, 1, live.Fits[5].Seat / .10f)); }
        return parts;
    }
    /// <summary>Each chair for whoever sits there; a free one as most need it. The last one's the dealer's.</summary>
    private void CardFits(CardLive live, CardKind kind, CardGame? g) {
        if(live.FitsFor != kind) { live.FitsFor = kind; Array.Fill(live.Fits, CardTable.FitOf(CardTable.Body.Usual, kind, false)); live.Fits[5] = kind != CardKind.Poker ? new(CardTable.How.Stands, 0, 0, 1, .21f, 1) : live.Fits[0]; }
        foreach(var s in cardSits.Values) if(s.Key == live.Key && s.Fit.Sits) live.Fits[s.Seat < 0 ? 5 : Math.Min(s.Seat, 5)] = s.Fit;
    }

    // ---- put up

    internal static readonly string[] RpCardPoses = { "Poker", "Blackjack" };
    internal static readonly string[] RpCardTips = { "Up to six, or five and a dealer. Texas hold'em, no limit.", "Five against the dealer: you, for whoever put it up deals." };
    internal static readonly string[] RpCardDyes = { "Cloth", "Wood", "Leather", "Metal" };
    internal static readonly (string Name, string Dyes)[] RpCardSets = {
        ("Green", "1b5a3f3b1f141c1719c9a562"), ("Wine", "6d1b2b2a18141b1517c9a562"), ("Blue", "1e4478241813161a22b9bec6"), ("Pink", "e07ba4efe6dcf6b9ccd9a441"), ("Lilac", "7356ab231c2a2a2033c3b1ea"), ("Black", "1c1d21171415100f11c9a562"), ("Cream", "c7b48f8a5f3d5a3a28d9a441"),
    };
    internal static (CardFrame Table, CardKind Kind, long Item)[] cardTops = Array.Empty<(CardFrame, CardKind, long)>();   // (for whatever's put down or thrown: a table's top isn't the game's own)
    private void CardTops() { var many = 0; foreach(var i in props.All) if(On(i)) many++; var same = many == cardTops.Length; if(same) { var n = 0; foreach(var i in props.All) if(On(i)) same &= cardTops[n++] == (CardFrameOf(i.P), CardKindOf(i.P), i.P.Id); } if(!same) cardTops = props.All.Where(On).Select(i => (CardFrameOf(i.P), CardKindOf(i.P), i.P.Id)).ToArray(); bool On(RpItem i) => i.P.Rig.Kind == "cards" && !i.Going && i.P.Placed && !its.Placed.Sliding(i.P.Id) && !its.Placed.Placing(i.P.Id); }
    internal static bool CardFlat(Vector3 from, Vector3 way, float far, out Vector3 at) {
        at = default; if(way.Y > -.02f) return false; var least = far;
        foreach(var (table, kind, _) in cardTops) { var t = (table.At.Y + table.High - from.Y) / way.Y; if(t <= 0 || t >= least) continue; var hit = from + way * t; var own = table.Own(hit); if(CardTable.Off(kind, new(own.X, own.Y)) > -.01f) continue; (least, at) = (t, hit); }
        return least < far;
    }
    /// <summary>(Its menu) Closed; how you'd like it.</summary>
    private void CardMenu(RpItem item, nint me) {
        var live = CardLiveOf(CardKey(item)); var mine = item.From.Length == 0;
        if(mine && live.Keep is { Game.Closed: false } keep && ImGui.MenuItem("Close table and settle bets")) { if(cardMine == live.Key && cardIsDealer) CardGetUp(); else { CardCloses(live, keep); if(cardMine == live.Key) CardGetUp(); } }
        Look.PanelHeading("Player", Dalamud.Interface.FontAwesomeIcon.User, 234 * UiScale);
        if(UiToggle("Walk to seat", ref config.RpCardWalks)) Save();
        if(UiToggle("First person", ref config.RpCardEye)) {
            config.RpCardAbove = false;
            Save();
            if(cardMine.Length > 0) CardLook(config.RpCardEye);
        }
        if(UiToggle("Top down", ref config.RpCardAbove)) {
            if(config.RpCardAbove) config.RpCardEye = false;
            Save();
            if(cardMine.Length > 0) CardLook(config.RpCardEye, config.RpCardAbove);
        }
    }
}
