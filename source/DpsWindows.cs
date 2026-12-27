using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

/// <summary>Lets the DPS window switch between editing your own settings and an individual GPose or local actor's.</summary>
internal sealed class DpsProfiles(ActorSettings actorSettings, DpsActors dpsActors, Func<nint, string> nameOf, Action<nint> rebuildStyle) {
    /// <summary>Whose spots Configure Holes shows: in GPose the actor picked (or you there) - else yours.</summary>
    internal nint HoleActor => actorSettings.EditedActor != 0 && actorSettings.SceneMode ? actorSettings.EditedActor : Client.IsGPosing ? SelfActor()?.Address ?? 0 : Objects.LocalPlayer?.Address ?? 0;

    internal void Refresh(Settings target) {
        if(target != actorSettings.Yours() && actorSettings.EditedActor != 0) rebuildStyle(actorSettings.EditedActor);
    }

    /// <summary>(The DPS settings window, in GPose) whose settings it shows: yours, or one of the actors' here.</summary>
    internal void DrawGposeProfilePicker(float scale) {
        if(!actorSettings.SceneMode) return;
        var me = SelfActor()?.Address ?? 0;
        var actors = dpsActors.DpsPoseActors();
        string NameHere(nint who) { foreach(var (address, name) in actors) if(address == who) return name; return nameOf(who); }
        if(actorSettings.EditedActor != 0 && !actors.Any(a => a.Address == actorSettings.EditedActor)) actorSettings.Edit(0);
        // (an actor's, not yours: said so, in the actors' pink)
        var theirs = actorSettings.EditedActor != 0;
        var pink = new System.Numerics.Vector4(1f, 0.45f, 0.75f, 1f);
        if(theirs) ImGui.TextColored(pink, "Editing Actor:"); else ImGui.TextUnformatted("Editing:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220 * scale);
        if(theirs) { ImGui.PushStyleColor(ImGuiCol.FrameBg, new System.Numerics.Vector4(0.55f, 0.18f, 0.38f, 0.75f)); ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new System.Numerics.Vector4(0.7f, 0.25f, 0.5f, 0.85f)); }
        var open = ImGui.BeginCombo("##gposeediting", actorSettings.EditedActor == 0 ? "You" : NameHere(actorSettings.EditedActor) + (actorSettings.HasOwn(actorSettings.EditedActor) ? "" : " (yours)"));
        if(theirs) ImGui.PopStyleColor(2);
        if(open) {
            if(ImGui.Selectable("You", actorSettings.EditedActor == 0)) actorSettings.Edit(0);
            foreach(var (address, name) in actors)
                if(ImGui.Selectable($"{name}{(actorSettings.HasOwn(address) ? " *" : "")}##gposeactor{address}", actorSettings.EditedActor == address)) actorSettings.Edit(address);
            ImGui.EndCombo();
        }
        if(ImGui.IsItemHovered()) PluginTip.Text(Client.IsGPosing ? "GPose only: yours and each actor's DPS settings - changes here are put back when GPose ends.\nSave them with the preset bar while they're picked."
            : "Whose DPS settings these are: yours, or an actor's own.\nAn actor's aren't kept - save them with the preset bar while it's picked.");
        ImGui.Spacing();
    }

    /// <summary>Draw the settings picked in the DPS window. An actor's changes go straight onto that actor.</summary>
    internal bool DrawDpsSettingsFor(Func<Settings, bool> draw) {
        var actor = actorSettings.EditedActor;
        if(actor == 0 || !actorSettings.SceneMode || actorSettings.Own(actor) is not { } own) return draw(actorSettings.Yours());
        var changed = draw(own);
        if(changed) rebuildStyle(actor);
        return changed;
    }
}

