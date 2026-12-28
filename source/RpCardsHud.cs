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
    internal bool CardHit(Vector2 at, Vector2 half, bool can, out bool over) { var mouse = ImGui.GetMousePos(); over = MathF.Abs(mouse.X - at.X) < half.X && MathF.Abs(mouse.Y - at.Y) < half.Y && cardHeldSlider == 0; cardOver |= over; return over && can && ImGui.IsMouseClicked(ImGuiMouseButton.Left); }
    /// <summary>One of its buttons: a pill. (Ink: warm for what goes on, bad for what ends it.)</summary>
    internal bool CardPill(ImDrawListPtr draw, string says, Vector2 at, float wide, float k, float a, bool can = true, Vector4? ink = null, float size = 14, float high = 30) {
        var half = new Vector2(wide, high * k) / 2; var pressed = CardHit(at, half, can, out var over); if(over && can) half *= 1.035f; CardGlass(draw, at - half, half * 2, a * (can ? 1 : .55f), over && can ? .34f : .56f); CardText(draw, says, at, size * k, (ink ?? CardWhite) with { W = a * (can ? 1 : .5f) }); return pressed;
    }
    internal bool CardSmall(ImDrawListPtr draw, Vector2 at, FontAwesomeIcon icon, string glass, string tip, float k, float a) { var pressed = CardHit(at, new(12 * k), true, out var over); var size = 27 * k * (over ? 1.1f : 1); Image(draw, glass, at, size, a); BubbleIcon(draw, at, icon, new(1, 1, 1, a), size * .42f); if(over) BubblePill(tip, at + new Vector2(0, at.Y - ImGui.GetMainViewport().Pos.Y < 50 * k ? 25 * k : -25 * k), 0, a, k, false); return pressed; }
    /// <summary>How much, between so much and so much: a line to pull along. The further up, the bigger the steps.</summary>
    private long CardSlide(ImDrawListPtr draw, int id, Vector2 at, float wide, long value, long least, long most, long step, float k, float a) {
        least = Math.Max(1, least); most = Math.Max(least, most); var span = Math.Log((double)most / least); var t = span < 1e-6 ? 1 : (float)Math.Clamp(Math.Log((double)Math.Max(value, least) / least) / span, 0, 1); var mouse = ImGui.GetMousePos(); var min = at - new Vector2(wide / 2, 0); var over = MathF.Abs(mouse.Y - at.Y) < 11 * k && mouse.X > min.X - 9 * k && mouse.X < min.X + wide + 9 * k; cardOver |= over || cardHeldSlider == id;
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
        var view = ImGui.GetMainViewport(); var k = UiScale * BubbleUsual; var dt = Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f); ImGui.SetNextWindowPos(view.Pos); ImGui.SetNextWindowSize(view.Size); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoInputs;
        try { if(ImGui.Begin("##slappycards", flags)) {
            var draw = ImGui.GetWindowDrawList(); var playing = cardMine.Length > 0 && cardLives.TryGetValue(cardMine, out var at) && at.Game is { Closed: false } && (cardIsDealer || at.Game.SeatOf(CardMe) >= 0) ? at : null; cardIn += ((playing != null ? 1 : 0) - cardIn) * (1 - MathF.Exp(-dt * 10));
            foreach(var live in cardLives.Values) if(live.Seen == renderFrame && live.Off < CardSees && live != playing) CardPillOver(draw, live, k);
            if(playing != null && CardItem(cardMine) is { } item) { CardTags(draw, playing, item, k); CardStrip(draw, view, playing, k); CardActs(draw, view, playing, k); }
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
    // ---- while you play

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
    private void CardStrip(ImDrawListPtr draw, ImGuiViewportPtr view, CardLive live, float k) {
        var g = live.Game!; var a = cardIn; var seat = g.SeatOf(CardMe); var up = cardIsDealer ? g.Banked ? g.Bank - g.BankBought : 0 : seat >= 0 ? g.Up(seat) : 0; string first = CardCalled(g.Kind), mid = CardStakes(g), last = cardIsDealer && g.Kind == CardKind.Poker ? "you deal" : (up >= 0 ? "+" : "-") + CardRules.Short(Math.Abs(up)); float wide = BubbleWide(first, 15 * k) + BubbleWide(mid, 13 * k) + BubbleWide(last, 15 * k) + 76 * k, high = 32 * k;
        var at = config.RpCardAt.X < 0 ? view.Pos + new Vector2(view.Size.X / 2, 46 * k) : view.Pos + Vector2.Clamp(config.RpCardAt, new(wide / 2, high), view.Size - new Vector2(wide / 2, high)); var mouse = ImGui.GetMousePos(); var over = MathF.Abs(mouse.X - at.X) < wide / 2 && MathF.Abs(mouse.Y - at.Y) < high / 2 && cardHeldSlider == 0; cardOver |= over || cardStripDrag; if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) its.Handles.OpenFor(live.Item); if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) (cardStripDrag, cardStripGrab) = (true, at - mouse); if(cardStripDrag) { if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) config.RpCardAt = mouse + cardStripGrab - view.Pos; else { cardStripDrag = false; Save(); } }
        CardGlass(draw, at - new Vector2(wide, high) / 2, new(wide, high), a, .55f); CardText(draw, first, new(at.X - wide / 2 + 18 * k, at.Y), 15 * k, new(1, 1, 1, a), -1); CardText(draw, mid, new(at.X - wide / 2 + BubbleWide(first, 15 * k) + 38 * k, at.Y), 13 * k, CardDim with { W = .75f * a }, -1); CardText(draw, last, new(at.X + wide / 2 - 18 * k, at.Y), 15 * k, (last[0] == '-' ? CardBad : last[0] == '+' && up > 0 ? CardGood : CardWhite) with { W = a }, 1);
        var x = at.X + wide / 2 + 17 * k; if(CardSmall(draw, new(x, at.Y), FontAwesomeIcon.Times, "settings_base", cardIsDealer ? "Close the table, and settle up" : g.Quiet || seat >= 0 && !g.Seats[seat].Plays ? "Get up, and settle up" : "Get up: folds this hand", k, a)) { if(cardLeaveAt > 0 && RpClock - cardLeaveAt < 4) { cardLeaveAt = 0; CardGetUp(); return; } cardLeaveAt = RpClock; } if(RpClock - cardLeaveAt < 4) CardText(draw, "Once more to leave", new(x + 18 * k, at.Y), 12 * k, CardWarm with { W = a }, -1);
        x = at.X - wide / 2 - 17 * k; if(CardSmall(draw, new(x, at.Y), cardEye ? FontAwesomeIcon.Eye : FontAwesomeIcon.User, "cum_base", cardEye ? "Through your eyes" : "From behind you", k, a)) { config.RpCardEye ^= true; Save(); CardLook(config.RpCardEye); } if(cardSat && !cardEyeAsked) { cardEyeAsked = true; CardLook(config.RpCardEye); } if(!cardSat) cardEyeAsked = false;
        if(seat >= 0) { var s = g.Seats[seat]; if(CardSmall(draw, new(x - 28 * k, at.Y), s.Away ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause, "settings_base", s.Away ? "Play on" : "Sit out the next hands", k, a)) cardMe?.Want(CardWant.Away, s.Away ? 0 : 1); if(g.Quiet && CardGil() > s.Money && (g.Most == 0 || s.Money < g.Most) && CardSmall(draw, new(x - 56 * k, at.Y), FontAwesomeIcon.Plus, "heart_base", "Bring " + CardRules.Short(CardTopUp(g, s)) + " more", k, a)) cardMe?.Want(CardWant.More, CardTopUp(g, s)); }
        var says = !cardIsDealer && !cardSat ? cardRing != null ? config.RpCardWalks ? "On your way to your seat" : "Go to your seat" : "Stand still to sit down" : g.Kind == CardKind.Poker ? g.Taken < 2 ? "Waiting for somebody to play with" : g.Stage is CardStage.Open or CardStage.Shuffle ? "Shuffling" : string.Empty : g.Stage == CardStage.Bets ? cardIsDealer ? g.Taken == 0 ? "Waiting for players" : "They place their bets" : string.Empty : string.Empty; CardText(draw, says, at + new Vector2(0, high / 2 + 12 * k), 13 * k, new(1, 1, 1, a));
        var under = says.Length > 0 ? 29 : 13; if(g.Kind == CardKind.Roulette && g.Past.Count > 0) { WheelPast(draw, at + new Vector2(0, high / 2 + (under + 4) * k), g, k, a); under += 26; }
        if(g.Banked && live.Checked) { var by = at + new Vector2(0, high / 2 + under * k); var what = g.Kind == CardKind.Roulette ? "Last number was" : "Last round's cards were"; CardText(draw, live.Fair ? what + " as promised" : what + "n't as promised", by, 11.5f * k, (live.Fair ? CardDim : CardBad) with { W = .7f * a }); }
    }
    private double cardLeaveAt = -9; private bool cardEyeAsked;
    internal static long CardTopUp(CardGame g, CardSeat s) => Math.Max(g.Small, Math.Min(g.Most > 0 ? g.Most - s.Money : g.Min, Math.Max(g.Min, 0)));

    /// <summary>Your cards, and what there's for you to do.</summary>
    private void CardActs(ImDrawListPtr draw, ImGuiViewportPtr view, CardLive live, float k) {
        var g = live.Game!; var a = cardIn; var seat = g.SeatOf(CardMe); var mid = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y - 168 * k); if(cardIsDealer) { CardDeals(draw, live, mid, k, a); return; } if(seat < 0) return; var s = g.Seats[seat]; var turn = g.Turn == seat && !(cardMe?.Waits(CardWant.Do) ?? false); cardBar += ((turn || g.Kind == CardKind.Blackjack && g.Stage == CardStage.Bets ? 1 : 0) - cardBar) * .25f;
        if(s.Away) { if(CardPill(draw, "Play on", mid + new Vector2(0, 40 * k), 120 * k, k, a, true, CardWarm, 15, 34)) cardMe?.Want(CardWant.Away, 0); return; }
        if(s.Money < g.Big && g.Quiet && !s.In | g.Stage == CardStage.Bets && s.Bets[0] == 0) { CardText(draw, "Nothing left to play with", mid + new Vector2(0, 8 * k), 14 * k, new(1, 1, 1, a)); var more = CardTopUp(g, s); if(CardPill(draw, "Bring " + CardRules.Short(more) + " more", mid + new Vector2(0, 40 * k), 190 * k, k, a, CardGil() - s.Bought + s.Money >= more, CardWarm, 15, 34)) cardMe?.Want(CardWant.More, more); return; }
        if(g.Kind == CardKind.Roulette) { if(CardItem(cardMine) is { } on) CardWheel(draw, view, live, g, s, seat, on, k, a); return; }
        if(g.Kind == CardKind.Poker) CardPoker(draw, live, g, s, seat, mid, turn, k, a); else CardJack(draw, live, g, s, seat, mid, turn, k, a);
    }
    private void CardPoker(ImDrawListPtr draw, CardLive live, CardGame g, CardSeat s, int seat, Vector2 mid, bool turn, float k, float a) {
        var mine = live.Heard != null ? cardMe?.Cards(live.Heard) : null; if(!s.In || g.Stage is CardStage.Open or CardStage.Shuffle) return; var high = 92 * k; var left = mid + new Vector2(-196 * k, 28 * k); var dim = s.Folded ? .45f : 1; CardHit(left, new Vector2(74, 52) * k, false, out cardPeekHover); cardPeekHover &= s.Plays;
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
    private void CardTime(ImDrawListPtr draw, Vector2 at, CardGame g, float k, float a) { if(cardTurnFor != g.TurnNo) return; var left = g.Secs - (float)(RpClock - cardTurnAt); if(left < 12) CardText(draw, Math.Max(0, (int)MathF.Ceiling(left)).ToString(), at + new Vector2(330 * k + 16 * k, -20 * k), 15 * k, (left < 6 ? CardBad : CardWarm) with { W = a }); }
    private void CardJack(ImDrawListPtr draw, CardLive live, CardGame g, CardSeat s, int seat, Vector2 mid, bool turn, float k, float a) {
        if(g.Stage == CardStage.Bets) {
            var has = s.Bets[0]; var top = Math.Min(g.Top, s.Money + has); if(cardBetting <= 0) cardBetting = g.Big; cardBetting = Math.Clamp(cardBetting, g.Big, Math.Max(g.Big, top)); CardShade(draw, mid + new Vector2(-152 * k, -26 * k), mid + new Vector2(152 * k, 72 * k), k, a); CardText(draw, has > 0 ? "You bet " + CardRules.Short(has) : "Your bet", mid + new Vector2(0, -8 * k), 16 * k, new(1, 1, 1, a)); cardBetting = CardSlide(draw, 78, mid + new Vector2(0, 16 * k), 260 * k, cardBetting, g.Big, top, g.Small, k, a);
            if(CardPill(draw, (has > 0 ? "Change to " : "Bet ") + CardRules.Short(cardBetting), mid + new Vector2(has > 0 ? -58 * k : 0, 48 * k), 150 * k, k, a, cardBetting != has, CardWarm, 15, 34)) cardMe!.Want(CardWant.Bet, 0, cardBetting); if(has > 0 && CardPill(draw, "Take it back", mid + new Vector2(82 * k, 48 * k), 116 * k, k, a, true, CardDim, 14, 34)) cardMe!.Want(CardWant.Bet, 0, 0); return;
        }
        if(!s.In) return; var h = Math.Clamp(g.Which, 0, 1); if(g.Turn != seat) h = 0; var cards = s.Hands[h]; if(cards.Count == 0) return; var left = mid + new Vector2(-(96 + 11 * cards.Count) * k - 90 * k, 28 * k); for(var i = 0; i < cards.Count; i++) CardFace(draw, cards[i], left + new Vector2(i * 30 * k, 0), 86 * k, a, 0);
        var x = left.X + (cards.Count * 30 + 24) * k; CardShade(draw, new(x - 14 * k, mid.Y - 26 * k), new(x + 214 * k, mid.Y + (turn && g.Stage == CardStage.Play ? 76 : 14) * k), k, a); var (t, soft) = CardRules.Total(cards); CardText(draw, CardRules.Natural(cards) && s.Hands[1].Count == 0 ? "Blackjack" : t > 21 ? $"{t}, too many" : soft && t < 21 ? $"{t - 10} or {t}" : t.ToString(), new(x, mid.Y - 8 * k), 18 * k, new(1, 1, 1, a), -1); if(s.Hands[1].Count > 0) CardText(draw, h == 0 ? "first of two" : "second of two", new(x + 200 * k, mid.Y - 8 * k), 12 * k, CardDim with { W = .75f * a }, 1); if(!turn || g.Stage != CardStage.Play) return;
        var (twice, split) = g.JackChoice(seat); var y = mid.Y + 22 * k; var b = a * cardBar; if(CardPill(draw, "Hit", new(x + 36 * k, y), 72 * k, k, b, true, CardWarm, 15, 34)) cardMe!.Do(g, CardAct.Hit); if(CardPill(draw, "Stand", new(x + 116 * k, y), 80 * k, k, b, true, CardWhite, 15, 34)) cardMe!.Do(g, CardAct.Stand); y += 35 * k; if(twice && CardPill(draw, "Double, +" + CardRules.Short(s.Bets[h]), new(x + 66 * k, y), 132 * k, k, b, true, CardDim, 13, 27)) cardMe!.Do(g, CardAct.Double); if(split && CardPill(draw, "Split", new(x + 172 * k, y), 70 * k, k, b, true, CardDim, 13, 27)) cardMe!.Do(g, CardAct.Split); CardTime(draw, new(x - 150 * k, mid.Y + 12 * k), g, k, b);
    }
    /// <summary>The dealer's: on with it. (It goes on by itself after a while.)</summary>
    private void CardDeals(ImDrawListPtr draw, CardLive live, Vector2 mid, float k, float a) {
        var g = live.Game!; if(live.Keep is not { } keep || !keep.Asks(RpClock)) return; var says = g.Kind == CardKind.Roulette ? "Spin it" : g.Kind == CardKind.Blackjack ? "Deal" : g.Stage switch { CardStage.First => "Deal the flop", CardStage.Flop => "Deal the turn", CardStage.Turn => "Deal the river", CardStage.River => "Show the cards", _ => "Next hand" }; if(CardPill(draw, says, mid + new Vector2(0, 34 * k), BubbleWide(says, 16 * k) + 50 * k, k, a, true, CardWarm, 16, 38)) cardMe?.Want(CardWant.Deal); CardText(draw, "or it goes on by itself", mid + new Vector2(0, 62 * k), 11.5f * k, CardDim with { W = .6f * a });
    }

    /// <summary>Who owes whom, till it's paid.</summary>
    private void CardDebts(ImDrawListPtr draw, ImGuiViewportPtr view, float k, bool playing) {
        var owed = config.RpCardOwed; if(owed == null || owed.Count == 0) { cardOwesOpen = false; return; } if(cardTold > 0) { cardOwesOpen = !playing; cardTold = 0; } long mine = 0, theirs = 0; foreach(var o in owed) if(o.Mine) mine += o.Much; else theirs += o.Much; var at = view.Pos + new Vector2(view.Size.X - 150 * k, view.Size.Y * .40f);
        if(!cardOwesOpen) { var says = mine > 0 && theirs > 0 ? $"You owe {CardRules.Short(mine)}, get {CardRules.Short(theirs)}" : mine > 0 ? "You owe " + CardRules.Short(mine) : "You get " + CardRules.Short(theirs); if(CardPill(draw, says, at, BubbleWide(says, 14 * k) + 34 * k, k, .92f, true, mine > 0 ? CardWarm : CardGood)) { cardOwesOpen = true; } return; }
    }
}
