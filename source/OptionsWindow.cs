using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using static GrabbySlappy.GposeActions;
using static GrabbySlappy.Look;

namespace GrabbySlappy;

/// <summary>One hand's strokes in a hand DPS (HandDps.cs).</summary>
public sealed class HandStroke {
    public float Speed = 80f;     // strokes a minute
    public float Amount = 0.6f;   // how much of the shaft each goes along (0.1 - 1)
    public int From;              // where round it: 0 the side (where the arm comes from), 1 the top, 2 underneath
    public float Left, Up;        // moved off the shaft: left / right, up / down of it (metres)
    public float FingerLeft, FingerHigh, FingerForward;   // fingering, moved off her pussy: toward her left / right, up / down her, her front / her back (metres, 5 cm at most)
    public float Thick;           // the shaft taken as this much thicker for the grip (metres, on its radius)
    public int Thumb;             // the thumb toward: 0 the tip, 1 the base
    public int Motion;                // on a penis: 0 by itself (tapped if it's the flaccid one), 1 always stroked, 2 always tapped
    public float PatSpeed = 60f;      // a flaccid penis: pats a minute
    public float PatStrength = 0.5f;  // ...how hard (0.1 - 1)
    public float PatTurn, PatTilt, PatRoll;    // ...the hand turned round them (from their left / right), tilted, rolled (degrees)
    public float PatLeft, PatUp, PatForward;   // ...the hand moved: toward their left / up / out in front (metres)
    public float ElbowStroke, ElbowFinger, ElbowPat;   // the elbow swung round the arm's line - stroking, fingering, tapping (degrees; HandDpsEdit.cs)
}

/// <summary>What a piece of clothing turns into when it's taken off (nothing, unless picked) - and its dyes.</summary>
public sealed class UndressPiece {
    public uint Item;        // (the game's item; 0: nothing)
    public byte Dye1, Dye2;  // (the game's dyes; 0: none)
}