// The DPS window: up for both of you whenever a DPS starts (and on /slappy dps) - who with, the sound, the jiggle, the
// dangling limbs. Its "DPS configurations" (top right): DPS itself, your spots, the test prop.
// The DPS window: any shape you drag it to - wider or narrower, taller or shorter, each on its own - at Dalamud's own
// size, as other windows are: nothing in it grows or shrinks. What's in it reflows instead: the spots wrap to fit, the
// settings scroll in whatever height is left.
internal sealed class DpsWindow : Window {
    public override void PreDraw() => ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
    public override void PostDraw() => ImGui.PopStyleColor();
    private readonly Lazy<DpsPanel> panel;
    private readonly ActorSettings actorSettings;
    private readonly LineUps lineUps;
    private readonly SceneAligns sceneAligns;
    private readonly Scene scene;
    private readonly Action save;
    private readonly ActorsPanel actorsPanel;
    private readonly Action<Vector2, Vector2, bool, float> drawGposeDrawer;
    private bool dpsWindowWasIn;
    private float alignDrawerShown;   // (how far out the drawer is: 0 in - 1 out)
    private bool AlignShowing => alignDrawerShown > 0.01f;

    internal DpsWindow(Lazy<DpsPanel> panel, ActorSettings actorSettings, LineUps lineUps, SceneAligns sceneAligns, Scene scene,
        Action save, ActorsPanel actorsPanel, Action<Vector2, Vector2, bool, float> drawGposeDrawer)
        : base("DPS###GrabbySlappyDpsWindow", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) {
        this.panel = panel;
        this.actorSettings = actorSettings;
        this.lineUps = lineUps;
        this.sceneAligns = sceneAligns;
        this.scene = scene;
        this.save = save;
        this.actorsPanel = actorsPanel;
        this.drawGposeDrawer = drawGposeDrawer;
        Size = new Vector2(540, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(460, 120), MaximumSize = new Vector2(4000, 4000) };
    }

    // (closed - even mid DPS: the align nudge in again; opened again it starts in)
    public override void OnClose() { lineUps.Drawer(false); alignDrawerShown = 0f; actorsPanel.Close(); }

    public override void Draw() {
        var body = panel.Value;
        var was = SetZoom(1f);
        var size = ImGui.GetWindowSize();
        try {
            if(body.Draw(ImGui.GetContentRegionAvail().X)) save();
        } finally {
            SetZoom(was);
        }
        // (as tall as what's in it - every dropdown opened shown whole - up to most of the screen; past that the
        // settings scroll. Folded: just what's left. Its width's yours.)
        var want = actorSettings.Yours().DpsSettingsOpen && body.WantHeight > 0 ? body.WantHeight : ImGui.GetCursorPosY();
        var cap = MathF.Min(780 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale, ImGui.GetMainViewport().Size.Y * 0.85f);
        var fit = MathF.Min(MathF.Ceiling(want + ImGui.GetStyle().WindowPadding.Y), cap);
        if(MathF.Abs(fit - size.Y) > 0.5f) ImGui.SetWindowSize(new Vector2(size.X, fit));
        DrawAlignDrawer(ImGui.GetWindowPos(), ImGui.GetWindowSize());
        actorsPanel.Draw(ImGui.GetWindowPos(), ImGui.GetWindowSize(), AlignShowing);
        drawGposeDrawer(ImGui.GetWindowPos(), ImGui.GetWindowSize(), AlignShowing, actorsPanel.Bottom);
    }

