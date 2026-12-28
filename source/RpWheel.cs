using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// A roulette table, in the game: its parts as they stand, the hands at it, what you bet with - on a plan of the field, or straight on the cloth. All else (who's at it,
// sitting down, the money, who owes whom) is the card tables' (RpCards.cs).
internal sealed partial class CardTables {
    // ---- the model: where each of its bones is as it's made (roulette.py)
    internal const int WheelBones = 115, WheelTable = 1, WheelRotor = 2, WheelBall = 3, WheelMark = 4, WheelMoney0 = 5, WheelBank0 = 25, WheelLays0 = 29, WheelChairs0 = 89, WheelStep = 114;
    internal static Vector3 WheelChip(int bone) => new(((bone - 5) % 14 - 6.5f) * .055f, .62f + (bone - 5) / 14 * .055f, 1.20f);
    internal static readonly Vector3 WheelBallRest = new(-.20f, -.85f, 1.30f), WheelMarkRest = new(.10f, -.85f, 1.30f), WheelStepRest = new(0, 1.55f, .10f);

    private Part[] WheelParts(RpItem item) {
        var live = CardLiveOf(CardKey(item)); var parts = item.DrinkParts; var made = parts?.Length == WheelBones; if(!made) item.DrinkParts = parts = new Part[WheelBones]; if(made && !live.Scene.Stirs && live.Parts == parts) return parts!;
        live.Parts = parts; var scene = live.Scene; scene.Stirs = false; const float high = CardTable.High; var g = live.Game is { Closed: false } open ? open : null; Array.Fill(parts!, CardHidden); parts![0] = parts[WheelTable] = Part.Identity;
        var middle = new Vector3(Wheel.Middle.X, Wheel.Middle.Y, 0); parts[WheelRotor] = Part.Map(middle, middle, CardSpin(scene.WheelTurn), Vector3.One);
        if(scene.HasBall) { var roll = Quaternion.CreateFromYawPitchRoll(scene.Ball.X * 60, scene.Ball.Y * 60, 0); parts[WheelBall] = Part.Map(WheelBallRest, middle + scene.Ball + new Vector3(0, 0, high), roll, Vector3.One); }
        if(g != null) {
            Span<int> piles = stackalloc int[4]; int first;
            for(var i = 0; i <= g.Seats.Length; i++) {
                var bank = i == g.Seats.Length; var pile = scene.Chips[bank ? CardScene.Bank : i]; if(pile.Shows <= 0) continue; CardScene.MoneyPiles(pile.Shows, bank ? g.Small * 4 : g.Small, piles); var turn = CardSpin(bank ? 0 : pile.Turn); first = bank ? WheelBank0 : WheelMoney0 + i * 4;
                for(var k = 0; k < 4; k++) if(piles[k] > 0) { var off = Vector3.Transform(new Vector3((k - 1.5f) * CardTable.ChipGap, 0, 0), turn); parts[first + k] = Part.Map(WheelChip(first + k), new(pile.At.X + off.X, pile.At.Y + off.Y, high + piles[k] * CardTable.ChipHigh), turn, Vector3.One); }
            }
            Vector2 mark = default; var top = 0f; if(scene.Marked >= 0) mark = Wheel.At(scene.Marked);
            for(var i = 0; i < scene.Lays.Length && scene.Lays[i] != null; i++) { var p = scene.Lays[i]; if(!p.There || p.Wait > 0 && p.From != p.At) continue; var tall = CardScene.ChipsFor(p.Shows, g.Small) * CardTable.ChipHigh; parts[WheelLays0 + i] = Part.Map(WheelChip(WheelLays0 + i), new(p.At.X, p.At.Y, high + p.Z + tall), CardSpin(i * 1.7f), Vector3.One); if(p.On == scene.Marked && !p.Flies) top = MathF.Max(top, p.Z + tall); }
            if(scene.Marked >= 0) { var down = SmoothStep(MathF.Min(1, scene.MarkUp)); parts[WheelMark] = Part.Map(WheelMarkRest, new(mark.X, mark.Y, high + top + .001f + .09f * (1 - down)), Quaternion.Identity, new(MathF.Min(1, .05f + 3 * scene.MarkUp))); }
        }
        CardFits(live, CardKind.Roulette, g); for(var i = 0; i < CardScene.WheelSeats; i++) CardStool(parts, WheelChairs0 + i * 5, new((i - 2) * .60f, -1.45f, 0), new((i - 2) * .60f, -2.05f, .08f), CardTable.At(CardKind.Roulette, true, i), live.Fits[i]);
        if((g?.Hosted ?? config.RpWheelHosted) && live.Fits[5].Seat > .02f) { var on = CardTable.WheelDealer.Edge + CardTable.WheelDealer.Away * (live.Fits[5].Out + .06f); parts[WheelStep] = Part.Map(WheelStepRest, new(on.X, on.Y, live.Fits[5].Seat), Quaternion.Identity, new(live.Fits[5].Broad, 1, live.Fits[5].Seat / .10f)); }
        return parts;
    }
    /// <summary>A stool (or a cushion) for whoever sits there: its five pieces, as tall as they need it.</summary>
    internal static void CardStool(Part[] parts, int b, Vector3 rest, Vector3 cushion, in CardTable.Place place, in CardTable.Fit fit) {
        var turn = CardSpin(place.Turn); var on = place.Edge + place.Away * fit.Out; var wide = fit.Broad; if(fit.How == CardTable.How.Cushion) { parts[b + 4] = Part.Map(cushion, new(on.X, on.Y, fit.Seat), turn, new(wide, wide, fit.Seat / .08f)); return; }
        parts[b] = Part.Map(rest + new Vector3(0, 0, .50f), new(on.X, on.Y, fit.Seat), turn, new(wide, wide, 1)); parts[b + 1] = Part.Map(rest, new(on.X, on.Y, 0), turn, new(1, 1, (fit.Seat - .05f) / .45f)); parts[b + 2] = Part.Map(rest, new(on.X, on.Y, 0), turn, new(MathF.Max(1, wide * .9f), MathF.Max(1, wide * .9f), 1));
        if(fit.Foot > 0) parts[b + 3] = Part.Map(rest + new Vector3(0, 0, .20f), new(on.X, on.Y, fit.Foot - .012f), turn, new(MathF.Min(wide, 1.1f), MathF.Min(wide, 1.1f), 1));
    }

