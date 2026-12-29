using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

/// <summary>The roulette table on the screen: the cloth to bet on, what's laid, the last numbers.</summary>
internal sealed class CardWheel(GameParts parts, GameHub games) : Game(parts, games) {
    internal (Vector2 Min, Vector2 Whole, Vector2 Drawn, float By, bool Field) wheelBox { get; private set; }   // (a button's under the mouse; where they are)

    // ---- betting: the field as you'd see it from your seat, or straight on the table
    private int wheelChip; private string wheelSays = string.Empty; private double wheelSaidAt = -9; private int wheelOver = -1;
    internal static Vector4 WheelInk(int n) => n == 0 ? CardHud.WheelGreen : Wheel.Red(n) ? CardHud.WheelRed : CardHud.WheelBlack;
    private void WheelTold(string? wrong) { if(wrong != null) (wheelSays, wheelSaidAt) = (wrong, RpClock); }

    internal void DrawWheel(ImDrawListPtr draw, GameRoom view, CardTables.CardLive live, CardGame g, CardSeat s, int seat, RpItem item, float k, float a) {
        if(Games.Cards.cardMe is not { } me) return; var bets = g.Stage == CardStage.Bets && !s.Leaves; var k0 = k; var whole = new Vector2(14 * Wheel.CellX * 372 + 28, (3 * Wheel.CellY + 2 * Wheel.Strip) * 372 + 118) * k0; var (from, by) = CardHud.wheelView.Place(config.RpGameViews ??= new(), view.Pos, view.Size, whole, new((view.Size.X - whole.X) / 2, view.Size.Y - whole.Y - (Games.Cards.Camera.cardAbove ? 8 : 80) * k0)); k = k0 * by;
        var unit = 372 * k; const float left = Wheel.FieldX + Wheel.CellX, far = Wheel.FieldY - 3 * Wheel.CellY; var wide = 14 * Wheel.CellX * unit; var high = (3 * Wheel.CellY + 2 * Wheel.Strip) * unit;
        var min = new Vector2(MathF.Round(from.X + 14 * k), MathF.Round(from.Y + 34 * k)); Vector2 Plan(Vector2 t) => min + new Vector2(left - t.X, t.Y - far) * unit; Vector2 Back(Vector2 p) => new(left - (p.X - min.X) / unit, far + (p.Y - min.Y) / unit);
        var to = min + new Vector2(wide + 14 * k, high + (bets ? 84 : 12) * k); var mouse = ImGui.GetMousePos(); var inside = !GamePanels.ControlsOver && mouse.X > from.X && mouse.Y > from.Y && mouse.X < to.X && mouse.Y < to.Y; Games.Cards.Buttons.Over(inside); wheelBox = (from, whole, (to - from) / by, by, mouse.X > min.X - 2 && mouse.Y > min.Y - 2 && mouse.X < min.X + wide + 2 && mouse.Y < min.Y + high + 2); GamePanels.Panel(draw, from, to - from, k, a);
        // the field
        var line = ImGui.GetColorU32(new Vector4(.93f, .90f, .82f, .55f * a)); var won = g.Stage == CardStage.Pay && g.Table.Count > 0 ? g.Table[0] : -1; var half = new Vector2(Wheel.CellX, Wheel.CellY) * unit / 2;
        void Field(int spot, string says, Vector4? ink, float size) { var q = Wheel.Spots[spot]; var c = Plan(q.At); var h = q.Half * unit; if(ink is { } i) { if(spot == 0) draw.AddRectFilled(c - h, c + h, ImGui.GetColorU32(i with { W = .85f * a }), 10 * k, ImDrawFlags.RoundCornersLeft); else draw.AddRectFilled(c - h + new Vector2(1.5f * k), c + h - new Vector2(1.5f * k), ImGui.GetColorU32(i with { W = .88f * a }), 4 * k); } draw.AddRect(c - h, c + h, line, spot == 0 ? 10 * k : 0, spot == 0 ? ImDrawFlags.RoundCornersLeft : ImDrawFlags.None, 1); if(won >= 0 && q.Has(won)) draw.AddRectFilled(c - h, c + h, ImGui.GetColorU32(CardHud.CardWarm with { W = (spot == won ? .42f : .14f) * a }), 4 * k); if(says.Length > 0) CardButtons.CardText(draw, says, c, size * k, new(.96f, .94f, .88f, a)); }
        for(var n = 0; n < Wheel.Numbers; n++) Field(n, CardHud.WheelNames[n], WheelInk(n), 14); for(var i = Wheel.Inside; i < Wheel.Spots.Length; i++) { var name = Wheel.Spots[i].Name; Field(i, name is "Red" or "Black" ? string.Empty : name.EndsWith("column", StringComparison.Ordinal) ? "2:1" : name, name == "Red" ? CardHud.WheelRed : name == "Black" ? CardHud.WheelBlack : null, 12); }
        // what's on it: theirs, yours over them
        void Chip(Vector2 at, int whose, float r, float dim) { var c = CardHud.WheelInks[whose % 5] with { W = a * dim }; draw.AddCircleFilled(at + new Vector2(0, 1.5f * k), r, ImGui.GetColorU32(new Vector4(0, 0, 0, .4f * a * dim)), 20); draw.AddCircleFilled(at, r, ImGui.GetColorU32(c), 20); draw.AddCircle(at, r * .80f, ImGui.GetColorU32(new Vector4(1, 1, 1, .75f * a * dim)), 20, 1.6f * k); }
        for(var i = 0; i < g.Seats.Length; i++) if(i != seat) foreach(var b in g.Seats[i].Lays) Chip(Plan(Wheel.Spots[b.On].At) + new Vector2((i - 2) * 4.5f, -5) * k, i, 6 * k, .85f); IReadOnlyList<WheelBet> own = bets ? me.Lays : s.Lays; long sum = 0; foreach(var b in own) { sum += b.Much; Chip(Plan(Wheel.Spots[b.On].At), seat, 8.5f * k, 1); }
        // over it: what that is, what it pays; pressed: a chip on it (the right button: off again)
        if(wheelChip == 0) wheelChip = 1; var one = g.Big * CardRules.Chips[wheelChip - 1]; var spotAt = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel) ? -1 : inside ? mouse.Y < min.Y + high && mouse.Y > min.Y ? Wheel.Under(Back(mouse)) : -1 : bets && !GamePanels.ControlsOver && !Games.Cards.Buttons.cardOver && Games.Cards.Buttons.cardHeldSlider == 0 ? WheelUnder(item, mouse) : -1; wheelOver = spotAt;
        if(spotAt >= 0) {
            var q = Wheel.Spots[spotAt]; long had = 0; foreach(var b in own) if(b.On == spotAt) had = b.Much; Games.Cards.Buttons.Over(true); if(!inside) WheelLit(draw, item, q, k, a); else foreach(var n in q.On) if(n < Wheel.Numbers) { var c = Plan(Wheel.At(n)); var h = Wheel.Spots[n].Half * unit; draw.AddRect(c - h, c + h, ImGui.GetColorU32(CardHud.CardWarm with { W = a }), 4 * k, ImDrawFlags.None, 2 * k); }
            GamePanels.Details((inside ? Plan(q.At) : mouse) - new Vector2(0, 23 * k), WheelNamed(q), k, a,
                ("Payout", $"{q.Pays} to 1"), ("Your bet", CardRules.Short(had)), ("Bet limit", CardRules.Short(g.MostOn(spotAt))));
            if(bets && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) WheelTold(me.Lay(g, spotAt, one)); if(bets && ImGui.IsMouseClicked(ImGuiMouseButton.Right) && had > 0) me.Lay(g, spotAt, -Math.Min(had, had > one ? one : had));
        }
        // over the field: how it stands
        var top = min - new Vector2(0, 17 * k); var time = g.Secs - (float)(RpClock - wheelBegan); if(wheelRound != (g.Round, bets && AnyLaid(g))) { wheelRound = (g.Round, bets && AnyLaid(g)); wheelBegan = RpClock; }
        var head = RpClock - wheelSaidAt < 3 ? wheelSays : g.Stage is CardStage.Play or CardStage.Shuffle ? "No more bets" : won >= 0 ? $"{won}, {Wheel.Colour(won)}" : sum > 0 ? "Total bet   " + CardRules.Short(sum) : "Place your bets"; CardButtons.CardText(draw, head, new(min.X + 2 * k, top.Y), 15 * k, (RpClock - wheelSaidAt < 3 ? CardHud.CardBad : CardHud.CardWhite) with { W = a }, -1);
        if(won >= 0 && s.In) CardButtons.CardText(draw, s.Did == CardAct.Won ? "You win " + CardRules.Short(s.DidFor) : s.Did == CardAct.Even ? "Even" : "You lose " + CardRules.Short(s.DidFor), new(min.X + wide - 2 * k, top.Y), 15 * k, (s.Did == CardAct.Won ? CardHud.CardGood : s.Did == CardAct.Even ? CardHud.CardWhite : CardHud.CardBad) with { W = a }, 1);
        else CardButtons.CardText(draw, "Available   " + CardRules.Short(bets ? me.LeftOf(g) : s.Money), new(min.X + wide - 2 * k, top.Y), 13 * k, CardHud.CardDim with { W = .85f * a }, 1);
        if(!bets) return;
        // which chip; again, twice as much, off with them; that's all
        var y = min.Y + high + 26 * k; var money = me.LeftOf(g); for(var i = 0; i < 5; i++) {
            var much = g.Big * CardRules.Chips[i]; if(i > 0 && much > Math.Max(money, g.Big) + sum) { if(wheelChip == i + 1) wheelChip = i; continue; } var at = new Vector2(min.X + (17 + i * 41) * k, y + 8 * k); var on = wheelChip == i + 1; if(Games.Cards.Buttons.CardHit(at, new(18 * k), true, out var over)) wheelChip = i + 1; var r = (on ? 18 : over ? 16.5f : 15) * k; Chip(at, seat, r, on ? 1 : .72f); if(on) draw.AddCircle(at, r + 2.5f * k, ImGui.GetColorU32(CardHud.CardWarm with { W = a }), 28, 2 * k); CardButtons.CardText(draw, CardRules.Short(much), at, (much >= 1000 && CardRules.Short(much).Length > 3 ? 10.5f : 12) * k, new(1, 1, 1, a));
        }
        var x = min.X + 236 * k; if(sum == 0) { if(me.Last.Count > 0 && Games.Cards.Buttons.CardPill(draw, "Repeat", new(x + 44 * k, y + 8 * k), 92 * k, k, a, true, CardHud.CardDim, 12.5f, 27)) WheelTold(me.Lay(g, me.Last.ToList())); }
        else { if(Games.Cards.Buttons.CardPill(draw, "Clear", new(x + 22 * k, y + 8 * k), 50 * k, k, a, true, CardHud.CardDim, 12.5f, 27)) me.Lay(g, new List<WheelBet>()); if(Games.Cards.Buttons.CardPill(draw, "Double", new(x + 78 * k, y + 8 * k), 58 * k, k, a, true, CardHud.CardDim, 12.5f, 27)) WheelTold(me.Lay(g, me.Lays.Select(b => b with { Much = b.Much * 2 }).ToList())); }
        if(Games.Cards.Buttons.CardPill(draw, me.Ready ? "Waiting..." : "Confirm", new(min.X + wide - 46 * k, y + 8 * k), 92 * k, k, a, sum > 0 && !me.Ready, CardHud.CardWarm, 14, 32)) me.Readies(); if(g.Timed && AnyLaid(g) && time < 12) CardButtons.CardText(draw, Math.Max(0, (int)MathF.Ceiling(time)).ToString(), new(min.X + wide - 106 * k, y + 8 * k), 15 * k, (time < 6 ? CardHud.CardBad : CardHud.CardWarm) with { W = a });
        var foot = new Vector2(min.X, y + 34 * k);
        draw.AddLine(foot, foot + new Vector2(wide, 0), GamePanels.Ink(GamePanels.Edge, a));
        CardButtons.CardText(draw, "Selected chip", foot + new Vector2(0, 12 * k), 12 * k, CardHud.CardDim with { W = a }, -1);
        CardButtons.CardText(draw, CardRules.Short(one), foot + new Vector2(wide, 12 * k), 12 * k, CardHud.CardWhite with { W = a }, 1);
    }
    private (int, bool) wheelRound = (-1, false); private double wheelBegan; 
    internal static bool AnyLaid(CardGame g) { foreach(var s in g.Seats) if(s.Bets[0] > 0) return true; return false; }
    internal static string WheelNamed(Wheel.Spot q) => q.On.Length == 1 ? $"{q.Name}, {Wheel.Colour(q.On[0])}" : q.Name;

    /// <summary>What on the table itself the mouse is at. -1: nothing there to bet on.</summary>
    internal static int WheelUnder(RpItem item, Vector2 mouse) {
        if(ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup) || !GameGui.ScreenToWorld(mouse, out var seen, 30f) || !CameraPosition(out var camera)) return -1; var way = seen - camera; if(way.LengthSquared() < 1e-5f) return -1; way = Vector3.Normalize(way); var table = CardTables.CardFrameOf(item.P);
        var t = (table.At.Y + table.High * item.P.Size - camera.Y) / (way.Y == 0 ? 1e-6f : way.Y); if(t is <= .05f or > 12) return -1; var own = table.Own(camera + way * t); return Wheel.Under(new(own.X, own.Y));
    }
    internal static void WheelLit(ImDrawListPtr draw, RpItem item, Wheel.Spot q, float k, float a) {
        var table = CardTables.CardFrameOf(item.P); var ink = ImGui.GetColorU32(CardHud.CardWarm with { W = a }); Span<Vector2> c = stackalloc Vector2[4]; foreach(var n in q.On.Length <= 6 ? q.On : Array.Empty<int>()) if(Corners(Wheel.Spots[n], c)) draw.AddQuad(c[0], c[1], c[2], c[3], ink, 2 * k); if(q.On.Length > 6 && Corners(q, c)) draw.AddQuad(c[0], c[1], c[2], c[3], ink, 2.5f * k);
        bool Corners(Wheel.Spot f, Span<Vector2> p) { for(var i = 0; i < 4; i++) { var h = f.Half * new Vector2(i is 0 or 3 ? -1 : 1, i < 2 ? -1 : 1); if(!GameGui.WorldToScreen(table.World(f.At + h, .002f), out p[i])) return false; } return true; }
    }
    /// <summary>The last numbers, newest first.</summary>
    internal static void WheelPast(ImDrawListPtr draw, Vector2 at, CardGame g, float k, float a) { var n = Math.Min(10, g.Past.Count); for(var i = 0; i < n; i++) { var c = at + new Vector2((i - (n - 1) / 2f) * 23 * k, 0); var dim = i == 0 ? 1 : .82f - .05f * i; draw.AddCircleFilled(c, (i == 0 ? 11 : 10) * k, ImGui.GetColorU32(WheelInk(g.Past[i]) with { W = a * dim }), 22); if(i == 0) draw.AddCircle(c, 11.5f * k, ImGui.GetColorU32(CardHud.CardWarm with { W = a }), 22, 1.5f * k); CardButtons.CardText(draw, CardHud.WheelNames[g.Past[i]], c, 11.5f * k, new(1, 1, 1, a * dim)); } }
}
