using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private sealed partial class OptionsWindow {
        private string dpsQuery = "";
        private int dpsResults;
        private bool matchToy, filterDps, refreshDps, expandDps;
        private double dpsFadeStart = -1;
        private float beforeSearch;
        private bool hadSearch;
        private Func<Settings, bool>? drawSections;

        private void FindDps(string query) {
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            dpsResults = 0;
            var count = 0;
            foreach(var option in Catalog) {
                if(option.Detail < 0 || !Matches(option.Index, words)) continue;
                dpsResults |= 1 << option.Detail;
                count++;
            }
            matchToy = Matches("DPS test toy prop speed size length depth position", words);
            // Broad searches should not instantiate every editor on the first keystroke.
            expandDps = count <= 3;
        }

        internal void DpsSearchBox(float width) {
            var gap = ImGui.GetStyle().ItemSpacing.X;
            ImGui.SetNextItemWidth(MathF.Max(4 * Em, width - gap - ImGui.GetFrameHeight()));
            var edited = ImGui.InputTextWithHint("##findDps", "Search DPS settings...", ref dpsQuery, 128);
            ImGui.SameLine();
            if(IconButton("##clearDps", FontAwesomeIcon.Times, "Clear search") && dpsQuery.Length != 0) {
                dpsQuery = "";
                edited = true;
            }
            if(!edited) return;
            FindDps(dpsQuery);
            refreshDps = true;
            dpsFadeStart = ImGui.GetTime();
        }

        internal bool DpsResults(Settings config) {
            var changed = false;
            filterDps = !string.IsNullOrWhiteSpace(dpsQuery);
            if(filterDps && !hadSearch) beforeSearch = ImGui.GetScrollY();
            if(refreshDps && (filterDps || hadSearch)) ImGui.SetScrollY(filterDps ? 0 : beforeSearch);
            hadSearch = filterDps;
            // Keep the user's original fold state separate from the filtered list.
            if(filterDps) ImGui.PushID("filteredDps");
            var fade = (float)((ImGui.GetTime() - dpsFadeStart) / 0.14);
            var animate = filterDps && fade < 1;
            if(animate) ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * (0.55f + 0.45f * fade));
            try {
                var toy = plugin.dpsPropOn && (!filterDps || matchToy);
                if(toy) {
                    if(filterDps && refreshDps) ImGui.SetNextItemOpen(expandDps, ImGuiCond.Always);
                    if(SettingsWindow.DpsHazardHeader("Test Toy###dpstoysettings")) {
                        ImGui.Indent();
                        changed |= DpsToySettings(config);
                        ImGui.Unindent();
                    }
                }
                if(!filterDps || dpsResults != 0)
                    changed |= plugin.DrawDpsSettingsFor(drawSections ??= DpsSections);
                else if(!toy) ImGui.TextDisabled("No matching DPS settings.");
                return changed;
            } finally {
                if(animate) ImGui.PopStyleVar();
                if(filterDps) ImGui.PopID();
                filterDps = refreshDps = false;
            }
        }
    }
}
