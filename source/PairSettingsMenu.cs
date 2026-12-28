using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

internal static partial class Look {
    internal static FontAwesomeIcon PermissionIcon(string name) => name switch {
        "Hands" => FontAwesomeIcon.HandHoldingHeart,
        "Leash" or "18+" => FontAwesomeIcon.Link,
        "Carry" => FontAwesomeIcon.PeopleCarry,
        "Kiss" => FontAwesomeIcon.Kiss,
        "Undress" => FontAwesomeIcon.Tshirt,
        "DPS" => FontAwesomeIcon.Fire,
        "Pair Emotes" => FontAwesomeIcon.UserFriends,
        "Animation Sync" => FontAwesomeIcon.Film,
        "Touch" => FontAwesomeIcon.HandPointer,
        "Thrown items" or "Throws" => FontAwesomeIcon.BaseballBall,
        "18+ fluids" or "Fluids" => FontAwesomeIcon.Tint,
        _ => FontAwesomeIcon.UserShield,
    };

    internal static bool PermissionCheck(string label, FontAwesomeIcon icon, ref bool value) {
        var at = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var gap = ImGui.GetStyle().ItemInnerSpacing;
        ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, new Vector2(height + 2 * gap.X, gap.Y));
        var changed = UiToggle(label, ref value);
        ImGui.PopStyleVar();
        var center = at + new Vector2(ToggleWidth + height / 2 + gap.X, height / 2);
        IconText(ImGui.GetWindowDrawList(), center, icon, ImGui.GetStyle().Colors[(int)ImGuiCol.Text], 0.85f);
        return changed;
    }
}

