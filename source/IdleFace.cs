using System;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// Idle face (main window: Character > Face). A DPS's own face takes over
// while one's going on. The idle expression returns after the fade.
// Pairs near you see it on you; theirs show on them. Lalafell too - it's a face, not a DPS (no drool on them: a liquid).
public sealed partial class Plugin {
    internal Window idleFaceWindow = null!;
    private const float MinIdleStrength = .05f, MaxIdleStrength = 5f;
    private static float ClampIdleStrength(float value) =>
        float.IsFinite(value) ? Math.Clamp(value, MinIdleStrength, MaxIdleStrength) : .8f;

    /// <summary>The idle face this actor wears now, if any: yours, or a pair's as they sent it.</summary>
    private (int Style, float Strength, bool Tongue, bool Drool, SignExpression Sign)? IdleFaceFor(nint actor) {
        if(!config.Enabled || actor == 0) return null;
        (int Style, float Strength, bool Tongue, bool Drool) face;
        if(SelfActor() is { } me && me.Address == actor) {
            if(FaceCapturing) return null;   // (the game's own face being written down: FaceCapture.cs)
            face = (mainConfig.IdleFace, mainConfig.IdleFaceStrength, mainConfig.IdleFaceTongue, mainConfig.IdleFaceDrool);
        } else if(RemoteFor(actor) is { } remote) {
            face = remote.IdleFace ?? default;
        } else if(IsActor(actor)) {
            face = default;
        } else return null;
        if(MatchingLook(actor) is var match && match > 0) return (match, 1f, false, false, default);
        var sign = SignFaceFor(actor);
        if(IdleLookFor(face.Style) == null)
            return sign.Weight > 0 ? (0, 1f, false, false, sign) : null;
        return (face.Style, ClampIdleStrength(face.Strength), face.Tongue, face.Drool, sign);
    }

    /// <summary>(Each frame, before the faces are worn) a face for everyone with an idle face who hasn't one going.</summary>
    private void IdleFaceMoods(double now) {
        if(!config.Enabled) return;
        if(SelfActor() is { } me) Want(me.Address);
        if(duoState?.Preview is { } preview && PreviewActorReady(preview.Actor)) Want(preview.Actor.Address);
        foreach(var remote in remotes.Values) Want(remote.Owner);

        void Want(nint actor) {
            if(actor == 0 || faceMoods.ContainsKey(actor) || faceMoods.Count > 32) return;
            if(!ObjectAlive(actor) || IdleFaceFor(actor) == null) return;
            faceMoods[actor] = new FaceMood { Arousal = 0.15f, NextIdle = now + 6, NextBlink = now + 1 };
        }
    }

    // ---------------------------------------------------------------- sync

    private string IdleFaceState() {
        var s = mainConfig;
        if(IdleLookFor(s.IdleFace) == null) return string.Empty;
        // (a fifth: the tongue tipped up / down, degrees - older ones read the first four)
        var state = FormattableString.Invariant($",\"idf\":[{s.IdleFace},{ClampIdleStrength(s.IdleFaceStrength):0.##},{(s.IdleFaceTongue ? 1 : 0)},{(s.IdleFaceDrool ? 1 : 0)},{Math.Clamp(s.IdleFaceTongueLift, -TongueLiftMost, TongueLiftMost):0.#}]");
        // (the drool's spots: the same ones the DPS face uses - sent here only when that doesn't send them already)
        if(s.IdleFaceDrool && !SelfLalafell && !(s.DpsOn && s.FacesOn && s.FaceDrool))
            state += DroolRestState("fmlp", s.FaceLipRest) + DroolRestState("fmtp", s.FaceTongueRest);
        return state;
    }