    // ---- the hands
    /// <summary>As near to there as that arm gets, from its place: to the right of it, ahead (the table's metres).</summary>
    internal static Vector2 WheelReach(in CardTable.Place place, Vector2 on, float side, float arm, float hips) {
        var d = on - place.On(0, 0); var to = new Vector2(Vector2.Dot(d, place.Right), Vector2.Dot(d, place.Ahead)); var from = new Vector2(side * .17f * hips, -.20f); var way = to - from; var most = .06f + .72f * arm; return way.Length() > most ? from + way / way.Length() * most : to;
    }
    /// <summary>What a hand does at it that isn't what it does at cards. Null: that.</summary>
    private CardHold? WheelHold(CardSitter s, CardLive live, CardGame g, in CardFrame table, CardTable.Place place, int side, float t) {
        float m = side == 1 ? 1 : -1; var lead = side == s.Lead; var frame = table; Vector3 P(Vector2 at, float z) => frame.World(place.On(at.X, at.Y), z); Vector3 D(float r, float f, float z) => SafeNormal(frame.Way(place.Right * r + place.Ahead * f, z), Vector3.UnitZ);
        var stands = s.Seat < 0; var elbow = D(m * (stands ? .55f : .62f), -.35f, stands ? -.6f : -.72f); static float S(float t, float a, float b) => SmoothStep(Math.Clamp((t - a) / (b - a), 0, 1)); Vector2 Near(Vector2 on) => WheelReach(place, on, m, s.Body.Arm, s.Body.Hips / .94f);
        if(!stands) {
            if(s.Move != CardMove.Push || !lead || t > .95f) return null; var from = new Vector2(.06f, .035f); var to = Near(s.Aim); var k = S(t, .22f, .60f); var at = Vector2.Lerp(from, to, k); return new(P(at, .020f + .05f * 4 * k * (1 - k)), D(-.10f * m, .92f, -.38f), D(0, -.38f, -.92f), elbow, CardShape.Pinch, CardTouch.Tip, 1 - k * .5f, false);
        }
        var scene = live.Scene; var wheel = CardTable.WheelDealer.Right.X > 0 ? 1 : 0; if(!s.Free[wheel]) wheel = 1 - wheel;
        // the dealer's: the wheel given a push, the ball thrown the other way round
        if(g.Stage == CardStage.Play && scene.Spun is >= 0 and < 2.0f && side == wheel) {
            var u = scene.Spun; if(u < .95f) { var a = -2.2f + (u < .35f ? 0 : -1.1f * S(u, .35f, .75f)); var at = Near(Wheel.Middle + new Vector2(MathF.Cos(a), MathF.Sin(a)) * .15f); return new(P(at, .060f), D(m * .35f, .80f, -.50f), D(-m * .2f, -.45f, -.86f), elbow, CardShape.Point, CardTouch.Tip, 0, u is > .3f and < .8f); }
            var h = Wheel.HandAt + .55f * S(u, 1.12f, 1.42f); var on = Near(Wheel.Middle + new Vector2(MathF.Cos(h), MathF.Sin(h)) * .318f); return new(P(on, .082f + .02f * S(u, 1.42f, 1.7f)), D(m * .45f, .70f, -.55f), D(-m * .4f, -.45f, -.80f), elbow, CardShape.Pinch, CardTouch.Tip, 1 - S(u, 1.3f, 1.42f), u is > 1.05f and < 1.55f);
        }
        if(g.Stage == CardStage.Pay && scene.Marked >= 0) {
            var u = t; // (since it was called)
            if(side == 1 - wheel || !s.Free[1 - wheel]) { if(u is > .05f and < 1.0f) { var at = Near(Wheel.At(scene.Marked)); return new(P(at, .060f + .06f * (1 - S(u, .05f, .55f))), D(-m * .15f, .86f, -.48f), D(0, -.48f, -.88f), elbow, CardShape.Pinch, CardTouch.Tip, .8f, false); } }
            // (what's lost, raked in; what's won, put to it)
            if(u is > 1.0f and < 2.2f) { var k = S(u, 1.15f, 1.85f); var a = Near(new(-.32f + m * .20f, .02f)); var b = Near(CardTable.WheelTray + new Vector2(m * .13f, .05f)); var at = Vector2.Lerp(a, b, k); return new(P(at, .040f), D(-m * .52f, .84f, -.14f), D(-m * .74f, -.62f, -.24f), elbow, CardShape.Cup, CardTouch.Palm, .4f, false); }
            if(u is >= 2.2f and < 3.1f && side == 1 - wheel) { var k = S(u, 2.25f, 2.65f); var a = Near(CardTable.WheelTray); var b = Near(Wheel.At(scene.Marked)); var at = Vector2.Lerp(a, b, k); return new(P(at, .030f + .05f * 4 * k * (1 - k)), D(-m * .1f, .90f, -.42f), D(0, -.42f, -.90f), elbow, CardShape.Pinch, CardTouch.Tip, 1 - k, false); }
        }
        return null;
    }
    /// <summary>What they look at: the ball while it runs, the number that came, the field. Null: whoever's there.</summary>
    internal static Vector3? WheelLooks(CardLive live, CardGame g, in CardFrame table, float chance) => live.Scene.HasBall && g.Stage == CardStage.Play ? table.World(Wheel.Middle + new Vector2(live.Scene.Ball.X, live.Scene.Ball.Y) * .5f, .05f) : g.Stage == CardStage.Pay && live.Scene.Marked >= 0 && chance < .8f ? table.World(Wheel.At(live.Scene.Marked)) : chance < .62f ? table.World(new Vector2(-.70f + chance * 1.4f, -.02f)) : null;