/// <summary>Draws the cog popup menu for toggling a pair's permissions, emote policies, and unpair actions.</summary>
internal sealed class PairSettingsMenu(Settings config, PairList pairList, PairSounds pairSounds, Consents consents,
    AnimationSync animationSync, PairSettingsMenu.PolicySwitch emoteSwitch, PairSettingsMenu.PolicySwitch animSwitch) {
    internal delegate bool PolicySwitch(ref Settings.EmotePolicy value, float width);

    internal bool PairEmoteOverride(ref Settings.EmotePolicy? policy, float width) {
        ImGui.TextDisabled(policy.HasValue ? "Pair Emotes" : "Pair Emotes (default)");
        var value = policy ?? config.PairEmotes;
        var changed = emoteSwitch(ref value, width);
        if(changed) policy = value;
        var reset = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        if(ImGui.IsItemHovered()) PluginTip.Show("Pair Emotes", "Only applies to invitations from this player.",
            ("Set permission", "LMB"), ("Use default", "RMB"));
        if(!reset || !policy.HasValue) return changed;
        policy = null;
        return true;
    }

    internal bool AnimSyncOverride(string key, ref Settings.EmotePolicy? policy, float width) {
        ImGui.TextDisabled(policy.HasValue ? "Animation Sync" : "Animation Sync (default)");
        var value = policy ?? config.AnimSync;
        var changed = animSwitch(ref value, width);
        if(changed) policy = value;
        var reset = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        if(ImGui.IsItemHovered()) PluginTip.Show("Animation Sync", "Partner animations this player starts with you through Plappy." +
            (animationSync.AnimReadyFor(key) switch { true => "\nThey have Plappy.", false => "\nPlappy hasn't been detected for this player.", _ => string.Empty }),
            ("Set permission", "LMB"), ("Use default", "RMB"));
        if(!reset || !policy.HasValue) return changed;
        policy = null;
        return true;
    }

    internal bool Draw(string key, SyncPair? direct, out bool remove, string autoName = "", bool configured = false) {
        remove = false;
        if(Look.PairButton("settings", FontAwesomeIcon.Cog, ImGui.IsPopupOpen("##pairsettings") ? Look.Sky : null)) ImGui.OpenPopup("##pairsettings");
        if(ImGui.IsItemHovered()) PluginTip.Action("Open pair settings");
        if(!PluginTip.BeginPopup("##pairsettings")) return false;

        var pref = direct == null ? pairList.AutoPrefShown(key) : null;
        var choices = consents.ReadChoices(direct, pref);
        var height = ImGui.GetFrameHeight();
        var textOffset = height + ImGui.GetStyle().ItemInnerSpacing.X;
        const string resetLabel = "Reset to defaults";
        var width = textOffset + MathF.Max(ImGui.CalcTextSize("Disable Undress").X,
            ImGui.CalcTextSize(resetLabel).X) + ImGui.GetStyle().FramePadding.X;
        var removal = direct != null ? "Unpair Permanently" : configured ? "Forget Settings" : null;
        const string shortcut = "Ctrl + LMB";
        var padding = ImGui.GetStyle().FramePadding;
        var badgeWidth = PluginTip.BadgeWidth(shortcut, padding);
        if(removal != null)
            width = MathF.Max(width, textOffset + ImGui.CalcTextSize(removal).X + height + badgeWidth);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.34f, 0.34f, 0.34f, 0.85f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.43f, 0.43f, 0.43f, 1f));
        ImGui.TextDisabled("Allow without asking");
        var changed = Toggle("Hands", ref choices.Hands);
        changed |= Toggle("Leash", ref choices.Leash);
        changed |= Toggle("Carry", ref choices.Carry);
        changed |= Toggle("18+", ref choices.Lewd);
        changed |= Toggle("Kiss", ref choices.Kiss);
        changed |= Toggle("Undress", ref choices.Undress);
        changed |= Toggle("DPS", ref choices.Dps);
        ImGui.Separator();
        changed |= Toggle("Touch", ref choices.Touch);
        changed |= Toggle("Thrown items", ref choices.Throws);
        changed |= Toggle("18+ fluids", ref choices.Fluids);
        ImGui.Separator();
        changed |= PairEmoteOverride(ref choices.PairEmotes, width);
        changed |= AnimSyncOverride(key, ref choices.AnimSync, width);
        ImGui.Separator();
        var reset = Row("reset", FontAwesomeIcon.Undo, resetLabel);
        if(ImGui.IsItemHovered()) PluginTip.Action("Restore default permissions and sound");
        if(removal != null) {
            ImGui.Separator();
            var at = ImGui.GetCursorScreenPos();
            var clicked = Row("remove", FontAwesomeIcon.Trash, removal, danger: true);
            PluginTip.Badge(shortcut, at + new Vector2(width - badgeWidth, 0), padding, height, ImGui.GetIO().KeyCtrl);
            if(ImGui.IsItemHovered())
                PluginTip.Show(null, direct != null ? "You will need to exchange codes again."
                    : "Clear saved permissions, mute and pause for this auto-pair.", (removal, shortcut));
            if(clicked && ImGui.GetIO().KeyCtrl && ImGui.IsMouseReleased(ImGuiMouseButton.Left)) {
                remove = true;
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.PopStyleColor(2);
        PluginTip.EndPopup();

        if(reset) {
            choices = consents.ReadChoices(null, null);
            pairSounds.SetOverride(key, null);
            if(direct != null && pairSounds.DirectMuted) pairSounds.Stop(key);
        }
        if(!changed && !reset) return false;
        if(direct != null || pref != null || !reset) consents.SetPermissions(direct, key, autoName, choices);
        return true;

        bool Toggle(string name, ref bool enabled) {
            var clicked = Row(name, Look.PermissionIcon(name), (enabled ? "Disable " : "Enable ") + name, enabled);
            if(clicked) enabled = !enabled;
            ConsentTip(name);
            return clicked;
        }

        bool Row(string id, FontAwesomeIcon icon, string label, bool strike = false, bool danger = false) {
            var at = ImGui.GetCursorScreenPos();
            var clicked = ImGui.Selectable("##" + id, false, ImGuiSelectableFlags.DontClosePopups, new Vector2(width, height));
            var draw = ImGui.GetWindowDrawList();
            var color = danger ? new Vector4(1f, 0.32f, 0.32f, 1f) : ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
            var center = at + new Vector2(height / 2);
            Look.IconText(draw, center, icon, color, 0.85f);
            if(strike) {
                var slash = new Vector2(height * 0.33f, height * 0.29f);
                draw.AddLine(center - slash, center + slash, ImGui.GetColorU32(ImGuiCol.PopupBg), height * 0.17f);
                draw.AddLine(center - slash, center + slash, ImGui.GetColorU32(color), height * 0.08f);
            }
            draw.AddText(at + new Vector2(textOffset, (height - ImGui.GetTextLineHeight()) / 2),
                ImGui.GetColorU32(color), label);
            return clicked;
        }
    }
}
