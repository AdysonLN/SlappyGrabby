using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal sealed class SettingsWindow : Window {
        private readonly Plugin plugin;

        public SettingsWindow(Plugin plugin) : base($"Slappy & Grabby {BuildVersion}###GrabbySlappy") {
            this.plugin = plugin;
            // (as wide as it's dragged - what fits shows more: round icons, then their names, then Together and Fun side by
            // side; as tall as what's in it. The text: Dalamud's own size - Ctrl + the wheel makes all of it bigger or smaller)
            Flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
            Size = new Vector2(680, 420);
            SizeCondition = ImGuiCond.FirstUseEver;
        }


        // (the colours it's drawn in: warm - coral, teal, amber on charcoal)
        internal static readonly Vector4 White = new(1f, 1f, 1f, 1f);
        internal static readonly Vector4 Coral = new(1f, 0.45f, 0.4f, 1f);
        internal static readonly Vector4 CoralLit = new(0.84f, 0.3f, 0.27f, 1f);
        internal static readonly Vector4 Teal = new(0.28f, 0.84f, 0.74f, 1f);
        internal static readonly Vector4 TealLit = new(0.12f, 0.56f, 0.49f, 1f);
        internal static readonly Vector4 Amber = new(1f, 0.72f, 0.3f, 1f);
        internal static readonly Vector4 AmberLit = new(0.82f, 0.5f, 0.12f, 1f);
        internal static readonly Vector4 Sky = new(0.45f, 0.72f, 1f, 1f);
        internal static readonly Vector4 Muted = new(0.66f, 0.62f, 0.6f, 1f);
        internal static readonly Vector4 Soft = new(0.93f, 0.9f, 0.87f, 1f);
        internal static readonly Vector4 Good = new(0.5f, 0.92f, 0.55f, 1f);
        internal static readonly Vector4 Wait = new(1f, 0.8f, 0.4f, 1f);
        // (the panels' and tiles' grounds: the Dalamud theme's own - its frames, its buttons)
        internal static Vector4 CardBg => Theme(ImGuiCol.FrameBg);
        internal static Vector4 TileBg => Theme(ImGuiCol.Button);
        internal static Vector4 TileHover => Theme(ImGuiCol.ButtonHovered);
        internal static Vector4 ChromeHover => ImGui.GetStyle().Colors[(int)ImGuiCol.TitleBgActive];
        internal static Vector4 ChromeActive => Vector4.Lerp(ChromeHover, White, 0.24f);
        private static Vector4 Theme(ImGuiCol which) => ImGui.ColorConvertU32ToFloat4(ImGui.GetColorU32(which));
        internal static readonly Vector4 Stop = new(0.78f, 0.14f, 0.16f, 1f);
        internal static readonly Vector4 StopHover = new(0.92f, 0.22f, 0.24f, 1f);

        private bool syncOpen;
        private Vector2 sizeLeast, sizeMost;   // (the window: its least and most width, as tall as what's in it - last frame's)
        private const float MinZoom = 0.7f, MaxZoom = 2.5f;
        private const string ZoomKey = "GrabbySlappy";   // (its entry in WindowZooms: the window's id, as the other windows' are)
        private float kept = -1f;      // (how big it's drawn - Ctrl + the wheel; -1: not read from the config yet)
        private double scaleNoticeUntil;
        private string scalePercent = string.Empty;
        private int keysDrawnFrame;  // (the frame the keybinds tab caught keys in - not caught twice)

        // (dragged wider or narrower: between all of it as icons and all of it side by side; never taller than what's in it)
        public override void PreDraw() {
            if(sizeMost.X > 0f) ImGui.SetNextWindowSizeConstraints(sizeLeast, sizeMost);
            foldHoveredBefore = foldHovered;
            foldHovered = null;
            var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, MathF.Max(1f, scale));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8f * scale);
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.65f, 0.65f, 0.65f, 0.38f));
            ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.ResizeGripHovered, ChromeHover);
            ImGui.PushStyleColor(ImGuiCol.ResizeGripActive, ChromeActive);
        }

        public override void PostDraw() {
            ImGui.PopStyleColor(4);
            ImGui.PopStyleVar(2);
        }

        // (a click on a card's bare part - its title, the space past its buttons - folds or unfolds it; dragged from there,
        // the window just moves)
        private string? foldPressed, foldHovered, foldHoveredBefore;

        /// <summary>A click (not a drag) on a card's bare part, the mouse inside it: true as it's let go.</summary>
        private bool FoldClick(string id, bool inside) {
            var over = inside && ImGui.IsWindowHovered() && !ImGui.IsAnyItemHovered();
            if(over) foldHovered = id;
            if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) foldPressed = id;
            if(foldPressed != id) return false;
            if(ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4 * Scale)) { foldPressed = null; return false; }
            if(!ImGui.IsMouseReleased(ImGuiMouseButton.Left)) return false;
            foldPressed = null;
            return over;
        }

        // (sync: folded away each time the window opens)
        public override void OnOpen() {
            syncOpen = false;
            // (the first time: the introduction over it)
            if(!plugin.config.IntroSeen) plugin.introWindow.IsOpen = true;
        }

        public override void Draw() {
            var config = plugin.config;
            var changed = false;
            var style = ImGui.GetStyle();
            if(!string.IsNullOrEmpty(plugin.hookProblem)) {
                ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), plugin.hookProblem);
                ImGui.Spacing();
            }
            // ---- the window: as wide as it's dragged - what fits shows more (round icons; their names too; then Together
            // and Fun side by side), as tall as what's in it. The text: Dalamud's own size - and Ctrl + the wheel on top, kept
            // (none kept yet: the size last picked for any window, as the other windows open)
            var left = ImGui.GetCursorPosX();
            var padding = style.WindowPadding;
            var size = ImGui.GetWindowSize();
            if(kept < 0) kept = Math.Clamp(config.WindowZooms.TryGetValue(ZoomKey, out var savedZoom) ? savedZoom : config.LastWindowZoom, MinZoom, MaxZoom);
            if(ZoomDrag.Wheel(ref kept, MinZoom, MaxZoom)) {
                config.WindowZooms[ZoomKey] = config.LastWindowZoom = kept;
                changed = true;
                scalePercent = $"{MathF.Round(kept * 100)}%";
                scaleNoticeUntil = ImGui.GetTime() + 1.4;
            }
            UiZoom = kept;
            ImGui.SetWindowFontScale(1f);
            using var zoomed = SharpFonts.Begin(kept);
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, style.FramePadding * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, style.ItemSpacing * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, style.ItemInnerSpacing * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, style.CellPadding * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.IndentSpacing, style.IndentSpacing * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.GrabMinSize, style.GrabMinSize * kept);
            var tiles = new (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] {
                ("hold", FontAwesomeIcon.HandHoldingHeart, "Hold Hands", plugin.AnyHandHeld(), plugin.HoldCommand, "Your target's hand taken (within 5 m) - their hand again: let go. Nobody targeted: let go of everyone.  (/slappy hold)"),
                ("carry", FontAwesomeIcon.PeopleCarry, "Carry", plugin.carries.Count > 0, () => plugin.CarryCommand(), "Pick up your target (stand right by them) - a pair, who's asked first, or an NPC. Up to four at once.\nOn someone you carry: puts them down. Nobody targeted: the list of who you carry.  (/slappy carry)"),
                ("kiss", FontAwesomeIcon.Kiss, "Kiss Target", plugin.kissTimedOn != 0, plugin.KissTargetCommand, "A short kiss on your target, right by you - a pair is asked first, unless they always allow you.  (/slappy kiss target)"),
                ("hug", FontAwesomeIcon.Heart, "Hug", plugin.hugOn != 0, plugin.HugCommand, "Your arms round your target, from wherever you stand by them - again: let go.  (/slappy hug)"),
                ("leash", FontAwesomeIcon.Link, "Leash", plugin.leashLines.Count > 0 || plugin.leashCarry, () => plugin.LeashCommand(null), "Pick a leash and take it in your hands, then hold Ctrl or Alt and click someone close to clip it on.  (/slappy leash)"),
            };
            var fun = new (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] {
                ("fight", FontAwesomeIcon.FistRaised, "Fight", plugin.fightOn, () => plugin.FightCommand(string.Empty), "A fight with your target - or the fight's menu.  (/slappy fight)"),
                ("phone", FontAwesomeIcon.MobileAlt, "Phone", plugin.phoneUp, plugin.PhoneCommand, "A phone in your hand - selfies, the back camera, or watch yourself hold it. Very unfinished!  (/slappy phone)"),
                ("dangle", FontAwesomeIcon.Feather, "Dangle", (config.DangleParts & LooseAll) != 0, plugin.dangleWindow.Toggle, "Which of your limbs hang loose.  (/slappy dangle)"),
                ("balloon", BalloonIcon, "Balloon", plugin.leashLines.Exists(l => l.Balloon), plugin.BalloonButton, "Your target on a string, floating above your hand like a balloon - an NPC or a pair. Nobody targeted: the Balloons window.  (/slappy balloon)"),
            };
            var togetherWide = TileRowWidth("TOGETHER", tiles, true);
            var funWide = TileRowWidth("FUN", fun, true);
            var header = 56 * Scale + (plugin.IsDev() ? 4 : 3) * 30 * Scale + 70 * Scale + 30 * Scale;
            var least = MathF.Max(MathF.Max(header, DpsRowWidth(false)), MathF.Max(MathF.Max(TileRowWidth("TOGETHER", tiles, false), TileRowWidth("FUN", fun, false)), 330 * Scale));
            var namesWide = MathF.Max(MathF.Max(togetherWide, funWide), MathF.Max(DpsRowWidth(true), least));
            var sideWide = MathF.Max(togetherWide + BlockGap + funWide, namesWide);
            var layout = Math.Clamp(size.X - padding.X * 2, least, sideWide);
            // (2: Together and Fun side by side, with names; 1: names; 0: round icons - names on hover)
            var tier = layout >= sideWide - 1f ? 2 : layout >= namesWide - 1f ? 1 : 0;
            var roomy = tier > 0;
            plugin.layoutLeft = left;
            // (a key being set from a button's right-click: caught here, the keybinds tab not open)
            if(plugin.CapturingKey != 0 && ImGui.GetFrameCount() != keysDrawnFrame) { plugin.CaptureGuardTick(); CaptureKey(config); }

            // ---- the header: the on / off switch; the round buttons and the links at the right
            changed |= CompactHeader(layout);

            // (the plugin off: everything below greyed out)
            ImGui.BeginDisabled(!config.Enabled);
            // ---- right now: what's going on with you - and STOP ALL beside it
            {
                var stopWidth = (!roomy ? 34 : 150) * Scale;
                BeginCard(Coral);
                var cardStartY = ImGui.GetCursorPosY();
                CardTitle("Right now", Coral);
                nowRight = CardInsetLeft + layout - CardInset * 2 - stopWidth - 12 * Scale;
                var anything = false;
                anything |= NowHands();
                // (each with its x: that one over)
                if(plugin.KissingNow(out var kissed)) { if(NowRow(FontAwesomeIcon.Kiss, "Kiss", plugin.NameOf(kissed), null, "kissnow")) plugin.EndKissFromUi(); anything = true; }
                if(plugin.hugOn != 0) { if(NowRow(FontAwesomeIcon.Heart, "Hug", plugin.NameOf(plugin.hugOn), null, "hugnow")) plugin.HugRelease(); anything = true; }
                foreach(var c in plugin.carries.ToArray()) { if(NowRow(FontAwesomeIcon.PeopleCarry, "Carrying", c.Name.Length > 0 ? c.Name : plugin.NameOf(c.Target), null, $"carry{c.Target:X}")) plugin.CarryStopOne(c, string.Empty); anything = true; }
                foreach(var l in plugin.leashLines.ToArray()) { if(NowRow(FontAwesomeIcon.Link, "Leash", $"on {plugin.NameOf(l.Actor)}", null, $"leash{l.Actor:X}{l.Slot}")) plugin.UnclipLeash(l.Actor); anything = true; }
                if(plugin.leashLines.Count == 0 && plugin.leashCarry) { if(NowRow(FontAwesomeIcon.Link, "Leash", "in your hands", null, "leashcarry")) { plugin.HideMyLeashNow(); plugin.leashCarry = false; } anything = true; }
                if(plugin.fightOn) { if(NowRow(FontAwesomeIcon.FistRaised, "Fight", "you're in one", null, "fightnow")) plugin.FightCommand("leave"); anything = true; }
                if(plugin.phoneUp) { if(NowRow(FontAwesomeIcon.MobileAlt, "Phone", "in your hand", null, "phonenow")) plugin.PutPhoneAway(); anything = true; }
                if((config.DangleParts & LooseAll) != 0) { if(NowRow(FontAwesomeIcon.Feather, "Dangle", "your limbs hang loose", null, "danglenow")) { config.DangleParts = 0; changed = true; } anything = true; }
                if(!anything) {
                    ImGui.TextColored(Muted, "Nothing going on.");
                    ImGui.PushTextWrapPos(nowRight);
                    ImGui.TextColored(Muted, "Target someone and pick something below.");
                    ImGui.PopTextWrapPos();
                }
                // (STOP ALL: at the card's right, as tall as what's beside it - at least a good big button; the card as tall
                // in both layouts)
                var rowsEnd = ImGui.GetCursorPosY();
                var height = MathF.Max(rowsEnd - cardStartY - style.ItemSpacing.Y, 64 * Scale);
                ImGui.SetCursorPos(new Vector2(CardInsetLeft + layout - CardInset * 2 - stopWidth, cardStartY));
                if(!roomy ? StopCircle(CardInsetLeft + layout - CardInset * 2, cardStartY, stopWidth) : StopButton(new Vector2(stopWidth, height))) StopAll();
                if(!roomy) Tip("STOP ALL");
                else Tip("Everything stops: every hand lets go, your leashes come back into your hands, you put down whoever you carry, all DPS ends,\nthe phone goes away, your limbs stop dangling, you leave a fight, nobody walks with you - and you slip off a pair's leash.\nSame as the let go of all key and /slappy stop.");
                ImGui.SetCursorPosY(MathF.Max(rowsEnd, cardStartY + height + style.ItemSpacing.Y));
                EndCard(layout);
            }

            // ---- together | fun: their buttons in a row each - lit while they're going
            if(tier == 2) {
                var top = ImGui.GetCursorScreenPos();
                var share = MathF.Round((layout - BlockGap) * togetherWide / (togetherWide + funWide));
                TileRow("together", "TOGETHER", Coral, CoralLit, tiles, share, true);
                ImGui.SetCursorScreenPos(top + new Vector2(share + BlockGap, 0));
                TileRow("fun", "FUN", Teal, TealLit, fun, layout - BlockGap - share, true);
                ImGui.SetCursorScreenPos(new Vector2(top.X, top.Y + RowHeight + BlockGap));
            } else {
                TileRow("together", "TOGETHER", Coral, CoralLit, tiles, layout, roomy);
                TileRow("fun", "FUN", Teal, TealLit, fun, layout, roomy);
            }

            // ---- DPS: yours into their spot (top) or theirs into yours (bot) - the DPS window's button at the right
            changed |= DpsRow(layout, roomy);

            // ---- sync: folded away - its own card, its state at the right
            {
                var summary = !config.SyncEnabled ? "off" : plugin.sync?.Status == "Connected" ? "connected" : "connecting";
                // (its row the same folded or not - how many pairs near you, connected and how many online, in green; unfolded:
                // the settings under it)
                CompactSync(layout);
                if(syncOpen) {
                    BeginCard(Sky);
                    // (in one column as wide as the card's inside: the drop-downs and fields that run to the edge stop at the
                    // card's edge, not the window's)
                    ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(style.CellPadding.X, 0));
                    var fitted = ImGui.BeginTable("##synccard", 1, ImGuiTableFlags.None, new Vector2(layout - CardInset * 2, 0));
                    ImGui.PopStyleVar();
                    if(fitted) {
                        ImGui.TableNextColumn();
                        changed |= plugin.DrawSyncSettings();
                        ImGui.EndTable();
                    }
                    EndCard(layout);
                }
            }

            ImGui.EndDisabled();
            if(changed) plugin.Save();
            // (the window just big enough: as wide as the layout, as tall as what's in it - and while it's dragged, no
            // narrower than all of it as icons, no wider than all of it side by side. Taller than the screen: as tall as
            // the screen, the wheel scrolls it - not while Ctrl's held, then the wheel only zooms)
            var view = ImGui.GetMainViewport();
            var tall = ImGui.GetCursorPosY() + padding.Y;
            Flags = tall > view.Size.Y && !ImGui.GetIO().KeyCtrl ? Flags & ~ImGuiWindowFlags.NoScrollWithMouse : Flags | ImGuiWindowFlags.NoScrollWithMouse;
            var wanted = new Vector2(MathF.Round(layout + padding.X * 2), MathF.Round(MathF.Min(tall, view.Size.Y)));
            sizeLeast = new Vector2(MathF.Ceiling(least + padding.X * 2), wanted.Y);
            sizeMost = new Vector2(MathF.Ceiling(sideWide + padding.X * 2), wanted.Y);
            if(MathF.Abs(size.X - wanted.X) > 1f || MathF.Abs(size.Y - wanted.Y) > 1f) {
                // (only a side that's really off - the width as it was dragged, else it creeps a pixel each time)
                ImGui.SetWindowSize(new Vector2(MathF.Abs(size.X - wanted.X) > 1f ? wanted.X : size.X, wanted.Y));
                // (made wider - Dalamud's text made bigger, say - on the screen before: moved left just enough to stay on it)
                var at = ImGui.GetWindowPos();
                var right = view.Pos.X + view.Size.X;
                if(wanted.X > size.X + 1f && at.X + size.X <= right + 1f && at.X + wanted.X > right)
                    ImGui.SetWindowPos(new Vector2(MathF.Max(view.Pos.X, right - wanted.X), at.Y));
            }
            ImGui.PopStyleVar(6);
            UiZoom = 1f;
            DrawScaleNotice();
        }

        private void DrawScaleNotice() {
            var remaining = scaleNoticeUntil - ImGui.GetTime();
            if(remaining <= 0) return;
            const string title = "Plugin Interface Scale";
            var alpha = MathF.Min(1f, (float)remaining / 0.25f);
            var pos = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            var center = pos + size / 2;
            var font = ImGui.GetFontSize();
            // Keep the notice readable even when the window itself is zoomed out.
            var unit = MathF.Min(20 * UiScale, MathF.Min(size.X / 14, size.Y / 6));
            var titleScale = unit / font;
            var numberScale = titleScale * 2.2f;
            var width = MathF.Max(ImGui.CalcTextSize(title).X * titleScale, ImGui.CalcTextSize(scalePercent).X * numberScale);
            var half = new Vector2(width / 2 + unit, 2.25f * unit);
            var draw = ImGui.GetForegroundDrawList(ImGui.GetWindowViewport());
            draw.PushClipRect(pos, pos + size, true);
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.5f * alpha)), ImGui.GetStyle().WindowRounding);
            draw.AddRectFilled(center - half, center + half, ImGui.GetColorU32(new Vector4(0.06f, 0.07f, 0.09f, 0.91f * alpha)), unit * 0.55f);
            BigText(draw, center - new Vector2(ImGui.CalcTextSize(title).X * titleScale / 2, 1.7f * unit),
                title, new Vector4(1, 1, 1, alpha), titleScale);
            BigText(draw, center - new Vector2(ImGui.CalcTextSize(scalePercent).X * numberScale / 2, 0.45f * unit),
                scalePercent, new Vector4(Teal.X, Teal.Y, Teal.Z, alpha), numberScale);
            draw.PopClipRect();
        }

        /// <summary>STOP ALL: everything lets go - DPS, the phone, dangling limbs (the penis's too - the dynamic penis has
        /// it now), a fight too.</summary>
        private void StopAll() {
            plugin.LetGoOfEverything("settings button");
            if(plugin.phoneUp) plugin.PutPhoneAway();
            // (the limbs stop hanging loose - all of them)
            if((plugin.config.DangleParts & LooseAll) != 0 && !plugin.config.PermaDangle) { plugin.config.DangleParts = 0; plugin.Save(); }
            if(plugin.fightOn) plugin.FightCommand("leave");
            Say("[Slappy & Grabby] stopped everything.");
        }

        // ---------------------------------------------------------------- the rows: small buttons

        private static readonly (int Which, string Letter, string Name)[] CompactSpots = { (0, "P", "Pussy"), (1, "A", "Anus"), (2, "O", "Oral"), (DpsTits, "T", "Titjob"), (DpsLeftHand, "L", "Left hand"), (DpsRightHand, "R", "Right hand") };

        /// <summary>The plugin's on / off switch (its version on hover) - in the header, big window and small.</summary>
        private bool OnOffSwitch(Vector2 switchAt) {
            var config = plugin.config;
            var changed = false;
            var draw = ImGui.GetWindowDrawList();
            var switchSize = new Vector2(44 * Scale, 20 * Scale);
            ImGui.SetCursorScreenPos(switchAt);
            if(ImGui.InvisibleButton("##compacton", switchSize)) { config.Enabled = !config.Enabled; changed = true; }
            Tip($"The whole plugin on or off.  (version {BuildVersion})");
            var on = config.Enabled;
            draw.AddRectFilled(switchAt, switchAt + switchSize, ImGui.GetColorU32(on ? new Vector4(0.2f, 0.7f, 0.3f, 1f) : TileBg), switchSize.Y / 2);
            var knob = switchSize.Y / 2 - 2 * Scale;
            draw.AddCircleFilled(switchAt + new Vector2(on ? switchSize.X - switchSize.Y / 2 : switchSize.Y / 2, switchSize.Y / 2), knob, ImGui.GetColorU32(White), 20);
            var word = on ? "ON" : "OFF";
            var wordSize = ImGui.CalcTextSize(word) * 0.75f;
            draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 0.75f, switchAt + new Vector2(on ? 7 * Scale : switchSize.X - wordSize.X - 7 * Scale, (switchSize.Y - wordSize.Y) / 2), ImGui.GetColorU32(White), word);
            return changed;
        }

        /// <summary>The header, both layouts: the name, the plugin's on/off switch, the round buttons, Discord over Ko-Fi.</summary>
        private bool CompactHeader(float layout) {
            var config = plugin.config;
            var changed = false;
            var draw = ImGui.GetWindowDrawList();
            var top = ImGui.GetCursorScreenPos();
            var height = 28 * Scale;
            // (on / off: the whole plugin - at the left, its name's in the title bar already)
            changed |= OnOffSwitch(top + new Vector2(2 * Scale, (height - 20 * Scale) / 2));
            // (the round buttons and the split link at the right)
            var round = 24 * Scale;
            var linkWidth = MathF.Max(ImGui.CalcTextSize("Discord").X, ImGui.CalcTextSize("Ko-Fi").X) + 22 * Scale;
            var count = plugin.IsDev() ? 4 : 3;
            ImGui.SetCursorScreenPos(new Vector2(top.X + layout - linkWidth - count * (round + 5 * Scale), top.Y + (height - round) / 2));
            if(plugin.IsDev()) {
                if(RoundIcon("dev", FontAwesomeIcon.Wrench, round)) plugin.devWindow.Toggle();
                if(ImGui.IsItemHovered()) PluginTip.Action("Dev tools");
                ImGui.SameLine(0, 5 * Scale);
            }
            if(RoundIcon("stats", FontAwesomeIcon.ChartBar, round)) plugin.statsWindow.Toggle();
            if(ImGui.IsItemHovered()) PluginTip.Action("Your stats");
            ImGui.SameLine(0, 5 * Scale);
            if(RoundIcon("keys", FontAwesomeIcon.Keyboard, round)) plugin.optionsWindow.ShowKeys();
            if(ImGui.IsItemHovered()) PluginTip.Action("Keybinds");
            ImGui.SameLine(0, 5 * Scale);
            if(RoundIcon("settings", FontAwesomeIcon.Cog, round)) plugin.optionsWindow.Toggle();
            if(ImGui.IsItemHovered()) PluginTip.Action("Settings");
            // (Discord over Ko-Fi, split across)
            ImGui.SetCursorScreenPos(new Vector2(top.X + layout - linkWidth, top.Y));
            SplitLinks(linkWidth, height, 0.72f);
            var lineY = top.Y + height + 6 * Scale;
            draw.AddRectFilledMultiColor(new Vector2(top.X, lineY), new Vector2(top.X + layout, lineY + 2 * Scale),
                ImGui.GetColorU32(Coral), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Coral));
            ImGui.SetCursorScreenPos(new Vector2(top.X, lineY + BlockGap));
            return changed;
        }

        /// <summary>A row's card: its colour, its icon and its title. Returns where its buttons start and how tall it is.</summary>
        private static (Vector2 Start, float Height) RowBegin(string title, FontAwesomeIcon? icon, Vector4 accent, float width) {
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetCursorScreenPos();
            var height = RowHeight;
            draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(CardBg), 10 * Scale);
            draw.AddRectFilled(at, at + new Vector2(3 * Scale, height), ImGui.GetColorU32(accent), 10 * Scale, ImDrawFlags.RoundCornersLeft);
            var x = CardInset;
            if(icon is { } i) { IconText(draw, at + new Vector2(x + 7 * Scale, height / 2), i, accent, 0.9f); x += 20 * Scale; }
            var size = ImGui.GetFontSize() * 1.05f;
            BigText(draw, at + new Vector2(x, (height - size) / 2), title, accent, 1.05f);
            return (at + new Vector2(RowLead(title, icon != null), 0), height);
        }

        // (where a row's buttons start: past its icon and its title)
        private static float RowLead(string title, bool icon) => CardInset + (icon ? 20 * Scale : 0f) + ImGui.CalcTextSize(title).X * 1.05f + 12 * Scale;

        /// <summary>The sync row: a row's card - the chevron at the right unfolds it. Returns where its buttons start and how
        /// tall it is.</summary>
        private (Vector2 Start, float Height) CompactRowBegin(string id, string title, FontAwesomeIcon? icon, Vector4 accent, ref bool open, float width, ref bool changed) {
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetCursorScreenPos();
            var (start, height) = RowBegin(title, icon, accent, width);
            // (the chevron: unfolds it)
            var chevron = 28 * Scale;
            ImGui.SetCursorScreenPos(at + new Vector2(width - chevron - 6 * Scale, (height - chevron) / 2));
            // (unfolded already - the sync row stays as its own header: the chevron folds it again)
            var wasOpen = open;
            if(ImGui.InvisibleButton("##unfold" + id, new Vector2(chevron, chevron))) { open = !wasOpen; changed = true; }
            IconText(draw, ImGui.GetItemRectMin() + new Vector2(chevron / 2, chevron / 2), wasOpen ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown, ImGui.IsItemHovered() || foldHoveredBefore == "row" + id ? Soft : Muted, 0.8f);
            return (start, height);
        }

        /// <summary>A compact row's end: a click on its bare part (not between its buttons) unfolds or folds it.</summary>
        private void CompactRowEnd(string id, Vector2 rowAt, float width, float height, ref bool open, ref bool changed, float buttonsFrom = 0, float buttonsTo = 0) {
            var x = ImGui.GetMousePos().X;
            var pad = 4 * Scale;
            var bare = ImGui.IsMouseHoveringRect(rowAt, rowAt + new Vector2(width, height)) && (buttonsTo <= buttonsFrom || x < buttonsFrom - pad || x > buttonsTo + pad);
            if(FoldClick("row" + id, bare)) { open = !open; changed = true; }
            ImGui.SetCursorScreenPos(new Vector2(rowAt.X, rowAt.Y + height + BlockGap));
        }

        /// <summary>A small round button: an icon (or a letter) - lit while going.</summary>
        private static bool RoundTile(string id, FontAwesomeIcon? icon, string? letter, float size, bool lit, Vector4 accent, Vector4 litColour) {
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##rtile" + id, new Vector2(size, size));
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            var bg = lit ? (hovered ? litColour * new Vector4(1.15f, 1.15f, 1.15f, 1f) : litColour) : hovered ? TileHover : TileBg;
            draw.AddCircleFilled(at + new Vector2(size / 2, size / 2), size / 2, ImGui.GetColorU32(bg), 24);
            if(icon is { } i) IconText(draw, at + new Vector2(size / 2, size / 2), i, lit ? White : accent, 0.95f);
            else if(letter != null) {
                var text = ImGui.CalcTextSize(letter) * 1.05f;
                BigText(draw, at + (new Vector2(size, size) - text) / 2, letter, lit ? White : Soft, 1.05f);
            }
            return pressed;
        }

        /// <summary>One round button split down the middle - two buttons, a letter each (L | R). Which half was clicked out
        /// (-1 none); which half's hovered too, for its tip.</summary>
        private static int SplitRoundTile(string id, string left, string right, float size, bool litLeft, bool litRight, Vector4 litColour, out int hovered) {
            var at = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            var centre = at + new Vector2(size / 2, size / 2);
            var clicked = -1;
            hovered = -1;
            for(var side = 0; side < 2; side++) {
                ImGui.SetCursorScreenPos(at + new Vector2(side * size / 2, 0));
                if(ImGui.InvisibleButton($"##rsplit{id}{side}", new Vector2(size / 2, size))) clicked = side;
                var over = ImGui.IsItemHovered();
                if(over) hovered = side;
                var lit = side == 0 ? litLeft : litRight;
                var bg = lit ? (over ? litColour * new Vector4(1.15f, 1.15f, 1.15f, 1f) : litColour) : over ? TileHover : TileBg;
                // (its half of the circle)
                var from = side == 0 ? MathF.PI / 2 : -MathF.PI / 2;
                draw.PathLineTo(centre);
                draw.PathArcTo(centre, size / 2, from, from + MathF.PI, 16);
                draw.PathFillConvex(ImGui.GetColorU32(bg));
                var letter = side == 0 ? left : right;
                var text = ImGui.CalcTextSize(letter) * 0.95f;
                BigText(draw, centre + new Vector2((side == 0 ? -1 : 1) * size / 4.2f, 0) - text / 2, letter, lit ? White : Soft, 0.95f);
            }
            draw.AddLine(centre - new Vector2(0, size / 2 - 3 * Scale), centre + new Vector2(0, size / 2 - 3 * Scale), ImGui.GetColorU32(new Vector4(0, 0, 0, 0.35f)), 1.5f * Scale);
            ImGui.SetCursorScreenPos(at + new Vector2(size, 0));
            ImGui.Dummy(Vector2.Zero);
            return clicked;
        }

        /// <summary>The heart's button: its buttons out (Cum, Clean up) - or away again. Lit while it's out.</summary>
        private bool HeartRound(string id, float size) {
            var lit = plugin.heartForced;
            var pressed = RoundTile("heart" + id, FontAwesomeIcon.Heart, null, size, lit, DpsPink, DpsPinkLit);
            Tip(lit ? "The heart: away again (/slappy climax)" : "The heart, with its buttons - Cum, Clean up (/slappy climax)");
            if(pressed) plugin.HeartToggle();
            return pressed;
        }

        /// <summary>A wide tile split down the middle - two buttons, words each (Left | Right). Which half was clicked out.</summary>
        private static int SplitTextTile(string id, string left, string right, float width, float height, bool litLeft, bool litRight, Vector4 litColour) {
            var at = ImGui.GetCursorScreenPos();
            var clicked = -1;
            var half = (width - 2 * Scale) / 2;
            ImGui.SetCursorScreenPos(at);
            if(TextTile(id + "l", left, half, height, litLeft, litColour)) clicked = 0;
            ImGui.SetCursorScreenPos(at + new Vector2(half + 2 * Scale, 0));
            if(TextTile(id + "r", right, half, height, litRight, litColour)) clicked = 1;
            return clicked;
        }

        /// <summary>Together / Fun: its buttons in a row - round icons, their names on hover; with room, the icons with their
        /// names.</summary>
        private void TileRow(string id, string title, Vector4 accent, Vector4 lit, (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] tiles, float width, bool names) {
            var rowAt = ImGui.GetCursorScreenPos();
            var (start, height) = RowBegin(title, null, accent, width);
            var round = 30 * Scale;
            var x = 0f;
            foreach(var t in tiles) {
                var w = RowButtonWidth(t.Label, names);
                ImGui.SetCursorScreenPos(start + new Vector2(x, (height - round) / 2));
                if(names ? NameTile(id + t.Id, t.Icon, t.Label, w, round, t.Lit, accent, lit) : RoundTile(id + t.Id, t.Icon, null, round, t.Lit, accent, lit)) t.Do();
                if(ImGui.IsItemHovered()) PluginTip.Show(null, t.Tip, (t.Label, "LMB"), (TileKey(t.Id) == 0 ? "Command" : "Keybind and command", "RMB"));
                BindPopup(t.Id, t.Label, TileKey(t.Id), TileCommand(t.Id));
                x += w + 6 * Scale;
            }
            ImGui.SetCursorScreenPos(new Vector2(rowAt.X, rowAt.Y + height + BlockGap));
        }

        // (a Together / Fun row's width as it comes: its title, its buttons and their gaps, the inset at the right)
        private static float TileRowWidth(string title, (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] tiles, bool names) {
            var width = RowLead(title, false) - 6 * Scale + CardInset;
            foreach(var t in tiles) width += RowButtonWidth(t.Label, names) + 6 * Scale;
            return width;
        }

        // (a row's button: a round icon - or the icon and its name)
        private static float RowButtonWidth(string label, bool names) => names ? ImGui.CalcTextSize(label).X * 1.05f + 40 * Scale : 30 * Scale;

        /// <summary>A row's button with room: its icon and its name - lit while going.</summary>
        private static bool NameTile(string id, FontAwesomeIcon icon, string label, float width, float height, bool lit, Vector4 accent, Vector4 litColour) {
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##ntile" + id, new Vector2(width, height));
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            var bg = lit ? (hovered ? litColour * new Vector4(1.15f, 1.15f, 1.15f, 1f) : litColour) : hovered ? TileHover : TileBg;
            if(ImGui.IsItemActive()) bg *= new Vector4(0.85f, 0.85f, 0.85f, 1f);
            draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(bg), height / 2);
            IconText(draw, at + new Vector2(height / 2 + 1 * Scale, height / 2), icon, lit ? White : accent, 0.95f);
            var size = ImGui.CalcTextSize(label) * 1.05f;
            BigText(draw, at + new Vector2(height, (height - size.Y) / 2), label, lit ? White : Soft, 1.05f);
            return pressed;
        }

        // (the DPS row's spots, left to right - the hands one button, split)
        private static readonly int[] DpsRowSpots = { 0, 1, 2, DpsTits, DpsLeftHand };
        private static float DpsFlipWidth => ImGui.CalcTextSize("TOP").X * 1.05f + 26 * Scale;
        private static float DpsWordWidth(string word) => ImGui.CalcTextSize(word).X * 1.15f + 20 * Scale;
        // (a spot's button: a round letter - or, with room, its word; the hands both words, split)
        private static float DpsSpotWidth(int which, bool names) =>
            !names ? 30 * Scale : which == DpsLeftHand ? MathF.Max(DpsWordWidth("L Hand"), DpsWordWidth("R Hand")) * 2 + 2 * Scale : DpsWordWidth(DpsShortSpots[which]);

        // (the DPS row's width as it comes: its title, the heart, TOP / BOT, the spots, the DPS window's button)
        private static float DpsRowWidth(bool names) {
            var width = RowLead("DPS (18+)", true) + 30 * Scale + 8 * Scale + DpsFlipWidth + 14 * Scale;
            foreach(var which in DpsRowSpots) width += DpsSpotWidth(which, names) + 6 * Scale;
            return width + 2 * Scale + 28 * Scale + 6 * Scale;
        }

        /// <summary>DPS: the heart, TOP / BOT (a click flips it), a button for each spot - P A O L|R, or with room their
        /// words - and the DPS window's button at the right.</summary>
        private bool DpsRow(float width, bool names) {
            var config = plugin.config;
            var changed = false;
            var rowAt = ImGui.GetCursorScreenPos();
            var (start, height) = RowBegin("DPS (18+)", FontAwesomeIcon.Fire, Amber, width);
            var round = 30 * Scale;
            var top = (height - round) / 2;
            var bottom = config.CompactBottom;
            var key = bottom ? "r" : "g";
            // (the heart first - its buttons out)
            ImGui.SetCursorScreenPos(start + new Vector2(0, top));
            HeartRound("compact", round);
            var pillX = round + 8 * Scale;
            ImGui.SetCursorScreenPos(start + new Vector2(pillX, top));
            if(TextTile("dpsflip", bottom ? "BOT" : "TOP", DpsFlipWidth, round, false, AmberLit)) { config.CompactBottom = !bottom; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Action(bottom ? "Switch to Top" : "Switch to Bot");
            var x = pillX + DpsFlipWidth + 14 * Scale;
            var wordLit = bottom ? DpsPinkLit : AmberLit;
            foreach(var which in DpsRowSpots) {
                var w = DpsSpotWidth(which, names);
                ImGui.SetCursorScreenPos(start + new Vector2(x, top));
                x += w + 6 * Scale;
                if(which == DpsLeftHand) {
                    // (the hands: one button split down the middle - L | R)
                    var litL = bottom ? plugin.ReceivingIn(DpsLeftHand) : plugin.GivingIn(DpsLeftHand);
                    var litR = bottom ? plugin.ReceivingIn(DpsRightHand) : plugin.GivingIn(DpsRightHand);
                    var over = -1;
                    var side = names ? SplitTextTile($"{key}hands", "L Hand", "R Hand", w, round, litL, litR, wordLit)
                        : SplitRoundTile($"dpshands{key}", "L", "R", round, litL, litR, AmberLit, out over);
                    if(side >= 0) DpsSpotClicked(side == 0 ? DpsLeftHand : DpsRightHand, bottom);
                    if(over >= 0 && ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)) PluginTip.Text(over == 0 ? "Left hand" : "Right hand");
                    continue;
                }
                var lit = (bottom ? plugin.ReceivingIn(which) : plugin.GivingIn(which)) || (which == DpsTits && plugin.GrabbingTits);
                var spot = Array.Find(CompactSpots, s => s.Which == which);
                if(names ? TextTile($"{key}{which}", DpsShortSpots[which], w, round, lit, wordLit) : RoundTile($"dps{key}{which}", null, spot.Letter, round, lit, Amber, AmberLit))
                    DpsSpotClicked(which, bottom);
                if(ImGui.IsItemHovered()) PluginTip.Show(null, bottom ? $"/slappy bot: your target's into your {DpsNames[which]}" : $"/slappy top: yours into your target's {DpsNames[which]}", (spot.Name, "LMB"), ("Command", "RMB"));
                BindPopup($"{key}{which}", DpsWindowSpots[which], 0, DpsCommandText(which, bottom));
            }
            DpsPartPicker();
            // (the DPS window's button at the right)
            var gear = 28 * Scale;
            ImGui.SetCursorScreenPos(rowAt + new Vector2(width - gear - 6 * Scale, (height - gear) / 2));
            if(RoundIcon("dpssettings", FontAwesomeIcon.SlidersH, gear)) plugin.OpenDps(true);
            if(ImGui.IsItemHovered()) PluginTip.Action("DPS Settings");
            ImGui.SetCursorScreenPos(new Vector2(rowAt.X, rowAt.Y + height + BlockGap));
            return changed;
        }

        /// <summary>The folded Sync: how many pairs are near you, and the connection at the right.</summary>
        private void CompactSync(float width) {
            var config = plugin.config;
            var changed = false;
            var draw = ImGui.GetWindowDrawList();
            var rowAt = ImGui.GetCursorScreenPos();
            var near = 0;
            foreach(var remote in plugin.remotes.Values) if(remote.Owner != 0) near++;
            var (_, height) = CompactRowBegin("sync", $"SYNC ({near})", FontAwesomeIcon.Wifi, Sky, ref syncOpen, width, ref changed);
            Vector4 colour;
            string status;
            if(!config.Enabled) { status = "Slappy is off"; colour = Muted; }
            else if(!config.SyncEnabled) { status = "off"; colour = Muted; }
            else {
                plugin.KeepOnlineCount();
                var state = plugin.SyncStatus;
                var connected = state == "Connected";
                status = connected ? $"Connected  ·  {plugin.onlineText}" : state;
                colour = connected ? Good : Wait;
            }
            var size = ImGui.CalcTextSize(status);
            var textAt = rowAt + new Vector2(width - 40 * Scale - size.X, (height - size.Y) / 2);
            draw.AddCircleFilled(textAt - new Vector2(8 * Scale, -size.Y / 2), 3.5f * Scale, ImGui.GetColorU32(colour));
            draw.AddText(textAt, ImGui.GetColorU32(colour), status);
            CompactRowEnd("sync", rowAt, width, height, ref syncOpen, ref changed);
        }

        // ---------------------------------------------------------------- right-click: the button's key and command

        private static int TileKey(string id) => id switch { "hold" => 5, "carry" => 13, "kiss" => 15, "hug" => 16, "leash" => 14, _ => 0 };
        private static string TileCommand(string id) => id switch {
            "hold" => "/slappy hold", "carry" => "/slappy carry", "kiss" => "/slappy kiss target", "hug" => "/slappy hug",
            "leash" => "/slappy leash", "fight" => "/slappy fight", "phone" => "/slappy phone", "dangle" => "/slappy dangle", _ => string.Empty,
        };
        private static string DpsCommandText(int which, bool bottom) =>
            $"/slappy {(bottom ? "bot" : "top")} {(which switch { 0 => "pussy", 1 => "butthole", 2 => "mouth", DpsLeftHand => "lhand", DpsTits => "tits", _ => "rhand" })}";

        /// <summary>(The climax heart) its popup, opened by a right-click: the heart's, Cum's or Aimed cum's keybind and command.</summary>
        internal void HeartBindPopup(string popup, int which) {
            if(!ImGui.BeginPopup(popup)) return;
            var config = plugin.config;
            var (name, command) = which switch { 20 => ("Cum", "/slappy cum"), 21 => ("Aimed cum", "/slappy cum aim"), _ => ("Climax", "/slappy dps climax") };
            ImGui.TextColored(Soft, name);
            ImGui.Separator();
            if(plugin.CapturingKey != 0 && keysDrawnFrame != ImGui.GetFrameCount()) { plugin.CaptureGuardTick(); CaptureKey(config); keysDrawnFrame = ImGui.GetFrameCount(); }
            if(ImGui.BeginTable("##heartbindtable", 4, ImGuiTableFlags.SizingFixedFit)) {
                ImGui.TableSetupColumn("what", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
                ImGui.TableSetupColumn("key", ImGuiTableColumnFlags.WidthFixed, 170 * Scale);
                ImGui.TableSetupColumn("mode", ImGuiTableColumnFlags.WidthFixed, 1);
                ImGui.TableSetupColumn("clear", ImGuiTableColumnFlags.WidthFixed);
                var none = false;
                var changed = which switch {
                    20 => KeyRow(20, "Keybind", ref config.CumKey, true, false, ref none, "Just you come."),
                    21 => KeyRow(21, "Keybind", ref config.CumAimKey, true, false, ref none, "Then click where it goes."),
                    _ => KeyRow(19, "Keybind", ref config.ClimaxKey, true, false, ref none, "In a DPS: the climax for everyone in it with you - otherwise you come."),
                };
                ImGui.EndTable();
                if(changed) plugin.Save();
            }
            ImGui.Spacing();
            ImGui.TextColored(Muted, "Command:");
            ImGui.SameLine();
            ImGui.TextUnformatted(command);
            ImGui.SameLine();
            if(ImGui.SmallButton("Copy##heartbindcopy")) ImGui.SetClipboardText(command);
            ImGui.EndPopup();
        }

        /// <summary>The button just drawn, right-clicked: its keybind (set it there) and its command.</summary>
        // (the mouth, a hand: clicked - which part, picked from a little list: in front, or the butthole)
        private int partPickWhich = -1;
        private bool partPickBottom, partPickOpen;

        /// <summary>A spot's tile clicked: the mouth and hands ask which part first - the rest start at once.</summary>
        private void DpsSpotClicked(int which, bool bottom) {
            if(which != 2 && !DpsHand(which) && which != DpsTits) { plugin.DpsCommand(which, bottom); return; }
            partPickWhich = which;
            partPickBottom = bottom;
            partPickOpen = true;
        }

        /// <summary>The part picker, under the tile clicked (drawn once a frame, wherever DPS tiles are).</summary>
        private void DpsPartPicker() {
            if(partPickOpen) { ImGui.OpenPopup("##dpspart"); partPickOpen = false; }
            if(!ImGui.BeginPopup("##dpspart")) return;
            var which = partPickWhich;
            // (the breasts: your hands on them - or a titjob)
            if(which == DpsTits) {
                ImGui.TextDisabled("Tits");
                var titjob = partPickBottom ? plugin.ReceivingIn(DpsTits) : plugin.GivingIn(DpsTits);
                if(ImGui.Selectable("Grab Tits##titsgrab", plugin.GrabbingTits)) { plugin.ToggleGrabTits(); ImGui.CloseCurrentPopup(); }
                if(ImGui.IsItemHovered()) PluginTip.Text(plugin.GrabbingTits ? "Let go." : "Both your hands on your target's breasts - nobody targeted: your own -\nsqueezing, rolling, pulling and lifting them.");
                if(ImGui.Selectable("Titjob##titsjob", titjob)) { plugin.DpsCommand(DpsTits, partPickBottom); ImGui.CloseCurrentPopup(); }
                ImGui.EndPopup();
                return;
            }
            var going = plugin.DpsAnalGoing(which, partPickBottom);
            var front = plugin.DpsFrontWord(which, partPickBottom);
            ImGui.TextDisabled(which == 2 ? "Mouth on" : DpsHand(which) ? (which == DpsLeftHand ? "Left hand on" : "Right hand on") : DpsNames[which]);
            if(ImGui.Selectable($"{front}##partfront", going == false)) { if(going != false) plugin.DpsCommand(which, partPickBottom, false); ImGui.CloseCurrentPopup(); }
            if(ImGui.Selectable($"Butthole##partback", going == true)) { if(going != true) plugin.DpsCommand(which, partPickBottom, true); ImGui.CloseCurrentPopup(); }
            if(going != null) {
                ImGui.Separator();
                if(ImGui.Selectable("Stop##partstop")) { plugin.DpsCommand(which, partPickBottom, going.Value); ImGui.CloseCurrentPopup(); }
            }
            ImGui.EndPopup();
        }

        private void BindPopup(string id, string name, int key, string command) {
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("##bind" + id);
            if(!ImGui.BeginPopup("##bind" + id)) return;
            var config = plugin.config;
            ImGui.TextColored(Soft, name);
            ImGui.Separator();
            if(key != 0 && ImGui.BeginTable("##bindtable" + id, 4, ImGuiTableFlags.SizingFixedFit)) {
                ImGui.TableSetupColumn("what", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
                ImGui.TableSetupColumn("key", ImGuiTableColumnFlags.WidthFixed, 170 * Scale);
                ImGui.TableSetupColumn("mode", ImGuiTableColumnFlags.WidthFixed, key == 15 ? 70 * Scale : 1);   // (the kiss: Hold / Toggle, as wide as in the keybinds tab)
                ImGui.TableSetupColumn("clear", ImGuiTableColumnFlags.WidthFixed);
                var none = false;
                var changed = key switch {
                    5 => KeyRow(5, "Keybind", ref config.HoldHandsKey, true, false, ref none, "Your target: their hand taken - again: let go."),
                    13 => KeyRow(13, "Keybind", ref config.CarryKey, true, false, ref none, "Your target: picked up - or put down."),
                    15 => KeyRow(15, "Keybind", ref config.LipKissKey, true, true, ref config.LipKissToggle, "Hold it: you kiss your target on the lips. Let go: the kiss ends.\nToggle: press once to kiss, again to end it."),
                    16 => KeyRow(16, "Keybind", ref config.HugKey, true, false, ref none, "Your arms round your target - again: let go."),
                    14 => KeyRow(14, "Keybind", ref config.LeashKey, true, false, ref none, "The leash menu."),
                    _ => false,
                };
                // (the kiss: the key that puts your lips anywhere on someone, with the mouse - and how it works)
                if(key == 15) changed |= KeyRow(8, "Anywhere", ref config.KissKey, true, true, ref config.KissToggle, "Hold it and hold the left mouse button on someone's skin: your lips go there (on their mouth: a kiss on the lips).\nThe middle button slides them; the hand lock keeps them there.\nToggle: the kiss stays after you let go of the mouse - press the key again to end it.");
                ImGui.EndTable();
                if(changed) plugin.Save();
            } else ImGui.TextColored(Muted, "No keybind for this one.");
            if(command.Length > 0) {
                ImGui.Spacing();
                ImGui.TextColored(Muted, "Command:");
                ImGui.SameLine();
                ImGui.TextUnformatted(command);
                ImGui.SameLine();
                if(ImGui.SmallButton("Copy##bindcopy" + id)) ImGui.SetClipboardText(command);
            }
            // (the kiss: its sounds and your lips too)
            if(id == "kiss") {
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.TextColored(Muted, "Kiss sound:");
                plugin.KissSoundChoice("p");
                ImGui.Spacing();
                if(plugin.KissLipsButtons("p")) ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }

        // ---------------------------------------------------------------- right now: its rows

        private float nowRight;   // (where the rows end - STOP ALL's beside them)

        /// <summary>Your hands: what each holds.</summary>
        private bool NowHands() {
            var any = false;
            foreach(var h in plugin.hands) {
                if(h is not { Releasing: false } || h.Zone < 0 || h.Zone >= ZoneDef.All.Length) continue;
                any = true;
                var zone = ZoneDef.All[h.Zone];
                var who = plugin.NameOf(h.Actor);
                // (fingering: her vagina - there's no penis there - or her butthole)
                var part = h.Finger ? (h.FingerWhich == 1 ? "butthole" : "vagina") : zone.Name.ToLowerInvariant();
                var what = h.Leash ? $"on {who}'s leash" : zone.Kind == ZoneKind.Hand ? $"holding {who}'s hand" : $"on {who}'s {part}";
                if(NowRow(zone.Kind == ZoneKind.Hand ? FontAwesomeIcon.HandHoldingHeart : FontAwesomeIcon.HandPaper, h.Side == 0 ? "Left hand" : "Right hand", what, null, $"hand{h.Side}"))
                    plugin.EndHandFromUi(h.Side);
            }
            return any;
        }

        /// <summary>One row: its icon, what (muted), the rest - a depth bar if there is one - and an x if it can end.</summary>
        private bool NowRow(FontAwesomeIcon icon, string what, string rest, float? deep, string? endId = null, (int Current, Action<int> Switch)? pick = null) {
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetCursorScreenPos();
            var line = ImGui.GetTextLineHeight();
            IconText(draw, at + new Vector2(8 * Scale, line / 2), icon, Coral, 0.9f);
            ImGui.SetCursorScreenPos(at + new Vector2(24 * Scale, 0));
            ImGui.TextColored(Muted, what);
            ImGui.SameLine(CardInsetLeft + 110 * Scale);
            // (wrapped short of STOP ALL - and of the x, if there is one)
            ImGui.PushTextWrapPos(nowRight - (endId != null ? 22 * Scale : 0f));
            ImGui.PushStyleColor(ImGuiCol.Text, Soft);
            ImGui.TextUnformatted(rest);
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
            if(pick is { } choose) {
                // (the spot: a dropdown, as tall as the line)
                ImGui.SameLine(0, 4 * Scale);
                ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(6 * Scale, 0));
                ImGui.SetNextItemWidth(ImGui.CalcTextSize("butthole").X + ImGui.GetFrameHeight() + 14 * Scale);
                var current = choose.Current;
                if(ImGui.Combo("##spot" + endId, ref current, DpsWindowSpots, DpsWindowSpots.Length) && current != choose.Current) choose.Switch(current);
                ImGui.PopStyleVar();
                Tip("Switch to another spot - right away, as you are now");
            }
            var ended = false;
            if(endId != null) {
                ImGui.SameLine(nowRight - 18 * Scale);
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
                SharpFonts.PushIcon();
                ended = ImGui.SmallButton(FontAwesomeIcon.Times.ToIconString() + "##" + endId);
                ImGui.PopFont();
                ImGui.PopStyleColor();
                Tip("End this one");
            }
            if(deep is { } inside) {
                // (how deep: a bar under it, and the centimetres)
                var windowX = ImGui.GetWindowPos().X;
                var barLeft = windowX + CardInsetLeft + 110 * Scale;
                var barY = ImGui.GetCursorScreenPos().Y + 2 * Scale;
                var barWidth = MathF.Max(40 * Scale, windowX + nowRight - barLeft - 80 * Scale);
                var share = Math.Clamp(inside / 0.25f, 0f, 1f);
                draw.AddRectFilled(new Vector2(barLeft, barY), new Vector2(barLeft + barWidth, barY + 5 * Scale), ImGui.GetColorU32(TileBg), 3 * Scale);
                if(share > 0) draw.AddRectFilledMultiColor(new Vector2(barLeft, barY), new Vector2(barLeft + barWidth * share, barY + 5 * Scale),
                    ImGui.GetColorU32(Coral), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Coral));
                draw.AddText(new Vector2(barLeft + barWidth + 8 * Scale, barY - line / 2 + 3 * Scale), ImGui.GetColorU32(Muted), $"{inside * 100f:0.0} cm deep");
                DepthMarks(draw, endId ?? what + rest, inside, barLeft, barY, barWidth);
                ImGui.Dummy(new Vector2(1, 9 * Scale));
            }
            return ended;
        }

        // (each depth bar's last two seconds: how shallow and how deep it went - marks on the bar to set things by)
        private const double DepthMarksFor = 2.0;
        private static readonly Vector4 DepthLeast = new(0.35f, 0.62f, 1f, 1f), DepthMost = new(1f, 0.45f, 0.78f, 1f);
        private readonly Dictionary<string, Queue<(double At, float Deep)>> depthSeen = new();

        /// <summary>The shallowest (blue) and deepest (pink) it's been these last two seconds, marked on its bar - each one's
        /// centimetres on hovering it.</summary>
        private void DepthMarks(ImDrawListPtr draw, string key, float inside, float barLeft, float barY, float barWidth) {
            var now = ImGui.GetTime();
            if(!depthSeen.TryGetValue(key, out var seen)) {
                if(depthSeen.Count > 16) depthSeen.Clear();
                depthSeen[key] = seen = new Queue<(double, float)>();
            }
            if(float.IsFinite(inside)) seen.Enqueue((now, inside));   // (once a frame: each bar's drawn once)
            while(seen.Count > 0 && now - seen.Peek().At > DepthMarksFor) seen.Dequeue();
            if(seen.Count < 2) return;
            float least = float.MaxValue, most = float.MinValue;
            foreach(var (_, deep) in seen) { least = MathF.Min(least, deep); most = MathF.Max(most, deep); }
            var mouse = ImGui.GetMousePos();
            var top = barY - 3 * Scale;
            var bottom = barY + 8 * Scale;
            // (anywhere on the bar - or a mark just off its ends)
            var over = mouse.Y >= top - 3 * Scale && mouse.Y <= bottom + 3 * Scale && mouse.X >= barLeft - 5 * Scale && mouse.X <= barLeft + barWidth + 5 * Scale;
            void Mark(float deep, Vector4 colour) {
                var x = barLeft + barWidth * Math.Clamp(deep / 0.25f, 0f, 1f);
                draw.AddRectFilled(new Vector2(x - 1.5f * Scale, top), new Vector2(x + 1.5f * Scale, bottom), ImGui.GetColorU32(colour), 1 * Scale);
                over |= mouse.Y >= top - 3 * Scale && mouse.Y <= bottom + 3 * Scale && MathF.Abs(mouse.X - x) <= 5 * Scale;
            }
            Mark(least, DepthLeast);
            Mark(most, DepthMost);
            // (hovered: both)
            if(over) {
                PluginTip.Begin();
                ImGui.TextColored(DepthLeast, $"Min: {least * 100f:0.0} cm");
                ImGui.TextColored(DepthMost, $"Max: {most * 100f:0.0} cm");
                PluginTip.End();
            }
        }

        // ---------------------------------------------------------------- the pieces it's drawn with

        private const float CardPadding = 12f;
        private static float CardInset => CardPadding * Scale;
        private static float RowHeight => 40 * Scale;   // (a folded section's row - an unfolded one's title strip as tall)
        private static float BlockGap => 8 * Scale;     // (between the header, the cards and the rows)
        private float CardInsetLeft => plugin.layoutLeft + CardInset;
        private Vector2 cardTop;
        private Vector4 cardAccent;

        /// <summary>A card: everything up to EndCard drawn on a rounded panel with a coloured edge.</summary>
        private void BeginCard(Vector4 accent) {
            var draw = ImGui.GetWindowDrawList();
            draw.ChannelsSplit(2);
            draw.ChannelsSetCurrent(1);
            cardTop = ImGui.GetCursorScreenPos();
            cardAccent = accent;
            ImGui.SetCursorScreenPos(cardTop + new Vector2(CardInset, CardInset * 0.8f));
            ImGui.Indent(CardInset);
        }

        private void EndCard(float width) {
            ImGui.Unindent(CardInset);
            var draw = ImGui.GetWindowDrawList();
            var bottom = ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y + CardInset * 0.8f;   // (inset as at the top)
            draw.ChannelsSetCurrent(0);
            var rounding = 10 * Scale;
            draw.AddRectFilled(cardTop, new Vector2(cardTop.X + width, bottom), ImGui.GetColorU32(CardBg), rounding);
            draw.AddRectFilled(cardTop, new Vector2(cardTop.X + 3 * Scale, bottom), ImGui.GetColorU32(cardAccent), rounding, ImDrawFlags.RoundCornersLeft);
            draw.ChannelsMerge();
            ImGui.SetCursorScreenPos(new Vector2(cardTop.X, bottom + BlockGap));
        }

        private static void CardTitle(string title, Vector4 colour) {
            var at = ImGui.GetCursorScreenPos();
            BigText(ImGui.GetWindowDrawList(), at, title.ToUpperInvariant(), colour, 1.05f);
            ImGui.Dummy(new Vector2(ImGui.CalcTextSize(title.ToUpperInvariant()).X * 1.05f, ImGui.GetFontSize() * 1.05f + 4 * Scale));
        }

        /// <summary>STOP ALL's button: red, the stop hand and its name.</summary>
        /// <summary>STOP ALL with the window narrow: a red circle with a hand at the card's top right - its name on hover.</summary>
        private static bool StopCircle(float right, float top, float size) {
            ImGui.SetCursorPos(new Vector2(right - size, top));
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##stopall", new Vector2(size, size));
            var draw = ImGui.GetWindowDrawList();
            var bg = ImGui.IsItemActive() ? new Vector4(0.6f, 0.08f, 0.1f, 1f) : ImGui.IsItemHovered() ? StopHover : Stop;
            var centre = at + new Vector2(size / 2, size / 2);
            draw.AddCircleFilled(centre, size / 2, ImGui.GetColorU32(bg), 32);
            draw.AddCircle(centre, size / 2, ImGui.GetColorU32(new Vector4(1f, 0.5f, 0.5f, 0.35f)), 32, 1.5f * Scale);
            IconText(draw, centre, FontAwesomeIcon.HandPaper, White, 1.05f);
            return pressed;
        }

        private static bool StopButton(Vector2 size) {
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##stopall", size);
            var draw = ImGui.GetWindowDrawList();
            var bg = ImGui.IsItemActive() ? new Vector4(0.6f, 0.08f, 0.1f, 1f) : ImGui.IsItemHovered() ? StopHover : Stop;
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), 10 * Scale);
            draw.AddRect(at, at + size, ImGui.GetColorU32(new Vector4(1f, 0.5f, 0.5f, 0.35f)), 10 * Scale, ImDrawFlags.None, 1.5f * Scale);
            IconText(draw, at + new Vector2(size.X / 2, size.Y / 2 - 10 * Scale), FontAwesomeIcon.HandPaper, White, 1.5f);
            var textScale = 1.2f;
            var text = ImGui.CalcTextSize("STOP ALL") * textScale;
            BigText(draw, at + new Vector2((size.X - text.X) / 2, size.Y / 2 + 6 * Scale), "STOP ALL", White, textScale);
            return pressed;
        }

        /// <summary>A tile with just its name.</summary>
        internal static bool TextTile(string id, string label, float width, float height, bool lit, Vector4 litColour) {
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##ttile" + id, new Vector2(width, height));
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            var bg = lit ? (hovered ? litColour * new Vector4(1.15f, 1.15f, 1.15f, 1f) : litColour) : hovered ? TileHover : TileBg;
            if(ImGui.IsItemActive()) bg *= new Vector4(0.85f, 0.85f, 0.85f, 1f);
            draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(bg), 8 * Scale);
            var scale = 1.15f;
            var size = ImGui.CalcTextSize(label) * scale;
            BigText(draw, at + (new Vector2(width, height) - size) / 2, label, lit ? White : Soft, scale);
            return pressed;
        }

        /// <summary>A round button with an icon in it.</summary>
        internal static bool RoundIcon(string id, FontAwesomeIcon icon, float size) {
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##round" + id, new Vector2(size, size));
            var draw = ImGui.GetWindowDrawList();
            var bg = ImGui.IsItemHovered() ? TileHover : TileBg;
            draw.AddCircleFilled(at + new Vector2(size / 2, size / 2), size / 2, ImGui.GetColorU32(bg), 24);
            IconText(draw, at + new Vector2(size / 2, size / 2), icon, Soft, 0.95f);
            return pressed;
        }

        /// <summary>A pill: a rounded label (outlined) - or, with a fill and a height, a pill-shaped button.</summary>
        internal static bool Pill(string text, Vector4 colour, Vector4? fill = null, float height = 0) {
            var size = ImGui.CalcTextSize(text);
            var pad = new Vector2(8 * Scale, 2 * Scale);
            var box = new Vector2(size.X + pad.X * 2, height > 0 ? height : size.Y + pad.Y * 2);
            var at = ImGui.GetCursorScreenPos();
            var pressed = fill != null && ImGui.InvisibleButton("##pill" + text, box);
            if(fill == null) ImGui.Dummy(box);
            var draw = ImGui.GetWindowDrawList();
            if(fill is { } f) draw.AddRectFilled(at, at + box, ImGui.GetColorU32(ImGui.IsItemHovered() ? f * new Vector4(1.15f, 1.15f, 1.15f, 1f) : f), box.Y / 2);
            else draw.AddRect(at, at + box, ImGui.GetColorU32(colour), box.Y / 2, ImDrawFlags.None, 1.2f * Scale);
            draw.AddText(at + (box - size) / 2, ImGui.GetColorU32(colour), text);
            return pressed;
        }

        /// <summary>Text drawn bigger than the rest.</summary>
        internal static void BigText(ImDrawListPtr draw, Vector2 at, string text, Vector4 colour, float scale) {
            var px = ImGui.GetFontSize() * scale;
            draw.AddText(SharpFonts.For(px), px, at, ImGui.GetColorU32(colour), text);
        }

        /// <summary>An icon drawn centred on a point.</summary>
        /// <summary>The DPS's speed: 0 to 400% (right-click: 100%).</summary>
        internal bool DpsSpeedSlider(float width, string tip) {
            // (yours, always - the same one the heart's wheel turns; not an actor's picked in GPose)
            var changed = false;
            ImGui.SetNextItemWidth(width - ImGui.CalcTextSize("Speed").X - ImGui.GetStyle().ItemInnerSpacing.X);
            var speedPercent = (int)MathF.Round(Math.Clamp(plugin.DpsSpeedSet, 0f, 4f) * 100f);
            if(ImGui.SliderInt("Speed##dpsspeed", ref speedPercent, 0, 400, "%d%%")) { plugin.DpsSpeedSet = speedPercent / 100f; changed = true; }
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { plugin.DpsSpeedSet = 1f; changed = true; }
            // (the wheel over it: as over the heart - 5% a notch)
            if(ImGui.IsItemHovered() && !ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0) { plugin.DpsSpeedSet = MathF.Round((plugin.DpsSpeedSet + ImGui.GetIO().MouseWheel * 0.05f) * 20f) / 20f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Show(null, tip, ("Adjust by 5%", "Wheel"), ("Reset to 100%", "RMB"));
            return changed;
        }

        // (no balloon among the icons: one drawn by hand - this stands for it wherever an icon goes)
        internal const FontAwesomeIcon BalloonIcon = (FontAwesomeIcon)1;

        /// <summary>A balloon, drawn: an oval, its knot, a curly string, a shine - as big as an icon at this scale.</summary>
        private static void DrawBalloonIcon(ImDrawListPtr draw, Vector2 centre, Vector4 colour, float scale) {
            var size = ImGui.GetFontSize() * scale;
            var col = ImGui.GetColorU32(colour);
            var body = centre - new Vector2(0, size * 0.14f);
            float rx = size * 0.32f, ry = size * 0.38f;
            draw.PathClear();
            for(var i = 0; i < 28; i++) {
                var a = i / 28f * MathF.PI * 2;
                // (a little narrower at the bottom - a balloon, not an egg on its side)
                var squeeze = MathF.Sin(a) > 0 ? 1f - 0.18f * MathF.Sin(a) : 1f;
                draw.PathLineTo(body + new Vector2(MathF.Cos(a) * rx * squeeze, MathF.Sin(a) * ry));
            }
            draw.PathFillConvex(col);
            // (the knot)
            var bottom = body + new Vector2(0, ry);
            draw.AddTriangleFilled(bottom + new Vector2(-size * 0.07f, size * 0.07f), bottom + new Vector2(size * 0.07f, size * 0.07f), bottom - new Vector2(0, size * 0.03f), col);
            // (the string, curling down)
            var top = bottom + new Vector2(0, size * 0.07f);
            draw.AddBezierCubic(top, top + new Vector2(size * 0.12f, size * 0.12f), top + new Vector2(-size * 0.12f, size * 0.2f), top + new Vector2(size * 0.04f, size * 0.33f), col, MathF.Max(1f, size * 0.055f));
            // (a shine on it)
            draw.AddCircleFilled(body + new Vector2(-rx * 0.4f, -ry * 0.42f), size * 0.065f, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.55f * colour.W)), 10);
        }

        internal static void IconText(ImDrawListPtr draw, Vector2 centre, FontAwesomeIcon icon, Vector4 colour, float scale) {
            if(icon == BalloonIcon) { DrawBalloonIcon(draw, centre, colour, scale); return; }
            SharpFonts.PushIcon();
            var text = icon.ToIconString();
            var fontSize = ImGui.GetFontSize() * scale;
            var font = SharpFonts.For(fontSize, true);
            // (centred on the shape itself - its drawn box - not on the character's box: a heart's sits off to one side)
            var at = centre - ImGui.CalcTextSize(text) * scale / 2;
            unsafe {
                var glyph = font.FindGlyph(text[0]);
                if(glyph != null && font.FontSize > 0) {
                    var k = fontSize / font.FontSize;
                    at = centre - new Vector2(glyph->X0 + glyph->X1, glyph->Y0 + glyph->Y1) * (k / 2);
                }
            }
            draw.AddText(font, fontSize, at, ImGui.GetColorU32(colour), text);
            ImGui.PopFont();
        }

        internal static void Tip(string text) { if(ImGui.IsItemHovered()) PluginTip.Text(text); }

        /// <summary>This build's version (x.x.xxx).</summary>
        private static string BuildVersion => typeof(Plugin).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

        internal const string DiscordInvite = "https://discord.gg/bKswgraKvh";
        internal const string KofiLink = "https://ko-fi.com/candyappleffxiv";
        internal const string KofiTip = "The plugin is free but making it takes time and running a server isn't free so please consider supporting";
        internal static readonly Vector4 DiscordBlue = new(0.345f, 0.396f, 0.949f, 1f);
        internal static readonly Vector4 KofiOrange = new(1f, 0.506f, 0.247f, 1f);

        /// <summary>Discord (the top half, blue) over Ko-Fi (the bottom half, orange) - one button split across.</summary>
        internal static void SplitLinks(float width, float height, float textScale = 0.9f) {
            var at = ImGui.GetCursorScreenPos();
            var half = new Vector2(width, height / 2);
            var draw = ImGui.GetWindowDrawList();
            var rounding = 8 * Scale;
            Half("discord", "Discord", DiscordBlue, at, ImDrawFlags.RoundCornersTop, DiscordInvite, "Join the Discord (opens in your browser)");
            Half("kofi", "Ko-Fi", KofiOrange, at + new Vector2(0, half.Y), ImDrawFlags.RoundCornersBottom, KofiLink, KofiTip);
            ImGui.SetCursorScreenPos(at + new Vector2(0, height));
            ImGui.Dummy(new Vector2(width, 0));

            void Half(string id, string text, Vector4 colour, Vector2 corner, ImDrawFlags corners, string link, string tip) {
                ImGui.SetCursorScreenPos(corner);
                if(ImGui.InvisibleButton("##link" + id, half)) Dalamud.Utility.Util.OpenLink(link);
                var hovered = ImGui.IsItemHovered();
                draw.AddRectFilled(corner, corner + half, ImGui.GetColorU32(hovered ? colour * new Vector4(1.15f, 1.15f, 1.15f, 1f) : colour), rounding, corners);
                var size = ImGui.CalcTextSize(text) * textScale;
                draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * textScale, corner + (half - size) / 2, ImGui.GetColorU32(White), text);
                if(hovered) PluginTip.Text(tip);
            }
        }

        /// <summary>How wide the window's contents are: the widest of its rows at their natural size.</summary>
        internal static float Scale => UiScale;

        private static void Section(string title) {
            ImGui.Spacing();
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), title);
            ImGui.Separator();
            ImGui.Spacing();
        }

        /// <summary>The keys table's first column: wide enough for its longest label.</summary>
        private static float KeyLabelWidth => MathF.Max(120 * Scale, ImGui.CalcTextSize("Right Hand (Grab/Slap)").X + 8 * Scale);

        private static void MouseRow(string label, string button) {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(label);
            ImGui.TableNextColumn();
            ImGui.BeginDisabled();
            ImGui.Button($"{button}##mouse{label}", new Vector2(-1, 0));
            ImGui.EndDisabled();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
        }

        /// <summary>(The options window's Keybinds tab:) when the keys work, and the keys - in groups.</summary>
        internal bool DrawKeys(Settings config) {
            var changed = false;
            keysDrawnFrame = ImGui.GetFrameCount();
            plugin.CaptureGuardTick();
            if(plugin.CapturingKey != 0) CaptureKey(config);
            changed |= plugin.DrawKeyConditions(Scale);
            var none = false;
            bool Group(string title, string id) {
                ImGui.Spacing();
                ImGui.TextColored(new Vector4(0.95f, 0.55f, 0.85f, 1f), title);
                ImGui.Separator();
                if(!ImGui.BeginTable(id, 4, ImGuiTableFlags.SizingFixedFit)) return false;
                ImGui.TableSetupColumn("what", ImGuiTableColumnFlags.WidthFixed, KeyLabelWidth);
                // (the key: whatever width the window leaves - key combos are long)
                ImGui.TableSetupColumn("key", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("mode", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
                ImGui.TableSetupColumn("clear", ImGuiTableColumnFlags.WidthFixed);
                return true;
            }
            if(Group("Hands", "##keyshands")) {
                    changed |= KeyRow(10, "Left Hand (Grab/Slap)", ref config.LeftHandKey, false, false, ref none, "With the grab key held: your left hand.");
                    changed |= KeyRow(11, "Right Hand (Grab/Slap)", ref config.RightHandKey, false, false, ref none, "With the grab key held: your right hand.");
                    changed |= KeyRow(12, "Slide (Hands/Mouth)", ref config.SlideKey, false, false, ref none, "Held: the hand on a body - or your mouth - follows the mouse over the skin.");
                    changed |= KeyRow(1, "Grab / slap", ref config.Key, false, false, ref none, "Hold it and click a body: a quick click slaps, holding grabs and pulls.\nHolding: middle mouse slides the hand, the wheel turns your elbow.");
                    changed |= KeyRow(2, "Group grab", ref config.GroupKey, false, false, ref none, "Hold it instead of the grab key: both sides at once (both cheeks, both breasts).");
                    changed |= KeyRow(3, "Hand lock", ref config.HandLockKey, true, false, ref none, "Press: your hands keep holding after you let go of the mouse.\nPress again: the grabs let go (hand holding and leashes stay - \"Let go of all\" ends those).");
                    changed |= KeyRow(4, "Mirror hands", ref config.UpDownMirrorKey, true, false, ref none, "Press: group grabs move one side up, the other down.\nPress again: both sides move the same way.");
                    changed |= KeyRow(6, "Let go of all", ref config.LetGoKey, true, false, ref none, "Everything lets go: your hands, your leashes (back in your hands), walking with anyone -\nand you slip off a pair's leash. Also: /slappy stop");
                ImGui.EndTable();
            }
            changed |= StatusNotesSetting(config);
            if(Group("Body", "##keysbody")) {
                    changed |= KeyRow(8, "Kiss", ref config.KissKey, true, true, ref config.KissToggle, "Hold it and hold the left mouse button on someone's skin: your lips go there (on their mouth: a kiss on the lips).\nThe middle button slides them; the hand lock keeps them there. Kissing mode on or not.\nToggle: the kiss stays after you let go of the mouse - press the key again to end it.");
                    changed |= KeyRow(15, "Target lip kiss", ref config.LipKissKey, true, true, ref config.LipKissToggle, "Hold it: you kiss your target on the lips - no click (nobody targeted: whoever's nearest). Let go: the kiss ends.\nToggle: press once to kiss, again to end it. Kissing mode on or not.");
                    changed |= KeyRow(16, "Hug", ref config.HugKey, true, false, ref none, "Your arms round your target, from wherever you stand by them. Press again: let go.  (/slappy hug)");
                    changed |= KeyRow(9, "Crouch", ref config.CrouchKey, true, false, ref none, "Hold it and turn the mouse wheel: down you go, a notch at a time - and back up.");
                    changed |= KeyRow(7, "Undress", ref config.UndressKey, true, false, ref none, "With a hand on someone: what they wear where your last-placed hand is comes off\n(head, top, gloves, legs, shoes) - through Glamourer; what it becomes is in the cog's Undress tab. A pair is asked first, and it's their game that does it.\nYourself: at once. /slappy redress puts everything back.");
                ImGui.EndTable();
            }
            if(Group("Together", "##keystogether")) {
                    changed |= KeyRow(5, "Hold hands", ref config.HoldHandsKey, true, false, ref none, "Your target (within 5 m): their hand taken. On someone whose hand you hold: let go.\nCarrying a leash: clips it on them instead.");
                    changed |= KeyRow(13, "Carry", ref config.CarryKey, true, false, ref none, "Your target: picked up - or put down.");
                    changed |= KeyRow(14, "Leash", ref config.LeashKey, true, false, ref none, "The leash menu.");
                ImGui.EndTable();
            }
            if(Group("DPS", "##keysdps")) {
                    changed |= KeyRow(19, "Climax", ref config.ClimaxKey, true, false, ref none, "As the climax heart: in a DPS, the climax for everyone in it with you - otherwise you come.  (/slappy dps climax)");
                    changed |= KeyRow(20, "Cum", ref config.CumKey, true, false, ref none, "As the heart's Cum: just you come.  (/slappy cum)");
                    changed |= KeyRow(21, "Aimed cum", ref config.CumAimKey, true, false, ref none, "As the heart's Aimed cum: then click where it goes.  (/slappy cum aim)");
                    changed |= KeyRow(22, "Milk", ref config.MilkKey, true, false, ref none, "Hold it with a hand on a breast - yours or someone else's: it's squeezed and milk comes out of it, for as long as you hold.\nOnly the breasts held, and only if their owner has milk on (Liquids).");
                ImGui.EndTable();
            }
            if(Group("Phone", "##keysphone")) {
                    changed |= KeyRow(18, "Aim (Selfie)", ref config.PhoneAimKey, true, false, ref none, "Selfie: hold it and turn the camera - the phone stays where it's held and only its view turns\n(tip it down to look over your body). Let go: the view stays turned. A quick tap: back on your face.");
                ImGui.EndTable();
            }
            if(Group("Toys", "##keystoys")) {
                    changed |= KeyRow(17, "Stop all toys", ref config.ToysStopKey, true, false, ref none, "Every toy stops at once, and toys are turned off (the cog's Toys tab).\nWorks whatever job, HUD layout or weapon the other keys are kept to - but not while you're typing in a text box (chat too).\nThe Stop button in the Toys tab and /slappy toys stop always work.");
                ImGui.EndTable();
            }
            return changed;
        }

        private static int KeyDefault(int which) => which switch {
            1 => (int)Dalamud.Game.ClientState.Keys.VirtualKey.MENU, 2 => (int)Dalamud.Game.ClientState.Keys.VirtualKey.CONTROL,
            10 => 0x01, 11 => 0x02, 12 => 0x04, _ => 0,
        };

        private bool KeyRow(int which, string label, ref int key, bool clearable, bool hasMode, ref bool toggle, string tip) {
            var changed = false;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(label);
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            ImGui.TableNextColumn();
            var capturing = plugin.CapturingKey == which;
            var shown = capturing ? (capturingSoFar != 0 ? Plugin.ComboLabel(capturingSoFar) + " + ..." : "Press keys... (Esc: cancel)") : Plugin.ComboLabel(key);
            // (the crouch key, the kiss key: only half of it - the other half's what goes with it, greyed out: the wheel,
            // the left hand's button)
            var withWheel = which is 9 or 8;
            var keyWidth = withWheel ? (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize("+").X - ImGui.GetStyle().ItemSpacing.X * 2) / 2 : -1;
            // (the undress key, the carry key: the other way round - what goes with it first, greyed out: the grab key held
            // on someone; your target)
            if(which is 7 or 13 or 16) {
                var half = (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize("+").X - ImGui.GetStyle().ItemSpacing.X * 2) / 2;
                ImGui.BeginDisabled();
                ImGui.Button((which == 7 ? "Grab" : "Target") + $"###with{which}", new Vector2(half, 0));
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("+");
                ImGui.SameLine();
                keyWidth = -1;
            }
            if(ImGui.Button(shown + $"###Key{which}", new Vector2(keyWidth, 0)) && plugin.CaptureMouseGuard <= 0)
                plugin.CapturingKey = capturing ? 0 : which;
            if(withWheel) {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("+");
                ImGui.SameLine();
                ImGui.BeginDisabled();
                ImGui.Button((which == 9 ? "Scroll Wheel" : Plugin.ComboLabel(plugin.config.LeftHandKey)) + $"###with{which}", new Vector2(-1, 0));
                ImGui.EndDisabled();
            }
            ImGui.TableNextColumn();
            // held down only while held, or pressed once on / once off
            if(hasMode && ImGui.Button((toggle ? "Toggle" : "Hold") + $"###Mode{which}", new Vector2(-1, 0))) { toggle = !toggle; changed = true; }
            if(hasMode && ImGui.IsItemHovered()) PluginTip.Text(which == 8
                ? "Hold: the kiss ends as you let go of the mouse. Toggle: it stays - press the key again to end it. Click to switch."
                : "Hold: on while the key's held. Toggle: press once on, once off. Click to switch.");
            ImGui.TableNextColumn();
            if(clearable && key != 0 && ImGui.SmallButton($"Clear##clear{which}")) { key = 0; changed = true; }
            // (the ones that can't be unset: back to what they start as)
            if(!clearable && KeyDefault(which) is var start and not 0 && key != start && ImGui.SmallButton($"Reset##reset{which}")) { key = start; changed = true; }
            return changed;
        }

        private bool StatusNotesSetting(Settings config) {
            var changed = false;
            ImGui.Spacing();
            ImGui.TextColored(new Vector4(0.95f, 0.55f, 0.85f, 1f), "Status notes");
            ImGui.Separator();
            var x0 = ImGui.GetCursorPosX();
            var x1 = x0 + MathF.Max(ImGui.CalcTextSize("Show for").X, ImGui.CalcTextSize("Show as").X) + ImGui.GetStyle().ItemSpacing.X * 2;
            var first = true;
            void Label(string text, string tip) {
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(text);
                if(ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
                first = true;
            }
            void Next(float width) {
                if(first) { ImGui.SameLine(x1); first = false; return; }
                var room = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X - ImGui.GetItemRectMax().X - ImGui.GetStyle().ItemSpacing.X;
                if(width <= room) ImGui.SameLine();
                else ImGui.SetCursorPosX(x1);
            }
            bool Tick(string label, string id, ref bool on, string tip) {
                Next(ImGui.CalcTextSize(label).X + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X);
                var hit = ImGui.Checkbox(label + id, ref on);
                if(ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
                return hit;
            }
            bool Shown(string label, string id, ref bool hide, string tip) {
                var on = !hide;
                if(!Tick(label, id, ref on, tip)) return false;
                hide = !on;
                return true;
            }
            bool Way(string label, Settings.NoteWays way, string tip) {
                var on = config.StatusNoteWays.HasFlag(way);
                if(!Tick(label, "##noteway" + (int)way, ref on, tip)) return false;
                config.StatusNoteWays = on ? config.StatusNoteWays | way : config.StatusNoteWays & ~way;
                return true;
            }

            Label("Show for", "Which modes get a status note while they are on.");
            changed |= Shown("Hand lock", "##noteforlock", ref config.HideLockNote, "A status note while the hand lock is on.");
            changed |= Shown("Mirror hands", "##noteformirror", ref config.HideMirrorNote, "A status note while mirror hands is on.");
            Label("Show as", "Where the status notes show.");
            changed |= Way("On screen", Settings.NoteWays.OnScreen, "A note on the screen. Move notes puts it where you want it.");
            changed |= Way("Toast", Settings.NoteWays.Toast, "A Dalamud toast when it turns on and off.\nWith only Toast ticked, it stays until the mode is off.");
            changed |= Way("Server info bar", Settings.NoteWays.InfoBar, "L (Hand lock) and M (Mirror hands) in the bar at the top right of the screen.\nGrey while off. Click one to turn it on or off.");

            ImGui.SetCursorPosX(x1);
            if(ImGui.Button((plugin.notesMoving ? "Done" : "Move notes") + "###notesmove")) plugin.notesMoving = !plugin.notesMoving;
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("Drag the on-screen notes where you want them. (/slappy move)");
            ImGui.SameLine();
            if(ImGui.Button("Reset position##notesresetkeys")) { plugin.ResetNotesPosition(); changed = true; }
            return changed;
        }

        private void CaptureKey(Settings config) {
            var (done, cancelled, combo) = plugin.CaptureCombo();
            capturingSoFar = combo;
            if(!done) return;
            var which = plugin.CapturingKey;
            plugin.CapturingKey = 0;
            capturingSoFar = 0;
            if(cancelled) return;
            if(which == 2) config.GroupKey = combo;
            else if(which == 3) config.HandLockKey = combo;
            else if(which == 4) config.UpDownMirrorKey = combo;
            else if(which == 5) config.HoldHandsKey = combo;
            else if(which == 6) config.LetGoKey = combo;
            else if(which == 7) config.UndressKey = combo;
            else if(which == 8) config.KissKey = combo;
            else if(which == 15) config.LipKissKey = combo;
            else if(which == 9) config.CrouchKey = combo;
            else if(which == 10) config.LeftHandKey = combo;
            else if(which == 11) config.RightHandKey = combo;
            else if(which == 12) config.SlideKey = combo;
            else if(which == 13) config.CarryKey = combo;
            else if(which == 14) config.LeashKey = combo;
            else if(which == 16) config.HugKey = combo;
            else if(which == 17) config.ToysStopKey = combo;
            else if(which == 18) config.PhoneAimKey = combo;
            else if(which == 19) config.ClimaxKey = combo;
            else if(which == 20) config.CumKey = combo;
            else if(which == 21) config.CumAimKey = combo;
            else if(which == 22) config.MilkKey = combo;
            else config.Key = combo;
            plugin.Save();
        }


        // ---------------------------------------------------------------- the DPS window (DpsWindows.cs draws it with this)
        //
        // Three sections, top to bottom, in the order they're needed: NOW (what's going on with you - each its own row, its
        // spot switchable, how deep / how fast, its own x; Stop all), START (give or receive, then the spots as words -
        // wrapping to the window's width), SETTINGS (presets, the spots' setup, then the dropdowns - scrolling in whatever
        // height's left). Every piece drawn the same way: rounded, the window's own colours, no raw widgets among them.

        private readonly Dictionary<int, (string[] Names, int Current, Action<int> Set)> rowPicks = new();
        private readonly Dictionary<int, Action> rowCogs = new();
        private readonly Dictionary<int, (string[] Names, int Current, Action<int> Set)> rowModes = new();   // (a row's modes: where the depth goes - Grab Tits)
        private static string[] CarryOrderNames => carryOrderNames ??= Array.ConvertAll(CarryData.Order, k => CarryData.Names[k]);
        private static string[]? carryOrderNames;
        private static readonly string[] DpsWindowSpots = { "Pussy", "Anus", "Oral", "Left hand", "Right hand", "Titjob" };
        private static readonly int[] DpsTileOrder = { 0, 1, 2, DpsTits, DpsLeftHand, DpsRightHand };
        private static readonly string[] DpsShortSpots = { "Pussy", "Anus", "Oral", "L Hand", "R Hand", "Tits" };
        private static readonly Vector4 DpsPink = new(1f, 0.55f, 0.78f, 1f);
        internal static readonly Vector4 DpsPinkLit = new(0.72f, 0.28f, 0.52f, 1f);

        /// <summary>The DPS window's insides, at the width it has (DpsWindows.cs sizes and scales it).</summary>
        internal bool DrawDpsWindow(float width) => DpsWindowBody(width);

        /// <summary>A section's name: small capitals, muted - and where its right end is, for what goes there.</summary>
        private static void DpsSectionLabel(string text) {
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetCursorScreenPos();
            BigText(draw, at, text, Muted, 0.78f);
            ImGui.Dummy(new Vector2(1, ImGui.GetFontSize() * 0.78f + 3 * Scale));
        }

        /// <summary>A small on / off switch with its words to its left.</summary>
        internal static bool DpsSwitch(string id, string label, ref bool value, Vector2 rightEnd) {
            var draw = ImGui.GetWindowDrawList();
            var size = new Vector2(36 * Scale, 18 * Scale);
            var labelSize = ImGui.CalcTextSize(label);
            var at = rightEnd - new Vector2(size.X, 0);
            draw.AddText(new Vector2(at.X - labelSize.X - 8 * Scale, at.Y + (size.Y - labelSize.Y) / 2), ImGui.GetColorU32(Soft), label);
            ImGui.SetCursorScreenPos(new Vector2(at.X - labelSize.X - 8 * Scale, at.Y));
            var pressed = ImGui.InvisibleButton("##" + id, new Vector2(size.X + labelSize.X + 8 * Scale, size.Y));
            if(pressed) value = !value;
            var on = value;
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(on ? new Vector4(0.2f, 0.7f, 0.3f, 1f) : TileBg), size.Y / 2);
            draw.AddCircleFilled(at + new Vector2(on ? size.X - size.Y / 2 : size.Y / 2, size.Y / 2), size.Y / 2 - 2 * Scale, ImGui.GetColorU32(White), 20);
            return pressed;
        }

        /// <summary>A rounded button with words - filled in its colour, or quiet.</summary>
        internal static bool DpsPill(string id, string label, Vector2 size, Vector4 fill, bool quiet = false) {
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##" + id, size);
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            var bg = quiet ? (hovered ? TileHover : TileBg) : hovered ? fill * new Vector4(1.12f, 1.12f, 1.12f, 1f) : fill;
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), size.Y / 2);
            var text = ImGui.CalcTextSize(label);
            draw.AddText(at + (size - text) / 2, ImGui.GetColorU32(White), label);
            return pressed;
        }

        private static readonly Vector4 HazardYellow = new(1f, 0.8f, 0.1f, 1f);
        private static readonly Vector4 HazardBlack = new(0.07f, 0.07f, 0.07f, 1f);
        private static readonly Vector4 HazardStripe = new(0.1f, 0.08f, 0.02f, 0.38f);   // (the bars: dark, see-through - the yellow and the word still read)

        /// <summary>Hazard stripes - black bars on the slant - over a rectangle (clipped to it).</summary>
        private static void HazardStripes(ImDrawListPtr draw, Vector2 min, Vector2 max) {
            var bar = 7 * Scale;
            var step = bar * 2;
            var height = max.Y - min.Y;
            draw.PushClipRect(min, max, true);
            for(var x = min.X - height; x < max.X + step; x += step)
                draw.AddQuadFilled(new Vector2(x, max.Y), new Vector2(x + bar, max.Y), new Vector2(x + bar + height, min.Y), new Vector2(x + height, min.Y), ImGui.GetColorU32(HazardStripe));
            draw.PopClipRect();
        }

        /// <summary>The test toy's button while it's out: yellow and black like a hazard zone - its word on a clear patch.</summary>
        internal static bool DpsHazardPill(string id, string label, Vector2 size) {
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##" + id, size);
            var draw = ImGui.GetWindowDrawList();
            var rounding = size.Y / 2;
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(ImGui.IsItemHovered() ? HazardYellow * new Vector4(1.08f, 1.08f, 1.08f, 1f) : HazardYellow), rounding);
            HazardStripes(draw, at + new Vector2(rounding * 0.5f, 0), at + size - new Vector2(rounding * 0.5f, 0));
            var text = ImGui.CalcTextSize(label);
            draw.AddText(at + (size - text) / 2, ImGui.GetColorU32(HazardBlack), label);
            return pressed;
        }

        /// <summary>The test toy's dropdown: yellow, its name in black, hazard stripes past it.</summary>
        internal static bool DpsHazardHeader(string label) {
            ImGui.PushStyleColor(ImGuiCol.Header, HazardYellow);
            ImGui.PushStyleColor(ImGuiCol.HeaderHovered, HazardYellow * new Vector4(1.08f, 1.08f, 1.08f, 1f));
            ImGui.PushStyleColor(ImGuiCol.HeaderActive, HazardYellow);
            ImGui.PushStyleColor(ImGuiCol.Text, HazardBlack);
            var open = ImGui.CollapsingHeader(label);
            ImGui.PopStyleColor(4);
            var min = ImGui.GetItemRectMin();
            var max = ImGui.GetItemRectMax();
            HazardStripes(ImGui.GetWindowDrawList(), min, max);
            return open;
        }

        /// <summary>Give or receive: one switch, both words (what TOP / BOT mean, said plainly) - drawn where the cursor is;
        /// its width out. Shared by the DPS window and the main window's DPS.</summary>
        private bool DpsRoleSwitch(float most, out float totalWidth) {
            var config = plugin.config;
            var changed = false;
            var draw = ImGui.GetWindowDrawList();
            var bottom = config.CompactBottom;
            var segment = new Vector2(MathF.Min(100 * Scale, (most - 4 * Scale) / 2), ImGui.GetFrameHeight() + 2 * Scale);
            var segAt = ImGui.GetCursorScreenPos();
            totalWidth = segment.X * 2 + 4 * Scale;
            draw.AddRectFilled(segAt, segAt + new Vector2(totalWidth, segment.Y), ImGui.GetColorU32(CardBg), segment.Y / 2);
            draw.AddRect(segAt, segAt + new Vector2(totalWidth, segment.Y), ImGui.GetColorU32(TileBg), segment.Y / 2, ImDrawFlags.None, 1.5f * Scale);
            for(var side = 0; side < 2; side++) {
                var picked = side == 1 == bottom;
                var at = segAt + new Vector2(2 * Scale + side * segment.X, 2 * Scale);
                var size = segment - new Vector2(0, 4 * Scale);
                ImGui.SetCursorScreenPos(at);
                if(ImGui.InvisibleButton($"##dpsrole{side}", size) && !picked) { config.CompactBottom = side == 1; changed = true; }
                var hovered = ImGui.IsItemHovered();
                if(picked) draw.AddRectFilled(at, at + size, ImGui.GetColorU32(side == 0 ? AmberLit : DpsPinkLit), size.Y / 2);
                else if(hovered) draw.AddRectFilled(at, at + size, ImGui.GetColorU32(TileHover), size.Y / 2);
                var word = side == 0 ? "Give" : "Receive";
                var wordSize = ImGui.CalcTextSize(word);
                draw.AddText(at + (size - wordSize) / 2, ImGui.GetColorU32(picked ? White : Muted), word);
                Tip(side == 0 ? "Give (top): yours into your target's - /slappy top <spot>" : "Receive (bottom): your target's into yours - /slappy bot <spot>");
            }
            ImGui.SetCursorScreenPos(segAt + new Vector2(0, segment.Y));
            return changed;
        }

        /// <summary>The dropdowns' bars in the DPS windows: thin, a muted violet apart from the settings' grey boxes.</summary>
        internal static void DpsHeaderStyle(bool push) {
            if(push) {
                ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.29f, 0.23f, 0.40f, 1f));
                ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.36f, 0.29f, 0.49f, 1f));
                ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.41f, 0.33f, 0.55f, 1f));
                ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4 * UiScale);
                ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(6 * UiScale, 2 * UiScale));
                ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, 3 * UiScale));
            } else {
                ImGui.PopStyleVar(3);
                ImGui.PopStyleColor(3);
            }
        }

        /// <summary>A dropdown drawn as the rest are: rounded, the tiles' colour.</summary>
        internal static void DpsComboStyle(bool push) {
            if(push) {
                ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2);
                ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12 * Scale, ImGui.GetStyle().FramePadding.Y));
                ImGui.PushStyleColor(ImGuiCol.FrameBg, TileBg);
                ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, TileHover);
                ImGui.PushStyleColor(ImGuiCol.Button, TileBg);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, TileHover);
            } else {
                ImGui.PopStyleColor(4);
                ImGui.PopStyleVar(2);
            }
        }

        internal float dpsWantHeight;   // (how tall the DPS window's insides want to be, everything open shown whole - its window fits that, up to a cap)

        private bool DpsWindowBody(float width) {
            var config = plugin.config;
            var changed = false;
            dpsWantHeight = 0f;
            if(SelfLalafell) {
                plugin.dpsPicking = -1;
                plugin.dpsPropOn = false;
                ImGui.TextDisabled("The dynamic penetration system isn't available to Lalafell.");
                return false;
            }
            var draw = ImGui.GetWindowDrawList();
            var left = ImGui.GetCursorScreenPos().X;
            var gap = 5 * Scale;

            // ---------------------------------------------------------------- NOW
            // (Slide: its speed set right there - whose hand or mouth, which of its speeds; Word: what it's doing, before the number)
            float closeAtX(Vector2 rowAt, float rowWidth) => rowAt.X + rowWidth - 20 * Scale - 6 * Scale;
            var rows = new List<(string Who, Vector4 Edge, int Which, Action<int>? Switch, string? Rate, float? Deep, Action? End, (nint Owner, int Kind)? Slide, string Word)>();
            if(SelfActor() is { } me) {
                foreach(var (from, on, which, _) in plugin.dpsNow) {
                    // (GPose: every one posed there - whoever's in it)
                    var posed = Client.IsGPosing;
                    if(!posed && from != me.Address && on != me.Address) continue;
                    // (fingering her: the hand's the one giving, she's taking - the other way round from a shaft)
                    var fingers = DpsHand(which) && plugin.FingeringNow(from, on, which);
                    var giving = fingers ? on == me.Address : from == me.Address;
                    var other = giving ? (fingers ? from : on) : (fingers ? on : from);
                    // (a posed hand: whose hand it is first - the one doing it)
                    var who = posed ? (from == on ? $"{plugin.ShownNameOf(from)}, on themselves" : DpsHand(which) || plugin.DpsPoseRim(from, on, which) ? $"{plugin.ShownNameOf(on)}  →  {plugin.ShownNameOf(from)}" : $"{plugin.ShownNameOf(from)}  →  {plugin.ShownNameOf(on)}")
                        : from == on ? "You, on yourself" : giving ? $"You  →  {plugin.ShownNameOf(other)}" : $"{plugin.ShownNameOf(other)}  →  You";
                    Action<int>? sw = plugin.CanSwitchDps(from, on, which) ? hole => plugin.SwitchDps(from, on, which, hole) : null;
                    var (f, o, w) = (from, on, which);
                    if(DpsHand(which)) {
                        var hand = which - DpsLeftHand;
                        var speed = on == me.Address ? (config.HandStrokes is { Length: 2 } strokes ? strokes[hand].Speed : 0f)
                            : plugin.RemoteFor(on)?.Hands[hand] is { Stroking: true } held ? held.StrokeSpeed : 0f;
                        // (fingering her, not stroking: said so)
                        rows.Add((who, giving ? Amber : DpsPink, which, sw, fingers ? (speed > 0 ? $"fingering {speed:0} / min" : "fingering") : speed > 0 ? $"{speed:0} / min" : "stroking", null, () => plugin.DpsEnd(f, o, w),
                            plugin.RateSlides(on, hand) ? (on, hand) : null, fingers ? "fingering " : string.Empty));
                    } else if(which == 2) {
                        // (the mouth, moved by its owner's settings: its speed - licking: nothing's in anything, no depth)
                        var moved = false; var licks = false;
                        foreach(var oral in plugin.oralNow) if(oral.From == from && oral.On == on) { moved = true; licks = oral.Lick; break; }
                        if(!moved) licks = plugin.OralLicked(from, on, which);
                        var kind = licks ? Plugin.RateLick : Plugin.RateBob;
                        rows.Add((who, giving ? Amber : DpsPink, which, sw, licks ? "licking" : null, licks ? null : plugin.DpsInsideNow(from, on, which) ?? 0f, () => plugin.DpsEnd(f, o, w),
                            moved && plugin.RateSlides(on, kind) ? (on, kind) : null, licks ? "licking " : string.Empty));
                    } else rows.Add((who, giving ? Amber : DpsPink, which, sw, null, plugin.DpsInsideNow(from, on, which) ?? 0f, () => plugin.DpsEnd(f, o, w), null, string.Empty));
                }
                if(plugin.dpsPropOn && plugin.dpsPropShown is >= 0 and <= 2 and var propAt)
                    rows.Add(("Test Toy  →  You", Teal, propAt, null, null, plugin.dpsPropDeep, () => plugin.dpsPropOn = false, null, string.Empty));
                else if(plugin.dpsPropOn && plugin.dpsPropShown is >= 3 and <= 5 and var propHands) {
                    // (in your hands: which - their stroke speed)
                    var hand = propHands == 4 ? 1 : 0;
                    var speed = config.HandStrokes is { Length: 2 } toyStrokes && toyStrokes[hand] != null ? toyStrokes[hand].Speed : 0f;
                    rows.Add(("You  →  Test Toy", Teal, propHands == 4 ? DpsRightHand : DpsLeftHand, null, propHands == 5 ? "both hands" : $"{speed:0} / min", null, () => plugin.dpsPropOn = false, null, string.Empty));
                }
            }
            // (GPose: the other things posed there - one carried, a leash, a balloon: ended here too)
            rowPicks.Clear();
            rowCogs.Clear();
            rowModes.Clear();
            // (Grab Tits: your hands on them - what they do, picked where the depth would be)
            if(plugin.GrabbingTits) {
                rowModes[rows.Count] = (Plugin.GrabTitsModeNames, plugin.config.GrabTitsMode, to => { plugin.SetGrabTitsMode(to); });
                rows.Add((plugin.GrabTitsWho, Amber, -1, null, null, null, () => plugin.ToggleGrabTits(), null, "Grab Tits"));
            }
            if(Client.IsGPosing) {
                foreach(var carry in plugin.sceneCarries.ToArray()) {
                    var (c, d, sc) = (carry.Carrier, carry.One.Target, carry);
                    // (the way of carrying: picked here - the carrier's own list isn't up for an actor)
                    rowPicks[rows.Count] = (CarryOrderNames, Math.Max(Array.IndexOf(CarryData.Order, sc.One.Kind), 0), to => sc.One.Kind = CarryData.Order[to]);
                    // (the cog: where the carried one is, off where that way has them - as the carry window's sliders)
                    rowCogs[rows.Count] = () => {
                        void Slide(string label, ref float value, float most, string format) {
                            ImGui.SetNextItemWidth(150 * Scale);
                            ImGui.SliderFloat(label, ref value, -most, most, format);
                        }
                        ImGui.TextDisabled("Carried one: moved");
                        Slide("Left / right##scx", ref sc.Nudge.X, 2f, "%.3f m");
                        Slide("Up / down##scy", ref sc.Nudge.Y, 2f, "%.3f m");
                        Slide("Forward / back##scz", ref sc.Nudge.Z, 2f, "%.3f m");
                        ImGui.TextDisabled("Turned");
                        Slide("Tip fwd / back##scrx", ref sc.Turn.X, 180f, "%.0f\u00b0");
                        Slide("Turn##scry", ref sc.Turn.Y, 180f, "%.0f\u00b0");
                        Slide("Roll##scrz", ref sc.Turn.Z, 180f, "%.0f\u00b0");
                        if(ImGui.Button("Reset##screset")) { sc.Nudge = default; sc.Turn = default; }
                    };
                    rows.Add(($"{plugin.ShownNameOf(c)}  →  {plugin.ShownNameOf(d)}", Teal, -1, null, null, null, () => plugin.SceneCarryRemove(c, d), null, "Carry"));
                }
                foreach(var (giver, receiver, hold) in plugin.GposeHandHolds()) {
                    var (g, r, h) = (giver, receiver, hold);
                    rowPicks[rows.Count] = (Plugin.SceneHoldNames, plugin.SceneHoldPick(g, r), to => plugin.SceneHoldPickSet(g, r, to));
                    rows.Add(($"{plugin.ShownNameOf(g)}  →  {plugin.ShownNameOf(r)}", Teal, -1, null, null, null, () => h.Releasing = true, null, "Hand hold"));
                }
                foreach(var (holder, line) in plugin.poseLeashes.ToArray()) {
                    var (h, l) = (holder, line.Actor);
                    var ln = line;
                    // (the cog: this leash's own - its length, the hand it's in, its look, its clip - and the chain's, all of them)
                    rowCogs[rows.Count] = () => {
                        var config = plugin.config;
                        var length = Math.Max((int)MathF.Round(ln.Length * 100), 10);
                        ImGui.SetNextItemWidth(150 * Scale);
                        if(ImGui.SliderInt(ln.Balloon ? "String length##plen" : "Chain length##plen", ref length, 10, 100, "%d%%")) ln.Length = Math.Clamp(length / 100f, 0.1f, 1f);
                        if(ImGui.Button($"{(ln.Side == 0 ? "Left hand" : "Right hand")}##pside")) { ln.Side = 1 - ln.Side; plugin.PoseLeashesChanged(); }
                        if(ImGui.IsItemHovered()) PluginTip.Action("Switch hands");
                        if(!ln.Balloon) {
                            ImGui.SetNextItemWidth(150 * Scale);
                            if(ImGui.BeginCombo("Look##plook", LeashSkinName(ln.Skin))) {
                                foreach(var (skinId, skinName, _) in LeashSkins)
                                    if(ImGui.Selectable(skinName, skinId == SkinPart(ln.Skin)) && skinId != SkinPart(ln.Skin))
                                        plugin.PoseLeashAdd(h, l, ln.Side, KnownSkin(LookKey(TypePart(ln.Skin), skinId, HandlePart(ln.Skin))));
                                ImGui.EndCombo();
                            }
                            if(ln.SpotRest != null && ImGui.Button("Clip back##pclip")) { ln.SpotRest = null; ln.SpotOut = 0; }
                        }
                        ImGui.Separator();
                        var size = (int)MathF.Round(Math.Clamp(config.LeashChainScale, 0.5f, 2f) * 100);
                        ImGui.SetNextItemWidth(150 * Scale);
                        if(ImGui.SliderInt(ln.Balloon ? "String scale##pscale" : "Chain scale##pscale", ref size, 50, 200, "%d%%")) config.LeashChainScale = Math.Clamp(size / 100f, 0.5f, 2f);
                        if(ImGui.IsItemDeactivatedAfterEdit()) plugin.Save();
                        if(!ln.Balloon) {
                            var off = (int)MathF.Round(config.LeashClearance * 100);
                            ImGui.SetNextItemWidth(150 * Scale);
                            if(ImGui.SliderInt("Keeps off the body##pclear", ref off, 0, 50, "%d cm")) config.LeashClearance = Math.Clamp(off / 100f, 0f, 0.5f);
                            if(ImGui.IsItemDeactivatedAfterEdit()) plugin.Save();
                            ImGui.TextDisabled("Ctrl + click / drag on the leashed one: where it's clipped on.");
                        }
                    };
                    rows.Add(($"{plugin.ShownNameOf(h)}  →  {plugin.ShownNameOf(l)}", Teal, -1, null, null, null, () => plugin.GposeLeashRemove(h, l), null, line.Balloon ? "Balloon" : "Leash"));
                }
            }
            for(var i = 0; i < rows.Count; i++) {
                var (who, edge, which, sw, rate, deep, end, slide, word) = rows[i];
                var at = ImGui.GetCursorScreenPos();
                var height = ImGui.GetFrameHeight() + 6 * Scale;
                draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(CardBg), 6 * Scale);
                draw.AddRectFilled(at, at + new Vector2(3 * Scale, height), ImGui.GetColorU32(edge), 6 * Scale, ImDrawFlags.RoundCornersLeft);
                var textY = at.Y + (height - ImGui.GetTextLineHeight()) / 2;
                var x = at.X + 10 * Scale;
                // (who into whom)
                var whoWidth = MathF.Min(ImGui.CalcTextSize(who).X, width * 0.38f);
                ImGui.PushClipRect(new Vector2(x, at.Y), new Vector2(x + whoWidth, at.Y + height), true);
                draw.AddText(new Vector2(x, textY), ImGui.GetColorU32(White), who);
                ImGui.PopClipRect();
                x += whoWidth + 12 * Scale;
                // (the spot: switchable - one you started - or just its name)
                var spotWidth = ImGui.CalcTextSize("Right hand").X + ImGui.GetFrameHeight() + 28 * Scale;
                ImGui.SetCursorScreenPos(new Vector2(x, at.Y + (height - ImGui.GetFrameHeight()) / 2));
                if(sw is { } doSwitch) {
                    DpsComboStyle(true);
                    ImGui.SetNextItemWidth(spotWidth);
                    var current = which;
                    if(ImGui.Combo($"##dpsnowspot{i}", ref current, DpsWindowSpots, DpsWindowSpots.Length) && current != which) doSwitch(current);
                    DpsComboStyle(false);
                    Tip("Switch to another spot - right away, as you are now");
                } else if(rowPicks.TryGetValue(i, out var pick)) {
                    // (not a DPS, with ways to it - carried, a hand held: which way)
                    DpsComboStyle(true);
                    spotWidth = 0;
                    foreach(var name in pick.Names) spotWidth = MathF.Max(spotWidth, ImGui.CalcTextSize(name).X);
                    spotWidth = MathF.Min(spotWidth + ImGui.GetFrameHeight() + 28 * Scale, at.X + width - x - 110 * Scale);
                    ImGui.SetNextItemWidth(spotWidth);
                    var current = pick.Current;
                    if(ImGui.Combo($"##dpsnowpick{i}", ref current, pick.Names, pick.Names.Length) && current != pick.Current) pick.Set(current);
                    DpsComboStyle(false);
                    var wordSize = ImGui.CalcTextSize(word);
                    draw.AddText(new Vector2(closeAtX(at, width) - 12 * Scale - wordSize.X, textY), ImGui.GetColorU32(Soft), word);
                } else {
                    var chipText = which < 0 ? word : DpsWindowSpots[Math.Clamp(which, 0, 5)];   // (not a DPS: what it is)
                    var chip = new Vector2(ImGui.CalcTextSize(chipText).X + 24 * Scale, ImGui.GetFrameHeight());
                    var chipAt = ImGui.GetCursorScreenPos();
                    draw.AddRectFilled(chipAt, chipAt + chip, ImGui.GetColorU32(TileBg), chip.Y / 2);
                    draw.AddText(chipAt + new Vector2(12 * Scale, (chip.Y - ImGui.GetTextLineHeight()) / 2), ImGui.GetColorU32(Soft), chipText);
                    spotWidth = chip.X;
                }
                x += spotWidth + 14 * Scale;
                // (the cog: this one's own settings - a carry's, a leash's)
                if(rowCogs.TryGetValue(i, out var cogBody)) {
                    var cog = 20 * Scale;
                    var cogAt = new Vector2(x - 6 * Scale, at.Y + (height - cog) / 2);
                    ImGui.SetCursorScreenPos(cogAt);
                    if(ImGui.InvisibleButton($"##dpsnowcog{i}", new Vector2(cog, cog))) ImGui.OpenPopup($"##dpsnowcogpop{i}");
                    if(ImGui.IsItemHovered()) draw.AddCircleFilled(cogAt + new Vector2(cog / 2, cog / 2), cog / 2, ImGui.GetColorU32(TileHover), 20);
                    IconText(draw, cogAt + new Vector2(cog / 2, cog / 2), FontAwesomeIcon.Cog, ImGui.IsItemHovered() ? White : Muted, 0.8f);
                    Tip("Settings for this one");
                    ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 8 * Scale);
                    ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2);
                    ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, ImGui.GetFrameHeight() / 2);
                    if(ImGui.BeginPopup($"##dpsnowcogpop{i}")) { cogBody(); ImGui.EndPopup(); }
                    ImGui.PopStyleVar(3);
                    x += cog + 4 * Scale;
                }
                // (the x: this one over)
                var close = 20 * Scale;
                var closeAt = new Vector2(at.X + width - close - 6 * Scale, at.Y + (height - close) / 2);
                ImGui.SetCursorScreenPos(closeAt);
                if(ImGui.InvisibleButton($"##dpsnowend{i}", new Vector2(close, close))) end?.Invoke();
                if(ImGui.IsItemHovered()) draw.AddCircleFilled(closeAt + new Vector2(close / 2, close / 2), close / 2, ImGui.GetColorU32(TileHover), 20);
                IconText(draw, closeAt + new Vector2(close / 2, close / 2), FontAwesomeIcon.Times, ImGui.IsItemHovered() ? White : Muted, 0.8f);
                Tip("End this one");
                // (how deep - a bar and the centimetres - or how fast)
                var metricRight = closeAt.X - 12 * Scale;
                if(rowModes.TryGetValue(i, out var modes) && metricRight - x > 44 * Scale) {
                    // (its modes: picked right here)
                    var comboWidth = 0f;
                    foreach(var name in modes.Names) comboWidth = MathF.Max(comboWidth, ImGui.CalcTextSize(name).X);
                    comboWidth = MathF.Min(comboWidth + ImGui.GetFrameHeight() + 28 * Scale, metricRight - x);
                    ImGui.SetCursorScreenPos(new Vector2(metricRight - comboWidth, at.Y + (height - ImGui.GetFrameHeight()) / 2));
                    DpsComboStyle(true);
                    ImGui.SetNextItemWidth(comboWidth);
                    var current = modes.Current;
                    if(ImGui.Combo($"##dpsnowmode{i}", ref current, modes.Names, modes.Names.Length) && current != modes.Current) modes.Set(current);
                    DpsComboStyle(false);
                    Tip("What the hands do - Cycle: each in turn");
                    // (how fast: in the room left of the modes)
                    var speedRight = metricRight - comboWidth - 8 * Scale;
                    if(speedRight - x > 40 * Scale) {
                        var speedWidth = MathF.Min(speedRight - x, 170 * Scale);
                        ImGui.SetCursorScreenPos(new Vector2(speedRight - speedWidth, at.Y + (height - ImGui.GetFrameHeight()) / 2));
                        ImGui.SetNextItemWidth(speedWidth);
                        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2);
                        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, ImGui.GetFrameHeight() / 2);
                        var speed = Math.Clamp(plugin.config.GrabTitsSpeed, 0.25f, 3f) * 100f;
                        var speedFormat = ImGui.CalcTextSize("Speed 300%").X + 14 * Scale <= speedWidth ? "Speed %.0f%%" : "%.0f%%";
                        if(ImGui.SliderFloat($"##dpsnowspeed{i}", ref speed, 25f, 300f, speedFormat)) plugin.config.GrabTitsSpeed = Math.Clamp(speed / 100f, 0.25f, 3f);
                        if(ImGui.IsItemDeactivatedAfterEdit()) plugin.Save();
                        if(ImGui.IsItemHovered() && !ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0) { plugin.config.GrabTitsSpeed = Math.Clamp(MathF.Round((speed + ImGui.GetIO().MouseWheel * 5f) / 5f) * 5f / 100f, 0.25f, 3f); plugin.Save(); }
                        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { plugin.config.GrabTitsSpeed = 1f; plugin.Save(); }
                        ImGui.PopStyleVar(2);
                        if(ImGui.IsItemHovered()) PluginTip.Show("Hand speed", null, ("Reset to 100%", "RMB"));
                    }
                } else if(slide is { } sliding && metricRight - x > 44 * Scale) {
                    // (its speed, set right here - by you or the one it's with: both see it)
                    var right = metricRight;
                    var sliderLeft = x;
                    float sliderWidth;
                    if(deep is { } bobbed) {
                        // (a shaft in the mouth: how deep still - the centimetres, and the bar if there's room)
                        var label = $"{bobbed * 100f:0.0} cm";
                        draw.AddText(new Vector2(right - ImGui.CalcTextSize(label).X, textY), ImGui.GetColorU32(Soft), label);
                        right -= ImGui.CalcTextSize("00.0 cm").X + 8 * Scale;
                        var room = right - x;
                        sliderWidth = room >= 150 * Scale ? Math.Clamp(room - 60 * Scale, 90 * Scale, 150 * Scale) : MathF.Max(room, 30 * Scale);
                        float barLeft = x + sliderWidth + 8 * Scale, barRight = right;
                        if(barRight - barLeft > 20 * Scale) {
                            var barY = at.Y + height / 2 - 3 * Scale;
                            var share = Math.Clamp(bobbed / 0.25f, 0f, 1f);
                            draw.AddRectFilled(new Vector2(barLeft, barY), new Vector2(barRight, barY + 6 * Scale), ImGui.GetColorU32(TileBg), 3 * Scale);
                            if(share > 0) draw.AddRectFilledMultiColor(new Vector2(barLeft, barY), new Vector2(barLeft + (barRight - barLeft) * share, barY + 6 * Scale),
                                ImGui.GetColorU32(Coral), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Coral));
                            DepthMarks(draw, $"dpsrow{who}{which}", bobbed, barLeft, barY - 0.5f * Scale, barRight - barLeft);
                        }
                    } else {
                        sliderWidth = MathF.Min(right - x, 170 * Scale);
                        sliderLeft = right - sliderWidth;
                        if(DpsHand(which) && sliderLeft - x > 18 * Scale) IconText(draw, new Vector2(sliderLeft - 12 * Scale, at.Y + height / 2), FontAwesomeIcon.HandPaper, Muted, 0.75f);
                    }
                    var (least, most) = Plugin.RateRange[sliding.Kind];
                    var shown = plugin.RateShown(sliding.Owner, sliding.Kind);
                    var value = float.IsFinite(shown) ? Math.Clamp(shown, least, most) : least;
                    // (what it's doing said too, where it fits)
                    var format = ImGui.CalcTextSize($"{word}000 / min").X + 14 * Scale <= sliderWidth ? $"{word}%.0f / min" : ImGui.CalcTextSize("000 / min").X + 14 * Scale <= sliderWidth ? "%.0f / min" : "%.0f";
                    ImGui.SetCursorScreenPos(new Vector2(sliderLeft, at.Y + (height - ImGui.GetFrameHeight()) / 2));
                    ImGui.SetNextItemWidth(sliderWidth);
                    ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2);
                    ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, ImGui.GetFrameHeight() / 2);
                    if(ImGui.SliderFloat($"##dpsnowrate{i}", ref value, least, most, format)) plugin.RateChange(sliding.Owner, sliding.Kind, value);
                    ImGui.PopStyleVar(2);
                    if(ImGui.IsItemHovered() && !ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0) plugin.RateChange(sliding.Owner, sliding.Kind, MathF.Round((value + ImGui.GetIO().MouseWheel * 5f) / 5f) * 5f);
                    if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) plugin.RateReset(sliding.Owner, sliding.Kind);
                    if(ImGui.IsItemHovered()) {
                        const string note = "Both partners can adjust the speed.";
                        if(plugin.RateMine(sliding.Owner, sliding.Kind))
                            PluginTip.Show(null, note, ("Adjust speed", "Wheel"), ("Restore default", "RMB"));
                        else PluginTip.Show(null, note, ("Adjust speed", "Wheel"));
                    }
                } else if(rate != null) {
                    var rateSize = ImGui.CalcTextSize(rate);
                    draw.AddText(new Vector2(metricRight - rateSize.X, textY), ImGui.GetColorU32(Soft), rate);
                    if(DpsHand(which)) IconText(draw, new Vector2(metricRight - rateSize.X - 14 * Scale, at.Y + height / 2), FontAwesomeIcon.HandPaper, Muted, 0.75f);
                } else if(deep is { } inside) {
                    var label = $"{inside * 100f:0.0} cm";
                    var labelWidth = ImGui.CalcTextSize("00.0 cm").X;
                    draw.AddText(new Vector2(metricRight - ImGui.CalcTextSize(label).X, textY), ImGui.GetColorU32(Soft), label);
                    var barRight = metricRight - labelWidth - 10 * Scale;
                    var barLeft = MathF.Max(x, barRight - 140 * Scale);
                    if(barRight - barLeft > 20 * Scale) {
                        var barY = at.Y + height / 2 - 3 * Scale;
                        var share = Math.Clamp(inside / 0.25f, 0f, 1f);
                        draw.AddRectFilled(new Vector2(barLeft, barY), new Vector2(barRight, barY + 6 * Scale), ImGui.GetColorU32(TileBg), 3 * Scale);
                        if(share > 0) draw.AddRectFilledMultiColor(new Vector2(barLeft, barY), new Vector2(barLeft + (barRight - barLeft) * share, barY + 6 * Scale),
                            ImGui.GetColorU32(Coral), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Coral));
                        DepthMarks(draw, $"dpsrow{who}{which}", inside, barLeft, barY - 0.5f * Scale, barRight - barLeft);
                    }
                }
                ImGui.SetCursorScreenPos(new Vector2(left, at.Y + height + 3 * Scale));
            }
            if(rows.Count > 0) ImGui.Dummy(new Vector2(1, 4 * Scale));

            // ---------------------------------------------------------------- START
            if(!Client.IsGPosing) {
                // (give or receive on the left - Auto align on the right, the same line)
                var bottom = config.CompactBottom;
                var segAt = ImGui.GetCursorScreenPos();
                // (the heart at the right, as tall as the two rows beside it - its buttons out; the rows narrower by it)
                var tileHeight = ImGui.GetFrameHeight() + 2 * Scale;
                var segHeight = ImGui.GetFrameHeight() + 2 * Scale;
                var heartSize = segHeight + gap + tileHeight;
                var inner = width - heartSize - gap * 1.5f;
                changed |= DpsRoleSwitch(inner, out var segmentWidth);
                bottom = config.CompactBottom;
                var segment = new Vector2(segmentWidth / 2 - 2 * Scale, segHeight);
                var afterSwitch = ImGui.GetCursorScreenPos();
                ImGui.SetCursorScreenPos(new Vector2(left + width - heartSize, segAt.Y));
                HeartRound("dpswindow", heartSize);
                changed |= DpsSwitch("dpsautoalign", "Auto align", ref config.AutoAlign, new Vector2(left + inner, segAt.Y + (segment.Y - 18 * Scale) / 2));
                Tip("Lined up on your partner before it starts - SimpleHeels moves you; animations synced with them.");
                if(rows.Count > 0) {
                    // (Stop all: between the switch and Auto align - only while something's going on)
                    var stopSize = new Vector2(ImGui.CalcTextSize("STOP").X + 14 * Scale, ImGui.GetTextLineHeight() + 4 * Scale);
                    var alignWidth = ImGui.CalcTextSize("Auto align").X + 8 * Scale + 36 * Scale;
                    var stopX = MathF.Max(segAt.X + segmentWidth + 8 * Scale, left + inner - alignWidth - 22 * Scale - stopSize.X);
                    ImGui.SetCursorScreenPos(new Vector2(stopX, segAt.Y + (segment.Y - stopSize.Y) / 2));
                    if(DpsPill("dpsstopall", "STOP", stopSize, Stop)) { plugin.DpsStopAll(); plugin.dpsPropOn = false; }
                    Tip("Ends every one going on with you - yours, and anyone's");
                }
                ImGui.SetCursorScreenPos(afterSwitch);
                ImGui.SetCursorScreenPos(new Vector2(left, segAt.Y + segment.Y + gap));
                // (the spots: short words, as many across as fit - the rest wrap)
                var least = 58 * Scale;
                var across = Math.Clamp((int)MathF.Floor((inner + gap) / (least + gap)), 1, 6);
                var tile = (inner - gap * (across - 1)) / across;
                var spotsAt = ImGui.GetCursorScreenPos();
                for(var k = 0; k < DpsTileOrder.Length; k++) {
                    var which = DpsTileOrder[k];
                    var column = k % across;
                    var row = k / across;
                    ImGui.SetCursorScreenPos(spotsAt + new Vector2(column * (tile + gap), row * (tileHeight + gap)));
                    var lit = bottom ? plugin.ReceivingIn(which) : plugin.GivingIn(which);
                    if(TextTile($"dpsgo{(bottom ? "r" : "g")}{which}", DpsShortSpots[which], tile, tileHeight, lit, bottom ? DpsPinkLit : AmberLit)) DpsSpotClicked(which, bottom);
                    BindPopup($"{(bottom ? "r" : "g")}{which}", DpsWindowSpots[which], 0, DpsCommandText(which, bottom));
                }
                DpsPartPicker();
                var spotRows = (DpsTileOrder.Length + across - 1) / across;
                ImGui.SetCursorScreenPos(new Vector2(left, spotsAt.Y + spotRows * (tileHeight + gap) + 3 * Scale));
                // (how fast you and your partner go - right-click: back to 100%)
                changed |= DpsSpeedSlider(width, "How fast you and your partner go");
                ImGui.SetCursorScreenPos(new Vector2(left, ImGui.GetCursorScreenPos().Y + 3 * Scale));
            } else {
                plugin.optionsWindow.DpsPose();
                ImGui.Dummy(new Vector2(1, 8 * Scale));
            }

            // ---------------------------------------------------------------- SETTINGS
            {
                // (a thin bar like the dropdowns below - no taller: a touch of colour at its left, its name, the arrow after it)
                var barAt = ImGui.GetCursorScreenPos();
                var open = config.DpsSettingsOpen;
                var barHeight = ImGui.GetFontSize() + 4 * Scale;
                var word = "Settings";
                var wordSize = ImGui.CalcTextSize(word);
                var barWidth = wordSize.X + 40 * Scale;
                var pressed = ImGui.InvisibleButton("##dpssettingsfold", new Vector2(barWidth, barHeight));
                var hovered = ImGui.IsItemHovered();
                if(hovered) draw.AddRectFilled(barAt, barAt + new Vector2(barWidth, barHeight), ImGui.GetColorU32(TileBg), 4 * Scale);
                draw.AddRectFilled(barAt, barAt + new Vector2(3 * Scale, barHeight), ImGui.GetColorU32(new Vector4(0.55f, 0.45f, 0.78f, 1f)), 2 * Scale);
                draw.AddText(barAt + new Vector2(10 * Scale, (barHeight - wordSize.Y) / 2), ImGui.GetColorU32(hovered ? White : Soft), word);
                IconText(draw, barAt + new Vector2(10 * Scale + wordSize.X + 10 * Scale, barHeight / 2), open ? FontAwesomeIcon.CaretDown : FontAwesomeIcon.CaretRight, hovered ? White : Soft, 0.8f);
                if(pressed) { config.DpsSettingsOpen = !open; changed = true; }
                // (at the bar's right: whether a DPS starting brings this window up)
                changed |= DpsSwitch("dpsautoopen", "Auto open", ref config.DpsAutoOpen, new Vector2(left + width, barAt.Y + (barHeight - 18 * Scale) / 2));
                Tip("Open this window when a DPS starts");
                // (between the two: everyone in a DPS around you started over together - as /slappy sync)
                {
                    var syncLabel = "Sync Animations";
                    var syncSize = new Vector2(ImGui.CalcTextSize(syncLabel).X + 22 * Scale, barHeight);
                    var from = barAt.X + barWidth + 8 * Scale;
                    var to = left + width - 36 * Scale - ImGui.CalcTextSize("Auto open").X - 16 * Scale;
                    if(to - from >= syncSize.X) {
                        ImGui.SetCursorScreenPos(new Vector2(from + (to - from - syncSize.X) / 2, barAt.Y));
                        if(DpsPill("dpssyncanims", syncLabel, syncSize, new Vector4(0.30f, 0.30f, 0.35f, 1f), true)) plugin.AnimSyncCommand();
                        Tip("Start everyone's DPS animations around you over together - on your screen");
                    }
                }
                ImGui.SetCursorScreenPos(new Vector2(left, barAt.Y + barHeight + 4 * Scale));
                if(!open) return changed;   // (folded: just its name)
                // (GPose, or an actor of yours about: whose settings these are - yours, or an actor's own - above the presets)
                plugin.DrawGposeProfilePicker(Scale);
                // (one row: the presets and Save on the left - the test toy and your spots' setup on the right; the toy lit while
                // it's out - its settings then a dropdown of their own, first among the rest)
                {
                    var pillHeight = ImGui.GetFrameHeight();
                    var setupLabel = "Configure Holes";
                    var setupSize = new Vector2(ImGui.CalcTextSize(setupLabel).X + 22 * Scale, pillHeight);
                    var toyLabel = "Test Toy";
                    var toySize = new Vector2(ImGui.CalcTextSize(toyLabel).X + 22 * Scale, pillHeight);
                    var rowAt = ImGui.GetCursorScreenPos();
                    var rightWidth = setupSize.X + gap + toySize.X;
                    DpsComboStyle(true);
                    var saveWidth = ImGui.CalcTextSize("Save").X + ImGui.GetStyle().FramePadding.X * 2;
                    var presetWidth = MathF.Max(90 * Scale, width - rightWidth - gap * 2 - saveWidth - ImGui.GetStyle().ItemSpacing.X);
                    changed |= plugin.DpsPresetsBar(Scale, presetWidth / Scale, false);
                    DpsComboStyle(false);
                    var presetEnd = ImGui.GetCursorScreenPos();
                    ImGui.SetCursorScreenPos(new Vector2(left + width - setupSize.X, rowAt.Y));
                    if(DpsPill("dpssetup", setupLabel, setupSize, TileBg, true)) plugin.dpsConfigWindow.Toggle();
                    Tip("Where your spots are and how they're entered");
                    ImGui.SetCursorScreenPos(new Vector2(left + width - rightWidth, rowAt.Y));
                    var toyOn = plugin.dpsPropOn;
                    if(toyOn ? DpsHazardPill("dpstoy", toyLabel, toySize) : DpsPill("dpstoy", toyLabel, toySize, DpsPinkLit, true)) plugin.dpsPropOn = !toyOn;
                    Tip(toyOn ? "Put the test toy away" : "A pink toy of your own, on your screen only, going in and out by itself - you react to it as to a pair's");
                    ImGui.SetCursorScreenPos(new Vector2(left, MathF.Max(presetEnd.Y, rowAt.Y + pillHeight + 4 * Scale)));
                }
                // (the sections: thin dropdowns, each lit while in use - scrolling in whatever height the window has left)
                var rest = MathF.Max(ImGui.GetContentRegionAvail().Y, 60 * Scale);
                var sectionsTop = ImGui.GetCursorPosY();
                if(ImGui.BeginChild("##dpssections", new Vector2(width, rest), false)) {
                    DpsHeaderStyle(true);
                    ImGui.PushItemWidth(MathF.Min(200 * Scale, width - 120 * Scale));
                    // (the test toy out: its settings a dropdown of their own, lit - first)
                    if(plugin.dpsPropOn && DpsHazardHeader("Test Toy###dpstoysettings")) {
                        ImGui.Indent();
                        changed |= plugin.optionsWindow.DpsToySettings(config);
                        ImGui.Unindent();
                    }
                    changed |= plugin.DrawDpsSettingsFor(c => plugin.optionsWindow.DpsSections(c));
                    ImGui.PopItemWidth();
                    DpsHeaderStyle(false);
                    dpsWantHeight = sectionsTop + ImGui.GetCursorPosY();   // (all of what's open in there, whole)
                }
                ImGui.EndChild();
            }
            return changed;
        }

        private int capturingSoFar;

    }
}
