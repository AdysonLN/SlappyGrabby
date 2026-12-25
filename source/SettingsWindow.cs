using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal sealed class SettingsWindow : Window {
        private readonly Plugin plugin;

        public SettingsWindow(Plugin plugin) : base($"Slappy & Grabby {BuildVersion}###GrabbySlappy") {
            this.plugin = plugin;
            // (as wide as it's dragged - what fits shows more: icons, then their names, then Together and Fun side by
            // side; vertical resizing affects the open pair list only. Ctrl + wheel scales everything.)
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
        internal static readonly Vector4 Violet = new(0.74f, 0.6f, 1f, 1f);
        internal static readonly Vector4 VioletLit = new(0.47f, 0.33f, 0.8f, 1f);
        internal static readonly Vector4 Amber = new(1f, 0.72f, 0.3f, 1f);
        internal static readonly Vector4 AmberLit = new(0.82f, 0.5f, 0.12f, 1f);
        internal static readonly Vector4 Sky = new(0.45f, 0.72f, 1f, 1f);
        internal static readonly Vector4 Muted = new(0.66f, 0.62f, 0.6f, 1f);
        internal static readonly Vector4 Soft = new(0.93f, 0.9f, 0.87f, 1f);
        internal static readonly Vector4 Good = new(0.5f, 0.92f, 0.55f, 1f);
        internal static readonly Vector4 Wait = new(1f, 0.8f, 0.4f, 1f);
        // (the cards', panels' and tiles' grounds: the Dalamud theme's own - its frames, its menu bar, its buttons. The panels
        // not in its frames' colour: some themes have it white and barely there - a light grey at the panels' opacity)
        internal static Vector4 CardBg => Theme(ImGuiCol.FrameBg);
        private static Vector4 PanelBackground => Theme(ImGuiCol.MenuBarBg) with { W = 0.62f };
        internal static Vector4 TileBg => Theme(ImGuiCol.Button);
        internal static Vector4 TileHover => Theme(ImGuiCol.ButtonHovered);
        internal static Vector4 ChromeHover => ImGui.GetStyle().Colors[(int)ImGuiCol.TitleBgActive];
        internal static Vector4 ChromeActive => Vector4.Lerp(ChromeHover, White, 0.24f);
        private static Vector4 Theme(ImGuiCol which) => ImGui.ColorConvertU32ToFloat4(ImGui.GetColorU32(which));
        internal static readonly Vector4 Stop = new(0.78f, 0.14f, 0.16f, 1f);
        internal static readonly Vector4 StopHover = new(0.92f, 0.22f, 0.24f, 1f);

        private bool syncOpen;
        private Vector2 sizeLeast, sizeMost;
        private const float MinZoom = 0.7f, MaxZoom = 2.5f;
        private const string ZoomKey = "GrabbySlappy";   // (its entry in WindowZooms: the window's id, as the other windows' are)
        private float kept = -1f;      // (how big it's drawn - Ctrl + the wheel; -1: not read from the config yet)
        private double scaleNoticeUntil;
        private string scalePercent = string.Empty;
        private int keysDrawnFrame;  // (the frame the keybinds tab caught keys in - not caught twice)

        // Use the previous frame's measured bounds when dragging a window edge.
        public override void PreDraw() {
            // (the Dalamud theme's own window and title bar, as the other windows)
            ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
            if(sizeMost.X > 0f) ImGui.SetNextWindowSizeConstraints(sizeLeast, sizeMost);
            foldHoveredBefore = foldHovered;
            foldHovered = null;
        }

        public override void PostDraw() => ImGui.PopStyleColor();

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
            lastSyncState = null;
            draftOrder = null;
            draggingSection = -1;
            // (the first time: the introduction over it)
            if(!plugin.config.IntroSeen) plugin.introWindow.IsOpen = true;
        }

        /// <summary>A row's card behind something else (the Quick Bar): the same back, the same strip of colour.</summary>
        internal static void CardBack(ImDrawListPtr draw, Vector2 min, Vector2 max, Vector4 accent) {
            draw.AddRectFilled(min, max, ImGui.GetColorU32(PanelBackground), 10 * Scale);
            draw.AddRectFilled(min, new Vector2(min.X + 3 * Scale, max.Y), ImGui.GetColorU32(accent), 10 * Scale, ImDrawFlags.RoundCornersLeft);
        }

        // (the rows' buttons: the Quick Bar reads them here too - one added to a row can go on it, nothing else to do)
        internal static (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] TogetherTiles(Plugin plugin) => new (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] {
            ("hold", FontAwesomeIcon.HandHoldingHeart, "Hands", plugin.AnyHandHeld(), plugin.HoldCommand, "Your target's hand taken (within 5 m) - their hand again: let go. Nobody targeted: let go of everyone.  (/slappy hold)"),
            ("carry", FontAwesomeIcon.PeopleCarry, "Carry", plugin.carries.Exists(c => c.On), () => plugin.CarryCommand(), "Pick up your target (stand right by them) - a pair, who's asked first, or an NPC. Up to four at once.\nOn someone you carry: puts them down. Nobody targeted: the list of who you carry.  (/slappy carry)"),
            // (Tail Drag: hidden from the main window for now - /slappy tail and its keybind still work)
            // ("tail", FontAwesomeIcon.Paw, "Tail Drag", plugin.tailDrag != null, plugin.TailDragCommand, "A hand takes your target's tail (stand right by them) - walking off, you drag them along behind you by it.\nA pair is asked first (as for carrying), an NPC isn't. On them again: let go. Nobody targeted: who you drag.  (/slappy tail)"),
            ("kiss", FontAwesomeIcon.Kiss, "Kiss", plugin.kissTimedOn != 0 && plugin.kissTimedEnd != DateTime.MaxValue, plugin.KissTargetCommand, "A short kiss on your target, right by you - a pair is asked first, unless they always allow you.  (/slappy kiss target)"),
            ("hug", FontAwesomeIcon.Heart, "Hug", plugin.hugOn != 0, plugin.HugCommand, "Your arms round your target, from wherever you stand by them - again: let go.  (/slappy hug)"),
            ("leash", FontAwesomeIcon.Link, "Leash", plugin.leashLines.Count > 0 || plugin.leashCarry, () => plugin.LeashCommand(null), "Pick a leash and take it in your hands, then hold Ctrl or Alt and click someone close to clip it on.  (/slappy leash)"),
        };

        internal static (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] FunTiles(Plugin plugin) => new (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] {
            ("fight", FontAwesomeIcon.FistRaised, "Fight", plugin.fightOn, () => plugin.FightCommand(string.Empty), "A fight with your target - or the fight's menu.  (/slappy fight)"),
            ("phone", FontAwesomeIcon.MobileAlt, "Phone", plugin.phoneUp, plugin.PhoneCommand, "A phone in your hand - selfies, the back camera, or watch yourself hold it.  (/slappy phone)"),
            ("dangle", FontAwesomeIcon.Feather, "Dangle", (plugin.config.DangleParts & LooseAll) != 0, plugin.dangleWindow.Toggle, "Which of your limbs hang loose.  (/slappy dangle)"),
            ("balloon", BalloonIcon, "Balloon", plugin.leashLines.Exists(l => l.Balloon), plugin.BalloonButton, "Your target on a string, floating above your hand like a balloon - an NPC or a pair. Nobody targeted: the Balloons window.  (/slappy balloon)"),
        };

        internal static (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] CharacterTiles(Plugin plugin) => new (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] {
            ("face", FontAwesomeIcon.Smile, "Face", plugin.mainConfig.IdleFace != 0, plugin.idleFaceWindow.Toggle, "Pick an idle face - worn out of a DPS. Pairs near you see it too.  (/slappy faces - or /slappy face <name>)"),
            ("signs", FontAwesomeIcon.HandPaper, "Signs", plugin.characterSign.Kind != Gesture.None, plugin.signsWindow.Toggle, "Raise either hand or both and make a sign.  (/slappy signs - or /slappy sign <name>)"),
            ("props", FontAwesomeIcon.GlassMartiniAlt, "RP Props", plugin.RpAnyMine, plugin.rpWindow.Toggle, "Drinks, smokes, flowers, a microphone, a camera: hold them and use them.  (/slappy props)"),
        };

        /// <summary>A button as it is now: waiting for an answer - or missing a target.</summary>
        internal static (bool Waiting, bool Missing) TileNow(Plugin plugin, string id, bool lit) {
            var waiting = id == "carry" && plugin.carries.Exists(c => !c.On && c.To.Length > 0) ||
                id == "kiss" && plugin.kissTimedOn != 0 && plugin.kissTimedEnd == DateTime.MaxValue;
            var needsTarget = id == "kiss" && plugin.kissTimedOn == 0 || id is "hug" or "tail" && !lit;
            return (waiting, needsTarget && Targets.Target == null);
        }

        /// <summary>A DPS spot as its row has it: its letter and its name.</summary>
        internal static (string Letter, string Name) Spot(int which) {
            foreach(var spot in CompactSpots) if(spot.Which == which) return (spot.Letter, spot.Name);
            return ("?", DpsNames[which]);
        }

        internal static bool TileOnTarget(string id) => id is not ("phone" or "dangle" or "leash" or "face" or "signs" or "props");

        internal static int TileKeyCombo(Plugin plugin, string id) => id switch {
            "hold" => plugin.config.HoldHandsKey, "carry" => plugin.config.CarryKey, "tail" => plugin.config.TailDragKey, "kiss" => plugin.config.LipKissKey,
            "hug" => plugin.config.HugKey, "leash" => plugin.config.LeashKey, _ => 0
        };

        public override void Draw() {
            var config = plugin.config;
            var changed = false;
            var style = ImGui.GetStyle();
            if(!string.IsNullOrEmpty(plugin.hookProblem)) {
                ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), plugin.hookProblem);
                ImGui.Spacing();
            }
            // (parts of the bone update that keep failing: left out for up to a minute, then tried again - FrameSteps.cs)
            if(plugin.frameLists?.Resting is { Length: > 0 } resting) {
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.75f, 0.4f, 1f));
                ImGui.TextWrapped($"Paused after errors, tried again by itself: {resting}.");
                ImGui.PopStyleColor();
                if(ImGui.IsItemHovered()) ImGui.SetTooltip("Everything else goes on. What went wrong is in /xllog.");
                ImGui.Spacing();
            }
            // (the last game closed with us in it: what was running, till it's clicked or the plugin's loaded again)
            if(CrashNote.Now is { Closed.Length: > 0 } crash) {
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.75f, 0.4f, 1f));
                ImGui.TextWrapped(crash.Closed);
                ImGui.PopStyleColor();
                if(ImGui.IsItemHovered()) ImGui.SetTooltip("Tell this if you report a crash. Click: hide it.");
                if(ImGui.IsItemClicked()) crash.Closed = string.Empty;
                ImGui.Spacing();
            }
            plugin.PictureOffNotice();
            // ---- the window: as wide as it's dragged - what fits shows more (icons; their names too; then Together
            // and Fun side by side), as tall as what's in it. The text: Dalamud's own size - and Ctrl + the wheel on top, kept
            // (none kept yet: the size last picked for any window, as the other windows open)
            var left = ImGui.GetCursorPosX();
            var padding = style.WindowPadding;
            var size = ImGui.GetWindowSize();
            changed |= plugin.pairSizing.BeginFrame(size.Y, ImGui.IsMouseDown(ImGuiMouseButton.Left));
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
            var tiles = TogetherTiles(plugin);
            var fun = FunTiles(plugin);
            var character = CharacterTiles(plugin);
            var togetherWide = TileRowWidth(tiles, true);
            var funWide = TileRowWidth(fun, true);
            var footer = 56 * Scale + (plugin.IsDev() ? 6 : 5) * 30 * Scale + 70 * Scale + 30 * Scale;
            var least = MathF.Max(MathF.Max(footer, DpsRowWidth(false)), MathF.Max(MathF.Max(TileRowWidth(tiles, false), TileRowWidth(fun, false)), 330 * Scale));

            var sideWide = MathF.Max(togetherWide + BlockGap + funWide, least);
            var layout = Math.Clamp(size.X - padding.X * 2, least, sideWide);
            plugin.layoutLeft = left;
            // (a key being set from a button's right-click: caught here, the keybinds tab not open - and a mouse button just
            // set let go of: till then no key's button takes a click)
            if(plugin.CapturingKey != 0 || plugin.CaptureMouseGuard > 0) UpdateKeyCapture(config);

            if(!MainLayout.Valid(config.SectionOrder)) config.SectionOrder = MainLayout.Default();
            if(draftOrder != null) changed |= EditBar(layout);
            var editing = draftOrder != null;
            var order = draftOrder ?? config.SectionOrder;
            var origin = editing ? ImGui.GetCursorScreenPos() : default;
            Span<float> edges = stackalloc float[order.Length + 1];
            var moving = draggingSection;
            var target = moving;
            var nudgeFrom = -1;
            var nudgeBy = 0;
            var blend = 1f;
            if(editing) {
                edges[0] = 0;
                for(var i = 0; i < order.Length; i++)
                    edges[i + 1] = edges[i] + editHeight[(int)order[i]];
                if(moving >= 0) {
                    var mouse = ImGui.GetMousePos() - origin;
                    if(mouse.X >= 0 && mouse.X <= layout && mouse.Y >= -BlockGap && mouse.Y <= edges[^1] + BlockGap)
                        target = MainLayout.DropIndex(edges, moving, mouse.Y - grabOffset);
                }
                blend = MainLayout.Blend(ImGui.GetIO().DeltaTime);
            }
            // Paint the lifted card last. Positions are relative to the window so scrolling remains independent.
            for(var pass = 0; pass < order.Length; pass++) {
                var i = pass;
                if(moving >= 0 && pass >= moving) i = pass == order.Length - 1 ? moving : pass + 1;
                var section = order[i];
                var key = (int)section;
                var start = Vector2.Zero;
                var hovered = false;
                var arrow = 0;
                if(editing) {
                    var y = MainLayout.RowPosition(edges, i, moving, target);
                    if(i == moving) {
                        y = Math.Clamp(ImGui.GetMousePos().Y - origin.Y - grabOffset, 0, MathF.Max(0, edges[^1] - editHeight[key]));
                    } else if(editHeight[key] > 0) {
                        y = MainLayout.Slide(editY[key], y, blend);
                    }
                    editY[key] = y;
                    start = origin + new Vector2(0, MathF.Round(y));
                    var h = section == MainSection.Toolbar ? 34 * Scale : RowHeight;
                    var centre = start + new Vector2(layout / 2, h / 2);
                    var button = 26 * Scale;
                    ImGui.PushID(key);
                    for(var direction = -1; direction <= 1; direction += 2) {
                        if(i + direction < 0 || i + direction >= order.Length) continue;
                        ImGui.SetCursorScreenPos(centre + new Vector2(direction * GripOffset - button / 2, -button / 2));
                        if(ImGui.InvisibleButton(direction < 0 ? "##up" : "##down", new Vector2(button)) && moving < 0) {
                            nudgeFrom = i;
                            nudgeBy = direction;
                        }
                        if(ImGui.IsItemHovered()) arrow = direction;
                    }
                    ImGui.SetCursorScreenPos(start);
                    ImGui.InvisibleButton("##move", new Vector2(layout, h));
                    hovered = ImGui.IsItemHovered();
                    if(ImGui.IsItemActive() && moving < 0) {
                        if(ImGui.IsMouseClicked(ImGuiMouseButton.Left)) grabOffset = ImGui.GetMousePos().Y - start.Y;
                        if(ImGui.IsMouseDragging(ImGuiMouseButton.Left)) draggingSection = i;
                    }
                    ImGui.PopID();
                    ImGui.SetCursorScreenPos(start);
                    if(i == moving) {
                        var draw = ImGui.GetWindowDrawList();
                        draw.AddRectFilled(start, start + new Vector2(layout, editHeight[key] - BlockGap),
                            ImGui.GetColorU32(ImGuiCol.WindowBg), 8 * Scale);
                    }
                }

                ImGui.BeginDisabled(editing || (!config.Enabled && section != MainSection.Toolbar));
                switch(section) {
                    case MainSection.Toolbar:
                        changed |= CompactToolbar(layout, i == order.Length - 1);
                        break;
                    case MainSection.RightNow:
                        DrawRightNow();
                        break;
                    case MainSection.Together:
                    case MainSection.Fun:
                        if(!editing && layout >= sideWide - 1f && i + 1 < order.Length && MainLayout.ShareRow(section, order[i + 1])) {
                            var top = ImGui.GetCursorScreenPos();
                            var available = layout - BlockGap;
                            var first = section == MainSection.Together ? togetherWide : funWide;
                            var share = MathF.Round(available * first / (togetherWide + funWide));
                            DrawActions(section, share);
                            ImGui.SetCursorScreenPos(top + new Vector2(share + BlockGap, 0));
                            DrawActions(order[++i], available - share);
                            ImGui.SetCursorScreenPos(new Vector2(top.X, top.Y + RowHeight + BlockGap));
                            DrawCharacter();
                        } else {
                            DrawActions(section, layout);
                            if(section == MainSection.Fun) DrawCharacter();
                        }
                        break;
                    case MainSection.Dps:
                        changed |= DpsRow(layout, layout >= DpsRowWidth(true));
                        break;
                    case MainSection.Sync:
                        DrawSyncCard();
                        break;
                }
                ImGui.EndDisabled();
                if(editing) {
                    var height = ImGui.GetCursorScreenPos().Y - start.Y;
                    editHeight[key] = height;
                    if(moving < 0) edges[i + 1] = edges[i] + height;
                    EditHandle(section, start, new Vector2(start.X + layout, start.Y + height - BlockGap),
                        hovered, moving == i, arrow, i, order.Length);
                }
                if(!editing) pass = i; // A wide row may have consumed two sections.
            }
            if(editing) {
                ImGui.SetCursorScreenPos(origin + new Vector2(0, edges[^1]));
                if(nudgeFrom >= 0) MainLayout.Move(order, nudgeFrom, nudgeFrom + nudgeBy);
                if(moving >= 0 && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
                    if(ImGui.IsMouseReleased(ImGuiMouseButton.Left)) MainLayout.Move(order, moving, target);
                    draggingSection = -1;
                }
            }

            // (your own character's: the face and the signs - a row of its own under Fun, its own colour)
            void DrawCharacter() => TileRow("character", "CHARACTER", Violet, VioletLit, character, layout, true);

            void DrawActions(MainSection section, float width) {
                if(section == MainSection.Together)
                    TileRow("together", "TOGETHER", Coral, CoralLit, tiles, width, width >= togetherWide - 1f);
                else TileRow("fun", "FUN", Teal, TealLit, fun, width, width >= funWide - 1f);
            }

            void DrawRightNow() {
                var stopWidth = ImGui.CalcTextSize("STOP ALL").X + 42 * Scale;
                BeginCard(Coral);
                var cardStartY = ImGui.GetCursorPosY();
                nowRight = CardInsetLeft + layout - CardInset * 2 - stopWidth - 12 * Scale;
                var anything = false;
                anything |= NowHands();
                // (each with its x: that one over)
                if(plugin.kissTimedOn != 0 && plugin.kissTimedEnd == DateTime.MaxValue) {
                    if(NowRow(FontAwesomeIcon.Clock, "Kiss", $"Waiting for {plugin.NameOf(plugin.kissTimedOn)}", null, "kissnow")) plugin.EndKissFromUi();
                    anything = true;
                } else if(plugin.KissingNow(out var kissed)) { if(NowRow(FontAwesomeIcon.Kiss, "Kiss", plugin.NameOf(kissed), null, "kissnow")) plugin.EndKissFromUi(); anything = true; }
                if(plugin.hugOn != 0) { if(NowRow(FontAwesomeIcon.Heart, "Hug", plugin.NameOf(plugin.hugOn), null, "hugnow")) plugin.HugRelease(); anything = true; }
                foreach(var c in plugin.carries.ToArray()) { if(NowRow(c.On ? FontAwesomeIcon.PeopleCarry : FontAwesomeIcon.Clock, c.On ? "Carrying" : "Carry", (c.On ? "" : "Waiting for ") + (c.Name.Length > 0 ? c.Name : plugin.NameOf(c.Target)), null, $"carry{c.Target:X}")) plugin.CarryStopOne(c, string.Empty); anything = true; }
                foreach(var l in plugin.leashLines.ToArray()) { if(NowRow(FontAwesomeIcon.Link, "Leash", $"on {plugin.NameOf(l.Actor)}", null, $"leash{l.Actor:X}{l.Slot}")) plugin.UnclipLeash(l.Actor); anything = true; }
                if(plugin.leashLines.Count == 0 && plugin.leashCarry) { if(NowRow(FontAwesomeIcon.Link, "Leash", "in your hands", null, "leashcarry")) { plugin.HideMyLeashNow(); plugin.leashCarry = false; } anything = true; }
                if(plugin.fightOn) { if(NowRow(FontAwesomeIcon.FistRaised, "Fight", "you're in one", null, "fightnow")) plugin.FightCommand("leave"); anything = true; }
                if(plugin.phoneUp) { if(NowRow(FontAwesomeIcon.MobileAlt, "Phone", "in your hand", null, "phonenow")) plugin.PutPhoneAway(); anything = true; }
                var animOn = plugin.AnimOn;
                var animShown = NowAnimation(animOn);
                anything |= animOn;
                if(plugin.RpMineNamed() is { Length: > 0 } props) { if(NowRow(FontAwesomeIcon.Smoking, "Props", props, null, "propsnow")) plugin.PutPropsAway(false); anything = true; }
                if(plugin.HoldingToys) { if(NowRow(FontAwesomeIcon.HandHolding, "Toys", plugin.toyInHand[0] >= 0 && plugin.toyInHand[1] >= 0 ? "in both hands" : "in your hand", null, "toysnow")) plugin.toyInHand[0] = plugin.toyInHand[1] = -1; anything = true; }
                var remoteRow = 0;
                foreach(var (label, stop) in plugin.RemoteToyRows()) { if(NowRow(FontAwesomeIcon.Bolt, "Toy remote", label, null, $"remotenow{remoteRow++}")) stop(); anything = true; }
                if((config.DangleParts & LooseAll) != 0) { if(NowRow(FontAwesomeIcon.Feather, "Dangle", "your limbs hang loose", null, "danglenow")) { config.DangleParts = 0; changed = true; } anything = true; }
                if(!anything) {
                    var dps = plugin.GrabbingTits;
                    if(plugin.dpsNow.Length > 0 && SelfActor() is { } me) {
                        foreach(var pair in plugin.dpsNow)
                            if(pair.From == me.Address || pair.On == me.Address) { dps = true; break; }
                    }
                    if(dps || !animShown) {
                        ImGui.AlignTextToFramePadding();
                        ImGui.TextColored(dps ? Amber : Muted, dps ? "DPS active" : "No active interactions");
                    }
                    anything = dps;
                }
                if(!animShown && plugin.AnimIdle() is { } idle) NowRow(FontAwesomeIcon.Film, "Animation", idle, null);
                var rowsEnd = ImGui.GetCursorPosY();
                var height = MathF.Max(rowsEnd - cardStartY - style.ItemSpacing.Y, 30 * Scale);
                ImGui.SetCursorPos(new Vector2(CardInsetLeft + layout - CardInset * 2 - stopWidth, cardStartY));
                if(StopButton(new Vector2(stopWidth, height), anything)) StopAll();
                if(ImGui.IsItemHovered()) PluginTip.Show("Stop all", "End current interactions, including DPS, leashes and fights. /slappy stop", ("Stop all", "LMB"));
                ImGui.SetCursorPosY(MathF.Max(rowsEnd, cardStartY + height + style.ItemSpacing.Y));
                EndCard(layout);
            }

            void DrawSyncCard() {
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

            if(changed) plugin.Save();
            // Subtract only the list viewport. Cards above and below Sync keep their measured heights.
            var view = ImGui.GetMainViewport();
            var tall = ImGui.GetCursorPosY() + padding.Y;
            Flags = tall > view.Size.Y && !ImGui.GetIO().KeyCtrl ? Flags & ~ImGuiWindowFlags.NoScrollWithMouse : Flags | ImGuiWindowFlags.NoScrollWithMouse;
            var wanted = new Vector2(MathF.Round(layout + padding.X * 2), MathF.Round(MathF.Min(tall, view.Size.Y)));
            var bounds = plugin.pairSizing.Measure(tall,view.Size.Y);
            sizeLeast = new Vector2(MathF.Ceiling(least + padding.X * 2), bounds.Min);
            sizeMost = new Vector2(MathF.Ceiling(sideWide + padding.X * 2), bounds.Max);
            if(MathF.Abs(size.X - wanted.X) > 1f || size.Y != wanted.Y) {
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
            plugin.PutPropsAway();
            // (your sign and your face too - unless they're set to be kept)
            if(!plugin.mainConfig.PreserveSign) plugin.LowerSign();
            if(!plugin.mainConfig.PreserveEmotion && (plugin.mainConfig.IdleFace != 0 || plugin.mainConfig.IdleFaceMouth != 0)) {
                plugin.WearIdleFace(0);
                plugin.mainConfig.IdleFaceMouth = 0;
                plugin.Save();
            }
            // (the limbs stop hanging loose - all of them)
            if((plugin.config.DangleParts & LooseAll) != 0 && !plugin.config.PermaDangle) { plugin.config.DangleParts = 0; plugin.Save(); }
            if(plugin.fightOn) plugin.FightCommand("leave");
            Say("[Slappy & Grabby] stopped everything.");
        }

        // ---------------------------------------------------------------- the rows: small buttons

        private static readonly (int Which, string Letter, string Name)[] CompactSpots = { (0, "P", "Pussy"), (1, "A", "Anus"), (2, "O", "Oral"), (DpsTits, "T", "Titjob"), (DpsLeftHand, "L", "Left hand"), (DpsRightHand, "R", "Right hand") };

        /// <summary>The plugin's on / off switch (its version on hover) - in the footer, big window and small.</summary>
        private bool OnOffSwitch(Vector2 switchAt) {
            var config = plugin.config;
            var changed = false;
            var draw = ImGui.GetWindowDrawList();
            var switchSize = new Vector2(44 * Scale, 20 * Scale);
            ImGui.SetCursorScreenPos(switchAt);
            if(ImGui.InvisibleButton("##compacton", switchSize)) { config.Enabled = !config.Enabled; changed = true; }
            Tip($"The whole plugin on or off.  (version {BuildVersion})");
            var on = config.Enabled;
            draw.AddRectFilled(switchAt, switchAt + switchSize, ImGui.GetColorU32(on ? ImGuiCol.CheckMark : ImGuiCol.FrameBg), switchSize.Y / 2);
            var contrast = ImGui.GetColorU32(on ? ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg] with { W = 1 } : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]);   // (the theme's own, as the other switches)
            var knob = switchSize.Y / 2 - 2 * Scale;
            draw.AddCircleFilled(switchAt + new Vector2(on ? switchSize.X - switchSize.Y / 2 : switchSize.Y / 2, switchSize.Y / 2), knob, contrast, 20);
            var word = on ? "ON" : "OFF";
            var wordSize = ImGui.CalcTextSize(word) * 0.75f;
            draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 0.75f, switchAt + new Vector2(on ? 7 * Scale : switchSize.X - wordSize.X - 7 * Scale, (switchSize.Y - wordSize.Y) / 2), contrast, word);
            return changed;
        }

        private MainSection[]? draftOrder;

        private int draggingSection = -1;
        private float grabOffset;
        private readonly float[] editHeight = new float[(int)MainSection.Sync + 1];
        private readonly float[] editY = new float[(int)MainSection.Sync + 1];
        private static float GripOffset => MathF.Max(56 * Scale, ImGui.CalcTextSize("Right Now").X / 2 + 24 * Scale);

        private bool EditBar(float width) {
            var top = ImGui.GetCursorScreenPos();
            var gap = 5 * Scale;
            var height = MathF.Max(26 * Scale, ImGui.GetFrameHeight());
            var labelWidth = ImGui.CalcTextSize("Edit layout").X;
            var full = ImGui.CalcTextSize("Cancel").X + 40 * Scale;
            var names = width >= labelWidth + full * 3 + gap * 5;
            var size = new Vector2(names ? full : height, height);
            var buttons = size.X * 3 + gap * 2;
            var draw = ImGui.GetWindowDrawList();
            var text = top + new Vector2(0, (height - ImGui.GetFontSize()) / 2);
            draw.AddText(text, ImGui.GetColorU32(Sky), "Edit layout");
            const string hint = "Drag sections to reorder";
            if(width > labelWidth + ImGui.CalcTextSize(hint).X + buttons + gap * 6)
                draw.AddText(text + new Vector2(labelWidth + gap * 3, 0), ImGui.GetColorU32(Muted), hint);
            ImGui.SetCursorScreenPos(top + new Vector2(width - buttons, 0));
            if(ActionTile("layoutReset", FontAwesomeIcon.Redo, names ? "Reset" : null, size, false, Amber, AmberLit, coloured: true))
                draftOrder = MainLayout.Default();
            if(ImGui.IsItemHovered()) PluginTip.Action("Restore default order");
            ImGui.SameLine(0, gap);
            var cancel = ActionTile("layoutCancel", FontAwesomeIcon.Times, names ? "Cancel" : null, size, false, Coral, CoralLit, coloured: true);
            if(ImGui.IsItemHovered()) PluginTip.Action("Discard changes");
            ImGui.SameLine(0, gap);
            var save = ActionTile("layoutSave", FontAwesomeIcon.Save, names ? "Save" : null, size, true, Sky, Sky);
            if(ImGui.IsItemHovered()) PluginTip.Action("Save layout");
            if(save) plugin.config.SectionOrder = draftOrder!;
            if(save || cancel) {
                draftOrder = null;
                draggingSection = -1;
            }
            ImGui.SetCursorScreenPos(top + new Vector2(0, height + BlockGap));
            return save;
        }

        private static void EditHandle(MainSection section, Vector2 start, Vector2 end, bool hovered, bool dragging,
            int arrow, int index, int count) {
            var (label, colour) = section switch {
                MainSection.Toolbar => ("Toolbar", White),
                MainSection.RightNow => ("Right Now", Coral),
                MainSection.Together => ("Together", Coral),
                MainSection.Fun => ("Fun", Teal),
                MainSection.Dps => ("DPS", Amber),
                _ => ("Sync", Sky)
            };
            // A child window (the pair list) renders above the main draw list.
            var draw = dragging ? ImGui.GetForegroundDrawList(ImGui.GetWindowViewport()) : ImGui.GetWindowDrawList();
            if(dragging) {
                var window = ImGui.GetWindowPos();
                draw.PushClipRect(window + new Vector2(0, ImGui.GetFrameHeight()), window + ImGui.GetWindowSize(), true);
            }
            var hot = hovered || dragging;
            var radius = 8 * Scale;
            draw.AddRectFilled(start, end, ImGui.GetColorU32(new Vector4(0.04f, 0.04f, 0.05f, hot ? 0.28f : 0.50f)), radius);
            draw.AddRect(start, end, ImGui.GetColorU32(colour with { W = hot ? 1f : 0.42f }), radius, ImDrawFlags.None, (hot ? 2 : 1) * Scale);
            var centre = new Vector2((start.X + end.X) / 2, start.Y + (section == MainSection.Toolbar ? 17 * Scale : RowHeight / 2));
            var size = ImGui.CalcTextSize(label);
            var offset = GripOffset;
            var half = new Vector2(offset + 13 * Scale, 13 * Scale);
            draw.AddRectFilled(centre - half, centre + half, ImGui.GetColorU32(dragging ? colour : new Vector4(0.09f, 0.09f, 0.10f, 1)), half.Y);
            var tint = dragging ? new Vector4(0.08f, 0.08f, 0.09f, 1) : colour;
            var ink = ImGui.GetColorU32(tint);
            for(var x = 0; x < 2; x++)
                for(var y = -1; y <= 1; y++)
                    draw.AddCircleFilled(centre + new Vector2(-size.X / 2 + (x * 4 - 9) * Scale, y * 4 * Scale), 1.3f * Scale, ink, 8);
            draw.AddText(centre - size / 2 + new Vector2(6 * Scale, 0), ink, label);
            for(var direction = -1; direction <= 1; direction += 2) {
                var point = centre + new Vector2(direction * offset, 0);
                var enabled = index + direction >= 0 && index + direction < count;
                if(arrow == direction) draw.AddCircleFilled(point, 11 * Scale, ImGui.GetColorU32(tint with { W = 0.25f }));
                IconText(draw, point, direction < 0 ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown,
                    enabled ? tint : tint with { W = 0.2f }, 0.76f);
            }
            if(dragging) draw.PopClipRect();
            if(hot && arrow == 0) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }

        private bool CompactToolbar(float layout, bool footer) {
            var draw = ImGui.GetWindowDrawList();
            var top = ImGui.GetCursorScreenPos();
            var lineY = top.Y;
            if(footer) top.Y += 8 * Scale;
            var height = 28 * Scale;
            // (on / off: the whole plugin - at the left, its name's in the title bar already)
            var changed = OnOffSwitch(top + new Vector2(2 * Scale, (height - 20 * Scale) / 2));
            // (the round buttons and the split link at the right)
            var round = 24 * Scale;
            var linkWidth = MathF.Max(ImGui.CalcTextSize("Discord").X, ImGui.CalcTextSize("Ko-Fi").X) + 22 * Scale;
            var count = plugin.IsDev() ? 6 : 5;
            ImGui.SetCursorScreenPos(new Vector2(top.X + layout - linkWidth - count * (round + 5 * Scale), top.Y + (height - round) / 2));
            if(plugin.IsDev()) {
                if(RoundIcon("dev", FontAwesomeIcon.Wrench, round)) plugin.devWindow.Toggle();
                if(ImGui.IsItemHovered()) PluginTip.Action("Dev tools");
                ImGui.SameLine(0, 5 * Scale);
            }
            if(RoundIcon("layout", FontAwesomeIcon.Edit, round)) {
                Array.Clear(editHeight);
                draftOrder = (MainSection[])plugin.config.SectionOrder.Clone();
            }
            if(ImGui.IsItemHovered()) PluginTip.Action("Edit layout");
            ImGui.SameLine(0, 5 * Scale);
            if(RoundIcon("quickbar", FontAwesomeIcon.GripHorizontal, round)) plugin.QuickBarToggle();
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) plugin.quickBarWindow.OpenFor(-1);
            if(ImGui.IsItemHovered()) PluginTip.Show(null, null, (plugin.mainConfig.QuickBar.On ? "Hide the Quick Bar" : "Show the Quick Bar", "LMB"), ("Quick Bar settings", "RMB"));
            ImGui.SameLine(0, 5 * Scale);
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
            if(!footer) lineY = top.Y + height + 6 * Scale;
            draw.AddRectFilledMultiColor(new Vector2(top.X, lineY), new Vector2(top.X + layout, lineY + 2 * Scale),
                ImGui.GetColorU32(Coral), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Coral));
            ImGui.SetCursorScreenPos(new Vector2(top.X, (footer ? top.Y + height : lineY) + BlockGap));
            return changed;
        }

        /// <summary>A row's card: its colour, its icon and its title. Returns where its buttons start and how tall it is.</summary>
        private static (Vector2 Start, float Height) RowBegin(string title, FontAwesomeIcon? icon, Vector4 accent, float width) {
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetCursorScreenPos();
            var height = RowHeight;
            draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(PanelBackground), 10 * Scale);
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

        /// <summary>The heart's button: its buttons out (Cum, Clean up) - or away again. Lit while it's out.</summary>
        private bool HeartRound(string id, float size) {
            var lit = plugin.heartForced;
            var pressed = RoundTile("heart" + id, FontAwesomeIcon.Heart, null, size, lit, DpsPink, DpsPinkLit);
            Tip(lit ? "The heart: away again (/slappy climax)" : "The heart, with its buttons - Cum, Clean up (/slappy climax)");
            if(pressed) plugin.HeartToggle();
            return pressed;
        }

        private void TileRow(string id, string title, Vector4 accent, Vector4 lit, (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] tiles, float width, bool names) {
            var rowAt = ImGui.GetCursorScreenPos();
            var (start, height) = RowBegin(title, id switch { "together" => FontAwesomeIcon.UserFriends, "character" => FontAwesomeIcon.UserCircle, _ => FontAwesomeIcon.Gamepad }, accent, width);
            var lead = ActionLead;
            start.X = rowAt.X + lead;
            var w = (width - lead - CardInset - (tiles.Length - 1) * 6 * Scale) / tiles.Length;
            if(id == "character") w = MathF.Min(w, 150 * Scale);   // (a row of one or two: not one button the whole way across)
            var round = 30 * Scale;
            var x = 0f;
            foreach(var t in tiles) {
                ImGui.SetCursorScreenPos(start + new Vector2(x, (height - round) / 2));
                var (waiting, missing) = TileNow(plugin, t.Id, t.Lit);
                if(ActionTile(id + t.Id, waiting ? FontAwesomeIcon.Clock : t.Icon, names ? t.Label : null,
                    new Vector2(w, round), t.Lit || waiting, accent, lit, missing, coloured: true) && plugin.quickDrag == null) t.Do();   // (dragged to the Quick Bar and back: not a click)
                plugin.QuickDragSource("main:" + t.Id);
                if(ImGui.IsItemHovered()) {
                    var key = TileKeyCombo(plugin, t.Id);
                    var target = TileOnTarget(t.Id) ? Targets.Target : null;
                    var heading = target == null ? t.Label : $"{t.Label} - Target: {target.Name.TextValue}";
                    var detail = waiting ? "Waiting for a response.\n" + t.Tip : missing ? "Select a target first.\n" + t.Tip : t.Tip;
                    var menu = TileKey(t.Id) == 0 ? "Command" : "Keybind and command";
                    if(key != 0) PluginTip.Show(heading, detail, (t.Label, "LMB"), ("Keybind", Plugin.ComboLabel(key)), (menu, "RMB"));
                    else PluginTip.Show(heading, detail, (t.Label, "LMB"), (menu, "RMB"));
                }
                BindPopup(t.Id, t.Label, TileKey(t.Id), TileCommand(t.Id));
                x += w + 6 * Scale;
            }
            ImGui.SetCursorScreenPos(new Vector2(rowAt.X, rowAt.Y + height + BlockGap));
        }

        private static readonly bool CharacterRowShown = true;
        private static float ActionLead => MathF.Max(MathF.Max(RowLead("TOGETHER", true), CharacterRowShown ? RowLead("CHARACTER", true) : 0f), RowLead("DPS (18+)", true)) + 14 * Scale;

        private static float TileRowWidth((string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] tiles, bool names) {
            var widest = 30 * Scale;
            if(names) foreach(var t in tiles) widest = MathF.Max(widest, ImGui.CalcTextSize(t.Label).X + 34 * Scale);
            return ActionLead + CardInset + tiles.Length * widest + (tiles.Length - 1) * 6 * Scale;
        }

        internal static readonly Vector4 ActionBackground = new(0.11f, 0.11f, 0.12f, 0.82f);
        internal static Vector4 ActionHover(bool pressed) => Vector4.Lerp(ActionBackground, White, pressed ? 0.08f : 0.16f);

        internal static bool ActionTile(string id, FontAwesomeIcon? icon, string? text, Vector2 size,
            bool lit, Vector4 accent, Vector4 fill, bool missing = false, bool coloured = false) {
            var pressed = ActionButton("##action" + id,icon,text,size,lit,accent,fill,missing,coloured);
            PanelOutline(lit);   // (as the panels' - the ground under it can be as dark as the button)
            return pressed;
        }

        internal static bool ActionButton(string id, FontAwesomeIcon? icon, string? text, Vector2 size,
            bool lit, Vector4 accent, Vector4 fill, bool missing = false, bool coloured = true) {
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton(id, size);
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            // (coloured - Together, Fun, as the released build: lit, the whole button in its colour; else the icon in it)
            var bg = lit ? (coloured ? fill : Vector4.Lerp(new Vector4(0.10f, 0.10f, 0.11f, 1f), fill, 0.64f)) : ActionBackground;
            if(hovered) bg = lit ? Vector4.Lerp(bg, White, ImGui.IsItemActive() ? 0.08f : 0.16f) : ActionHover(ImGui.IsItemActive());
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), 5 * Scale);
            if(hovered || lit) draw.AddRect(at, at + size, ImGui.GetColorU32(lit ? accent : White with { W = 0.35f }), 5 * Scale);
            var color = missing && !hovered ? Muted : lit || hovered ? White : Soft;
            var labelSize = text == null ? Vector2.Zero : ImGui.CalcTextSize(text);
            var center = at + size / 2;
            if(icon is { } glyph) {
                var iconColor = coloured && !lit ? accent : color;
                IconText(draw, center - new Vector2(text == null ? 0 : (labelSize.X + 6 * Scale) / 2, 0), glyph, iconColor, 0.92f);
                center.X += 11 * Scale;
            }
            if(text != null) draw.AddText(center - labelSize / 2, ImGui.GetColorU32(color), text);
            return pressed;
        }

        private static float RoleWidth => MathF.Max(ImGui.CalcTextSize("TOP").X, ImGui.CalcTextSize("BOT").X) + 12 * Scale;
        private static float DpsControls => ActionLead + 38 * Scale + 2 * RoleWidth + 10 * Scale;
        // (the buttons at the DPS row's right: its settings - and Plappy's library, only while it runs)
        private float DpsRight => (plugin.PluginHere(Plappy).Opens ? 76 : 42) * Scale;
        private float DpsRowWidth(bool names) {
            var cell = 24 * Scale;
            if(names) foreach(var spot in DpsShortSpots) cell = MathF.Max(cell, ImGui.CalcTextSize(spot).X + 6 * Scale);
            return DpsControls + CompactSpots.Length * cell + (CompactSpots.Length - 1) * 4 * Scale + DpsRight;
        }

        private static bool CompactRoleSwitch(Vector2 at, float height, ref bool bottom) {
            var width = RoleWidth + Scale;
            var segment = new Vector2(width, height);
            var size = new Vector2(2 * width, height);
            var draw = ImGui.GetWindowDrawList();
            var previous = bottom;
            var hovered = -1;
            for(var i = 0; i < 2; i++) {
                var bot = i == 1;
                ImGui.SetCursorScreenPos(at + new Vector2(i * width, 0));
                if(ImGui.InvisibleButton(bot ? "##actionrolebot" : "##actionroletop", segment)) bottom = bot;
                if(ImGui.IsItemHovered()) {
                    hovered = i;
                    PluginTip.Action(bot ? "Receive from target" : "Give to target");
                }
            }

            var track = new Vector4(0.09f, 0.085f, 0.08f, 0.94f);
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(track), height / 2);
            draw.AddRect(at, at + size, ImGui.GetColorU32(Amber with { W = hovered >= 0 ? 0.85f : 0.4f }), height / 2, ImDrawFlags.None, Scale);
            var inset = new Vector2(2 * Scale);
            var selected = at + new Vector2(bottom ? width : 0, 0);
            draw.AddRectFilled(selected + inset, selected + segment - inset, ImGui.GetColorU32(Amber), height / 2 - inset.Y);
            for(var i = 0; i < 2; i++) {
                var text = i == 0 ? "TOP" : "BOT";
                var color = (i == 1) == bottom ? track with { W = 1f } : hovered == i ? White : Soft;
                var origin = at + new Vector2(i * width, 0) + (segment - ImGui.CalcTextSize(text)) / 2;
                draw.AddText(origin, ImGui.GetColorU32(color), text);
            }
            return previous != bottom;
        }

        private bool DpsRow(float width, bool names) {
            var config = plugin.config;
            var rowAt = ImGui.GetCursorScreenPos();
            var changed = false;
            var (_, rowHeight) = RowBegin("DPS (18+)", FontAwesomeIcon.Fire, Amber, width);
            var height = 30 * Scale;
            var top = rowAt.Y + (rowHeight - height) / 2;
            {
                ImGui.SetCursorScreenPos(new Vector2(rowAt.X + ActionLead, top));
                if(ActionTile("heartcompact", FontAwesomeIcon.Heart, null, new Vector2(height), plugin.heartForced, DpsPink, DpsPinkLit))
                    plugin.HeartToggle();
                if(ImGui.IsItemHovered()) PluginTip.Action(plugin.heartForced ? "Hide heart controls" : "Show heart controls");
                changed |= CompactRoleSwitch(new Vector2(rowAt.X + ActionLead + 38 * Scale, top), height, ref config.CompactBottom);
                var bottom = config.CompactBottom;
                var key = bottom ? "r" : "g";
                var gap = 4 * Scale;
                var cell = (width - DpsControls - DpsRight - (CompactSpots.Length - 1) * gap) / CompactSpots.Length;
                for(var i = 0; i < CompactSpots.Length; i++) {
                    var (which, letter, name) = CompactSpots[i];
                    var lit = (bottom ? plugin.ReceivingIn(which) : plugin.GivingIn(which)) || (which == DpsTits && plugin.GrabbingTits);
                    ImGui.SetCursorScreenPos(new Vector2(rowAt.X + DpsControls + i * (cell + gap), top));
                    if(ActionTile($"dps{key}{which}", null, names ? DpsShortSpots[which] : letter, new Vector2(cell, height), lit, Amber, AmberLit) && plugin.quickDrag == null)
                        DpsSpotClicked(which, bottom);
                    plugin.QuickDragSource($"dps:{(bottom ? "bot" : "top")}:{which}");
                    if(ImGui.IsItemHovered()) PluginTip.Show(name, DpsCommandText(which, bottom), (bottom ? "Receive" : "Give", "LMB"), ("Command", "RMB"));
                    BindPopup($"{key}{which}", DpsWindowSpots[which], 0, DpsCommandText(which, bottom));
                }
                DpsPartPicker();
            }
            if(plugin.PluginHere(Plappy).Opens) {
                ImGui.SetCursorScreenPos(new Vector2(rowAt.X + width - 70 * Scale, top));
                if(ActionTile("plappy", FontAwesomeIcon.Film, null, new Vector2(height), plugin.AnimOn || plugin.AnimAsks().Count > 0, Amber, AmberLit)) OpenPlugin(Plappy);
                if(ImGui.IsItemHovered()) PluginTip.Show("Plappy", "Plappy's library: pick a partner animation and play it with your pairs - again: away.  (/plappy)", ("Plappy", "LMB"), ("Command", "RMB"));
                BindPopup("plappy", "Plappy", 0, TileCommand("plappy"));
            }
            ImGui.SetCursorScreenPos(new Vector2(rowAt.X + width - 36 * Scale, top));
            if(ActionTile("dpssettings", FontAwesomeIcon.SlidersH, null, new Vector2(height), false, Amber, AmberLit)) plugin.OpenDps(true);
            if(ImGui.IsItemHovered()) PluginTip.Action("DPS Settings");
            ImGui.SetCursorScreenPos(new Vector2(rowAt.X, rowAt.Y + rowHeight + BlockGap));
            return changed;
        }

        private string? lastSyncState, lastOnlineCount;
        private string connectedLabel = "Connected";
        private double? syncTransitionStart;

        /// <summary>The folded Sync: how many pairs are near you, and the connection at the right.</summary>
        private void CompactSync(float width) {
            var config = plugin.config;
            var changed = false;
            var draw = ImGui.GetWindowDrawList();
            var rowAt = ImGui.GetCursorScreenPos();
            var near = 0;
            foreach(var remote in plugin.remotes.Values) if(remote.Owner != 0) near++;
            var (_, height) = CompactRowBegin("sync", $"SYNC ({near})", FontAwesomeIcon.Wifi, Sky, ref syncOpen, width, ref changed);
            var enabled = config.Enabled && config.SyncEnabled;
            if(enabled) plugin.KeepOnlineCount();
            var state = !config.Enabled ? "Slappy is off" : !config.SyncEnabled ? "Offline" : plugin.SyncStatus;
            if(state == "Off") state = "Offline";
            var connected = state == "Connected";
            var pending = state is "Connecting..." or "Signing in...";
            var now = ImGui.GetTime();
            if(state != lastSyncState) {
                // The first visible frame establishes a baseline, including after a reconnect while hidden.
                syncTransitionStart = lastSyncState == null ? null : now;
                lastSyncState = state;
            }
            if(connected) {
                var count = plugin.onlineText;
                if(count != lastOnlineCount) {
                    lastOnlineCount = count;
                    connectedLabel = $"Connected  ·  {count}";
                }
            }
            var status = connected ? connectedLabel : state;
            var offline = state == "Offline";
            var colour = !enabled || offline ? Muted : connected ? Good : Wait;
            // Reserve the entire ellipsis so the label and spinner stay in place.
            var size = ImGui.CalcTextSize(status);
            var textAt = rowAt + new Vector2(width - 40 * Scale - size.X, (height - size.Y) / 2);
            var centre = textAt + new Vector2(-8 * Scale, size.Y / 2);
            var elapsed = (float)(now - syncTransitionStart.GetValueOrDefault());
            if(pending) {
                var phase = (int)(elapsed * 4) % 3;
                status = (state, phase) switch {
                    ("Connecting...", 0) => "Connecting.",
                    ("Connecting...", 1) => "Connecting..",
                    ("Signing in...", 0) => "Signing in.",
                    ("Signing in...", 1) => "Signing in..",
                    _ => state
                };
                var angle = elapsed * MathF.Tau;
                draw.PathArcTo(centre - new Vector2(2 * Scale, 0), 5 * Scale, angle, angle + 1.45f * MathF.PI, 16);
                draw.PathStroke(ImGui.GetColorU32(colour), ImDrawFlags.None, 2 * Scale);
            } else draw.AddCircleFilled(centre, 3.5f * Scale, ImGui.GetColorU32(colour));
            // Only the main window's Sync label animates. A count refresh never restarts it.
            var duration = pending ? 0.24f : 0.75f;
            var reveal = syncTransitionStart.HasValue && (pending || connected || offline) && elapsed < duration;
            if(reveal) {
                var t = Math.Clamp(elapsed / duration, 0f, 1f);
                var progress = t * t * (3 - 2 * t);
                if(!pending) {
                    var radius = offline ? 12 - 8 * t : 4 + 8 * t;
                    draw.AddCircle(centre, radius * Scale, ImGui.GetColorU32(colour with { W = 1 - t }), 24, 1.5f * Scale);
                }
                draw.PushClipRect(textAt - new Vector2(Scale), textAt + new Vector2(size.X * progress, size.Y + Scale), true);
            }
            draw.AddText(textAt, ImGui.GetColorU32(colour), status);
            if(reveal) draw.PopClipRect();
            if(draftOrder == null) CompactRowEnd("sync", rowAt, width, height, ref syncOpen, ref changed);
            else ImGui.SetCursorScreenPos(rowAt + new Vector2(0, height + BlockGap));
        }

        // ---------------------------------------------------------------- right-click: the button's key and command

        private static int TileKey(string id) => id switch { "hold" => 5, "carry" => 13, "tail" => 23, "kiss" => 15, "hug" => 16, "leash" => 14, _ => 0 };
        private static string TileCommand(string id) => id switch {
            "hold" => "/slappy hold", "carry" => "/slappy carry", "tail" => "/slappy tail", "kiss" => "/slappy kiss target", "hug" => "/slappy hug",
            "leash" => "/slappy leash", "fight" => "/slappy fight", "phone" => "/slappy phone", "dangle" => "/slappy dangle", "balloon" => "/slappy balloon", "face" => "/slappy faces", "signs" => "/slappy signs", "props" => "/slappy props", "plappy" => "/plappy", _ => string.Empty,
        };
        private static string DpsCommandText(int which, bool bottom) =>
            $"/slappy {(bottom ? "bot" : "top")} {(which switch { 0 => "pussy", 1 => "butthole", 2 => "mouth", DpsLeftHand => "lhand", DpsTits => "tits", _ => "rhand" })}";

        /// <summary>(The climax heart) its popup, opened by a right-click: the heart's, Cum's or Aimed cum's keybind and command.</summary>
        internal void HeartBindPopup(string popup, int which) {
            if(!PluginTip.BeginPopup(popup)) return;
            plugin.heartBindDrawnFrame = ImGui.GetFrameCount();
            var config = plugin.config;
            var (name, command) = which switch { 20 => ("Cum", "/slappy cum"), 21 => ("Aimed cum", "/slappy cum aim"), _ => ("Climax", "/slappy dps climax") };
            ImGui.TextColored(Soft, name);
            ImGui.Separator();
            if(plugin.CapturingKey != 0 || plugin.CaptureMouseGuard > 0) UpdateKeyCapture(config);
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
            PluginTip.EndPopup();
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
            if(!PluginTip.BeginPopup("##dpspart")) return;
            var which = partPickWhich;
            // (the breasts: your hands on them - or a titjob)
            if(which == DpsTits) {
                ImGui.TextDisabled("Tits");
                var titjob = partPickBottom ? plugin.ReceivingIn(DpsTits) : plugin.GivingIn(DpsTits);
                if(ImGui.Selectable("Grab Tits##titsgrab", plugin.GrabbingTits)) { plugin.ToggleGrabTits(); ImGui.CloseCurrentPopup(); }
                if(ImGui.IsItemHovered()) PluginTip.Text(plugin.GrabbingTits ? "Let go." : "Both your hands on your target's breasts - nobody targeted: your own -\nsqueezing, rolling, pulling and lifting them.");
                if(ImGui.Selectable("Titjob##titsjob", titjob)) { plugin.DpsCommand(DpsTits, partPickBottom); ImGui.CloseCurrentPopup(); }
                PluginTip.EndPopup();
                return;
            }
            var going = plugin.DpsAnalGoing(which, partPickBottom);
            var front = plugin.DpsFrontWord(which, partPickBottom);
            ImGui.TextDisabled(which == 2 ? "Mouth on" : DpsHand(which) ? (which == DpsLeftHand ? "Left hand on" : "Right hand on") : DpsNames[which]);
            // (your hand on a penis: stroked - or tapped, whether it's read as the flaccid one or not)
            var tapPick = DpsHand(which) && plugin.HandIsMine(partPickBottom);
            var tapping = tapPick && plugin.HandMotionOf(which) == 2;
            if(ImGui.Selectable($"{front}##partfront", going == false && !tapping)) {
                // (picked: stroked - whatever the shaft's read as, flaccid or caged; switched over while going: HandDps sees it)
                if(tapPick) plugin.SetHandMotion(which, 1);
                if(going != false) plugin.DpsCommand(which, partPickBottom, false);
                ImGui.CloseCurrentPopup();
            }
            if(tapPick && ImGui.Selectable("Tapping##parttap", going == false && tapping)) {
                plugin.SetHandMotion(which, 2);
                if(going != false) plugin.DpsCommand(which, partPickBottom, false);
                ImGui.CloseCurrentPopup();
            }
            if(tapPick && ImGui.IsItemHovered()) PluginTip.Text("Tapped with the hand instead of stroked.");
            if(ImGui.Selectable($"Butthole##partback", going == true)) { if(going != true) plugin.DpsCommand(which, partPickBottom, true); ImGui.CloseCurrentPopup(); }
            if(going != null) {
                ImGui.Separator();
                if(ImGui.Selectable("Stop##partstop")) { plugin.DpsCommand(which, partPickBottom, going.Value); ImGui.CloseCurrentPopup(); }
            }
            PluginTip.EndPopup();
        }

        private void BindPopup(string id, string name, int key, string command) {
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("##bind" + id);
            if(!PluginTip.BeginPopup("##bind" + id)) return;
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
                    23 => KeyRow(23, "Keybind", ref config.TailDragKey, true, false, ref none, "Your target: dragged along by the tail - or let go."),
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
            PluginTip.EndPopup();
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

        /// <summary>Plappy's: who asks you, then the one that's on or asked for and everyone's part in it, or how it ended.
        /// Whether there was any of it.</summary>
        private bool NowAnimation(bool on) {
            var asks = plugin.AnimAsks();
            foreach(var (from, token, text) in asks)
                if(NowRow(FontAwesomeIcon.QuestionCircle, "Asks you", text, null, $"animask{from.Uid}", endTip: "Say no")) plugin.AnimDeny(from, token);
            var rows = plugin.AnimRows();
            for(var i = 0; i < rows.Count; i++) {
                var icon = rows[i].Mark switch {
                    AnimMark.Asked => FontAwesomeIcon.Clock,
                    AnimMark.Working => FontAwesomeIcon.HourglassHalf,
                    AnimMark.Ready => FontAwesomeIcon.Check,
                    AnimMark.Over => FontAwesomeIcon.InfoCircle,
                    _ => FontAwesomeIcon.Film,
                };
                // (the first is the animation's own: its x ends it)
                if(NowRow(icon, rows[i].What, rows[i].Rest, null, i == 0 && on ? "animnow" : null)) plugin.AnimStop();
            }
            return asks.Count + rows.Count > 0;
        }

        /// <summary>One row: its icon, what (muted), the rest - a depth bar if there is one - and an x if it can end.</summary>
        private bool NowRow(FontAwesomeIcon icon, string what, string rest, float? deep, string? endId = null, (int Current, Action<int> Switch)? pick = null, string endTip = "End this one") {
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
                Tip(endTip);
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
        private static float BlockGap => 8 * Scale;     // (between the footer, the cards and the rows)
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
            draw.AddRectFilled(cardTop, new Vector2(cardTop.X + width, bottom), ImGui.GetColorU32(PanelBackground), rounding);
            draw.AddRectFilled(cardTop, new Vector2(cardTop.X + 3 * Scale, bottom), ImGui.GetColorU32(cardAccent), rounding, ImDrawFlags.RoundCornersLeft);
            draw.ChannelsMerge();
            ImGui.SetCursorScreenPos(new Vector2(cardTop.X, bottom + BlockGap));
        }

        private static bool StopButton(Vector2 size, bool busy) {
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##stopall", size);
            var draw = ImGui.GetWindowDrawList();
            var bg = ImGui.IsItemActive() ? Stop : ImGui.IsItemHovered() ? StopHover : busy ? Stop : new Vector4(0.42f, 0.13f, 0.15f, 0.88f);
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), 5 * Scale);
            draw.AddRect(at, at + size, ImGui.GetColorU32(Coral with { W = 0.55f }), 5 * Scale);
            IconText(draw, at + new Vector2(16 * Scale, size.Y / 2), FontAwesomeIcon.HandPaper, White, 1f);
            draw.AddText(at + new Vector2(30 * Scale, (size.Y - ImGui.GetTextLineHeight()) / 2), ImGui.GetColorU32(White), "STOP ALL");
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
        internal static readonly string BuildVersion = typeof(Plugin).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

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

        internal void UpdateKeyCapture(Settings config) {
            if(keysDrawnFrame == ImGui.GetFrameCount()) return;
            keysDrawnFrame = ImGui.GetFrameCount();
            plugin.CaptureGuardTick();
            if(plugin.CapturingKey != 0) CaptureKey(config);
        }

        private readonly Dictionary<int,(int Combo, string Label)> bindingLabels = new();

        internal void BindingButton(int which, int key, float width) {
            var capturing = plugin.CapturingKey == which;
            if(!bindingLabels.TryGetValue(which,out var cached) || cached.Combo != key)
                bindingLabels[which] = cached = (key, Plugin.ComboLabel(key) + $"###Key{which}");
            var shown = capturing ? (capturingSoFar != 0 ? Plugin.ComboLabel(capturingSoFar) + " + ..." : "Press keys... (Esc: cancel)") + $"###Key{which}" : cached.Label;
            if(ImGui.Button(shown, new Vector2(width, 0)) && plugin.CaptureMouseGuard <= 0)
                plugin.CapturingKey = capturing ? 0 : which;
        }

        internal bool DrawKeys(Settings config) {
            var changed = false;
            UpdateKeyCapture(config);
            {
                ImGui.TextUnformatted("Show keybind status");
                bool Way(string label, Settings.NoteWays way, string tip) {
                    var on = (config.StatusNoteWays & way) != 0;
                    var hit = UiToggle($"{label}##noteway{(int)way}", ref on);
                    if(ImGui.IsItemHovered()) PluginTip.Text(tip);
                    if(hit) config.StatusNoteWays = on ? config.StatusNoteWays | way : config.StatusNoteWays & ~way;
                    return hit;
                }
                changed |= Way("On screen", Settings.NoteWays.OnScreen, "The mode that's on and its key, over the game. Drag it where you want it.");
                ImGui.SameLine();
                changed |= Way("Toast", Settings.NoteWays.Toast, "A Dalamud notification. With only Toast ticked, it stays until the mode ends.");
                ImGui.SameLine();
                changed |= Way("Server info bar", Settings.NoteWays.InfoBar, "L and M in the server info bar - click one to switch that mode. Grey: off.");
                if((config.StatusNoteWays & Settings.NoteWays.OnScreen) != 0) {
                    ImGui.Indent();
                    changed |= UiToggle("Lock position##noteslocked", ref config.NotesLocked);
                    if(ImGui.IsItemHovered()) PluginTip.Text("Keep the on-screen notes where they are. Off: drag them anywhere.");
                    ImGui.Unindent();
                }
                ImGui.Spacing();
            }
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
                var hideWidth = ToggleWidth + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize("Hide UI").X;
                ImGui.TableSetupColumn("mode", ImGuiTableColumnFlags.WidthFixed, MathF.Max(70 * Scale, hideWidth));
                ImGui.TableSetupColumn("clear", ImGuiTableColumnFlags.WidthFixed);
                return true;
            }
            if(Group("Hands", "##keyshands")) {
                    changed |= KeyRow(10, "Left Hand (Grab/Slap)", ref config.LeftHandKey, false, false, ref none, "With the grab key held: your left hand.");
                    changed |= KeyRow(11, "Right Hand (Grab/Slap)", ref config.RightHandKey, false, false, ref none, "With the grab key held: your right hand.");
                    changed |= KeyRow(12, "Slide (Hands/Mouth)", ref config.SlideKey, false, false, ref none, "Held: the hand on a body - or your mouth - follows the mouse over the skin.");
                    changed |= KeyRow(1, "Grab / slap", ref config.Key, false, false, ref none, "Hold it and click a body: a quick click slaps, holding grabs and pulls.\nHolding: middle mouse slides the hand; the other hand's button, held and dragged, moves your elbow.\nA hand that stays there: drag its elbow with this key held.");
                    changed |= KeyRow(2, "Group grab", ref config.GroupKey, false, false, ref none, "Hold it instead of the grab key: both sides at once (both cheeks, both breasts).");
                    changed |= KeyRow(3, "Hand lock", ref config.HandLockKey, true, false, ref none, "Press: your hands keep holding after you let go of the mouse.\nPress again: the grabs let go (hand holding and leashes stay - \"Let go of all\" ends those).");
                    changed |= HideNoteTick(3, ref config.HideLockNote);
                    changed |= KeyRow(4, "Mirror hands", ref config.UpDownMirrorKey, true, false, ref none, "Press: group grabs move one side up, the other down.\nPress again: both sides move the same way.");
                    changed |= HideNoteTick(4, ref config.HideMirrorNote);
                    changed |= KeyRow(6, "Let go of all", ref config.LetGoKey, true, false, ref none, "Everything lets go: your hands, your leashes (back in your hands), walking with anyone -\nand you slip off a pair's leash. Also: /slappy stop");
                ImGui.EndTable();
            }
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
                    changed |= KeyRow(23, "Drag by tail", ref config.TailDragKey, true, false, ref none, "Your target: a hand takes their tail and, walking off, you drag them along by it - or let go.  (/slappy tail)");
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
            // (the crouch key, the kiss key: only half of it - the other half's what goes with it, greyed out: the wheel,
            // the left hand's button)
            var withWheel = which is 9 or 8;
            var keyWidth = withWheel ? (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize("+").X - ImGui.GetStyle().ItemSpacing.X * 2) / 2 : -1;
            // (the undress key, the carry key: the other way round - what goes with it first, greyed out: the grab key held
            // on someone; your target)
            if(which is 7 or 13 or 16 or 23) {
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
            BindingButton(which,key,keyWidth);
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

        /// <summary>The row just drawn: its status note hidden (on screen, toast, server info bar), in the column beside the key.</summary>
        private static bool HideNoteTick(int which, ref bool hide) {
            ImGui.TableSetColumnIndex(2);
            var hit = UiToggle($"Hide UI##hidenote{which}", ref hide);
            if(ImGui.IsItemHovered()) PluginTip.Text("Don't show this mode's status note");
            return hit;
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
            else if(which == 23) config.TailDragKey = combo;
            else if(which == 24) { config.ToyMotionKey = combo; plugin.NoteCombos(); }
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
        internal static string[] CarryOrderNames => carryOrderNames ??= Array.ConvertAll(CarryData.Order, k => CarryData.Names[k]);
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
            var buttonId = "##" + id;
            var pressed = ImGui.InvisibleButton(buttonId, new Vector2(size.X + labelSize.X + 8 * Scale, size.Y));
            if(pressed) value = !value;
            DrawToggleTrack(buttonId,value,pressed,at,size.X,size.Y);
            return pressed;
        }

        internal static bool DpsPill(string id, string label, Vector2 size, Vector4 fill) =>
            ActionButton("##" + id,null,label,size,true,Coral,fill);

        internal static bool ToyButton(string id, string label, Vector2 size, bool active) =>
            active ? DpsHazardPill(id, label, size) :
                ActionButton("##" + id, FontAwesomeIcon.Flask, label, size, false, Coral, DpsPinkLit);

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
            var rounding = 5 * Scale;
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(ImGui.IsItemHovered() ? HazardYellow * new Vector4(1.08f, 1.08f, 1.08f, 1f) : HazardYellow), rounding);
            HazardStripes(draw, at + new Vector2(rounding * 0.5f, 0), at + size - new Vector2(rounding * 0.5f, 0));
            var text = ImGui.CalcTextSize(label);
            IconText(draw, at + new Vector2((size.X - text.X) / 2 - 3 * Scale, size.Y / 2), FontAwesomeIcon.Flask, HazardBlack, .92f);
            draw.AddText(at + (size - text) / 2 + new Vector2(11 * Scale, 0), ImGui.GetColorU32(HazardBlack), label);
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
            // (the toy remote: yours on someone's toys, a pair's on yours - RemoteToy.cs)
            foreach(var (remoteLabel, remoteStop) in plugin.RemoteToyRows()) rows.Add((remoteLabel, DpsPink, -1, null, null, null, remoteStop, null, "Toy remote"));
            if(Client.IsGPosing) {
                foreach(var carry in plugin.sceneCarries.ToArray()) {
                    var (c, d, sc) = (carry.Carrier, carry.One.Target, carry);
                    // (the way of carrying: picked here - the carrier's own list isn't up for an actor)
                    rowPicks[rows.Count] = (CarryOrderNames, Math.Max(Array.IndexOf(CarryData.Order, sc.One.Kind), 0), to => sc.One.Kind = CarryData.Order[to]);
                    // (the cog: where the carried one is, off where that way has them - as the carry window's sliders)
                    rowCogs[rows.Count] = () => {
                        void Slide(string label, ref float value, float most, string format) {
                            ImGui.SetNextItemWidth(150 * Scale);
                            ImGui.DragFloat(label, ref value, Plugin.CarryDragStep(most > 10f ? 0.2f : 0.001f), -most, most, format);
                        }
                        ImGui.TextDisabled("Carried one: moved");
                        Slide("Left / right##scx", ref sc.Nudge.X, 2f, "%.3f m");
                        Slide("Up / down##scy", ref sc.Nudge.Y, 2f, "%.3f m");
                        Slide("Forward / back##scz", ref sc.Nudge.Z, 2f, "%.3f m");
                        ImGui.TextDisabled("Turned");
                        Slide("Tip fwd / back##scrx", ref sc.Turn.X, 180f, "%.1f\u00b0");
                        Slide("Turn##scry", ref sc.Turn.Y, 180f, "%.1f\u00b0");
                        Slide("Roll##scrz", ref sc.Turn.Z, 180f, "%.1f\u00b0");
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
                    // (named by the row, not its place: a row coming or going above leaves an open one on its own)
                    var cogId = $"{word}|{who}";
                    if(ImGui.InvisibleButton($"##dpsnowcog{cogId}", new Vector2(cog, cog))) ImGui.OpenPopup($"##dpsnowcogpop{cogId}");
                    if(ImGui.IsItemHovered()) draw.AddCircleFilled(cogAt + new Vector2(cog / 2, cog / 2), cog / 2, ImGui.GetColorU32(TileHover), 20);
                    IconText(draw, cogAt + new Vector2(cog / 2, cog / 2), FontAwesomeIcon.Cog, ImGui.IsItemHovered() ? White : Muted, 0.8f);
                    Tip("Settings for this one");
                    ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 8 * Scale);
                    ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2);
                    ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, ImGui.GetFrameHeight() / 2);
                    if(PluginTip.BeginPopup($"##dpsnowcogpop{cogId}")) { cogBody(); PluginTip.EndPopup(); }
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
                changed |= DpsSwitch("dpsautoalign", "Align", ref config.AutoAlign, new Vector2(left + inner, segAt.Y + (segment.Y - 18 * Scale) / 2));
                Tip("Lined up on your partner before it starts - SimpleHeels moves you; animations synced with them.");
                // (Toys: right after Give / Receive - lit while one's held)
                var toysSize = new Vector2(ImGui.CalcTextSize("Toys").X + 36 * Scale, segment.Y);
                var toysAt = new Vector2(segAt.X + segmentWidth + 8 * Scale, segAt.Y);
                ImGui.SetCursorScreenPos(toysAt);
                if(ToyButton("dpstoybox", "Toys", toysSize, plugin.toyboxWindow?.IsOpen == true || plugin.HoldingToys)) plugin.toyboxWindow?.Toggle();
                Tip("Toys to hold in either hand");
                if(rows.Count > 0) {
                    // (Stop all: between the switch and Auto align - only while something's going on)
                    var stopSize = new Vector2(ImGui.CalcTextSize("STOP").X + 14 * Scale, ImGui.GetTextLineHeight() + 4 * Scale);
                    var alignWidth = ImGui.CalcTextSize("Align").X + 8 * Scale + 36 * Scale;
                    var stopX = MathF.Max(toysAt.X + toysSize.X + 6 * Scale, left + inner - alignWidth - 22 * Scale - stopSize.X);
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
                    var lit = (bottom ? plugin.ReceivingIn(which) : plugin.GivingIn(which)) || (which == DpsTits && plugin.GrabbingTits);   // (as the main window's)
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
                    var syncSize = new Vector2(ImGui.CalcTextSize(syncLabel).X + 36 * Scale, barHeight);
                    var from = barAt.X + barWidth + 8 * Scale;
                    var to = left + width - 36 * Scale - ImGui.CalcTextSize("Auto open").X - 16 * Scale;
                    if(to - from >= barHeight) {
                        var compact = to - from < syncSize.X;
                        if(compact) syncSize.X = barHeight;
                        ImGui.SetCursorScreenPos(new Vector2(from + (to - from - syncSize.X) / 2, barAt.Y));
                        if(ActionButton("##dpssyncanims", FontAwesomeIcon.Sync, compact ? null : syncLabel, syncSize, false, Sky, TileBg)) plugin.AnimSyncCommand();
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
                    var setupSize = new Vector2(ImGui.CalcTextSize(setupLabel).X + 36 * Scale, pillHeight);
                    var toyLabel = "Test Toy";
                    var toySize = new Vector2(ImGui.CalcTextSize(toyLabel).X + 36 * Scale, pillHeight);
                    var rowAt = ImGui.GetCursorScreenPos();
                    var rightWidth = setupSize.X + gap + toySize.X;
                    DpsComboStyle(true);
                    var saveWidth = OptionsWindow.PresetSaveWidth;
                    var presetWidth = MathF.Max(40 * Scale, width - rightWidth - gap * 2 - saveWidth - ImGui.GetStyle().ItemSpacing.X);
                    changed |= plugin.DpsPresetsBar(Scale, presetWidth / Scale, false);
                    DpsComboStyle(false);
                    var presetEnd = ImGui.GetCursorScreenPos();
                    ImGui.SetCursorScreenPos(new Vector2(left + width - setupSize.X, rowAt.Y));
                    if(ActionButton("##dpssetup", FontAwesomeIcon.SlidersH, setupLabel, setupSize, false, Amber, TileBg)) plugin.dpsConfigWindow.Toggle();
                    Tip("Where your spots are and how they're entered");
                    ImGui.SetCursorScreenPos(new Vector2(left + width - setupSize.X - gap - toySize.X, rowAt.Y));
                    var toyOn = plugin.dpsPropOn;
                    if(ToyButton("dpstoy", toyLabel, toySize, toyOn)) plugin.dpsPropOn = !toyOn;
                    Tip(toyOn ? "Put the test toy away" : "A pink toy of your own, on your screen only, going in and out by itself - you react to it as to a pair's");
                    ImGui.SetCursorScreenPos(new Vector2(left, MathF.Max(presetEnd.Y, rowAt.Y + pillHeight + 4 * Scale)));
                }
                plugin.optionsWindow.DpsSearchBox(width);
                // (the sections: thin dropdowns, each lit while in use - scrolling in whatever height the window has left)
                var rest = MathF.Max(ImGui.GetContentRegionAvail().Y, 60 * Scale);
                var sectionsTop = ImGui.GetCursorPosY();
                if(ImGui.BeginChild("##dpssections", new Vector2(width, rest), false)) {
                    DpsHeaderStyle(true);
                    ImGui.PushItemWidth(MathF.Min(200 * Scale, width - 120 * Scale));
                    changed |= plugin.optionsWindow.DpsResults(config);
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
