using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using static GrabbySlappy.Look;
using static GrabbySlappy.Plugin.MainTiles;
using static GrabbySlappy.PluginInfo;
using Extra = GrabbySlappy.KeyList.Extra;
using Verb = GrabbySlappy.CommandTable.Verb;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal static class MainTiles {
        // (the rows' buttons: the Quick Bar reads them here too - one added to a row can go on it, nothing else to do)
        internal static (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] TogetherTiles(Plugin plugin) => new (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] {
            ("hold", FontAwesomeIcon.HandHoldingHeart, "Hands", plugin.holdHandsKey.AnyHandHeld(), plugin.holdHandsKey.Command, "Your target's hand taken (within 5 m) - their hand again: let go. Nobody targeted: let go of everyone.  (/slappy hold)"),
            ("carry", FontAwesomeIcon.PeopleCarry, "Carry", plugin.carrying.CarryingNow, () => plugin.carrying.CarryCommand(), "Pick up your target (stand right by them) - a pair, who's asked first, or an NPC. Up to four at once.\nOn someone you carry: puts them down. Nobody targeted: the list of who you carry.  (/slappy carry)"),
            // (Tail Drag: hidden from the main window for now - /slappy tail and its keybind still work)
            // ("tail", FontAwesomeIcon.Paw, "Tail Drag", plugin.tailDrag.Dragged != null, plugin.tailDrag.Command, "A hand takes your target's tail (stand right by them) - walking off, you drag them along behind you by it.\nA pair is asked first (as for carrying), an NPC isn't. On them again: let go. Nobody targeted: who you drag.  (/slappy tail)"),
            ("kiss", FontAwesomeIcon.Kiss, "Kiss", plugin.kissControls.TimedKissLanded, plugin.kissControls.Timed, "A short kiss on your target, right by you - a pair is asked first, unless they always allow you.  (/slappy kiss target)"),
            ("hug", FontAwesomeIcon.Heart, "Hug", plugin.hugging.Target != 0, plugin.hugging.Start, "Your arms round your target, from wherever you stand by them - again: let go.  (/slappy hug)"),
            ("leash", FontAwesomeIcon.Link, "Leash", plugin.leashes.Count > 0 || plugin.leashes.Carrying, () => plugin.leashCommands.LeashCommand(null), "Pick a leash and take it in your hands, then hold Ctrl or Alt and click someone close to clip it on.  (/slappy leash)"),
        };

        internal static (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] FunTiles(Plugin plugin) => new (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] {
            ("fight", FontAwesomeIcon.FistRaised, "Fight", plugin.fight.On, () => plugin.fight.FightCommand(string.Empty), "A fight with your target - or the fight's menu.  (/slappy fight)"),
            ("phone", FontAwesomeIcon.MobileAlt, "Phone", plugin.phoneUp, plugin.PhoneCommand, "A phone in your hand - selfies, the back camera, or watch yourself hold it.  (/slappy phone)"),
            ("dangle", FontAwesomeIcon.Feather, "Dangle", (plugin.config.DangleParts & LooseAll) != 0, plugin.dangleWindow.Toggle, "Which of your limbs hang loose.  (/slappy dangle)"),
            ("balloon", BalloonIcon, "Balloon", plugin.leashes.HasBalloons, plugin.leashCommands.BalloonButton, "Your target on a string, floating above your hand like a balloon - an NPC or a pair. Nobody targeted: the Balloons window.  (/slappy balloon)"),
        };

        internal static (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] CharacterTiles(Plugin plugin) => new (string Id, FontAwesomeIcon Icon, string Label, bool Lit, Action Do, string Tip)[] {
            ("face", FontAwesomeIcon.Smile, "Face", plugin.mainConfig.IdleFace != 0, plugin.idleFaceWindow.Toggle, "Pick an idle face - worn out of a DPS. Pairs near you see it too.  (/slappy faces - or /slappy face <name>)"),
            ("signs", FontAwesomeIcon.HandPaper, "Signs", plugin.signSelection.Mine.Kind != Gesture.None, plugin.signsWindow.Toggle, "Raise either hand or both and make a sign.  (/slappy signs - or /slappy sign <name>)"),
            ("props", FontAwesomeIcon.GlassMartiniAlt, "RP Props", plugin.props.AnyMine, plugin.rpWindow.Toggle, "Drinks, smokes, a news camera: hold them and use them.  (/slappy props)"),
            ("status", FontAwesomeIcon.CommentDots, "Status", plugin.characterStatus.Mine != 0, plugin.characterStatus.Window.Toggle, "Show a status over your name: AFK, Chilling and more. Pairs near you see it too.  (/slappy status - or /slappy status <name>)"),
        };

        /// <summary>A button as it is now: waiting for an answer - or missing a target.</summary>
        internal static (bool Waiting, bool Missing) TileNow(Plugin plugin, string id, bool lit) {
            var waiting = id == "carry" && plugin.carrying.CarryWaiting ||
                id == "kiss" && plugin.kissControls.TimedKissWaiting;
            var needsTarget = id == "kiss" && plugin.kissControls.TimedKissTarget == 0 || id is "hug" or "tail" && !lit;
            return (waiting, needsTarget && Targets.Target == null);
        }

        /// <summary>A DPS spot as its row has it: its letter and its name.</summary>
        internal static (string Letter, string Name) Spot(int which) {
            foreach(var spot in CompactSpots) if(spot.Which == which) return (spot.Letter, spot.Name);
            return ("?", DpsNames[which]);
        }

        internal static bool TileOnTarget(string id) => id is not ("phone" or "dangle" or "leash" or "face" or "signs" or "props" or "status");

        internal static KeyList.Row? TileKey(string id) => id switch {
            "hold" => KeyList.HoldHands, "carry" => KeyList.Carry, "tail" => KeyList.TailDrag, "kiss" => KeyList.LipKiss,
            "hug" => KeyList.Hug, "leash" => KeyList.Leash, _ => null
        };

        internal static int TileKeyCombo(Plugin plugin, string id) => TileKey(id)?.Field(plugin.config) ?? 0;

        internal static readonly (int Which, string Letter, string Name)[] CompactSpots = { (0, "P", "Pussy"), (1, "A", "Anus"), (2, "O", "Oral"), (DpsTits, "T", "Titjob"), (DpsLeftHand, "L", "Left hand"), (DpsRightHand, "R", "Right hand") };
    }

    internal sealed partial class SettingsWindow : Window {
        private readonly Plugin plugin;

        public SettingsWindow(Plugin plugin) : base($"Slappy & Grabby {BuildVersion}###GrabbySlappy") {
            this.plugin = plugin;
            // (as wide as it's dragged - what fits shows more: icons, then their names, then Together and Fun side by
            // side; vertical resizing affects the open pair list only. Ctrl + wheel scales everything.)
            Flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
            Size = new Vector2(680, 420);
            SizeCondition = ImGuiCond.FirstUseEver;
        }

        private bool syncOpen;
        private Vector2 sizeLeast, sizeMost;
        private const float MinZoom = 0.7f, MaxZoom = 2.5f;
        private const string ZoomKey = "GrabbySlappy";   // (its entry in WindowZooms: the window's id, as the other windows' are)
        private float kept = -1f;      // (how big it's drawn - Ctrl + the wheel; -1: not read from the config yet)
        private double scaleNoticeUntil;
        private string scalePercent = string.Empty;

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

        public override void Draw() {
            var config = plugin.config;
            var changed = false;
            var style = ImGui.GetStyle();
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
            plugin.Ghosts.PictureOffNotice();
            // ---- the window: as wide as it's dragged - what fits shows more (icons; their names too; then Together
            // and Fun side by side), as tall as what's in it. The text: Dalamud's own size - and Ctrl + the wheel on top, kept
            // (none kept yet: the size last picked for any window, as the other windows open)
            var left = ImGui.GetCursorPosX();
            var padding = style.WindowPadding;
            var size = ImGui.GetWindowSize();
            changed |= plugin.pairListView.BeginFrame(size.Y, ImGui.IsMouseDown(ImGuiMouseButton.Left));
            if(kept < 0) kept = Math.Clamp(config.WindowZooms.TryGetValue(ZoomKey, out var savedZoom) ? savedZoom : config.LastWindowZoom, MinZoom, MaxZoom);
            if(ZoomDrag.Wheel(ref kept, MinZoom, MaxZoom)) {
                config.WindowZooms[ZoomKey] = config.LastWindowZoom = kept;
                changed = true;
                scalePercent = $"{MathF.Round(kept * 100)}%";
                scaleNoticeUntil = ImGui.GetTime() + 1.4;
            }
            using var windowZoom = new WindowZoom(kept);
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
            if(!string.IsNullOrEmpty(plugin.hookProblem)) {
                ExpressionNotice(layout, "Grabbing is off", plugin.hookProblem);
                ImGui.Spacing();
            }
            // (a key being set from a button's right-click: caught here, the keybinds tab not open - and a mouse button just
            // set let go of: till then no key's button takes a click)
            if(plugin.keys.Capturing != 0 || plugin.keys.CaptureMouseGuard > 0) UpdateKeyCapture(config);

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

            // (your own character's: the face, the signs, the props, the status - a row of its own under Fun, its own colour)
            void DrawCharacter() => TileRow("character", "CHARACTER", Violet, VioletLit, character, layout, layout >= TileRowWidth(character, true) - 1f);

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
                if(plugin.kissControls.TimedKissWaiting) {
                    if(NowRow(FontAwesomeIcon.Clock, "Kiss", $"Waiting for {plugin.NameOf(plugin.kissControls.TimedKissTarget)}", null, "kissnow")) plugin.kissControls.End();
                    anything = true;
                } else if(plugin.kissControls.KissingNow(out var kissed)) { if(NowRow(FontAwesomeIcon.Kiss, "Kiss", plugin.NameOf(kissed), null, "kissnow")) plugin.kissControls.End(); anything = true; }
                if(plugin.hugging.Target != 0) { if(NowRow(FontAwesomeIcon.Heart, "Hug", plugin.NameOf(plugin.hugging.Target), null, "hugnow")) plugin.hugging.End(); anything = true; }
                foreach(var c in plugin.carrying.CarryRows()) { if(NowRow(c.On ? FontAwesomeIcon.PeopleCarry : FontAwesomeIcon.Clock, c.On ? "Carrying" : "Carry", (c.On ? "" : "Waiting for ") + (c.Name.Length > 0 ? c.Name : plugin.NameOf(c.Target)), null, $"carry{c.Target:X}")) plugin.carrying.StopCarryTarget(c.Target); anything = true; }
                foreach(var l in plugin.leashes.Snapshot()) { if(NowRow(FontAwesomeIcon.Link, "Leash", $"on {plugin.NameOf(l.Actor)}", null, $"leash{l.Actor:X}{l.Slot}")) plugin.leashes.Unclip(l.Actor); anything = true; }
                if(plugin.leashes.Count == 0 && plugin.leashes.Carrying) { if(NowRow(FontAwesomeIcon.Link, "Leash", "in your hands", null, "leashcarry")) plugin.leashes.PutAway(endReach: false); anything = true; }
                if(plugin.fight.On) { if(NowRow(FontAwesomeIcon.FistRaised, "Fight", "you're in one", null, "fightnow")) plugin.fight.FightCommand("leave"); anything = true; }
                if(plugin.phoneUp) { if(NowRow(FontAwesomeIcon.MobileAlt, "Phone", "in your hand", null, "phonenow")) plugin.PutPhoneAway(); anything = true; }
                var animOn = plugin.animationSync.AnimOn;
                var animShown = NowAnimation(animOn);
                anything |= animOn;
                if(plugin.propDoings.RpMineNamed() is { Length: > 0 } props) { if(NowRow(FontAwesomeIcon.Smoking, "Props", props, null, "propsnow")) plugin.propDoings.PutPropsAway(false); anything = true; }
                if(plugin.toybox.Holds) { if(NowRow(FontAwesomeIcon.HandHolding, "Toys", plugin.toybox.HeldIn(0) >= 0 && plugin.toybox.HeldIn(1) >= 0 ? "in both hands" : "in your hand", null, "toysnow")) plugin.toybox.PutAway(); anything = true; }
                var remoteRow = 0;
                foreach(var (label, stop) in plugin.toyRemote.RemoteToyRows()) { if(NowRow(FontAwesomeIcon.Bolt, "Toy remote", label, null, $"remotenow{remoteRow++}")) stop(); anything = true; }
                if((config.DangleParts & LooseAll) != 0) { if(NowRow(FontAwesomeIcon.Feather, "Dangle", "your limbs hang loose", null, "danglenow")) { config.DangleParts = 0; changed = true; } anything = true; }
                if(!anything) {
                    var dps = plugin.grabTits.GrabbingTits;
                    if(plugin.scene.Dps.Count > 0 && SelfActor() is { } me && plugin.scene.Dps.Has(me.Address)) dps = true;
                    if(dps || !animShown) {
                        ImGui.AlignTextToFramePadding();
                        ImGui.TextColored(dps ? Amber : Muted, dps ? "DPS active" : "No active interactions");
                    }
                    anything = dps;
                }
                if(!animShown && plugin.animationSync.AnimIdle() is { } idle) NowRow(FontAwesomeIcon.Film, "Animation", idle, null);
                var rowsEnd = ImGui.GetCursorPosY();
                var height = MathF.Max(rowsEnd - cardStartY - style.ItemSpacing.Y, 30 * Scale);
                ImGui.SetCursorPos(new Vector2(CardInsetLeft + layout - CardInset * 2 - stopWidth, cardStartY));
                if(StopButton(new Vector2(stopWidth, height), anything)) {
                    StopAll("settings button");
                    Say("[Slappy & Grabby] stopped everything.");
                }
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
                        changed |= plugin.syncToolbar.DrawSyncSettings();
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
            var bounds = plugin.pairListView.Measure(tall,view.Size.Y);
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
            var unit = MathF.Min(20 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale, MathF.Min(size.X / 14, size.Y / 6));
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

        // ---------------------------------------------------------------- the rows: small buttons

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
                var binding = TileKey(t.Id);
                if(ImGui.IsItemHovered()) {
                    var key = binding?.Field(plugin.config) ?? 0;
                    var target = TileOnTarget(t.Id) ? Targets.Target : null;
                    var heading = target == null ? t.Label : $"{t.Label} - Target: {target.Name.TextValue}";
                    var detail = waiting ? "Waiting for a response.\n" + t.Tip : missing ? "Select a target first.\n" + t.Tip : t.Tip;
                    var menu = binding == null ? "Command" : "Keybind and command";
                    if(key != 0) PluginTip.Show(heading, detail, (t.Label, "LMB"), ("Keybind", ComboLabel(key)), (menu, "RMB"));
                    else PluginTip.Show(heading, detail, (t.Label, "LMB"), (menu, "RMB"));
                }
                BindPopup(t.Id, t.Label, binding, TileCommand(t.Id));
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

        private static float DpsControls => ActionLead + 38 * Scale + 2 * RoleWidth + 10 * Scale;
        // (the buttons at the DPS row's right: its settings - and Plappy's library, only while it runs)
        private float DpsRight => (plugin.pluginLinks.PlappyOpens ? 76 : 42) * Scale;
        private float DpsRowWidth(bool names) {
            var cell = 24 * Scale;
            if(names) foreach(var spot in DpsShortSpots) cell = MathF.Max(cell, ImGui.CalcTextSize(spot).X + 6 * Scale);
            return DpsControls + CompactSpots.Length * cell + (CompactSpots.Length - 1) * 4 * Scale + DpsRight;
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
                if(ActionTile("heartcompact", FontAwesomeIcon.Heart, null, new Vector2(height), plugin.hearts.HeartForced, DpsPink, DpsPinkLit))
                    plugin.hearts.HeartToggle();
                if(ImGui.IsItemHovered()) PluginTip.Action(plugin.hearts.HeartForced ? "Hide heart controls" : "Show heart controls");
                changed |= CompactRoleSwitch(new Vector2(rowAt.X + ActionLead + 38 * Scale, top), height, ref config.CompactBottom);
                var bottom = config.CompactBottom;
                var key = bottom ? "r" : "g";
                var gap = 4 * Scale;
                var cell = (width - DpsControls - DpsRight - (CompactSpots.Length - 1) * gap) / CompactSpots.Length;
                for(var i = 0; i < CompactSpots.Length; i++) {
                    var (which, letter, name) = CompactSpots[i];
                    var lit = (bottom ? plugin.dps.ReceivingIn(which) : plugin.dps.GivingIn(which)) || (which == DpsTits && plugin.grabTits.GrabbingTits);
                    ImGui.SetCursorScreenPos(new Vector2(rowAt.X + DpsControls + i * (cell + gap), top));
                    if(ActionTile($"dps{key}{which}", null, names ? DpsShortSpots[which] : letter, new Vector2(cell, height), lit, Amber, AmberLit) && plugin.quickDrag == null)
                        DpsSpotClicked(which, bottom);
                    plugin.QuickDragSource($"dps:{(bottom ? "bot" : "top")}:{which}");
                    if(ImGui.IsItemHovered()) PluginTip.Show(name, DpsCommandText(which, bottom), (bottom ? "Receive" : "Give", "LMB"), ("Command", "RMB"));
                    BindPopup($"{key}{which}", DpsWindowSpots[which], null, DpsCommandText(which, bottom));
                }
                DpsPartPicker();
            }
            if(plugin.pluginLinks.PlappyOpens) {
                ImGui.SetCursorScreenPos(new Vector2(rowAt.X + width - 70 * Scale, top));
                if(ActionTile("plappy", FontAwesomeIcon.Film, null, new Vector2(height), plugin.animationSync.AnimOn || plugin.animationSync.AnimAsks().Count > 0, Amber, AmberLit)) PluginLinks.OpenPlappy();
                if(ImGui.IsItemHovered()) PluginTip.Show("Plappy", "Plappy's library: pick a partner animation and play it with your pairs - again: away.  (/plappy)", ("Plappy", "LMB"), ("Command", "RMB"));
                BindPopup("plappy", "Plappy", null, TileCommand("plappy"));
            }
            ImGui.SetCursorScreenPos(new Vector2(rowAt.X + width - 36 * Scale, top));
            if(ActionTile("dpssettings", FontAwesomeIcon.SlidersH, null, new Vector2(height), false, Amber, AmberLit)) plugin.dpsCommands.OpenDps(true);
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
            if(enabled) plugin.onlineCount.KeepOnlineCount();
            var state = !config.Enabled ? "Slappy is off" : !config.SyncEnabled ? "Offline" : plugin.serverLink.SyncStatus;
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
                var count = plugin.onlineCount.Text;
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

        private static string TileCommand(string id) => id switch {
            "hold" => CommandTable.Text(Verb.Hold), "carry" => CommandTable.Text(Verb.Carry), "tail" => CommandTable.Text(Verb.Tail),
            "kiss" => CommandTable.Text(Verb.KissTarget), "hug" => CommandTable.Text(Verb.Hug), "leash" => CommandTable.Text(Verb.Leash),
            "fight" => CommandTable.Text(Verb.Fight), "phone" => CommandTable.Text(Verb.Phone), "dangle" => CommandTable.Text(Verb.Dangle),
            "balloon" => CommandTable.Text(Verb.Balloon), "face" => CommandTable.Text(Verb.Faces), "signs" => CommandTable.Text(Verb.Signs),
            "props" => CommandTable.Text(Verb.Props), "status" => CommandTable.Text(Verb.Status), "plappy" => "/plappy", _ => string.Empty,
        };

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
                var part = h.Finger ? (h.Grip.FingerWhich == 1 ? "butthole" : "vagina") : zone.Name.ToLowerInvariant();
                var what = h.Leash ? $"on {who}'s leash" : zone.Kind == ZoneKind.Hand ? $"holding {who}'s hand" : $"on {who}'s {part}";
                if(NowRow(zone.Kind == ZoneKind.Hand ? FontAwesomeIcon.HandHoldingHeart : FontAwesomeIcon.HandPaper, h.Side == 0 ? "Left hand" : "Right hand", what, null, $"hand{h.Side}"))
                    plugin.handGrabs.EndHandFromUi(h.Side);
            }
            return any;
        }

        /// <summary>Plappy's: who asks you, then the one that's on or asked for and everyone's part in it, or how it ended.
        /// Whether there was any of it.</summary>
        private bool NowAnimation(bool on) {
            var asks = plugin.animationSync.AnimAsks();
            foreach(var (from, token, text) in asks)
                if(NowRow(FontAwesomeIcon.QuestionCircle, "Asks you", text, null, $"animask{from.Uid}", endTip: "Say no")) plugin.animationSync.AnimDeny(from, token);
            var rows = plugin.animationSync.AnimRows();
            for(var i = 0; i < rows.Count; i++) {
                var icon = rows[i].Mark switch {
                    AnimMark.Asked => FontAwesomeIcon.Clock,
                    AnimMark.Working => FontAwesomeIcon.HourglassHalf,
                    AnimMark.Ready => FontAwesomeIcon.Check,
                    AnimMark.Over => FontAwesomeIcon.InfoCircle,
                    _ => FontAwesomeIcon.Film,
                };
                // (the first is the animation's own: its x ends it)
                if(NowRow(icon, rows[i].What, rows[i].Rest, null, i == 0 && on ? "animnow" : null)) plugin.animationSync.AnimStop();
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
                try {
                    using var iconFont = SharpFonts.Icon();
                    ended = ImGui.SmallButton(FontAwesomeIcon.Times.ToIconString() + "##" + endId);
                } finally { ImGui.PopStyleColor(); }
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

        // ---------------------------------------------------------------- the pieces it's drawn with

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

        private static void Section(string title) {
            ImGui.Spacing();
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), title);
            ImGui.Separator();
            ImGui.Spacing();
        }

        /// <summary>STOP ALL: everything lets go - DPS, the phone, dangling limbs (the penis's too - the dynamic penis has
        /// it now), a fight too.</summary>
        internal void StopAll(string why) {
            plugin.LetGoOfEverything(why);
            plugin.consents.EndOneTimePermissions();
            if(plugin.phoneUp) plugin.PutPhoneAway();
            plugin.propDoings.PutPropsAway();
            // (your sign and your face too - unless they're set to be kept)
            if(!plugin.mainConfig.PreserveSign) plugin.signs.LowerSign();
            if(!plugin.mainConfig.PreserveEmotion && (plugin.mainConfig.IdleFace != 0 || plugin.mainConfig.IdleFaceMouth != 0)) {
                plugin.wornFace.Wear(0);
                plugin.mainConfig.IdleFaceMouth = 0;
                plugin.Save();
            }
            // (the limbs stop hanging loose - all of them)
            if((plugin.config.DangleParts & LooseAll) != 0 && !plugin.config.PermaDangle) { plugin.config.DangleParts = 0; plugin.Save(); }
            if(plugin.fight.On) plugin.fight.FightCommand("leave");
        }

        private int keysDrawnFrame;  // (the frame the keybinds tab caught keys in - not caught twice)
        private int capturingSoFar;

        /// <summary>(The climax heart) its popup, opened by a right-click: the heart's, Cum's or Aimed cum's keybind and command.</summary>
        internal void HeartBindPopup(string popup, int which) {
            if(!PluginTip.BeginPopup(popup)) return;
            plugin.hearts.BindingDrawn();
            var config = plugin.config;
            var (name, command) = which switch { 20 => ("Cum", CommandTable.Text(Verb.Cum)), 21 => ("Aimed cum", CommandTable.Text(Verb.Aim)), _ => ("Climax", CommandTable.Text(Verb.Climax)) };
            ImGui.TextColored(Soft, name);
            ImGui.Separator();
            if(plugin.keys.Capturing != 0 || plugin.keys.CaptureMouseGuard > 0) UpdateKeyCapture(config);
            if(ImGui.BeginTable("##heartbindtable", 4, ImGuiTableFlags.SizingFixedFit)) {
                ImGui.TableSetupColumn("what", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
                ImGui.TableSetupColumn("key", ImGuiTableColumnFlags.WidthFixed, 170 * Scale);
                ImGui.TableSetupColumn("mode", ImGuiTableColumnFlags.WidthFixed, 1);
                ImGui.TableSetupColumn("clear", ImGuiTableColumnFlags.WidthFixed);
                var changed = which switch {
                    20 => KeyRow(config, KeyList.Cum, "Keybind", "Just you come."),
                    21 => KeyRow(config, KeyList.CumAim, "Keybind", "Then click where it goes."),
                    _ => KeyRow(config, KeyList.Climax, "Keybind", "You come - in a DPS it's built up to, everyone in it going faster. The others come by their own."),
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

        private void BindPopup(string id, string name, KeyList.Row? key, string command) {
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("##bind" + id);
            if(!PluginTip.BeginPopup("##bind" + id)) return;
            var config = plugin.config;
            ImGui.TextColored(Soft, name);
            ImGui.Separator();
            if(key != null && ImGui.BeginTable("##bindtable" + id, 4, ImGuiTableFlags.SizingFixedFit)) {
                ImGui.TableSetupColumn("what", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
                ImGui.TableSetupColumn("key", ImGuiTableColumnFlags.WidthFixed, 170 * Scale);
                ImGui.TableSetupColumn("mode", ImGuiTableColumnFlags.WidthFixed, key == KeyList.LipKiss ? 70 * Scale : 1);   // (the kiss: Hold / Toggle, as wide as in the keybinds tab)
                ImGui.TableSetupColumn("clear", ImGuiTableColumnFlags.WidthFixed);
                var changed = KeyRow(config, key, "Keybind", id switch {
                    "hold" => "Your target: their hand taken - again: let go.",
                    "carry" => "Your target: picked up - or put down.",
                    "tail" => "Your target: dragged along by the tail - or let go.",
                    "kiss" => "Hold it: you kiss your target on the lips. Let go: the kiss ends.\nToggle: press once to kiss, again to end it.",
                    "hug" => "Your arms round your target - again: let go.",
                    "leash" => "The leash menu.",
                    _ => string.Empty,
                });
                // (the kiss: the key that puts your lips anywhere on someone, with the mouse - and how it works)
                if(key == KeyList.LipKiss) changed |= KeyRow(config, KeyList.Kiss, "Anywhere", "Hold it and hold the left mouse button on someone's skin: your lips go there (on their mouth: a kiss on the lips).\nThe middle button slides them; the hand lock keeps them there.\nToggle: the kiss stays after you let go of the mouse - press the key again to end it.");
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
                plugin.kissControls.KissSoundChoice("p");
                ImGui.Spacing();
                if(plugin.kissControls.KissLipsButtons("p")) ImGui.CloseCurrentPopup();
            }
            PluginTip.EndPopup();
        }

        /// <summary>The keys table's first column: wide enough for its longest label.</summary>
        private static float KeyLabelWidth => MathF.Max(120 * Scale, ImGui.CalcTextSize("Right Hand (Grab/Slap)").X + 8 * Scale);

        internal void UpdateKeyCapture(Settings config) {
            if(keysDrawnFrame == ImGui.GetFrameCount()) return;
            keysDrawnFrame = ImGui.GetFrameCount();
            plugin.keys.CaptureGuardTick();
            if(plugin.keys.Capturing != 0) CaptureKey(config);
        }

        private readonly Dictionary<int,(int Combo, string Label)> bindingLabels = new();

        internal void BindingButton(int which, int key, float width) {
            var capturing = plugin.keys.Capturing == which;
            if(!bindingLabels.TryGetValue(which,out var cached) || cached.Combo != key)
                bindingLabels[which] = cached = (key, ComboLabel(key) + $"###Key{which}");
            var shown = capturing ? (capturingSoFar != 0 ? ComboLabel(capturingSoFar) + " + ..." : "Press keys... (Esc: cancel)") + $"###Key{which}" : cached.Label;
            if(ImGui.Button(shown, new Vector2(width, 0)) && plugin.keys.CaptureMouseGuard <= 0)
                plugin.keys.Capture(capturing ? 0 : which);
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
            changed |= plugin.keyConditions.DrawKeyConditions(Scale);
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
                    changed |= KeyRow(config, KeyList.LeftHand, "Left Hand (Grab/Slap)", "With the grab key held: your left hand.");
                    changed |= KeyRow(config, KeyList.RightHand, "Right Hand (Grab/Slap)", "With the grab key held: your right hand.");
                    changed |= KeyRow(config, KeyList.Slide, "Slide (Hands/Mouth)", "Held: the hand on a body - or your mouth - follows the mouse over the skin.");
                    changed |= KeyRow(config, KeyList.Grab, "Grab / slap", "Hold it and click a body: a quick click slaps, holding grabs and pulls.\nHolding: middle mouse slides the hand; the other hand's button, held and dragged, moves your elbow.\nA hand that stays there: drag its elbow with this key held.");
                    changed |= KeyRow(config, KeyList.Group, "Group grab", "Hold it instead of the grab key: both sides at once (both cheeks, both breasts).");
                    changed |= KeyRow(config, KeyList.HandLock, "Hand lock", "Press: your hands keep holding after you let go of the mouse.\nPress again: the grabs let go (hand holding and leashes stay - \"Let go of all\" ends those).");
                    changed |= HideNoteTick(KeyList.HandLock.Number, ref config.HideLockNote);
                    changed |= KeyRow(config, KeyList.UpDownMirror, "Mirror hands", "Press: group grabs move one side up, the other down.\nPress again: both sides move the same way.");
                    changed |= HideNoteTick(KeyList.UpDownMirror.Number, ref config.HideMirrorNote);
                    changed |= KeyRow(config, KeyList.LetGo, "Let go of all", "Everything lets go: your hands, your leashes (back in your hands), walking with anyone -\nand you slip off a pair's leash. Also: /slappy stop");
                ImGui.EndTable();
            }
            if(Group("Body", "##keysbody")) {
                    changed |= KeyRow(config, KeyList.Kiss, "Kiss", "Hold it and hold the left mouse button on someone's skin: your lips go there (on their mouth: a kiss on the lips).\nThe middle button slides them; the hand lock keeps them there. Kissing mode on or not.\nToggle: the kiss stays after you let go of the mouse - press the key again to end it.");
                    changed |= KeyRow(config, KeyList.LipKiss, "Target lip kiss", "Hold it: you kiss your target on the lips - no click (nobody targeted: whoever's nearest). Let go: the kiss ends.\nToggle: press once to kiss, again to end it. Kissing mode on or not.");
                    changed |= KeyRow(config, KeyList.Hug, "Hug", "Your arms round your target, from wherever you stand by them. Press again: let go.  (/slappy hug)");
                    changed |= KeyRow(config, KeyList.Crouch, "Crouch", "Hold it and turn the mouse wheel: down you go, a notch at a time - and back up.");
                    changed |= KeyRow(config, KeyList.Undress, "Undress", "With a hand on someone: what they wear where your last-placed hand is comes off\n(head, top, gloves, legs, shoes) - through Glamourer; what it becomes is in the cog's Undress tab. A pair is asked first, and it's their game that does it.\nYourself: at once. /slappy redress puts everything back.");
                ImGui.EndTable();
            }
            if(Group("Together", "##keystogether")) {
                    changed |= KeyRow(config, KeyList.HoldHands, "Hold hands", "Your target (within 5 m): their hand taken. On someone whose hand you hold: let go.\nCarrying a leash: clips it on them instead.");
                    changed |= KeyRow(config, KeyList.Carry, "Carry", "Your target: picked up - or put down.");
                    changed |= KeyRow(config, KeyList.TailDrag, "Drag by tail", "Your target: a hand takes their tail and, walking off, you drag them along by it - or let go.  (/slappy tail)");
                    changed |= KeyRow(config, KeyList.Leash, "Leash", "The leash menu.");
                ImGui.EndTable();
            }
            if(Group("DPS", "##keysdps")) {
                    changed |= KeyRow(config, KeyList.Climax, "Climax", "As the climax heart: you come - in a DPS it's built up to, everyone in it going faster. The others come by their own.  (/slappy dps climax)");
                    changed |= KeyRow(config, KeyList.Cum, "Cum", "As the heart's Cum: just you come.  (/slappy cum)");
                    changed |= KeyRow(config, KeyList.CumAim, "Aimed cum", "As the heart's Aimed cum: then click where it goes.  (/slappy cum aim)");
                    changed |= KeyRow(config, KeyList.Milk, "Milk", "Hold it with a hand on a breast - yours or someone else's: it's squeezed and milk comes out of it, for as long as you hold.\nOnly the breasts held, and only if their owner has milk on (Liquids).");
                ImGui.EndTable();
            }
            if(Group("Phone", "##keysphone")) {
                    changed |= KeyRow(config, KeyList.PhoneAim, "Aim (Selfie)", "Selfie: hold it and turn the camera - the phone stays where it's held and only its view turns\n(tip it down to look over your body). Let go: the view stays turned. A quick tap: back on your face.");
                ImGui.EndTable();
            }
            if(Group("Toys", "##keystoys")) {
                    changed |= KeyRow(config, KeyList.ToysStop, "Stop all toys", "Every toy stops at once, and toys are turned off (the cog's Toys tab).\nWorks with the other keys off and with the plugin off too. While you're typing, only a combination with Ctrl or Alt counts, or a key that types nothing, like F9.\nThe Stop button in the Toys tab and /slappy toys stop always work.");
                ImGui.EndTable();
            }
            return changed;
        }

        private bool KeyRow(Settings config, KeyList.Row binding, string label, string tip) {
            var which = binding.Number;
            ref var key = ref binding.Field(config);
            var changed = false;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(label);
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            ImGui.TableNextColumn();
            // (the crouch key, the kiss key: only half of it - the other half's what goes with it, greyed out: the wheel,
            // the left hand's button)
            var after = binding.With is Extra.Wheel or Extra.LeftHand;
            var keyWidth = after ? (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize("+").X - ImGui.GetStyle().ItemSpacing.X * 2) / 2 : -1;
            // (the undress key, the carry key: the other way round - what goes with it first, greyed out: the grab key held
            // on someone; your target)
            if(binding.With is Extra.Grab or Extra.Target) {
                var half = (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize("+").X - ImGui.GetStyle().ItemSpacing.X * 2) / 2;
                ImGui.BeginDisabled();
                ImGui.Button((binding.With == Extra.Grab ? "Grab" : "Target") + $"###with{which}", new Vector2(half, 0));
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("+");
                ImGui.SameLine();
                keyWidth = -1;
            }
            BindingButton(which,key,keyWidth);
            if(after) {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("+");
                ImGui.SameLine();
                ImGui.BeginDisabled();
                ImGui.Button((binding.With == Extra.Wheel ? "Scroll Wheel" : ComboLabel(config.LeftHandKey)) + $"###with{which}", new Vector2(-1, 0));
                ImGui.EndDisabled();
            }
            ImGui.TableNextColumn();
            // held down only while held, or pressed once on / once off
            if(binding.Toggle is { } mode) {
                ref var toggle = ref mode(config);
                if(ImGui.Button((toggle ? "Toggle" : "Hold") + $"###Mode{which}", new Vector2(-1, 0))) { toggle = !toggle; changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Text(binding == KeyList.Kiss
                    ? "Hold: the kiss ends as you let go of the mouse. Toggle: it stays - press the key again to end it. Click to switch."
                    : "Hold: on while the key's held. Toggle: press once on, once off. Click to switch.");
            }
            ImGui.TableNextColumn();
            if(binding.Clearable && key != 0 && ImGui.SmallButton($"Clear##clear{which}")) { key = 0; changed = true; }
            // (the ones that can't be unset: back to what they start as)
            if(!binding.Clearable && binding.Field(SettingsDefaults) is var start and not 0 && key != start && ImGui.SmallButton($"Reset##reset{which}")) { key = start; changed = true; }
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
            var (done, cancelled, combo) = plugin.keys.CaptureCombo();
            capturingSoFar = combo;
            if(!done) return;
            var which = plugin.keys.Capturing;
            plugin.keys.Capture(0);
            capturingSoFar = 0;
            if(cancelled) return;
            var binding = KeyList.For(which);
            binding.Field(config) = combo;
            if(binding == KeyList.ToyMotion) plugin.keys.NoteCombos();
            plugin.Save();
        }
    }
}
