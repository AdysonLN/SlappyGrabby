using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>Who owes whom from the tables, and what's been settled.</summary>
internal sealed class OwedWindow(GameParts parts, CardTables cards, TablePeople people, Owed owes) : FitWindow(parts, "Settle up###GrabbySlappyOwed") {
    protected override (Vector2 At, Vector2 Pivot) First { get { var view = GameRoom.Now; return (view.Pos + new Vector2(view.Size.X - 30 * UiScale, view.Size.Y * .4f), new(1, .5f)); } }
    protected override void Body(float width) {
        var owed = owes.All; if(owed.Length == 0) { ImGui.TextDisabled("Nobody owes anybody."); return; } var n = 0;
        foreach(var o in owed) {
            ImGui.PushID(n++); if(n > 1) ImGui.Separator(); var much = CardRules.Full(o.Much); ImGui.TextUnformatted(o.Mine ? "You owe " + o.Name : o.Name + " owes you"); ImGui.SameLine(ImGui.GetStyle().WindowPadding.X + width - ImGui.CalcTextSize(much).X); ImGui.TextColored(o.Mine ? Look.Amber : Look.Teal, much);
            var moved = o.Mine ? Math.Clamp(o.GilThen - people.Gil(), 0, o.Much) : Math.Clamp(people.Gil() - o.GilThen, 0, o.Much); var trades = (o.Much + 999_999) / 1_000_000; Note(o.Sent && !o.Mine ? "They say it's paid." : o.Sent ? "Waiting for them to say they've got it." : moved > 0 && moved < o.Much && owed.Length == 1 ? $"{(o.Mine ? "Gone from you" : "Come to you")} since: {CardRules.Short(moved)}." : o.Theirs ? "As their plugin has it, from while you were gone." : trades > 1 ? $"{trades} trades of a million." : "One trade.");
            if(o.Mine && o.Sent) { if(Button("Forget it", FontAwesomeIcon.Trash, width, Look.Coral)) { owes.Forget(o); } } else { var half = (width - Gap) / 2; if(!(o.Mine && o.Sent)) { var here = owes.Here(o) != 0; if(Button("Send a trade", FontAwesomeIcon.HandHoldingUsd, half, Look.Amber, here) && owes.Trade(o) is { } why) cards.CardWarns(why); if(!here && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("They aren't here."); ImGui.SameLine(); } if(Button(o.Mine ? "I've paid" : "I've got it", FontAwesomeIcon.Check, half, Look.Teal)) { cards.CardPaid(o.Who, o.Mine, o.Table); owes.Settled(o); } } ImGui.PopID();
        }
        ImGui.Separator(); Note("Trades hold a million each. For more, use your free company's chest or sell each other something.");
    }
}