    /// <summary>(The DPS window, auto align on) the drawer at its left: an arrow tab just under its title bar that slides
    /// it out - your nudge on the line-up's offset, moved and turned. Out by itself when a line-up's done; in again by the
    /// arrow. Drawn in the theme's own colours, as small as what's in it.</summary>
    private void DrawAlignDrawer(Vector2 windowAt, Vector2 windowSize) {
        // (GPose: none - actors are placed there with a posing tool)
        if(Client.IsGPosing) { alignDrawerShown = 0f; return; }
        var posing = false;
        var subject = posing ? sceneAligns.NudgeFor(actorSettings.EditedActor, actorSettings.GposeSelfCopy()?.Address ?? 0) : 0;
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
        alignDrawerShown = Math.Clamp(alignDrawerShown + (lineUps.DrawerOpen ? dt : -dt) / 0.18f, 0f, 1f);
        var t = alignDrawerShown * alignDrawerShown * (3f - 2f * alignDrawerShown);   // (eased in and out)
        // (sized to what's in it: a title row, four sliders - the labels' width and a slider each)
        var pad = 8f * scale;
        var row = ImGui.GetFrameHeight();
        var gap = style.ItemSpacing.Y;
        var sliderWidth = 110f * scale;
        var labelWidth = ImGui.CalcTextSize("Back / forward").X;
        var panel = pad + sliderWidth + style.ItemInnerSpacing.X + labelWidth + pad;
        var height = pad + row * 5 + gap * 4 + pad;
        var tab = 16f * scale;
        var tabHeight = 40f * scale;
        var width = tab + panel * t;
        // (just under the title bar - where it is whatever's open below)
        var top = windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale;
        // (no room for it on the left - the window near the screen's left edge: on the right instead)
        var view = ImGui.GetMainViewport();
        var right = windowAt.X - (tab + panel) < view.Pos.X;
        ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X : windowAt.X - width, top), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, t > 0.01f ? height : tabHeight), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;
        var shown = ImGui.Begin("##dpsaligndrawer", flags);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);
        if(!shown) { ImGui.End(); return; }
        var draw = ImGui.GetWindowDrawList();
        var at = ImGui.GetWindowPos();
        var rounding = style.WindowRounding;
        // the panel: sliding out from behind the DPS window - the theme's window colour and border
        var outerCorners = right ? ImDrawFlags.RoundCornersRight : ImDrawFlags.RoundCornersLeft;
        if(t > 0.01f) {
            var panelAt = at + new Vector2(right ? tab : 0f, 0f);
            var panelEnd = panelAt + new Vector2(panel * t, height);
            draw.AddRectFilled(panelAt, panelEnd, ImGui.GetColorU32(ImGuiCol.WindowBg), rounding, outerCorners);
            if(style.WindowBorderSize > 0) draw.AddRect(panelAt, panelEnd, ImGui.GetColorU32(ImGuiCol.Border), rounding, outerCorners, style.WindowBorderSize);
            // (its content slides with it: out from under the DPS window)
            var x = right ? tab + pad - panel * (1f - t) : pad - panel * (1f - t);
            var ready = posing ? subject != 0 : lineUps.NudgeReady;
            ImGui.SetCursorPos(new Vector2(x, pad));
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Align nudge");
            if(ImGui.IsItemHovered()) PluginTip.Text(posing ? "Moves and turns the actor whose settings are shown (none picked: you) - on top of where auto align put it, if it did."
                : ready ? "Moves and turns you a little - on top of where auto align put you, if it did." : "For while you're in a DPS.");
            var changed = false;
            var (by, turn) = posing ? sceneAligns.NudgeOf(subject) : (lineUps.Nudge, lineUps.NudgeTurn);
            ImGui.BeginDisabled(!ready);
            var resetWidth = ImGui.CalcTextSize("Reset").X + style.FramePadding.X * 2;
            ImGui.SameLine(x + panel - pad * 2 - resetWidth);
            if(ImGui.Button("Reset##alignnudge")) { by = Vector3.Zero; turn = 0f; changed = true; }
            // (as SimpleHeels' own temp offset: dragged - fine, no end to it - or Ctrl + click to type a number)
            void Row(string label, string id, ref float value, float speed, string format) {
                ImGui.SetCursorPosX(x);
                ImGui.SetNextItemWidth(sliderWidth);
                changed |= ImGui.DragFloat($"{label}##{id}", ref value, speed, 0f, 0f, format);
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Drag left or right to adjust.", ("Faster", "Shift + Drag"), ("Finer", "Alt + Drag"), ("Type a number", "Ctrl + LMB"));
            }
            Row("Down / up", "aligny", ref by.Y, 0.05f, "%.2f cm");
            Row("Back / forward", "alignz", ref by.Z, 0.05f, "%.2f cm");
            Row("Left / right", "alignx", ref by.X, 0.05f, "%.2f cm");
            Row("Turn", "alignturn", ref turn, 0.1f, "%.1f deg");
            turn = WrapDegrees(turn);
            ImGui.EndDisabled();
            if(changed && ready && posing) sceneAligns.Nudge(subject, by, turn);
            else if(changed && ready) lineUps.Put(by, turn);
        }
        // the tab: the arrow at the DPS window's edge, at the top - out it points in, in it points out
        var tabAt = at + new Vector2(right ? 0f : width - tab, 0f);
        var tabSize = new Vector2(tab, tabHeight);
        ImGui.SetCursorScreenPos(tabAt);
        if(ImGui.InvisibleButton("##aligndrawertab", tabSize)) lineUps.Drawer(!lineUps.DrawerOpen);
        var hovered = ImGui.IsItemHovered();
        draw.AddRectFilled(tabAt, tabAt + tabSize, ImGui.GetColorU32(hovered ? ImGuiCol.ButtonHovered : ImGuiCol.Button), rounding, outerCorners);
        // (pointing the way it'll go: out, away from the DPS window - in, back toward it)
        var pointsLeft = right ? lineUps.DrawerOpen : !lineUps.DrawerOpen;
        Look.IconText(draw, tabAt + tabSize / 2, pointsLeft ? Dalamud.Interface.FontAwesomeIcon.ChevronLeft : Dalamud.Interface.FontAwesomeIcon.ChevronRight, style.Colors[(int)ImGuiCol.Text], 0.8f);
        if(hovered) PluginTip.Text(lineUps.DrawerOpen ? "Put the align nudge away" : "Align nudge: move or turn yourself a little in a DPS");
        ImGui.End();
    }

    /// <summary>Every frame (after the DPS list's made): a DPS you're in just started - the window up.</summary>
    internal void Follow(nint self) {
        var inIt = scene.Dps.Has(self);
        if(inIt && !dpsWindowWasIn && actorSettings.Yours().DpsAutoOpen) IsOpen = true;
        dpsWindowWasIn = inIt;
    }
}

