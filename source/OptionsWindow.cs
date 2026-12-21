using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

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

// The options window (the cog in the main window's title bar): Undress and Sound.
//   Undress - laid out as Glamourer's equipment list (dyes, item, slot): what each slot becomes once it's "off" - nothing,
//     unless something's picked, with its dyes; and each accessory can go with a piece: off (or swapped) when that piece is.
//     All of it is about YOUR character: it's your own game that takes your clothes off (Undress.cs).
public sealed partial class Plugin {
    // (Glamourer's slots: ears 9, neck 10, wrists 11, right ring 12, left ring 14)
    private static readonly (int Slot, string Name)[] UndressExtras = { (9, "Earrings"), (10, "Necklace"), (11, "Bracelets"), (12, "Right ring"), (14, "Left ring"), (UndressFacewear, "Facewear") };
    private const int UndressFacewear = 100;   // (not one of Glamourer's equipment slots: its "bonus item" - glasses and the like; no dyes)
    // (every row, named and ordered as Glamourer's own equipment list)
    private static readonly (int Slot, string Name)[] UndressRows = {
        (3, "Head"), (4, "Body"), (5, "Hands"), (7, "Legs"), (8, "Feet"), (9, "Ears"), (10, "Neck"), (11, "Wrists"), (12, "Right Ring"), (14, "Left Ring"), (UndressFacewear, "Facewear"),
    };
    private static readonly (int Slot, string Name)[] UndressPieceNames = { (3, "Head"), (4, "Body"), (5, "Hands"), (7, "Legs"), (8, "Feet") };

    /// <summary>The area whose undressing changes this slot (0: none - it stays on). As it comes: clothes with their own area, accessories stay on.</summary>
    private static int UndressGoesWith(Settings config, int slot) => GoesWith(config.UndressWith, slot);
    private static int GoesWith(Dictionary<int, int> with, int slot) =>
        with.TryGetValue(slot, out var picked) ? picked : UndressSlotKnown(slot) ? slot : 0;

    private Dictionary<int, List<(uint Id, string Name)>>? wearables;     // per slot, by name
    private Dictionary<uint, string>? wearableNames;
    private List<(byte Id, string Name, Vector4 Colour)>? dyes;