    // ---- betting: the field as you'd see it from your seat, or straight on the table
    private int wheelChip; private string wheelSays = string.Empty; private double wheelSaidAt = -9; private int wheelOver = -1;
    internal static readonly Vector4[] WheelInks = { new(.77f, .20f, .42f, 1), new(.18f, .38f, .72f, 1), new(.85f, .63f, .11f, 1), new(.17f, .56f, .36f, 1), new(.48f, .25f, .71f, 1) };
    internal static readonly Vector4 WheelRed = new(.70f, .11f, .15f, 1), WheelBlack = new(.09f, .09f, .11f, 1), WheelGreen = new(.10f, .42f, .26f, 1);
    internal static Vector4 WheelInk(int n) => n == 0 ? WheelGreen : Wheel.Red(n) ? WheelRed : WheelBlack;
    private void WheelTold(string? wrong) { if(wrong != null) (wheelSays, wheelSaidAt) = (wrong, RpClock); }

    private void CardWheel(ImDrawListPtr draw, GameRoom view, CardLive live, CardGame g, CardSeat s, int seat, RpItem item, float k, float a) {
        if(cardMe is not { } me) return; var bets = g.Stage == CardStage.Bets && !s.Leaves; var k0 = k; var whole = new Vector2(14 * Wheel.CellX * 372 + 28, (3 * Wheel.CellY + 2 * Wheel.Strip) * 372 + 118) * k0; var (from, by) = wheelView.Place(config.RpGameViews ??= new(), view.Pos, view.Size, whole, new((view.Size.X - whole.X) / 2, view.Size.Y - whole.Y - (cardAbove ? 8 : 80) * k0)); k = k0 * by;
        var unit = 372 * k; const float left = Wheel.FieldX + Wheel.CellX, far = Wheel.FieldY - 3 * Wheel.CellY; var wide = 14 * Wheel.CellX * unit; var high = (3 * Wheel.CellY + 2 * Wheel.Strip) * unit;
        var min = new Vector2(MathF.Round(from.X + 14 * k), MathF.Round(from.Y + 34 * k)); Vector2 Plan(Vector2 t) => min + new Vector2(left - t.X, t.Y - far) * unit; Vector2 Back(Vector2 p) => new(left - (p.X - min.X) / unit, far + (p.Y - min.Y) / unit);
        var to = min + new Vector2(wide + 14 * k, high + (bets ? 84 : 12) * k); var mouse = ImGui.GetMousePos(); var inside = !GamePanels.ControlsOver && mouse.X > from.X && mouse.Y > from.Y && mouse.X < to.X && mouse.Y < to.Y; cardOver |= inside; wheelBox = (from, whole, (to - from) / by, by, mouse.X > min.X - 2 && mouse.Y > min.Y - 2 && mouse.X < min.X + wide + 2 && mouse.Y < min.Y + high + 2); GamePanels.Panel(draw, from, to - from, k, a);
        // the field
        var line = ImGui.GetColorU32(new Vector4(.93f, .90f, .82f, .55f * a)); var won = g.Stage == CardStage.Pay && g.Table.Count > 0 ? g.Table[0] : -1; var half = new Vector2(Wheel.CellX, Wheel.CellY) * unit / 2;
        void Field(int spot, string says, Vector4? ink, float size) { var q = Wheel.Spots[spot]; var c = Plan(q.At); var h = q.Half * unit; if(ink is { } i) { if(spot == 0) draw.AddRectFilled(c - h, c + h, ImGui.GetColorU32(i with { W = .85f * a }), 10 * k, ImDrawFlags.RoundCornersLeft); else draw.AddRectFilled(c - h + new Vector2(1.5f * k), c + h - new Vector2(1.5f * k), ImGui.GetColorU32(i with { W = .88f * a }), 4 * k); } draw.AddRect(c - h, c + h, line, spot == 0 ? 10 * k : 0, spot == 0 ? ImDrawFlags.RoundCornersLeft : ImDrawFlags.None, 1); if(won >= 0 && q.Has(won)) draw.AddRectFilled(c - h, c + h, ImGui.GetColorU32(CardWarm with { W = (spot == won ? .42f : .14f) * a }), 4 * k); if(says.Length > 0) CardText(draw, says, c, size * k, new(.96f, .94f, .88f, a)); }
        for(var n = 0; n < Wheel.Numbers; n++) Field(n, WheelNames[n], WheelInk(n), 14); for(var i = Wheel.Inside; i < Wheel.Spots.Length; i++) { var name = Wheel.Spots[i].Name; Field(i, name is "Red" or "Black" ? string.Empty : name.EndsWith("column", StringComparison.Ordinal) ? "2:1" : name, name == "Red" ? WheelRed : name == "Black" ? WheelBlack : null, 12); }
        // what's on it: theirs, yours over them
        void Chip(Vector2 at, int whose, float r, float dim) { var c = WheelInks[whose % 5] with { W = a * dim }; draw.AddCircleFilled(at + new Vector2(0, 1.5f * k), r, ImGui.GetColorU32(new Vector4(0, 0, 0, .4f * a * dim)), 20); draw.AddCircleFilled(at, r, ImGui.GetColorU32(c), 20); draw.AddCircle(at, r * .80f, ImGui.GetColorU32(new Vector4(1, 1, 1, .75f * a * dim)), 20, 1.6f * k); }
        for(var i = 0; i < g.Seats.Length; i++) if(i != seat) foreach(var b in g.Seats[i].Lays) Chip(Plan(Wheel.Spots[b.On].At) + new Vector2((i - 2) * 4.5f, -5) * k, i, 6 * k, .85f); IReadOnlyList<WheelBet> own = bets ? me.Lays : s.Lays; long sum = 0; foreach(var b in own) { sum += b.Much; Chip(Plan(Wheel.Spots[b.On].At), seat, 8.5f * k, 1); }
        // over it: what that is, what it pays; pressed: a chip on it (the right button: off again)
        if(wheelChip == 0) wheelChip = 1; var one = g.Big * CardRules.Chips[wheelChip - 1]; var spotAt = inside ? mouse.Y < min.Y + high && mouse.Y > min.Y ? Wheel.Under(Back(mouse)) : -1 : bets && !GamePanels.ControlsOver && !cardOver && cardHeldSlider == 0 ? WheelUnder(item, mouse) : -1; wheelOver = spotAt;
        if(spotAt >= 0) {
            var q = Wheel.Spots[spotAt]; long had = 0; foreach(var b in own) if(b.On == spotAt) had = b.Much; cardOver = true; if(!inside) WheelLit(draw, item, q, k, a); else foreach(var n in q.On) if(n < Wheel.Numbers) { var c = Plan(Wheel.At(n)); var h = Wheel.Spots[n].Half * unit; draw.AddRect(c - h, c + h, ImGui.GetColorU32(CardWarm with { W = a }), 4 * k, ImDrawFlags.None, 2 * k); }
            GamePanels.Details((inside ? Plan(q.At) : mouse) - new Vector2(0, 23 * k), WheelNamed(q), k, a,
                ("Payout", $"{q.Pays} to 1"), ("Your bet", CardRules.Short(had)), ("Bet limit", CardRules.Short(g.MostOn(spotAt))));
            if(bets && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) WheelTold(me.Lay(g, spotAt, one)); if(bets && ImGui.IsMouseClicked(ImGuiMouseButton.Right) && had > 0) me.Lay(g, spotAt, -Math.Min(had, had > one ? one : had));
        }
        // over the field: how it stands
        var top = min - new Vector2(0, 17 * k); var time = g.Secs - (float)(RpClock - wheelBegan); if(wheelRound != (g.Round, bets && AnyLaid(g))) { wheelRound = (g.Round, bets && AnyLaid(g)); wheelBegan = RpClock; }
        var head = RpClock - wheelSaidAt < 3 ? wheelSays : g.Stage is CardStage.Play or CardStage.Shuffle ? "No more bets" : won >= 0 ? $"{won}, {Wheel.Colour(won)}" : sum > 0 ? "Total bet   " + CardRules.Short(sum) : "Place your bets"; CardText(draw, head, new(min.X + 2 * k, top.Y), 15 * k, (RpClock - wheelSaidAt < 3 ? CardBad : CardWhite) with { W = a }, -1);
        if(won >= 0 && s.In) CardText(draw, s.Did == CardAct.Won ? "You win " + CardRules.Short(s.DidFor) : s.Did == CardAct.Even ? "Even" : "You lose " + CardRules.Short(s.DidFor), new(min.X + wide - 2 * k, top.Y), 15 * k, (s.Did == CardAct.Won ? CardGood : s.Did == CardAct.Even ? CardWhite : CardBad) with { W = a }, 1);
        else CardText(draw, "Available   " + CardRules.Short(bets ? me.LeftOf(g) : s.Money), new(min.X + wide - 2 * k, top.Y), 13 * k, CardDim with { W = .85f * a }, 1);
        if(!bets) return;
        // which chip; again, twice as much, off with them; that's all
        var y = min.Y + high + 26 * k; var money = me.LeftOf(g); for(var i = 0; i < 5; i++) {
            var much = g.Big * CardRules.Chips[i]; if(i > 0 && much > Math.Max(money, g.Big) + sum) { if(wheelChip == i + 1) wheelChip = i; continue; } var at = new Vector2(min.X + (17 + i * 41) * k, y + 8 * k); var on = wheelChip == i + 1; if(CardHit(at, new(18 * k), true, out var over)) wheelChip = i + 1; var r = (on ? 18 : over ? 16.5f : 15) * k; Chip(at, seat, r, on ? 1 : .72f); if(on) draw.AddCircle(at, r + 2.5f * k, ImGui.GetColorU32(CardWarm with { W = a }), 28, 2 * k); CardText(draw, CardRules.Short(much), at, (much >= 1000 && CardRules.Short(much).Length > 3 ? 10.5f : 12) * k, new(1, 1, 1, a));
        }
        var x = min.X + 236 * k; if(sum == 0) { if(me.Last.Count > 0 && CardPill(draw, "Repeat", new(x + 44 * k, y + 8 * k), 92 * k, k, a, true, CardDim, 12.5f, 27)) WheelTold(me.Lay(g, me.Last.ToList())); }
        else { if(CardPill(draw, "Clear", new(x + 22 * k, y + 8 * k), 50 * k, k, a, true, CardDim, 12.5f, 27)) me.Lay(g, new List<WheelBet>()); if(CardPill(draw, "Double", new(x + 78 * k, y + 8 * k), 58 * k, k, a, true, CardDim, 12.5f, 27)) WheelTold(me.Lay(g, me.Lays.Select(b => b with { Much = b.Much * 2 }).ToList())); }
        if(CardPill(draw, me.Ready ? "Waiting..." : "Confirm", new(min.X + wide - 46 * k, y + 8 * k), 92 * k, k, a, sum > 0 && !me.Ready, CardWarm, 14, 32)) me.Ready = true; if(AnyLaid(g) && time < 12) CardText(draw, Math.Max(0, (int)MathF.Ceiling(time)).ToString(), new(min.X + wide - 106 * k, y + 8 * k), 15 * k, (time < 6 ? CardBad : CardWarm) with { W = a });
        var foot = new Vector2(min.X, y + 34 * k);
        draw.AddLine(foot, foot + new Vector2(wide, 0), GamePanels.Ink(GamePanels.Edge, a));
        CardText(draw, "Selected chip", foot + new Vector2(0, 12 * k), 12 * k, CardDim with { W = a }, -1);
        CardText(draw, CardRules.Short(one), foot + new Vector2(wide, 12 * k), 12 * k, CardWhite with { W = a }, 1);
    }
    private (int, bool) wheelRound = (-1, false); private double wheelBegan; internal static readonly string[] WheelNames = Enumerable.Range(0, Wheel.Numbers).Select(n => n.ToString()).ToArray();
    internal static bool AnyLaid(CardGame g) { foreach(var s in g.Seats) if(s.Bets[0] > 0) return true; return false; }
    internal static string WheelNamed(Wheel.Spot q) => q.On.Length == 1 ? $"{q.Name}, {Wheel.Colour(q.On[0])}" : q.Name;

