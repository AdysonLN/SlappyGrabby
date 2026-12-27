using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using static GrabbySlappy.DevRows;

namespace GrabbySlappy;

/// <summary>The dev window's part on the test copy of you: made, put, moved, frozen, fought.</summary>
internal sealed class TestCopyPage(TestCopy copyForTests, Fight fight) {
    internal void Draw() {
        ImGui.TextUnformatted("Test copy of you (your screen only)");
        if(copyForTests.Address == 0) {
            if(ImGui.Button("Make a copy of me##testclone")) copyForTests.Spawn();
            if(ImGui.IsItemHovered()) PluginTip.Text("An NPC copy of you - your look and your mods - to grab, hold hands with, leash or film.\nNothing's sent: only you see it.");
        } else {
            if(ImGui.Button("Remove the copy##testclone")) copyForTests.Stop();
            ImGui.SameLine();
            if(ImGui.Button("Put it here again##testclone")) copyForTests.Place();
        }
        var (spot, distance, _) = copyForTests.Spot;
        ImGui.SetNextItemWidth(Width);
        if(ImGui.Combo("Where##testclone", ref spot, TestCopy.Spots, TestCopy.Spots.Length)) copyForTests.Place(spot, distance);
        ImGui.SetNextItemWidth(Width);
        if(ImGui.SliderFloat("How far (m)##testclone", ref distance, 0.2f, 3f, "%.2f")) copyForTests.Place(spot, distance);
        if(copyForTests.Address != 0) {
            // (moved and turned on top of where it's put - drag, or Ctrl+click to type)
            var (offset, turn) = copyForTests.Adjustment;
            ImGui.SetNextItemWidth(Width * 0.32f); ImGui.DragFloat("##tcx", ref offset.X, 0.1f, 0f, 0f, "left %.1f cm"); ImGui.SameLine();
            ImGui.SetNextItemWidth(Width * 0.32f); ImGui.DragFloat("##tcy", ref offset.Y, 0.1f, 0f, 0f, "up %.1f cm"); ImGui.SameLine();
            ImGui.SetNextItemWidth(Width * 0.32f); ImGui.DragFloat("Move##tcz", ref offset.Z, 0.1f, 0f, 0f, "fwd %.1f cm");
            ImGui.SetNextItemWidth(Width * 0.32f); ImGui.DragFloat("##tcrx", ref turn.X, 0.2f, -180f, 180f, "tip %.1f\u00b0"); ImGui.SameLine();
            ImGui.SetNextItemWidth(Width * 0.32f); ImGui.DragFloat("##tcry", ref turn.Y, 0.2f, -180f, 180f, "turn %.1f\u00b0"); ImGui.SameLine();
            ImGui.SetNextItemWidth(Width * 0.32f); ImGui.DragFloat("Rotate##tcrz", ref turn.Z, 0.2f, -180f, 180f, "roll %.1f\u00b0");
            if(ImGui.Button("Reset move / rotate##testclone")) offset = turn = Vector3.Zero;
            if((offset, turn) != copyForTests.Adjustment) copyForTests.Adjust(offset, turn);
            if(ImGui.Button("Lock into my animation##testclone")) copyForTests.LockAnimation();
            if(ImGui.IsItemHovered()) PluginTip.Text("It does what you're doing now, and stays in it");
            if(copyForTests.Locked) { ImGui.SameLine(); if(ImGui.Button("Let it go##testcloneanim")) copyForTests.FreeAnimation(); }
            var frozen = copyForTests.Frozen;
            if(UiToggle("Freeze its animation##testclonefreeze", ref frozen)) copyForTests.SetFrozen(frozen);
            if(!fight.FightingCopy) { if(ImGui.Button("Fight the copy##testclone")) fight.FightSpar(copyForTests.Address); }
            else if(ImGui.Button("Stop the fight##testclone")) fight.FightCommand("leave");
            ImGui.SameLine();
            var hitsBack = fight.HitsBack;
            if(UiToggle("It hits back##testclone", ref hitsBack)) fight.SetHitsBack(hitsBack);
            if(ImGui.IsItemHovered()) PluginTip.Text("The copy swings at you now and then (and blocks) - so being hit, staggered and knocked out can be tried.\nAlso: /slappy fight with the copy targeted.");
        }
        if(copyForTests.Note.Length > 0) ImGui.TextDisabled(copyForTests.Note);
    }
}
