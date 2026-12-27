using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static GrabbySlappy.Look;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal sealed partial class OptionsWindow {
        private string dpsQuery = "";
        private int dpsMatches, dpsResults;
        private bool modifiedDps, editingToy;
        private Settings? checkedDps;
        private double nextDpsCheck;
        private bool matchToy, filterDps, refreshDps, expandDps;
        private double dpsFadeStart = -1;
        private float beforeSearch;
        private bool hadSearch;
        private Func<Settings, bool>? drawSections;

        private void FindDps(string query) {
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            dpsMatches = 0;
            foreach(var option in Catalog) {
                if(option.Detail < 0 || !Matches(option.Index, words)) continue;
                dpsMatches |= 1 << option.Detail;
            }
            matchToy = Matches("DPS test toy prop speed size length depth position", words);
            // Broad searches should not instantiate every editor on the first keystroke.
            expandDps = BitOperations.PopCount((uint)dpsMatches) <= 3;
        }

        private static bool ToyModified(Settings c) =>
            c.DpsToyHole != SettingsDefaults.DpsToyHole || c.DpsToySpeed != SettingsDefaults.DpsToySpeed ||
            c.DpsToySize != SettingsDefaults.DpsToySize || c.DpsPropOffsets.AsSpan().ContainsAnyExcept(0f);

        // Run inside DrawDpsSettingsFor so the comparison uses the selected GPose profile.
        private bool DrawFilteredDps(Settings config) {
            if(!filterDps) return DpsSections(config);
            if(!modifiedDps) dpsResults = dpsMatches;
            else {
                // Bound reflection work and keep the active slider visible until release.
                var now = ImGui.GetTime();
                if(refreshDps || checkedDps != config || (now >= nextDpsCheck && !ImGui.IsAnyItemActive())) {
                    dpsResults = ModifiedDpsMatches(config);
                    checkedDps = config;
                    nextDpsCheck = now + 0.25;
                    expandDps = BitOperations.PopCount((uint)dpsResults) <= 3;
                }
            }
            return dpsResults != 0 && DpsSections(config);
        }

        private int ModifiedDpsMatches(Settings config) {
            var matches = 0;
            foreach(var index in DpsSectionResets.Keys) {
                var bit = 1 << index;
                if((dpsMatches & bit) != 0 && !DpsSectionIsDefault(index, config, plugin.MineToo)) matches |= bit;
            }
            return matches;
        }

        internal void DpsSearchBox(float width) {
            var gap = ImGui.GetStyle().ItemSpacing.X;
            ImGui.SetNextItemWidth(MathF.Max(4 * Em, width - 2 * (gap + ImGui.GetFrameHeight())));
            var edited = ImGui.InputTextWithHint("##findDps", "Search DPS settings...", ref dpsQuery, 128);
            ImGui.SameLine();
            if(IconButton("##clearDps", FontAwesomeIcon.Times, "Clear search") && dpsQuery.Length != 0) {
                dpsQuery = "";
                edited = true;
            }
            ImGui.SameLine();
            if(IconButton("##modifiedDps", FontAwesomeIcon.Filter, modifiedDps ? "Show all settings" : "Show modified settings", modifiedDps)) {
                modifiedDps = !modifiedDps;
                edited = true;
            }
            if(!edited) return;
            FindDps(dpsQuery);
            refreshDps = true;
            dpsFadeStart = ImGui.GetTime();
        }

        internal bool DpsResults(Settings config) {
            var changed = false;
            filterDps = modifiedDps || !string.IsNullOrWhiteSpace(dpsQuery);
            if(filterDps && !hadSearch) beforeSearch = ImGui.GetScrollY();
            if(refreshDps && (filterDps || hadSearch)) ImGui.SetScrollY(filterDps ? 0 : beforeSearch);
            hadSearch = filterDps;
            // Keep the user's original fold state separate from the filtered list.
            if(filterDps) ImGui.PushID("filteredDps");
            var fade = (float)((ImGui.GetTime() - dpsFadeStart) / 0.14);
            var animate = filterDps && fade < 1;
            if(animate) ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * (0.55f + 0.45f * fade));
            try {
                editingToy = editingToy && ImGui.IsAnyItemActive();
                var toy = plugin.testToy.On && (!filterDps || matchToy) && (!modifiedDps || editingToy || ToyModified(config));
                if(toy) {
                    if(filterDps && refreshDps) ImGui.SetNextItemOpen(expandDps, ImGuiCond.Always);
                    if(Look.DpsHazardHeader("Test Toy###dpstoysettings")) {
                        ImGui.Indent();
                        changed |= spots.DpsToySettings(config);
                        if(changed) editingToy = ImGui.IsAnyItemActive();
                        ImGui.Unindent();
                    }
                }
                changed |= plugin.dpsProfiles.DrawDpsSettingsFor(drawSections ??= DrawFilteredDps);
                if(filterDps && dpsResults == 0 && !toy)
                    ImGui.TextDisabled(modifiedDps ? "No modified DPS settings match." : "No matching DPS settings.");
                if(changed) {
                    nextDpsCheck = 0;
                    detailChanges.Clear();
                }
                return changed;
            } finally {
                if(animate) ImGui.PopStyleVar();
                if(filterDps) ImGui.PopID();
                filterDps = refreshDps = false;
            }
        }
    }
}
