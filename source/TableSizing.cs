using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>How big a card table, a wheel or a board of yours is: set in its menu, and the next one's as big.</summary>
// (its own metres stay what they are, for the cards, the chairs, the hands: CardFrame. No smaller than it's made, so that everybody who fits it does)
internal static class TableSizing {
    internal static float Fair(float size) => float.IsFinite(size) ? Math.Clamp(size, CardTable.Least, CardTable.Most) : CardTable.Least;

    /// <summary>(The menu of yours. Not while somebody's at it: the chairs would go from under them - it's all greyed out then)</summary>
    internal static void Menu(GameParts its, RpItem item, string what, ref float kept) {
        Look.PanelHeading(what, FontAwesomeIcon.ArrowsAlt, 234 * UiScale);
        ImGui.SetNextItemWidth(150 * UiScale);
        var big = item.P.Size * 100;
        if(ImGui.SliderFloat("Size", ref big, CardTable.Least * 100, CardTable.Most * 100, "%.0f%%", ImGuiSliderFlags.AlwaysClamp) && its.Owners.RpAdopt(item)) {
            kept = item.P.Size = Fair(MathF.Round(big) / 100);
            its.Props.Scene?.Put(item.P.Id, item.P.PutAt, item.P.PutYaw);
        }
        if(ImGui.IsItemDeactivatedAfterEdit()) its.Save();
    }
}
