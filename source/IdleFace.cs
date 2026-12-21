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
    private static float MouthStrength(float value) => float.IsFinite(value) ? Math.Clamp(value,0f,MaxIdleStrength) : .8f;

    private (int Style, float Strength, bool Tongue, bool Drool, float Mouth, SignExpression Sign)? IdleFaceFor(nint actor) {
        if(!config.Enabled || actor == 0) return null;
        (int Style, float Strength, bool Tongue, bool Drool, float Mouth) face;
        if(SelfActor() is { } me && me.Address == actor) {
            if(FaceCapturing) return null;   // (the game's own face being written down: FaceCapture.cs)
            face = (mainConfig.IdleFace, mainConfig.IdleFaceStrength, mainConfig.IdleFaceTongue, mainConfig.IdleFaceDrool,
                mainConfig.IdleFaceLinked ? ClampIdleStrength(mainConfig.IdleFaceStrength) : MouthStrength(mainConfig.IdleMouthStrength));
        } else if(RemoteFor(actor) is { } remote) {
            face = remote.IdleFace ?? default;
        } else if(IsActor(actor)) {
            face = default;
        } else return null;
        if(MatchingLook(actor) is var match && match > 0) return (match, 1f, false, false, default);
        var sign = SignFaceFor(actor);
        if(IdleLookFor(face.Style) == null)
            return sign.Weight > 0 ? (0, 1f, false, false, 1f, sign) : null;
        return (face.Style, ClampIdleStrength(face.Strength), face.Tongue, face.Drool, face.Mouth, sign);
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
        if(!s.Enabled || IdleLookFor(s.IdleFace) == null) return string.Empty;
        // Keep the original payload for linked expressions. Older clients ignore the optional sixth value.
        var mouth = s.IdleFaceLinked ? "" : FormattableString.Invariant($",{MouthStrength(s.IdleMouthStrength):0.##}");
        var state = FormattableString.Invariant($",\"idf\":[{s.IdleFace},{ClampIdleStrength(s.IdleFaceStrength):0.##},{(s.IdleFaceTongue ? 1 : 0)},{(s.IdleFaceDrool ? 1 : 0)},{Math.Clamp(s.IdleFaceTongueLift, -TongueLiftMost, TongueLiftMost):0.#}{mouth}]");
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
        var mouth = a.GetArrayLength() > 5 && a[5].NumSingle(out var blend) && float.IsFinite(blend)
            ? MouthStrength(blend) : ClampIdleStrength(strength);
        remote.IdleFace = (id, ClampIdleStrength(strength), tongue, drool, mouth);
        if(a.GetArrayLength() > 4 && a[4].NumSingle(out var tipped) && float.IsFinite(tipped)) remote.IdleTongueLift = Math.Clamp(tipped, -TongueLiftMost, TongueLiftMost);
        // (the drool's spots, when only the idle face sent them)
        if(drool && remote.FaceLipRest == default && remote.FaceTongueRest == default) {
            remote.FaceLipRest = ReadDroolRest(d, "fmlp");
            remote.FaceTongueRest = ReadDroolRest(d, "fmtp");
        }
    }

    // ---------------------------------------------------------------- the window

    private sealed class IdleFaceWindow : ZoomWindow {
        private float footerHeight;
        private float minHeight;
        public IdleFaceWindow(Plugin plugin) : base(plugin, "Face###GrabbySlappyIdleFace", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) {
            Size = new Vector2(420, 680);
            SizeCondition = ImGuiCond.FirstUseEver;
        }

        // (a column of the list: wide enough for the longest name)
        private static float IdleColumn() => MathF.Max(ImGui.GetFontSize() * 11.6f, ImGui.CalcTextSize("Holding Back Laughter").X + ImGui.GetFontSize() * 1.8f);

        public override void PreDraw() {
            ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
            var style = ImGui.GetStyle();
            var em = ImGui.GetFontSize();
            var width = MathF.Ceiling(2 * IdleColumn() + style.ScrollbarSize + 2 * (style.ItemSpacing.X + style.WindowPadding.X));
            var cap = ImGui.GetMainViewport().WorkSize.Y;
            ImGui.SetNextWindowSizeConstraints(new Vector2(width, MathF.Min(cap, MathF.Max(minHeight, 26 * em))), new Vector2(width, cap));
        }

        public override void PostDraw() => ImGui.PopStyleColor();

        protected override void DrawBody() {
            var config = plugin.mainConfig;
            if(!config.Enabled) { ImGui.TextDisabled("Enable Slappy to select an expression."); return; }
            var changed = false;
            var selected = IdleLookFor(config.IdleFace);
            var em = ImGui.GetFontSize();
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var column = IdleColumn();
            var width = column * 2 + ImGui.GetStyle().ScrollbarSize + gap * 2;
            var sign = plugin.characterSign;
            if(sign.Kind != Gesture.None)
                ExpressionNotice(width, "Sign active: " + GestureNames[(int)sign.Kind], SuggestiveSign(sign.Kind) && sign.Face
                    ? "This sign can override your expression.\nLower hands or turn off Face in Signs."
                    : "This sign leaves your expression alone.\nResetting Face keeps your hands raised.");
            PanelHeading(selected?.Style.Name ?? "No expression",FontAwesomeIcon.Smile,width);
            ImGui.TextDisabled("Visible to nearby pairs outside DPS.");
            changed |= UiToggle("Preserve Emotion",ref config.PreserveEmotion);
            if(ImGui.IsItemHovered()) PluginTip.Text("Restore this expression after switching Slappy back on, logging in or reloading. Applies across characters.");
            var listTop = ImGui.GetCursorPosY();
            var height = MathF.Max(3 * em, ImGui.GetContentRegionAvail().Y - (footerHeight > 0 ? footerHeight : 14 * em));
            if(ImGui.BeginChild("##idlelist", new Vector2(width, height), false)) {
                Grid("Expressions", 2);
                ImGui.Spacing();
                Grid("Everyday", 1);
                ImGui.Spacing();
                Grid("More expressions", 0);
            }
            ImGui.EndChild();
            var footerStart = ImGui.GetCursorPosY();

            void Grid(string label, int group) {
                PanelHeading(label, group == 1 ? FontAwesomeIcon.Sun : FontAwesomeIcon.TheaterMasks, ImGui.GetContentRegionAvail().X);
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
                        PluginTip.Show(look.Style.Name, id == 219 ? "A brief tongue peek with each smile." : group == 1 ? lips + "\nBased on a female Miqo'te pose." : lips, ("Select expression", "LMB"));
                    }
                }
                if(group == 2) {
                    ImGui.TableNextColumn();
                    changed |= Choice(0, FontAwesomeIcon.Meh, "None");
                }
                ImGui.EndTable();
            }
            PanelHeading("Expression blend",FontAwesomeIcon.SlidersH,width);
            ImGui.BeginDisabled(IdleLookFor(config.IdleFace) == null);
            if(UiToggle("Link eyes and mouth",ref config.IdleFaceLinked)) {
                if(!config.IdleFaceLinked) config.IdleMouthStrength = ClampIdleStrength(config.IdleFaceStrength);
                changed = true;
            }
            if(ImGui.IsItemHovered()) PluginTip.Text("Use one strength for the whole expression. Unlink to start the mouth at the current face strength.");
            Slider(config.IdleFaceLinked ? "Face" : "Upper face",ref config.IdleFaceStrength,MinIdleStrength,MaxIdleStrength,SettingsDefaults.IdleFaceStrength,true);
            if(!config.IdleFaceLinked) Slider("Mouth",ref config.IdleMouthStrength,0,MaxIdleStrength,SettingsDefaults.IdleMouthStrength,true);
            PanelHeading("Tongue and drool",FontAwesomeIcon.Tint,width);
            Slider("Tongue tilt",ref config.IdleFaceTongueLift,-TongueLiftMost,TongueLiftMost,0,false);
            changed |= UiToggle("Tongue out##idlefacetongue", ref config.IdleFaceTongue);
            if(ImGui.IsItemHovered()) PluginTip.Text("Opens the mouth even on closed-lip expressions.");
            ImGui.SameLine();
            ImGui.BeginDisabled(SelfLalafell);
            if(UiToggle("Drool##idlefacedrool", ref config.IdleFaceDrool)) {
                changed = true;
                if(!config.IdleFaceDrool) plugin.droolPick = null;
            }
            ImGui.EndDisabled();
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                PluginTip.Text(SelfLalafell ? "No drool on Lalafell." : "Drips from the lips or the tip of the extended tongue.");
            if(config.IdleFaceDrool && !SelfLalafell) {
                // (where it drips from: the same spots as the DPS face's drool)
                plugin.droolPickShown = plugin.renderFrame;
                changed |= plugin.DrawDroolPick(false);
                ImGui.SameLine();
                changed |= plugin.DrawDroolPick(true);
            }
            ImGui.EndDisabled();
            ImGui.Spacing();
            var half = (width-gap)/2;
            if(OptionsWindow.ToolButton("Reset adjustments",FontAwesomeIcon.Redo,half,PanelAccent,
                hint:"Restore blend, tongue and drool settings. Keep the selected face and shared anchor points.")) Reset(false);
            ImGui.SameLine();
            if(OptionsWindow.ToolButton("Restore defaults",FontAwesomeIcon.Undo,half,SettingsWindow.Coral,
                hint:"Clear the idle expression and restore its settings. Shared DPS anchor points are preserved.")) Reset(true);
            footerHeight = ImGui.GetCursorPosY() - footerStart;
            minHeight = listTop + 3 * em + footerHeight + ImGui.GetStyle().WindowPadding.Y;
            if(changed) plugin.Save();

            void Reset(bool clear) {
                if(clear) {
                    config.IdleFace = SettingsDefaults.IdleFace;
                    config.PreserveEmotion = false;
                }
                config.IdleFaceStrength = SettingsDefaults.IdleFaceStrength;
                config.IdleMouthStrength = SettingsDefaults.IdleMouthStrength;
                config.IdleFaceLinked = SettingsDefaults.IdleFaceLinked;
                config.IdleFaceTongueLift = SettingsDefaults.IdleFaceTongueLift;
                config.IdleFaceTongue = SettingsDefaults.IdleFaceTongue;
                config.IdleFaceDrool = SettingsDefaults.IdleFaceDrool;
                plugin.droolPick = null;
                changed = true;
            }

            void Slider(string title, ref float value, float min, float max, float initial, bool percent) {
                ImGui.PushID(title);
                var factor = percent ? 100f : 1f;
                var number = (float.IsFinite(value) ? Math.Clamp(value,min,max) : initial)*factor;
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(title);
                ImGui.SameLine(6.6f*em+ImGui.GetStyle().WindowPadding.X);
                ImGui.SetNextItemWidth(width-6.6f*em-ImGui.GetFrameHeight()-gap);
                if(ImGui.SliderFloat("##level",ref number,min*factor,max*factor,percent ? "%.0f%%" : "%+.0f°")) {
                    value = Math.Clamp(number/factor,min,max);
                }
                changed |= ImGui.IsItemDeactivatedAfterEdit();
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) {
                    value = initial;
                    changed = true;
                }
                if(ImGui.IsItemHovered()) PluginTip.Show(title, percent ? "Above 100% exaggerates the pose and may cause clipping." : "Tilt the extended tongue up or down.",
                    ("Adjust value", "LMB"), ("Reset to default", "RMB"));
                ImGui.SameLine();
                if(OptionsWindow.ToolButton("Reset",FontAwesomeIcon.Redo,ImGui.GetFrameHeight(),PanelAccent,true)) {
                    value = initial;
                    changed = true;
                }
                ImGui.PopID();
            }

            bool Choice(int id, FontAwesomeIcon icon, string name) {
                var picked = config.IdleFace == id;
                ImGui.PushID(id);
                var clicked = PanelChoice(name,column,picked,icon);
                ImGui.PopID();
                if(!clicked || picked) return false;
                if(config.IdleFace == 220) config.IdleFaceTongue = false;
                config.IdleFace = id;
                if(id == 220) config.IdleFaceTongue = true;
                if(id == 0) plugin.droolPick = null;
                return true;
            }
        }
    }
}