// Your spots' setup: at Dalamud's own size like the DPS window (nothing grows or shrinks), its dropdowns the same thin
// violet bars; as big as what's open in it.
internal sealed class DpsConfigWindow : Window {
    public override void PreDraw() => ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
    public override void PostDraw() => ImGui.PopStyleColor();
    private readonly DpsSpotPage spots;
    private readonly ActorSettings actorSettings;
    private readonly DpsProfiles profiles;
    private readonly HolePresets presets;
    private readonly HoleSeeThrough seeThrough;
    private readonly TestToy testToy;
    private readonly Action save;

    internal DpsConfigWindow(DpsSpotPage spots, ActorSettings actorSettings, DpsProfiles profiles, HolePresets presets,
        HoleSeeThrough seeThrough, TestToy testToy, Action save)
        : base("Configure Holes###GrabbySlappyDpsConfig", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) {
        this.spots = spots;
        this.actorSettings = actorSettings;
        this.profiles = profiles;
        this.presets = presets;
        this.seeThrough = seeThrough;
        this.testToy = testToy;
        this.save = save;
        Size = new Vector2(420, 120);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(320, 60), MaximumSize = new Vector2(4000, 4000) };
    }

    public override void OnOpen() => spots.CollapseSpots();

    // (the see-through's only while this window's up)
    public override void OnClose() => seeThrough.Off();

    public override void Draw() {
        var was = SetZoom(1f);
        var size = ImGui.GetWindowSize();
        var global = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        // (its width's yours - its height follows what's open, up to most of the screen; past that it scrolls)
        var cap = MathF.Min(780 * global, ImGui.GetMainViewport().Size.Y * 0.85f);
        var want = 0f;
        Look.DpsHeaderStyle(true);
        ImGui.PushItemWidth(MathF.Min(200 * global, ImGui.GetContentRegionAvail().X - 130 * global));
        try {
            if(ImGui.BeginChild("##spotsscroll", new Vector2(0, MathF.Max(ImGui.GetContentRegionAvail().Y, 20 * global)), false)) {
                // (GPose: whose spots - yours or an actor's own, GPose only; presets of them loaded and saved either way)
                actorSettings.FollowGposeTarget();
                // (one row: how see-through the character whose spots these are is drawn - on the right, the test toy, as
                // the DPS window's)
                {
                    var pillHeight = ImGui.GetFrameHeight();
                    var toyLabel = "Test Toy";
                    var toySize = new Vector2(ImGui.CalcTextSize(toyLabel).X + 36 * global, pillHeight);
                    var rowAt = ImGui.GetCursorScreenPos();
                    var full = ImGui.GetContentRegionAvail().X;
                    ImGui.TextUnformatted("See-through");
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(MathF.Max(60 * global, full - ImGui.GetCursorPosX() - toySize.X - 12 * global));
                    var percent = seeThrough.Percent;
                    if(ImGui.SliderFloat("##holeseethrough", ref percent, 0f, 85f, "%.0f%%")) seeThrough.Set(percent);
                    if(ImGui.IsItemHovered()) PluginTip.Text("Your character drawn see-through to place the spots - on your screen only, while this window's open");
                    if(!SelfLalafell || Client.IsGPosing) {   // (as the presets: no DPS for a Lalafell outside GPose)
                        ImGui.SetCursorScreenPos(new Vector2(rowAt.X + full - toySize.X, rowAt.Y));
                        var toyOn = testToy.On;
                        if(Look.ToyButton("holetoy", toyLabel, toySize, toyOn)) testToy.Toggle();
                        if(ImGui.IsItemHovered()) PluginTip.Text(toyOn ? "Put the test toy away" : "A pink toy of your own, on your screen only, going in and out by itself - you react to it as to a pair's");
                    }
                    ImGui.SetCursorScreenPos(new Vector2(rowAt.X, rowAt.Y + pillHeight + ImGui.GetStyle().ItemSpacing.Y));
                }
                seeThrough.On();
                actorSettings.FollowGposeTarget();   // (GPose: another actor targeted - its settings shown)
                profiles.DrawGposeProfilePicker(global);
                // (the test toy out: its settings the same dropdown as the DPS window's - the same settings, both at once)
                if(testToy.On && (!SelfLalafell || Client.IsGPosing) && Look.DpsHazardHeader("Test Toy###holetoysettings")) {
                    ImGui.Indent();
                    if(spots.DpsToySettings(actorSettings.Yours())) save();   // (as the DPS window: yours)
                    ImGui.Unindent();
                }
                if(!SelfLalafell || Client.IsGPosing) { presets.Draw(global); ImGui.Spacing(); }
                if(profiles.DrawDpsSettingsFor(spots.DpsConfig)) save();
                want = ImGui.GetCursorPosY();
            }
            ImGui.EndChild();
        } finally {
            ImGui.PopItemWidth();
            Look.DpsHeaderStyle(false);
            SetZoom(was);
        }
        var fit = MathF.Min(MathF.Ceiling(ImGui.GetCursorStartPos().Y + want + ImGui.GetStyle().WindowPadding.Y), cap);
        if(MathF.Abs(fit - size.Y) > 0.5f) ImGui.SetWindowSize(new Vector2(size.X, fit));
    }
}