    private const string UndressSmallclothes = "Smallclothes (NPC)";
    private static uint UndressSmallclothesId(int slot) => uint.MaxValue - 256u - (uint)slot;   // (as Glamourer numbers it)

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
            Log.Warning($"[undress] the game's clothes couldn't be read: {ex.Message}");
        }
        wearables = bySlot;
        wearableNames = names;
        dyes = dyeList;
    }

    private sealed class OptionsWindow : Window {
        private readonly Plugin plugin;
        private string itemFind = string.Empty, dyeFind = string.Empty;
        private const int MostShown = 250;

        // (an ordinary window: one size for every tab, dragged bigger or smaller like any other - it scrolls when it's
        // smaller than what's in it)
        public OptionsWindow(Plugin plugin) : base("Slappy & Grabby - Settings###GrabbySlappyOptions") {
            this.plugin = plugin;
            Size = new System.Numerics.Vector2(640, 620);
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = new System.Numerics.Vector2(360, 240), MaximumSize = new System.Numerics.Vector2(4000, 4000) };
        }

        private static float Scale => UiScale;

        internal bool collapseSpots = true;
        private bool selectDps;
        public override void OnOpen() { collapseSpots = true; }

        /// <summary>(/slappy dps) The window up, on its DPS tab.</summary>
        public void ShowDps() { IsOpen = true; selectDps = true; }

        private bool selectGeneral;
        /// <summary>(The main window's "Settings":) the window up, on its General tab.</summary>
        public void ShowGeneral() { IsOpen = true; selectGeneral = true; }

        /// <summary>The General tab: on or off, where, and the plugin's chat lines.</summary>
        private bool General(Settings config) {
            var changed = false;
            ImGui.Spacing();
            changed |= ImGui.Checkbox("On", ref config.Enabled);
            if(ImGui.IsItemHovered()) PluginTip.Text("Grabbing, slapping, hand holding and pairs' hands on you.\nOff: the whole plugin stops - everything lets go and sync disconnects.\nNever in combat or PvP.");
            ImGui.SameLine(0, 16 * Scale);
            ImGui.BeginDisabled(!config.Enabled);
            changed |= ImGui.Checkbox("In GPose", ref config.InGpose);
            if(ImGui.IsItemHovered()) PluginTip.Text("Grabbing and slapping in GPose too.");
            ImGui.SameLine(0, 16 * Scale);
            changed |= ImGui.Checkbox("In Duty", ref config.InDuty);
            if(ImGui.IsItemHovered()) PluginTip.Text("Grabbing and slapping in duties too (never in combat).\nBeing led by the hand or on a leash never works in a duty or PvP.");
            ImGui.EndDisabled();
            ImGui.Spacing();
            if(ImGui.Checkbox("Turn off Slappy chat messages", ref config.ChatMuted)) { ChatQuiet = config.ChatMuted; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("The lines the plugin puts in chat - what a command did, who's asking, and so on.\nThe list of commands (an unknown /slappy ...) still shows.");
            changed |= ImGui.Checkbox("Show in the server info bar", ref config.ServerInfoBar);
            changed |= ImGui.Checkbox("Dynamic penetration system (18+)", ref config.DpsOn);
            if(ImGui.IsItemHovered()) PluginTip.Text("Off: no DPS at all - nobody's goes into you, yours goes into nobody's, and you don't see your pairs'.");
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            ImGui.TextDisabled("Idk the first person POV+ plugin i could still see parts of my head so made this optional here haha");
            changed |= ImGui.Checkbox("POV+ Tweak (Hides your head in first person)", ref config.PovHead);
            if(ImGui.IsItemHovered()) PluginTip.Text("In first person your own head (hair, face, ears, hat) is shrunk and moved down into your neck,\nso a first-person body view doesn't show the inside of your head. Only on your screen.");
            if(config.PovHead) {
                ImGui.Indent();
                ImGui.SetNextItemWidth(200 * Scale);
                changed |= ImGui.SliderFloat("Move head down##povsink", ref config.PovHeadSink, -50f, 100f, "%.0f cm");
                changed |= plugin.ResetIconMine("PovHeadSink");
                ImGui.SetNextItemWidth(200 * Scale);
                changed |= ImGui.SliderFloat("Head size##povsize", ref config.PovHeadSize, 1f, 100f, "%.0f%%");
                changed |= plugin.ResetIconMine("PovHeadSize");
                ImGui.Unindent();
            }
            return changed;
        }

        private bool selectKeys;
        /// <summary>(The main window's "Keybind configurations":) the window up, on its Keybinds tab.</summary>
        public void ShowKeys() { IsOpen = true; selectKeys = true; }

        // (GPose: who's picked as the giver / the receiver, and the spot)
        private nint poseGiver, poseReceiver;
        private int poseAction;
        // (Type: 0 a shaft in a spot (Hole: which); 1 a hand (Hole: 0 left, 1 right - Kind: 0 a stroke, 1 fingering her pussy, 2 the butthole);
        // 2 carried; 3 a hand held; 4 a leash; 5 a balloon; 6 a rimjob - the giver's mouth)
        private static readonly (string Label, int Type, int Hole, int Kind)[] PoseActions = {
            ("Pussy", 0, 0, 0), ("Anus", 0, 1, 0), ("Oral", 0, 2, 0), ("Rimjob", 6, 0, 0), ("Tits", 0, DpsTits, 0),
            ("R Stroke", 1, 1, 0), ("L Stroke", 1, 0, 0), ("R Finger Pussy", 1, 1, 1), ("L Finger Pussy", 1, 0, 1), ("R Finger Anus", 1, 1, 2), ("L Finger Anus", 1, 0, 2),
            ("Carry", 2, 0, 0), ("Hand hold", 3, 0, 0), ("Leash", 4, 0, 0), ("Balloon", 5, 0, 0),
        };

        public override void Draw() {
            var config = plugin.config;
            var changed = false;
            if(ImGui.BeginTabBar("##slappyoptions")) {
                var keysFlags = selectKeys ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                selectKeys = false;
                var generalFlags = selectGeneral ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                selectGeneral = false;
                if(ImGui.BeginTabItem("General", generalFlags)) { changed |= General(config); ImGui.EndTabItem(); }
                if(ImGui.BeginTabItem("Keybinds", keysFlags)) { ImGui.BeginDisabled(!config.Enabled); changed |= plugin.settingsWindow.DrawKeys(config); ImGui.EndDisabled(); ImGui.EndTabItem(); }
                if(ImGui.BeginTabItem("Grab")) { ImGui.BeginDisabled(!config.Enabled); changed |= Grab(config); ImGui.EndDisabled(); ImGui.EndTabItem(); }
                if(ImGui.BeginTabItem("Consent")) { ImGui.BeginDisabled(!config.Enabled); changed |= Consent(config); ImGui.EndDisabled(); ImGui.EndTabItem(); }
                if(ImGui.BeginTabItem("Undress")) { ImGui.BeginDisabled(!config.Enabled); changed |= Undress(config); ImGui.EndDisabled(); ImGui.EndTabItem(); }
                var dpsFlags = selectDps ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                selectDps = false;
                if(ImGui.BeginTabItem("DPS", dpsFlags)) { ImGui.BeginDisabled(!config.Enabled); changed |= Dps(config); ImGui.EndDisabled(); ImGui.EndTabItem(); }
                if(ImGui.BeginTabItem("Toys")) { ImGui.BeginDisabled(!config.Enabled); changed |= plugin.DrawToys(); ImGui.EndDisabled(); ImGui.EndTabItem(); }
                if(ImGui.BeginTabItem("Walking")) { ImGui.BeginDisabled(!config.Enabled); changed |= Walking(config); ImGui.EndDisabled(); ImGui.EndTabItem(); }
                if(ImGui.BeginTabItem("Sound")) {
                    ImGui.BeginDisabled(!config.Enabled);
                    changed |= Sound(config);
                    // (the DPS's own, all of them - as in the DPS settings' Sounds)
                    ImGui.Spacing();
                    ImGui.TextColored(new Vector4(0.95f, 0.55f, 0.85f, 1f), "DPS");
                    ImGui.Separator();
                    ImGui.BeginDisabled(!config.SoundDps);
                    changed |= DpsSoundsBody(config);
                    ImGui.EndDisabled();
                    ImGui.EndDisabled();
                    ImGui.EndTabItem();
                }
                if(ImGui.BeginTabItem("Stats")) { changed |= Stats(); ImGui.EndTabItem(); } else statsResetStep = 0;
                ImGui.EndTabBar();
            }
            if(changed) plugin.Save();
        }

        // ---------------------------------------------------------------- stats

        private int statsResetStep;   // (the reset: 0 not asked, 1 asked once, 2 asked twice)

        private bool Stats() {
            var main = plugin.mainConfig;
            var changed = ImGui.Checkbox("Track stats (Tracked locally, never sent anywhere)##statson", ref main.StatsOn);
            if(ImGui.IsItemHovered()) PluginTip.Text("Off: nothing is counted.");
            if(ImGui.Button("Show stats##statsshow")) plugin.statsWindow.Toggle();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            switch(statsResetStep) {
                case 0:
                    if(ImGui.Button("Reset stats##statsreset")) statsResetStep = 1;
                    break;
                case 1:
                    ImGui.TextColored(new Vector4(1f, 0.75f, 0.3f, 1f), "Reset all your stats to 0?");
                    if(ImGui.Button("Yes, reset##statsreset1")) statsResetStep = 2;
                    ImGui.SameLine();
                    if(ImGui.Button("Cancel##statscancel1")) statsResetStep = 0;
                    break;
                default:
                    ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), "Are you really sure? This can't be undone.");
                    if(ImGui.Button("Reset everything##statsreset2")) { plugin.ResetStats(); statsResetStep = 0; Say("[Slappy & Grabby] stats reset."); }
                    ImGui.SameLine();
                    if(ImGui.Button("Cancel##statscancel2")) statsResetStep = 0;
                    break;
            }
            return changed;
        }

        // ---------------------------------------------------------------- consent

        private static readonly string[] ConsentModes = { "Dalamud Toast", "Centered Window" };
        private static readonly string[] ConsentSounds = { "None", "Sound 1", "Sound 2", "Sound 3", "Sound 4", "Sound 5", "Sound 6", "Sound 7", "Sound 8",
                                                           "Sound 9", "Sound 10", "Sound 11", "Sound 12", "Sound 13", "Sound 14", "Sound 15", "Sound 16" };

        internal static bool Consent(Settings config) {
            var mode = (int)config.ConsentNotifications;
            ImGui.TextUnformatted("Permission requests");
            ImGui.SetNextItemWidth(18 * ImGui.GetFontSize());
            var changed = ImGui.Combo("##permissionRequests", ref mode, ConsentModes, ConsentModes.Length);
            if(changed) config.ConsentNotifications = (Settings.ConsentDisplay)mode;
            if(config.ConsentNotifications == Settings.ConsentDisplay.DalamudToast)
                ImGui.TextDisabled("Closing a toast declines the request.");
            ImGui.TextUnformatted("Request sound");
            ImGui.SetNextItemWidth(18 * ImGui.GetFontSize());
            var sound = Math.Clamp(config.ConsentSound, 0, ConsentSounds.Length - 1);
            if(ImGui.Combo("##requestSound", ref sound, ConsentSounds, ConsentSounds.Length)) { config.ConsentSound = sound; changed = true; PlayConsentSound(sound); }
            if(ImGui.IsItemHovered()) PluginTip.Text("Plays as a request comes in.\nThe game's chat sounds, <se.1> to <se.16>. Picking one plays it.");
            ImGui.Separator();
            ImGui.TextUnformatted("Allow without asking");
            ImGui.TextDisabled("Defaults for players without overrides.");
            var denyX = ImGui.GetCursorPosX() + 2 * ImGui.GetFrameHeight() +
                ImGui.CalcTextSize("Undress").X + 4 * ImGui.GetStyle().ItemInnerSpacing.X;
            changed |= DefaultPermission("Hands", ref config.DefHandsOk, ref config.AutoDenyHands, denyX);
            changed |= DefaultPermission("Leash", ref config.DefLeashOk, ref config.AutoDenyLeash, denyX);
            changed |= DefaultPermission("Carry", ref config.DefCarryOk, ref config.AutoDenyCarry, denyX);
            changed |= DefaultPermission("Kiss", ref config.DefKissOk, ref config.AutoDenyKiss, denyX);
            changed |= DefaultPermission("Undress", ref config.DefUndressOk, ref config.AutoDenyUndress, denyX);
            changed |= DefaultPermission("DPS", ref config.DefDpsOk, ref config.AutoDenyDps, denyX);
            changed |= PermissionCheck("Touch##defconsent", PermissionIcon("Touch"), ref config.DefTouchOk);
            ConsentTip("Touch");
            return changed;
        }

        private static bool DefaultPermission(string name, ref bool allowed, ref bool deny, float denyX) {
            var changed = PermissionCheck(name + "##defconsent", PermissionIcon(name), ref allowed);
            ConsentTip(name);
            if(allowed) return changed;
            ImGui.SameLine(denyX);
            changed |= ImGui.Checkbox("Auto deny##autodeny" + name, ref deny);
            if(ImGui.IsItemHovered()) PluginTip.Text("Decline requests automatically without showing a prompt.");
            return changed;
        }

        // ---------------------------------------------------------------- grabbing

        private static bool Grab(Settings config) {
            var changed = ImGui.Checkbox("Crouch and kneel to reach##grabcrouch", ref config.GrabCrouchOn);
            ImGui.SameLine();
            ImGui.TextColored(new System.Numerics.Vector4(1f, 0.25f, 0.25f, 1f), "(Experimental)");
            ImGui.TextDisabled("A grab too low or too far for the arms: the body steps in, crouches\nor goes down on its knees to get there.");
            changed |= ImGui.Checkbox("Crouch and kneel to kiss##kisscrouch", ref config.KissCrouch);
            changed |= ImGui.Checkbox("Walk over to grab someone out of reach##grabapproach", ref config.GrabApproach);
            changed |= ImGui.Checkbox("Turn toward what you're grabbing##grabtwist", ref config.GrabTwist);
            changed |= ImGui.Checkbox("Ignore my hair##hairoff", ref config.HairOff);
            ImGui.TextDisabled("No one can grab or pull your hair - hands go to the head under it.");
            return changed;
        }

        // ---------------------------------------------------------------- DPS (the dynamic penetration system)

        // (the order they're listed in)
        private static readonly int[] DpsOrder = { 0, 2, 1 };
        private static readonly int[] DpsGoOrder = { 0, 2, 1, DpsTits, DpsLeftHand, DpsRightHand };

        internal bool Dps(Settings config) {
            var changed = false;
            ImGui.Spacing();
            if(SelfLalafell) {
                // (none of it for a Lalafell: nothing to set up, nothing shown)
                plugin.dpsPicking = -1;
                plugin.dpsPropOn = false;
                ImGui.TextDisabled("The dynamic penetration system isn't available to Lalafell.");
                return false;
            }
            // (top left: lining up on Give / Receive; top right: the configurations - your spots, the test prop)
            changed |= ImGui.Checkbox("Auto align", ref config.AutoAlign);
            ImGui.SameLine();
            const string configLabel = "DPS configurations";
            var configWidth = ImGui.CalcTextSize(configLabel).X + ImGui.GetStyle().FramePadding.X * 2;
            ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - configWidth));
            if(ImGui.Button(configLabel + "##dpsconfig")) plugin.dpsConfigWindow.Toggle();
            // with your target: yours into theirs (top), theirs into yours (bottom) - the same as the commands (not in GPose)
            if(!Client.IsGPosing) {
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), "With your target");
                ImGui.Separator();
                for(var role = 0; role < 2; role++) {
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(role == 0 ? "Top" : "Bot");
                    if(ImGui.IsItemHovered()) PluginTip.Text(role == 0 ? "Yours into your target's - /slappy top <spot>" : "Your target's into yours - /slappy bot <spot>");
                    foreach(var i in DpsGoOrder) {
                        ImGui.SameLine(i == DpsGoOrder[0] ? 50 * Scale : 0);
                        var goLabel = char.ToUpperInvariant(DpsNames[i][0]) + DpsNames[i][1..];
                        if(ImGui.Button($"{goLabel}##dpsgo{role}{i}", new Vector2(ImGui.CalcTextSize(goLabel).X + 16 * Scale, 0))) plugin.DpsCommand(i, role == 1);
                    }
                }
                if(ImGui.Button("Stop##dpsstop", new Vector2(70 * Scale, 0))) plugin.DpsStopAll();
                if(ImGui.IsItemHovered()) PluginTip.Text("Ends it - yours, and anyone's with you. Also: /slappy stop, or walking 5 m away.");
                ImGui.SameLine();
                ImGui.TextDisabled("Target a pair first. They're asked, unless they ticked DPS for you.");
                // (together without a DPS: just to come on each other)
                if(ImGui.Button("Group with target##cumgroup")) plugin.CumGroupToggle();
                if(ImGui.IsItemHovered()) PluginTip.Text("No DPS: you can come on each other - /slappy group");
                if(plugin.cumGroup.Count > 0) {
                    ImGui.SameLine();
                    if(ImGui.Button("Clear group##cumgroup")) plugin.CumGroupClear();
                    ImGui.SameLine();
                    ImGui.TextDisabled($"{plugin.cumGroup.Count} added");
                }
            }

            ImGui.Spacing();
            // (presets: all of it saved by name - loaded, deleted)
            changed |= plugin.DpsPresetsBar(Scale);
            changed |= DpsSections(config);
            DpsPose();
            return changed;
        }

        /// <summary>The DPS settings' dropdowns: the hands, sounds, jiggle, bulge, the mouth, the spots, faces, moans, knot,
        /// dangling - each lit while what it's about is going on.</summary>
        internal bool DpsSections(Settings config) {
            var changed = false;
            // (your hands' strokes - each its own dropdown, green while that hand's going)
            changed |= plugin.HandDpsSettings(config, Scale);
            if(dpsResetDone) { dpsResetDone = false; changed = true; }
            // (lit while they're in use: something in your pussy or butthole - or yours in someone's)
            var takingLow = TakingIn(0) || TakingIn(1);
            var givingLow = plugin.GivingIn(0) || plugin.GivingIn(1);
            var givingHand = plugin.GivingIn(DpsLeftHand) || plugin.GivingIn(DpsRightHand);
            var titsBusy = plugin.GivingIn(DpsTits);   // (yours between someone's breasts)   // (yours in a hand - someone's, or your own)
            // (what's going on with you now - which sounds are in use: their names lit)
            var handNow = givingHand || TakingIn(DpsLeftHand) || TakingIn(DpsRightHand);
            var titsNow = titsBusy || TakingIn(DpsTits);
            var mouthNow = TakingIn(2) || plugin.GivingIn(2) || plugin.LickingNow();
            var anyNow = takingLow || givingLow || handNow || titsNow || mouthNow;
            if(DpsSection(17, "Sounds###dpssounds", anyNow || plugin.ClimaxOn || plugin.SequenceOn, isNew: true)) {
                ImGui.Indent();
                changed |= DpsSoundsBody(config);
                ImGui.Unindent();
            }
            if(DpsSection(3, "Jiggle###dpsjiggle", takingLow || givingLow)) {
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
                changed |= plugin.ResetIcon("JigglePartStyle[0]", "JigglePartStyle[1]", "JigglePartStyle[2]");
                for(var j = 0; j < 3; j++) {
                    changed |= ImGui.Checkbox($"{JiggleNames[j]}##jiggle{j}", ref config.JiggleOn![j]);
                    ImGui.SameLine(110 * Scale);
                    ImGui.SetNextItemWidth(160 * Scale);
                    var percent = config.JiggleStrength![j] * 100f;
                    if(ImGui.SliderFloat($"##jigglestrength{j}", ref percent, 0f, JiggleMostOf(j) * 100f, "%.0f%%")) { config.JiggleStrength[j] = Math.Clamp(percent / 100f, 0f, JiggleMostOf(j)); changed = true; }
                    // (how this part jiggles)
                    ImGui.SameLine(0, 4 * Scale);
                    ImGui.SetNextItemWidth(90 * Scale);
                    var style = styles[j];
                    if(ImGui.Combo($"##jigglestyle{j}", ref style, JiggleStyleNames, JiggleStyleNames.Length)) { styles[j] = style; changed = true; }
                    changed |= plugin.ResetIcon($"JiggleOn[{j}]", $"JiggleStrength[{j}]", $"JigglePartStyle[{j}]");
                }
                changed |= ImGui.Checkbox("Body##react", ref config.ReactOn);
                ImGui.SameLine(110 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var reactPercent = config.ReactStrength * 100f;
                if(ImGui.SliderFloat("##reactstrength", ref reactPercent, 0f, 300f, "%.0f%%")) { config.ReactStrength = Math.Clamp(reactPercent / 100f, 0f, 3f); changed = true; }
                changed |= plugin.ResetIcon("ReactOn", "ReactStrength");
                ImGui.Unindent();
            }
            if(DpsSection(4, "Bulge###dpsbulge", takingLow)) {
                ImGui.Indent();
                const int belly = 3;
                changed |= ImGui.Checkbox($"{JiggleNames[belly]}##jiggle{belly}", ref config.JiggleOn![belly]);
                ImGui.SameLine(110 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var bellyPercent = config.JiggleStrength![belly] * 100f;
                if(ImGui.SliderFloat($"##jigglestrength{belly}", ref bellyPercent, 0f, JiggleMostOf(belly) * 100f, "%.0f%%")) { config.JiggleStrength[belly] = Math.Clamp(bellyPercent / 100f, 0f, JiggleMostOf(belly)); changed = true; }
                changed |= plugin.ResetIcon("JiggleOn[3]", "JiggleStrength[3]");
                // (the belly: from how deep in it starts, to how deep it's all the way)
                var depthFrom = config.BellyDepthFrom * 100f;
                var depthTo = config.BellyDepthTo * 100f;
                ImGui.SetCursorPosX(110 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("##bellyfrom", ref depthFrom, 0f, BellyDeepest * 100f, "%.0f cm")) { config.BellyDepthFrom = Math.Clamp(depthFrom / 100f, 0f, BellyDeepest); if(config.BellyDepthTo < config.BellyDepthFrom + 0.01f) config.BellyDepthTo = MathF.Min(config.BellyDepthFrom + 0.01f, BellyDeepest); changed = true; }
                ImGui.SameLine(0, 4 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("Depth##bellyto", ref depthTo, 0f, BellyDeepest * 100f, "%.0f cm")) { config.BellyDepthTo = Math.Clamp(depthTo / 100f, 0f, BellyDeepest); if(config.BellyDepthFrom > config.BellyDepthTo - 0.01f) config.BellyDepthFrom = MathF.Max(config.BellyDepthTo - 0.01f, 0f); changed = true; }
                changed |= plugin.ResetIcon("BellyDepthFrom", "BellyDepthTo");
                ImGui.Unindent();
            }
            // (the mouth's own: lit while something's in yours - not while it's on a pussy)
            var mouthBusy = TakingIn(2) && !plugin.LickingNow();
            if(DpsSection(5, "Blowjob###dpsblowjob", mouthBusy)) {
                ImGui.Indent();
                // (the head bobbing on it by itself: how fast, from how far in to how far)
                changed |= ImGui.Checkbox("Head bobbing##oralbob", ref config.OralBob);
                if(ImGui.IsItemHovered()) PluginTip.Text("Your head bobs back and forth on it by itself - on a penis. Your setting: pairs see your head bob as you set it.");
                if(!config.OralBob) ImGui.BeginDisabled();
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var bobSpeed = Math.Clamp(config.OralBobSpeed, 10f, 120f);
                if(ImGui.SliderFloat("##oralbobspeed", ref bobSpeed, 10f, 120f, "%.0f a minute")) { config.OralBobSpeed = Math.Clamp(bobSpeed, 10f, 120f); changed = true; }
                changed |= plugin.ResetIcon("OralBob", "OralBobSpeed");
                var bobFrom = config.OralBobFrom * 100f;
                var bobTo = config.OralBobTo * 100f;
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("##oralbobfrom", ref bobFrom, 2f, 95f, "%.0f%%")) { config.OralBobFrom = Math.Clamp(bobFrom / 100f, 0.02f, 0.93f); if(config.OralBobTo < config.OralBobFrom + 0.02f) config.OralBobTo = MathF.Min(config.OralBobFrom + 0.02f, 0.95f); changed = true; }
                ImGui.SameLine(0, 4 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("Depth##oralbobto", ref bobTo, 2f, 95f, "%.0f%%")) { config.OralBobTo = Math.Clamp(bobTo / 100f, 0.04f, 0.95f); if(config.OralBobFrom > config.OralBobTo - 0.02f) config.OralBobFrom = MathF.Max(config.OralBobTo - 0.02f, 0.02f); changed = true; }
                changed |= plugin.ResetIcon("OralBobFrom", "OralBobTo");
                if(!config.OralBob) ImGui.EndDisabled();
                // (the mouth: the face goes with it)
                changed |= ImGui.Checkbox("Mouth opens##mouthopens", ref config.MouthOpens);
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                // (how wide: 100% as the shape was made - kept as the jaw's degrees, 18 to the 100%)
                var openPercent = Math.Clamp(config.MouthJaw / 18f, 0.25f, 2f) * 100f;
                if(ImGui.SliderFloat("##mouthjaw", ref openPercent, 25f, 200f, "%.0f%%")) { config.MouthJaw = Math.Clamp(openPercent / 100f, 0.25f, 2f) * 18f; changed = true; }
                changed |= plugin.ResetIcon("MouthOpens", "MouthJaw");
                changed |= ImGui.Checkbox("Throat bulge##throaton", ref config.ThroatOn);
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var throatPercent = config.ThroatStrength * 100f;
                if(ImGui.SliderFloat("##throatstrength", ref throatPercent, 0f, 300f, "%.0f%%")) { config.ThroatStrength = Math.Clamp(throatPercent / 100f, 0f, 3f); changed = true; }
                changed |= plugin.ResetIcon("ThroatOn", "ThroatStrength");
                // (the throat: from how deep in it starts, to how deep it's all the way - its own, not the belly's)
                var throatFrom = config.ThroatDepthFrom * 100f;
                var throatTo = config.ThroatDepthTo * 100f;
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("##throatfrom", ref throatFrom, 0f, ThroatDeepest * 100f, "%.0f cm")) { config.ThroatDepthFrom = Math.Clamp(throatFrom / 100f, 0f, ThroatDeepest); if(config.ThroatDepthTo < config.ThroatDepthFrom + 0.01f) config.ThroatDepthTo = MathF.Min(config.ThroatDepthFrom + 0.01f, ThroatDeepest); changed = true; }
                ImGui.SameLine(0, 4 * Scale);
                ImGui.SetNextItemWidth(78 * Scale);
                if(ImGui.SliderFloat("Depth##throatto", ref throatTo, 0f, ThroatDeepest * 100f, "%.0f cm")) { config.ThroatDepthTo = Math.Clamp(throatTo / 100f, 0f, ThroatDeepest); if(config.ThroatDepthFrom > config.ThroatDepthTo - 0.01f) config.ThroatDepthFrom = MathF.Max(config.ThroatDepthTo - 0.01f, 0f); changed = true; }
                changed |= plugin.ResetIcon("ThroatDepthFrom", "ThroatDepthTo");
                ImGui.Unindent();
            }
            // (your mouth on a pussy: the head licks by itself - lit while it's on one)
            // (between the breasts: lit while a shaft's between yours)
            if(DpsSection(16, "Titjob###dpstitjob", TakingIn(DpsTits), isNew: true)) {
                ImGui.Indent();
                ImGui.SetNextItemWidth(160 * Scale);
                var titsMove = Math.Clamp(config.TitsMove, 0f, 2f) * 100f;
                if(ImGui.SliderFloat("Breast movement##titsmove", ref titsMove, 0f, 200f, "%.0f%%")) { config.TitsMove = Math.Clamp(titsMove / 100f, 0f, 2f); changed = true; }
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.TitsMove = 0.5f; changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "How far your breasts go up and down it", ("Reset to 50%", "RMB"));
                changed |= plugin.ResetIcon("TitsMove");
                changed |= ImGui.Checkbox("Mirror tits##titsmirror", ref config.TitsMirror);
                if(ImGui.IsItemHovered()) PluginTip.Text("One goes up as the other goes down.");
                changed |= plugin.ResetIcon("TitsMirror");
                changed |= ImGui.Checkbox("Crouch to the shaft##titscrouch", ref config.TitsCrouch);
                if(ImGui.IsItemHovered()) PluginTip.Text("As it starts you go down so your chest is at the shaft.\nHold the crouch key and scroll to adjust.");
                changed |= plugin.ResetIcon("TitsCrouch");
                ImGui.SetNextItemWidth(160 * Scale);
                var titsBob = Math.Clamp(config.TitsBob, 0f, 3f) * 100f;
                if(ImGui.SliderFloat("Body bob##titsbob", ref titsBob, 0f, 300f, "%.0f%%")) { config.TitsBob = Math.Clamp(titsBob / 100f, 0f, 3f); changed = true; }
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.TitsBob = 0.25f; changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "How much your body bobs with them", ("Reset to 25%", "RMB"));
                changed |= plugin.ResetIcon("TitsBob");
                ImGui.SetNextItemWidth(160 * Scale);
                var titsDepth = Math.Clamp(config.TitsDepth, -0.1f, 0.04f) * 100f;
                if(ImGui.SliderFloat("Depth##titsdepth", ref titsDepth, -10f, 4f, "%.1f cm")) { config.TitsDepth = Math.Clamp(titsDepth / 100f, -0.1f, 0.04f); changed = true; }
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.TitsDepth = 0f; changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "How deep between them it sits: more, closer to your chest", ("Reset to 0", "RMB"));
                changed |= plugin.ResetIcon("TitsDepth");
                ImGui.Unindent();
            }
            if(DpsSection(15, "Licking (pussy, rimjob)###dpslicking", plugin.LickingNow(), isNew: true)) {
                ImGui.Indent();
                changed |= ImGui.Checkbox("Licks##orallick", ref config.OralLick);
                if(ImGui.IsItemHovered()) PluginTip.Text("Your head licks up and down by itself on a pussy (no penis showing).");
                if(!config.OralLick) ImGui.BeginDisabled();
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var lickSpeed = Math.Clamp(config.OralLickSpeed, 10f, 150f);
                if(ImGui.SliderFloat("##orallickspeed", ref lickSpeed, 10f, 150f, "%.0f a minute")) { config.OralLickSpeed = Math.Clamp(lickSpeed, 10f, 150f); changed = true; }
                changed |= plugin.ResetIcon("OralLick", "OralLickSpeed");
                // (each lick this long: kept in m - the lips sweep half of it, the head nodding)
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var lickLength = Math.Clamp(config.OralLickLength, 0.01f, 0.1f) * 100f;
                if(ImGui.SliderFloat("Length##orallicklength", ref lickLength, 1f, 10f, "%.0f cm")) { config.OralLickLength = Math.Clamp(lickLength / 100f, 0.01f, 0.1f); changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Text("How long each lick is. The head nods and the body rocks a little, so the lips move up and down across the clit by a quarter of this.");
                changed |= plugin.ResetIcon("OralLickLength");
                changed |= ImGui.Checkbox("Tongue out##oraltongue", ref config.OralTongue);
                ImGui.SameLine(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var lickPercent = Math.Clamp(config.OralLickVolume, 0f, 2f) * 100f;
                if(ImGui.SliderFloat("Lick sounds##orallickvolume", ref lickPercent, 0f, 200f, "%.0f%%")) { config.OralLickVolume = Math.Clamp(lickPercent / 100f, 0f, 2f); changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Text("How loud the licks are. Higher = louder, Lower = quieter.");
                changed |= plugin.ResetIcon("OralTongue", "OralLickVolume");
                if(!config.OralLick) ImGui.EndDisabled();
                // (how close the mouth gets - each its own: a pussy, a rimjob; whether it licks by itself or not)
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var gapFront = Math.Clamp(config.OralLickGap, -20f, 20f);
                if(ImGui.SliderFloat("Distance, pussy##orallickgap", ref gapFront, -20f, 20f, "%.1f cm")) { config.OralLickGap = Math.Clamp(gapFront, -20f, 20f); changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Your mouth further off her pussy, or (below 0) pressed in closer", ("Reset to 0", "RMB"));
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.OralLickGap = 0f; changed = true; }
                changed |= plugin.ResetIcon("OralLickGap");
                ImGui.SetCursorPosX(130 * Scale);
                ImGui.SetNextItemWidth(160 * Scale);
                var gapBehind = Math.Clamp(config.OralRimGap, -20f, 20f);
                if(ImGui.SliderFloat("Distance, anus##oralrimgap", ref gapBehind, -20f, 20f, "%.1f cm")) { config.OralRimGap = Math.Clamp(gapBehind, -20f, 20f); changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Your mouth further off their anus in a rimjob, or (below 0) pressed in closer", ("Reset to 0", "RMB"));
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.OralRimGap = 0f; changed = true; }
                changed |= plugin.ResetIcon("OralRimGap");
                ImGui.Unindent();
            }
            // (the butthole, the pussy: they open round it - each lit while something's in it)
            changed |= HoleHeader(6, "Anus###dpsbutthole", 1, ref config.ButtholeOpens, ref config.ButtholeStrength, ref config.ButtholeGapes, config);
            changed |= HoleHeader(7, "Pussy###dpspussy", 0, ref config.PussyOpens, ref config.PussyStrength, ref config.PussyGapes, null, config);
            if(DpsSection(8, "Facial expressions###dpsfaces", takingLow || givingLow || plugin.GivingIn(2) || givingHand || titsBusy, isNew: true)) {
                ImGui.Indent();
                changed |= plugin.DrawFaces();
                ImGui.Unindent();
            }
            if(DpsSection(10, "Knot (Experimental)###dpsknot", takingLow)) {
                ImGui.Indent();
                changed |= plugin.DrawKnot();
                ImGui.Unindent();
            }
            if(DpsSection(14, "Climax###dpsclimax", plugin.ClimaxOn, isNew: true)) {
                ImGui.Indent();
                changed |= ImGui.Checkbox("Enable Climax UI##climaxui", ref config.ClimaxUi);
                if(ImGui.IsItemHovered()) PluginTip.Show("Heart button", "Cum, settings, clean up and push out.", ("Adjust DPS speed", "Wheel"));
                changed |= plugin.ResetIcon("ClimaxUi");
                ImGui.SameLine();
                changed |= ImGui.Checkbox("Hide with UI##heartuihide", ref plugin.mainConfig.HeartHideWithUi);
                if(ImGui.IsItemHovered()) PluginTip.Text("Hidden along with the game's own UI. Off: it stays up.");
                changed |= plugin.ResetIconMine("HeartHideWithUi");
                if(!config.ClimaxUi) ImGui.BeginDisabled();
                ImGui.SetNextItemWidth(220 * Scale);
                var heartSize = (int)MathF.Round(config.HeartScale * 100f);
                if(ImGui.SliderInt("Climax UI Size##climaxui", ref heartSize, 50, 200, "%d%%")) { config.HeartScale = Math.Clamp(heartSize / 100f, 0.5f, 2f); changed = true; }
                changed |= plugin.ResetIcon("HeartScale");
                ImGui.SetNextItemWidth(220 * Scale);
                var heartOpacity = (int)MathF.Round(config.HeartOpacity * 100f);
                if(ImGui.SliderInt("Climax UI Opacity##climaxui", ref heartOpacity, 10, 100, "%d%%")) { config.HeartOpacity = Math.Clamp(heartOpacity / 100f, 0.1f, 1f); changed = true; }
                changed |= plugin.ResetIcon("HeartOpacity");
                if(!config.ClimaxUi) ImGui.EndDisabled();
                ImGui.Unindent();
            }
            if(DpsSection(18, "Liquids###dpsliquids", plugin.SquirtBusy || plugin.MilkBusy, isNew: true)) {
                ImGui.Indent();
                // (where the milk comes out - clicked on a nipple, the other mirrored)
                if(ImGui.Button(plugin.fluidPicking == 2 ? "Picking... (Esc: cancel)##liqnipple" : "Pick nipple spot##liqnipple")) plugin.fluidPicking = plugin.fluidPicking == 2 ? 0 : 2;
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "The same spot applies to both sides. Defaults to the breast tips.", ("Select a nipple", "LMB"));
                if(config.MilkSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##liqnipple")) { config.MilkSpotSet = false; changed = true; } }
                ImGui.SetNextItemWidth(160 * Scale);
                var milkThick = Math.Clamp(config.MilkThickness, 0.3f, 6f) * 100f;
                if(ImGui.SliderFloat("Milk thickness##milkthick", ref milkThick, 30f, 600f, "%.0f%%")) { config.MilkThickness = Math.Clamp(milkThick / 100f, 0.3f, 6f); changed = true; }
                changed |= plugin.ResetIcon("MilkThickness");
                changed |= ImGui.Checkbox("Drip milk during titjob##milkdrips", ref config.MilkDrips);
                if(ImGui.IsItemHovered()) PluginTip.Text("Your nipples drip milk while your breasts are round a shaft.");
                changed |= plugin.ResetIcon("MilkDrips");
                changed |= ImGui.Checkbox("Drip milk during penetration##milkdripsdps", ref config.MilkDripsDps);
                if(ImGui.IsItemHovered()) PluginTip.Text("Half a minute into any DPS using your mouth, anus, pussy or penis, your nipples start dripping milk - till it's over.");
                changed |= plugin.ResetIcon("MilkDripsDps");
                changed |= ImGui.Checkbox("Breast milk squirt climax##lactateclimax", ref config.LactateOnClimax);
                if(ImGui.IsItemHovered()) PluginTip.Text("Coming makes your breasts squirt milk - and the heart gets a Shoot milk button beside Cum / Squirt\n(those two on their own don't bring milk).");
                changed |= plugin.ResetIcon("LactateOnClimax");
                // (where squirting and the drips come out - clicked on your pussy)
                if(ImGui.Button(plugin.fluidPicking == 1 ? "Picking... (Esc: cancel)##liqpussy" : "Pick pussy liquid spot##liqpussy")) plugin.fluidPicking = plugin.fluidPicking == 1 ? 0 : 1;
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Defaults to the vaginal opening in Configure Holes.", ("Select origin on body", "LMB"));
                if(config.SquirtSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##liqpussy")) { config.SquirtSpotSet = false; changed = true; } }
                ImGui.SetNextItemWidth(160 * Scale);
                var pussyThick = Math.Clamp(config.SquirtThickness, 0.3f, 6f) * 100f;
                if(ImGui.SliderFloat("Pussy liquid thickness##squirtthick", ref pussyThick, 30f, 600f, "%.0f%%")) { config.SquirtThickness = Math.Clamp(pussyThick / 100f, 0.3f, 6f); changed = true; }
                changed |= plugin.ResetIcon("SquirtThickness");
                changed |= ImGui.Checkbox("Pussy drip##pussydrips", ref config.PussyDrips);
                if(ImGui.IsItemHovered()) PluginTip.Text("Fingered for half a minute, your pussy starts dripping - till the fingers are out.");
                changed |= plugin.ResetIcon("PussyDrips");
                changed |= ImGui.Checkbox("Pussy squirt climax##squirtclimax", ref config.SquirtOnClimax);
                if(ImGui.IsItemHovered()) PluginTip.Text("With a pussy: coming makes you squirt - a stream, or bursting round what's in it.");
                changed |= plugin.ResetIcon("SquirtOnClimax");
                ImGui.TextDisabled(plugin.EditingAnActor ? "This actor's - only on your screen." : "Your pairs see them within 8 m of you.");
                plugin.DrawFluidSpots();   // (the picked spots shown while this is open)
                ImGui.Unindent();
            }
            if(DpsSection(12, "Cum###dpscum", plugin.DripTestBusy || plugin.ClimaxOn || takingLow || givingLow || givingHand || plugin.GivingIn(2) || titsBusy)) {   // (lit: your holes used, yours stroked or sucked - not while you stroke or suck someone)
                ImGui.Indent();
                changed |= CumSettings(config);
                ImGui.Unindent();
            }
            if(DpsSection(13, "Penis###dpspenis", plugin.ClimaxOn)) {
                ImGui.Indent();
                changed |= PenisSettings(config);
                ImGui.Unindent();
            }
            if(DpsSection(11, "Dangling limbs###dpsdangle", false)) {
                ImGui.Indent();
                changed |= ImGui.Checkbox("Perma Dangle##dpspermadangle", ref config.PermaDangle);
                if(ImGui.IsItemHovered()) PluginTip.Text("Your loose limbs stay on: STOP ALL and /slappy stop leave them be.");
                changed |= plugin.ResetIcon("PermaDangle");
                changed |= plugin.DrawDangleParts(110f);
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
        internal static readonly Vector4 SoundLit = new(1f, 0.55f, 0.82f, 1f);

        /// <summary>A dropdown inside a section - its name lit while it's in use.</summary>
        private static bool LitTreeNode(string label, bool lit) {
            if(lit) ImGui.PushStyleColor(ImGuiCol.Text, SoundLit);
            var open = ImGui.TreeNode(label);
            if(lit) ImGui.PopStyleColor();
            return open;
        }

        /// <summary>One of the DPS settings' sections: its bar (lit while in use) - or, the window showing one at a time,
        /// whether it's the one picked.</summary>
        internal bool DpsSection(int index, string label, bool lit, Vector4? litColour = null, bool isNew = false) {
            if(index is >= 0 and < 20) dpsSectionLit[index] = lit;
            if(dpsDetail >= 0) return index == dpsDetail;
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
            if(open && plugin.DpsSectionHasReset(index)) {
                var back = ImGui.GetCursorScreenPos();
                var same = plugin.DpsSectionIsDefault(index);
                const string word = "Reset";
                var h = barMax.Y - barMin.Y - 4 * Scale;
                var w = ImGui.CalcTextSize(word).X + 20 * Scale;
                var right = barMax.X - (isNew ? ImGui.CalcTextSize("NEW!").X + ImGui.GetStyle().FramePadding.X * 3 : ImGui.GetStyle().FramePadding.X);
                ImGui.SetCursorScreenPos(new Vector2(right - w, barMin.Y + 2 * Scale));
                ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, h / 2);
                ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10 * Scale, 0));
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0f, 0f, 0f, 0.35f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.85f, 0.3f, 0.6f, 0.9f));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.95f, 0.4f, 0.7f, 1f));
                ImGui.BeginDisabled(same);
                if(ImGui.Button($"{word}##dpsreset{index}", new Vector2(w, h))) { plugin.DpsSectionReset(index); dpsResetDone = true; }
                ImGui.EndDisabled();
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text(same ? "Everything in here is as it comes" : "Everything in here back to as it comes");
                ImGui.PopStyleColor(3);
                ImGui.PopStyleVar(2);
                ImGui.SetCursorScreenPos(back);
            }
            return open;
        }

        private Vector3? cumColourEdit;   // (the colour being picked - put on once it's let go of: each new colour is a new model)

        /// <summary>The Cum dropdown: its colour, glow, how solid, how thick - and the test, dripping out of a spot.</summary>
        private bool CumSettings(Settings config) {
            var changed = false;
            changed |= ImGui.Checkbox("Cum##cumon", ref plugin.mainConfig.CumOn);
            if(ImGui.IsItemHovered()) PluginTip.Text("Off: no cum shown at all - yours or anyone's. Only on your screen.");
            changed |= plugin.ResetIconMine("CumOn");
            ImGui.BeginDisabled(!plugin.mainConfig.CumOn);
            var colour = cumColourEdit ?? config.CumColor;
            ImGui.SetNextItemWidth(220 * Scale);
            if(ImGui.ColorEdit3("Colour##cum", ref colour, ImGuiColorEditFlags.NoInputs)) cumColourEdit = colour;
            if(cumColourEdit is { } picked && !ImGui.IsItemActive() && !ImGui.IsPopupOpen("##cumpicker", ImGuiPopupFlags.AnyPopupId)) {
                config.CumColor = picked;
                cumColourEdit = null;
                changed = true;
            }
            if(plugin.ResetIcon("CumColor")) { cumColourEdit = null; changed = true; }
            // (ropes only, or droplets with them)
            ImGui.SetNextItemWidth(220 * Scale);
            var style = config.CumDroplets ? 1 : 0;
            if(ImGui.Combo("Style##cum", ref style, CumStyleNames, CumStyleNames.Length)) { config.CumDroplets = style == 1; changed = true; }
            changed |= plugin.ResetIcon("CumDroplets");
            ImGui.SetNextItemWidth(220 * Scale);
            var shape = config.CumSplats ? 1 : 0;
            if(ImGui.Combo("Shape##cum", ref shape, CumShapeNames, CumShapeNames.Length)) { config.CumSplats = shape == 1; changed = true; }
            changed |= plugin.ResetIcon("CumSplats");
            ImGui.SetNextItemWidth(220 * Scale);
            var thick = (int)MathF.Round(config.CumThickness * 100f);
            if(ImGui.SliderInt("Thickness##cum", ref thick, 40, 200, "%d%%")) { config.CumThickness = Math.Clamp(thick / 100f, 0.4f, 2f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How big the drops and drips are.");
            changed |= plugin.ResetIcon("CumThickness");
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
            changed |= plugin.ResetIcon("CumRopeThickMin", "CumRopeThickMax");
            ImGui.SetNextItemWidth(220 * Scale);
            var amountPercent = (int)MathF.Round(config.CumAmount * 100f);
            if(ImGui.SliderInt("Amount##cum", ref amountPercent, 25, 300, "%d%%")) { config.CumAmount = Math.Clamp(amountPercent / 100f, 0.25f, 3f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How much comes out.");
            changed |= plugin.ResetIcon("CumAmount");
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
            changed |= plugin.ResetIcon("CumDistanceMin", "CumDistanceMax");
            ImGui.SetNextItemWidth(220 * Scale);
            var spreadPercent = (int)MathF.Round(config.CumSpread * 100f);
            if(ImGui.SliderInt("Spread##cum", ref spreadPercent, 0, 100, "%d%%")) { config.CumSpread = Math.Clamp(spreadPercent / 100f, 0f, 1f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How scattered the shots are - each one aimed its own way, the strands snaking.");
            changed |= plugin.ResetIcon("CumSpread");
            if(ImGui.Checkbox("Eyes react to cum inside them##cum", ref config.CumEyeClose)) changed = true;
            if(ImGui.IsItemHovered()) PluginTip.Text("Landing on or by an eye shuts that eye.");
            changed |= plugin.ResetIcon("CumEyeClose");
            ImGui.SameLine();
            ImGui.BeginDisabled(plugin.KeptCount == 0);
            if(ImGui.Button("Clean up##cum")) plugin.CleanUpCum();
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            return changed;
        }

        private static readonly string[] CumStyleNames = { "Ropes", "Ropes+Droplets" };
        private static readonly string[] CumShapeNames = { "Smooth", "Splats" };

        private static readonly string[] CageSquirtStyles = { "Stream", "Splash" };

        /// <summary>The Penis dropdown - and at its bottom, the cages set up.</summary>
        private bool PenisSettings(Settings config) {
            var changed = PenisSettingsBody(config);
            if(!plugin.EditingAnActor && ImGui.TreeNode("Cage Setup##cagesetup")) {
                if(SelfActor() is { } me && plugin.CageOf(me.Address) is { } cage)
                    ImGui.TextDisabled($"In a cage: {(cage.Item != 0 && plugin.wearableNames != null && plugin.wearableNames.TryGetValue(cage.Item, out var n) ? n : "set up")} - shots and drips from its hole.");
                changed |= ImGui.Checkbox("Squirt in cages##cagesquirt", ref config.CageSquirt);
                if(ImGui.IsItemHovered()) PluginTip.Text("Coming in a cage: it squirts out of the cage's hole instead of cum.");
                changed |= plugin.ResetIcon("CageSquirt");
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
            if(ImGui.Checkbox(plugin.EditingAnActor ? "It has a penis##ihavepenis" : "I have a penis##ihavepenis", ref config.IHavePenis)) {
                if(config.IHavePenis) config.IHavePussy = false;   // (the two: one or the other)
                changed = true;
            }
            if(ImGui.IsItemHovered()) PluginTip.Text("Always counted as having one, even if it isn't found on the body.\nOff: found on the body as usual.");
            changed |= plugin.ResetIcon("IHavePenis");
            ImGui.SameLine(column);
            changed |= ImGui.Checkbox("Dynamic penis##penisrests", ref config.PenisRests);
            if(ImGui.IsItemHovered()) PluginTip.Text("Goes soft when left alone, hard when touched.");
            changed |= plugin.ResetIcon("PenisRests");
            changed |= ImGui.Checkbox("Perma soft##penispermasoft", ref config.PenisPermaSoft);
            if(ImGui.IsItemHovered()) PluginTip.Text("Stays soft always - touched, used, whatever happens.");
            changed |= plugin.ResetIcon("PenisPermaSoft");
            ImGui.SameLine(column);
            changed |= ImGui.Checkbox("Penis physics##penisphysicson", ref config.PenisPhysicsOn);
            if(ImGui.IsItemHovered()) PluginTip.Text("Swings and bounces as you move - a little when hard, more when soft.");
            changed |= plugin.ResetIcon("PenisPhysicsOn");
            // (which one you wear - read off your body, looked at again now: only its opening shown)
            // (an actor's settings shown: its body's, not yours)
            var theirs = plugin.EditingAnActor;
            var whose = theirs ? plugin.HoleActor : SelfActor()?.Address ?? 0;
            var mode = whose != 0 ? plugin.PenisModeOf(whose) : PenisNone;
            if(whose != 0) plugin.RequestSkin(whose);
            ImGui.TextUnformatted(theirs
                ? mode switch { PenisErect => "It has an erect penis on.", PenisFlaccid => "It has a flaccid penis on.", _ => "No penis on it - taking it, it won't shoot." }
                : mode switch { PenisErect => "You have an erect penis on.", PenisFlaccid => "You have a flaccid penis on.", _ => "No penis on - taking it, you won't shoot." });
            if(mode == PenisNone) return changed;   // (the ticks above still saved - "I have a penis" matters most just now)
            if(mode == PenisErect) {
                changed |= ImGui.Checkbox("Goes soft after cumming after##penissoftens", ref config.PenisSoftens);
                if(ImGui.IsItemHovered()) PluginTip.Text("Still stroked, it only goes half soft - and 10-20 s after that it firms up again. /slappy soft | hard | penis 0-100 to set it yourself.");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(90 * Scale);
                var cums = config.PenisSoftAfterCums;
                if(ImGui.InputInt("##penissoftcums", ref cums)) { config.PenisSoftAfterCums = Math.Clamp(cums, 1, 10); changed = true; }
                changed |= plugin.ResetIcon("PenisSoftens", "PenisSoftAfterCums");
                ImGui.SameLine();
                ImGui.TextUnformatted(config.PenisSoftAfterCums == 1 ? "time" : "times");
                if(config.PenisRests) {
                    ImGui.SetNextItemWidth(220 * Scale);
                    changed |= ImGui.SliderFloat("Stays hard for##penisstays", ref config.PenisStaysHard, 0.5f, 30f, "%.1f minutes");
                    if(ImGui.IsItemHovered()) PluginTip.Text("Left alone this long, it starts to go soft. Touching, stroking or slapping it firms it up again.");
                    changed |= plugin.ResetIcon("PenisStaysHard");
                }
                if(ImGui.TreeNode("Perma Soft Penis settings##penissoftset")) {
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Toward the tummy##penisup", ref config.PenisSwingUp, 0f, 180f, "%.0f\u00b0");
                if(ImGui.IsItemHovered()) PluginTip.Text("How far toward your upper body it may go, off where it'd point hard - standing or lying.");
                changed |= plugin.ResetIcon("PenisSwingUp");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Toward the legs##penisdown", ref config.PenisSwingDown, 0f, 180f, "%.0f\u00b0");
                if(ImGui.IsItemHovered()) PluginTip.Text("How far down toward your legs it may go, off where it'd point hard.");
                changed |= plugin.ResetIcon("PenisSwingDown");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Left / right##penisside", ref config.PenisSwingSides, 0f, 180f, "%.0f\u00b0");
                if(ImGui.IsItemHovered()) PluginTip.Text("How far to your left or right it may go, off where it'd point hard.");
                changed |= plugin.ResetIcon("PenisSwingSides");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Offset out / in##penissoftout", ref config.PenisSoftOut, -5f, 5f, "%.2f cm");
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Soft: moves it out from your body (+) or in (-).", ("Type a number", "Ctrl + LMB"));
                changed |= plugin.ResetIcon("PenisSoftOut");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Offset up / down##penissoftup", ref config.PenisSoftUp, -5f, 5f, "%.2f cm");
                if(ImGui.IsItemHovered()) PluginTip.Show(null, "Soft: moves it up (+) or down (-).", ("Type a number", "Ctrl + LMB"));
                changed |= plugin.ResetIcon("PenisSoftUp");
                ImGui.TreePop();
                }
            }
            if(ImGui.TreeNode("Balls##ballsset")) {
            changed |= ImGui.Checkbox("Ball physics##ballphysics", ref config.BallPhysics);
            if(ImGui.IsItemHovered()) PluginTip.Text("They swing as you move and droop toward the ground lying down or bent over.");
            changed |= plugin.ResetIcon("BallPhysics");
            if(config.BallPhysics) {
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Droop##balldroop", ref config.BallDroop, 0f, 100f, "%.0f%%");
                if(ImGui.IsItemHovered()) PluginTip.Text("How far they fall toward the ground when you lie down or bend over.");
                changed |= plugin.ResetIcon("BallDroop");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Droop limit##balldroopmost", ref config.BallDroopMost, 0f, 120f, "%.0f\u00b0");
                if(ImGui.IsItemHovered()) PluginTip.Text("The furthest they may go off where they'd normally hang.");
                changed |= plugin.ResetIcon("BallDroopMost");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Hang lower when soft##balllower", ref config.BallLower, 0f, 3f, "%.1f cm");
                changed |= plugin.ResetIcon("BallLower");
            }
            changed |= ImGui.Checkbox("Draw in after cumming##ballsshrink", ref config.BallsShrink);
            if(ImGui.IsItemHovered()) PluginTip.Text("Back to normal after 3 minutes.");
            changed |= plugin.ResetIcon("BallsShrink");
            ImGui.TreePop();
            }
            if(!ImGui.TreeNode(mode == PenisFlaccid ? "Tip opening (flaccid)###penistip" : "Tip opening (erect)###penistip")) return changed;
            plugin.penisSettingsSeenAt = Environment.TickCount64;   // (its marker: only while this is open)
            // (the very end: clicked on your model - where drips come out)
            var tipSet = mode == PenisFlaccid ? config.PenisTipSetF : config.PenisTipSet;
            // (an actor's settings shown: picked on the actor, into its own)
            if(ImGui.Button(plugin.penisTipPicking ? (theirs ? "Click the tip on the actor...##picktip" : "Click the tip on your character...##picktip") : tipSet ? "Pick the tip again##picktip" : "Pick the tip##picktip")) {
                plugin.penisTipPicking = !plugin.penisTipPicking;
                plugin.penisTipFor = theirs ? plugin.HoleActor : 0;
            }
            if(ImGui.IsItemHovered()) PluginTip.Show(null, "Select the tip to set the drip origin (blue dot).", (theirs ? "Pick on actor" : "Pick on your character", "LMB"));
            ImGui.SameLine();
            if(mode == PenisFlaccid) { if(tipSet && ImGui.Button("Clear##cleartip")) { config.PenisTipSetF = false; changed = true; } }
            else if(ImGui.Button("Default##cleartip")) { config.PenisTip = Settings.DefaultPenisTip; config.PenisTipSet = true; changed = true; }
            ImGui.TextDisabled("Drip after cumming, moved from the tip (blue dot):");
            ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Along##driptip", ref config.DripTipAlong, -5f, 5f, "%.1f cm");
            changed |= plugin.ResetIcon("DripTipAlong");
            ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Down / up##driptip", ref config.DripTipUp, -3f, 3f, "%.1f cm");
            changed |= plugin.ResetIcon("DripTipUp");
            ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Left / right##driptip", ref config.DripTipSide, -3f, 3f, "%.1f cm");
            changed |= plugin.ResetIcon("DripTipSide");
            if(ImGui.Button("Reset##driptip")) { config.DripTipAlong = 1.5f; config.DripTipUp = -0.8f; config.DripTipSide = -0.2f; changed = true; }
            ImGui.Separator();
            ImGui.TextDisabled("Where the shots come out (pink dot):");
            changed |= ImGui.Checkbox("Show it##cumtip", ref config.CumShowTip);
            if(ImGui.IsItemHovered()) PluginTip.Text("A pink dot where the shots come out - with a line the way they go. Only while this is open.");
            changed |= plugin.ResetIcon("CumShowTip");
            if(mode == PenisFlaccid) {
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Along##cumtipf", ref config.CumTipAlongF, -5f, 5f, "%.1f cm");
                changed |= plugin.ResetIcon("CumTipAlongF");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Down / up##cumtipf", ref config.CumTipUpF, -3f, 3f, "%.1f cm");
                changed |= plugin.ResetIcon("CumTipUpF");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Left / right##cumtipf", ref config.CumTipSideF, -3f, 3f, "%.1f cm");
                changed |= plugin.ResetIcon("CumTipSideF");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Aim down / up##cumtipf", ref config.CumTipPitchF, -180f, 180f, "%.0f\u00b0");
                changed |= plugin.ResetIcon("CumTipPitchF");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Aim left / right##cumtipf", ref config.CumTipYawF, -180f, 180f, "%.0f\u00b0");
                changed |= plugin.ResetIcon("CumTipYawF");
                if(ImGui.Button("Reset##cumtipf")) { config.CumTipAlongF = config.CumTipUpF = config.CumTipSideF = config.CumTipPitchF = config.CumTipYawF = 0; changed = true; }
            } else {
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Along##cumtip", ref config.CumTipAlong, -5f, 5f, "%.1f cm");
                changed |= plugin.ResetIcon("CumTipAlong");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Down / up##cumtip", ref config.CumTipUp, -3f, 3f, "%.1f cm");
                changed |= plugin.ResetIcon("CumTipUp");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Left / right##cumtip", ref config.CumTipSide, -3f, 3f, "%.1f cm");
                changed |= plugin.ResetIcon("CumTipSide");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Aim down / up##cumtip", ref config.CumTipPitch, -180f, 180f, "%.0f\u00b0");
                changed |= plugin.ResetIcon("CumTipPitch");
                ImGui.SetNextItemWidth(220 * Scale); changed |= ImGui.SliderFloat("Aim left / right##cumtip", ref config.CumTipYaw, -180f, 180f, "%.0f\u00b0");
                changed |= plugin.ResetIcon("CumTipYaw");
                if(ImGui.Button("Reset##cumtip")) { config.CumTipAlong = config.CumTipSide = config.CumTipPitch = config.CumTipYaw = 0; config.CumTipUp = 0.5f; changed = true; }
            }
            ImGui.TreePop();
            return changed;
        }

        /// <summary>A dropdown, lit while what it's about is going on.</summary>
        private static bool LitHeader(string label, bool lit) {
            if(lit) {
                ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.75f, 0.25f, 0.55f, 0.85f));
                ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.85f, 0.32f, 0.63f, 0.9f));
            }
            var open = ImGui.CollapsingHeader(label);
            if(lit) ImGui.PopStyleColor(2);
            return open;
        }

        /// <summary>A spot's own dropdown: whether it opens round it, and how much - lit while something's in it.</summary>
        private bool HoleHeader(int section, string label, int which, ref bool opens, ref float strength, ref bool gapes, Settings? belly, Settings? pussyOf = null) {
            var changed = false;
            if(!DpsSection(section, label, TakingIn(which))) return false;
            ImGui.Indent();
            // (the pussy's: counted as having one whatever's found on the body - and so no penis: "I have a penis" off)
            if(pussyOf != null) {
                if(ImGui.Checkbox(plugin.EditingAnActor ? "It has a pussy##ihavepussy" : "I have a pussy##ihavepussy", ref pussyOf.IHavePussy)) {
                    if(pussyOf.IHavePussy) pussyOf.IHavePenis = false;
                    changed = true;
                }
                if(ImGui.IsItemHovered()) PluginTip.Text("Always counted as having one (and no penis), even if it isn't found on the body.\nOff: found on the body as usual.");
                changed |= plugin.ResetIcon("IHavePussy");
            }
            changed |= ImGui.Checkbox($"Opens##holeopens{which}", ref opens);
            ImGui.SameLine(130 * Scale);
            ImGui.SetNextItemWidth(160 * Scale);
            var percent = Math.Clamp(strength, 0f, 2f) * 100f;
            if(ImGui.SliderFloat($"##holestrength{which}", ref percent, 0f, 200f, "%.0f%%")) { strength = Math.Clamp(percent / 100f, 0f, 2f); changed = true; }
            changed |= plugin.ResetIcon(which == 1 ? new[] { "ButtholeOpens", "ButtholeStrength" } : new[] { "PussyOpens", "PussyStrength" });
            changed |= ImGui.Checkbox($"Fits what's in it##holesfit{which}", ref plugin.mainConfig.HolesFit);
            if(ImGui.IsItemHovered()) PluginTip.Text("Opens as wide as it's thick.");
            changed |= plugin.ResetIconMine("HolesFit");
            changed |= ImGui.Checkbox($"Stays open after##holegapes{which}", ref gapes);
            if(ImGui.IsItemHovered()) PluginTip.Text("After a climax inside, or 2+ minutes of use.");
            changed |= plugin.ResetIcon(which == 1 ? "ButtholeGapes" : "PussyGapes");
            if(belly != null) {
                changed |= ImGui.Checkbox("Belly fills up##bellyfills", ref belly.BellyFills);
                if(ImGui.IsItemHovered()) PluginTip.Text("Swells with each climax inside. Push out to empty.");
                changed |= plugin.ResetIcon("BellyFills");
            }
            ImGui.Unindent();
            return changed;
        }

        /// <summary>The DPS configurations: DPS itself, your spots (and their markers), the test prop.</summary>
        internal bool DpsConfig(Settings config) {
            var changed = false;
            ImGui.Spacing();
            if(SelfLalafell) {
                // (none of it for a Lalafell: nothing to set up, nothing shown)
                plugin.dpsPicking = -1;
                plugin.dpsPropOn = false;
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
                plugin.dpsShowMask |= 1 << i;   // (open: its points are shown on you)
                var hole = plugin.MyHole(i);
                ImGui.Indent();
                var picking = plugin.dpsPicking == i;
                if(ImGui.Button(picking ? $"Click it on you... (Esc)###dpsset{i}" : $"Click where it is###dpsset{i}", new Vector2(190 * Scale, 0)))
                { plugin.dpsPicking = picking ? -1 : i; plugin.dpsPickActor = plugin.HoleActor; plugin.dpsPickSettings = config; }
                if(ImGui.IsItemHovered()) PluginTip.Show(null, $"Set the starting position of {DpsNames[i]}.", (Client.IsGPosing || plugin.EditingAnActor ? "Pick on actor" : "Pick on your character", "LMB"));
                ImGui.SameLine();
                if(ImGui.Button($"Clear##dpsclear{i}")) { config.DpsHoles![i] = DpsDefault(i); hole = config.DpsHoles[i]; changed = true; }
                if(ImGui.IsItemHovered()) PluginTip.Text("Back to how it comes.");

                // the start: the opening
                ImGui.TextColored(new Vector4(0.8f, 0.8f, 0.8f, 1f), "Start (the opening)");
                ImGui.SetNextItemWidth(width);
                var centimetres = hole.InOut * 100;
                if(ImGui.SliderFloat($"In / out##dps{i}", ref centimetres, -5f, 5f, "%.1f cm")) { hole.InOut = centimetres / 100; changed = true; }
                // (the start moved a little: left / right, up / down, forward / back)
                var start = hole.StartBy * 100;
                ImGui.SetNextItemWidth(width);
                if(ImGui.SliderFloat($"Left / right##dpsstart{i}", ref start.X, -5f, 5f, "%.1f cm")) { hole.StartBy = start / 100; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(ImGui.SliderFloat($"Up / down##dpsstart{i}", ref start.Y, -5f, 5f, "%.1f cm")) { hole.StartBy = start / 100; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(ImGui.SliderFloat($"Forward / back##dpsstart{i}", ref start.Z, -5f, 5f, "%.1f cm")) { hole.StartBy = start / 100; changed = true; }

                // the middle: as deep as it goes - past it, it's pushed into itself
                ImGui.TextColored(new Vector4(0.8f, 0.8f, 0.8f, 1f), "Middle (as deep as it goes - past it, it's pushed into itself)");
                ImGui.SetNextItemWidth(width);
                var along = hole.MidAlong * 100;
                if(ImGui.SliderFloat($"How far to the end##dpsmid{i}", ref along, 5f, 95f, "%.0f%%")) { hole.MidAlong = along / 100; changed = true; }
                var off = hole.Mid * 100;
                ImGui.SetNextItemWidth(width);
                if(ImGui.SliderFloat($"Left / right##dpsmid{i}", ref off.X, -15f, 15f, "%.1f cm")) { hole.Mid = off / 100; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(ImGui.SliderFloat($"Up / down##dpsmid{i}", ref off.Y, -15f, 15f, "%.1f cm")) { hole.Mid = off / 100; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(ImGui.SliderFloat($"Forward / back##dpsmid{i}", ref off.Z, -15f, 15f, "%.1f cm")) { hole.Mid = off / 100; changed = true; }

                // the end: where inside the body it heads for
                ImGui.TextColored(new Vector4(0.8f, 0.8f, 0.8f, 1f), i == 2 ? "End (where it heads for - from the neck)" : "End (where it heads for - from the spine's middle)");
                var by = hole.Inside * 100;
                ImGui.SetNextItemWidth(width);
                if(ImGui.SliderFloat($"Left / right##dpsin{i}", ref by.X, -15f, 15f, "%.1f cm")) { hole.Inside = by / 100; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(ImGui.SliderFloat($"Up / down##dpsin{i}", ref by.Y, -25f, 25f, "%.1f cm")) { hole.Inside = by / 100; changed = true; }
                ImGui.SetNextItemWidth(width);
                if(ImGui.SliderFloat($"Forward / back##dpsin{i}", ref by.Z, -20f, 20f, "%.1f cm")) { hole.Inside = by / 100; changed = true; }
                ImGui.Unindent();
                ImGui.Spacing();
            }
            return changed;
        }

        /// <summary>GPose: givers and receivers picked by hand - any number of givers on a receiver, a giver a receiver too.</summary>
        internal void DpsPose() {
            if(!Client.IsGPosing) { ImGui.TextDisabled("In GPose, who gives and who receives is picked here."); return; }
            var actors = plugin.DpsPoseActors();
            // (a DPS brought in with someone who has no actor here is listed all the same)
            if(actors.Count < 2 && plugin.dpsPose.Count == 0) { ImGui.TextDisabled("Two characters are needed in GPose."); return; }
            string NameOfActor(nint a) { foreach(var (address, name) in actors) if(address == a) return name; return "..."; }
            // (as the rest of the DPS window: rounded, the tiles' colours)
            SettingsWindow.DpsComboStyle(true);
            try { DpsPoseBody(actors, NameOfActor); } finally { SettingsWindow.DpsComboStyle(false); }
        }

        private void DpsPoseBody(List<(nint Address, string Name)> actors, Func<nint, string> NameOfActor) {
            // (the room to the right of it: the climax heart, brought up and put away)
            {
                var back = ImGui.GetCursorPos();
                var side = ImGui.GetFrameHeight() * 2 + ImGui.GetStyle().ItemSpacing.Y;
                var rightEdge = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
                if(rightEdge - side > back.X + 330 * Scale) {
                    ImGui.SetCursorPos(new Vector2(rightEdge - side, back.Y));
                    var up = plugin.heartForced;
                    ImGui.PushStyleColor(ImGuiCol.Button, up ? new Vector4(0.86f, 0.36f, 0.63f, 1f) : new Vector4(0.86f, 0.36f, 0.63f, 0.35f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.95f, 0.45f, 0.72f, 1f));
                    ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, side / 2);   // (round)
                    ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
                    SharpFonts.PushIcon();
                    var pressed = ImGui.Button($"{Dalamud.Interface.FontAwesomeExtensions.ToIconString(Dalamud.Interface.FontAwesomeIcon.Heart)}##dpsposeheart", new Vector2(side));
                    ImGui.PopFont();
                    ImGui.PopStyleVar(2);
                    ImGui.PopStyleColor(2);
                    if(pressed) plugin.HeartToggle();
                    if(ImGui.IsItemHovered()) PluginTip.Text(up ? "Put the climax heart away" : "Bring up the climax heart");
                    ImGui.SetCursorPos(back);
                }
            }
            void Pick(string label, ref nint picked) {
                // (the eye: that one targeted in GPose - to see who's who)
                var known = picked != 0 && NameOfActor(picked) != "...";
                if(!known) ImGui.BeginDisabled();
                SharpFonts.PushIcon();
                var look = ImGui.Button($"{Dalamud.Interface.FontAwesomeExtensions.ToIconString(Dalamud.Interface.FontAwesomeIcon.Eye)}##eye{label}");
                ImGui.PopFont();
                if(!known) ImGui.EndDisabled();
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Target them in GPose.");
                if(look && known) plugin.DpsPoseTarget(picked);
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
            if(SettingsWindow.DpsPill("dpsposestop", "Stop all", new Vector2(ImGui.CalcTextSize("Stop all").X + 20 * Scale, ImGui.GetFrameHeight()), SettingsWindow.Stop)) { plugin.dpsPose.Clear(); plugin.dpsPropOn = false; }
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
                    case 0: plugin.DpsPoseAdd(poseGiver, poseReceiver, action.Hole); break;                      // (the giver's, into the receiver's spot)
                    case 1: plugin.DpsPoseAddHand(poseGiver, poseReceiver, action.Hole, action.Kind); break;      // (the giver's hand, on the receiver)
                    case 2: plugin.SceneCarryAdd(poseGiver, poseReceiver); break;
                    case 3: plugin.GposeHandHold(poseGiver, poseReceiver); break;
                    case 4: plugin.GposeLeashAdd(poseGiver, poseReceiver, false); break;
                    case 5: plugin.GposeLeashAdd(poseGiver, poseReceiver, true); break;
                    case 6: plugin.DpsPoseAddRim(poseGiver, poseReceiver); break;                                 // (the giver's mouth, on the receiver's anus)
                }
            }
            if(!ok) ImGui.EndDisabled();
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("DPS: the giver's goes into the receiver's spot - a hand: the giver's hand on the receiver.\nOther: the giver carries the receiver, holds their hand, has them on a leash or as a balloon.\nEach one going is in the rows at the top - ended there, and for a carry or a hand held, which way.");
            ImGui.SameLine();
            if(ImGui.Button("Clear all##dpspose")) plugin.dpsPose.Clear();
            // (added with it on: the giver's put there - turned as the receiver faces, its shaft's bone on the spot's)
            // (the switch, as out of GPose)
            ImGui.SameLine();
            {
                var auto = plugin.mainConfig.AutoAlign;
                var at = ImGui.GetCursorScreenPos();
                var wide = ImGui.CalcTextSize("Auto align").X + 8 * Scale + 36 * Scale;
                if(SettingsWindow.DpsSwitch("dpsposeautoalign", "Auto align", ref auto, new Vector2(at.X + 6 * Scale + wide, at.Y + (ImGui.GetFrameHeight() - 18 * Scale) / 2))) { plugin.mainConfig.AutoAlign = auto; plugin.Save(); }
            }
            if(ImGui.IsItemHovered()) PluginTip.Text("A pussy or a butthole added: the giver is moved and turned onto it.\nThe align nudge moves it from there.");
            // (every DPS posed here at this speed - under Add, over the list)
            plugin.settingsWindow.DpsSpeedSlider(ImGui.GetContentRegionAvail().X, "How fast every DPS posed here goes");
            // (each one going: in the rows at the top of the window - ended there)
        }

        /// <summary>One of your spots in use: something of a pair's in it - or the test prop at it.</summary>
        private bool TakingIn(int which) => plugin.ReceivingIn(which) || (plugin.dpsPropOn && plugin.dpsPropShown == which);

        private int propEditSpot;   // (whose offset the test prop's sliders show)

        /// <summary>The test toy's settings (the DPS window, its Test Toy button on): which spot, how fast, how big, and each
        /// spot's own offset for it.</summary>
        internal bool DpsToySettings(Settings config) {
            var changed = false;
            ImGui.SetNextItemWidth(160 * Scale);
            var into = plugin.dpsPropHole;
            const string none = "each spot in turn";
            string[] spotNames = { "Pussy", "Anus", "Oral", "Left hand", "Right hand", "Both hands" };
            if(ImGui.BeginCombo("Into##dpsprop", into is >= 0 and <= 5 ? spotNames[into] : none)) {
                if(ImGui.Selectable(none, into < 0)) { plugin.dpsPropHole = -1; changed = true; }
                for(var i = 0; i < spotNames.Length; i++) {
                    if(i == 3) ImGui.Separator();
                    if(ImGui.Selectable(spotNames[i], into == i)) { plugin.dpsPropHole = i; changed = true; }
                }
                ImGui.EndCombo();
            }
            if(ImGui.IsItemHovered()) PluginTip.Text("The hands: held up in front of you, your own hands stroking it - their speed and length\nin the Left hand / Right hand settings. Only on your screen.");
            if(!plugin.dpsPropOn) return changed;
            var inHands = plugin.dpsPropHole is >= 3 and <= 5;
            ImGui.SetNextItemWidth(220 * Scale);
            if(!inHands) changed |= ImGui.SliderFloat("Strokes a minute##dpsprop", ref config.DpsToySpeed, 5f, 150f, "%.0f");
            ImGui.SetNextItemWidth(220 * Scale);
            changed |= ImGui.SliderFloat("Scale##dpsprop", ref config.DpsToySize, 0.5f, 2f, "%.2f");
            // (each spot's own offset for it: the one it's going into now - or the one picked here)
            var spot = inHands ? 3 : plugin.dpsPropHole is >= 0 and <= 2 ? plugin.dpsPropHole : plugin.dpsPropInto >= 0 ? plugin.dpsPropInto : plugin.dpsPropShown is >= 0 and <= 2 ? plugin.dpsPropShown : propEditSpot;
            if(spot is >= 0 and <= 3) propEditSpot = spot;
            if(!inHands && propEditSpot == 3) propEditSpot = 0;
            ImGui.Spacing();
            // (its own dropdown in this one - shut till opened; one id whichever spot, so it stays as it was left)
            var offsetLabel = $"Offset toy for {(propEditSpot switch { 0 => "pussy", 1 => "anus", 2 => "oral", _ => "hands" })}###dpspropoffsetnode";
            if(!ImGui.TreeNodeEx(offsetLabel, ImGuiTreeNodeFlags.SpanAvailWidth)) return changed;
            if(plugin.dpsPropHole < 0) ImGui.TextDisabled("(the spot it's in now)");
            var by = plugin.DpsPropOffset(propEditSpot) * 100f;
            var angles = plugin.DpsPropAngles(propEditSpot);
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
            if(moved) { plugin.SetDpsPropOffset(propEditSpot, by / 100f, angles); changed = true; }
            ImGui.TreePop();
            return changed;
        }

        // ---------------------------------------------------------------- Sound

        // ---- walking: how you follow a pair
        private static bool Walking(Settings config) {
            var changed = ImGui.Checkbox("Delayed random following", ref config.DelayedFollowing);
            var hovered = ImGui.IsItemHovered();
            ImGui.SameLine();
            ImGui.TextColored(new System.Numerics.Vector4(1f, 0.25f, 0.25f, 1f), "(Experimental)");
            hovered |= ImGui.IsItemHovered();
            if(hovered) PluginTip.Text("Following a pair by the hand, you set off, turn and stop a beat after they do\n(as late as set below, a little more or less each time) - same path, same place beside them.\nOnly how your own character follows - a pair needn't have it on.");
            ImGui.BeginDisabled(!config.DelayedFollowing);
            ImGui.SetNextItemWidth(220 * Scale);
            var late = Math.Clamp(config.DelayedFollowSeconds, 0.05f, 1f);
            if(ImGui.SliderFloat("How late##walk", ref late, 0.05f, 1f, "%.2f s")) { config.DelayedFollowSeconds = Math.Clamp(late, 0.05f, 1f); changed = true; }
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Show(null, "About how far behind them you move - it varies a little around this by itself.", ("Type a number", "Ctrl + LMB"));
            ImGui.EndDisabled();
            ImGui.TextDisabled("To try out: by the hand only, not on a leash.");
            return changed;
        }

        /// <summary>The DPS's sounds - each on or off, loud, heard how far; impacts, moans, mouth sounds as dropdowns; room
        /// echo. (The DPS settings' Sounds, and the Sound tab's DPS part.)</summary>
        internal bool DpsSoundsBody(Settings config) {
            var changed = false;
            var takingLow = TakingIn(0) || TakingIn(1);
            var givingLow = plugin.GivingIn(0) || plugin.GivingIn(1);
            var givingHand = plugin.GivingIn(DpsLeftHand) || plugin.GivingIn(DpsRightHand);
            var titsBusy = plugin.GivingIn(DpsTits);
            var handNow = givingHand || TakingIn(DpsLeftHand) || TakingIn(DpsRightHand);
            var titsNow = titsBusy || TakingIn(DpsTits);
            var mouthNow = TakingIn(2) || plugin.GivingIn(2) || plugin.LickingNow();
            var anyNow = takingLow || givingLow || handNow || titsNow || mouthNow;
            changed |= plugin.DpsSoundSettings(config, Scale, handNow, titsNow, takingLow || givingLow, plugin.ClimaxOn || plugin.SequenceOn, plugin.SequenceOn || plugin.SoloSeqOn, plugin.FingeringAnyNow());
            // (the impacts, moans and mouth sounds: each its own dropdown in here)
            if(LitTreeNode("Plap impact sounds##sndimpacts", takingLow || givingLow)) {
            const string offReceiver = "Impacts sound off the one being entered - their sound, as loud as they set it.\nThe mouth has none.";
            changed |= ImGui.Checkbox("##plapon", ref config.PlapOn);
            if(ImGui.IsItemHovered()) PluginTip.Text(offReceiver);
            ImGui.SameLine();
            if(!config.PlapOn) ImGui.BeginDisabled();
            ImGui.SetNextItemWidth(160 * Scale);
            var plap = Math.Clamp(config.PlapSound, 0, PlapNames.Length - 1);
            if(ImGui.Combo("Impact sound##plap", ref plap, PlapNames, PlapNames.Length)) { config.PlapSound = plap; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text(offReceiver);
            changed |= plugin.ResetIcon("PlapOn", "PlapSound");
            // (how loud: 100% is already twice the clips as they come - they're quiet - and it goes to twice that)
            ImGui.SameLine();
            ImGui.SetNextItemWidth(110 * Scale);
            var boost = Math.Clamp(config.PlapBoost, 0f, 2f) * 100f;
            if(ImGui.SliderFloat("##plapboost", ref boost, 0f, 200f, "%.0f%%")) { config.PlapBoost = Math.Clamp(boost / 100f, 0f, 2f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text(offReceiver);
            changed |= plugin.ResetIcon("PlapBoost");
            if(!config.PlapOn) ImGui.EndDisabled();
                changed |= plugin.SoundFarSlider("Heard within##plapfar", ref plugin.mainConfig.PlapFar, 16f, Scale, reset: "PlapFar");
                ImGui.TreePop();
            }
            if(LitTreeNode("Moans (voice volume)##sndmoans", anyNow)) {
                changed |= plugin.DrawMoans();
                changed |= plugin.SoundFarSlider("Heard within##moanfar", ref plugin.mainConfig.MoanFar, 13f, Scale, reset: "MoanFar");
                ImGui.TreePop();
            }
            if(LitTreeNode("Blowjob sucks and gags##sndmouth", mouthNow)) {
            // (its sounds: sucking, and gagging past where the throat starts - each on or off, which, how loud)
            changed |= ImGui.Checkbox("Sucks##bjsucks", ref config.BjSucks);
            ImGui.SameLine(130 * Scale);
            ImGui.SetNextItemWidth(160 * Scale);
            var suckPick = Math.Clamp(config.BjSuckSound, 0, BjSuckNames.Length - 1);
            if(ImGui.Combo("##bjsuckpick", ref suckPick, BjSuckNames, BjSuckNames.Length)) { config.BjSuckSound = suckPick; changed = true; }
            changed |= plugin.ResetIcon("BjSucks", "BjSuckSound");
            ImGui.SameLine(0, 4 * Scale);
            ImGui.SetNextItemWidth(90 * Scale);
            var suckPercent = Math.Clamp(config.BjVolume, 0f, 2f) * 100f;
            if(ImGui.SliderFloat("##bjvolume", ref suckPercent, 0f, 200f, "%.0f%%")) { config.BjVolume = Math.Clamp(suckPercent / 100f, 0f, 2f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How loud it is. Higher = louder, Lower = quieter.");
            changed |= plugin.ResetIcon("BjVolume");
            changed |= ImGui.Checkbox("Gags##bjgags", ref config.BjGags);
            ImGui.SameLine(130 * Scale);
            ImGui.SetNextItemWidth(160 * Scale);
            var gagPick = Math.Clamp(config.BjGagSound, 0, BjGagNames.Length - 1);
            if(ImGui.Combo("##bjgagpick", ref gagPick, BjGagNames, BjGagNames.Length)) { config.BjGagSound = gagPick; changed = true; }
            changed |= plugin.ResetIcon("BjGags", "BjGagSound");
            ImGui.SameLine(0, 4 * Scale);
            ImGui.SetNextItemWidth(90 * Scale);
            var gagPercent = Math.Clamp(config.BjGagVolume, 0f, 2f) * 100f;
            if(ImGui.SliderFloat("##bjgagvolume", ref gagPercent, 0f, 200f, "%.0f%%")) { config.BjGagVolume = Math.Clamp(gagPercent / 100f, 0f, 2f); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("How loud it is. Higher = louder, Lower = quieter.");
            changed |= plugin.ResetIcon("BjGagVolume");
                changed |= plugin.SoundFarSlider("Heard within (and licks)##mouthfar", ref plugin.mainConfig.MouthFar, 10f, Scale, reset: "MouthFar");
                ImGui.TreePop();
            }
            changed |= ImGui.Checkbox("Room echo##roomecho", ref config.RoomEcho);
            if(ImGui.IsItemHovered()) PluginTip.Text("Your impact sounds (as the one being entered) with a space around them - a little echo, and duller further off.\nEveryone hears them so.");
            changed |= plugin.ResetIcon("RoomEcho");
            return changed;
        }

        internal static bool Sound(Settings config) {
            var changed = false;
            ImGui.Spacing();
            changed |= ImGui.Checkbox("Leash/Chain sounds##snd", ref config.SoundLeash);
            ImGui.Indent();
            ImGui.BeginDisabled(!config.SoundLeash);
            changed |= ImGui.Checkbox("Chain clinking while it moves##snd", ref config.SoundChainMoving);
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("The soft clink of a chain leash while it swings - walking, dancing.\nOff: only its clicks, pops and rattles, and the yank when it goes tight.");
            ImGui.SetNextItemWidth(220 * Scale);
            var leashPercent = (int)MathF.Round(config.SoundLeashVolume * 100);
            if(ImGui.SliderInt("Leash volume##snd", ref leashPercent, 0, 200, "%d%%")) { config.SoundLeashVolume = leashPercent / 100f; changed = true; }
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("How loud the leash's sounds are - on top of the Volume below.");
            ImGui.EndDisabled();
            ImGui.Unindent();
            changed |= ImGui.Checkbox("Slap sounds##snd", ref config.SoundSlaps);
            changed |= ImGui.Checkbox("Kiss sounds##snd", ref config.SoundKiss);
            changed |= ImGui.Checkbox("DPS (18+) sounds##snd", ref config.SoundDps);
            if(ImGui.IsItemHovered()) PluginTip.Text("Moans, impacts, sucks and gags.");
            ImGui.Indent();
            ImGui.BeginDisabled(!config.SoundDps);
            changed |= ImGui.Checkbox("Other people's DPS sounds##snd", ref config.SoundDpsOthers);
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

        // ---------------------------------------------------------------- Undress

        private bool underwearShown;   // (which layer the tab shows: naked or underwear)

        private bool Undress(Settings config) {
            var changed = false;
            plugin.LoadWearables();
            ImGui.Spacing();
            changed |= ImGui.Checkbox("Allow partial undressing", ref config.PartialUndress);
            if(ImGui.IsItemHovered()) PluginTip.Text("Only the piece under the hand comes off, when your mod has an option for it.");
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
                changed |= ImGui.Checkbox("Enable underwear layer", ref config.UnderwearOn);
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
