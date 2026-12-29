using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using static GrabbySlappy.Look;
using static GrabbySlappy.PluginInfo;
using Extra = GrabbySlappy.KeyList.Extra;
using Verb = GrabbySlappy.CommandTable.Verb;

namespace GrabbySlappy;

/// <summary>Defines the action tiles in the Together, Fun, and Character groups shared by the main window and Quick Bar.</summary>
internal sealed class MainTiles {
    /// <summary>Bar: on the Quick Bar only.</summary>
    internal enum Group { Together, Fun, Character, Bar, Hidden }

    internal sealed record Tile(Group Row, string Id, FontAwesomeIcon Icon, string Label, Verb Verb, KeyList.Row? Key,
        Func<bool> IsOn, Action Do, string Tip, string KeyTip = "", bool OnTarget = false,
        Func<bool, (bool Waiting, bool NeedsTarget)>? State = null) {
        internal string Command => CommandTable.Text(Verb);
        internal int Combo(Settings config) => Key?.Field(config) ?? 0;
        /// <summary>Something else it does while it's on, for the Quick Bar (Shift and a right click). OtherName: what that is now - null: nothing.</summary>
        internal Action? Other { get; init; }
        internal Func<string?>? OtherName { get; init; }
        internal bool Lit { get; private set; }
        internal void Refresh() => Lit = IsOn();

        // (waiting and the target are live, even between the Quick Bar's looks)
        internal (bool Waiting, bool Missing) Now() {
            if(State == null) return default;
            var (waiting, needsTarget) = State(Lit);
            return (waiting, needsTarget && Targets.Target == null);
        }
    }

    private readonly Tile[] tiles;
    internal IReadOnlyList<Tile> Together { get; }
    internal IReadOnlyList<Tile> Fun { get; }
    /// <summary>...with what's only on the Quick Bar.</summary>
    internal IReadOnlyList<Tile> OnBar { get; }
    internal IReadOnlyList<Tile> Character { get; }

    internal MainTiles(Settings config, HoldHandsKey holdHandsKey, Carrying carrying, TailDrag tailDrag,
        KissControls kissControls, Hugging hugging, Leashes leashes, LeashCommands leashCommands, Fight fight,
        Phone phone, PhoneSnap phoneSnap, Window dangleWindow, Window idleFaceWindow, SignSelection signSelection,
        Window signsWindow, Props props, Window rpWindow, CharacterStatus characterStatus, GameHub games) {
        tiles = [
            new(Group.Together, "hold", FontAwesomeIcon.HandHoldingHeart, "Hands", Verb.Hold, KeyList.HoldHands,
                holdHandsKey.AnyHandHeld, holdHandsKey.Command,
                "Hold your target's hand (within 5 m), or use again to let go. With no target, releases everyone. (/slappy hold)",
                "Hold your target's hand (press again to let go).", OnTarget: true),
            new(Group.Together, "carry", FontAwesomeIcon.PeopleCarry, "Carry", Verb.Carry, KeyList.Carry,
                () => carrying.CarryingNow, () => carrying.CarryCommand(),
                "Stand close and pick up your target (a pair, who is asked first, or an NPC; up to 4 at once).\nUse again on someone you're carrying to put them down, or with no target to view your carry list. (/slappy carry)",
                "Pick up or put down your target.",
                OnTarget: true, State: _ => (carrying.CarryWaiting, false)),
            // (Tail Drag stays hidden on both bars - /slappy tail and its key still work)
            new(Group.Hidden, "tail", FontAwesomeIcon.Paw, "Tail Drag", Verb.Tail, KeyList.TailDrag,
                () => tailDrag.Dragged != null, tailDrag.Command,
                "A hand takes your target's tail (stand right by them) - walking off, you drag them along behind you by it.\nA pair is asked first (as for carrying), an NPC isn't. On them again: let go. Nobody targeted: who you drag.  (/slappy tail)",
                "Drag your target by the tail (press again to let go).",
                OnTarget: true, State: lit => (false, !lit)),
            new(Group.Together, "kiss", FontAwesomeIcon.Kiss, "Kiss", Verb.KissTarget, KeyList.LipKiss,
                () => kissControls.TimedKissLanded, kissControls.Timed,
                "Give your target a brief kiss up close. Prompts pairs first unless they always allow kisses. (/slappy kiss target)",
                "Hold: kiss your target on the lips while held.\nToggle: press once to start, again to end.",
                OnTarget: true, State: _ => (kissControls.TimedKissWaiting, kissControls.TimedKissTarget == 0)),
            new(Group.Together, "hug", FontAwesomeIcon.Heart, "Hug", Verb.Hug, KeyList.Hug,
                () => hugging.Target != 0, hugging.Start,
                "Wrap your arms around your target from where you stand. Use again to let go. (/slappy hug)",
                "Hug your target (press again to let go).",
                OnTarget: true, State: lit => (false, !lit)),
            new(Group.Together, "leash", FontAwesomeIcon.Link, "Leash", Verb.Leash, KeyList.Leash,
                () => leashes.Count > 0 || leashes.Carrying, () => leashCommands.LeashCommand(null),
                "Choose a leash to hold, then hold Ctrl or Alt and click someone nearby to clip it on. (/slappy leash)",
                "Open the leash menu."),

            new(Group.Fun, "games", FontAwesomeIcon.Gamepad, "Games", Verb.Games, null,
                () => games.GamesAny, games.Window.Toggle,
                "Kart races, pool, poker, blackjack, roulette, chess, checkers, darts, balls - and the fight.  (/slappy games)"),
            // (in the Games window now: a button of its own only on the Quick Bar)
            new(Group.Bar, "fight", FontAwesomeIcon.FistRaised, "Fight", Verb.Fight, null,
                () => fight.On, () => fight.FightCommand(string.Empty),
                "Start a fight with your target, or open the fight menu. (/slappy fight)", OnTarget: true),
            new(Group.Fun, "phone", FontAwesomeIcon.MobileAlt, "Phone", Verb.Phone, null,
                () => phone.IsOut, phone.Toggle,
                "Hold a phone for selfies, back-camera shots, or watching yourself hold it. (/slappy phone)") {
                Other = phoneSnap.Take, OtherName = () => phone.IsOut && !phoneSnap.Taking ? "Take photo" : null },
            new(Group.Fun, "dangle", FontAwesomeIcon.Feather, "Dangle", Verb.Dangle, null,
                () => (config.DangleParts & LooseAll) != 0, dangleWindow.Toggle,
                "Choose which of your limbs hang loose. (/slappy dangle)"),
            new(Group.Fun, "balloon", BalloonIcon, "Balloon", Verb.Balloon, null,
                () => leashes.HasBalloons, leashCommands.BalloonButton,
                "Float your target (NPC or pair) above your hand on a string like a balloon. With no target, opens the Balloons window. (/slappy balloon)", OnTarget: true),

            new(Group.Character, "face", FontAwesomeIcon.Smile, "Face", Verb.Faces, null,
                () => config.IdleFace != 0, idleFaceWindow.Toggle,
                "Choose an idle expression to wear outside DPS (visible to nearby pairs). (/slappy faces or /slappy face <name>)"),
            new(Group.Character, "signs", FontAwesomeIcon.HandPaper, "Signs", Verb.Signs, null,
                () => signSelection.Mine.Kind != Gesture.None, signsWindow.Toggle,
                "Raise one or both hands to make a hand sign. (/slappy signs or /slappy sign <name>)"),
            new(Group.Character, "props", FontAwesomeIcon.GlassMartiniAlt, "RP Props", Verb.Props, null,
                () => props.AnyMine, rpWindow.Toggle,
                "Drinks, smokes, a news camera: hold them and use them.  (/slappy props)"),
            new(Group.Character, "status", FontAwesomeIcon.CommentDots, "Status", Verb.Status, null,
                () => characterStatus.Mine != 0, characterStatus.Window.Toggle,
                "Show a status over your name: AFK, Chilling and more. Pairs near you see it too.  (/slappy status - or /slappy status <name>)"),
        ];
        Together = Array.FindAll(tiles, t => t.Row == Group.Together);
        Fun = Array.FindAll(tiles, t => t.Row == Group.Fun);
        OnBar = Array.FindAll(tiles, t => t.Row is Group.Fun or Group.Bar);
        Character = Array.FindAll(tiles, t => t.Row == Group.Character);
    }

