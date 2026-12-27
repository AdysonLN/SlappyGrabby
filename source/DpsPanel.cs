using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using static GrabbySlappy.Look;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal sealed partial class SettingsWindow : Window {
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

        private static readonly string[] DpsWindowSpots = { "Pussy", "Anus", "Oral", "Left hand", "Right hand", "Titjob" };
        private static readonly string[] DpsShortSpots = { "Pussy", "Anus", "Oral", "L Hand", "R Hand", "Tits" };

        private static string DpsCommandText(int which, bool bottom) =>
            CommandTable.DpsText(bottom, which switch { 0 => "pussy", 1 => "butthole", 2 => "mouth", DpsLeftHand => "lhand", DpsTits => "tits", _ => "rhand" });

        /// <summary>The button just drawn, right-clicked: its keybind (set it there) and its command.</summary>
        // (the mouth, a hand: clicked - which part, picked from a little list: in front, or the butthole)
        private int partPickWhich = -1;
        private bool partPickBottom, partPickOpen;

        /// <summary>A spot's tile clicked: the mouth and hands ask which part first - the rest start at once.</summary>
        private void DpsSpotClicked(int which, bool bottom) {
            if(which != 2 && !DpsLink.Hand(which) && which != DpsTits) { plugin.dpsCommands.DpsCommand(which, bottom); return; }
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
                var titjob = partPickBottom ? plugin.dps.ReceivingIn(DpsTits) : plugin.dps.GivingIn(DpsTits);
                if(ImGui.Selectable("Grab Tits##titsgrab", plugin.grabTits.GrabbingTits)) { plugin.grabTits.ToggleGrabTits(); ImGui.CloseCurrentPopup(); }
                if(ImGui.IsItemHovered()) PluginTip.Text(plugin.grabTits.GrabbingTits ? "Let go." : "Both your hands on your target's breasts - nobody targeted: your own -\nsqueezing, rolling, pulling and lifting them.");
                if(ImGui.Selectable("Titjob##titsjob", titjob)) { plugin.dpsCommands.DpsCommand(DpsTits, partPickBottom); ImGui.CloseCurrentPopup(); }
                PluginTip.EndPopup();
                return;
            }
            var going = plugin.dps.DpsAnalGoing(which, partPickBottom);
            var front = plugin.dps.DpsFrontWord(which, partPickBottom);
            ImGui.TextDisabled(which == 2 ? "Mouth on" : DpsLink.Hand(which) ? (which == DpsLeftHand ? "Left hand on" : "Right hand on") : DpsNames[which]);
            // (your hand on a penis: stroked - or tapped, whether it's read as the flaccid one or not)
            var tapPick = DpsLink.Hand(which) && plugin.handDpsEdit.HandIsMine(partPickBottom);
            var tapping = tapPick && plugin.handDpsEdit.HandMotionOf(which) == 2;
            if(ImGui.Selectable($"{front}##partfront", going == false && !tapping)) {
                // (picked: stroked - whatever the shaft's read as, flaccid or caged; switched over while going: HandDps sees it)
                if(tapPick) plugin.handDpsEdit.SetHandMotion(which, 1);
                if(going != false) plugin.dpsCommands.DpsCommand(which, partPickBottom, false);
                ImGui.CloseCurrentPopup();
            }
            if(tapPick && ImGui.Selectable("Tapping##parttap", going == false && tapping)) {
                plugin.handDpsEdit.SetHandMotion(which, 2);
                if(going != false) plugin.dpsCommands.DpsCommand(which, partPickBottom, false);
                ImGui.CloseCurrentPopup();
            }
            if(tapPick && ImGui.IsItemHovered()) PluginTip.Text("Tapped with the hand instead of stroked.");
            if(ImGui.Selectable($"Butthole##partback", going == true)) { if(going != true) plugin.dpsCommands.DpsCommand(which, partPickBottom, true); ImGui.CloseCurrentPopup(); }
            if(going != null) {
                ImGui.Separator();
                if(ImGui.Selectable("Stop##partstop")) { plugin.dpsCommands.DpsCommand(which, partPickBottom, going.Value); ImGui.CloseCurrentPopup(); }
            }
            PluginTip.EndPopup();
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
        private static readonly int[] DpsTileOrder = { 0, 1, 2, DpsTits, DpsLeftHand, DpsRightHand };

        /// <summary>The heart's button: its buttons out (Cum, Clean up) - or away again. Lit while it's out.</summary>
        private bool HeartRound(string id, float size) {
            var lit = plugin.hearts.HeartForced;
            var pressed = RoundTile("heart" + id, FontAwesomeIcon.Heart, null, size, lit, DpsPink, DpsPinkLit);
            Tip(lit ? "The heart: away again (/slappy climax)" : "The heart, with its buttons - Cum, Clean up (/slappy climax)");
            if(pressed) plugin.hearts.HeartToggle();
            return pressed;
        }

        /// <summary>The DPS window's insides, at the width it has (DpsWindows.cs sizes and scales it).</summary>
        internal bool DrawDpsWindow(float width) => DpsWindowBody(width);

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

        internal float dpsWantHeight;   // (how tall the DPS window's insides want to be, everything open shown whole - its window fits that, up to a cap)

        private bool DpsWindowBody(float width) {
            var config = plugin.config;
            var changed = false;
            dpsWantHeight = 0f;
            if(SelfLalafell) {
                plugin.dpsPick.Cancel();
                plugin.testToy.Drop();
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
                foreach(var (from, on, which, _) in plugin.scene.Dps) {
                    // (GPose: every one posed there - whoever's in it)
                    var posed = Client.IsGPosing;
                    if(!posed && from != me.Address && on != me.Address) continue;
                    // (fingering her: the hand's the one giving, she's taking - the other way round from a shaft)
                    var fingers = DpsLink.Hand(which) && plugin.scene.Strokes.Fingers(from, on, which);
                    var giving = fingers ? on == me.Address : from == me.Address;
                    var other = giving ? (fingers ? from : on) : (fingers ? on : from);
                    // (a posed hand: whose hand it is first - the one doing it)
                    var who = posed ? (from == on ? $"{plugin.dpsActors.ShownNameOf(from)}, on themselves" : DpsLink.Hand(which) || plugin.posedDps.DpsPoseRim(from, on, which) ? $"{plugin.dpsActors.ShownNameOf(on)}  →  {plugin.dpsActors.ShownNameOf(from)}" : $"{plugin.dpsActors.ShownNameOf(from)}  →  {plugin.dpsActors.ShownNameOf(on)}")
                        : from == on ? "You, on yourself" : giving ? $"You  →  {plugin.dpsActors.ShownNameOf(other)}" : $"{plugin.dpsActors.ShownNameOf(other)}  →  You";
                    Action<int>? sw = plugin.dps.CanSwitchDps(from, on, which) ? hole => plugin.dpsCommands.SwitchDps(from, on, which, hole) : null;
                    var (f, o, w) = (from, on, which);
                    if(DpsLink.Hand(which)) {
                        var hand = which - DpsLeftHand;
                        var speed = on == me.Address ? (config.HandStrokes is { Length: 2 } strokes ? strokes[hand].Speed : 0f)
                            : plugin.RemoteFor(on)?.Hands[hand] is { Stroking: true } held ? held.Grip.StrokeSpeed : 0f;
                        // (fingering her, not stroking: said so)
                        rows.Add((who, giving ? Amber : DpsPink, which, sw, fingers ? (speed > 0 ? $"fingering {speed:0} / min" : "fingering") : speed > 0 ? $"{speed:0} / min" : "stroking", null, () => plugin.dpsCommands.DpsEnd(f, o, w),
                            plugin.dpsRates.RateSlides(on, hand) ? (on, hand) : null, fingers ? "fingering " : string.Empty));
                    } else if(which == 2) {
                        // (the mouth, moved by its owner's settings: its speed - licking: nothing's in anything, no depth)
                        var moved = false; var licks = false;
                        if(plugin.scene.Mouths.Between(from, on) is { } oral) { moved = true; licks = oral.Lick; }
                        if(!moved) licks = plugin.climaxes.OralLicked(from, on, which);
                        var kind = licks ? DpsRates.RateLick : DpsRates.RateBob;
                        rows.Add((who, giving ? Amber : DpsPink, which, sw, licks ? "licking" : null, licks ? null : plugin.dpsCommands.DpsInsideNow(from, on, which) ?? 0f, () => plugin.dpsCommands.DpsEnd(f, o, w),
                            moved && plugin.dpsRates.RateSlides(on, kind) ? (on, kind) : null, licks ? "licking " : string.Empty));
                    } else rows.Add((who, giving ? Amber : DpsPink, which, sw, null, plugin.dpsCommands.DpsInsideNow(from, on, which) ?? 0f, () => plugin.dpsCommands.DpsEnd(f, o, w), null, string.Empty));
                }
                if(plugin.testToy.On && plugin.testToy.Shown is >= 0 and <= 2 and var propAt)
                    rows.Add(("Test Toy  →  You", Teal, propAt, null, null, plugin.testToy.Deep, plugin.testToy.Drop, null, string.Empty));
                else if(plugin.testToy.On && plugin.testToy.Shown is >= 3 and <= 5 and var propHands) {
                    // (in your hands: which - their stroke speed)
                    var hand = propHands == 4 ? 1 : 0;
                    var speed = config.HandStrokes is { Length: 2 } toyStrokes && toyStrokes[hand] != null ? toyStrokes[hand].Speed : 0f;
                    rows.Add(("You  →  Test Toy", Teal, propHands == 4 ? DpsRightHand : DpsLeftHand, null, propHands == 5 ? "both hands" : $"{speed:0} / min", null, plugin.testToy.Drop, null, string.Empty));
                }
            }
            // (GPose: the other things posed there - one carried, a leash, a balloon: ended here too)
            rowPicks.Clear();
            rowCogs.Clear();
            rowModes.Clear();
            // (Grab Tits: your hands on them - what they do, picked where the depth would be)
            if(plugin.grabTits.GrabbingTits) {
                rowModes[rows.Count] = (GrabTits.GrabTitsModeNames, plugin.config.GrabTitsMode, to => { plugin.grabTits.SetGrabTitsMode(to); });
                rows.Add((plugin.grabTits.GrabTitsWho, Amber, -1, null, null, null, () => plugin.grabTits.ToggleGrabTits(), null, "Grab Tits"));
            }
            // (the toy remote: yours on someone's toys, a pair's on yours - RemoteToy.cs)
            foreach(var (remoteLabel, remoteStop) in plugin.toyRemote.RemoteToyRows()) rows.Add((remoteLabel, DpsPink, -1, null, null, null, remoteStop, null, "Toy remote"));
            if(Client.IsGPosing) {
                foreach(var sc in plugin.carrying.SceneCarries) {
                    var (c, d) = (sc.Carrier, sc.Carried);
                    // (the way of carrying: picked here - the carrier's own list isn't up for an actor)
                    rowPicks[rows.Count] = (CarryData.CarryOrderNames, sc.Way, to => sc.Way = to);
                    // (the cog: where the carried one is, off where that way has them - as the carry window's sliders)
                    rowCogs[rows.Count] = () => {
                        void Slide(string label, ref float value, float most, string format) {
                            ImGui.SetNextItemWidth(150 * Scale);
                            ImGui.DragFloat(label, ref value, Carrying.CarryDragStep(most > 10f ? 0.2f : 0.001f), -most, most, format);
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
                    rows.Add(($"{plugin.dpsActors.ShownNameOf(c)}  →  {plugin.dpsActors.ShownNameOf(d)}", Teal, -1, null, null, null, () => plugin.carrying.SceneCarryRemove(c, d), null, "Carry"));
                }
                foreach(var (giver, receiver, hold) in plugin.holds.GposeHandHolds()) {
                    var (g, r, h) = (giver, receiver, hold);
                    rowPicks[rows.Count] = (HoldPoses.SceneHoldNames, plugin.holdPoses.SceneHoldPick(g, r), to => plugin.holdPoses.SceneHoldPickSet(g, r, to));
                    rows.Add(($"{plugin.dpsActors.ShownNameOf(g)}  →  {plugin.dpsActors.ShownNameOf(r)}", Teal, -1, null, null, null, () => h.LetGo(HandRelease.GPose), null, "Hand hold"));
                }
                foreach(var (holder, line) in plugin.leashes.PoseSnapshot()) {
                    var (h, l) = (holder, line.Actor);
                    var ln = line;
                    // (the cog: this leash's own - its length, the hand it's in, its look, its clip - and the chain's, all of them)
                    rowCogs[rows.Count] = () => {
                        var config = plugin.config;
                        var length = Math.Max((int)MathF.Round(ln.Length * 100), 10);
                        ImGui.SetNextItemWidth(150 * Scale);
                        if(ImGui.SliderInt(ln.Balloon ? "String length##plen" : "Chain length##plen", ref length, 10, 100, "%d%%")) Leashes.SetPoseLength(ln, Math.Clamp(length / 100f, 0.1f, 1f));
                        if(ImGui.Button($"{(ln.Side == 0 ? "Left hand" : "Right hand")}##pside")) plugin.leashes.SetPoseHand(ln, 1 - ln.Side);
                        if(ImGui.IsItemHovered()) PluginTip.Action("Switch hands");
                        if(!ln.Balloon) {
                            ImGui.SetNextItemWidth(150 * Scale);
                            if(ImGui.BeginCombo("Look##plook", LeashSkinName(ln.Skin))) {
                                foreach(var (skinId, skinName, _) in LeashSkins)
                                    if(ImGui.Selectable(skinName, skinId == SkinPart(ln.Skin)) && skinId != SkinPart(ln.Skin))
                                        plugin.leashes.PoseLeashAdd(h, l, ln.Side, KnownSkin(LookKey(TypePart(ln.Skin), skinId, HandlePart(ln.Skin))));
                                ImGui.EndCombo();
                            }
                            if(ln.SpotRest != null && ImGui.Button("Clip back##pclip")) Leashes.ClipBack(ln);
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
                    rows.Add(($"{plugin.dpsActors.ShownNameOf(h)}  →  {plugin.dpsActors.ShownNameOf(l)}", Teal, -1, null, null, null, () => plugin.leashes.RemovePoseLeash(h, l), null, line.Balloon ? "Balloon" : "Leash"));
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
                        if(DpsLink.Hand(which) && sliderLeft - x > 18 * Scale) IconText(draw, new Vector2(sliderLeft - 12 * Scale, at.Y + height / 2), FontAwesomeIcon.HandPaper, Muted, 0.75f);
                    }
                    var (least, most) = DpsRates.RateRange[sliding.Kind];
                    var shown = plugin.dpsRates.RateShown(sliding.Owner, sliding.Kind);
                    var value = float.IsFinite(shown) ? Math.Clamp(shown, least, most) : least;
                    // (what it's doing said too, where it fits)
                    var format = ImGui.CalcTextSize($"{word}000 / min").X + 14 * Scale <= sliderWidth ? $"{word}%.0f / min" : ImGui.CalcTextSize("000 / min").X + 14 * Scale <= sliderWidth ? "%.0f / min" : "%.0f";
                    ImGui.SetCursorScreenPos(new Vector2(sliderLeft, at.Y + (height - ImGui.GetFrameHeight()) / 2));
                    ImGui.SetNextItemWidth(sliderWidth);
                    ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2);
                    ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, ImGui.GetFrameHeight() / 2);
                    if(ImGui.SliderFloat($"##dpsnowrate{i}", ref value, least, most, format)) plugin.dpsRates.RateChange(sliding.Owner, sliding.Kind, value);
                    ImGui.PopStyleVar(2);
                    if(ImGui.IsItemHovered() && !ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0) plugin.dpsRates.RateChange(sliding.Owner, sliding.Kind, MathF.Round((value + ImGui.GetIO().MouseWheel * 5f) / 5f) * 5f);
                    if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) plugin.dpsRates.RateReset(sliding.Owner, sliding.Kind);
                    if(ImGui.IsItemHovered()) {
                        const string note = "Both partners can adjust the speed.";
                        if(plugin.dpsRates.RateMine(sliding.Owner, sliding.Kind))
                            PluginTip.Show(null, note, ("Adjust speed", "Wheel"), ("Restore default", "RMB"));
                        else PluginTip.Show(null, note, ("Adjust speed", "Wheel"));
                    }
                } else if(rate != null) {
                    var rateSize = ImGui.CalcTextSize(rate);
                    draw.AddText(new Vector2(metricRight - rateSize.X, textY), ImGui.GetColorU32(Soft), rate);
                    if(DpsLink.Hand(which)) IconText(draw, new Vector2(metricRight - rateSize.X - 14 * Scale, at.Y + height / 2), FontAwesomeIcon.HandPaper, Muted, 0.75f);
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
                if(ToyButton("dpstoybox", "Toys", toysSize, plugin.toyboxWindow.IsOpen || plugin.toybox.Holds)) plugin.toyboxWindow.Toggle();
                Tip("Toys to hold in either hand");
                if(rows.Count > 0) {
                    // (Stop all: between the switch and Auto align - only while something's going on)
                    var stopSize = new Vector2(ImGui.CalcTextSize("STOP").X + 14 * Scale, ImGui.GetTextLineHeight() + 4 * Scale);
                    var alignWidth = ImGui.CalcTextSize("Align").X + 8 * Scale + 36 * Scale;
                    var stopX = MathF.Max(toysAt.X + toysSize.X + 6 * Scale, left + inner - alignWidth - 22 * Scale - stopSize.X);
                    ImGui.SetCursorScreenPos(new Vector2(stopX, segAt.Y + (segment.Y - stopSize.Y) / 2));
                    if(DpsPill("dpsstopall", "STOP", stopSize, Look.Stop)) { plugin.dpsCommands.DpsStopAll(); plugin.testToy.Drop(); }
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
                    var lit = (bottom ? plugin.dps.ReceivingIn(which) : plugin.dps.GivingIn(which)) || (which == DpsTits && plugin.grabTits.GrabbingTits);   // (as the main window's)
                    if(TextTile($"dpsgo{(bottom ? "r" : "g")}{which}", DpsShortSpots[which], tile, tileHeight, lit, bottom ? DpsPinkLit : AmberLit)) DpsSpotClicked(which, bottom);
                    BindPopup($"{(bottom ? "r" : "g")}{which}", DpsWindowSpots[which], null, DpsCommandText(which, bottom));
                }
                DpsPartPicker();
                var spotRows = (DpsTileOrder.Length + across - 1) / across;
                ImGui.SetCursorScreenPos(new Vector2(left, spotsAt.Y + spotRows * (tileHeight + gap) + 3 * Scale));
                // (how fast you and your partner go - right-click: back to 100%)
                changed |= DpsSpeedSlider(width, "How fast you and your partner go");
                ImGui.SetCursorScreenPos(new Vector2(left, ImGui.GetCursorScreenPos().Y + 3 * Scale));
            } else {
                plugin.dpsPosePage.DpsPose();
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
                        if(ActionButton("##dpssyncanims", FontAwesomeIcon.Sync, compact ? null : syncLabel, syncSize, false, Sky, TileBg)) plugin.lineUps.SyncAll();
                        Tip("Start everyone's DPS animations around you over together - on your screen");
                    }
                }
                ImGui.SetCursorScreenPos(new Vector2(left, barAt.Y + barHeight + 4 * Scale));
                if(!open) return changed;   // (folded: just its name)
                // (GPose, or an actor of yours about: whose settings these are - yours, or an actor's own - above the presets)
                plugin.dpsProfiles.DrawGposeProfilePicker(Scale);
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
                    var saveWidth = Look.PresetSaveWidth;
                    var presetWidth = MathF.Max(40 * Scale, width - rightWidth - gap * 2 - saveWidth - ImGui.GetStyle().ItemSpacing.X);
                    changed |= plugin.dpsPresets.Draw(Scale, presetWidth / Scale, false);
                    DpsComboStyle(false);
                    var presetEnd = ImGui.GetCursorScreenPos();
                    ImGui.SetCursorScreenPos(new Vector2(left + width - setupSize.X, rowAt.Y));
                    if(ActionButton("##dpssetup", FontAwesomeIcon.SlidersH, setupLabel, setupSize, false, Amber, TileBg)) plugin.dpsConfigWindow.Toggle();
                    Tip("Where your spots are and how they're entered");
                    ImGui.SetCursorScreenPos(new Vector2(left + width - setupSize.X - gap - toySize.X, rowAt.Y));
                    var toyOn = plugin.testToy.On;
                    if(ToyButton("dpstoy", toyLabel, toySize, toyOn)) plugin.testToy.Toggle();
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
    }
}