    private static void ReceiveIdleFace(RemotePlayer remote, JsonElement d) {
        remote.IdleFace = null;
        remote.IdleTongueLift = 0;
        if(!d.TryGetProperty("idf", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() < 2) return;
        if(!a[0].NumInt32(out var id) || !a[1].NumSingle(out var strength) || !float.IsFinite(strength)) return;
        if(IdleLookFor(id) == null) return;
        var tongue = a.GetArrayLength() > 2 && a[2].NumInt32(out var t) && t == 1;
        var drool = a.GetArrayLength() > 3 && a[3].NumInt32(out var dr) && dr == 1;
        remote.IdleFace = (id, ClampIdleStrength(strength), tongue, drool);
        if(a.GetArrayLength() > 4 && a[4].NumSingle(out var tipped) && float.IsFinite(tipped)) remote.IdleTongueLift = Math.Clamp(tipped, -TongueLiftMost, TongueLiftMost);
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
            var selected = IdleLookFor(config.IdleFace);
            ImGui.TextColored(SettingsWindow.Soft, "Idle face");
            ImGui.SameLine();
            ImGui.TextColored(SettingsWindow.Teal, selected?.Style.Name ?? "None");
            ImGui.TextColored(SettingsWindow.Muted, "Visible to nearby pairs outside DPS.");
            ImGui.Separator();
            ImGui.Spacing();
            var column = MathF.Max(ImGui.GetFontSize() * 10.5f,
                ImGui.CalcTextSize("Holding Back Laughter").X + ImGui.GetFontSize() * 1.8f);
            var height = MathF.Min(21 * ImGui.GetTextLineHeightWithSpacing(), ImGui.GetIO().DisplaySize.Y * .53f);
            if(ImGui.BeginChild("##idlelist", new Vector2(column * 2 + ImGui.GetStyle().ScrollbarSize + ImGui.GetStyle().ItemSpacing.X * 2, height), false)) {
                Grid("Expressions", 2);
                ImGui.Spacing();
                Grid("Everyday", 1);
                ImGui.Spacing();
                Grid("More expressions", 0);
            }
            ImGui.EndChild();

            void Grid(string label, int group) {
                ImGui.TextColored(SettingsWindow.Soft, label);
                if(!ImGui.BeginTable(label + "##idlefaces", 2, ImGuiTableFlags.SizingFixedFit)) return;
                ImGui.TableSetupColumn("a", ImGuiTableColumnFlags.WidthFixed, column);
                ImGui.TableSetupColumn("b", ImGuiTableColumnFlags.WidthFixed, column);
                foreach(var (id, look) in IdleLooks.Value) {
                    if(group != (id >= 200 ? 2 : id >= 100 || id == 4 ? 1 : 0)) continue;
                    ImGui.TableNextColumn();
                    changed |= Choice(id, look.Icon, look.Style.Name);
                    if(ImGui.IsItemHovered()) {
                        var lips = look.Lips switch {
                            IdleLipPose.Teeth => "Shows teeth with the jaw closed.",
                            IdleLipPose.Parted => "This expression parts the lips.",
                            _ => "Closed lips unless Tongue out is enabled."
                        };
                        PluginTip.Text(id == 219 ? "A brief tongue peek with each smile." : group == 1 ? lips + "\nBased on a female Miqo'te pose." : lips);
                    }
                }
                if(group == 2) {
                    ImGui.TableNextColumn();
                    changed |= Choice(0, FontAwesomeIcon.Meh, "None");
                }
                ImGui.EndTable();
            }
            ImGui.Spacing();
            ImGui.BeginDisabled(IdleLookFor(config.IdleFace) == null);
            var percent = ClampIdleStrength(config.IdleFaceStrength) * 100f;
            if(ImGui.SliderFloat("Strength##idlefacestrength", ref percent, MinIdleStrength * 100f, MaxIdleStrength * 100f, "%.0f%%")) {
                config.IdleFaceStrength = ClampIdleStrength(percent / 100f);
                changed = true;
            }
            if(ImGui.IsItemHovered()) PluginTip.Text("Above 100% exaggerates the expression and may cause clipping.");
            changed |= ImGui.SliderFloat("Tongue up / down##idlefacetonguelift", ref config.IdleFaceTongueLift, -TongueLiftMost, TongueLiftMost, "%+.0f\u00b0");
            changed |= ImGui.Checkbox("Tongue out##idlefacetongue", ref config.IdleFaceTongue);
            if(ImGui.IsItemHovered()) PluginTip.Text("Opens the mouth even on closed-lip expressions.");
            ImGui.SameLine();
            ImGui.BeginDisabled(SelfLalafell);
            changed |= ImGui.Checkbox("Drool##idlefacedrool", ref config.IdleFaceDrool);
            ImGui.EndDisabled();
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                PluginTip.Text(SelfLalafell ? "No drool on Lalafell." : "Drips off your lips - off the tongue's tip with the tongue out.");
            if(config.IdleFaceDrool && !SelfLalafell) {
                // (where it drips from: the same spots as the DPS face's drool)
                plugin.droolPickShown = plugin.renderFrame;
                changed |= plugin.DrawDroolPick(false);
                ImGui.SameLine();
                changed |= plugin.DrawDroolPick(true);
            }
            ImGui.EndDisabled();
            if(changed) plugin.Save();

            bool Choice(int id, FontAwesomeIcon icon, string name) {
                var picked = config.IdleFace == id;
                SharpFonts.PushIcon();
                ImGui.TextColored(picked ? SettingsWindow.Teal : SettingsWindow.Muted, icon.ToIconString());
                ImGui.PopFont();
                ImGui.SameLine();
                var clicked = ImGui.Selectable(name + "##idleface" + id, picked);
                if(!clicked || picked) return false;
                if(config.IdleFace == 220) config.IdleFaceTongue = false;
                config.IdleFace = id;
                if(id == 220) config.IdleFaceTongue = true;
                return true;
            }
        }
    }
}