    // (once a draw in the main window, ten times a second on the Quick Bar)
    internal void Refresh() {
        foreach(var tile in tiles) if(tile.Row != Group.Hidden) tile.Refresh();
    }
}

/// <summary>Main Slappy &amp; Grabby window hosting the collapsible action cards, active status list, and sync panel.</summary>
internal sealed class SettingsWindow : Window {
    private readonly Lazy<MainPanel> panel;
    private readonly Func<string?> resting;
    private readonly Func<string> hookProblem;

    internal SettingsWindow(Lazy<MainPanel> panel, Func<string?> resting, Func<string> hookProblem)
        : base($"Slappy & Grabby {BuildVersion}###GrabbySlappy") {
        this.panel = panel;
        this.resting = resting;
        this.hookProblem = hookProblem;
        // (as wide as it's dragged - what fits shows more: icons, then their names, then Together and Fun side by
        // side; vertical resizing affects the open pair list only. Ctrl + wheel scales everything.)
        Flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        Size = new Vector2(680, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    internal void Open() => IsOpen = true;

    public override void PreDraw() {
        ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
        panel.Value.PreDraw();
    }

    public override void PostDraw() => ImGui.PopStyleColor();
    public override void OnOpen() => panel.Value.Open();

    public override void Draw() {
        var scroll = panel.Value.Draw(resting(), hookProblem());
        Flags = scroll ? Flags & ~ImGuiWindowFlags.NoScrollWithMouse : Flags | ImGuiWindowFlags.NoScrollWithMouse;
    }
}

/// <summary>Renders the main window body with zoom scaling, reorderable action cards, active rows, and sync toolbar.</summary>
internal sealed class MainPanel(Settings config, KeyBindings bindings, MainTiles rows, RightNow rightNow, InteractionStop interactionStop,
    GhostPicture ghosts, Window introWindow, Window devWindow, Window statsWindow, OptionsWindow optionsWindow,
    QuickBarWindow quickBarWindow, QuickBar quickBar,
    DpsButtons dpsButtons, ClimaxHearts hearts, DpsCommands dpsCommands, PluginLinks pluginLinks, AnimationSync animationSync,
    PairListView pairListView, SyncToolbar syncToolbar, Dictionary<string, RemotePlayer>.ValueCollection remotes,
    OnlineCount onlineCount, ServerLink serverLink, Action saveSettings) {
    private Func<RightNow.Row, bool>? showRow;
    private bool syncOpen;
    private Vector2 sizeLeast, sizeMost;
    private const float MinZoom = 0.7f, MaxZoom = 2.5f;
    private const string ZoomKey = "GrabbySlappy";   // (its entry in WindowZooms: the window's id, as the other windows' are)
    private float kept = -1f;      // (how big it's drawn - Ctrl + the wheel; -1: not read from the config yet)
    private double scaleNoticeUntil;
    private string scalePercent = string.Empty;

    // Use the previous frame's measured bounds when dragging a window edge.
    internal void PreDraw() {
        if(sizeMost.X > 0f) ImGui.SetNextWindowSizeConstraints(sizeLeast, sizeMost);
        foldHoveredBefore = foldHovered;
        foldHovered = null;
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
    internal void Open() {
        syncOpen = false;
        lastSyncState = null;
        draftOrder = null;
        draggingSection = -1;
        // (the first time: the introduction over it)
        if(!config.IntroSeen) introWindow.IsOpen = true;
    }

    internal bool Draw(string? resting, string hookProblem) {
        var style = ImGui.GetStyle();
        Notices(resting);
        var left = ImGui.GetCursorPosX();
        var padding = style.WindowPadding;
        var size = ImGui.GetWindowSize();
        var changed = pairListView.BeginFrame(size.Y, ImGui.IsMouseDown(ImGuiMouseButton.Left));
        changed |= UpdateZoom();
        using var windowZoom = new WindowZoom(kept);
        ImGui.SetWindowFontScale(1f);
        using var zoomed = SharpFonts.Begin(kept);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, style.FramePadding * kept);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, style.ItemSpacing * kept);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, style.ItemInnerSpacing * kept);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, style.CellPadding * kept);
        ImGui.PushStyleVar(ImGuiStyleVar.IndentSpacing, style.IndentSpacing * kept);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabMinSize, style.GrabMinSize * kept);

        rows.Refresh();
        var widths = Measure(size.X - padding.X * 2);
        if(!string.IsNullOrEmpty(hookProblem)) {
            ExpressionNotice(widths.Layout, "Grabbing is off", hookProblem);
            ImGui.Spacing();
        }
        bindings.CaptureFromPopup();
        changed |= DrawSections(left, widths);
        if(changed) saveSettings();
        var scroll = Fit(size, padding, widths);
        ImGui.PopStyleVar(6);
        DrawScaleNotice();
        return scroll;
    }

    private void Notices(string? resting) {
        // (parts of the bone update that keep failing: left out for up to a minute, then tried again - FrameSteps.cs)
        if(resting is { Length: > 0 }) {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.75f, 0.4f, 1f));
            ImGui.TextWrapped($"Paused after errors, tried again by itself: {resting}.");
            ImGui.PopStyleColor();
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("Everything else goes on. What went wrong is in /xllog.");
            ImGui.Spacing();
        }
        // (the last game closed with us in it: what was running, till it's clicked or the plugin's loaded again)
        if(CrashNote.Now is { Closed.Length: > 0 } crash && !ghosts.OffAfterCrash) {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.75f, 0.4f, 1f));
            ImGui.TextWrapped(crash.Closed);
            ImGui.PopStyleColor();
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("Tell this if you report a crash. Click: hide it.");
            if(ImGui.IsItemClicked()) crash.Closed = string.Empty;
            ImGui.Spacing();
        }
        ghosts.PictureOffNotice(PluginTip.Text);
    }

    private bool UpdateZoom() {
        // (none kept yet: the size last picked for any window, as the other windows open)
        if(kept < 0) kept = Math.Clamp(config.WindowZooms.TryGetValue(ZoomKey, out var savedZoom) ? savedZoom : config.LastWindowZoom, MinZoom, MaxZoom);
        if(!ZoomDrag.Wheel(ref kept, MinZoom, MaxZoom)) return false;
        config.WindowZooms[ZoomKey] = config.LastWindowZoom = kept;
        scalePercent = $"{MathF.Round(kept * 100)}%";
        scaleNoticeUntil = ImGui.GetTime() + 1.4;
        return true;
    }

    private readonly record struct Widths(float Layout, float Least, float SideWide, float Together, float Fun);

    // (as wide as it's dragged - what fits shows more: icons, their names too, then Together and Fun side by side)
    private Widths Measure(float available) {
        var tiles = rows.Together;
        var fun = rows.Fun;
        var togetherWide = TileRowWidth(tiles, true);
        var funWide = TileRowWidth(fun, true);
        var footer = 56 * Scale + (devWindow.DrawConditions() ? 6 : 5) * 30 * Scale + 70 * Scale + 30 * Scale;
        var least = MathF.Max(MathF.Max(footer, DpsListed ? DpsRowWidth(false) : 0f), MathF.Max(MathF.Max(TileRowWidth(tiles, false), TileRowWidth(fun, false)), 330 * Scale));

        var sideWide = MathF.Max(togetherWide + BlockGap + funWide, least);
        return new(Math.Clamp(available, least, sideWide), least, sideWide, togetherWide, funWide);
    }

    // (with 18+ options out of sight: only while there's one to stop)
    private bool DpsListed => AdultOptions.AdultShown(config) || dpsButtons.AnyOn;

    private bool DrawSections(float left, Widths widths) {
        var layout = widths.Layout;
        if(!MainLayout.Valid(config.SectionOrder)) config.SectionOrder = MainLayout.Default();
        var changed = draftOrder != null && EditBar(layout);
        var editing = draftOrder != null;
        var whole = draftOrder ?? config.SectionOrder;
        var order = DpsListed ? whole : MainLayout.Without(whole, MainSection.Dps);
        if(order.Length != sectionsShown) {
            draggingSection = -1;   // (one more or less of them now: what's dragged is another)
            sectionsShown = order.Length;
        }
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
            changed |= DrawSection(order, ref i, editing, left, widths);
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
            if(nudgeFrom >= 0) MainLayout.Move(whole, order[nudgeFrom], order[nudgeFrom + nudgeBy]);
            if(moving >= 0 && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
                if(ImGui.IsMouseReleased(ImGuiMouseButton.Left)) MainLayout.Move(whole, order[moving], order[target]);
                draggingSection = -1;
            }
        }
        return changed;
    }

    private bool DrawSection(MainSection[] order, ref int index, bool editing, float left, Widths widths) {
        var layout = widths.Layout;
        switch(order[index]) {
            case MainSection.Toolbar:
                return CompactToolbar(layout, index == order.Length - 1);
            case MainSection.RightNow:
                return DrawRightNow(left, layout);
            case MainSection.Together:
            case MainSection.Fun:
                DrawTiles(order, ref index, editing, widths);
                return false;
            case MainSection.Dps:
                return DpsRow(layout, layout >= DpsRowWidth(true));
            case MainSection.Sync:
                return DrawSyncCard(layout);
            default:
                return false;
        }
    }

    private void DrawTiles(MainSection[] order, ref int index, bool editing, Widths widths) {
        var section = order[index];
        var layout = widths.Layout;
        if(!editing && layout >= widths.SideWide - 1f && index + 1 < order.Length && MainLayout.ShareRow(section, order[index + 1])) {
            var top = ImGui.GetCursorScreenPos();
            var available = layout - BlockGap;
            var first = section == MainSection.Together ? widths.Together : widths.Fun;
            var share = MathF.Round(available * first / (widths.Together + widths.Fun));
            DrawActions(section, share);
            ImGui.SetCursorScreenPos(top + new Vector2(share + BlockGap, 0));
            DrawActions(order[++index], available - share);
            ImGui.SetCursorScreenPos(new Vector2(top.X, top.Y + RowHeight + BlockGap));
            DrawCharacter();
        } else {
            DrawActions(section, layout);
            if(section == MainSection.Fun) DrawCharacter();
        }

        // (your own character's: the face, the signs, the props, the status - a row of its own under Fun, its own colour)
        void DrawCharacter() => TileRow("character", "CHARACTER", Violet, VioletLit, rows.Character, layout, layout >= TileRowWidth(rows.Character, true) - 1f);

        void DrawActions(MainSection which, float width) {
            if(which == MainSection.Together)
                TileRow("together", "TOGETHER", Coral, CoralLit, rows.Together, width, width >= widths.Together - 1f);
            else TileRow("fun", "FUN", Teal, TealLit, rows.Fun, width, width >= widths.Fun - 1f);
        }
    }

    private bool DrawRightNow(float left, float layout) {
        var style = ImGui.GetStyle();
        var stopWidth = ImGui.CalcTextSize("STOP ALL").X + 42 * Scale;
        BeginCard(Coral);
        var cardStartY = ImGui.GetCursorPosY();
        nowLeft = left + CardInset;
        nowRight = nowLeft + layout - CardInset * 2 - stopWidth - 12 * Scale;
        var summary = rightNow.Rows(showRow ??= NowRow);
        if(summary.Message != null) {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(summary.Active ? Amber : Muted, summary.Message);
        }
        if(summary.Idle != null) NowRow(new(FontAwesomeIcon.Film, "Animation", summary.Idle));
        var rowsEnd = ImGui.GetCursorPosY();
        var height = MathF.Max(rowsEnd - cardStartY - style.ItemSpacing.Y, 30 * Scale);
        ImGui.SetCursorPos(new Vector2(nowLeft + layout - CardInset * 2 - stopWidth, cardStartY));
        if(StopButton(new Vector2(stopWidth, height), summary.Active)) {
            interactionStop.StopAll("settings button");
            Say("[Slappy & Grabby] Stopped everything.");
        }
        if(ImGui.IsItemHovered()) PluginTip.Show("Stop all", "End current interactions, including DPS, leashes and fights. /slappy stop", ("Stop all", "LMB"));
        ImGui.SetCursorPosY(MathF.Max(rowsEnd, cardStartY + height + style.ItemSpacing.Y));
        EndCard(layout);
        return summary.Changed;
    }

    private bool DrawSyncCard(float layout) {
        // (its row the same folded or not - how many pairs near you, connected and how many online, in green; unfolded:
        // the settings under it)
        CompactSync(layout);
        if(!syncOpen) return false;
        var changed = false;
        BeginCard(Sky);
        // (in one column as wide as the card's inside: the drop-downs and fields that run to the edge stop at the
        // card's edge, not the window's)
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(ImGui.GetStyle().CellPadding.X, 0));
        var fitted = ImGui.BeginTable("##synccard", 1, ImGuiTableFlags.None, new Vector2(layout - CardInset * 2, 0));
        ImGui.PopStyleVar();
        if(fitted) {
            ImGui.TableNextColumn();
            changed |= syncToolbar.DrawSyncSettings();
            ImGui.EndTable();
        }
        EndCard(layout);
        return changed;
    }

    private bool Fit(Vector2 size, Vector2 padding, Widths widths) {
        // Subtract only the list viewport. Cards above and below Sync keep their measured heights.
        var view = ImGui.GetMainViewport();
        var tall = ImGui.GetCursorPosY() + padding.Y;
        var scroll = tall > view.Size.Y && !ImGui.GetIO().KeyCtrl;
        var wanted = new Vector2(MathF.Round(widths.Layout + padding.X * 2), MathF.Round(MathF.Min(tall, view.Size.Y)));
        var bounds = pairListView.Measure(tall, view.Size.Y);
        sizeLeast = new Vector2(MathF.Ceiling(widths.Least + padding.X * 2), bounds.Min);
        sizeMost = new Vector2(MathF.Ceiling(widths.SideWide + padding.X * 2), bounds.Max);
        if(MathF.Abs(size.X - wanted.X) > 1f || size.Y != wanted.Y) {
            // (only a side that's really off - the width as it was dragged, else it creeps a pixel each time)
            ImGui.SetWindowSize(new Vector2(MathF.Abs(size.X - wanted.X) > 1f ? wanted.X : size.X, wanted.Y));
            // (made wider - Dalamud's text made bigger, say - on the screen before: moved left just enough to stay on it)
            var at = ImGui.GetWindowPos();
            var right = view.Pos.X + view.Size.X;
            if(wanted.X > size.X + 1f && at.X + size.X <= right + 1f && at.X + wanted.X > right)
                ImGui.SetWindowPos(new Vector2(MathF.Max(view.Pos.X, right - wanted.X), at.Y));
        }
        return scroll;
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
        var changed = false;
        var draw = ImGui.GetWindowDrawList();
        var switchSize = new Vector2(44 * Scale, 20 * Scale);
        ImGui.SetCursorScreenPos(switchAt);
        if(ImGui.InvisibleButton("##compacton", switchSize)) { config.Enabled = !config.Enabled; changed = true; }
        Tip($"Toggle the plugin on or off. (version {BuildVersion})");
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

    private int draggingSection = -1, sectionsShown;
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
        if(save) config.SectionOrder = draftOrder!;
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
        var count = devWindow.DrawConditions() ? 6 : 5;
        ImGui.SetCursorScreenPos(new Vector2(top.X + layout - linkWidth - count * (round + 5 * Scale), top.Y + (height - round) / 2));
        if(devWindow.DrawConditions()) {
            if(RoundIcon("dev", FontAwesomeIcon.Wrench, round)) devWindow.Toggle();
            if(ImGui.IsItemHovered()) PluginTip.Action("Dev tools");
            ImGui.SameLine(0, 5 * Scale);
        }
        if(RoundIcon("layout", FontAwesomeIcon.Edit, round)) {
            Array.Clear(editHeight);
            draftOrder = (MainSection[])config.SectionOrder.Clone();
        }
        if(ImGui.IsItemHovered()) PluginTip.Action("Edit layout");
        ImGui.SameLine(0, 5 * Scale);
        if(RoundIcon("quickbar", FontAwesomeIcon.GripHorizontal, round)) quickBar.Toggle();
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) quickBarWindow.OpenFor(-1);
        if(ImGui.IsItemHovered()) PluginTip.Show(null, null, (config.QuickBar.On ? "Hide the Quick Bar" : "Show the Quick Bar", "LMB"), ("Quick Bar settings", "RMB"));
        ImGui.SameLine(0, 5 * Scale);
        if(RoundIcon("stats", FontAwesomeIcon.ChartBar, round)) statsWindow.Toggle();
        if(ImGui.IsItemHovered()) PluginTip.Action("Your stats");
        ImGui.SameLine(0, 5 * Scale);
        if(RoundIcon("keys", FontAwesomeIcon.Keyboard, round)) optionsWindow.ShowKeys();
        if(ImGui.IsItemHovered()) PluginTip.Action("Keybinds");
        ImGui.SameLine(0, 5 * Scale);
        if(RoundIcon("settings", FontAwesomeIcon.Cog, round)) optionsWindow.Toggle();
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

    private void TileRow(string id, string title, Vector4 accent, Vector4 lit, IReadOnlyList<MainTiles.Tile> tiles, float width, bool names) {
        var rowAt = ImGui.GetCursorScreenPos();
        var (start, height) = RowBegin(title, id switch { "together" => FontAwesomeIcon.UserFriends, "character" => FontAwesomeIcon.UserCircle, _ => FontAwesomeIcon.Gamepad }, accent, width);
        var lead = ActionLead;
        start.X = rowAt.X + lead;
        var w = (width - lead - CardInset - (tiles.Count - 1) * 6 * Scale) / tiles.Count;
        if(id == "character") w = MathF.Min(w, 150 * Scale);   // (a row of one or two: not one button the whole way across)
        var round = 30 * Scale;
        var x = 0f;
        for(var i = 0; i < tiles.Count; i++) {
            var t = tiles[i];
            ImGui.SetCursorScreenPos(start + new Vector2(x, (height - round) / 2));
            var (waiting, missing) = t.Now();
            if(ActionTile(id + t.Id, waiting ? FontAwesomeIcon.Clock : t.Icon, names ? t.Label : null,
                new Vector2(w, round), t.Lit || waiting, accent, lit, missing, coloured: true) && !quickBar.Dragging) t.Do();   // (dragged to the Quick Bar and back: not a click)
            quickBar.DragFrom("main:" + t.Id);
            if(ImGui.IsItemHovered()) {
                var key = t.Combo(config);
                var target = t.OnTarget ? Targets.Target : null;
                var heading = target == null ? t.Label : $"{t.Label} - Target: {target.Name.TextValue}";
                var detail = waiting ? "Waiting for a response.\n" + t.Tip : missing ? "Select a target first.\n" + t.Tip : t.Tip;
                var menu = t.Key == null ? "Command" : "Keybind and command";
                if(key != 0) PluginTip.Show(heading, detail, (t.Label, "LMB"), ("Keybind", ComboLabel(key)), (menu, "RMB"));
                else PluginTip.Show(heading, detail, (t.Label, "LMB"), (menu, "RMB"));
            }
            bindings.BindPopup(t.Id, t.Label, t.Key, t.Command, t.KeyTip);
            x += w + 6 * Scale;
        }
        ImGui.SetCursorScreenPos(new Vector2(rowAt.X, rowAt.Y + height + BlockGap));
    }

    private static readonly bool CharacterRowShown = true;
    private static float ActionLead => MathF.Max(MathF.Max(RowLead("TOGETHER", true), CharacterRowShown ? RowLead("CHARACTER", true) : 0f), RowLead("DPS (18+)", true)) + 14 * Scale;

    private static float TileRowWidth(IReadOnlyList<MainTiles.Tile> tiles, bool names) {
        var widest = 30 * Scale;
        if(names) for(var i = 0; i < tiles.Count; i++) widest = MathF.Max(widest, ImGui.CalcTextSize(tiles[i].Label).X + 34 * Scale);
        return ActionLead + CardInset + tiles.Count * widest + (tiles.Count - 1) * 6 * Scale;
    }

    private static float DpsControls => ActionLead + 38 * Scale + 2 * RoleWidth + 10 * Scale;
    // (the buttons at the DPS row's right: its settings - and Plappy's library, only while it runs)
    private float DpsRight => (pluginLinks.PlappyOpens ? 76 : 42) * Scale;
    private float DpsRowWidth(bool names) {
        var cell = 24 * Scale;
        var spots = DpsButtons.Spots;
        if(names) foreach(var spot in spots) cell = MathF.Max(cell, ImGui.CalcTextSize(spot.Short).X + 6 * Scale);
        return DpsControls + spots.Length * cell + (spots.Length - 1) * 4 * Scale + DpsRight;
    }

    private bool DpsRow(float width, bool names) {
        var rowAt = ImGui.GetCursorScreenPos();
        var changed = false;
        var (_, rowHeight) = RowBegin("DPS (18+)", FontAwesomeIcon.Fire, Amber, width);
        var height = 30 * Scale;
        var top = rowAt.Y + (rowHeight - height) / 2;
        {
            ImGui.SetCursorScreenPos(new Vector2(rowAt.X + ActionLead, top));
            if(ActionTile("heartcompact", FontAwesomeIcon.Heart, null, new Vector2(height), hearts.HeartForced, DpsPink, DpsPinkLit))
                hearts.HeartToggle();
            if(ImGui.IsItemHovered()) PluginTip.Action(hearts.HeartForced ? "Hide heart controls" : "Show heart controls");
            changed |= CompactRoleSwitch(new Vector2(rowAt.X + ActionLead + 38 * Scale, top), height, ref config.CompactBottom);
            var bottom = config.CompactBottom;
            var key = bottom ? "r" : "g";
            var gap = 4 * Scale;
            var spots = DpsButtons.Spots;
            var cell = (width - DpsControls - DpsRight - (spots.Length - 1) * gap) / spots.Length;
            for(var i = 0; i < spots.Length; i++) {
                var spot = spots[i];
                var which = spot.Which;
                var lit = dpsButtons.Lit(which, bottom);
                ImGui.SetCursorScreenPos(new Vector2(rowAt.X + DpsControls + i * (cell + gap), top));
                if(ActionTile($"dps{key}{which}", null, names ? spot.Short : spot.Letter, new Vector2(cell, height), lit, Amber, AmberLit) && !quickBar.Dragging)
                    dpsButtons.DpsSpotClicked(which, bottom);
                quickBar.DragFrom($"dps:{(bottom ? "bot" : "top")}:{which}");
                var command = DpsButtons.DpsCommandText(which, bottom);
                if(ImGui.IsItemHovered()) PluginTip.Show(spot.Name, command, (bottom ? "Receive" : "Give", "LMB"), ("Command", "RMB"));
                bindings.BindPopup($"{key}{which}", spot.Name, null, command);
            }
            dpsButtons.DpsPartPicker();
        }
        if(pluginLinks.PlappyOpens) {
            ImGui.SetCursorScreenPos(new Vector2(rowAt.X + width - 70 * Scale, top));
            if(ActionTile("plappy", FontAwesomeIcon.Film, null, new Vector2(height), animationSync.AnimOn || animationSync.AnimAsks().Count > 0, Amber, AmberLit)) PluginLinks.OpenPlappy();
            if(ImGui.IsItemHovered()) PluginTip.Show("Plappy", "Open Plappy's library to play partner animations with your pairs. (/plappy)", ("Plappy", "LMB"), ("Command", "RMB"));
            bindings.BindPopup("plappy", "Plappy", null, "/plappy");
        }
        ImGui.SetCursorScreenPos(new Vector2(rowAt.X + width - 36 * Scale, top));
        if(ActionTile("dpssettings", FontAwesomeIcon.SlidersH, null, new Vector2(height), false, Amber, AmberLit)) dpsCommands.OpenDps(true);
        if(ImGui.IsItemHovered()) PluginTip.Action("DPS Settings");
        ImGui.SetCursorScreenPos(new Vector2(rowAt.X, rowAt.Y + rowHeight + BlockGap));
        return changed;
    }

    private string? lastSyncState, lastOnlineCount;
    private string connectedLabel = "Connected";
    private double? syncTransitionStart;

    /// <summary>The folded Sync: how many pairs are near you, and the connection at the right.</summary>
    private void CompactSync(float width) {
        var changed = false;
        var draw = ImGui.GetWindowDrawList();
        var rowAt = ImGui.GetCursorScreenPos();
        var near = 0;
        foreach(var remote in remotes) if(remote.Owner != 0) near++;
        var (_, height) = CompactRowBegin("sync", $"SYNC ({near})", FontAwesomeIcon.Wifi, Sky, ref syncOpen, width, ref changed);
        var enabled = config.Enabled && config.SyncEnabled;
        if(enabled) onlineCount.KeepOnlineCount();
        var state = !config.Enabled ? "Slappy is off" : !config.SyncEnabled ? "Offline" : serverLink.SyncStatus;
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
            var count = onlineCount.Text;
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

    // ---------------------------------------------------------------- right now: its rows

    private float nowLeft, nowRight;   // (where the rows fit beside STOP ALL)

    /// <summary>One row: its icon, what (muted), the rest - a depth bar if there is one - and an x if it can end.</summary>
    private bool NowRow(RightNow.Row row) {
        var (icon, what, rest, endId, endTip, deep, pick) = row;
        var draw = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var line = ImGui.GetTextLineHeight();
        IconText(draw, at + new Vector2(8 * Scale, line / 2), icon, Coral, 0.9f);
        ImGui.SetCursorScreenPos(at + new Vector2(24 * Scale, 0));
        ImGui.TextColored(Muted, what);
        ImGui.SameLine(nowLeft + 110 * Scale);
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
            if(DpsButtons.SpotCombo("##spot" + endId, ref current) && current != choose.Current) choose.Switch(current);
            ImGui.PopStyleVar();
            Tip("Switch to another spot immediately.");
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
            var barLeft = windowX + nowLeft + 110 * Scale;
            var barY = ImGui.GetCursorScreenPos().Y + 2 * Scale;
            var barWidth = MathF.Max(40 * Scale, windowX + nowRight - barLeft - 80 * Scale);
            var share = Math.Clamp(inside / 0.25f, 0f, 1f);
            draw.AddRectFilled(new Vector2(barLeft, barY), new Vector2(barLeft + barWidth, barY + 5 * Scale), ImGui.GetColorU32(TileBg), 3 * Scale);
            if(share > 0) draw.AddRectFilledMultiColor(new Vector2(barLeft, barY), new Vector2(barLeft + barWidth * share, barY + 5 * Scale),
                ImGui.GetColorU32(Coral), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Amber), ImGui.GetColorU32(Coral));
            draw.AddText(new Vector2(barLeft + barWidth + 8 * Scale, barY - line / 2 + 3 * Scale), ImGui.GetColorU32(Muted), $"{inside * 100f:0.0} cm deep");
            dpsButtons.DepthMarks(draw, endId ?? what + rest, inside, barLeft, barY, barWidth);
            ImGui.Dummy(new Vector2(1, 9 * Scale));
        }
        return ended;
    }

    // ---------------------------------------------------------------- the pieces it's drawn with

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
}