internal static class SoundOptions {
    internal static bool Sound(Settings config) {
        var changed = false;
        ImGui.Spacing();
        changed |= UiToggle("Leash/Chain sounds##snd", ref config.SoundLeash);
        ImGui.Indent();
        ImGui.BeginDisabled(!config.SoundLeash);
        changed |= UiToggle("Chain clinking while it moves##snd", ref config.SoundChainMoving);
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("The soft clink of a chain leash while it swings - walking, dancing.\nOff: only its clicks, pops and rattles, and the yank when it goes tight.");
        ImGui.SetNextItemWidth(220 * Scale);
        var leashPercent = (int)MathF.Round(config.SoundLeashVolume * 100);
        if(ImGui.SliderInt("Leash volume##snd", ref leashPercent, 0, 200, "%d%%")) { config.SoundLeashVolume = leashPercent / 100f; changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("How loud the leash's sounds are - on top of the Volume below.");
        ImGui.EndDisabled();
        ImGui.Unindent();
        changed |= UiToggle("Slap sounds##snd", ref config.SoundSlaps);
        changed |= UiToggle("Kiss sounds##snd", ref config.SoundKiss);
        changed |= UiToggle("DPS (18+) sounds##snd", ref config.SoundDps);
        if(ImGui.IsItemHovered()) PluginTip.Text("Moans, impacts, sucks and gags.");
        ImGui.Indent();
        ImGui.BeginDisabled(!config.SoundDps);
        changed |= UiToggle("Other people's DPS sounds##snd", ref config.SoundDpsOthers);
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("The DPS sounds of other pairs' DPS near you - ones you're not part of.\nOff: only the scene you're in is heard - you, the ones in a DPS with you, and the ones in a DPS with them.");
        ImGui.EndDisabled();
        ImGui.Unindent();
        ImGui.Spacing();
        ImGui.SetNextItemWidth(220 * Scale);
        var percent = (int)MathF.Round(config.SoundVolume * 100);
        if(ImGui.SliderInt("Volume##snd", ref percent, 0, 200, "%d%%")) { config.SoundVolume = percent / 100f; changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Text("On top of the game's own sound effects volume.");
        ImGui.SetNextItemWidth(220 * Scale);
        var meters = (int)MathF.Round(config.SoundDistance);
        if(ImGui.SliderInt("Distance (Away from camera)##snd", ref meters, 5, 35, "%d m")) { config.SoundDistance = meters; changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Text("How far from your camera sounds can still be heard - they fade with distance and are silent beyond this.");
        ImGui.TextDisabled("Tabbed out: muted when the game mutes its own sound (System Configuration, Sound).");
        return changed;
    }
}

// The options window (the cog in the main window's title bar): Undress and Sound.
//   Undress - laid out as Glamourer's equipment list (dyes, item, slot): what each slot becomes once it's "off" - nothing,
//     unless something's picked, with its dyes; and each accessory can go with a piece: off (or swapped) when that piece is.
//     All of it is about YOUR character: it's your own game that takes your clothes off (Undress.cs).
public sealed partial class Plugin {
    /// <summary>The DPS window's Facial expressions section.</summary>
    internal bool DrawFaces(Settings config) {
        var changed = UiToggle("Reactive faces##faceson", ref config.FacesOn);
        ImGui.SameLine(130 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        if(!config.FacesOn) ImGui.BeginDisabled();
        var percent = Math.Clamp(config.FaceStrength, 0f, 1.5f) * 100f;
        if(ImGui.SliderFloat("##facestrength", ref percent, 0f, 150f, "%.0f%%")) { config.FaceStrength = Math.Clamp(percent / 100f, 0f, 1.5f); changed = true; }
        changed |= ResetIcon(config, nameof(Settings.FacesOn), nameof(Settings.FaceStrength));
        ImGui.AlignTextToFramePadding();
        changed |= DrawFaceRole(config, "Giver", ref config.FaceGiverStyle, ref config.FaceGiverTongue, nameof(Settings.FaceGiverStyle), nameof(Settings.FaceGiverTongue));
        changed |= DrawFaceRole(config, "Receiver", ref config.FaceStyle, ref config.FaceTongue, nameof(Settings.FaceStyle), nameof(Settings.FaceTongue));
        ImGui.SetCursorPosX(90 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        changed |= ImGui.SliderFloat("Tongue up / down##facetonguelift", ref config.FaceTongueLift, -TongueLiftMost, TongueLiftMost, "%+.0f\u00b0");
        changed |= ResetIcon(config, nameof(Settings.FaceTongueLift));
        ImGui.SetCursorPosX(90 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        changed |= ImGui.SliderFloat("Tongue left / right##facetongueside", ref config.FaceTongueSide, -TongueLiftMost, TongueLiftMost, "%+.0f\u00b0");
        changed |= ResetIcon(config, nameof(Settings.FaceTongueSide));
        ImGui.SetCursorPosX(90 * UiScale);
        changed |= UiToggle("Drool##reactive", ref config.FaceDrool);
        changed |= ResetIcon(config, nameof(Settings.FaceDrool));
        if(config.FaceDrool && config.FacesOn) {
            drool.Shown();
            ImGui.SetCursorPosX(90 * UiScale);
            changed |= DrawDroolPick(config, false);
            ImGui.SameLine();
            changed |= DrawDroolPick(config, true);
        }
        if(!config.FacesOn) ImGui.EndDisabled();
        return changed;
    }

    private bool DrawDroolPick(Settings config, bool tongue) {
        var yours = fluidPick.FluidYours(config);
        var who = fluidPick.FluidPickWho(yours);
        var active = drool.PickingSpot(who, tongue);
        var label = tongue ? "Pick tongue" : "Pick lip";
        ImGui.PushID(label);
        ImGui.BeginDisabled(who == 0 || !config.Enabled || LalaGuard(who));
        if(Look.ToolButton(active ? "Cancel" : label,active ? Dalamud.Interface.FontAwesomeIcon.Times : Dalamud.Interface.FontAwesomeIcon.Crosshairs,
            ImGui.GetFontSize()*8.5f,Look.PanelAccent,active:active)) {
            if(active) drool.StopPicking(); else drool.PickSpot(who, tongue, yours);
        }
        if(ImGui.IsItemHovered()) PluginTip.Show(label,"The point follows the skin as it moves.",(active ? "Cancel picking" : "Choose a point","LMB"));
        var reset = ResetIcon(config, tongue ? nameof(Settings.FaceTongueRest) : nameof(Settings.FaceLipRest));
        if(reset) drool.StopPicking();
        ImGui.EndDisabled();
        ImGui.PopID();
        return reset;
    }

    private bool DrawFaceRole(Settings config, string label, ref int id, ref bool tongue, string styleKey, string tongueKey) {
        var changed = false;
        ImGui.PushID(styleKey);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        ImGui.SameLine(90 * UiScale);
        ImGui.SetNextItemWidth(200 * UiScale);
        var current = ReactiveStyle(id);
        if(ImGui.BeginCombo("##style", current?.Name ?? "Automatic")) {
            for(var i = 0; i < ExprStyleNames.Length; i++) {
                var choice = i == 0 ? 0 : ExprStyles[i - 1].Id;
                var selected = (current?.Id ?? 0) == choice;
                if(ImGui.Selectable(ExprStyleNames[i], selected)) {
                    PickFaceStyle(choice, ref id, ref tongue);
                    changed = true;
                }
                if(selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        changed |= ResetIcon(config, styleKey);
        ImGui.SetCursorPosX(90 * UiScale);
        changed |= UiToggle("Tongue##reactive", ref tongue);
        changed |= ResetIcon(config, tongueKey);
        ImGui.PopID();
        return changed;
    }

    // (Glamourer's slots: ears 9, neck 10, wrists 11, right ring 12, left ring 14)
    private static readonly (int Slot, string Name)[] UndressExtras = { (9, "Earrings"), (10, "Necklace"), (11, "Bracelets"), (12, "Right ring"), (14, "Left ring"), (UndressFacewear, "Facewear") };
    private const int UndressFacewear = 100;   // (not one of Glamourer's equipment slots: its "bonus item" - glasses and the like; no dyes)
    // (every row, named and ordered as Glamourer's own equipment list)
    private static readonly (int Slot, string Name)[] UndressRows = {
        (3, "Head"), (4, "Body"), (5, "Hands"), (7, "Legs"), (8, "Feet"), (9, "Ears"), (10, "Neck"), (11, "Wrists"), (12, "Right Ring"), (14, "Left Ring"), (UndressFacewear, "Facewear"),
    };
    private static readonly (int Slot, string Name)[] UndressPieceNames = { (3, "Head"), (4, "Body"), (5, "Hands"), (7, "Legs"), (8, "Feet") };

    internal static int GoesWith(Dictionary<int, int> with, int slot) =>
        with.TryGetValue(slot, out var picked) ? picked : UndressSlotKnown(slot) ? slot : 0;

    private Dictionary<int, List<(uint Id, string Name)>>? wearables;     // per slot, by name
    private Dictionary<uint, string>? wearableNames;
    private List<(byte Id, string Name, Vector4 Colour)>? dyes;

    private const string UndressSmallclothes = "Smallclothes (NPC)";
    internal static uint UndressSmallclothesId(int slot) => uint.MaxValue - 256u - (uint)slot;   // (as Glamourer numbers it)

    /// <summary>The game's clothes per slot and its dyes, read once.</summary>
    private void LoadWearables() {
        if(wearables != null) return;
        var bySlot = new Dictionary<int, List<(uint, string)>>();
        foreach(var (slot, _) in UndressRows) bySlot[slot] = new List<(uint, string)>();
        var names = new Dictionary<uint, string>();
        var dyeList = new List<(byte, string, Vector4)>();
        try {
            foreach(var item in Data.GetExcelSheet<Lumina.Excel.Sheets.Item>()) {
                if(item.RowId == 0 || item.EquipSlotCategory.ValueNullable is not { } category) continue;
                var name = item.Name.ExtractText();
                if(name.Length == 0) continue;
                void Add(int slot) { bySlot[slot].Add((item.RowId, name)); names[item.RowId] = name; }
                if(category.Head == 1) Add(3);
                else if(category.Body == 1) Add(4);
                else if(category.Gloves == 1) Add(5);
                else if(category.Legs == 1) Add(7);
                else if(category.Feet == 1) Add(8);
                else if(category.Ears == 1) Add(9);
                else if(category.Neck == 1) Add(10);
                else if(category.Wrists == 1) Add(11);
                else if(category.FingerR == 1 || category.FingerL == 1) { Add(12); Add(14); }
            }
            // (facewear: its own sheet - kept apart from the items' ids)
            foreach(var glasses in Data.GetExcelSheet<Lumina.Excel.Sheets.Glasses>()) {
                if(glasses.RowId == 0) continue;
                var name = glasses.Name.ExtractText();
                if(name.Length > 0) bySlot[UndressFacewear].Add((glasses.RowId, name));
            }
            foreach(var list in bySlot.Values) list.Sort((a, b) => string.Compare(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase));
            // (Glamourer's own "Smallclothes (NPC)" - not an item in the game's list: its made-up id for each slot, first in the list)
            foreach(var slot in new[] { 3, 4, 5, 7, 8 }) {
                var smallclothes = UndressSmallclothesId(slot);
                bySlot[slot].Insert(0, (smallclothes, UndressSmallclothes));
                names[smallclothes] = UndressSmallclothes;
            }
            foreach(var stain in Data.GetExcelSheet<Lumina.Excel.Sheets.Stain>()) {
                if(stain.RowId == 0 || stain.RowId > byte.MaxValue) continue;
                var name = stain.Name.ExtractText();
                if(name.Length == 0) continue;
                var c = stain.Color;
                dyeList.Add(((byte)stain.RowId, name, new Vector4(((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, (c & 0xFF) / 255f, 1f)));
            }
        } catch(Exception ex) {
            Log.Warning($"[undress] the game's clothes couldn't be read: {ex}");
        }
        wearables = bySlot;
        wearableNames = names;
        dyes = dyeList;
    }

    internal sealed partial class OptionsWindow : Window {
        public override void PreDraw() => ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
        public override void PostDraw() => ImGui.PopStyleColor();
        private readonly Plugin plugin;
        private readonly CumGroup cumGroup;
        private readonly Jets jets;
        private readonly FluidPick fluidPick;
        private readonly Drips drips;
        private readonly KeptFluid keptFluid;
        private string itemFind = string.Empty, dyeFind = string.Empty;
        private const int MostShown = 250;

        public OptionsWindow(Plugin plugin, CumGroup cumGroup, Jets jets, FluidPick fluidPick, Drips drips, KeptFluid keptFluid)
            : base("Slappy & Grabby - Settings###GrabbySlappyOptions") {
            this.plugin = plugin;
            this.cumGroup = cumGroup;
            this.jets = jets;
            this.fluidPick = fluidPick;
            this.drips = drips;
            this.keptFluid = keptFluid;
            Size = new Vector2(1040, 620);
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(360, 240), MaximumSize = new Vector2(4000, 4000) };
            Flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        }

        private static float Scale => UiScale;
        private bool collapseSpots = true;
        internal void CollapseSpots() => collapseSpots = true;
        public override void OnOpen() {
            told = SupportSettings.Of(plugin.mainConfig);
            collapseSpots = true;
            search = indexed = string.Empty;
            resetPage = null;
            drawer = modified = false;
            pendingReset = null;
            detailChanges.Clear();
            scrollTop = true;
        }

        public void ShowKeys() { IsOpen = true; Navigate(Page.Keybinds); }

        // (GPose: who's picked as the giver / the receiver, and the spot)
        private nint poseGiver, poseReceiver;
        private int poseAction;

        // ---------------------------------------------------------------- stats

        private int statsResetStep;   // (the reset: 0 not asked, 1 asked once, 2 asked twice)

        private bool showAdultStats;
        private void OpenStats() {
            plugin.requestedStatsTab = showAdultStats;
            plugin.statsWindow.IsOpen = true;
        }
        private readonly (int Value, string? Text)[] statNumbers = new (int, string?)[12 + TitleStats.Length];   // (the Honorific page's after the statistics')

        private string StatNumber(int slot, int value) {
            ref var entry = ref statNumbers[slot];
            if(entry.Text == null || entry.Value != value) entry = (value,value.ToString("N0"));
            return entry.Text;
        }

        private void Stats(Settings c) {
            var width = ImGui.GetContentRegionAvail().X;
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var half = (width-gap)/2;
            if(ToolButton("SFW",FontAwesomeIcon.HandHoldingHeart,half,PageColour(Page.Walking),active: !showAdultStats)) showAdultStats = false;
            ImGui.SameLine();
            if(ToolButton("NSFW",FontAwesomeIcon.Fire,half,PageColour(Page.DPS),active: showAdultStats)) showAdultStats = true;

            var rows = showAdultStats ? StatsWindow.nsfw : StatsWindow.sfw;
            var draw = ImGui.GetWindowDrawList();
            var labelWidth = 0f;
            var numberWidth = 0f;
            for(var i=0; i<rows.Length; i++) {
                var row = rows[i];
                labelWidth = MathF.Max(labelWidth,ImGui.CalcTextSize(row.What).X + 2.6f*Em);
                Measure(StatNumber(2*i,row.Given(c)),row.GivenLabel);
                var taken = row.Taken(c);
                if(taken >= 0) Measure(StatNumber(2*i+1,taken),row.TakenLabel);
            }
            void Measure(string value, string caption) {
                numberWidth = MathF.Max(numberWidth,MathF.Max(ImGui.CalcTextSize(value).X,ImGui.CalcTextSize(caption).X)+Em);
            }
            var stacked = width < labelWidth + 2*numberWidth;
            var size = new Vector2(width,(stacked ? 4.3f : 3.0f)*Em);
            for(var i=0; i<rows.Length; i++) {
                var row = rows[i];
                var top = ImGui.GetCursorScreenPos();
                ImGui.Dummy(size);
                if(!ImGui.IsItemVisible()) continue;
                draw.AddRectFilled(top,top+size,ImGui.GetColorU32(Theme(ImGuiCol.FrameBg) with { W = 0.32f }),0.35f*Em);
                var y = stacked ? 0.9f*Em : size.Y/2;
                Look.IconText(draw,top+new Vector2(Em,y),row.Icon,row.Colour,1f);
                draw.AddText(top+new Vector2(2*Em,y-Em/2),ImGui.GetColorU32(TextColour),row.What);
                var start = stacked ? 0 : labelWidth;
                var cell = (width-start)/2;
                var taken = row.Taken(c) >= 0;
                Number(start + cell*(taken ? 0.5f : 1),statNumbers[2*i].Text!,row.GivenLabel);
                if(taken) Number(start + cell*1.5f,statNumbers[2*i+1].Text!,row.TakenLabel);

                void Number(float x,string text,string label) {
                    var baseline = size.Y-2.4f*Em;
                    draw.AddText(top+new Vector2(x-ImGui.CalcTextSize(text).X/2,baseline),ImGui.GetColorU32(TextColour),text);
                    draw.AddText(top+new Vector2(x-ImGui.CalcTextSize(label).X/2,baseline+1.12f*Em),ImGui.GetColorU32(Secondary),label);
                }
            }

            ImGui.Spacing();
            ImGui.Separator();
            if(statsResetStep == 0) {
                if(ToolButton("Reset stats",FontAwesomeIcon.Redo,width,Look.Coral)) statsResetStep = 1;
            } else {
                ImGui.TextWrapped(statsResetStep == 1 ? "Reset both SFW and NSFW counts to zero?" : "This permanently clears all counts. Continue?");
                if(ConfirmReset(statsResetStep == 1 ? "Yes, reset" : "Reset all",out var cancel)) {
                    if(statsResetStep == 1) statsResetStep = 2;
                    else { plugin.ResetStats(); statsResetStep = 0; Say("[Slappy & Grabby] stats reset."); }
                }
                if(cancel) statsResetStep = 0;
            }
        }

        // ---------------------------------------------------------------- consent

        private static readonly string[] ConsentModes = { "Dalamud Toast", "Centered Window" };
        private static readonly string[] ConsentSounds = { "None", "Sound 1", "Sound 2", "Sound 3", "Sound 4", "Sound 5", "Sound 6", "Sound 7", "Sound 8",
                                                           "Sound 9", "Sound 10", "Sound 11", "Sound 12", "Sound 13", "Sound 14", "Sound 15", "Sound 16" };


        // ---------------------------------------------------------------- DPS (the dynamic penetration system)

        // (the order they're listed in)
        private static readonly int[] DpsOrder = { 0, 2, 1 };
        private static readonly int[] DpsGoOrder = { 0, 2, 1, DpsTits, DpsLeftHand, DpsRightHand };
        private static readonly string[] SpotNames = { "Pussy", "Anus", "Oral", "L Hand", "R Hand", "Breasts" };

        internal bool Dps(Settings config) {
            var changed = false;
            ImGui.Spacing();
            if(SelfLalafell) {
                // (none of it for a Lalafell: nothing to set up, nothing shown)
                plugin.dpsPick.Cancel();
                plugin.testToy.Drop();
                ImGui.TextDisabled("The dynamic penetration system isn't available to Lalafell.");
                return false;
            }
            var available = ImGui.GetContentRegionAvail().X;
            var gap = ImGui.GetStyle().ItemSpacing.X;
            if(!Client.IsGPosing) {
                GroupHeading("With your target", Page.DPS);
                var lead = 3.2f * Em;
                var columns = available - lead >= 6 * (4.8f * Em + gap) ? 6 : 3;
                var cell = (available - lead - (columns - 1) * gap) / columns;
                var row = ImGui.GetFrameHeight();
                var left = ImGui.GetCursorPosX();
                for(var role = 0; role < 2; role++) {
                    ImGui.PushID(role);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextColored(PageColour(Page.DPS),role == 0 ? "Top" : "Bot");
                    if(ImGui.IsItemHovered()) PluginTip.Text(role == 0 ? "You give. Your target receives." : "Your target gives. You receive.");
                    for(var n = 0; n < DpsGoOrder.Length; n++) {
                        if(n == 0 || n % columns != 0) ImGui.SameLine();
                        ImGui.SetCursorPosX(left + lead + (n % columns) * (cell + gap));
                        var i = DpsGoOrder[n];
                        if(ImGui.Button(SpotNames[i],new Vector2(cell,row))) plugin.dpsCommands.DpsCommand(i,role == 1);
                    }
                    ImGui.PopID();
                }
                ImGui.TextWrapped("Select a pair first. They receive a request unless they already allow DPS.");
                var stopWidth = 6 * Em;
                var groupWidth = available - gap - stopWidth;
                if(ToolButton("Stop",FontAwesomeIcon.Stop,stopWidth,Look.Coral)) plugin.dpsCommands.DpsStopAll();
                if(ImGui.IsItemHovered()) PluginTip.Text("End all your DPS interactions. You can also use /slappy stop.");
                ImGui.SameLine();
                if(ToolButton("Group with target",FontAwesomeIcon.Users,groupWidth,PageColour(Page.DPS))) cumGroup.Toggle();
                if(ImGui.IsItemHovered()) PluginTip.Text("Toggle your target in the climax group. No active DPS is required.");
                if(cumGroup.Added > 0) {
                    if(ToolButton("Clear group",FontAwesomeIcon.Times,12*Em,Secondary)) cumGroup.Clear();
                    ImGui.SameLine();
                    ImGui.TextDisabled($"{cumGroup.Added} added");
                }
            }
            GroupHeading("Presets", Page.DPS);
            changed |= plugin.dpsPresets.Draw(Scale, (available - gap - PresetSaveWidth) / Scale);
            DpsPose();
            return changed;
        }

        /// <summary>The DPS settings' dropdowns: the hands, sounds, jiggle, bulge, the mouth, the spots, faces, moans, knot,
        /// dangling - each lit while what it's about is going on.</summary>
        internal bool DpsSections(Settings config) {
            var changed = false;
            // (your hands' strokes - each its own dropdown, green while that hand's going)
            changed |= plugin.handDpsEdit.HandDpsSettings(config, Scale);
            if(dpsResetDone) { dpsResetDone = false; changed = true; }
            // (lit while they're in use: something in your pussy or butthole - or yours in someone's)
            var takingLow = TakingIn(0) || TakingIn(1);
            var givingLow = plugin.dps.GivingIn(0) || plugin.dps.GivingIn(1);
            var givingHand = plugin.dps.GivingIn(DpsLeftHand) || plugin.dps.GivingIn(DpsRightHand);
            var titsBusy = plugin.dps.GivingIn(DpsTits);   // (yours between someone's breasts)   // (yours in a hand - someone's, or your own)
            // (what's going on with you now - which sounds are in use: their names lit)
            var handNow = givingHand || TakingIn(DpsLeftHand) || TakingIn(DpsRightHand);
            var titsNow = titsBusy || TakingIn(DpsTits);
            var mouthNow = TakingIn(2) || plugin.dps.GivingIn(2) || plugin.oral.LickingNow();
            var anyNow = takingLow || givingLow || handNow || titsNow || mouthNow;
            if(DpsSection(config, 17, "Sounds###dpssounds", anyNow || plugin.climaxes.ClimaxOn || plugin.sequence.SequenceOn, isNew: true)) {
                ImGui.Indent();
                changed |= DpsSoundsBody(config);
                ImGui.Unindent();
            }
            if(DpsSection(config, 3, "Jiggle###dpsjiggle", takingLow || givingLow)) {
                ImGui.Indent();
                JiggleSettings(config);
                var styles = JigglePartStyles(config);
                // (every part's style at once - each can still be changed on its own, on its row)
                var same = styles[0] == styles[1] && styles[1] == styles[2];   // (the belly's in Bulge)
                // (the word over the sliders, the dropdown over the parts' own dropdowns)
                ImGui.SetCursorPosX(110 * Scale);
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("Style");
                ImGui.SameLine(110 * Scale + 160 * Scale + 4 * Scale);
                ImGui.SetNextItemWidth(90 * Scale);
                if(ImGui.BeginCombo("##jigglestyleall", same ? JiggleStyleNames[styles[0]] : "Mixed")) {
                    for(var n = 0; n < JiggleStyleNames.Length; n++)
                        if(ImGui.Selectable(JiggleStyleNames[n], same && styles[0] == n)) { for(var j = 0; j < 3; j++) styles[j] = n; changed = true; }
                    ImGui.EndCombo();
                }
                changed |= ResetIcon(config, $"{nameof(Settings.JigglePartStyle)}[0]", $"{nameof(Settings.JigglePartStyle)}[1]", $"{nameof(Settings.JigglePartStyle)}[2]");
                for(var j = 0; j < 3; j++) {
                    changed |= UiToggle($"{JiggleNames[j]}##jiggle{j}", ref config.JiggleOn![j]);
                    ImGui.SameLine(110 * Scale);
                    ImGui.SetNextItemWidth(160 * Scale);
                    var percent = config.JiggleStrength![j] * 100f;
                    if(ImGui.SliderFloat($"##jigglestrength{j}", ref percent, 0f, JiggleMostOf(j) * 100f, "%.0f%%")) { config.JiggleStrength[j] = Math.Clamp(percent / 100f, 0f, JiggleMostOf(j)); changed = true; }
                    // (how this part jiggles)
                    ImGui.SameLine(0, 4 * Scale);
                    ImGui.SetNextItemWidth(90 * Scale);
                    var style = styles[j];
                    if(ImGui.Combo($"##jigglestyle{j}", ref style, JiggleStyleNames, JiggleStyleNames.Length)) { styles[j] = style; changed = true; }
                    changed |= ResetIcon(config, $"{nameof(Settings.JiggleOn)}[{j}]", $"{nameof(Settings.JiggleStrength)}[{j}]", $"{nameof(Settings.JigglePartStyle)}[{j}]");
                }
                changed |= UiToggle("Body##react", ref config.ReactOn);
                ImGui.SameLine(110 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var reactPercent = config.ReactStrength * 100f;
                if(ImGui.SliderFloat("##reactstrength", ref reactPercent, 0f, 300f, "%.0f%%")) { config.ReactStrength = Math.Clamp(reactPercent / 100f, 0f, 3f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.ReactOn), nameof(Settings.ReactStrength));
                ImGui.Unindent();
            }
            if(DpsSection(config, 4, "Bulge###dpsbulge", takingLow)) {
                ImGui.Indent();
                const int belly = 3;
                changed |= UiToggle($"{JiggleNames[belly]}##jiggle{belly}", ref config.JiggleOn![belly]);
                ImGui.SameLine(110 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var bellyPercent = config.JiggleStrength![belly] * 100f;
                if(ImGui.SliderFloat($"##jigglestrength{belly}", ref bellyPercent, 0f, JiggleMostOf(belly) * 100f, "%.0f%%")) { config.JiggleStrength[belly] = Math.Clamp(bellyPercent / 100f, 0f, JiggleMostOf(belly)); changed = true; }
                changed |= ResetIcon(config, $"{nameof(Settings.JiggleOn)}[3]", $"{nameof(Settings.JiggleStrength)}[3]");
                // (the belly: from how deep in it starts, to how deep it's all the way)
                var depthFrom = config.BellyDepthFrom * 100f;
                var depthTo = config.BellyDepthTo * 100f;
                ImGui.SetCursorPosX(110 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("##bellyfrom", ref depthFrom, 0f, BellyDeepest * 100f, "%.0f cm")) { config.BellyDepthFrom = Math.Clamp(depthFrom / 100f, 0f, BellyDeepest); if(config.BellyDepthTo < config.BellyDepthFrom + 0.01f) config.BellyDepthTo = MathF.Min(config.BellyDepthFrom + 0.01f, BellyDeepest); changed = true; }
                ImGui.SameLine(0, 4 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("Depth##bellyto", ref depthTo, 0f, BellyDeepest * 100f, "%.0f cm")) { config.BellyDepthTo = Math.Clamp(depthTo / 100f, 0f, BellyDeepest); if(config.BellyDepthFrom > config.BellyDepthTo - 0.01f) config.BellyDepthFrom = MathF.Max(config.BellyDepthTo - 0.01f, 0f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.BellyDepthFrom), nameof(Settings.BellyDepthTo));
                ImGui.Unindent();
            }
            // (the mouth's own: lit while something's in yours - not while it's on a pussy)
            var mouthBusy = TakingIn(2) && !plugin.oral.LickingNow();
            if(DpsSection(config, 5, "Blowjob###dpsblowjob", mouthBusy)) {
                ImGui.Indent();
                // (the head bobbing on it by itself: how fast, from how far in to how far)
                changed |= UiToggle("Head bobbing##oralbob", ref config.OralBob);
                if(ImGui.IsItemHovered()) PluginTip.Text("Your head bobs back and forth on it by itself - on a penis. Your setting: pairs see your head bob as you set it.");
                if(!config.OralBob) ImGui.BeginDisabled();
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var bobSpeed = Math.Clamp(config.OralBobSpeed, 10f, 120f);
                if(ImGui.SliderFloat("##oralbobspeed", ref bobSpeed, 10f, 120f, "%.0f a minute")) { config.OralBobSpeed = Math.Clamp(bobSpeed, 10f, 120f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.OralBob), nameof(Settings.OralBobSpeed));
                var bobFrom = config.OralBobFrom * 100f;
                var bobTo = config.OralBobTo * 100f;
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("##oralbobfrom", ref bobFrom, 2f, 95f, "%.0f%%")) { config.OralBobFrom = Math.Clamp(bobFrom / 100f, 0.02f, 0.93f); if(config.OralBobTo < config.OralBobFrom + 0.02f) config.OralBobTo = MathF.Min(config.OralBobFrom + 0.02f, 0.95f); changed = true; }
                ImGui.SameLine(0, 4 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("Depth##oralbobto", ref bobTo, 2f, 95f, "%.0f%%")) { config.OralBobTo = Math.Clamp(bobTo / 100f, 0.04f, 0.95f); if(config.OralBobFrom > config.OralBobTo - 0.02f) config.OralBobFrom = MathF.Max(config.OralBobTo - 0.02f, 0.02f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.OralBobFrom), nameof(Settings.OralBobTo));
                if(!config.OralBob) ImGui.EndDisabled();
                // (the mouth: the face goes with it)
                changed |= UiToggle("Mouth opens##mouthopens", ref config.MouthOpens);
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                // (how wide: 100% as the shape was made - kept as the jaw's degrees, 18 to the 100%)
                var openPercent = Math.Clamp(config.MouthJaw / 18f, 0.25f, 2f) * 100f;
                if(ImGui.SliderFloat("##mouthjaw", ref openPercent, 25f, 200f, "%.0f%%")) { config.MouthJaw = Math.Clamp(openPercent / 100f, 0.25f, 2f) * 18f; changed = true; }
                changed |= ResetIcon(config, nameof(Settings.MouthOpens), nameof(Settings.MouthJaw));
                changed |= UiToggle("Throat bulge##throaton", ref config.ThroatOn);
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var throatPercent = config.ThroatStrength * 100f;
                if(ImGui.SliderFloat("##throatstrength", ref throatPercent, 0f, 300f, "%.0f%%")) { config.ThroatStrength = Math.Clamp(throatPercent / 100f, 0f, 3f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.ThroatOn), nameof(Settings.ThroatStrength));
                // (the throat: from how deep in it starts, to how deep it's all the way - its own, not the belly's)
                var throatFrom = config.ThroatDepthFrom * 100f;
                var throatTo = config.ThroatDepthTo * 100f;
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("##throatfrom", ref throatFrom, 0f, ThroatDeepest * 100f, "%.0f cm")) { config.ThroatDepthFrom = Math.Clamp(throatFrom / 100f, 0f, ThroatDeepest); if(config.ThroatDepthTo < config.ThroatDepthFrom + 0.01f) config.ThroatDepthTo = MathF.Min(config.ThroatDepthFrom + 0.01f, ThroatDeepest); changed = true; }
                ImGui.SameLine(0, 4 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("Depth##throatto", ref throatTo, 0f, ThroatDeepest * 100f, "%.0f cm")) { config.ThroatDepthTo = Math.Clamp(throatTo / 100f, 0f, ThroatDeepest); if(config.ThroatDepthFrom > config.ThroatDepthTo - 0.01f) config.ThroatDepthFrom = MathF.Max(config.ThroatDepthTo - 0.01f, 0f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.ThroatDepthFrom), nameof(Settings.ThroatDepthTo));
                ImGui.Unindent();
            }
            // (your mouth on a pussy: the head licks by itself - lit while it's on one)
            // (between the breasts: lit while a shaft's between yours)
            if(DpsSection(config, 16, "Titjob###dpstitjob", TakingIn(DpsTits), isNew: true)) {
                ImGui.Indent();
                ImGui.SetNextItemWidth(160 * Scale);
                var titsMove = Math.Clamp(config.TitsMove, 0f, 2f) * 100f;
                if(ImGui.SliderFloat("Breast movement##titsmove", ref titsMove, 0f, 200f, "%.0f%%")) { config.TitsMove = Math.Clamp(titsMove / 100f, 0f, 2f); changed = true; }
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.TitsMove = 0.5f; changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "How far your breasts go up and down it", ("Reset to 50%", "RMB"));
                changed |= ResetIcon(config, nameof(Settings.TitsMove));
                changed |= UiToggle("Mirror tits##titsmirror", ref config.TitsMirror);
                if(ImGui.IsItemHovered()) PluginTip.Text("One goes up as the other goes down.");
                changed |= ResetIcon(config, nameof(Settings.TitsMirror));
                changed |= UiToggle("Crouch to the shaft##titscrouch", ref config.TitsCrouch);
                if(ImGui.IsItemHovered()) PluginTip.Text("As it starts you go down so your chest is at the shaft.\nHold the crouch key and scroll to adjust.");
                changed |= ResetIcon(config, nameof(Settings.TitsCrouch));
                ImGui.SetNextItemWidth(160 * Scale);
                var titsBob = Math.Clamp(config.TitsBob, 0f, 3f) * 100f;
                if(ImGui.SliderFloat("Body bob##titsbob", ref titsBob, 0f, 300f, "%.0f%%")) { config.TitsBob = Math.Clamp(titsBob / 100f, 0f, 3f); changed = true; }
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.TitsBob = 0.25f; changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "How much your body bobs with them", ("Reset to 25%", "RMB"));
                changed |= ResetIcon(config, nameof(Settings.TitsBob));
                ImGui.SetNextItemWidth(160 * Scale);
                var titsDepth = Math.Clamp(config.TitsDepth, -0.1f, 0.04f) * 100f;
                if(ImGui.SliderFloat("Depth##titsdepth", ref titsDepth, -10f, 4f, "%.1f cm")) { config.TitsDepth = Math.Clamp(titsDepth / 100f, -0.1f, 0.04f); changed = true; }
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.TitsDepth = 0f; changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "How deep between them it sits: more, closer to your chest", ("Reset to 0", "RMB"));
                changed |= ResetIcon(config, nameof(Settings.TitsDepth));
                ImGui.Unindent();
            }
            if(DpsSection(config, 15, "Licking (pussy, rimjob)###dpslicking", plugin.oral.LickingNow(), isNew: true)) {
                ImGui.Indent();
                changed |= UiToggle("Licks##orallick", ref config.OralLick);
                if(ImGui.IsItemHovered()) PluginTip.Text("Your head licks up and down by itself on a pussy (no penis showing).");
                if(!config.OralLick) ImGui.BeginDisabled();
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var lickSpeed = Math.Clamp(config.OralLickSpeed, 10f, 150f);
                if(ImGui.SliderFloat("##orallickspeed", ref lickSpeed, 10f, 150f, "%.0f a minute")) { config.OralLickSpeed = Math.Clamp(lickSpeed, 10f, 150f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.OralLick), nameof(Settings.OralLickSpeed));
                // (each lick this long: kept in m - the lips sweep half of it, the head nodding)
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var lickLength = Math.Clamp(config.OralLickLength, 0.01f, 0.1f) * 100f;
                if(ImGui.SliderFloat("Length##orallicklength", ref lickLength, 1f, 10f, "%.0f cm")) { config.OralLickLength = Math.Clamp(lickLength / 100f, 0.01f, 0.1f); changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Text("How long each lick is. The head nods and the body rocks a little, so the lips move up and down across the clit by a quarter of this.");
                changed |= ResetIcon(config, nameof(Settings.OralLickLength));
                changed |= UiToggle("Tongue out##oraltongue", ref config.OralTongue);
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var lickPercent = Math.Clamp(config.OralLickVolume, 0f, 2f) * 100f;
                if(ImGui.SliderFloat("Lick sounds##orallickvolume", ref lickPercent, 0f, 200f, "%.0f%%")) { config.OralLickVolume = Math.Clamp(lickPercent / 100f, 0f, 2f); changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Text("How loud the licks are. Higher = louder, Lower = quieter.");
                changed |= ResetIcon(config, nameof(Settings.OralTongue), nameof(Settings.OralLickVolume));
                if(!config.OralLick) ImGui.EndDisabled();
                // (how close the mouth gets - each its own: a pussy, a rimjob; whether it licks by itself or not)
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var gapFront = Math.Clamp(config.OralLickGap, -20f, 20f);
                if(ImGui.SliderFloat("Distance, pussy##orallickgap", ref gapFront, -20f, 20f, "%.1f cm")) { config.OralLickGap = Math.Clamp(gapFront, -20f, 20f); changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Your mouth further off her pussy, or (below 0) pressed in closer", ("Reset to 0", "RMB"));
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.OralLickGap = 0f; changed = true; }
                changed |= ResetIcon(config, nameof(Settings.OralLickGap));
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var gapBehind = Math.Clamp(config.OralRimGap, -20f, 20f);
                if(ImGui.SliderFloat("Distance, anus##oralrimgap", ref gapBehind, -20f, 20f, "%.1f cm")) { config.OralRimGap = Math.Clamp(gapBehind, -20f, 20f); changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Your mouth further off their anus in a rimjob, or (below 0) pressed in closer", ("Reset to 0", "RMB"));
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.OralRimGap = 0f; changed = true; }
                changed |= ResetIcon(config, nameof(Settings.OralRimGap));
                ImGui.Unindent();
            }
            // (the butthole, the pussy: they open round it - each lit while something's in it)
            changed |= HoleHeader(config, 6, "Anus###dpsbutthole", 1, ref config.ButtholeOpens, ref config.ButtholeStrength, ref config.ButtholeGapes);
            changed |= HoleHeader(config, 7, "Pussy###dpspussy", 0, ref config.PussyOpens, ref config.PussyStrength, ref config.PussyGapes);
            if(DpsSection(config, 8, "Facial expressions###dpsfaces", takingLow || givingLow || plugin.dps.GivingIn(2) || givingHand || titsBusy, isNew: true)) {
                ImGui.Indent();
                changed |= plugin.DrawFaces(config);
                ImGui.Unindent();
            }
            if(DpsSection(config, 10, "Knot (Experimental)###dpsknot", takingLow)) {
                ImGui.Indent();
                changed |= KnotRows.DrawKnot(config);
                ImGui.Unindent();
            }
            if(DpsSection(config, 14, "Climax###dpsclimax", plugin.climaxes.ClimaxOn, isNew: true)) {
                ImGui.Indent();
                changed |= UiToggle("Enable Climax UI##climaxui", ref config.ClimaxUi);
                if(ImGui.IsItemHovered()) PluginTip.Show("Heart button", "Cum, settings, clean up and push out.", ("Adjust DPS speed", "Wheel"));
                changed |= ResetIcon(config, nameof(Settings.ClimaxUi));
                ImGui.SameLine();
                changed |= UiToggle("Hide with UI##heartuihide", ref plugin.mainConfig.HeartHideWithUi);
                if(ImGui.IsItemHovered()) PluginTip.Text("Hidden along with the game's own UI. Off: it stays up.");
                changed |= ResetIcon(plugin.mainConfig, nameof(Settings.HeartHideWithUi));
                if(!config.ClimaxUi) ImGui.BeginDisabled();
                ImGui.SetNextItemWidth(220 * Scale);
                var heartSize = (int)MathF.Round(config.HeartScale * 100f);
                if(ImGui.SliderInt("Climax UI Size##climaxui", ref heartSize, 50, 200, "%d%%")) { config.HeartScale = Math.Clamp(heartSize / 100f, 0.5f, 2f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.HeartScale));
                ImGui.SetNextItemWidth(220 * Scale);
                var heartOpacity = (int)MathF.Round(config.HeartOpacity * 100f);
                if(ImGui.SliderInt("Climax UI Opacity##climaxui", ref heartOpacity, 10, 100, "%d%%")) { config.HeartOpacity = Math.Clamp(heartOpacity / 100f, 0.1f, 1f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.HeartOpacity));
                if(!config.ClimaxUi) ImGui.EndDisabled();
                ImGui.Unindent();
            }
            if(DpsSection(config, 18, "Liquids###dpsliquids", jets.JetsBusy, isNew: true)) {
                ImGui.Indent();
                // (where the milk comes out - clicked on a nipple, the other mirrored)
                if(ImGui.Button(fluidPick.Picking == 2 ? "Picking... (Esc: cancel)##liqnipple" : "Pick nipple spot##liqnipple")) fluidPick.PickFluid(2, config);
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "The same spot applies to both sides. Defaults to the breast tips.", ("Select a nipple", "LMB"));
                if(config.MilkSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##liqnipple")) { config.MilkSpotSet = false; changed = true; } }
                ImGui.SetNextItemWidth(160 * Scale);
                var milkThick = Math.Clamp(config.MilkThickness, 0.3f, 6f) * 100f;
                if(ImGui.SliderFloat("Milk thickness##milkthick", ref milkThick, 30f, 600f, "%.0f%%")) { config.MilkThickness = Math.Clamp(milkThick / 100f, 0.3f, 6f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.MilkThickness));
                changed |= UiToggle("Drip milk during titjob##milkdrips", ref config.MilkDrips);
                if(ImGui.IsItemHovered()) PluginTip.Text("Your nipples drip milk while your breasts are round a shaft.");
                changed |= ResetIcon(config, nameof(Settings.MilkDrips));
                changed |= UiToggle("Drip milk during penetration##milkdripsdps", ref config.MilkDripsDps);
                if(ImGui.IsItemHovered()) PluginTip.Text("Half a minute into any DPS using your mouth, anus, pussy or penis, your nipples start dripping milk - till it's over.");
                changed |= ResetIcon(config, nameof(Settings.MilkDripsDps));
                changed |= UiToggle("Breast milk squirt climax##lactateclimax", ref config.LactateOnClimax);
                if(ImGui.IsItemHovered()) PluginTip.Text("Coming makes your breasts squirt milk - and the heart gets a Shoot milk button beside Cum / Squirt\n(those two on their own don't bring milk).");
                changed |= ResetIcon(config, nameof(Settings.LactateOnClimax));
                // (where squirting and the drips come out - clicked on your pussy)
                if(ImGui.Button(fluidPick.Picking == 1 ? "Picking... (Esc: cancel)##liqpussy" : "Pick pussy liquid spot##liqpussy")) fluidPick.PickFluid(1, config);
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Defaults to the vaginal opening in Configure Holes.", ("Select origin on body", "LMB"));
                if(config.SquirtSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##liqpussy")) { config.SquirtSpotSet = false; changed = true; } }
                ImGui.SetNextItemWidth(160 * Scale);
                var pussyThick = Math.Clamp(config.SquirtThickness, 0.3f, 6f) * 100f;
                if(ImGui.SliderFloat("Pussy liquid thickness##squirtthick", ref pussyThick, 30f, 600f, "%.0f%%")) { config.SquirtThickness = Math.Clamp(pussyThick / 100f, 0.3f, 6f); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.SquirtThickness));
                changed |= UiToggle("Pussy drip##pussydrips", ref config.PussyDrips);
                if(ImGui.IsItemHovered()) PluginTip.Text("Fingered for half a minute, your pussy starts dripping - till the fingers are out.");
                changed |= ResetIcon(config, nameof(Settings.PussyDrips));
                changed |= UiToggle("Pussy squirt climax##squirtclimax", ref config.SquirtOnClimax);
                if(ImGui.IsItemHovered()) PluginTip.Text("With a pussy: coming makes you squirt - a stream, or bursting round what's in it.");
                changed |= ResetIcon(config, nameof(Settings.SquirtOnClimax));
                ImGui.TextDisabled(plugin.EditingAnActor && !fluidPick.FluidYours(config) ? "This actor's - only on your screen." : "Your pairs see them within 8 m of you.");
                fluidPick.DrawFluidSpots(config);
                ImGui.Unindent();
            }
            if(DpsSection(config, 12, "Cum###dpscum", drips.DripTestBusy || plugin.climaxes.ClimaxOn || takingLow || givingLow || givingHand || plugin.dps.GivingIn(2) || titsBusy)) {   // (lit: your holes used, yours stroked or sucked - not while you stroke or suck someone)
                ImGui.Indent();
                changed |= CumSettings(config);
                ImGui.Unindent();
            }
            if(DpsSection(config, 13, "Penis###dpspenis", plugin.climaxes.ClimaxOn)) {
                ImGui.Indent();
                changed |= PenisSettings(config);
                ImGui.Unindent();
            }
            if(DpsSection(config, 11, "Dangling limbs###dpsdangle", false)) {
                ImGui.Indent();
                changed |= UiToggle("Perma Dangle##dpspermadangle", ref config.PermaDangle);
                if(ImGui.IsItemHovered()) PluginTip.Text("Your loose limbs stay on: STOP ALL and /slappy stop leave them be.");
                changed |= ResetIcon(config, nameof(Settings.PermaDangle));
                changed |= DangleWindow.DrawDangleParts(config, 110f);
                ImGui.Unindent();
            }
            if(dpsResetDone) { dpsResetDone = false; changed = true; }
            return changed;
        }

        // (the DPS window's settings as a list on the left and the one picked on the right: just that one's settings drawn,
        // no bars - and each one's "in use" kept for the list)
        internal int dpsDetail = -1;
        internal static readonly string[] DpsSectionNames = { "Hands", "", "Impact sounds", "Jiggle", "Bulge", "Blowjob", "Anus", "Pussy", "Faces", "Moans", "Knot", "Dangling limbs", "Cum", "Penis", "Climax", "Licking" };
        internal readonly bool[] dpsSectionLit = new bool[20];
        internal bool dpsResetDone;   // (a dropdown's Reset clicked: saved like any change)

        /// <summary>A dropdown inside a section - its name lit while it's in use.</summary>
        private static bool LitTreeNode(string label, bool lit) {
            if(lit) ImGui.PushStyleColor(ImGuiCol.Text, DpsSoundRows.Lit);
            var open = ImGui.TreeNode(label);
            if(lit) ImGui.PopStyleColor();
            return open;
        }

        /// <summary>One of the DPS settings' sections: its bar (lit while in use) - or, the window showing one at a time,
        /// whether it's the one picked.</summary>
        internal bool DpsSection(Settings config, int index, string label, bool lit, Vector4? litColour = null, bool isNew = false) {
            if(index is >= 0 and < 20) dpsSectionLit[index] = lit;
            if(dpsDetail >= 0) return index == dpsDetail;
            if(filterDps) {
                if((dpsResults & (1 << index)) == 0) return false;
                if(refreshDps) ImGui.SetNextItemOpen(expandDps, ImGuiCond.Always);
            }
            var colour = litColour ?? new Vector4(0.75f, 0.25f, 0.55f, 0.85f);
            if(lit) {
                ImGui.PushStyleColor(ImGuiCol.Header, colour);
                ImGui.PushStyleColor(ImGuiCol.HeaderHovered, colour * new Vector4(1.12f, 1.12f, 1.12f, 1f));
            }
            var open = ImGui.CollapsingHeader(label, ImGuiTreeNodeFlags.AllowItemOverlap);   // (Reset over its bar: clicked, not the bar)
            if(lit) ImGui.PopStyleColor(2);
            var barMin = ImGui.GetItemRectMin();
            var barMax = ImGui.GetItemRectMax();
            // (new: a yellow "NEW!" at the bar's far right)
            if(isNew) {
                const string tag = "NEW!";
                var min = ImGui.GetItemRectMin();
                var max = ImGui.GetItemRectMax();
                var size = ImGui.CalcTextSize(tag);
                ImGui.GetWindowDrawList().AddText(new Vector2(max.X - size.X - ImGui.GetStyle().FramePadding.X * 2, min.Y + (max.Y - min.Y - size.Y) / 2), 0xFF33DDFF, tag);
            }
            // (open: Reset at the bar's far right - everything in it back to as it comes)
            if(open && DpsSectionHasReset(index)) {
                var back = ImGui.GetCursorScreenPos();
                var same = DpsSectionIsDefault(index, config, plugin.MineToo);
                const string word = "Reset";
                var h = barMax.Y - barMin.Y - 4 * Scale;
                var w = ImGui.CalcTextSize(word).X + 36 * Scale;
                var right = barMax.X - (isNew ? ImGui.CalcTextSize("NEW!").X + ImGui.GetStyle().FramePadding.X * 3 : ImGui.GetStyle().FramePadding.X);
                ImGui.SetCursorScreenPos(new Vector2(right - w, barMin.Y + 2 * Scale));
                ImGui.BeginDisabled(same);
                if(Look.ActionButton($"##dpsreset{index}", Dalamud.Interface.FontAwesomeIcon.Redo, word,
                    new Vector2(w, h), false, PanelAccent, PanelSelection)) {
                    DpsSectionReset(index, config, plugin.MineToo);
                    dpsResetDone = true;
                }
                ImGui.EndDisabled();
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    PluginTip.Text(same ? "Already at defaults." : "Restore defaults for this section.");
                ImGui.SetCursorScreenPos(back);
            }
            return open;
        }

        private Vector3? cumColourEdit;   // (the colour being picked - put on once it's let go of: each new colour is a new model)

        /// <summary>The Cum dropdown: its colour, glow, how solid, how thick - and the test, dripping out of a spot.</summary>
        private bool CumSettings(Settings config) {
            var changed = false;
            changed |= UiToggle("Cum##cumon", ref plugin.mainConfig.CumOn);
            if(ImGui.IsItemHovered()) PluginTip.Text("Off: no cum shown at all - yours or anyone's. Only on your screen.");
            changed |= ResetIcon(plugin.mainConfig, nameof(Settings.CumOn));
            ImGui.BeginDisabled(!plugin.mainConfig.CumOn);
            var colour = cumColourEdit ?? config.CumColor;
            ImGui.SetNextItemWidth(220 * Scale);
            if(ImGui.ColorEdit3("Colour##cum", ref colour, ImGuiColorEditFlags.NoInputs)) cumColourEdit = colour;
            if(cumColourEdit is { } picked && !ImGui.IsItemActive() && !ImGui.IsPopupOpen("##cumpicker", ImGuiPopupFlags.AnyPopupId)) {
                config.CumColor = picked;
                cumColourEdit = null;
                changed = true;
            }
            if(ResetIcon(config, nameof(Settings.CumColor))) { cumColourEdit = null; changed = true; }
            // (ropes only, or droplets with them)
            ImGui.SetNextItemWidth(220 * Scale);
            var style = config.CumDroplets ? 1 : 0;
            if(ImGui.Combo("Style##cum", ref style, CumStyleNames, CumStyleNames.Length)) { config.CumDroplets = style == 1; changed = true; }
            changed |= ResetIcon(config, nameof(Settings.CumDroplets));
            ImGui.SetNextItemWidth(220 * Scale);
            var shape = config.CumSplats ? 1 : 0;
            if(ImGui.Combo("Shape##cum", ref shape, CumShapeNames, CumShapeNames.Length)) { config.CumSplats = shape == 1; changed = true; }
            changed |= ResetIcon(config, nameof(Settings.CumSplats));
            ImGui.SetNextItemWidth(220 * Scale);
            var thick = (int)MathF.Round(config.CumThickness * 100f);
            if(ImGui.SliderInt("Thickness##cum", ref thick, 40, 200, "%d%%")) { config.CumThickness = Math.Clamp(thick / 100f, 0.4f, 2f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How big the drops and drips are.");
            changed |= ResetIcon(config, nameof(Settings.CumThickness));
            // (each rope's thickness: somewhere between the two - on top of the thickness)
            var thin = (int)MathF.Round(config.CumRopeThickMin * 100f);
            var fat = (int)MathF.Round(config.CumRopeThickMax * 100f);
            ImGui.SetNextItemWidth(100 * Scale);
            if(ImGui.SliderInt("##cumropethin", ref thin, 30, 100, "%d%%")) { config.CumRopeThickMin = Math.Clamp(thin / 100f, 0.3f, 1f); if(config.CumRopeThickMax < config.CumRopeThickMin) config.CumRopeThickMax = config.CumRopeThickMin; changed = true; }
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("to");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100 * Scale);
            if(ImGui.SliderInt("Rope thickness##cum", ref fat, 30, 100, "%d%%")) { config.CumRopeThickMax = Math.Clamp(fat / 100f, 0.3f, 1f); if(config.CumRopeThickMin > config.CumRopeThickMax) config.CumRopeThickMin = config.CumRopeThickMax; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Each rope gets a thickness somewhere between these.");
            changed |= ResetIcon(config, nameof(Settings.CumRopeThickMin), nameof(Settings.CumRopeThickMax));
            ImGui.SetNextItemWidth(220 * Scale);
            var amountPercent = (int)MathF.Round(config.CumAmount * 100f);
            if(ImGui.SliderInt("Amount##cum", ref amountPercent, 25, 300, "%d%%")) { config.CumAmount = Math.Clamp(amountPercent / 100f, 0.25f, 3f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How much comes out.");
            changed |= ResetIcon(config, nameof(Settings.CumAmount));
            // (how far: each throb somewhere between the two)
            var near = (int)MathF.Round(config.CumDistanceMin * 100f);
            var far = (int)MathF.Round(config.CumDistanceMax * 100f);
            ImGui.SetNextItemWidth(100 * Scale);
            if(ImGui.SliderInt("##cumnear", ref near, 10, 150, "%d%%")) { config.CumDistanceMin = Math.Clamp(near / 100f, 0.1f, 1.5f); if(config.CumDistanceMax < config.CumDistanceMin) config.CumDistanceMax = config.CumDistanceMin; changed = true; }
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("to");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100 * Scale);
            if(ImGui.SliderInt("Distance##cum", ref far, 10, 150, "%d%%")) { config.CumDistanceMax = Math.Clamp(far / 100f, 0.1f, 1.5f); if(config.CumDistanceMin > config.CumDistanceMax) config.CumDistanceMin = config.CumDistanceMax; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How far the shots go.");
            changed |= ResetIcon(config, nameof(Settings.CumDistanceMin), nameof(Settings.CumDistanceMax));
            ImGui.SetNextItemWidth(220 * Scale);
            var spreadPercent = (int)MathF.Round(config.CumSpread * 100f);
            if(ImGui.SliderInt("Spread##cum", ref spreadPercent, 0, 100, "%d%%")) { config.CumSpread = Math.Clamp(spreadPercent / 100f, 0f, 1f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How scattered the shots are - each one aimed its own way, the strands snaking.");
            changed |= ResetIcon(config, nameof(Settings.CumSpread));
            if(UiToggle("Eyes react to cum inside them##cum", ref config.CumEyeClose)) changed = true;
            if(ImGui.IsItemHovered()) PluginTip.Text("Landing on or by an eye shuts that eye.");
            changed |= ResetIcon(config, nameof(Settings.CumEyeClose));
            ImGui.SameLine();
            ImGui.BeginDisabled(keptFluid.Count == 0);
            if(ImGui.Button("Clean up##cum")) keptFluid.AskCleanAll();
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            return changed;
        }

        /// <summary>The Penis dropdown - and at its bottom, the cages set up.</summary>
        private bool PenisSettings(Settings config) {
            var changed = PenisSettingsBody(config);
            if(!plugin.EditingAnActor && ImGui.TreeNode("Cage Setup##cagesetup")) {
                if(SelfActor() is { } me && plugin.cages.CageOf(me.Address) is { } cage)
                    ImGui.TextDisabled($"In a cage: {(cage.Item != 0 && plugin.wearableNames != null && plugin.wearableNames.TryGetValue(cage.Item, out var n) ? n : "set up")} - shots and drips from its hole.");
                changed |= UiToggle("Squirt in cages##cagesquirt", ref config.CageSquirt);
                if(ImGui.IsItemHovered()) PluginTip.Text("Coming in a cage: it squirts out of the cage's hole instead of cum.");
                changed |= ResetIcon(config, nameof(Settings.CageSquirt));
                if(config.CageSquirt) {
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(110 * Scale);
                    changed |= ImGui.Combo("##cagesquirtstyle", ref config.CageSquirtStyle, CageSquirtStyles, CageSquirtStyles.Length);
                }
                if(ImGui.Button("Setup cages##setupcages")) plugin.cageWindow.IsOpen = true;
                if(ImGui.IsItemHovered()) PluginTip.Text("Pick gear pieces that are chastity cages - and where each one's hole and drip point are.");
                ImGui.TreePop();
            }
            return changed;
        }

        /// <summary>The Penis dropdown: whether you shoot taking it - and the tip's opening, where the shots come from.</summary>
        private bool PenisSettingsBody(Settings config) {
            var changed = false;
            // (the four toggles: two a row)
            var column = 190 * Scale;
            if(UiToggle(plugin.EditingAnActor ? "It has a penis##ihavepenis" : "I have a penis##ihavepenis", ref config.IHavePenis)) {
                if(config.IHavePenis) config.IHavePussy = false;   // (the two: one or the other)
                changed = true;
            }
            if(ImGui.IsItemHovered()) PluginTip.Text("Always counted as having one, even if it isn't found on the body.\nOff: found on the body as usual.");
            changed |= ResetIcon(config, nameof(Settings.IHavePenis));
            ImGui.SameLine(column);
            changed |= UiToggle("Dynamic penis##penisrests", ref config.PenisRests);
            if(ImGui.IsItemHovered()) PluginTip.Text("Goes soft when left alone, hard when touched.");
            changed |= ResetIcon(config, nameof(Settings.PenisRests));
            changed |= UiToggle("Perma soft##penispermasoft", ref config.PenisPermaSoft);
            if(ImGui.IsItemHovered()) PluginTip.Text("Stays soft always - touched, used, whatever happens.");
            changed |= ResetIcon(config, nameof(Settings.PenisPermaSoft));
            ImGui.SameLine(column);
            changed |= UiToggle("Penis physics##penisphysicson", ref config.PenisPhysicsOn);
            if(ImGui.IsItemHovered()) PluginTip.Text("Swings and bounces as you move - a little when hard, more when soft.");
            changed |= ResetIcon(config, nameof(Settings.PenisPhysicsOn));
            // (which one you wear - read off your body, looked at again now: only its opening shown)
            // (an actor's settings shown: its body's, not yours)
            var theirs = plugin.EditingAnActor;
            var whose = theirs ? plugin.dpsProfiles.HoleActor : SelfActor()?.Address ?? 0;
            var mode = whose != 0 ? plugin.penisModes.PenisModeOf(whose) : PenisNone;
            if(whose != 0) RequestSkin(whose);
            ImGui.TextUnformatted(theirs
                ? mode switch { PenisErect => "It has an erect penis on.", PenisFlaccid => "It has a flaccid penis on.", _ => "No penis on it - taking it, it won't shoot." }
                : mode switch { PenisErect => "You have an erect penis on.", PenisFlaccid => "You have a flaccid penis on.", _ => "No penis on - taking it, you won't shoot." });
            if(mode == PenisNone) return changed;   // (the ticks above still saved - "I have a penis" matters most just now)
            if(mode == PenisErect) {
                changed |= UiToggle("Goes soft after cumming after##penissoftens", ref config.PenisSoftens);
                if(ImGui.IsItemHovered()) PluginTip.Text("Still stroked, it only goes half soft - and 10-20 s after that it firms up again. /slappy soft | hard | penis 0-100 to set it yourself.");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(90 * Scale);
                var cums = config.PenisSoftAfterCums;
                if(ImGui.InputInt("##penissoftcums", ref cums)) { config.PenisSoftAfterCums = Math.Clamp(cums, 1, 10); changed = true; }
                changed |= ResetIcon(config, nameof(Settings.PenisSoftens), nameof(Settings.PenisSoftAfterCums));
                ImGui.SameLine();
                ImGui.TextUnformatted(config.PenisSoftAfterCums == 1 ? "time" : "times");
                if(config.PenisRests) {
                    ImGui.SetNextItemWidth(220 * Scale);
                    changed |= ImGui.SliderFloat("Stays hard for##penisstays", ref config.PenisStaysHard, 0.5f, 30f, "%.1f minutes");
                    if(ImGui.IsItemHovered()) PluginTip.Text("Left alone this long, it starts to go soft. Touching, stroking or slapping it firms it up again.");
                    changed |= ResetIcon(config, nameof(Settings.PenisStaysHard));
                }
                if(ImGui.TreeNode("Perma Soft Penis settings##penissoftset")) {
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Toward the tummy##penisup", ref config.PenisSwingUp, 0f, 180f, "%.0f\u00b0");
                if(ImGui.IsItemHovered()) PluginTip.Text("How far toward your upper body it may go, off where it'd point hard - standing or lying.");
                changed |= ResetIcon(config, nameof(Settings.PenisSwingUp));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Toward the legs##penisdown", ref config.PenisSwingDown, 0f, 180f, "%.0f\u00b0");
                if(ImGui.IsItemHovered()) PluginTip.Text("How far down toward your legs it may go, off where it'd point hard.");
                changed |= ResetIcon(config, nameof(Settings.PenisSwingDown));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Left / right##penisside", ref config.PenisSwingSides, 0f, 180f, "%.0f\u00b0");
                if(ImGui.IsItemHovered()) PluginTip.Text("How far to your left or right it may go, off where it'd point hard.");
                changed |= ResetIcon(config, nameof(Settings.PenisSwingSides));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Offset out / in##penissoftout", ref config.PenisSoftOut, -5f, 5f, "%.2f cm");
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Soft: moves it out from your body (+) or in (-).", ("Type a number", "Ctrl + LMB"));
                changed |= ResetIcon(config, nameof(Settings.PenisSoftOut));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Offset up / down##penissoftup", ref config.PenisSoftUp, -5f, 5f, "%.2f cm");
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Soft: moves it up (+) or down (-).", ("Type a number", "Ctrl + LMB"));
                changed |= ResetIcon(config, nameof(Settings.PenisSoftUp));
                if(config == plugin.mainConfig) {   // (your own body's: not an actor's settings)
                    changed |= UiToggle("Keep Customize+ spacing (experimental)##penissofttransfer", ref config.PenisSoftTransfer);
                    if(ImGui.IsItemHovered()) PluginTip.Text("If your Customize+ profile moves the bones of your penis, it keeps that shape as it goes soft. Your pairs see it too.");
                    changed |= ResetIcon(config, nameof(Settings.PenisSoftTransfer));
                    if(config.PenisSoftTransfer) ImGui.TextWrapped(plugin.shafts.SoftSpacingSaid);
                }
                ImGui.TreePop();
                }
            }
            if(ImGui.TreeNode("Balls##ballsset")) {
            changed |= UiToggle("Ball physics##ballphysics", ref config.BallPhysics);
            if(ImGui.IsItemHovered()) PluginTip.Text("They swing as you move and droop toward the ground lying down or bent over.");
            changed |= ResetIcon(config, nameof(Settings.BallPhysics));
            if(config.BallPhysics) {
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Droop##balldroop", ref config.BallDroop, 0f, 100f, "%.0f%%");
                if(ImGui.IsItemHovered()) PluginTip.Text("How far they fall toward the ground when you lie down or bend over.");
                changed |= ResetIcon(config, nameof(Settings.BallDroop));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Droop limit##balldroopmost", ref config.BallDroopMost, 0f, 120f, "%.0f\u00b0");
                if(ImGui.IsItemHovered()) PluginTip.Text("The furthest they may go off where they'd normally hang.");
                changed |= ResetIcon(config, nameof(Settings.BallDroopMost));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Hang lower when soft##balllower", ref config.BallLower, 0f, 3f, "%.1f cm");
                changed |= ResetIcon(config, nameof(Settings.BallLower));
            }
            changed |= UiToggle("Draw in after cumming##ballsshrink", ref config.BallsShrink);
            if(ImGui.IsItemHovered()) PluginTip.Text("Back to normal after 3 minutes.");
            changed |= ResetIcon(config, nameof(Settings.BallsShrink));
            ImGui.TreePop();
            }
            if(!ImGui.TreeNode(mode == PenisFlaccid ? "Tip opening (flaccid)###penistip" : "Tip opening (erect)###penistip")) return changed;
            plugin.shaftTipPick.SettingsShown();   // (its marker: only while this is open)
            // (the very end: clicked on your model - where drips come out)
            var tipSet = mode == PenisFlaccid ? config.PenisTipSetF : config.PenisTipSet;
            // (an actor's settings shown: picked on the actor, into its own)
            if(ImGui.Button(plugin.shaftTipPick.Picking ? (theirs ? "Click the tip on the actor...##picktip" : "Click the tip on your character...##picktip") : tipSet ? "Pick the tip again##picktip" : "Pick the tip##picktip")) {
                plugin.shaftTipPick.Toggle(theirs ? plugin.dpsProfiles.HoleActor : 0);
            }
            if(ImGui.IsItemHovered()) PluginTip.Show(null, "Select the tip to set the drip origin (blue dot).", (theirs ? "Pick on actor" : "Pick on your character", "LMB"));
            ImGui.SameLine();
            if(mode == PenisFlaccid) { if(tipSet && ImGui.Button("Clear##cleartip")) { config.PenisTipSetF = false; changed = true; } }
            else if(ImGui.Button("Default##cleartip")) { config.PenisTip = Settings.DefaultPenisTip; config.PenisTipSet = true; changed = true; }
            // (a tip left as it comes, on a measured body, is where its skin ends: the sliders show it from there, and the first
            // one moved puts all of it down as it's shown - so what the slider doesn't move stays where it is)
            var shown = plugin.measuredTips.AsSet(whose, config);
            var drip = shown?.Drip ?? new Vector3(config.DripTipAlong, config.DripTipUp, config.DripTipSide);
            var cum = shown?.Cum ?? (mode == PenisFlaccid ? new Vector3(config.CumTipAlongF, config.CumTipUpF, config.CumTipSideF) : new Vector3(config.CumTipAlong, config.CumTipUp, config.CumTipSide));
            var tipMoved = false;
            ImGui.TextDisabled("Drip after cumming, moved from the tip (blue dot):");
            ImGui.SetNextItemWidth(220 * Scale); tipMoved |= ImGui.SliderFloat("Along##driptip", ref drip.X, -5f, 5f, "%.1f cm");
            changed |= ResetIcon(config, nameof(Settings.DripTipAlong));
            ImGui.SetNextItemWidth(220 * Scale); tipMoved |= ImGui.SliderFloat("Down / up##driptip", ref drip.Y, -3f, 3f, "%.1f cm");
            changed |= ResetIcon(config, nameof(Settings.DripTipUp));
            ImGui.SetNextItemWidth(220 * Scale); tipMoved |= ImGui.SliderFloat("Left / right##driptip", ref drip.Z, -3f, 3f, "%.1f cm");
            changed |= ResetIcon(config, nameof(Settings.DripTipSide));
            if(ImGui.Button("Reset##driptip")) { config.DripTipAlong = 1.5f; config.DripTipUp = -0.8f; config.DripTipSide = -0.2f; changed = true; }
            ImGui.Separator();
            ImGui.TextDisabled("Where the shots come out (pink dot):");
            changed |= UiToggle("Show it##cumtip", ref config.CumShowTip);
            if(ImGui.IsItemHovered()) PluginTip.Text("A pink dot where the shots come out - with a line the way they go. Only while this is open.");
            changed |= ResetIcon(config, nameof(Settings.CumShowTip));
            if(mode == PenisFlaccid) {
                ImGui.SetNextItemWidth(220 * Scale); tipMoved |= ImGui.SliderFloat("Along##cumtipf", ref cum.X, -5f, 5f, "%.1f cm");
                changed |= ResetIcon(config, nameof(Settings.CumTipAlongF));
                ImGui.SetNextItemWidth(220 * Scale); tipMoved |= ImGui.SliderFloat("Down / up##cumtipf", ref cum.Y, -3f, 3f, "%.1f cm");
                changed |= ResetIcon(config, nameof(Settings.CumTipUpF));
                ImGui.SetNextItemWidth(220 * Scale); tipMoved |= ImGui.SliderFloat("Left / right##cumtipf", ref cum.Z, -3f, 3f, "%.1f cm");
                changed |= ResetIcon(config, nameof(Settings.CumTipSideF));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Aim down / up##cumtipf", ref config.CumTipPitchF, -180f, 180f, "%.0f\u00b0");
                changed |= ResetIcon(config, nameof(Settings.CumTipPitchF));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Aim left / right##cumtipf", ref config.CumTipYawF, -180f, 180f, "%.0f\u00b0");
                changed |= ResetIcon(config, nameof(Settings.CumTipYawF));
                if(ImGui.Button("Reset##cumtipf")) { config.CumTipAlongF = config.CumTipUpF = config.CumTipSideF = config.CumTipPitchF = config.CumTipYawF = 0; changed = true; }
            } else {
                ImGui.SetNextItemWidth(220 * Scale); tipMoved |= ImGui.SliderFloat("Along##cumtip", ref cum.X, -5f, 5f, "%.1f cm");
                changed |= ResetIcon(config, nameof(Settings.CumTipAlong));
                ImGui.SetNextItemWidth(220 * Scale); tipMoved |= ImGui.SliderFloat("Down / up##cumtip", ref cum.Y, -3f, 3f, "%.1f cm");
                changed |= ResetIcon(config, nameof(Settings.CumTipUp));
                ImGui.SetNextItemWidth(220 * Scale); tipMoved |= ImGui.SliderFloat("Left / right##cumtip", ref cum.Z, -3f, 3f, "%.1f cm");
                changed |= ResetIcon(config, nameof(Settings.CumTipSide));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Aim down / up##cumtip", ref config.CumTipPitch, -180f, 180f, "%.0f\u00b0");
                changed |= ResetIcon(config, nameof(Settings.CumTipPitch));
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Aim left / right##cumtip", ref config.CumTipYaw, -180f, 180f, "%.0f\u00b0");
                changed |= ResetIcon(config, nameof(Settings.CumTipYaw));
                if(ImGui.Button("Reset##cumtip")) { config.CumTipAlong = config.CumTipSide = config.CumTipPitch = config.CumTipYaw = 0; config.CumTipUp = 0.5f; changed = true; }
            }
            if(tipMoved) {
                if(shown is { } was) { if(mode == PenisFlaccid) (config.PenisTipF, config.PenisTipSetF) = (was.Tip, true); else (config.PenisTip, config.PenisTipSet) = (was.Tip, true); }
                (config.DripTipAlong, config.DripTipUp, config.DripTipSide) = (drip.X, drip.Y, drip.Z);
                if(mode == PenisFlaccid) (config.CumTipAlongF, config.CumTipUpF, config.CumTipSideF) = (cum.X, cum.Y, cum.Z);
                else (config.CumTipAlong, config.CumTipUp, config.CumTipSide) = (cum.X, cum.Y, cum.Z);
                changed = true;
            }
            ImGui.TreePop();
            return changed;
        }

        /// <summary>A spot's own dropdown: whether it opens round it, and how much - lit while something's in it.</summary>
        private bool HoleHeader(Settings config, int section, string label, int which, ref bool opens, ref float strength, ref bool gapes) {
            var changed = false;
            if(!DpsSection(config, section, label, TakingIn(which))) return false;
            ImGui.Indent();
            // (the pussy's: counted as having one whatever's found on the body - and so no penis: "I have a penis" off)
            if(which == 0) {
                if(UiToggle(plugin.EditingAnActor ? "It has a pussy##ihavepussy" : "I have a pussy##ihavepussy", ref config.IHavePussy)) {
                    if(config.IHavePussy) config.IHavePenis = false;
                    changed = true;
                }
                if(ImGui.IsItemHovered()) PluginTip.Text("Always counted as having one (and no penis), even if it isn't found on the body.\nOff: found on the body as usual.");
                changed |= ResetIcon(config, nameof(Settings.IHavePussy));
            }
            changed |= UiToggle($"Opens##holeopens{which}", ref opens);
            ImGui.SameLine(130 * Scale);
            ImGui.SetNextItemWidth(160 * Scale);
            var percent = Math.Clamp(strength, 0f, 2f) * 100f;
            if(ImGui.SliderFloat($"##holestrength{which}", ref percent, 0f, 200f, "%.0f%%")) { strength = Math.Clamp(percent / 100f, 0f, 2f); changed = true; }
            changed |= ResetIcon(config, which == 1 ? new[] { nameof(Settings.ButtholeOpens), nameof(Settings.ButtholeStrength) } : new[] { nameof(Settings.PussyOpens), nameof(Settings.PussyStrength) });
            changed |= UiToggle($"Fits what's in it##holesfit{which}", ref plugin.mainConfig.HolesFit);
            if(ImGui.IsItemHovered()) PluginTip.Text("Opens as wide as it's thick.");
            changed |= ResetIcon(plugin.mainConfig, nameof(Settings.HolesFit));
            changed |= UiToggle($"Stays open after##holegapes{which}", ref gapes);
            if(ImGui.IsItemHovered()) PluginTip.Text("After a climax inside, or 2+ minutes of use.");
            changed |= ResetIcon(config, which == 1 ? nameof(Settings.ButtholeGapes) : nameof(Settings.PussyGapes));
            if(which == 1) {
                changed |= UiToggle("Belly fills up##bellyfills", ref config.BellyFills);
                if(ImGui.IsItemHovered()) PluginTip.Text("Swells with each climax inside. Push out to empty.");
                changed |= ResetIcon(config, nameof(Settings.BellyFills));
            }
            ImGui.Unindent();
            return changed;
        }

        // (a spot's place, its middle and its end as they were when the slider was taken hold of)
        private (Vector3 At, (Vector3 Mid, Vector3 Inside) Inner) spotHeld;

        /// <summary>A slider of one of a spot's points. One left as it comes, on a measured body, is on its opening and its
        /// canal, or in its mouth: it's moved from there (MeasuredSpots) - so what the slider doesn't move stays where it is.</summary>
        private bool SpotSlider(string label, ref float value, float least, float most, string format, DpsHole hole, int which) {
            var moved = ImGui.SliderFloat(label, ref value, least, most, format);
            if(ImGui.IsItemActivated()) spotHeld = (plugin.measuredSpots.At(plugin.dpsProfiles.HoleActor, which, hole), plugin.measuredSpots.Inner(plugin.dpsProfiles.HoleActor, which, hole));
            return moved;
        }

        /// <summary>(Its start moved) the rest kept where it was - but the mouth's: that's where the face has it, wherever the start is.</summary>
        private void KeepSpot(DpsHole hole, int which) {
            if(which != 2) (hole.At, hole.Mid) = (spotHeld.At, spotHeld.Inner.Mid);
        }

        /// <summary>The DPS configurations: DPS itself, your spots (and their markers), the test prop.</summary>
        internal bool DpsConfig(Settings config) {
            var changed = false;
            ImGui.Spacing();
            if(SelfLalafell) {
                // (none of it for a Lalafell: nothing to set up, nothing shown)
                plugin.dpsPick.Cancel();
                plugin.testToy.Drop();
                ImGui.TextDisabled("The dynamic penetration system isn't available to Lalafell.");
                return false;
            }
            // (DPS itself: on or off in Settings, General - your spots shown on you whenever one's open here)
            ImGui.Spacing();
            var width = 160 * Scale;
            var collapse = collapseSpots;
            collapseSpots = false;
            foreach(var i in DpsOrder) {
                var name = i switch { 0 => "Pussy", 1 => "Anus", _ => "Oral" };
                if(collapse) ImGui.SetNextItemOpen(false);   // (closed whenever the window's opened)
                var lit = TakingIn(i);   // (yours in use: lit)
                if(lit) {
                    ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.75f, 0.25f, 0.55f, 0.85f));
                    ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.85f, 0.32f, 0.63f, 0.9f));
                }
                var spotOpen = ImGui.CollapsingHeader($"{name}###dpshole{i}");
                if(lit) ImGui.PopStyleColor(2);
                if(!spotOpen) continue;
                plugin.dpsPick.Show(i);   // (open: its points are shown on you)
                var hole = HoleIn(config, i);
                ImGui.Indent();
                var picking = plugin.dpsPick.Picking(i);
                if(ImGui.Button(picking ? $"Click it on you... (Esc)###dpsset{i}" : $"Click where it is###dpsset{i}", new Vector2(190 * Scale, 0)))
                    plugin.dpsPick.Toggle(i, plugin.dpsProfiles.HoleActor, config);
                if(ImGui.IsItemHovered()) PluginTip.Show(null, $"Set the starting position of {DpsNames[i]}.", (Client.IsGPosing || plugin.EditingAnActor ? "Pick on actor" : "Pick on your character", "LMB"));
                ImGui.SameLine();
                if(ImGui.Button($"Clear##dpsclear{i}")) { config.DpsHoles![i] = DpsDefault(i); hole = config.DpsHoles[i]; changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Text("Back to how it comes.");

                // the start: the opening
                ImGui.TextColored(new Vector4(0.8f, 0.8f, 0.8f, 1f), "Start (the opening)");
                ImGui.SetNextItemWidth(width);
                var centimetres = hole.InOut * 100;
                if(SpotSlider($"In / out##dps{i}", ref centimetres, -5f, 5f, "%.1f cm", hole, i)) { KeepSpot(hole, i); hole.InOut = centimetres / 100; changed = true; }
                // (the start moved a little: left / right, up / down, forward / back)
                var start = hole.StartBy * 100;
                ImGui.SetNextItemWidth(width);
                if(SpotSlider($"Left / right##dpsstart{i}", ref start.X, -5f, 5f, "%.1f cm", hole, i)) { KeepSpot(hole, i); hole.StartBy = start / 100; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(SpotSlider($"Up / down##dpsstart{i}", ref start.Y, -5f, 5f, "%.1f cm", hole, i)) { KeepSpot(hole, i); hole.StartBy = start / 100; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(SpotSlider($"Forward / back##dpsstart{i}", ref start.Z, -5f, 5f, "%.1f cm", hole, i)) { KeepSpot(hole, i); hole.StartBy = start / 100; changed = true; }

                // the middle: as deep as it goes - past it, it's pushed into itself
                ImGui.TextColored(new Vector4(0.8f, 0.8f, 0.8f, 1f), "Middle (as deep as it goes - past it, it's pushed into itself)");
                ImGui.SetNextItemWidth(width);
                var along = hole.MidAlong * 100;
                if(SpotSlider($"How far to the end##dpsmid{i}", ref along, 5f, 95f, "%.0f%%", hole, i)) { hole.Mid = spotHeld.Inner.Mid; hole.MidAlong = along / 100; changed = true; }
                var (off, by) = plugin.measuredSpots.Inner(plugin.dpsProfiles.HoleActor, i, hole);
                off *= 100; by *= 100;
                ImGui.SetNextItemWidth(width);
                if(SpotSlider($"Left / right##dpsmid{i}", ref off.X, -15f, 15f, "%.1f cm", hole, i)) { hole.Mid = spotHeld.Inner.Mid with { X = off.X / 100 }; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(SpotSlider($"Up / down##dpsmid{i}", ref off.Y, -15f, 15f, "%.1f cm", hole, i)) { hole.Mid = spotHeld.Inner.Mid with { Y = off.Y / 100 }; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(SpotSlider($"Forward / back##dpsmid{i}", ref off.Z, -15f, 15f, "%.1f cm", hole, i)) { hole.Mid = spotHeld.Inner.Mid with { Z = off.Z / 100 }; changed = true; }

                // the end: where inside the body it heads for
                ImGui.TextColored(new Vector4(0.8f, 0.8f, 0.8f, 1f), i == 2 ? "End (where it heads for - from the neck)" : "End (where it heads for - from the spine's middle)");
                ImGui.SetNextItemWidth(width);
                if(SpotSlider($"Left / right##dpsin{i}", ref by.X, -15f, 15f, "%.1f cm", hole, i)) { hole.Inside = spotHeld.Inner.Inside with { X = by.X / 100 }; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(SpotSlider($"Up / down##dpsin{i}", ref by.Y, -25f, 25f, "%.1f cm", hole, i)) { hole.Inside = spotHeld.Inner.Inside with { Y = by.Y / 100 }; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(SpotSlider($"Forward / back##dpsin{i}", ref by.Z, -20f, 20f, "%.1f cm", hole, i)) { hole.Inside = spotHeld.Inner.Inside with { Z = by.Z / 100 }; changed = true; }
                ImGui.Unindent();
                ImGui.Spacing();
            }
            return changed;
        }

        /// <summary>GPose: givers and receivers picked by hand - any number of givers on a receiver, a giver a receiver too.</summary>
        internal void DpsPose() {
            if(!Client.IsGPosing) { ImGui.TextDisabled("In GPose, who gives and who receives is picked here."); return; }
            var actors = plugin.dpsActors.DpsPoseActors();
            // (a DPS brought in with someone who has no actor here is listed all the same)
            if(actors.Count < 2 && plugin.posedDps.All.Count == 0) { ImGui.TextDisabled("Two characters are needed in GPose."); return; }
            string NameOfActor(nint a) { foreach(var (address, name) in actors) if(address == a) return name; return "..."; }
            // (as the rest of the DPS window: rounded, the tiles' colours)
            Look.DpsComboStyle(true);
            try { DpsPoseBody(actors, NameOfActor); } finally { Look.DpsComboStyle(false); }
        }

        private void DpsPoseBody(List<(nint Address, string Name)> actors, Func<nint, string> NameOfActor) {
            // (the room to the right of it: the climax heart, brought up and put away)
            {
                var back = ImGui.GetCursorPos();
                var side = ImGui.GetFrameHeight() * 2 + ImGui.GetStyle().ItemSpacing.Y;
                var rightEdge = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
                if(rightEdge - side > back.X + 330 * Scale) {
                    ImGui.SetCursorPos(new Vector2(rightEdge - side, back.Y));
                    var up = plugin.hearts.HeartForced;
                    var pressed = Look.ActionButton("##dpsposeheart", Dalamud.Interface.FontAwesomeIcon.Heart,
                        null, new Vector2(side), up, Look.Coral, PanelSelection);
                    if(pressed) plugin.hearts.HeartToggle();
                    if(ImGui.IsItemHovered()) PluginTip.Text(up ? "Put the climax heart away" : "Bring up the climax heart");
                    ImGui.SetCursorPos(back);
                }
            }
            void Pick(string label, ref nint picked) {
                // (the eye: that one targeted in GPose - to see who's who)
                var known = picked != 0 && NameOfActor(picked) != "...";
                if(!known) ImGui.BeginDisabled();
                bool look;
                try {
                    using var iconFont = SharpFonts.Icon();
                    look = ImGui.Button($"{Dalamud.Interface.FontAwesomeExtensions.ToIconString(Dalamud.Interface.FontAwesomeIcon.Eye)}##eye{label}");
                } finally { if(!known) ImGui.EndDisabled(); }
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Target them in GPose.");
                if(look && known) plugin.dpsActors.DpsPoseTarget(picked);
                ImGui.SameLine();
                ImGui.SetNextItemWidth(190 * Scale);
                if(!ImGui.BeginCombo(label, NameOfActor(picked))) return;
                foreach(var (address, name) in actors) if(ImGui.Selectable($"{name}##{address}", address == picked)) picked = address;
                ImGui.EndCombo();
            }
            Pick("Giver##dpspose", ref poseGiver);
            // (Stop all: to the right of who gives and receives)
            ImGui.SameLine();
            // (what's posed here - not what you have going with a pair out of GPose: that's kept, and goes on after)
            if(Look.DpsPill("dpsposestop", "Stop all", new Vector2(ImGui.CalcTextSize("Stop all").X + 20 * Scale, ImGui.GetFrameHeight()), Look.Stop)) { plugin.posedDps.Clear(); plugin.testToy.Drop(); }
            if(ImGui.IsItemHovered()) PluginTip.Text("Ends every one going on here.");
            Pick("Receiver##dpspose", ref poseReceiver);
            // (what the giver does with the receiver: a DPS - or one of the other things two of them do)
            poseAction = Math.Clamp(poseAction, 0, PoseActions.Length - 1);
            ImGui.SetNextItemWidth(190 * Scale);
            if(ImGui.BeginCombo("Action##dpspose", PoseActions[poseAction].Label)) {
                ImGui.TextDisabled("DPS");
                for(var i = 0; i < PoseActions.Length; i++) {
                    if(i > 0 && PoseActions[i].Type is >= 2 and <= 5 && PoseActions[i - 1].Type is < 2 or 6) { ImGui.Separator(); ImGui.TextDisabled("Other"); }
                    if(ImGui.Selectable($"{PoseActions[i].Label}##poseaction{i}", i == poseAction)) poseAction = i;
                }
                ImGui.EndCombo();
            }
            var action = PoseActions[poseAction];
            var ok = poseGiver != 0 && poseReceiver != 0 && (poseGiver != poseReceiver || action.Type == 1) && NameOfActor(poseGiver) != "..." && NameOfActor(poseReceiver) != "...";
            if(!ok) ImGui.BeginDisabled();
            if(ImGui.Button("Add##dpspose", new Vector2(90 * Scale, 0))) {
                switch(action.Type) {
                    case 0: plugin.posedDps.Add(poseGiver, poseReceiver, action.Hole); break;                      // (the giver's, into the receiver's spot)
                    case 1: plugin.posedDps.DpsPoseAddHand(poseGiver, poseReceiver, action.Hole, action.Kind); break;      // (the giver's hand, on the receiver)
                    case 2: plugin.carrying.SceneCarryAdd(poseGiver, poseReceiver); break;
                    case 3: plugin.holds.GposeHandHold(poseGiver, poseReceiver); break;
                    case 4: plugin.leashes.GposeLeashAdd(poseGiver, poseReceiver, false); break;
                    case 5: plugin.leashes.GposeLeashAdd(poseGiver, poseReceiver, true); break;
                    case 6: plugin.posedDps.DpsPoseAddRim(poseGiver, poseReceiver); break;                                 // (the giver's mouth, on the receiver's anus)
                }
            }
            if(!ok) ImGui.EndDisabled();
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("DPS: the giver's goes into the receiver's spot - a hand: the giver's hand on the receiver.\nOther: the giver carries the receiver, holds their hand, has them on a leash or as a balloon.\nEach one going is in the rows at the top - ended there, and for a carry or a hand held, which way.");
            ImGui.SameLine();
            if(ImGui.Button("Clear all##dpspose")) plugin.posedDps.Clear();
            // (added with it on: the giver's put there - turned as the receiver faces, its shaft's bone on the spot's)
            // (the switch, as out of GPose)
            ImGui.SameLine();
            {
                var auto = plugin.mainConfig.AutoAlign;
                var at = ImGui.GetCursorScreenPos();
                var wide = ImGui.CalcTextSize("Align").X + 8 * Scale + 36 * Scale;
                if(Look.DpsSwitch("dpsposeautoalign", "Align", ref auto, new Vector2(at.X + 6 * Scale + wide, at.Y + (ImGui.GetFrameHeight() - 18 * Scale) / 2))) { plugin.mainConfig.AutoAlign = auto; plugin.Save(); }
            }
            if(ImGui.IsItemHovered()) PluginTip.Text("A pussy or a butthole added: the giver is moved and turned onto it.\nThe align nudge moves it from there.");
            // (every DPS posed here at this speed - under Add, over the list)
            plugin.settingsWindow.DpsSpeedSlider(ImGui.GetContentRegionAvail().X, "How fast every DPS posed here goes");
            // (each one going: in the rows at the top of the window - ended there)
        }

        /// <summary>One of your spots in use: something of a pair's in it - or the test prop at it.</summary>
        private bool TakingIn(int which) => plugin.dps.ReceivingIn(which) || (plugin.testToy.On && plugin.testToy.Shown == which);

        private int propEditSpot;   // (whose offset the test prop's sliders show)

        /// <summary>The test toy's settings (the DPS window, its Test Toy button on): which spot, how fast, how big, and each
        /// spot's own offset for it.</summary>
        internal bool DpsToySettings(Settings config) {
            var changed = false;
            ImGui.SetNextItemWidth(160 * Scale);
            var into = plugin.testToy.Hole;
            const string none = "each spot in turn";
            string[] spotNames = { "Pussy", "Anus", "Oral", "Left hand", "Right hand", "Both hands" };
            if(ImGui.BeginCombo("Into##dpsprop", into is >= 0 and <= 5 ? spotNames[into] : none)) {
                if(ImGui.Selectable(none, into < 0)) { plugin.testToy.Hole = -1; changed = true; }
                for(var i = 0; i < spotNames.Length; i++) {
                    if(i == 3) ImGui.Separator();
                    if(ImGui.Selectable(spotNames[i], into == i)) { plugin.testToy.Hole = i; changed = true; }
                }
                ImGui.EndCombo();
            }
            if(ImGui.IsItemHovered()) PluginTip.Text("The hands: held up in front of you, your own hands stroking it - their speed and length\nin the Left hand / Right hand settings. Only on your screen.");
            if(!plugin.testToy.On) return changed;
            var inHands = plugin.testToy.Hole is >= 3 and <= 5;
            ImGui.SetNextItemWidth(220 * Scale);
            if(!inHands) changed |= ImGui.SliderFloat("Strokes a minute##dpsprop", ref config.DpsToySpeed, 5f, 150f, "%.0f");
            ImGui.SetNextItemWidth(220 * Scale);
            changed |= ImGui.SliderFloat("Scale##dpsprop", ref config.DpsToySize, 0.5f, 2f, "%.2f");
            // (each spot's own offset for it: the one it's going into now - or the one picked here)
            var spot = inHands ? 3 : plugin.testToy.Hole is >= 0 and <= 2 ? plugin.testToy.Hole : plugin.testToy.Into >= 0 ? plugin.testToy.Into : plugin.testToy.Shown is >= 0 and <= 2 ? plugin.testToy.Shown : propEditSpot;
            if(spot is >= 0 and <= 3) propEditSpot = spot;
            if(!inHands && propEditSpot == 3) propEditSpot = 0;
            ImGui.Spacing();
            // (its own dropdown in this one - shut till opened; one id whichever spot, so it stays as it was left)
            var offsetLabel = $"Offset toy for {(propEditSpot switch { 0 => "pussy", 1 => "anus", 2 => "oral", _ => "hands" })}###dpspropoffsetnode";
            if(!ImGui.TreeNodeEx(offsetLabel, ImGuiTreeNodeFlags.SpanAvailWidth)) return changed;
            if(plugin.testToy.Hole < 0) ImGui.TextDisabled("(the spot it's in now)");
            var by = plugin.testToy.Offset(propEditSpot) * 100f;
            var angles = plugin.testToy.Angles(propEditSpot);
            var moved = false;
            var reach = propEditSpot == 3 ? 40f : 15f;
            var swing = propEditSpot == 3 ? 180f : 60f;
            ImGui.SetNextItemWidth(220 * Scale); moved |= ImGui.SliderFloat("Left / right##dpspropx", ref by.X, -reach, reach, "%.1f cm");
            ImGui.SetNextItemWidth(220 * Scale); moved |= ImGui.SliderFloat("Down / up##dpspropy", ref by.Y, -reach, reach, "%.1f cm");
            ImGui.SetNextItemWidth(220 * Scale); moved |= ImGui.SliderFloat("Back / forward##dpspropz", ref by.Z, -reach, reach, "%.1f cm");
            ImGui.SetNextItemWidth(220 * Scale); moved |= ImGui.SliderFloat("Tilt##dpsproptilt", ref angles.X, -swing, swing, "%.0f deg");
            ImGui.SetNextItemWidth(220 * Scale); moved |= ImGui.SliderFloat("Turn##dpspropturn", ref angles.Y, -swing, swing, "%.0f deg");
            ImGui.SetNextItemWidth(220 * Scale); moved |= ImGui.SliderFloat("Roll##dpsproproll", ref angles.Z, -180f, 180f, "%.0f deg");
            if(ImGui.Button("Reset##dpspropoffset")) { by = Vector3.Zero; angles = Vector3.Zero; moved = true; }
            if(moved) { plugin.testToy.SetOffset(propEditSpot, by / 100f, angles); changed = true; }
            ImGui.TreePop();
            return changed;
        }

        // ---------------------------------------------------------------- Sound

        // ---- walking: how you follow a pair

        /// <summary>The DPS's sounds - each on or off, loud, heard how far; impacts, moans, mouth sounds as dropdowns; room
        /// echo. (The DPS settings' Sounds, and the Sound tab's DPS part.)</summary>
        internal bool DpsSoundsBody(Settings config) {
            var changed = false;
            var takingLow = TakingIn(0) || TakingIn(1);
            var givingLow = plugin.dps.GivingIn(0) || plugin.dps.GivingIn(1);
            var givingHand = plugin.dps.GivingIn(DpsLeftHand) || plugin.dps.GivingIn(DpsRightHand);
            var titsBusy = plugin.dps.GivingIn(DpsTits);
            var handNow = givingHand || TakingIn(DpsLeftHand) || TakingIn(DpsRightHand);
            var titsNow = titsBusy || TakingIn(DpsTits);
            var mouthNow = TakingIn(2) || plugin.dps.GivingIn(2) || plugin.oral.LickingNow();
            var anyNow = takingLow || givingLow || handNow || titsNow || mouthNow;
            changed |= plugin.soundRows.Own(config, Scale, handNow, titsNow, takingLow || givingLow, plugin.climaxes.ClimaxOn || plugin.sequence.SequenceOn, plugin.sequence.SequenceOn || plugin.climaxes.SoloSeqOn, plugin.dpsHands.FingeringAnyNow());
            // (the impacts, moans and mouth sounds: each its own dropdown in here)
            if(LitTreeNode("Plap impact sounds##sndimpacts", takingLow || givingLow)) {
            const string offReceiver = "Impacts sound off the one being entered - their sound, as loud as they set it.\nThe mouth has none.";
            changed |= UiToggle("##plapon", ref config.PlapOn);
            if(ImGui.IsItemHovered()) PluginTip.Text(offReceiver);
            ImGui.SameLine();
            if(!config.PlapOn) ImGui.BeginDisabled();
            ImGui.SetNextItemWidth(160 * Scale);
            var plap = Math.Clamp(config.PlapSound, 0, Plaps.PlapNames.Length - 1);
            if(ImGui.Combo("Impact sound##plap", ref plap, Plaps.PlapNames, Plaps.PlapNames.Length)) { config.PlapSound = plap; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text(offReceiver);
            changed |= ResetIcon(config, nameof(Settings.PlapOn), nameof(Settings.PlapSound));
            // (how loud: 100% is already twice the clips as they come - they're quiet - and it goes to twice that)
            ImGui.SameLine();
            ImGui.SetNextItemWidth(110 * Scale);
            var boost = Math.Clamp(config.PlapBoost, 0f, 2f) * 100f;
            if(ImGui.SliderFloat("##plapboost", ref boost, 0f, 200f, "%.0f%%")) { config.PlapBoost = Math.Clamp(boost / 100f, 0f, 2f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text(offReceiver);
            changed |= ResetIcon(config, nameof(Settings.PlapBoost));
            if(!config.PlapOn) ImGui.EndDisabled();
                changed |= plugin.soundRows.Far("Heard within##plapfar", ref plugin.mainConfig.PlapFar, 16f, Scale, nameof(Settings.PlapFar));
                ImGui.TreePop();
            }
            if(LitTreeNode("Moans (voice volume)##sndmoans", anyNow)) {
                changed |= plugin.soundRows.Moans(config);
                changed |= plugin.soundRows.Far("Heard within##moanfar", ref plugin.mainConfig.MoanFar, 13f, Scale, nameof(Settings.MoanFar));
                ImGui.TreePop();
            }
            if(LitTreeNode("Blowjob sucks and gags##sndmouth", mouthNow)) {
            // (its sounds: sucking, and gagging past where the throat starts - each on or off, which, how loud)
            changed |= UiToggle("Sucks##bjsucks", ref config.BjSucks);
            ImGui.SameLine(130 * Scale);
            ImGui.SetNextItemWidth(160 * Scale);
            var suckPick = Math.Clamp(config.BjSuckSound, 0, BjSuckNames.Length - 1);
            if(ImGui.Combo("##bjsuckpick", ref suckPick, BjSuckNames, BjSuckNames.Length)) { config.BjSuckSound = suckPick; changed = true; }
            changed |= ResetIcon(config, nameof(Settings.BjSucks), nameof(Settings.BjSuckSound));
            ImGui.SameLine(0, 4 * Scale);
            ImGui.SetNextItemWidth(90 * Scale);
            var suckPercent = Math.Clamp(config.BjVolume, 0f, 2f) * 100f;
            if(ImGui.SliderFloat("##bjvolume", ref suckPercent, 0f, 200f, "%.0f%%")) { config.BjVolume = Math.Clamp(suckPercent / 100f, 0f, 2f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How loud it is. Higher = louder, Lower = quieter.");
            changed |= ResetIcon(config, nameof(Settings.BjVolume));
            changed |= UiToggle("Gags##bjgags", ref config.BjGags);
            ImGui.SameLine(130 * Scale);
            ImGui.SetNextItemWidth(160 * Scale);
            var gagPick = Math.Clamp(config.BjGagSound, 0, BjGagNames.Length - 1);
            if(ImGui.Combo("##bjgagpick", ref gagPick, BjGagNames, BjGagNames.Length)) { config.BjGagSound = gagPick; changed = true; }
            changed |= ResetIcon(config, nameof(Settings.BjGags), nameof(Settings.BjGagSound));
            ImGui.SameLine(0, 4 * Scale);
            ImGui.SetNextItemWidth(90 * Scale);
            var gagPercent = Math.Clamp(config.BjGagVolume, 0f, 2f) * 100f;
            if(ImGui.SliderFloat("##bjgagvolume", ref gagPercent, 0f, 200f, "%.0f%%")) { config.BjGagVolume = Math.Clamp(gagPercent / 100f, 0f, 2f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How loud it is. Higher = louder, Lower = quieter.");
            changed |= ResetIcon(config, nameof(Settings.BjGagVolume));
                changed |= plugin.soundRows.Far("Heard within (and licks)##mouthfar", ref plugin.mainConfig.MouthFar, 10f, Scale, nameof(Settings.MouthFar));
                ImGui.TreePop();
            }
            changed |= UiToggle("Room echo##roomecho", ref config.RoomEcho);
            if(ImGui.IsItemHovered()) PluginTip.Text("Your impact sounds (as the one being entered) with a space around them - a little echo, and duller further off.\nEveryone hears them so.");
            changed |= ResetIcon(config, nameof(Settings.RoomEcho));
            return changed;
        }

        // ---------------------------------------------------------------- Undress

        private bool underwearShown;   // (which layer the tab shows: naked or underwear)

        private bool Undress(Settings config) {
            var changed = false;
            plugin.LoadWearables();
            ImGui.Spacing();
            // the two layers: a button each (top left) - the one shown, highlighted
            foreach(var (label, underwear) in new[] { ("Naked Layer", false), ("Underwear Layer", true) }) {
                if(underwear) ImGui.SameLine();
                var selected = underwearShown == underwear;
                if(selected) {
                    ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetColorU32(ImGuiCol.ButtonActive));
                }
                if(ImGui.Button($"{label}##undresslayer")) underwearShown = underwear;
                if(selected) ImGui.PopStyleColor(2);
            }
            ImGui.Separator();
            ImGui.Spacing();
            var wearAs = underwearShown ? config.UnderwearAs : config.UndressAs;
            var wearWith = underwearShown ? config.UnderwearWith : config.UndressWith;
            if(underwearShown) {
                changed |= UiToggle("Enable underwear layer", ref config.UnderwearOn);
                ImGui.TextDisabled("On: a piece comes off to this first - taken off again, to the naked layer.");
                ImGui.Spacing();
                if(!config.UnderwearOn) ImGui.BeginDisabled();
            }
            ImGui.TextDisabled(underwearShown ? "Your own character: what each slot becomes as underwear (through Glamourer)."
                : "Your own character: what each slot becomes when it's taken off (through Glamourer).");
            ImGui.Spacing();
            var style = ImGui.GetStyle();
            var square = ImGui.GetFrameHeight();
            var itemWidth = 300 * Scale;
            var labelWidth = 90 * Scale;
            foreach(var (slot, name) in UndressRows) {
                wearAs.TryGetValue(slot, out var piece);
                // the two dyes (facewear has none)
                if(slot == UndressFacewear) ImGui.Dummy(new Vector2(square * 2 + style.ItemInnerSpacing.X, square));
                else {
                    if(DyeSquare($"##dye1{slot}", piece?.Dye1 ?? 0, false, square, out var dye1)) { PieceFor(wearAs, slot).Dye1 = dye1; changed = true; }
                    ImGui.SameLine(0, style.ItemInnerSpacing.X);
                    if(DyeSquare($"##dye2{slot}", piece?.Dye2 ?? 0, false, square, out var dye2)) { PieceFor(wearAs, slot).Dye2 = dye2; changed = true; }
                }
                // the item
                ImGui.SameLine(0, style.ItemInnerSpacing.X);
                ImGui.SetNextItemWidth(itemWidth);
                if(ItemCombo(slot, piece?.Item ?? 0, out var item)) {
                    // (nothing: its dyes kept - a "nothing" can still have dyeable bits)
                    if(item == 0 && (piece == null || piece.Dye1 == 0 && piece.Dye2 == 0)) wearAs.Remove(slot);
                    else PieceFor(wearAs, slot).Item = item;
                    changed = true;
                }
                // the slot's name (as Glamourer's: a small plate)
                ImGui.SameLine(0, style.ItemInnerSpacing.X);
                ImGui.BeginDisabled();
                ImGui.Button($"{name}##slot{slot}", new Vector2(labelWidth, 0));
                ImGui.EndDisabled();
                // what it comes off with (a piece of clothing: itself, unless picked otherwise; an accessory: stays on)
                {
                    var goesWith = GoesWith(wearWith, slot);
                    ImGui.SameLine(0, style.ItemSpacing.X);
                    ImGui.SetNextItemWidth(150 * Scale);
                    if(ImGui.BeginCombo($"##with{slot}", goesWith == 0 ? "Stays on" : $"Off with {PieceName(goesWith)}")) {
                        if(ImGui.Selectable("Stays on", goesWith == 0)) { SetGoesWith(wearWith, slot, 0); changed = true; }
                        foreach(var (pieceSlot, pieceName) in UndressPieceNames)
                            if(ImGui.Selectable($"Off with {pieceName}", goesWith == pieceSlot)) { SetGoesWith(wearWith, slot, pieceSlot); changed = true; }
                        ImGui.EndCombo();
                    }
                    if(ImGui.IsItemHovered()) PluginTip.Text("Which area's undressing changes this slot.");
                }
            }
            if(underwearShown && !config.UnderwearOn) ImGui.EndDisabled();
            ImGui.Spacing();
            if(ImGui.Button("Get dressed again")) plugin.RedressCommand();
            if(ImGui.IsItemHovered()) PluginTip.Text("Same as /slappy redress: what you wore before the first piece came off, back on.");
            ImGui.SameLine();
            if(ImGui.Button("Redress target")) plugin.RedressTargetCommand();
            if(ImGui.IsItemHovered()) PluginTip.Text("Same as /slappy dress target: your target (a pair) is asked to put back on what they wore before it came off.\nIt's their game that does it - they're asked first, unless they've ticked Undress for you.");
            return changed;
        }

        /// <summary>A dye as Glamourer shows it: a square of its colour - click: pick one (with a search), right-click: none.</summary>
        private bool DyeSquare(string id, byte current, bool disabled, float size, out byte picked) {
            picked = current;
            var done = false;
            var colour = new Vector4(0.13f, 0.13f, 0.13f, 1f);
            var shown = "No dye";
            if(current != 0 && plugin.dyes != null) foreach(var d in plugin.dyes) if(d.Id == current) { colour = d.Colour; shown = d.Name; break; }
            if(disabled) ImGui.BeginDisabled();
            if(ImGui.ColorButton(id, colour, ImGuiColorEditFlags.NoTooltip, new Vector2(size, size))) { dyeFind = string.Empty; ImGui.OpenPopup(id + "pick"); }
            if(disabled) ImGui.EndDisabled();
            else {
                if(ImGui.IsItemHovered()) PluginTip.Text(shown);
                if(current != 0 && ImGui.IsItemClicked(ImGuiMouseButton.Right)) { picked = 0; done = true; }
            }
            if(PluginTip.BeginPopup(id + "pick")) {
                if(ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
                ImGui.SetNextItemWidth(220 * Scale);
                ImGui.InputTextWithHint("##finddye", "Search...", ref dyeFind, 32);
                if(ImGui.BeginChild("##dyelist", new Vector2(220 * Scale, 300 * Scale), false)) {
                    if(ImGui.Selectable("No dye", current == 0)) { picked = 0; done = true; ImGui.CloseCurrentPopup(); }
                    if(plugin.dyes != null) {
                        var swatch = ImGui.GetTextLineHeight();
                        foreach(var (dye, name, dyeColour) in plugin.dyes) {
                            if(dyeFind.Length > 0 && !name.Contains(dyeFind, StringComparison.OrdinalIgnoreCase)) continue;
                            ImGui.ColorButton($"##sw{dye}", dyeColour, ImGuiColorEditFlags.NoTooltip, new Vector2(swatch, swatch));
                            ImGui.SameLine();
                            if(ImGui.Selectable($"{name}##{dye}", dye == current)) { picked = dye; done = true; ImGui.CloseCurrentPopup(); }
                        }
                    }
                }
                ImGui.EndChild();
                PluginTip.EndPopup();
            }
            return done;
        }

        /// <summary>(Kept only when it isn't the slot's default.)</summary>
        private static void SetGoesWith(Dictionary<int, int> with, int slot, int with_) {
            if(with_ == (UndressSlotKnown(slot) ? slot : 0)) with.Remove(slot);
            else with[slot] = with_;
        }

        private static UndressPiece PieceFor(Dictionary<int, UndressPiece> wearAs, int slot) {
            if(!wearAs.TryGetValue(slot, out var piece) || piece == null) wearAs[slot] = piece = new UndressPiece();
            return piece;
        }

        private static string PieceName(int slot) {
            foreach(var (s, name) in UndressPieceNames) if(s == slot) return name;
            return "Stays on";
        }

        /// <summary>A piece's clothes to pick from, with a search box.</summary>
        private bool ItemCombo(int slot, uint current, out uint picked) {
            picked = current;
            var done = false;
            var shown = current == 0 ? "Nothing" : $"Item {current}";
            if(current != 0 && slot == UndressFacewear) {
                if(plugin.wearables != null && plugin.wearables.TryGetValue(slot, out var faces)) foreach(var (id, name) in faces) if(id == current) { shown = name; break; }
            } else if(current != 0 && plugin.wearableNames != null && plugin.wearableNames.TryGetValue(current, out var n)) shown = n;
            if(!ImGui.BeginCombo($"##item{slot}", shown, ImGuiComboFlags.HeightLarge)) {
                if(current != 0 && ImGui.IsItemClicked(ImGuiMouseButton.Right)) { picked = 0; return true; }
                return false;
            }
            if(ImGui.IsWindowAppearing()) { itemFind = string.Empty; ImGui.SetKeyboardFocusHere(); }
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##finditem", "Search...", ref itemFind, 64);
            if(ImGui.Selectable("Nothing", current == 0)) { picked = 0; done = true; }
            var count = 0;
            if(plugin.wearables != null && plugin.wearables.TryGetValue(slot, out var list)) {
                foreach(var (id, name) in list) {
                    if(itemFind.Length > 0 && !name.Contains(itemFind, StringComparison.OrdinalIgnoreCase)) continue;
                    if(++count > MostShown) { ImGui.TextDisabled("... more - type to narrow it down"); break; }
                    if(ImGui.Selectable($"{name}##{id}", id == current)) { picked = id; done = true; }
                }
            }
            ImGui.EndCombo();
            return done;
        }
    }
}
