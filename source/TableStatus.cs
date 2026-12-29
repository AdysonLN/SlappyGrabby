using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>Draws the expandable status strip for a seated card or roulette player.</summary>
internal sealed class TableStatus {
    private readonly string[] dealLabels = MakeDealLabels();

    private static string[] MakeDealLabels() {
        var labels = new string[CardGame.MostSeconds + 1];
        for(var i = 0; i < labels.Length; i++) labels[i] = $"Auto-deal in {i}s";
        return labels;
    }

    internal string DealCountdown(double left) => double.IsPositiveInfinity(left) ? "No time limit" : dealLabels[Math.Clamp((int)Math.Ceiling(left), 0, dealLabels.Length - 1)];

    private bool expanded;
    private int frame = -1;
    private string previous = string.Empty;
    private long net;
    private double changed = -1;
    private CardKind kind;

    internal void Draw(ImDrawListPtr draw, CardGame game, Vector2 at, float width, float k, float a, string title,
        string stakes, string result, long up, string status, bool hover, bool pressed) {
        var now = ImGui.GetTime();
        var current = ImGui.GetFrameCount();
        // Network updates replace the game snapshot. Reopening the HUD must not replay a transition.
        if(frame != current - 1 || kind != game.Kind) {
            expanded = false;
            changed = -1;
        } else if(previous != status || net != up) changed = now;
        kind = game.Kind;
        frame = current;
        previous = status;
        net = up;
        if(pressed) expanded = !expanded;
        var progress = Math.Clamp((float)(now - changed) / .15f, 0, 1);
        var left = at.X - width / 2;
        var right = at.X + width / 2;
        var accent = game.Kind switch { CardKind.Blackjack => Look.Teal, CardKind.Poker => Look.Sky, _ => Look.Amber };
        var y = at.Y - 17 * k;
        var height = (34 + (status.Length > 0 ? 26 : 0) + (expanded ? 26 : 0)) * k;
        GamePanels.Panel(draw, new(left, y), new(width, height), k, a);
        draw.AddRectFilled(new(left + 4 * k, y + 6 * k), new(left + 7 * k, y + height - 6 * k), GamePanels.Ink(accent, a), 2 * k);
        BubbleIcon(draw, new(left + 22 * k, at.Y), FontAwesomeIcon.Coins, accent with { W = a }, 13 * k);
        GamePanels.Text(draw, title, new(left + 36 * k, at.Y), 15 * k, GamePanels.White, a, -1);
        GamePanels.Text(draw, stakes, new(left + GamePanels.Wide(title, 15 * k) + 52 * k, at.Y), 13 * k, GamePanels.Dim, a, -1);
        GamePanels.Text(draw, result, new(right - 36 * k, at.Y), 15 * k,
            up < 0 ? Look.Coral : up > 0 ? Look.Teal : GamePanels.White, a * (.72f + .28f * progress), 1);
        var toggle = new Vector2(right - 16 * k, at.Y);
        GamePanels.Tool(draw, toggle, expanded ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown,
            expanded ? "Hide details" : "Show details", k, a, hover, expanded);
        y += 34 * k;
        if(status.Length > 0) {
            draw.AddLine(new(left + 14 * k, y), new(right - 12 * k, y), GamePanels.Ink(GamePanels.Edge, a));
            draw.AddCircleFilled(new(left + 22 * k, y + 13 * k), 3 * k, GamePanels.Ink(accent, a));
            GamePanels.Text(draw, status, new(left + (32 + 5 * progress) * k, y + 13 * k), 13 * k, GamePanels.White, a * (.6f + .4f * progress), -1);
            y += 26 * k;
        }
        if(expanded) {
            draw.AddLine(new(left + 14 * k, y), new(right - 12 * k, y), GamePanels.Ink(GamePanels.Edge, a));
            GamePanels.Text(draw, $"Seats  {game.Seats.Length - game.Room}/{game.Seats.Length}", new(left + 16 * k, y + 13 * k), 13 * k, GamePanels.Dim, a, -1);
            GamePanels.Text(draw, "Min. buy-in  " + CardRules.Short(game.Min), new(right - 14 * k, y + 13 * k), 13 * k, GamePanels.White, a, 1);
        }
    }

    internal float ExtraHeight => expanded ? 26 : 0;
}
