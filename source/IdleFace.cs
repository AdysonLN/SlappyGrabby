using System;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// Idle face (main window: Character > Face): one of the DPS face styles worn all the time - out of a DPS, gently moving
// (the style's calm end, breathing, blinking). A DPS's own face takes over while one's going on, and it comes back after.
// Pairs near you see it on you; theirs show on them.
public sealed partial class Plugin {
    // (the list's order and icons; the ids are the face styles' own - ExpressionPreviews.cs. The 18+ ones only show to a
    // pair who has DPS on)
    private static readonly (int Id, FontAwesomeIcon Icon, bool Adult)[] IdleFaceChoices = {
        (1, FontAwesomeIcon.SmileBeam, false),
        (2, FontAwesomeIcon.GrinStars, false),
        (4, FontAwesomeIcon.SmileWink, false),
        (9, FontAwesomeIcon.Flushed, false),
        (12, FontAwesomeIcon.Moon, false),
        (8, FontAwesomeIcon.Tired, false),
        (14, FontAwesomeIcon.MehRollingEyes, true),
        (18, FontAwesomeIcon.GrinTongueSquint, true),
    };

    private static bool IdleFaceAdult(int id) {
        foreach(var c in IdleFaceChoices) if(c.Id == id) return c.Adult;
        return false;
    }

    internal Window idleFaceWindow = null!;

    /// <summary>The idle face this actor wears now, if any: yours, or a pair's as they sent it.</summary>
    private (int Style, float Strength, bool Tongue, bool Drool)? IdleFaceFor(nint actor) {
        if(!config.Enabled || actor == 0) return null;
        (int Style, float Strength, bool Tongue, bool Drool) face;
        if(SelfActor() is { } me && me.Address == actor) {
            if(SelfLalafell) return null;
            face = (mainConfig.IdleFace, mainConfig.IdleFaceStrength, mainConfig.IdleFaceTongue, mainConfig.IdleFaceDrool);
        } else if(RemoteFor(actor) is { IdleFace: { } theirs }) {
            face = theirs;
            if(IdleFaceAdult(face.Style) && !mainConfig.DpsOn) return null;   // (their 18+ face: only with your DPS on)
        } else return null;
        if(ReactiveStyle(face.Style) == null) return null;
        face.Strength = Math.Clamp(face.Strength, 0.05f, 1f);
        return face;
    }

    /// <summary>(Each frame, before the faces are worn) a face for everyone with an idle face who hasn't one going.</summary>
    private void IdleFaceMoods(double now) {
        if(!config.Enabled) return;
        if(SelfActor() is { } me) Want(me.Address);
        foreach(var remote in remotes.Values) Want(remote.Owner);

        void Want(nint actor) {
            if(actor == 0 || faceMoods.ContainsKey(actor) || faceMoods.Count > 32) return;
            if(!ObjectAlive(actor) || DrawnLalafell(actor) || IdleFaceFor(actor) == null) return;
            faceMoods[actor] = new FaceMood { Arousal = 0.15f, NextIdle = now + 6, NextBlink = now + 1 };
        }
    }

    // ---------------------------------------------------------------- sync

    private string IdleFaceState() {
        var s = mainConfig;
        if(SelfLalafell || ReactiveStyle(s.IdleFace) == null) return string.Empty;
        var state = FormattableString.Invariant($",\"idf\":[{s.IdleFace},{Math.Clamp(s.IdleFaceStrength, 0.05f, 1f):0.##},{(s.IdleFaceTongue ? 1 : 0)},{(s.IdleFaceDrool ? 1 : 0)}]");
        // (the drool's spots: the same ones the DPS face uses - sent here only when that doesn't send them already)
        if(s.IdleFaceDrool && !(s.DpsOn && s.FacesOn && s.FaceDrool))
            state += DroolRestState("fmlp", s.FaceLipRest) + DroolRestState("fmtp", s.FaceTongueRest);
        return state;
    }