/// <summary>Builds the list of currently active hands, kisses, hugs, carries, leashes, props, toys, and animations.</summary>
internal sealed class RightNow(Settings config, Holds holds, HandGrabs handGrabs, KissControls kissControls, Hugging hugging,
    Carrying carrying, Leashes leashes, Fight fight, AnimationSync animationSync, PropDoings propDoings, Toybox toybox,
    ToyRemote toyRemote, GrabTits grabTits, Scene scene, Pairs pairs, Phone phone) {
    internal readonly record struct Row(FontAwesomeIcon Icon, string What, string Rest, string? EndId = null,
        string EndTip = "Stop", float? Deep = null, (int Current, Action<int> Switch)? Pick = null);
    internal readonly record struct Summary(bool Active, bool Changed, string? Message, string? Idle);

    // (an x can change the very next row - unclip the last leash and it's in your hands)
    internal Summary Rows(Func<Row, bool> show) {
        var active = Hands(show);
        active |= Kiss(show);
        active |= Hug(show);
        active |= Carries(show);
        active |= LeashRows(show);
        if(fight.On) {
            if(show(new(FontAwesomeIcon.FistRaised, "Fight", "in a fight", "fightnow"))) fight.FightCommand("leave");
            active = true;
        }
        if(phone.IsOut) {
            if(show(new(FontAwesomeIcon.MobileAlt, "Phone", "in your hand", "phonenow"))) phone.PutAway();
            active = true;
        }
        // (a pending invitation or a note can show without an animation running)
        var animOn = animationSync.AnimOn;
        var animShown = Animation(show, animOn);
        active |= animOn;
        if(propDoings.RpMineNamed() is { Length: > 0 } props) {
            if(show(new(FontAwesomeIcon.Smoking, "Props", props, "propsnow"))) propDoings.PutPropsAway(false);
            active = true;
        }
        active |= Toys(show);
        var changed = false;
        if((config.DangleParts & LooseAll) != 0) {
            if(show(new(FontAwesomeIcon.Feather, "Dangle", "limbs hanging loose", "danglenow"))) {
                config.DangleParts = 0;
                changed = true;
            }
            active = true;
        }
        string? message = null;
        if(!active) {
            active = grabTits.GrabbingTits;
            if(scene.Dps.Count > 0 && SelfActor()?.Address is { } me && scene.Dps.Has(me)) active = true;
            if(active) message = "DPS active";
            else if(!animShown) message = "No active interactions";
        }
        return new(active, changed, message, animShown ? null : animationSync.AnimIdle());
    }

    private bool Hands(Func<Row, bool> show) {
        var any = false;
        foreach(var hand in holds.ActingNow.Hands) {
            if(hand is not { Releasing: false } || hand.Zone < 0 || hand.Zone >= ZoneDef.All.Length) continue;
            var zone = ZoneDef.All[hand.Zone];
            var who = pairs.NameOf(hand.Actor);
            // (fingering: her vagina - there's no penis there - or her butthole)
            var part = hand.Finger ? (hand.Grip.FingerWhich == 1 ? "butthole" : "vagina") : zone.Name.ToLowerInvariant();
            var rest = hand.Leash ? $"on {who}'s leash" : zone.Kind == ZoneKind.Hand ? $"holding {who}'s hand" : $"on {who}'s {part}";
            var icon = zone.Kind == ZoneKind.Hand ? FontAwesomeIcon.HandHoldingHeart : FontAwesomeIcon.HandPaper;
            if(show(new(icon, hand.Side == 0 ? "Left hand" : "Right hand", rest, $"hand{hand.Side}"))) handGrabs.EndHandFromUi(hand.Side);
            any = true;
        }
        return any;
    }

    private bool Kiss(Func<Row, bool> show) {
        if(kissControls.TimedKissWaiting) {
            if(show(new(FontAwesomeIcon.Clock, "Kiss", $"Waiting for {pairs.NameOf(kissControls.TimedKissTarget)}", "kissnow"))) kissControls.End();
        } else if(kissControls.KissingNow(out var kissed)) {
            if(show(new(FontAwesomeIcon.Kiss, "Kiss", pairs.NameOf(kissed), "kissnow"))) kissControls.End();
        } else return false;
        return true;
    }

    private bool Hug(Func<Row, bool> show) {
        if(hugging.Target == 0) return false;
        if(show(new(FontAwesomeIcon.Heart, "Hug", pairs.NameOf(hugging.Target), "hugnow"))) hugging.End();
        return true;
    }

    private bool Carries(Func<Row, bool> show) {
        var rows = carrying.CarryRows();
        foreach(var (target, name, on) in rows) {
            var who = name.Length > 0 ? name : pairs.NameOf(target);
            var icon = on ? FontAwesomeIcon.PeopleCarry : FontAwesomeIcon.Clock;
            if(show(new(icon, on ? "Carrying" : "Carry", on ? who : $"Waiting for {who}", $"carry{target:X}")))
                carrying.StopCarryTarget(target);
        }
        return rows.Length > 0;
    }

    private bool LeashRows(Func<Row, bool> show) {
        var lines = leashes.Snapshot();
        foreach(var line in lines)
            if(show(new(FontAwesomeIcon.Link, "Leash", $"on {pairs.NameOf(line.Actor)}", $"leash{line.Actor:X}{line.Slot}")))
                leashes.Unclip(line.Actor);
        if(leashes.Count != 0 || !leashes.Carrying) return lines.Length > 0;
        if(show(new(FontAwesomeIcon.Link, "Leash", "in your hands", "leashcarry"))) leashes.PutAway(endReach: false);
        return true;
    }

    private bool Animation(Func<Row, bool> show, bool on) {
        var asks = animationSync.AnimAsks();
        foreach(var (from, token, text) in asks)
            if(show(new(FontAwesomeIcon.QuestionCircle, "Request", text, $"animask{from.Uid}", "Decline"))) animationSync.AnimDeny(from, token);
        var rows = animationSync.AnimRows();
        for(var i = 0; i < rows.Count; i++) {
            var row = rows[i];
            var icon = row.Mark switch {
                AnimMark.Asked => FontAwesomeIcon.Clock,
                AnimMark.Working => FontAwesomeIcon.HourglassHalf,
                AnimMark.Ready => FontAwesomeIcon.Check,
                AnimMark.Over => FontAwesomeIcon.InfoCircle,
                _ => FontAwesomeIcon.Film,
            };
            // (the first is the animation's own: its x ends it)
            if(show(new(icon, row.What, row.Rest, i == 0 && on ? "animnow" : null))) animationSync.AnimStop();
        }
        return asks.Count + rows.Count > 0;
    }

    private bool Toys(Func<Row, bool> show) {
        var held = toybox.Holds;
        if(held) {
            var where = toybox.HeldIn(0) >= 0 && toybox.HeldIn(1) >= 0 ? "in both hands" : "in your hand";
            if(show(new(FontAwesomeIcon.HandHolding, "Toys", where, "toysnow"))) toybox.PutAway();
        }
        var remoteRow = 0;
        foreach(var (label, stop) in toyRemote.RemoteToyRows())
            if(show(new(FontAwesomeIcon.Bolt, "Toy remote", label, $"remotenow{remoteRow++}"))) stop();
        return held || remoteRow > 0;
    }
}