    /// <summary>What on the table itself the mouse is at. -1: nothing there to bet on.</summary>
    internal static int WheelUnder(RpItem item, Vector2 mouse) {
        if(ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup) || !GameGui.ScreenToWorld(mouse, out var seen, 30f) || !CameraPosition(out var camera)) return -1; var way = seen - camera; if(way.LengthSquared() < 1e-5f) return -1; way = Vector3.Normalize(way); var table = CardFrameOf(item.P);
        var t = (table.At.Y + table.High * item.P.Size - camera.Y) / (way.Y == 0 ? 1e-6f : way.Y); if(t is <= .05f or > 12) return -1; var own = table.Own(camera + way * t); return Wheel.Under(new(own.X, own.Y));
    }
    internal static void WheelLit(ImDrawListPtr draw, RpItem item, Wheel.Spot q, float k, float a) {
        var table = CardFrameOf(item.P); var ink = ImGui.GetColorU32(CardWarm with { W = a }); Span<Vector2> c = stackalloc Vector2[4]; foreach(var n in q.On.Length <= 6 ? q.On : Array.Empty<int>()) if(Corners(Wheel.Spots[n], c)) draw.AddQuad(c[0], c[1], c[2], c[3], ink, 2 * k); if(q.On.Length > 6 && Corners(q, c)) draw.AddQuad(c[0], c[1], c[2], c[3], ink, 2.5f * k);
        bool Corners(Wheel.Spot f, Span<Vector2> p) { for(var i = 0; i < 4; i++) { var h = f.Half * new Vector2(i is 0 or 3 ? -1 : 1, i < 2 ? -1 : 1); if(!GameGui.WorldToScreen(table.World(f.At + h, .002f), out p[i])) return false; } return true; }
    }
    /// <summary>The last numbers, newest first.</summary>
    internal static void WheelPast(ImDrawListPtr draw, Vector2 at, CardGame g, float k, float a) { var n = Math.Min(10, g.Past.Count); for(var i = 0; i < n; i++) { var c = at + new Vector2((i - (n - 1) / 2f) * 23 * k, 0); var dim = i == 0 ? 1 : .82f - .05f * i; draw.AddCircleFilled(c, (i == 0 ? 11 : 10) * k, ImGui.GetColorU32(WheelInk(g.Past[i]) with { W = a * dim }), 22); if(i == 0) draw.AddCircle(c, 11.5f * k, ImGui.GetColorU32(CardWarm with { W = a }), 22, 1.5f * k); CardText(draw, WheelNames[g.Past[i]], c, 11.5f * k, new(1, 1, 1, a * dim)); } }
}