    private static void ReceiveIdleFace(RemotePlayer remote, JsonElement d) {
        remote.IdleFace = null;
        if(!d.TryGetProperty("idf", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() < 2) return;
        if(!a[0].NumInt32(out var id) || !a[1].NumSingle(out var strength) || !float.IsFinite(strength)) return;
        if(ReactiveStyle(id) == null) return;
        var tongue = a.GetArrayLength() > 2 && a[2].NumInt32(out var t) && t == 1;
        var drool = a.GetArrayLength() > 3 && a[3].NumInt32(out var dr) && dr == 1;
        remote.IdleFace = (id, Math.Clamp(strength, 0.05f, 1f), tongue, drool);
        // (the drool's spots, when only the idle face sent them)
        if(drool && remote.FaceLipRest == default && remote.FaceTongueRest == default) {
            remote.FaceLipRest = ReadDroolRest(d, "fmlp");
            remote.FaceTongueRest = ReadDroolRest(d, "fmtp");
        }
    }

    // ---------------------------------------------------------------- the window

    private sealed class IdleFaceWindow : ZoomWindow {
        public IdleFaceWindow(Plugin plugin) : base(plugin, "Face###GrabbySlappyIdleFace", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
        }

        protected override void DrawBody() {
            var config = plugin.mainConfig;
            var changed = false;
            ImGui.TextColored(SettingsWindow.Soft, "Idle face");
            ImGui.TextColored(SettingsWindow.Muted, "Worn while you're not in a DPS. Pairs near you see it too.");
            ImGui.Separator();
            ImGui.Spacing();
            var column = ImGui.GetFontSize() * 10.5f;
            if(ImGui.BeginTable("##idlefaces", 2, ImGuiTableFlags.SizingFixedFit)) {
                ImGui.TableSetupColumn("a", ImGuiTableColumnFlags.WidthFixed, column);
                ImGui.TableSetupColumn("b", ImGuiTableColumnFlags.WidthFixed, column);
                ImGui.TableNextColumn();
                changed |= Choice(0, FontAwesomeIcon.Meh, "None", false);
                foreach(var (id, icon, adult) in IdleFaceChoices) {
                    if(ReactiveStyle(id) is not { } style) continue;
                    ImGui.TableNextColumn();
                    changed |= Choice(id, icon, style.Name, adult);
                }
                ImGui.EndTable();
            }
            ImGui.Spacing();
            ImGui.BeginDisabled(ReactiveStyle(config.IdleFace) == null);
            var percent = config.IdleFaceStrength * 100f;
            if(ImGui.SliderFloat("Strength##idlefacestrength", ref percent, 5f, 100f, "%.0f%%")) {
                config.IdleFaceStrength = Math.Clamp(percent / 100f, 0.05f, 1f);
                changed = true;
            }
            changed |= ImGui.Checkbox("Tongue out##idlefacetongue", ref config.IdleFaceTongue);
            ImGui.SameLine();
            changed |= ImGui.Checkbox("Drool##idlefacedrool", ref config.IdleFaceDrool);
            if(ImGui.IsItemHovered()) PluginTip.Text("Drips off your lips - off the tongue's tip with the tongue out.");
            if(config.IdleFaceDrool) {
                // (where it drips from: the same spots as the DPS face's drool)
                plugin.droolPickShown = plugin.renderFrame;
                changed |= plugin.DrawDroolPick(false);
                ImGui.SameLine();
                changed |= plugin.DrawDroolPick(true);
            }
            ImGui.EndDisabled();
            if(SelfLalafell) ImGui.TextColored(SettingsWindow.Muted, "Not on Lalafell.");
            if(changed) plugin.Save();

            bool Choice(int id, FontAwesomeIcon icon, string name, bool adult) {
                var picked = config.IdleFace == id;
                SharpFonts.PushIcon();
                ImGui.TextColored(picked ? SettingsWindow.Teal : SettingsWindow.Muted, icon.ToIconString());
                ImGui.PopFont();
                ImGui.SameLine();
                var clicked = ImGui.Selectable(name + (adult ? " (18+)" : string.Empty) + "##idleface" + id, picked);
                if(adult && ImGui.IsItemHovered()) PluginTip.Text("Pairs only see this one with their DPS on.");
                if(!clicked || picked) return false;
                config.IdleFace = id;
                return true;
            }
        }
    }
}