/// <summary>Executes STOP ALL and /slappy stop, ending active interactions and resetting non-preserved character effects.</summary>
internal sealed class InteractionStop(Settings config, Consents consents, PropDoings propDoings, Signs signs,
    WornFace wornFace, Fight fight, Action<string> letGo, Phone phone, MouseOwner mouseOwner, SignEdits signEdits, Action save) {
    /// <summary>The main window's STOP ALL and /slappy stop.</summary>
    internal void StopAll(string why) {
        letGo(why);
        consents.EndOneTimePermissions();
        phone.PutAway();
        propDoings.PutPropsAway();
        // (your sign and your face too - unless they're set to be kept)
        if(!config.PreserveSign) signs.LowerSign();
        if(!config.PreserveEmotion && (config.IdleFace != 0 || config.IdleFaceMouth != 0)) {
            wornFace.Wear(0);
            config.IdleFaceMouth = 0;
            save();
        }
        // (the limbs stop hanging loose - all of them)
        if((config.DangleParts & LooseAll) != 0 && !config.PermaDangle) { config.DangleParts = 0; save(); }
        if(fight.On) fight.FightCommand("leave");
    }

    internal void Command(string arg) {
        StopAll("/slappy " + arg.ToLowerInvariant());
        Say("[Slappy & Grabby] Released everything (hands, leashes, and following).");
    }

    /// <summary>What of your own look ends with the character, or with the plugin turned off: not what's set to be kept.</summary>
    internal void ResetCharacterEffects(bool sessionEnding) {
        var oldFace = config.IdleFace;
        ClearCharacterSelections(sessionEnding);
        if(!signEdits.SavePending() && config.IdleFace != oldFace) save();
    }

    private void ClearCharacterSelections(bool sessionEnding) {
        mouseOwner.Clear();
        if(sessionEnding || !config.PreserveSign) signs.LowerSign();
        if(!config.PreserveEmotion) config.IdleFace = config.IdleFaceMouth = 0;
    }
}

