using System;

namespace GrabbySlappy;

/// <summary>Hides nameplates and target arrows on real characters while a local companion copy stands in for them.</summary>
internal sealed class HiddenNamePlates(Func<bool> anyCopies, Func<nint, bool> hidden) {
    internal void Listen() {
        NamePlates.OnNamePlateUpdate += HideHiddenNamePlates;
        NamePlates.OnPostDataUpdate += HideHiddenPlateNodes;
    }

    internal void StopWriting() => NamePlates.OnNamePlateUpdate -= HideHiddenNamePlates;
    internal void StopHidingNodes() => NamePlates.OnPostDataUpdate -= HideHiddenPlateNodes;

    /// <summary>Name plates: a pair's real one, hidden while their copy walks with you, shows none (you see the copy).</summary>
    private void HideHiddenNamePlates(Dalamud.Game.Gui.NamePlate.INamePlateUpdateContext context,
        System.Collections.Generic.IReadOnlyList<Dalamud.Game.Gui.NamePlate.INamePlateUpdateHandler> handlers) {
        if(!anyCopies()) return;
        foreach(var h in handlers) {
            var address = h.GameObject?.Address ?? 0;
            if(address == 0) continue;
            if(!hidden(address)) continue;
            // (Dalamud's name plate writing can fail - a game update - and it's every frame: tried, quietly)
            try {
                h.VisibilityFlags = 0;
                h.MarkerIconId = 0;
                h.NameIconId = 0;
                h.RemoveName();
                h.RemoveTitle();
                h.RemoveFreeCompanyTag();
                h.RemoveStatusPrefix();
                h.RemoveTargetSuffix();
                h.RemoveLevelPrefix();
            } catch(Exception) { }
        }
    }

    /// <summary>After the game's own name plate update: a hidden real one's whole plate switched off - the target arrow
    /// over them is part of it (switched off after the game's update, so it can't put it back for that frame).</summary>
    private unsafe void HideHiddenPlateNodes(Dalamud.Game.Gui.NamePlate.INamePlateUpdateContext context,
        System.Collections.Generic.IReadOnlyList<Dalamud.Game.Gui.NamePlate.INamePlateUpdateHandler> handlers) {
        if(!anyCopies()) return;
        foreach(var h in handlers) {
            var address = h.GameObject?.Address ?? 0;
            if(address == 0) continue;
            if(!hidden(address)) continue;
            var plate = (FFXIVClientStructs.FFXIV.Client.UI.AddonNamePlate.NamePlateObject*)h.NamePlateObjectAddress;
            if(plate != null && plate->RootComponentNode != null) plate->RootComponentNode->AtkResNode.ToggleVisibility(false);
        }
    }
}

// Targeting a pair hidden behind their copy: the game's target circle / arrow off for the while (its own setting,
// as Simple Tweaks' "Hide Target Circle" does it) - put back as it was once you target anyone else
internal sealed class TargetCircle(Func<nint, bool> hidden) {
    private bool? targetCircleWas;

    internal void Listen() =>
        AddonLifecycle.RegisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, new[] { "_TargetCursor", "_TargetCursorGround" }, TargetArrowPreDraw);

    internal void StopListening() =>
        AddonLifecycle.UnregisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, new[] { "_TargetCursor", "_TargetCursorGround" }, TargetArrowPreDraw);

    internal void RestoreCircle() {
        if(targetCircleWas == true) GameConfig.UiControl.Set("TargetCircleType", 1u);
        targetCircleWas = null;
    }

    internal void RestoreArrow() => HideTargetArrow(false);

    internal void Update() {
        var address = Targets.Target?.Address ?? 0;
        var hiddenTarget = address != 0 && hidden(address);
        HideTargetArrow(hiddenTarget);
        try {
            if(hiddenTarget) {
                if(targetCircleWas == null) {
                    targetCircleWas = GameConfig.UiControl.GetBool("TargetCircleType");
                    if(targetCircleWas == true) GameConfig.UiControl.Set("TargetCircleType", 0u);
                }
            } else if(targetCircleWas is { } was) {
                if(was) GameConfig.UiControl.Set("TargetCircleType", 1u);
                targetCircleWas = null;
            }
        } catch(Exception) { targetCircleWas = null; }
    }

    // the arrow over your target is its own bit of the game's UI (its picture: ui/uld/targetcursor_hr1.tex) - hidden while
    // your target is a pair hidden behind their copy, shown again after
    private static readonly string[] TargetArrowNames = { "_TargetCursor", "TargetCursor", "_TargetCursorGround" };
    private bool targetArrowHidden, targetArrowSaid;

    /// <summary>Right before the game draws the arrow (after its own update, which shows it again every frame): off, while
    /// your target is a pair hidden behind their copy.</summary>
    private unsafe void TargetArrowPreDraw(Dalamud.Game.Addon.Lifecycle.AddonEvent type, Dalamud.Game.Addon.Lifecycle.AddonArgTypes.AddonArgs args) {
        if(!targetArrowHidden) return;
        var manager = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkUnitManager.Instance();
        if(manager == null) return;
        var addon = manager->GetAddonByName(args.AddonName);
        if(addon != null && addon->RootNode != null) addon->RootNode->ToggleVisibility(false);
    }

    private unsafe void HideTargetArrow(bool hide) {
        if(!hide && !targetArrowHidden) return;
        var manager = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkUnitManager.Instance();
        if(manager == null) return;
        var found = new System.Collections.Generic.List<string>();
        foreach(var name in TargetArrowNames) {
            var addon = manager->GetAddonByName(name);
            if(addon == null || addon->RootNode == null) continue;
            found.Add(name);
            addon->RootNode->ToggleVisibility(!hide);
        }
        targetArrowHidden = hide;
        if(hide && !targetArrowSaid) {
            targetArrowSaid = true;
            if(found.Count == 0) Log.Warning($"[NPC copy] target arrow: no UI element found by the names tried ({string.Join(", ", TargetArrowNames)})");
            else Log.Trace("NPC copy", $"target arrow: hiding {string.Join(", ", found)}");
        }
    }
}
