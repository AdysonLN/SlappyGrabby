using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

// A drink made: picked by its name, into the hand in the right glass.
public sealed partial class Plugin {
    internal static readonly (Top Top, string Word, FontAwesomeIcon Sign)[] RpTopNames = {
        (Top.Straw, "Straw", FontAwesomeIcon.GripLinesVertical), (Top.Cream, "Whipped cream", FontAwesomeIcon.IceCream), (Top.Cherry, "Cherry", FontAwesomeIcon.AppleAlt), (Top.Mint, "Mint", FontAwesomeIcon.Leaf),
        (Top.Slices, "Slices in it", FontAwesomeIcon.Lemon), (Top.Garnish, "On the rim", FontAwesomeIcon.Lemon), (Top.Umbrella, "Umbrella", FontAwesomeIcon.UmbrellaBeach), (Top.Salt, "Salt rim", FontAwesomeIcon.Snowflake),
        (Top.Stick, "Cinnamon", FontAwesomeIcon.Mitten), (Top.Pearls, "Pearls", FontAwesomeIcon.EllipsisH), (Top.Lid, "Lid", FontAwesomeIcon.HatCowboy),
    };
    private RpRecipes.Shelf rpShelf = RpRecipes.Shelf.Cocktails;
    private string rpLooksFor = string.Empty;
    private bool rpSlowly;

    /// <summary>Opened at the bar or in the cafe: at a shelf of theirs, if it's at one of the other's.</summary>
    private void RpShelfFor(bool cafe) {
        var its = rpShelf is RpRecipes.Shelf.Coffee or RpRecipes.Shelf.Tea or RpRecipes.Shelf.Chocolate or RpRecipes.Shelf.Milkshakes or RpRecipes.Shelf.Sodas;
        if(its != cafe && rpShelf is not (RpRecipes.Shelf.Fresh or RpRecipes.Shelf.House)) rpShelf = cafe ? RpRecipes.Shelf.Coffee : RpRecipes.Shelf.Cocktails;
    }

    /// <summary>The menu: its shelves, and what's on the one that's picked. The one clicked.</summary>
    private RpRecipes.Recipe? RpDrawMenu(float em) {
        RpRecipes.Recipe? picked = null;
        var wide = 9.4f * em;
        ImGui.SetNextItemWidth(4 * wide);
        ImGui.InputTextWithHint("##rplook", "Search all drinks", ref rpLooksFor, 32);
        var words = rpLooksFor.Trim();
        if(words.Length == 0) {
            var n = 0;
            foreach(var shelf in Enum.GetValues<RpRecipes.Shelf>()) {
                if(n++ % 4 != 0) ImGui.SameLine();
                if(PanelChoice(RpRecipes.Name(shelf), wide - ImGui.GetStyle().ItemSpacing.X, rpShelf == shelf)) rpShelf = shelf;
                PanelOutline(rpShelf == shelf);
            }
            ImGui.Separator();
        }
        if(ImGui.BeginChild("##rpdrinks", new Vector2(4 * wide, 15 * em), false)) {
            var n = 0;
            foreach(var r in RpRecipes.All) {
                if(words.Length == 0 ? r.Shelf != rpShelf : !r.Name.Contains(words, StringComparison.OrdinalIgnoreCase) && !RpRecipes.Name(r.Shelf).Contains(words, StringComparison.OrdinalIgnoreCase)) continue;
                if(n++ % 3 != 0) ImGui.SameLine((n - 1) % 3 * 4 * wide / 3);
                if(ImGui.Selectable(r.Name + "##" + r.Id, false, ImGuiSelectableFlags.None, new Vector2(4 * wide / 3 - em, 0))) { picked = r; ImGui.CloseCurrentPopup(); }
                if(ImGui.IsItemHovered()) PluginTip.Text(RpWhatIn(r));
            }
        }
        ImGui.EndChild();
        return picked;
    }
    private static string RpWhatIn(RpRecipes.Recipe r) {
        float ml = 0, strong = 0;
        var names = new List<string>();
        foreach(var (id, much) in r.In()) { var t = RpRecipes.Things[id]; names.Add(t.Name); strong = RpStrength.Mixed(ml, strong, much, t.Strength); ml += much; }
        return string.Join(", ", names) + (strong > .004f ? FormattableString.Invariant($"  ({strong * 100:0}%)") : string.Empty);
    }

    /// <summary>One more thing for a glass there is. The one clicked. slowly: so it stays in a layer.</summary>
    private string? RpDrawAdd(float em, out bool slowly) {
        string? picked = null;
        UiToggle("Pour slowly, in layers", ref rpSlowly);
        slowly = rpSlowly;
        if(ImGui.BeginChild("##rpthings", new Vector2(26 * em, 16 * em), false)) {
            var n = 0;
            foreach(var (id, t) in RpRecipes.Things) {
                if(n++ % 2 != 0) ImGui.SameLine(13 * em);
                ImGui.ColorButton("##c" + id, new Vector4(t.Colour, 1), ImGuiColorEditFlags.NoTooltip, new Vector2(em));
                ImGui.SameLine();
                if(ImGui.Selectable(t.Name + "##" + id, false, ImGuiSelectableFlags.DontClosePopups, new Vector2(10.5f * em, 0))) picked = id;
            }
        }
        ImGui.EndChild();
        return picked;
    }

    /// <summary>Into that hand: the glass for it, or the same glass over again.</summary>
    private void RpMakeIt(nint who, int hand, RpRecipes.Recipe r) {
        rpSaid = string.Empty;
        if(rpScene is not { } scene) return;
        if(RpHas(who, hand) is { } had) {
            if(had.P.Type == r.Glass) { if(!scene.Make(who, had.P.Id, r)) rpSaid = "Finish what you're doing with it first."; return; }
            RpRemove(had.P.Id);
        }
        if(toyInHand[hand] >= 0) toyInHand[hand] = -1;
        if(RpEquip(who, hand, r.Glass, 0, out rpSaid) is { } item) scene.Make(who, item.P.Id, r);
    }
}