/// <summary>Draws keybind capture buttons and right-click popups for action tiles and the climax heart.</summary>
internal sealed class KeyBindings(Settings config, Keys keys, KeyConditions keyConditions, KissControls kissControls, Action save) {
    // (a key set from a popup: catch it even with the keybinds tab closed, and wait for the mouse to let go)
    internal void CaptureFromPopup() {
        if((keys.Capturing != 0 || keys.CaptureMouseGuard > 0) && keys.UpdateKeyCapture(config)) save();
    }

    /// <summary>(The climax heart) its popup, opened by a right-click: the heart's, Cum's or Aimed cum's keybind and command.</summary>
    internal void HeartBindPopup(int which) {
        var (name, command) = which switch { 20 => ("Cum", CommandTable.Text(Verb.Cum)), 21 => ("Aimed cum", CommandTable.Text(Verb.Aim)), _ => ("Climax", CommandTable.Text(Verb.Climax)) };
        ImGui.TextColored(Soft, name);
        ImGui.Separator();
        CaptureFromPopup();
        if(ImGui.BeginTable("##heartbindtable", 4, ImGuiTableFlags.SizingFixedFit)) {
            ImGui.TableSetupColumn("what", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
            ImGui.TableSetupColumn("key", ImGuiTableColumnFlags.WidthFixed, 170 * Scale);
            ImGui.TableSetupColumn("mode", ImGuiTableColumnFlags.WidthFixed, 1);
            ImGui.TableSetupColumn("clear", ImGuiTableColumnFlags.WidthFixed);
            var changed = which switch {
                20 => KeyRow(KeyList.Cum, "Keybind", "Trigger climax for yourself only."),
                21 => KeyRow(KeyList.CumAim, "Keybind", "Press, then click where to aim."),
                _ => KeyRow(KeyList.Climax, "Keybind", "You come - in a DPS it's built up to, everyone in it going faster. The others come by their own."),
            };
            ImGui.EndTable();
            if(changed) save();
        }
        ImGui.Spacing();
        ImGui.TextColored(Muted, "Command:");
        ImGui.SameLine();
        ImGui.TextUnformatted(command);
        ImGui.SameLine();
        if(ImGui.SmallButton("Copy##heartbindcopy")) ImGui.SetClipboardText(command);
    }

    /// <summary>The button just drawn, right-clicked: its keybind (set it there) and its command.</summary>
    internal void BindPopup(string id, string name, KeyList.Row? key, string command, string keyTip = "") {
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("##bind" + id);
        if(!PluginTip.BeginPopup("##bind" + id)) return;
        ImGui.TextColored(Soft, name);
        ImGui.Separator();
        if(key != null && ImGui.BeginTable("##bindtable" + id, 4, ImGuiTableFlags.SizingFixedFit)) {
            ImGui.TableSetupColumn("what", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
            ImGui.TableSetupColumn("key", ImGuiTableColumnFlags.WidthFixed, 170 * Scale);
            ImGui.TableSetupColumn("mode", ImGuiTableColumnFlags.WidthFixed, key == KeyList.LipKiss ? 70 * Scale : 1);   // (the kiss: Hold / Toggle, as wide as in the keybinds tab)
            ImGui.TableSetupColumn("clear", ImGuiTableColumnFlags.WidthFixed);
            var changed = KeyRow(key, "Keybind", keyTip);
            // (the kiss: the key that puts your lips anywhere on someone, with the mouse - and how it works)
            if(key == KeyList.LipKiss) changed |= KeyRow(KeyList.Kiss, "Anywhere", "Hold with the left mouse button on someone's skin to kiss that spot (click their mouth for a lip kiss).\nMiddle mouse slides; Hand Lock keeps it in place.\nToggle: kiss stays after releasing the mouse (press the key again to end).");
            ImGui.EndTable();
            if(changed) save();
        } else ImGui.TextColored(Muted, "No keybind available.");
        if(command.Length > 0) {
            ImGui.Spacing();
            ImGui.TextColored(Muted, "Command:");
            ImGui.SameLine();
            ImGui.TextUnformatted(command);
            ImGui.SameLine();
            if(ImGui.SmallButton("Copy##bindcopy" + id)) ImGui.SetClipboardText(command);
        }
        // (the kiss: its sounds and your lips too)
        if(key == KeyList.LipKiss) {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(Muted, "Kiss sound:");
            kissControls.KissSoundChoice("p");
            ImGui.Spacing();
            if(kissControls.KissLipsButtons("p")) ImGui.CloseCurrentPopup();
        }
        PluginTip.EndPopup();
    }

    /// <summary>The keys table's first column: wide enough for its longest label.</summary>
    private static float KeyLabelWidth => MathF.Max(120 * Scale, ImGui.CalcTextSize("Right Hand (Grab/Slap)").X + 8 * Scale);

    private readonly Dictionary<int,(int Combo, string Label)> bindingLabels = new();

    internal void BindingButton(int which, int key, float width) {
        var capturing = keys.Capturing == which;
        if(!bindingLabels.TryGetValue(which,out var cached) || cached.Combo != key)
            bindingLabels[which] = cached = (key, ComboLabel(key) + $"###Key{which}");
        var shown = capturing ? (keys.CapturingSoFar != 0 ? ComboLabel(keys.CapturingSoFar) + " + ..." : "Press keys... (Esc to cancel)") + $"###Key{which}" : cached.Label;
        if(ImGui.Button(shown, new Vector2(width, 0)) && keys.CaptureMouseGuard <= 0)
            keys.Capture(capturing ? 0 : which);
    }

    internal bool DrawKeys() {
        var changed = false;
        var adult = AdultOptions.AdultShown(config);
        if(keys.UpdateKeyCapture(config)) save();
        {
            ImGui.TextUnformatted("Show keybind status");
            bool Way(string label, Settings.NoteWays way, string tip) {
                var on = (config.StatusNoteWays & way) != 0;
                var hit = UiToggle($"{label}##noteway{(int)way}", ref on);
                if(ImGui.IsItemHovered()) PluginTip.Text(tip);
                if(hit) config.StatusNoteWays = on ? config.StatusNoteWays | way : config.StatusNoteWays & ~way;
                return hit;
            }
            changed |= Way("On screen", Settings.NoteWays.OnScreen, "Shows the active mode and keybind over the game. Drag to reposition.");
            ImGui.SameLine();
            changed |= Way("Toast", Settings.NoteWays.Toast, "Shows a Dalamud notification. When only Toast is enabled, it stays until the mode ends.");
            ImGui.SameLine();
            changed |= Way("Server info bar", Settings.NoteWays.InfoBar, "Shows L and M in the server info bar. Click to toggle each mode (grey = off).");
            if((config.StatusNoteWays & Settings.NoteWays.OnScreen) != 0) {
                ImGui.Indent();
                changed |= UiToggle("Lock position##noteslocked", ref config.NotesLocked);
                if(ImGui.IsItemHovered()) PluginTip.Text("Keep on-screen notes fixed in place. Turn off to drag them anywhere.");
                ImGui.Unindent();
            }
            ImGui.Spacing();
        }
        changed |= keyConditions.DrawKeyConditions(Scale);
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
                changed |= KeyRow(KeyList.LeftHand, "Left Hand (Grab/Slap)", "Left hand button (use with the Grab key).");
                changed |= KeyRow(KeyList.RightHand, "Right Hand (Grab/Slap)", "Right hand button (use with the Grab key).");
                changed |= KeyRow(KeyList.Slide, "Slide (Hands/Mouth)", "Hold to slide your hand or mouth along the skin with the mouse.");
                changed |= KeyRow(KeyList.Grab, "Grab / slap", "Hold and click a body: quick click to slap, hold to grab and pull.\nWhile holding: middle mouse slides the hand; drag with the other hand's button to move your elbow.\nFor a locked hand, hold this key to drag its elbow.");
                changed |= KeyRow(KeyList.Group, "Group grab", "Hold instead of the Grab key to grab both sides at once (both cheeks or breasts).");
                changed |= KeyRow(KeyList.HandLock, "Hand lock", "Press to keep your hands holding after releasing the mouse.\nPress again to release grabs (hand holding and leashes stay active; use \"Let go of all\" to end those).");
                changed |= HideNoteTick(KeyList.HandLock.Number, ref config.HideLockNote);
                changed |= KeyRow(KeyList.UpDownMirror, "Mirror hands", "Press so group grabs move one side up and the other down.\nPress again so both sides move together.");
                changed |= HideNoteTick(KeyList.UpDownMirror.Number, ref config.HideMirrorNote);
                changed |= KeyRow(KeyList.LetGo, "Let go of all", "Releases everything: grabs, leashes (returned to your hands), following, and slips off a pair's leash. (/slappy stop)");
            ImGui.EndTable();
        }
        if(Group("Body", "##keysbody")) {
                changed |= KeyRow(KeyList.Kiss, "Kiss", "Hold with the left mouse button on someone's skin to kiss that spot (click their mouth for a lip kiss), even outside Kiss mode.\nMiddle mouse slides; Hand Lock keeps it in place.\nToggle: kiss stays after releasing the mouse (press the key again to end).");
                changed |= KeyRow(KeyList.LipKiss, "Target lip kiss", "Hold to kiss your target on the lips (or the nearest player if untargeted), even outside Kiss mode. Release to end.\nToggle: press once to start, again to end.");
                changed |= KeyRow(KeyList.Hug, "Hug", "Wrap your arms around your target from where you stand. Press again to let go. (/slappy hug)");
                changed |= KeyRow(KeyList.Crouch, "Crouch", "Hold and scroll the mouse wheel to crouch down or stand back up.");
                if(adult) changed |= KeyRow(KeyList.Undress, "Undress", "While grabbing someone, removes the clothing under your last-placed hand (head, body, hands, legs, feet) via Glamourer.\nConfigure replacement layers under Settings > Undress. Pairs are prompted first; self-undressing is immediate. Use /slappy redress to restore.");
            ImGui.EndTable();
        }
        if(Group("Together", "##keystogether")) {
                changed |= KeyRow(KeyList.HoldHands, "Hold hands", "Hold your target's hand (within 5 m), or press again to let go.\nIf you're holding a leash, clips it onto them instead.");
                changed |= KeyRow(KeyList.Carry, "Carry", "Pick up or put down your target.");
                changed |= KeyRow(KeyList.TailDrag, "Drag by tail", "Grab your target's tail to drag them as you walk, or press again to let go. (/slappy tail)");
                changed |= KeyRow(KeyList.Leash, "Leash", "Open the leash menu.");
            ImGui.EndTable();
        }
        if(adult && Group("DPS", "##keysdps")) {
                changed |= KeyRow(KeyList.Climax, "Climax", "As the climax heart: you come - in a DPS it's built up to, everyone in it going faster. The others come by their own.  (/slappy dps climax)");
                changed |= KeyRow(KeyList.Cum, "Cum", "Triggers climax for yourself only. (/slappy cum)");
                changed |= KeyRow(KeyList.CumAim, "Aimed cum", "Press, then click where to aim your cum. (/slappy cum aim)");
                changed |= KeyRow(KeyList.Milk, "Milk", "Hold while grabbing a breast (yours or someone else's) to squeeze and milk it.\nOnly affects held breasts whose owner has milk enabled under Liquids.");
            ImGui.EndTable();
        }
        if(Group("Phone", "##keysphone")) {
                changed |= KeyRow(KeyList.PhoneAim, "Aim (Selfie)", "In Selfie mode, hold while turning the camera to aim the lens without moving the phone (tilt down to look over your body).\nRelease to keep the angle, or tap to recenter on your face.");
            ImGui.EndTable();
        }
        if(Group("Devices", "##keystoys")) {
                changed |= KeyRow(KeyList.ToysStop, "Stop all devices", "Every device stops at once, and devices are turned off (the cog's Devices tab).\nWorks with the other keys off and with the plugin off too. While you're typing, only a combination with Ctrl or Alt counts, or a key that types nothing, like F9.\nThe Stop button in the Devices tab and /slappy toys stop always work.");
            ImGui.EndTable();
        }
        return changed;
    }

    private bool KeyRow(KeyList.Row binding, string label, string tip) {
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
                ? "Hold: kiss ends when you release the mouse. Toggle: kiss stays until you press the key again. Click to switch."
                : "Hold: active while held. Toggle: press once to turn on, again to turn off. Click to switch.");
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
}

internal sealed partial class Keys {
    private int keysDrawnFrame;
    internal int CapturingSoFar { get; private set; }

    // (several windows can take a key in the same frame)
    internal bool UpdateKeyCapture(Settings target) {
        if(keysDrawnFrame == ImGui.GetFrameCount()) return false;
        keysDrawnFrame = ImGui.GetFrameCount();
        CaptureGuardTick();
        if(Capturing == 0) return false;

        var (done, cancelled, combo) = CaptureCombo();
        CapturingSoFar = combo;
        if(!done) return false;
        var which = Capturing;
        Capture(0);
        CapturingSoFar = 0;
        if(cancelled) return false;
        var binding = KeyList.For(which);
        binding.Field(target) = combo;
        if(binding == KeyList.ToyMotion) NoteCombos();
        return true;
    }
}