// Configure Holes' see-through: the character whose spots are being set (you - in GPose, the actor picked) drawn faded,
// only here (the game's own fade of the model: nothing sent) and only while the window's open
internal sealed class HoleSeeThrough(ActorSettings actorSettings) {
    private float holeSeeThrough = 0.7f;   // (how solid: 1 not faded at all - 30% see-through to start with)
    private nint holeSeeThroughOn;        // (who's faded now - 0: no one)

    internal float Percent => (1f - holeSeeThrough) * 100f;
    internal void Set(float percent) => holeSeeThrough = 1f - Math.Clamp(percent, 0f, 85f) / 100f;

    /// <summary>(Configure Holes, every frame it's drawn) the one whose spots these are faded as the slider says - whoever
    /// was before, solid again.</summary>
    internal unsafe void On() {
        var who = actorSettings.SceneMode && actorSettings.EditedActor != 0 ? actorSettings.EditedActor : SelfActor()?.Address ?? 0;
        if(holeSeeThroughOn != 0 && holeSeeThroughOn != who) Off();
        if(who == 0 || !ObjectAlive(who)) return;
        if(holeSeeThrough >= 0.999f) { if(holeSeeThroughOn == who) Off(); return; }
        // (the character's own fade - the game draws its model from it every frame, so the model's own was put straight back)
        var chara = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who;
        if(MathF.Abs(chara->Alpha - holeSeeThrough) > 0.005f) chara->Alpha = holeSeeThrough;
        holeSeeThroughOn = who;
    }

    /// <summary>The see-through let go: whoever it faded, solid again (the window closed, or someone else picked).</summary>
    internal unsafe void Off() {
        var who = holeSeeThroughOn;
        holeSeeThroughOn = 0;
        if(who == 0 || !ObjectAlive(who)) return;
        ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who)->Alpha = 1f;
    }
}
