using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// Card tables on the screen, made of the bubbles' glass: what's played there and for how much over each one near you; what you're told before you sit down;
// over everybody at it how much they've got; and, once it's your turn, your cards and what you can do. All of it one window that lets the mouse through.
internal sealed partial class CardTables {
    internal static readonly Vector4 CardWhite = Vector4.One, CardDim = new(1, 1, 1, .70f), CardWarm = new(1, .80f, .50f, 1), CardBad = new(1, .55f, .46f, 1), CardGood = new(.62f, .95f, .66f, 1);
    internal string cardAsks = string.Empty; internal bool cardOpens, cardOwesOpen, cardPeekHover, cardOver, cardStripDrag; internal int cardPlace = -1; internal long cardMoney, cardTo, cardBetting; internal int cardToFor = -1, cardHeldSlider; private string cardTyped = string.Empty; private Vector2 cardStripGrab; private float cardIn, cardBar; private int cardTyping; internal double cardAcceptAt;

    // ---- made of

    /// <summary>The bubbles' glass, any size: its corners round, the rest of it drawn out.</summary>
    internal static void CardGlass(ImDrawListPtr draw, Vector2 min, Vector2 size, float alpha, float dark = .50f, float corner = 0) {
        var c = corner <= 0 ? size.Y / 2 : MathF.Min(corner, size.Y / 2); var k = c / 14; var picture = BubblePicture("pill", 256); var glass = ImGui.GetColorU32(new Vector4(1, 1, 1, .95f * alpha)); draw.AddRectFilled(min + new Vector2(2 * k), min + size - new Vector2(2 * k), ImGui.GetColorU32(new Vector4(.04f, .055f, .09f, dark * alpha)), c * .86f);
        const float left = 9 / 256f, right = 247 / 256f, top = 35 / 128f, low = 91 / 128f, end = 30 / 256f, half = 28 / 128f; var w = MathF.Min(c * 30 / 28, size.X / 2); Span<float> x = stackalloc float[] { 0, w, size.X - w, size.X }, u = stackalloc float[] { left, left + end, right - end, right }, y = stackalloc float[] { 0, c, size.Y - c, size.Y }, v = stackalloc float[] { top, top + half, low - half, low };
        for(var i = 0; i < 3; i++) for(var j = 0; j < 3; j++) if(x[i + 1] - x[i] > .5f && y[j + 1] - y[j] > .5f && !(i == 1 && j == 1)) draw.AddImage(picture, min + new Vector2(x[i], y[j]), min + new Vector2(x[i + 1], y[j + 1]), new Vector2(u[i], v[j]), new Vector2(u[i + 1], v[j + 1]), glass);
    }
    /// <summary>How wide it's drawn: in the very font it's drawn in, a small one's letters stand further apart.</summary>
    internal static float CardWide(string text, float size) => ImGui.CalcTextSizeA(SharpFonts.For(size), size, float.MaxValue, 0, text, out _).X;
    internal static void CardText(ImDrawListPtr draw, string text, Vector2 at, float size, Vector4 ink, int side = 0) {
        if(text.Length == 0) return; var min = at - new Vector2(side == 0 ? CardWide(text, size) / 2 : side > 0 ? CardWide(text, size) : 0, size / 2); min = new(MathF.Round(min.X), MathF.Round(min.Y)); var font = SharpFonts.For(size); draw.AddText(font, size, min + Vector2.One, ImGui.GetColorU32(new Vector4(0, 0, 0, .75f * ink.W)), text); draw.AddText(font, size, min, ImGui.GetColorU32(ink), text);
    }
    internal bool CardHit(Vector2 at, Vector2 half, bool can, out bool over) { var mouse = ImGui.GetMousePos(); over = MathF.Abs(mouse.X - at.X) < half.X && MathF.Abs(mouse.Y - at.Y) < half.Y && cardHeldSlider == 0; cardOver |= over; cardButton |= over && can; return over && can && ImGui.IsMouseClicked(ImGuiMouseButton.Left); }
    /// <summary>One of its buttons: a pill. (Ink: warm for what goes on, bad for what ends it.)</summary>
    internal bool CardPill(ImDrawListPtr draw, string says, Vector2 at, float wide, float k, float a, bool can = true, Vector4? ink = null, float size = 14, float high = 30) {
        var half = new Vector2(wide, high * k) / 2; var pressed = CardHit(at, half, can, out var over); if(over && can) half *= 1.035f; CardGlass(draw, at - half, half * 2, a * (can ? 1 : .55f), over && can ? .34f : .56f); CardText(draw, says, at, size * k, (ink ?? CardWhite) with { W = a * (can ? 1 : .5f) }); return pressed;
    }
    internal bool CardSmall(ImDrawListPtr draw, Vector2 at, FontAwesomeIcon icon, string glass, string tip, float k, float a, bool lit = false) { var pressed = CardHit(at, new(12 * k), true, out var over); var size = 27 * k * (over ? 1.1f : 1); Image(draw, glass, at, size, a); BubbleIcon(draw, at, icon, lit ? CardWarm with { W = a } : new(1, 1, 1, a), size * .42f); if(over) BubblePill(tip, at + new Vector2(0, at.Y - ImGui.GetMainViewport().Pos.Y < 50 * k ? 25 * k : -25 * k), 0, a, k, false); return pressed; }
    /// <summary>How much, between so much and so much: a line to pull along. The further up, the bigger the steps.</summary>
    private long CardSlide(ImDrawListPtr draw, int id, Vector2 at, float wide, long value, long least, long most, long step, float k, float a) {
        least = Math.Max(1, least); most = Math.Max(least, most); var span = Math.Log((double)most / least); var t = span < 1e-6 ? 1 : (float)Math.Clamp(Math.Log((double)Math.Max(value, least) / least) / span, 0, 1); var mouse = ImGui.GetMousePos(); var min = at - new Vector2(wide / 2, 0); var over = MathF.Abs(mouse.Y - at.Y) < 11 * k && mouse.X > min.X - 9 * k && mouse.X < min.X + wide + 9 * k; cardOver |= over || cardHeldSlider == id; cardButton |= over || cardHeldSlider == id;
        if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && cardHeldSlider == 0) cardHeldSlider = id; if(cardHeldSlider == id) { if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) cardHeldSlider = 0; else { t = Math.Clamp((mouse.X - min.X) / wide, 0, 1); value = t >= 1 ? most : t <= 0 ? least : CardStep_((long)(least * Math.Exp(span * t)), step, least, most); } }
        if(over && ImGui.GetIO().MouseWheel != 0) value = CardStep_(value + (long)MathF.Sign(ImGui.GetIO().MouseWheel) * Math.Max(step, CardRules.Round(value / 20.0)), step, least, most);
        draw.AddRectFilled(min - new Vector2(0, 3 * k), min + new Vector2(wide, 3 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .20f * a)), 3 * k); draw.AddRectFilled(min - new Vector2(0, 3 * k), min + new Vector2(wide * t, 3 * k), ImGui.GetColorU32(CardWarm with { W = .85f * a }), 3 * k); var knob = min + new Vector2(wide * t, 0); draw.AddCircleFilled(knob, 8 * k, ImGui.GetColorU32(new Vector4(1, 1, 1, .96f * a)), 24); draw.AddCircle(knob, 8 * k, ImGui.GetColorU32(new Vector4(0, 0, 0, .28f * a)), 24, k); return value;
    }
    internal static long CardStep_(long v, long step, long least, long most) { var s = Math.Max(step, CardRules.Round(v / 60.0) / Math.Max(1, step) * step); return Math.Clamp(v / s * s, least, most); }
    /// <summary>A card from its picture: big, for your own.</summary>
    internal static void CardFace(ImDrawListPtr draw, int card, Vector2 at, float high, float a, float turn = 0) {
        var wide = high * 5 / 7; var picture = Textures.GetFromManifestResource(typeof(Plugin).Assembly, "GrabbySlappy.Ui.cards_sheet.png").GetWrapOrEmpty(); var cell = card < 0 ? 52 : card; const float cols = 9, rows = 6; Vector2 u0 = new((cell % 9) / cols, (cell / 9) / rows), u1 = u0 + new Vector2(1 / cols, 1 / rows); var (s, c) = MathF.SinCos(turn); Vector2 P(float x, float y) => at + new Vector2(x * c - y * s, x * s + y * c); float x = wide / 2, y = high / 2, d = high * .025f;
        draw.AddQuadFilled(P(-x + d, -y + d) + new Vector2(d), P(x, -y + d) + new Vector2(d), P(x, y) + new Vector2(d), P(-x + d, y) + new Vector2(d), ImGui.GetColorU32(new Vector4(0, 0, 0, .30f * a))); draw.AddImageQuad(picture.Handle, P(-x, -y), P(x, -y), P(x, y), P(-x, y), u0, new Vector2(u1.X, u0.Y), u1, new Vector2(u0.X, u1.Y), ImGui.GetColorU32(new Vector4(1, 1, 1, a)));
    }

    internal readonly Dictionary<string, string> cardKnown = new();   // (whoever's been at a table with you: only here, for as long as the game's open)
    internal string CardName(string who, bool whole = false) {
        if(who.Length == 0) return "Nobody"; if(who == CardMe) return "You"; foreach(var r in pairs.All) if(r.Owner != 0 && CardLetters.Ident(r.Ident) == who && pairs.NameOf(r.Owner) is { Length: > 0 } theirs and not "Someone") return Short(theirs);
        // (not a pair of yours, but at the same table: whoever's near and goes by that. Gone since: as they were called)
        foreach(var obj in Objects) if(obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && CardLetters.Ident(IdentOf(obj.Address)) == who) return Short(obj.Name.TextValue); return cardKnown.TryGetValue(who, out var was) ? Short(was) : "Someone";
        string Short(string name) { if(name.Length > 0) { if(cardKnown.Count > 60) cardKnown.Clear(); cardKnown[who] = name; } var cut = name.IndexOf(' '); return !whole && cut > 0 ? name[..cut] : name; }
    }
    private readonly Dictionary<string, (string Name, double At)> cardNames = new();
    internal string CardNamed(string who) { if(cardNames.TryGetValue(who, out var had) && RpClock - had.At < 3) return had.Name; if(cardNames.Count > 40) cardNames.Clear(); var name = CardName(who); cardNames[who] = (name, RpClock); return name; }

    internal static string CardStakes(CardGame g) => g.Kind == CardKind.Poker ? $"blinds {CardRules.Short(g.Small)} / {CardRules.Short(g.Big)}" : g.Kind == CardKind.Roulette ? $"chips of {CardRules.Short(g.Big)}, up to {CardRules.Short(g.Top)} on a number" : $"bets {CardRules.Short(g.Big)} to {CardRules.Short(g.Top)}";
    internal static string CardCalled(CardKind kind) => kind switch { CardKind.Poker => "Poker", CardKind.Blackjack => "Blackjack", _ => "Roulette" };
    /// <summary>What's over a table before you're at it.</summary>
    internal static string CardOver(CardGame g) => $"{CardCalled(g.Kind)}   at least {CardRules.Short(g.Min)}   {g.Seats.Length - g.Room}/{g.Seats.Length}";
    internal static string CardDid(CardAct act, long much) => act switch { CardAct.Fold => "Folds", CardAct.Check => "Checks", CardAct.Call => "Calls " + CardRules.Short(much), CardAct.Raise => "Raises to " + CardRules.Short(much), CardAct.AllIn => "All in", CardAct.Bet => much > 0 ? "Bets " + CardRules.Short(much) : string.Empty, CardAct.Hit => "Hit", CardAct.Stand => "Stand", CardAct.Double => "Doubles", CardAct.Split => "Splits", CardAct.Won => "Wins " + CardRules.Short(much), CardAct.Lost => "Loses " + CardRules.Short(much), CardAct.Even => "Even", CardAct.Gone => "Gone", _ => string.Empty };

    // ---- drawn

    /// <summary>(The UI, every frame.)</summary>
    internal void DrawCards() {
        cardOver = false; cardTyping = 0; cardPeekHover = false; if(!config.Enabled || GameGui.GameUiHidden || phone.IsOut || Client.IsGPosing || SelfActor() is not { } me || cardLives.Count == 0 && (config.RpCardOwed?.Count ?? 0) == 0) return;
        var view = GameRoom.Now; var k = UiScale * BubbleUsual; var dt = Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f); ImGui.SetNextWindowPos(view.From); ImGui.SetNextWindowSize(view.Whole); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoInputs;
        try { if(ImGui.Begin("##slappycards", flags)) {
            var draw = ImGui.GetWindowDrawList(); var playing = cardMine.Length > 0 && cardLives.TryGetValue(cardMine, out var at) && at.Game is { Closed: false } && (cardIsDealer || at.Game.SeatOf(CardMe) >= 0) ? at : null; cardIn += ((playing != null ? 1 : 0) - cardIn) * (1 - MathF.Exp(-dt * 10));
            foreach(var live in cardLives.Values) if(live.Seen == renderFrame && live.Off < CardSees && live != playing) CardPillOver(draw, live, k);
            if(playing != null && CardItem(cardMine) is { } item) { CardTags(draw, playing, item, k); CardStrip(draw, view, playing, k); CardActs(draw, view, playing, k); CardPanel(draw, view, playing, k); CardPlayers(draw, view, playing, k); CardResult(draw, view, playing.Game!, k); }
            DrawCardStay(draw, view, playing, k);
            CardDebts(draw, view, k, playing != null); var warn = (float)(RpClock - cardWarnAt); if(cardWarn.Length > 0 && warn < 7) { var a = MathF.Min(1, (7 - warn) * 2) * MathF.Min(1, warn * 5); var wide = BubbleWide(cardWarn, 14 * k) + 40 * k; var mid = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .20f); CardGlass(draw, mid - new Vector2(wide, 32 * k) / 2, new(wide, 32 * k), a, .62f); CardText(draw, cardWarn, mid, 14 * k, CardBad with { W = a }); }
        }
        } finally { ImGui.End(); ImGui.PopStyleVar(2); }   // (whatever happens in there: nothing of ours left on the next window)
        if(cardOver || cardHeldSlider != 0) ImGui.SetNextFrameWantCaptureMouse(true);
    }

    /// <summary>Over a table you're near: what it is, what you need for it, who's at it.</summary>
    private void CardPillOver(ImDrawListPtr draw, CardLive live, float k) {
        if(!props.Find(live.Item, out var item) || !GameGui.WorldToScreen(CardFrameOf(item.P).World(Vector2.Zero, .62f), out var on)) return; var a = Math.Clamp((CardSees - live.Off) * 1.6f, 0, 1); var g = live.Game is { Closed: false } open ? open : null; var near = live.Off <= CardJoins; if(cardAsks == live.Key) return;
        if(g == null) { if(!live.Mine) { CardLabel(CardCalled(CardKindOf(item.P)) + "   not open yet", false); return; } if(CardLabel(near ? "Open the table" : "Your table   come closer to open it", near)) { cardAsks = live.Key; cardOpens = true; cardMoney = 0; cardAcceptAt = RpClock; } return; }
        var full = g.Room == 0; if(CardLabel(CardOver(g), near && !full && cardMine.Length == 0) ) { (cardAsks, cardOpens, cardPlace, cardMoney, cardTyped, cardAcceptAt) = (live.Key, false, -1, 0, string.Empty, RpClock); }
        CardText(draw, cardMine.Length > 0 ? CardStakes(g) : full ? "Full" : near ? "Click to sit down" : CardStakes(g) + (g.Hosted || g.Banked ? "" : ", no dealer"), on + new Vector2(0, 27 * k), 12 * k, CardDim with { W = .8f * a });
        // (its owner: the way to close it, or to change it)
        if(live.Mine && live.Keep != null && !g.Hosted && near && g.Taken == 0 && CardSmall(draw, on + new Vector2(BubbleWide(CardOver(g), 15 * k) / 2 + 38 * k, 0), FontAwesomeIcon.Cog, "settings_base", "Change what it's played for", k, a)) { cardAsks = live.Key; cardOpens = true; cardAcceptAt = RpClock; }
        bool CardLabel(string says, bool can) { var wide = BubbleWide(says, 15 * k) + 36 * k; var half = new Vector2(wide, 32 * k) / 2; var pressed = CardHit(on, half, can, out var over); if(over && can) half *= 1.04f; CardGlass(draw, on - half, half * 2, a, over && can ? .36f : .50f); CardText(draw, says, on, 15 * k, new(1, 1, 1, a * (can || !near ? 1 : .8f))); return pressed; }
    }

    internal static float CardLines(ImDrawListPtr draw, string text, Vector2 at, float wide, float size, Vector4 ink) {
        var y = at.Y; var line = string.Empty; foreach(var word in text.Split(' ')) { var next = line.Length == 0 ? word : line + " " + word; if(CardWide(next, size) > wide && line.Length > 0) { CardText(draw, line, new(at.X, y), size, ink, -1); y += size * 1.38f; line = word; } else line = next; } CardText(draw, line, new(at.X, y), size, ink, -1); return y + size * 1.38f;
    }
    // ---- everybody at it, and how they stand

    private static readonly GameView cardPlayersView = new("players"), wheelView = new("wheelplan"); private static readonly GameSpot cardActsSpot = new("cardacts"), cardOwedSpot = new("owed");
    internal bool cardButton; private (Vector2 Min, Vector2 Max) cardActsBox; private (Vector2 Min, Vector2 Whole, Vector2 Drawn, float By, bool Field) wheelBox;   // (a button's under the mouse; where they are)
    /// <summary>Somebody at the table, as they're told of: what they do or how it came out for them, what's in front of them, how far up or down they are since they sat down.</summary>
    internal readonly record struct CardPlayerRow(string Name, string Says, Vector4 Ink, List<int>? Cards, long? Money, long? Up, bool Now, bool Dim);

    /// <summary>All of them, on a panel: what each does, how it came out, what they have and how far up or down they are. (At blackjack that's beside their cards.)</summary>
    private void CardPlayers(ImDrawListPtr draw, GameRoom view, CardLive live, float k0) {
        var g = live.Game!; if(!config.RpCardPlayers || g.Kind == CardKind.Blackjack) return; var a = cardIn; var views = config.RpGameViews ??= new(); var rows = CardPlayerRows(g); const float wide = 300, pad = 12, line = 39;
        var whole = new Vector2(wide, 38 + rows.Count * line) * k0; var (min, by) = cardPlayersView.Place(views, view.Pos, view.Size, whole, new(26 * k0, view.Size.Y * .13f)); var k = k0 * by; GamePanels.Panel(draw, min, whole * by, k, a); float x = min.X + pad * k, end = min.X + (wide - pad) * k, y = min.Y + 17 * k; const string what = "chips, up or down";
        GamePanels.Heading(draw, "Players", new(x, y), end - x - GamePanels.Wide(what, 11 * k) - 8 * k, 14 * k, k, a); GamePanels.Text(draw, what, new(end, y), 11 * k, GamePanels.Dim, a, 1); y += 17 * k;
        foreach(var row in rows) {
            var dim = row.Dim ? .6f : 1; if(row.Now) draw.AddRectFilled(new(min.X + 5 * k, y), new(min.X + (wide - 5) * k, y + (line - 2) * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .09f * a)), 5 * k);
            GamePanels.Text(draw, row.Name, new(x, y + 12 * k), 13.5f * k, GamePanels.White, a * dim, -1); GamePanels.Text(draw, row.Says, new(x, y + 27 * k), 12 * k, row.Ink, a * dim, -1);
            if(row.Cards != null) for(var i = 0; i < row.Cards.Count; i++) CardFace(draw, row.Cards[i], new(x + (176 + i * 23) * k, y + 18.5f * k), 31 * k, a);
            if(row.Money is { } money) GamePanels.Text(draw, CardRules.Short(money), new(end, y + 12 * k), 13.5f * k, GamePanels.White, a * dim, 1); if(row.Up is { } up) GamePanels.Text(draw, CardUp(up), new(end, y + 27 * k), 12 * k, CardUpInk(up), a * dim, 1); y += line * k;
        }
        if(cardPlayersView.Pulled(draw, views, view.Pos, view.Size, whole, min, by, true, k0, a, out var over)) Save(); cardOver |= over;
    }
    private static string CardUp(long up) => up == 0 ? "even" : (up > 0 ? "+" : "-") + CardRules.Short(Math.Abs(up));
    private static Vector4 CardUpInk(long up) => up > 0 ? CardGood : up < 0 ? CardBad : GamePanels.Dim;
    /// <summary>Whoever deals or has the bank, then everybody by their seats.</summary>
    internal List<CardPlayerRow> CardPlayerRows(CardGame g) {
        var rows = new List<CardPlayerRow>(); if(g.Hosted || g.Banked) rows.Add(new(g.Host.Length > 0 ? CardNamed(g.Host) : "The table", g.Banked ? "Has the bank" : "Deals", GamePanels.Dim, null, g.Banked ? g.Bank : null, g.Banked ? g.Bank - g.BankBought : null, false, false)); var pays = g.Stage == CardStage.Pay;
        for(var i = 0; i < g.Seats.Length; i++) {
            var s = g.Seats[i]; if(!s.There) continue; var says = string.Empty; var ink = GamePanels.Dim; List<int>? cards = null; var turn = g.Turn == i && g.Stage < CardStage.Show; var out_ = s.Gone || s.Away && !s.In;
            if(g.Kind == CardKind.Poker) {
                // (cards that are shown: with what they make)
                var shown = s.Plays && g.Stage is CardStage.Show or CardStage.Pay && s.Hands[0].Count == 2 && s.Hands[0].TrueForAll(c => c >= 0); if(shown && s.Plays) cards = s.Hands[0]; var hand = cards != null && g.Table.Count >= 3 ? CardRules.KindName(CardNow([cards[0], cards[1]], g.Table)) : string.Empty;
                if(pays && s.Did == CardAct.Won) (says, ink) = ((hand.Length > 0 ? hand + ", wins " : "Wins ") + CardRules.Short(s.DidFor), CardGood); else if(hand.Length > 0) (says, ink) = (hand, CardWhite); else if(turn) (says, ink) = ("Thinks", CardWarm); else if(s.Folded) says = "Folded"; else if(s.In && !pays) (says, ink) = (CardDid(s.Did, s.DidFor), CardWhite); else if(!s.Away) says = g.Taken < 2 ? "Waits for somebody" : "In the next hand";
            } else {
                var bet = s.Bets[0]; if(g.Stage == CardStage.Bets && s.Who == CardMe && cardMe is { } me) { bet = 0; foreach(var b in me.Lays) bet += b.Much; } if(pays && s.In) (says, ink) = s.Did switch { CardAct.Won => ("Wins " + CardRules.Short(s.DidFor), CardGood), CardAct.Lost => ("Loses " + CardRules.Short(s.DidFor), CardBad), CardAct.Even => ("Even", CardWhite), _ => (string.Empty, ink) };
                else if(bet > 0) (says, ink) = ("Bets " + CardRules.Short(bet) + (g.Stage == CardStage.Bets && s.Done[0] ? ", ready" : string.Empty), CardWhite); else says = g.Stage == CardStage.Bets ? "Hasn't bet yet" : "No bet";
            }
            if(s.Gone) (says, ink) = ("Away, the seat's kept", CardWarm); else if(s.Leaves) says = "Leaves after this"; else if(s.Away && !s.In) says = "Sits out";
            rows.Add(new(CardNamed(s.Who), says, ink, cards, s.Money, g.Up(i), turn, out_ || s.Folded));
        }
        return rows;
    }

    /// <summary>First person, from straight above, or neither: kept for the next time.</summary>
    internal void CardLooks(bool eyes, bool above) { (config.RpCardEye, config.RpCardAbove) = (eyes, above); Save(); CardLook(eyes, above); }

    // ---- while you play

    // ---- what lies there, what it comes to, whose turn it is and for how long: on a panel to pull about and make bigger

    private static readonly GameView cardPanelView = new("cards"), cardHandsView = new("pokerhands"); private bool cardHands; private string cardChancesOf = string.Empty; private double[] cardChances = [];

    private void CardPanel(ImDrawListPtr draw, GameRoom view, CardLive live, float k0) {
        var g = live.Game!; if(g.Kind == CardKind.Roulette) return; var a = cardIn; var seat = g.SeatOf(CardMe); var jack = g.Kind == CardKind.Blackjack; var mine = !jack && seat >= 0 && g.Seats[seat].In && live.Heard != null ? cardMe?.Cards(live.Heard) : null; var views = config.RpGameViews ??= new();
        var rows = new List<(string Name, List<int> Cards, string Says, Vector4 Ink, bool Now, string Under, long? Up)>(); if(jack) CardJackRows(g, rows); var chances = mine != null && config.RpGameHelp && !g.Seats[seat].Folded && g.Stage is >= CardStage.First and < CardStage.Show ? CardChances(mine, g.Table) : null; var many = 0; if(chances != null) for(var i = 8; i > (int)CardNow(mine!, g.Table); i--) if(chances[i] >= .005) many++; many = Math.Min(many, 4);
        const float wide = 306, pad = 12; float tall = jack ? 62 + Math.Max(1, rows.Count) * 45 : 128 + (mine != null ? 24 : 0) + (chances != null ? 24 + Math.Max(1, many) * 19 : 0); var timed = CardThinks(g, out var who, out var left); if(timed) tall += 27; var whole = new Vector2(wide, tall) * k0;
        var (min, by) = cardPanelView.Place(views, view.Pos, view.Size, whole, new(view.Size.X - whole.X - 26 * k0, view.Size.Y * .13f)); var k = k0 * by; var size = whole * by; GamePanels.Panel(draw, min, size, k, a); var x = min.X + pad * k; var end = min.X + size.X - pad * k; var y = min.Y + 17 * k;
        GamePanels.Heading(draw, jack ? "Blackjack" : g.Stage switch { CardStage.Flop => "On the table: the flop", CardStage.Turn => "On the table: the turn", CardStage.River or CardStage.Show or CardStage.Pay => "On the table: the river", _ => "On the table" }, new(x, y), size.X - 2 * pad * k - (g.Pot > 0 && !jack ? GamePanels.Wide("Pot " + CardRules.Short(g.Pot), 14 * k) + 8 * k : 0), 14 * k, k, a); if(!jack && g.Pot > 0) GamePanels.Text(draw, "Pot " + CardRules.Short(g.Pot), new(end, y), 14 * k, CardWarm, a, 1); y += 17 * k;
        if(jack) {
            if(rows.Count == 0) { GamePanels.Text(draw, "Place your bets", new(x, y + 20 * k), 13 * k, GamePanels.Dim, a, -1); y += 45 * k; }
            foreach(var row in rows) {
                if(row.Now) draw.AddRectFilled(new(min.X + 5 * k, y), new(min.X + size.X - 5 * k, y + 43 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .08f * a)), 5 * k); GamePanels.Text(draw, row.Name, new(x, y + (row.Under.Length > 0 ? 14 : 21) * k), 13.5f * k, GamePanels.White, a, -1); GamePanels.Text(draw, row.Under, new(x, y + 30 * k), 11.5f * k, GamePanels.Dim, a, -1); if(row.Up is { } up) GamePanels.Text(draw, up == 0 ? "even" : "in all " + CardUp(up), new(end, y + 31 * k), 12 * k, CardUpInk(up), a, 1);
                var room = 92 * k; var step = MathF.Min(21 * k, room / MathF.Max(1, row.Cards.Count - 1)); for(var i = 0; i < row.Cards.Count; i++) CardFace(draw, row.Cards[i], new(x + 86 * k + i * step, y + 21 * k), 37 * k, a); GamePanels.Text(draw, row.Says, new(end, y + (row.Up != null ? 13 : 21) * k), 15 * k, row.Ink, a, 1); y += 45 * k;
            }
            GamePanels.Text(draw, CardHouse(g), new(x, y + 10 * k), 11.5f * k, GamePanels.Dim, a, -1); y += 20 * k;
        } else {
            var best = mine != null && g.Table.Count >= 3 ? CardRules.Making(mine, g.Table) : 0; for(var i = 0; i < 5; i++) { var at = new Vector2(x + (27 + i * 57) * k, y + 40 * k); if(i < g.Table.Count) CardFace(draw, g.Table[i], at, 74 * k, a * (best == 0 || (best >> 2 + i & 1) != 0 ? 1 : .55f)); else draw.AddRect(at - new Vector2(26, 37) * k, at + new Vector2(26, 37) * k, ImGui.GetColorU32(new Vector4(1, 1, 1, .16f * a)), 4 * k); } y += 88 * k;
            if(mine != null) { GamePanels.Text(draw, "You have", new(x, y + 8 * k), 13 * k, GamePanels.Dim, a, -1); Span<int> seven = stackalloc int[7]; seven.Fill(-1); (seven[0], seven[1]) = (mine[0], mine[1]); for(var i = 0; i < g.Table.Count && i < 5; i++) seven[2 + i] = g.Table[i]; GamePanels.Text(draw, g.Seats[seat].Folded ? "folded" : CardRules.Called(CardRules.Best(seven)), new(end, y + 8 * k), 14.5f * k, CardWarm, a, 1); y += 24 * k; }
            if(chances != null) {
                GamePanels.Text(draw, many > 0 ? "What it may still become" : "It hardly gets any better", new(x, y + 10 * k), 12 * k, GamePanels.Dim, a, -1); y += 24 * k; var shown = 0;
                for(var i = 8; i > (int)CardNow(mine!, g.Table) && shown < many; i--) { if(chances[i] < .005) continue; shown++; GamePanels.Text(draw, CardRules.KindName((CardRules.Hand)i), new(x, y + 6 * k), 12.5f * k, GamePanels.White, a, -1); var from = x + 112 * k; var to = end - 40 * k; draw.AddRectFilled(new(from, y + 3 * k), new(to, y + 9 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .12f * a)), 3 * k); draw.AddRectFilled(new(from, y + 3 * k), new(from + (to - from) * (float)Math.Clamp(chances[i], .02, 1), y + 9 * k), ImGui.GetColorU32(CardGood with { W = a }), 3 * k); GamePanels.Text(draw, chances[i] < .01 ? "<1%" : $"{chances[i] * 100:0}%", new(end, y + 6 * k), 12.5f * k, GamePanels.White, a, 1); y += 19 * k; }
                if(many == 0) y += 19 * k;
            }
        }
        // (how long whoever's turn it is still has: gone by, and it's done for them)
        if(timed) { var share = Math.Clamp(left / g.Secs, 0, 1); var ink = share < .25f ? CardBad : CardWarm; GamePanels.Text(draw, who == CardMe ? "Your turn" : who.Length == 0 ? "Bets close" : CardNamed(who) + " thinks", new(x, y + 9 * k), 12.5f * k, GamePanels.White, a, -1); GamePanels.Text(draw, $"{Math.Max(0, (int)MathF.Ceiling(left))} s", new(end, y + 9 * k), 13.5f * k, ink, a, 1); draw.AddRectFilled(new(x, y + 19 * k), new(end, y + 22 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .12f * a)), 2 * k); draw.AddRectFilled(new(x, y + 19 * k), new(x + (end - x) * share, y + 22 * k), ImGui.GetColorU32(ink with { W = a }), 2 * k); }
        if(cardPanelView.Pulled(draw, views, view.Pos, view.Size, whole, min, by, true, k0, a, out var over)) Save(); cardOver |= over; if(cardHands && !jack) CardHandsShown(draw, view, mine != null && !g.Seats[seat].Folded ? CardNow(mine, g.Table) : null, k0, a);
    }
    private bool CardThinks(CardGame g, out string who, out float left) {
        who = string.Empty; left = 0; if(g.Turn < 0 || cardTurnFor != g.TurnNo || g.Stage is >= CardStage.Show and not CardStage.Play) return false; who = g.Seats[g.Turn].Who; left = g.Secs - (float)(RpClock - cardTurnAt); return true;
    }
    private static CardRules.Hand CardNow(int[] own, IReadOnlyList<int> table) { Span<int> seven = stackalloc int[7]; seven.Fill(-1); (seven[0], seven[1]) = (own[0], own[1]); for(var i = 0; i < table.Count && i < 5; i++) seven[2 + i] = table[i]; return CardRules.KindOf(CardRules.Best(seven)); }
    private double[] CardChances(int[] own, IReadOnlyList<int> table) { var of = string.Join(',', own) + "|" + string.Join(',', table); if(of != cardChancesOf) (cardChancesOf, cardChances) = (of, CardRules.Chances(own, table)); return cardChances; }

    /// <summary>The dealer, you, the others: their cards, what they come to; once it's over, who's won.</summary>
    private void CardJackRows(CardGame g, List<(string Name, List<int> Cards, string Says, Vector4 Ink, bool Now, string Under, long? Up)> rows) {
        if(g.Table.Count == 0) { for(var i = 0; i < g.Seats.Length; i++) if(g.Seats[i] is { There: true } s) rows.Add((CardNamed(s.Who), s.Hands[0], s.Bets[0] > 0 ? "bets " + CardRules.Short(s.Bets[0]) : s.Away ? "sits out" : "no bet yet", s.Bets[0] > 0 ? CardWarm : GamePanels.Dim, false, string.Empty, g.Up(i))); return; } var done = g.Stage == CardStage.Pay; rows.Add((cardIsDealer ? "You deal" : "Dealer", g.Table, CardComesTo(g, g.Table, false), CardRules.Total(g.Table).Total > 21 ? CardBad : CardWhite, g.Stage == CardStage.Dealer, string.Empty, g.Banked ? g.Bank - g.BankBought : null)); var me = g.SeatOf(CardMe);
        foreach(var i in Enumerable.Range(0, g.Seats.Length).OrderBy(i => i == me ? -1 : i)) {
            var s = g.Seats[i]; if(!s.In) continue; var two = s.Hands[1].Count > 0;
            for(var h = 0; h < (two ? 2 : 1); h++) { if(s.Hands[h].Count == 0) continue; var says = CardComesTo(g, s.Hands[h], !two); var ink = CardRules.Total(s.Hands[h]).Total > 21 ? CardBad : g.Turn == i && g.Which == h ? CardWarm : CardWhite; if(done && h == 0) (says, ink) = s.Did switch { CardAct.Won => ("wins " + CardRules.Short(s.DidFor), CardGood), CardAct.Lost => ("loses " + CardRules.Short(s.DidFor), CardBad), CardAct.Even => ("even", CardWhite), _ => (says, ink) }; rows.Add(((i == me ? "You" : CardNamed(s.Who)) + (two ? h == 0 ? " (1)" : " (2)" : string.Empty), s.Hands[h], says, ink, g.Turn == i && g.Which == h, s.Bets[h] > 0 ? "bet " + CardRules.Short(s.Bets[h]) : string.Empty, h == 0 ? g.Up(i) : null)); }
        }
    }
    private static string CardComesTo(CardGame g, List<int> cards, bool natural) { var (t, soft) = CardRules.Total(cards); var hidden = cards.Any(c => c < 0); return hidden ? $"{t} + ?" : (natural || cards == g.Table) && CardRules.Natural(cards) ? "Blackjack" : t > 21 ? $"{t} bust" : cards != g.Table && g.Charlies(cards) ? $"{t}, charlie" : soft && t < 21 ? $"{t - 10} or {t}" : t.ToString(); }
    /// <summary>What's played by at that table, in a line.</summary>
    internal static string CardHouse(CardGame g) => "Dealer draws to 17. " + (g.Splits switch { 1 => "Split pairs only", 2 => "No splitting", _ => "Split cards worth the same" }) + (g.Charlie > 0 ? $". {g.Charlie} cards win" : string.Empty);

    /// <summary>How it came out for you, big, while the table's paid.</summary>
    private void CardResult(ImDrawListPtr draw, GameRoom view, CardGame g, float k) {
        var seat = g.SeatOf(CardMe); var on = g.Stage == CardStage.Pay && (seat >= 0 && g.Seats[seat].In || !Banks(g) && g.Seats.Any(s => s.Did == CardAct.Won)); if(!on) { cardPaidAt = RpClock; return; } var since = (float)(RpClock - cardPaidAt); var a = cardIn * Math.Clamp(since * 5, 0, 1) * Math.Clamp(5.5f - since, 0, 1); if(a <= .01f) return;
        string big, small = string.Empty; var ink = CardWhite; var s = seat >= 0 ? g.Seats[seat] : null;
        if(!Banks(g)) { var won = g.Seats.Where(o => o.Did == CardAct.Won && o.Won > 0).ToArray(); if(won.Length == 0) return; var me = s is { Did: CardAct.Won, Won: > 0 }; big = me ? "You win " + CardRules.Short(s!.Won) : string.Join(" and ", won.Select(o => CardNamed(o.Who))) + (won.Length > 1 ? " win " : " wins ") + CardRules.Short(won[0].Won); ink = me ? CardGood : CardWhite; var one = me ? s! : won[0]; if(one.Hands[0].Count == 2 && one.Hands[0].All(c => c >= 0) && g.Table.Count >= 3) small = CardRules.Called(CardBestOf(one.Hands[0], g.Table)); }
        else {
            var hands = s!.Hands; var bust = g.Kind == CardKind.Blackjack && hands[0].Count > 0 && hands.All(h => h.Count == 0 || CardRules.Total(h).Total > 21); var natural = g.Kind == CardKind.Blackjack && hands[1].Count == 0 && CardRules.Natural(hands[0]); var charlie = g.Kind == CardKind.Blackjack && hands.Any(g.Charlies);
            (big, ink) = s.Did switch { CardAct.Won => ("You win " + CardRules.Short(s.DidFor), CardGood), CardAct.Lost => ("You lose " + CardRules.Short(s.DidFor), CardBad), CardAct.Even => ("Even", CardWhite), _ => (string.Empty, CardWhite) }; if(big.Length == 0) return; var his = CardRules.Total(g.Table).Total;
            if(g.Kind == CardKind.Blackjack) small = natural && s.Did == CardAct.Won ? "Blackjack, three to two" : charlie && s.Did == CardAct.Won ? $"{g.Charlie} cards and not over" : bust ? "Over 21" : CardRules.Natural(g.Table) && !natural ? "The dealer has blackjack" : his > 21 ? $"The dealer's over, with {his}" : hands[1].Count > 0 ? $"The dealer has {his}" : $"{CardRules.Total(hands[0]).Total} against the dealer's {his}" + (s.Did == CardAct.Even ? ", your bet's back" : string.Empty);
        }
        var mid = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .30f); var high = 34 * k; var wide = MathF.Max(GamePanels.Wide(big, high), GamePanels.Wide(small, 15 * k)) + 60 * k; var tall = (small.Length > 0 ? 82 : 60) * k; GamePanels.Panel(draw, mid - new Vector2(wide, tall) / 2, new(wide, tall), k, a, .95f, 10); GamePanels.Text(draw, big, mid - new Vector2(0, small.Length > 0 ? 12 * k : 0), high, ink, a); GamePanels.Text(draw, small, mid + new Vector2(0, 23 * k), 15 * k, GamePanels.White, a);
        static bool Banks(CardGame g) => g.Kind != CardKind.Poker;
    }
    private double cardPaidAt;
    private static int CardBestOf(IReadOnlyList<int> own, IReadOnlyList<int> table) { Span<int> seven = stackalloc int[7]; seven.Fill(-1); (seven[0], seven[1]) = (own[0], own[1]); for(var i = 0; i < table.Count && i < 5; i++) seven[2 + i] = table[i]; return CardRules.Best(seven); }

    private static readonly (string Name, string What, int[] Cards, int Counts)[] cardHandList = {   // (Counts: that many of them make it)
        ("Royal flush", "Ten to ace, one suit", [13, 25, 24, 23, 22], 5), ("Straight flush", "Five in a row, one suit", [8, 7, 6, 5, 4], 5), ("Four of a kind", "Four the same", [11, 24, 37, 50, 2], 4), ("Full house", "Three and a pair", [9, 22, 35, 7, 46], 5), ("Flush", "Five of one suit", [26, 36, 34, 31, 28], 5),
        ("Straight", "Five in a row", [9, 21, 33, 45, 5], 5), ("Three of a kind", "Three the same", [6, 19, 45, 38, 1], 3), ("Two pair", "Twice two the same", [10, 23, 29, 42, 13], 4), ("Pair", "Two the same", [8, 34, 13, 51, 4], 2), ("High card", "Nothing: the highest counts", [13, 11, 34, 43, 2], 1) };
    /// <summary>Every hand there is, the best on top; yours lit.</summary>
    private void CardHandsShown(ImDrawListPtr draw, GameRoom view, CardRules.Hand? now, float k0, float a) {
        var whole = new Vector2(330, 44 + cardHandList.Length * 39) * k0; var views = config.RpGameViews ??= new(); var (min, by) = cardHandsView.Place(views, view.Pos, view.Size, whole, new((config.RpCardPlayers ? 338 : 26) * k0, view.Size.Y * .13f)); var k = k0 * by; GamePanels.Panel(draw, min, whole * by, k, a); GamePanels.Heading(draw, "Poker hands, the best first", min + new Vector2(12, 18) * k, whole.X * by - 24 * k, 14 * k, k, a); var y = min.Y + 34 * k;
        for(var i = 0; i < cardHandList.Length; i++) { var (name, what, cards, counts) = cardHandList[i]; var lit = now is { } n && (int)n == Math.Min(8, 9 - i) && i != 0; if(lit) draw.AddRectFilled(new(min.X + 5 * k, y), new(min.X + whole.X * by - 5 * k, y + 38 * k), ImGui.GetColorU32(CardWarm with { W = .22f * a }), 5 * k); GamePanels.Text(draw, name, new(min.X + 12 * k, y + 12 * k), 13.5f * k, lit ? CardWarm : GamePanels.White, a, -1); GamePanels.Text(draw, lit ? "That's what you have" : what, new(min.X + 12 * k, y + 27 * k), 11 * k, GamePanels.Dim, a, -1); for(var c = 0; c < 5; c++) CardFace(draw, cards[c], new(min.X + (194 + c * 29) * k, y + 19 * k), 35 * k, a * (c < counts ? 1 : .38f)); y += 39 * k; }
        if(cardHandsView.Pulled(draw, views, view.Pos, view.Size, whole, min, by, true, k0, a, out var over)) Save(); cardOver |= over;
    }

    /// <summary>Over everybody at it: who they are, what they've in front of them, what they just did; over the chips, how much that is.</summary>
    private void CardTags(ImDrawListPtr draw, CardLive live, RpItem item, float k) {
        var g = live.Game!; var a = cardIn; var table = CardFrameOf(item.P); var now = RpClock;
        for(var i = g.Hosted ? -1 : 0; i < g.Seats.Length; i++) {
            var s = i < 0 ? null : g.Seats[i]; if(i >= 0 && !s!.There) continue; var who = i < 0 ? g.Host : s!.Who; var mine = who == CardMe; if(mine && cardEye) continue; CardSitter? sits = null; foreach(var o in cardSits.Values) if(o.Key == live.Key && o.Seat == i) sits = o; var place = CardTable.At(g.Kind, g.Hosted, i);
            var over = sits is { Eye: var eye, W: > .5f } && eye != default ? eye + Vector3.UnitY * (.20f * sits.Body.Hips + .04f) : table.World(place.Seat, .75f); if(!GameGui.WorldToScreen(over, out var on)) continue; on.Y -= 12 * k; var turn = i >= 0 && g.Turn == i; var name = CardNamed(who); var holds = i < 0 ? g.Kind == CardKind.Blackjack ? CardRules.Short(g.Bank) : "deals" : CardRules.Short(s!.Money);
            float size = 13 * k, gap = 7 * k, wide = BubbleWide(name, size) + gap + BubbleWide(holds, size) + 24 * k, high = 25 * k; CardHit(on, new Vector2(wide, high) / 2, false, out var hover); var gone = live.Care?.Of(who); var dim = s is { Gone: true } || gone != null ? .55f : s is { In: false } && g.Stage is > CardStage.Shuffle and not CardStage.Bets || s is { Folded: true } ? .60f : 1; CardGlass(draw, on - new Vector2(wide, high) / 2, new(wide, high), a * MathF.Max(dim, .75f), .52f);
            CardText(draw, name, on + new Vector2(-wide / 2 + 12 * k, 0), size, new(1, 1, 1, a * dim), -1); CardText(draw, holds, on + new Vector2(wide / 2 - 12 * k, 0), size, CardWarm with { W = a * dim }, 1);
            if(turn) { var left = cardTurnFor == g.TurnNo ? Math.Clamp(1 - (float)(now - cardTurnAt) / g.Secs, 0, 1) : 1; draw.AddRectFilled(on + new Vector2(-wide / 2 + 12 * k, high / 2 - 3.6f * k), on + new Vector2(-wide / 2 + 12 * k + (wide - 24 * k) * left, high / 2 - 2 * k), ImGui.GetColorU32((left < .25f ? CardBad : CardWarm) with { W = a }), k); }
            // (what they have on them: with the mouse there, and for a while as they sit down)
            var has = i < 0 ? g.HostGil : s!.Gil; if(hover) BubblePill($"has {CardRules.Full(has)} gil on them, brought {CardRules.Short(i < 0 ? g.BankBought : s!.Bought)}", on + new Vector2(0, -26 * k), 0, a, k, false); else if(gone != null || s is { Gone: true }) CardText(draw, gone == null ? "Away, the seat's kept" : gone.Asked ? "Not back yet" : $"Back in {Math.Max(0, (int)Math.Ceiling(gone.Till - now))} s?", on + new Vector2(0, 19 * k), 11 * k, CardWarm with { W = .85f * a }); else if(!mine) CardText(draw, "has " + CardRules.Short(has), on + new Vector2(0, 19 * k), 10.5f * k, CardDim with { W = .62f * a * dim });
            if(s is { Gone: false } && live.Scene != null) { var says = s.Away ? "Sits out" : s.Leaves ? "Leaves after this" : CardDid(s.Did, s.DidFor); if(!cardDone.TryGetValue(who, out var did) || did.No != s.DidNo) cardDone[who] = did = (s.DidNo, now); var ago = (float)(now - did.At); if(says.Length > 0 && (ago < 3.2f || s.Away || s.Did == CardAct.AllIn && s.Plays || s.Did == CardAct.Fold && s.Folded) && !hover) { var fade = s.Away || s.Folded || s.Did == CardAct.AllIn ? 1 : Math.Clamp((3.2f - ago) * 2, 0, 1); BubblePill(says, on + new Vector2(0, -26 * k * SmoothStep(MathF.Min(1, ago * 6))), 0, a * fade * (s.Folded ? .75f : 1), k, s.Folded); } }
        }
        if(g.Turn >= 0 && cardTurnFor != g.TurnNo) (cardTurnFor, cardTurnAt) = (g.TurnNo, now);
        // how much lies where
        void Much(Vector2 at, long much, string before = "") { if(much > 0 && GameGui.WorldToScreen(table.World(at, .055f), out var on)) CardText(draw, before + CardRules.Short(much), on + new Vector2(0, -8 * k), 12 * k, new(1, 1, 1, .92f * a)); }
        for(var i = 0; i < g.Seats.Length; i++) if(!live.Scene.Chips[6 + i].Flies) Much(CardTable.BetAt(CardTable.At(g.Kind, g.Hosted, i), g.Kind, live.Nears[i]), live.Scene.Chips[6 + i].Shows); Much(CardTable.PotAt, live.Scene.Chips[CardScene.Pot].Shows, "Pot ");
        if(g.Kind == CardKind.Blackjack) { for(var i = 0; i < g.Seats.Length; i++) for(var h = 0; h < 2; h++) if(g.Seats[i].Hands[h].Count > 0 && (g.Seats[i].Who != CardMe || g.Seats[i].Hands[1].Count > 0)) { var (at, _) = CardTable.JackAt(CardTable.At(g.Kind, true, i), h, g.Seats[i].Hands[h].Count - 1, g.Seats[i].Hands[1].Count > 0); Total(at, g.Seats[i].Hands[h], g.Turn == i && g.Which == h); } if(g.Table.Count > 0) Total(CardTable.DealersAt(g.Table.Count - 1).At, g.Table, false); }
        void Total(Vector2 at, List<int> cards, bool turn) { if(!GameGui.WorldToScreen(table.World(at, .03f), out var on)) return; var (t, soft) = CardRules.Total(cards); var known = cards.Count(c => c >= 0); if(known == 0) return; var says = known == cards.Count && CardRules.Natural(cards) ? "Blackjack" : t > 21 ? $"{t} bust" : soft && t < 21 ? $"{t - 10}/{t}" : t.ToString(); CardText(draw, says, on + new Vector2(0, -17 * k), 13 * k, (t > 21 ? CardBad : turn ? CardWarm : CardWhite) with { W = a }); }
    }
    private readonly Dictionary<string, (int No, double At)> cardDone = new(); private int cardTurnFor = -1; private double cardTurnAt;

    /// <summary>What's played, for how much, how you stand; the ways of looking at it and out of it.</summary>
    private void CardStrip(ImDrawListPtr draw, GameRoom view, CardLive live, float k) {
        var g = live.Game!; var a = cardIn; var seat = g.SeatOf(CardMe); var up = cardIsDealer ? g.Banked ? g.Bank - g.BankBought : 0 : seat >= 0 ? g.Up(seat) : 0; string first = CardCalled(g.Kind), mid = CardStakes(g), last = cardIsDealer && g.Kind == CardKind.Poker ? "you deal" : (up >= 0 ? "+" : "-") + CardRules.Short(Math.Abs(up)); float wide = BubbleWide(first, 15 * k) + BubbleWide(mid, 13 * k) + BubbleWide(last, 15 * k) + 76 * k, high = 32 * k;
        var at = config.RpCardAt.X < 0 ? view.Pos + new Vector2(view.Size.X / 2, 46 * k) : view.At(config.RpCardAt, new(wide / 2, high)); at.X = MathF.Max(at.X, view.Pos.X + MathF.Min(wide / 2 + 164 * k, view.Size.X / 2 + 90 * k)); var mouse = ImGui.GetMousePos(); var over = MathF.Abs(mouse.X - at.X) < wide / 2 && MathF.Abs(mouse.Y - at.Y) < high / 2 && cardHeldSlider == 0; cardOver |= over || cardStripDrag; if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) its.Handles.OpenFor(live.Item); if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) (cardStripDrag, cardStripGrab) = (true, at - mouse); if(cardStripDrag) { if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) config.RpCardAt = mouse + cardStripGrab - view.From; else { cardStripDrag = false; Save(); } }
        CardGlass(draw, at - new Vector2(wide, high) / 2, new(wide, high), a, .55f); CardText(draw, first, new(at.X - wide / 2 + 18 * k, at.Y), 15 * k, new(1, 1, 1, a), -1); CardText(draw, mid, new(at.X - wide / 2 + BubbleWide(first, 15 * k) + 38 * k, at.Y), 13 * k, CardDim with { W = .75f * a }, -1); CardText(draw, last, new(at.X + wide / 2 - 18 * k, at.Y), 15 * k, (last[0] == '-' ? CardBad : last[0] == '+' && up > 0 ? CardGood : CardWhite) with { W = a }, 1);
        var x = at.X + wide / 2 + 17 * k; if(CardSmall(draw, new(x, at.Y), FontAwesomeIcon.Times, "settings_base", cardIsDealer ? "Close the table, and settle up" : g.Quiet || seat >= 0 && !g.Seats[seat].Plays ? "Get up, and settle up" : "Get up: folds this hand", k, a)) { if(cardLeaveAt > 0 && RpClock - cardLeaveAt < 4) { cardLeaveAt = 0; CardGetUp(); return; } cardLeaveAt = RpClock; } if(RpClock - cardLeaveAt < 4) CardText(draw, "Once more to leave", new(x + 18 * k, at.Y), 12 * k, CardWarm with { W = a }, -1);
        x = at.X - wide / 2 - 17 * k; Vector2 Next() { var on = new Vector2(x, at.Y); x -= 28 * k; return on; } if(cardSat && !cardEyeAsked) { cardEyeAsked = true; CardLook(config.RpCardEye, config.RpCardAbove); } if(!cardSat) cardEyeAsked = false;
        if(CardSmall(draw, Next(), FontAwesomeIcon.Eye, "cum_base", cardEye ? "First person: click to go back behind you" : "First person", k, a, cardEye)) CardLooks(!cardEye, false); if(CardSmall(draw, Next(), FontAwesomeIcon.ArrowDown, "cum_base", cardAbove ? "Top down: click to go back behind you" : "Top down", k, a, cardAbove)) CardLooks(false, !cardAbove);
        if(seat >= 0) { var s = g.Seats[seat]; if(CardSmall(draw, Next(), s.Away ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause, "settings_base", s.Away ? "Play on" : "Sit out the next hands", k, a)) cardMe?.Want(CardWant.Away, s.Away ? 0 : 1); }
        if(g.Kind != CardKind.Blackjack && CardSmall(draw, Next(), FontAwesomeIcon.Users, "settings_base", config.RpCardPlayers ? "Put the players away" : "Everybody here, and how they stand", k, a, config.RpCardPlayers)) { config.RpCardPlayers ^= true; Save(); }
        if(g.Kind == CardKind.Poker && CardSmall(draw, Next(), FontAwesomeIcon.Question, "settings_base", cardHands ? "Put the list of hands away" : "Which hands there are, the best first", k, a, cardHands)) cardHands ^= true;
        if(seat >= 0) { var s = g.Seats[seat]; if(g.Quiet && CardGil() > s.Money && (g.Most == 0 || s.Money < g.Most) && CardSmall(draw, Next(), FontAwesomeIcon.Plus, "heart_base", "Bring " + CardRules.Short(CardTopUp(g, s)) + " more", k, a)) cardMe?.Want(CardWant.More, CardTopUp(g, s)); }
        var says = !cardIsDealer && !cardSat ? cardRing != null ? config.RpCardWalks ? "On your way to your seat" : "Go to your seat" : "Stand still to sit down" : g.Kind == CardKind.Poker ? g.Taken < 2 ? "Waiting for somebody to play with" : g.Stage is CardStage.Open or CardStage.Shuffle ? "Shuffling" : string.Empty : g.Stage == CardStage.Bets ? cardIsDealer ? g.Taken == 0 ? "Waiting for players" : "They place their bets" : string.Empty : string.Empty; CardText(draw, says, at + new Vector2(0, high / 2 + 12 * k), 13 * k, new(1, 1, 1, a));
        var under = says.Length > 0 ? 29 : 13; if(g.Kind == CardKind.Roulette && g.Past.Count > 0) { WheelPast(draw, at + new Vector2(0, high / 2 + (under + 4) * k), g, k, a); under += 26; }
        if(g.Banked && live.Checked) { var by = at + new Vector2(0, high / 2 + under * k); var what = g.Kind == CardKind.Roulette ? "Last number was" : "Last round's cards were"; CardText(draw, live.Fair ? what + " as promised" : what + "n't as promised", by, 11.5f * k, (live.Fair ? CardDim : CardBad) with { W = .7f * a }); }
    }
    private double cardLeaveAt = -9; private bool cardEyeAsked;
    internal static long CardTopUp(CardGame g, CardSeat s) => Math.Max(g.Small, Math.Min(g.Most > 0 ? g.Most - s.Money : g.Min, Math.Max(g.Min, 0)));

    /// <summary>Your cards, and what there's for you to do.</summary>
    private void CardActs(ImDrawListPtr draw, GameRoom view, CardLive live, float k) {
        var views = config.RpGameViews ??= new(); var mid = cardActsSpot.Place(views, view, view.Pos + new Vector2(view.Size.X / 2, view.Size.Y - 168 * k), new Vector2(-285, -40) * k, new Vector2(275, 100) * k); (cardButton, cardActsBox) = (false, default); CardActsAt(draw, view, live, mid, k);
        // (pulled about by whatever of it isn't a button)
        if(cardActsBox == default && !cardActsSpot.Held) return; if(cardActsSpot.Pulled(views, view, mid, cardActsBox.Min, cardActsBox.Max, !cardButton && cardHeldSlider == 0, out var over) && cardActsSpot.Moved) Save(); cardOver |= over;
    }
    private void CardActsAt(ImDrawListPtr draw, GameRoom view, CardLive live, Vector2 mid, float k) {
        var g = live.Game!; var a = cardIn; var seat = g.SeatOf(CardMe); if(cardIsDealer) { CardDeals(draw, live, mid, k, a); return; } if(seat < 0) return; var s = g.Seats[seat]; var turn = g.Turn == seat && !(cardMe?.Waits(CardWant.Do) ?? false); cardBar += ((turn || g.Kind == CardKind.Blackjack && g.Stage == CardStage.Bets ? 1 : 0) - cardBar) * .25f;
        if(s.Away) { if(CardPill(draw, "Play on", mid + new Vector2(0, 40 * k), 120 * k, k, a, true, CardWarm, 15, 34)) cardMe?.Want(CardWant.Away, 0); return; }
        if(s.Money < g.Big && g.Quiet && !s.In | g.Stage == CardStage.Bets && s.Bets[0] == 0) { CardText(draw, "Nothing left to play with", mid + new Vector2(0, 8 * k), 14 * k, new(1, 1, 1, a)); var more = CardTopUp(g, s); if(CardPill(draw, "Bring " + CardRules.Short(more) + " more", mid + new Vector2(0, 40 * k), 190 * k, k, a, CardGil() - s.Bought + s.Money >= more, CardWarm, 15, 34)) cardMe?.Want(CardWant.More, more); return; }
        if(g.Kind == CardKind.Roulette) { if(CardItem(cardMine) is not { } on) return; CardWheel(draw, view, live, g, s, seat, on, k, a);
            if(wheelView.Pulled(draw, config.RpGameViews!, view.Pos, view.Size, wheelBox.Whole, wheelBox.Min, wheelBox.By, !cardButton && !wheelBox.Field, k, a, out var pulls, wheelBox.Drawn)) Save(); cardOver |= pulls; return; }
        if(g.Kind == CardKind.Poker) CardPoker(draw, live, g, s, seat, mid, turn, k, a); else CardJack(draw, live, g, s, seat, mid, turn, k, a);
    }
    private void CardPoker(ImDrawListPtr draw, CardLive live, CardGame g, CardSeat s, int seat, Vector2 mid, bool turn, float k, float a) {
        var mine = live.Heard != null ? cardMe?.Cards(live.Heard) : null; if(!s.In || g.Stage is CardStage.Open or CardStage.Shuffle) return; var high = 92 * k; var left = mid + new Vector2(-196 * k, 28 * k); var dim = s.Folded ? .45f : 1; CardHit(left, new Vector2(74, 52) * k, false, out cardPeekHover); cardPeekHover &= s.Plays; cardActsBox = (left - new Vector2(72, 54) * k, mid + new Vector2(240, 76) * k);
        for(var i = 0; i < 2; i++) CardFace(draw, mine?[i] ?? -1, left + new Vector2((i * 2 - 1) * 33 * k, i * 2 * k), high, a * dim, (i * 2 - 1) * .05f);
        var x = mid.X - 104 * k; var called = string.Empty; if(mine != null) { Span<int> seven = stackalloc int[7]; seven.Fill(-1); (seven[0], seven[1]) = (mine[0], mine[1]); for(var i = 0; i < g.Table.Count && i < 5; i++) seven[2 + i] = g.Table[i]; called = CardRules.Called(CardRules.Best(seven)); }
        CardShade(draw, new(x - 14 * k, mid.Y - 24 * k), new(x + 344 * k, mid.Y + (turn ? 70 : 30) * k), k, a);
        CardText(draw, s.Folded ? "Folded" : called, new(x, mid.Y - 8 * k), 16 * k, new(1, 1, 1, a), -1); if(g.Pot > 0) CardText(draw, "Pot " + CardRules.Short(g.Pot), new(x + 330 * k, mid.Y - 8 * k), 13 * k, CardDim with { W = .8f * a }, 1); if(!turn) { if(g.Betting && g.Turn >= 0 && !s.Folded) CardText(draw, CardNamed(g.Seats[g.Turn].Who) + (g.Turn == seat ? "..." : "'s turn"), new(x, mid.Y + 16 * k), 13 * k, CardDim with { W = .8f * a }, -1); return; }
        var c = g.Choice(seat); if(cardToFor != g.TurnNo) { cardToFor = g.TurnNo; cardTo = Math.Clamp(CardStep_(g.High > 0 ? g.High * 2 + (g.Pot - g.High) / 2 : g.Pot * 2 / 3, g.Small, c.Least, c.Most), c.Least, c.Most); } cardTo = Math.Clamp(cardTo, c.Least, c.Most); var y = mid.Y + 22 * k; var b = a * cardBar;
        if(CardPill(draw, "Fold", new(x + 40 * k, y), 80 * k, k, b, true, CardDim, 15, 34)) cardMe!.Do(g, CardAct.Fold); if(CardPill(draw, c.Call <= 0 ? "Check" : c.Call >= s.Money ? "All in " + CardRules.Short(c.Call) : "Call " + CardRules.Short(c.Call), new(x + 146 * k, y), 122 * k, k, b, true, CardWhite, 15, 34)) cardMe!.Do(g, CardAct.Call);
        if(!c.Can) return; var all = cardTo >= c.Most; if(CardPill(draw, all ? "All in " + CardRules.Short(c.Most) : (g.High > 0 ? "Raise to " : "Bet ") + CardRules.Short(cardTo), new(x + 270 * k, y), 120 * k, k, b, true, CardWarm, 15, 34)) cardMe!.Do(g, all ? CardAct.AllIn : CardAct.Raise, cardTo);
        y += 31 * k; if(c.Most > c.Least) cardTo = CardSlide(draw, 77, new(x + 216 * k, y), 220 * k, cardTo, c.Least, c.Most, g.Small, k, b); long To(double pots) => Math.Clamp(CardStep_(g.High + (long)((g.Pot + c.Call) * pots), g.Small, c.Least, c.Most), c.Least, c.Most); var bx = x + 22 * k; foreach(var (says, to) in new[] { ("½ pot", To(.5)), ("Pot", To(1)) }) { var w = says.Length > 3 ? 48 : 36; if(CardPill(draw, says, new(bx, y), w * k, k, b, true, cardTo == to ? CardWarm : CardDim, 11.5f, 22)) cardTo = to; bx += 44 * k; }
        CardTime(draw, new(x, mid.Y + 42 * k), g, k, b);
    }
    internal static void CardShade(ImDrawListPtr draw, Vector2 min, Vector2 max, float k, float a) => draw.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(.04f, .055f, .09f, .46f * a)), 14 * k);
    private void CardTime(ImDrawListPtr draw, Vector2 at, CardGame g, float k, float a) { if(cardTurnFor != g.TurnNo) return; var left = g.Secs - (float)(RpClock - cardTurnAt); CardText(draw, Math.Max(0, (int)MathF.Ceiling(left)) + " s", at + new Vector2(330 * k + 16 * k, -20 * k), 15 * k, (left < 6 ? CardBad : CardWarm) with { W = a }); }
    private void CardJack(ImDrawListPtr draw, CardLive live, CardGame g, CardSeat s, int seat, Vector2 mid, bool turn, float k, float a) {
        if(g.Stage == CardStage.Bets) {
            var has = s.Bets[0]; var top = Math.Min(g.Top, s.Money + has); if(cardBetting <= 0) cardBetting = g.Big; cardBetting = Math.Clamp(cardBetting, g.Big, Math.Max(g.Big, top)); cardActsBox = (mid + new Vector2(-152, -26) * k, mid + new Vector2(152, 72) * k); CardShade(draw, mid + new Vector2(-152 * k, -26 * k), mid + new Vector2(152 * k, 72 * k), k, a); CardText(draw, has > 0 ? "You bet " + CardRules.Short(has) : "Your bet", mid + new Vector2(0, -8 * k), 16 * k, new(1, 1, 1, a)); cardBetting = CardSlide(draw, 78, mid + new Vector2(0, 16 * k), 260 * k, cardBetting, g.Big, top, g.Small, k, a);
            if(CardPill(draw, (has > 0 ? "Change to " : "Bet ") + CardRules.Short(cardBetting), mid + new Vector2(has > 0 ? -58 * k : 0, 48 * k), 150 * k, k, a, cardBetting != has, CardWarm, 15, 34)) cardMe!.Want(CardWant.Bet, 0, cardBetting); if(has > 0 && CardPill(draw, "Take it back", mid + new Vector2(82 * k, 48 * k), 116 * k, k, a, true, CardDim, 14, 34)) cardMe!.Want(CardWant.Bet, 0, 0); return;
        }
        if(!s.In) return; var h = Math.Clamp(g.Which, 0, 1); if(g.Turn != seat) h = 0; var cards = s.Hands[h]; if(cards.Count == 0) return; var left = mid + new Vector2(-(96 + 11 * cards.Count) * k - 90 * k, 28 * k); for(var i = 0; i < cards.Count; i++) CardFace(draw, cards[i], left + new Vector2(i * 30 * k, 0), 86 * k, a, 0);
        var x = left.X + (cards.Count * 30 + 24) * k; cardActsBox = (left - new Vector2(34, 50) * k, new(x + 214 * k, mid.Y + 76 * k)); CardShade(draw, new(x - 14 * k, mid.Y - 26 * k), new(x + 214 * k, mid.Y + (turn && g.Stage == CardStage.Play ? 76 : 14) * k), k, a); var (t, soft) = CardRules.Total(cards); CardText(draw, CardRules.Natural(cards) && s.Hands[1].Count == 0 ? "Blackjack" : t > 21 ? $"{t}, too many" : soft && t < 21 ? $"{t - 10} or {t}" : t.ToString(), new(x, mid.Y - 8 * k), 18 * k, new(1, 1, 1, a), -1); if(s.Hands[1].Count > 0) CardText(draw, h == 0 ? "first of two" : "second of two", new(x + 200 * k, mid.Y - 8 * k), 12 * k, CardDim with { W = .75f * a }, 1); if(!turn || g.Stage != CardStage.Play) return;
        var (twice, split) = g.JackChoice(seat); var y = mid.Y + 22 * k; var b = a * cardBar; if(CardPill(draw, "Hit", new(x + 36 * k, y), 72 * k, k, b, true, CardWarm, 15, 34)) cardMe!.Do(g, CardAct.Hit); if(CardPill(draw, "Stand", new(x + 116 * k, y), 80 * k, k, b, true, CardWhite, 15, 34)) cardMe!.Do(g, CardAct.Stand); y += 35 * k; if(twice && CardPill(draw, "Double, +" + CardRules.Short(s.Bets[h]), new(x + 66 * k, y), 132 * k, k, b, true, CardDim, 13, 27)) cardMe!.Do(g, CardAct.Double); if(split && CardPill(draw, "Split", new(x + 172 * k, y), 70 * k, k, b, true, CardDim, 13, 27)) cardMe!.Do(g, CardAct.Split); CardTime(draw, new(x - 150 * k, mid.Y + 12 * k), g, k, b);
    }
    /// <summary>The dealer's: on with it. (It goes on by itself after a while.)</summary>
    private void CardDeals(ImDrawListPtr draw, CardLive live, Vector2 mid, float k, float a) {
        var g = live.Game!; if(live.Keep is not { } keep || !keep.Asks(RpClock)) return; cardActsBox = (mid + new Vector2(-100, 6) * k, mid + new Vector2(100, 72) * k); var says = g.Kind == CardKind.Roulette ? "Spin it" : g.Kind == CardKind.Blackjack ? "Deal" : g.Stage switch { CardStage.First => "Deal the flop", CardStage.Flop => "Deal the turn", CardStage.Turn => "Deal the river", CardStage.River => "Show the cards", _ => "Next hand" }; if(CardPill(draw, says, mid + new Vector2(0, 34 * k), BubbleWide(says, 16 * k) + 50 * k, k, a, true, CardWarm, 16, 38)) cardMe?.Want(CardWant.Deal); CardText(draw, "or it goes on by itself", mid + new Vector2(0, 62 * k), 11.5f * k, CardDim with { W = .6f * a });
    }

    /// <summary>Who owes whom, till it's paid.</summary>
    private void CardDebts(ImDrawListPtr draw, GameRoom view, float k, bool playing) {
        var owed = config.RpCardOwed; if(owed == null || owed.Count == 0) { cardOwesOpen = false; return; } if(cardTold > 0) { cardOwesOpen = !playing; cardTold = 0; } long mine = 0, theirs = 0; foreach(var o in owed) if(o.Mine) mine += o.Much; else theirs += o.Much; var views = config.RpGameViews ??= new();
        if(!cardOwesOpen) { var says = mine > 0 && theirs > 0 ? $"You owe {CardRules.Short(mine)}, get {CardRules.Short(theirs)}" : mine > 0 ? "You owe " + CardRules.Short(mine) : "You get " + CardRules.Short(theirs); var half = new Vector2(BubbleWide(says, 14 * k) + 34 * k, 30 * k) / 2; var at = cardOwedSpot.Place(views, view, view.Pos + new Vector2(view.Size.X - 150 * k, view.Size.Y * .40f), -half, half); CardPill(draw, says, at, half.X * 2, k, .92f, true, mine > 0 ? CardWarm : CardGood); if(cardOwedSpot.Pulled(views, view, at, at - half, at + half, true, out var over)) { if(cardOwedSpot.Moved) Save(); else cardOwesOpen = true; } cardOver |= over; return; }
    }
}
