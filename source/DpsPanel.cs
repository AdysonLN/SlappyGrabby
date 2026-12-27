using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using static GrabbySlappy.Look;

namespace GrabbySlappy;

/// <summary>Draws DPS depth-range markers, the speed slider, and spot tiles with their body-part picker popup.</summary>
internal sealed class DpsButtons(Settings config, DpsSession dps, DpsCommands dpsCommands, GrabTits grabTits,
    HandDpsEdit handDpsEdit, Action<float> setSpeed) {
    // (each depth bar's last two seconds: how shallow and how deep it went - marks on the bar to set things by)
    private const double DepthMarksFor = 2.0;
    private static readonly Vector4 DepthLeast = new(0.35f, 0.62f, 1f, 1f), DepthMost = new(1f, 0.45f, 0.78f, 1f);
    private readonly Dictionary<string, Queue<(double At, float Deep)>> depthSeen = new();

    /// <summary>The shallowest (blue) and deepest (pink) it's been these last two seconds, marked on its bar - each one's
    /// centimetres on hovering it.</summary>
    internal void DepthMarks(ImDrawListPtr draw, string key, float inside, float barLeft, float barY, float barWidth) {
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

    /// <summary>The DPS's speed: 0 to 400% (right-click: 100%).</summary>
    internal bool DpsSpeedSlider(float width, string tip) {
        // (yours, always - the same one the heart's wheel turns; not an actor's picked in GPose)
        var changed = false;
        ImGui.SetNextItemWidth(width - ImGui.CalcTextSize("Speed").X - ImGui.GetStyle().ItemInnerSpacing.X);
        var speedPercent = (int)MathF.Round(Math.Clamp(config.DpsSpeed, 0f, 4f) * 100f);
        if(ImGui.SliderInt("Speed##dpsspeed", ref speedPercent, 0, 400, "%d%%")) { setSpeed(speedPercent / 100f); changed = true; }
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { setSpeed(1f); changed = true; }
        // (the wheel over it: as over the heart - 5% a notch)
        if(ImGui.IsItemHovered() && !ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0) { setSpeed(MathF.Round((config.DpsSpeed + ImGui.GetIO().MouseWheel * 0.05f) * 20f) / 20f); changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Show(null, tip, ("Adjust by 5%", "Wheel"), ("Reset to 100%", "RMB"));
        return changed;
    }

    internal readonly record struct Spot(int Which, string Letter, string Name, string Short, string Word);

    // (the tiles put Titjob before the hands - a combo's index is the spot number)
    private static readonly Spot[] spots = [
        new(0, "P", "Pussy", "Pussy", "pussy"),
        new(1, "A", "Anus", "Anus", "butthole"),
        new(2, "O", "Oral", "Oral", "mouth"),
        new(DpsTits, "T", "Titjob", "Tits", "tits"),
        new(DpsLeftHand, "L", "Left hand", "L Hand", "lhand"),
        new(DpsRightHand, "R", "Right hand", "R Hand", "rhand"),
    ];
    private static readonly Spot[] byNumber = spots.OrderBy(spot => spot.Which).ToArray();
    private static readonly string[] names = Array.ConvertAll(byNumber, spot => spot.Name);

    internal static ReadOnlySpan<Spot> Spots => spots;
    internal static Spot SpotAt(int which) => byNumber[which];
    internal static bool SpotCombo(string id, ref int current) => ImGui.Combo(id, ref current, names, names.Length);
    internal static string DpsCommandText(int which, bool bottom) => CommandTable.DpsText(bottom, byNumber[which].Word);

    internal bool Lit(int which, bool bottom) =>
        (bottom ? dps.ReceivingIn(which) : dps.GivingIn(which)) || (which == DpsTits && grabTits.GrabbingTits);

    /// <summary>Any going on with you, or asked for: there's something to stop here.</summary>
    internal bool AnyOn => dps.AnyWithYou || grabTits.GrabbingTits;

    // (the mouth, a hand: clicked - which part, picked from a little list: in front, or the butthole)
    private int partPickWhich = -1;
    private bool partPickBottom, partPickOpen;

    /// <summary>A spot's tile clicked: the mouth and hands ask which part first - the rest start at once.</summary>
    internal void DpsSpotClicked(int which, bool bottom) {
        if(which != 2 && !DpsLink.Hand(which) && which != DpsTits) { dpsCommands.DpsCommand(which, bottom); return; }
        partPickWhich = which;
        partPickBottom = bottom;
        partPickOpen = true;
    }

    /// <summary>The part picker, under the tile clicked (drawn once a frame, wherever DPS tiles are).</summary>
    internal void DpsPartPicker() {
        if(partPickOpen) { ImGui.OpenPopup("##dpspart"); partPickOpen = false; }
        if(!PluginTip.BeginPopup("##dpspart")) return;
        var which = partPickWhich;
        // (the breasts: your hands on them - or a titjob)
        if(which == DpsTits) {
            ImGui.TextDisabled("Tits");
            var titjob = partPickBottom ? dps.ReceivingIn(DpsTits) : dps.GivingIn(DpsTits);
            if(ImGui.Selectable("Grab Tits##titsgrab", grabTits.GrabbingTits)) { grabTits.ToggleGrabTits(); ImGui.CloseCurrentPopup(); }
            if(ImGui.IsItemHovered()) PluginTip.Text(grabTits.GrabbingTits ? "Let go." : "Both your hands on your target's breasts - nobody targeted: your own -\nsqueezing, rolling, pulling and lifting them.");
            if(ImGui.Selectable("Titjob##titsjob", titjob)) { dpsCommands.DpsCommand(DpsTits, partPickBottom); ImGui.CloseCurrentPopup(); }
            PluginTip.EndPopup();
            return;
        }
        var going = dps.DpsAnalGoing(which, partPickBottom);
        var front = dps.DpsFrontWord(which, partPickBottom);
        ImGui.TextDisabled(which == 2 ? "Mouth on" : DpsLink.Hand(which) ? (which == DpsLeftHand ? "Left hand on" : "Right hand on") : DpsNames[which]);
        // (your hand on a penis: stroked - or tapped, whether it's read as the flaccid one or not)
        var tapPick = DpsLink.Hand(which) && handDpsEdit.HandIsMine(partPickBottom);
        var tapping = tapPick && handDpsEdit.HandMotionOf(which) == 2;
        if(ImGui.Selectable($"{front}##partfront", going == false && !tapping)) {
            // (picked: stroked - whatever the shaft's read as, flaccid or caged; switched over while going: HandDps sees it)
            if(tapPick) handDpsEdit.SetHandMotion(which, 1);
            if(going != false) dpsCommands.DpsCommand(which, partPickBottom, false);
            ImGui.CloseCurrentPopup();
        }
        if(tapPick && ImGui.Selectable("Tapping##parttap", going == false && tapping)) {
            handDpsEdit.SetHandMotion(which, 2);
            if(going != false) dpsCommands.DpsCommand(which, partPickBottom, false);
            ImGui.CloseCurrentPopup();
        }
        if(tapPick && ImGui.IsItemHovered()) PluginTip.Text("Tapped with the hand instead of stroked.");
        if(ImGui.Selectable($"Butthole##partback", going == true)) { if(going != true) dpsCommands.DpsCommand(which, partPickBottom, true); ImGui.CloseCurrentPopup(); }
        if(going != null) {
            ImGui.Separator();
            if(ImGui.Selectable("Stop##partstop")) { dpsCommands.DpsCommand(which, partPickBottom, going.Value); ImGui.CloseCurrentPopup(); }
        }
        PluginTip.EndPopup();
    }
}

/// <summary>Draws the DPS window body showing active interactions, give/receive role toggles, and settings sections.</summary>
internal sealed class DpsPanel(Settings config, DpsPanel.Now now, DpsButtons buttons, KeyBindings bindings,
    DpsPick dpsPick, TestToy testToy, DpsRates dpsRates, DpsCommands dpsCommands, ClimaxHearts hearts,
    Toybox toybox, Window toyboxWindow, DpsPosePage dpsPosePage, LineUps lineUps, DpsProfiles dpsProfiles,
    DpsPresets dpsPresets, Window dpsConfigWindow, OptionsWindow optionsWindow, Action save) {
    /// <summary>The heart's button: its buttons out (Cum, Clean up) - or away again. Lit while it's out.</summary>
    private bool HeartRound(string id, float size) {
        var lit = hearts.HeartForced;
        var pressed = RoundTile("heart" + id, FontAwesomeIcon.Heart, null, size, lit, DpsPink, DpsPinkLit);
        Tip(lit ? "The heart: away again (/slappy climax)" : "The heart, with its buttons - Cum, Clean up (/slappy climax)");
        if(pressed) hearts.HeartToggle();
        return pressed;
    }

    /// <summary>Give or receive: one switch, both words (what TOP / BOT mean, said plainly) - drawn where the cursor is; its width out.</summary>
    private bool DpsRoleSwitch(float most, out float totalWidth) {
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

    internal float WantHeight { get; private set; }

    /// <summary>The DPS window's insides, at the width it has (DpsWindows.cs sizes and scales it).</summary>
    internal bool Draw(float width) {
        WantHeight = 0f;
        if(SelfLalafell) {
            dpsPick.Cancel();
            testToy.Drop();
            ImGui.TextDisabled("The dynamic penetration system isn't available to Lalafell.");
            return false;
        }
        var draw = ImGui.GetWindowDrawList();
        var left = ImGui.GetCursorScreenPos().X;
        var gap = 5 * Scale;

        var active = DrawNow(draw, left, width);
        var changed = DrawStart(left, width, gap, active);
        changed |= DrawSettings(draw, left, width, gap);
        return changed;
    }

    internal readonly record struct Choice(string[] Names, int Current, Action<int> Set);
    internal readonly record struct Row(string Who, Vector4 Edge, int Which, Action<int>? Switch, string? Rate, float? Deep,
        Action? End, (nint Owner, int Kind)? Slide, string Word) {
        internal Choice? Pick { get; init; }
        internal Choice? Mode { get; init; }
        internal Action? Cog { get; init; }
    }

    internal sealed class Now(Settings config, Scene scene, DpsSession dps, DpsSession.People people,
        DpsActors dpsActors, PosedDps posedDps, DpsCommands dpsCommands, DpsRates dpsRates, Climaxes climaxes,
        TestToy testToy, GrabTits grabTits, ToyRemote toyRemote, Carrying carrying, Holds holds, HoldPoses holdPoses,
        Leashes leashes, Action save) {
        internal List<Row> Rows() {
            var rows = new List<Row>();
            if(SelfActor()?.Address is { } me) {
                AddDps(rows, me);
                AddTestToy(rows);
            }
            AddGrabTits(rows);
            foreach(var (label, stop) in toyRemote.RemoteToyRows())
                rows.Add(new(label, DpsPink, -1, null, null, null, stop, null, "Toy remote"));
            if(Client.IsGPosing) {
                AddCarries(rows);
                AddHandHolds(rows);
                AddLeashes(rows);
            }
            return rows;
        }

        private void AddDps(List<Row> rows, nint me) {
            foreach(var (from, on, which, _) in scene.Dps) {
                // (GPose: every one posed there - whoever's in it)
                var posed = Client.IsGPosing;
                if(!posed && from != me && on != me) continue;
                // (fingering her: the hand's the one giving, she's taking - the other way round from a shaft)
                var fingers = DpsLink.Hand(which) && scene.Strokes.Fingers(from, on, which);
                var giving = fingers ? on == me : from == me;
                var other = giving ? (fingers ? from : on) : (fingers ? on : from);
                // (a posed hand: whose hand it is first - the one doing it)
                var who = posed ? (from == on ? $"{dpsActors.ShownNameOf(from)}, on themselves" : DpsLink.Hand(which) || posedDps.DpsPoseRim(from, on, which) ? $"{dpsActors.ShownNameOf(on)}  →  {dpsActors.ShownNameOf(from)}" : $"{dpsActors.ShownNameOf(from)}  →  {dpsActors.ShownNameOf(on)}")
                    : from == on ? "You, on yourself" : giving ? $"You  →  {dpsActors.ShownNameOf(other)}" : $"{dpsActors.ShownNameOf(other)}  →  You";
                Action<int>? sw = dps.CanSwitchDps(from, on, which) ? hole => dpsCommands.SwitchDps(from, on, which, hole) : null;
                var (f, o, w) = (from, on, which);
                if(DpsLink.Hand(which)) {
                    var hand = which - DpsLeftHand;
                    var speed = on == me ? (config.HandStrokes is { Length: 2 } strokes ? strokes[hand].Speed : 0f)
                        : people.RemoteFor(on)?.Hands[hand] is { Stroking: true } held ? held.Grip.StrokeSpeed : 0f;
                    // (fingering her, not stroking: said so)
                    rows.Add(new(who, giving ? Amber : DpsPink, which, sw, fingers ? (speed > 0 ? $"fingering {speed:0} / min" : "fingering") : speed > 0 ? $"{speed:0} / min" : "stroking", null, () => dpsCommands.DpsEnd(f, o, w),
                        dpsRates.RateSlides(on, hand) ? (on, hand) : null, fingers ? "fingering " : string.Empty));
                } else if(which == 2) {
                    // (the mouth, moved by its owner's settings: its speed - licking: nothing's in anything, no depth)
                    var moved = false; var licks = false;
                    if(scene.Mouths.Between(from, on) is { } oral) { moved = true; licks = oral.Lick; }
                    if(!moved) licks = climaxes.OralLicked(from, on, which);
                    var kind = licks ? DpsRates.RateLick : DpsRates.RateBob;
                    rows.Add(new(who, giving ? Amber : DpsPink, which, sw, licks ? "licking" : null, licks ? null : dpsCommands.DpsInsideNow(from, on, which) ?? 0f, () => dpsCommands.DpsEnd(f, o, w),
                        moved && dpsRates.RateSlides(on, kind) ? (on, kind) : null, licks ? "licking " : string.Empty));
                } else rows.Add(new(who, giving ? Amber : DpsPink, which, sw, null, dpsCommands.DpsInsideNow(from, on, which) ?? 0f, () => dpsCommands.DpsEnd(f, o, w), null, string.Empty));
            }
        }

        private void AddTestToy(List<Row> rows) {
            if(testToy.On && testToy.Shown is >= 0 and <= 2 and var propAt)
                rows.Add(new("Test Toy  →  You", Teal, propAt, null, null, testToy.Deep, testToy.Drop, null, string.Empty));
            else if(testToy.On && testToy.Shown is >= 3 and <= 5 and var propHands) {
                // (in your hands: which - their stroke speed)
                var hand = propHands == 4 ? 1 : 0;
                var speed = config.HandStrokes is { Length: 2 } toyStrokes && toyStrokes[hand] != null ? toyStrokes[hand].Speed : 0f;
                rows.Add(new("You  →  Test Toy", Teal, propHands == 4 ? DpsRightHand : DpsLeftHand, null, propHands == 5 ? "both hands" : $"{speed:0} / min", null, testToy.Drop, null, string.Empty));
            }
        }

        private void AddGrabTits(List<Row> rows) {
            if(!grabTits.GrabbingTits) return;
            var mode = new Choice(GrabTits.GrabTitsModeNames, config.GrabTitsMode, to => grabTits.SetGrabTitsMode(to));
            rows.Add(new(grabTits.GrabTitsWho, Amber, -1, null, null, null, () => grabTits.ToggleGrabTits(), null, "Grab Tits") { Mode = mode });
        }

        private void AddCarries(List<Row> rows) {
            foreach(var sc in carrying.SceneCarries) {
                var (c, d) = (sc.Carrier, sc.Carried);
                // (the way of carrying: picked here - the carrier's own list isn't up for an actor)
                var pick = new Choice(CarryData.CarryOrderNames, sc.Way, to => sc.Way = to);
                // (the cog: where the carried one is, off where that way has them - as the carry window's sliders)
                void Cog() {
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
                }
                rows.Add(new($"{dpsActors.ShownNameOf(c)}  →  {dpsActors.ShownNameOf(d)}", Teal, -1, null, null, null, () => carrying.SceneCarryRemove(c, d), null, "Carry") { Pick = pick, Cog = Cog });
            }
        }

        private void AddHandHolds(List<Row> rows) {
            foreach(var (giver, receiver, hold) in holds.GposeHandHolds()) {
                var (g, r, h) = (giver, receiver, hold);
                var pick = new Choice(HoldPoses.SceneHoldNames, holdPoses.SceneHoldPick(g, r), to => holdPoses.SceneHoldPickSet(g, r, to));
                rows.Add(new($"{dpsActors.ShownNameOf(g)}  →  {dpsActors.ShownNameOf(r)}", Teal, -1, null, null, null, () => h.LetGo(HandRelease.GPose), null, "Hand hold") { Pick = pick });
            }
        }

        private void AddLeashes(List<Row> rows) {
            foreach(var (holder, line) in leashes.PoseSnapshot()) {
                var (h, l) = (holder, line.Actor);
                var ln = line;
                // (the cog: this leash's own - its length, the hand it's in, its look, its clip - and the chain's, all of them)
                void Cog() {
                    var length = Math.Max((int)MathF.Round(ln.Length * 100), 10);
                    ImGui.SetNextItemWidth(150 * Scale);
                    if(ImGui.SliderInt(ln.Balloon ? "String length##plen" : "Chain length##plen", ref length, 10, 100, "%d%%")) Leashes.SetPoseLength(ln, Math.Clamp(length / 100f, 0.1f, 1f));
                    if(ImGui.Button($"{(ln.Side == 0 ? "Left hand" : "Right hand")}##pside")) leashes.SetPoseHand(ln, 1 - ln.Side);
                    if(ImGui.IsItemHovered()) PluginTip.Action("Switch hands");
                    if(!ln.Balloon) {
                        ImGui.SetNextItemWidth(150 * Scale);
                        if(ImGui.BeginCombo("Look##plook", LeashSkinName(ln.Skin))) {
                            foreach(var (skinId, skinName, _) in LeashSkins)
                                if(ImGui.Selectable(skinName, skinId == SkinPart(ln.Skin)) && skinId != SkinPart(ln.Skin))
                                    leashes.PoseLeashAdd(h, l, ln.Side, KnownSkin(LookKey(TypePart(ln.Skin), skinId, HandlePart(ln.Skin))));
                            ImGui.EndCombo();
                        }
                        if(ln.SpotRest != null && ImGui.Button("Clip back##pclip")) Leashes.ClipBack(ln);
                    }
                    ImGui.Separator();
                    var size = (int)MathF.Round(Math.Clamp(config.LeashChainScale, 0.5f, 2f) * 100);
                    ImGui.SetNextItemWidth(150 * Scale);
                    if(ImGui.SliderInt(ln.Balloon ? "String scale##pscale" : "Chain scale##pscale", ref size, 50, 200, "%d%%")) config.LeashChainScale = Math.Clamp(size / 100f, 0.5f, 2f);
                    if(ImGui.IsItemDeactivatedAfterEdit()) save();
                    if(!ln.Balloon) {
                        var off = (int)MathF.Round(config.LeashClearance * 100);
                        ImGui.SetNextItemWidth(150 * Scale);
                        if(ImGui.SliderInt("Keeps off the body##pclear", ref off, 0, 50, "%d cm")) config.LeashClearance = Math.Clamp(off / 100f, 0f, 0.5f);
                        if(ImGui.IsItemDeactivatedAfterEdit()) save();
                        ImGui.TextDisabled("Ctrl + click / drag on the leashed one: where it's clipped on.");
                    }
                }
                rows.Add(new($"{dpsActors.ShownNameOf(h)}  →  {dpsActors.ShownNameOf(l)}", Teal, -1, null, null, null, () => leashes.RemovePoseLeash(h, l), null, line.Balloon ? "Balloon" : "Leash") { Cog = Cog });
            }
        }
    }

    private bool DrawNow(ImDrawListPtr draw, float left, float width) {
        var rows = now.Rows();
        float closeAtX(Vector2 rowAt, float rowWidth) => rowAt.X + rowWidth - 20 * Scale - 6 * Scale;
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
                if(DpsButtons.SpotCombo($"##dpsnowspot{i}", ref current) && current != which) doSwitch(current);
                DpsComboStyle(false);
                Tip("Switch to another spot - right away, as you are now");
            } else if(rows[i].Pick is { } pick) {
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
                var chipText = which < 0 ? word : DpsButtons.SpotAt(Math.Clamp(which, 0, 5)).Name;   // (not a DPS: what it is)
                var chip = new Vector2(ImGui.CalcTextSize(chipText).X + 24 * Scale, ImGui.GetFrameHeight());
                var chipAt = ImGui.GetCursorScreenPos();
                draw.AddRectFilled(chipAt, chipAt + chip, ImGui.GetColorU32(TileBg), chip.Y / 2);
                draw.AddText(chipAt + new Vector2(12 * Scale, (chip.Y - ImGui.GetTextLineHeight()) / 2), ImGui.GetColorU32(Soft), chipText);
                spotWidth = chip.X;
            }
            x += spotWidth + 14 * Scale;
            // (the cog: this one's own settings - a carry's, a leash's)
            if(rows[i].Cog is { } cogBody) {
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
            if(rows[i].Mode is { } modes && metricRight - x > 44 * Scale) {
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
                    var speed = Math.Clamp(config.GrabTitsSpeed, 0.25f, 3f) * 100f;
                    var speedFormat = ImGui.CalcTextSize("Speed 300%").X + 14 * Scale <= speedWidth ? "Speed %.0f%%" : "%.0f%%";
                    if(ImGui.SliderFloat($"##dpsnowspeed{i}", ref speed, 25f, 300f, speedFormat)) config.GrabTitsSpeed = Math.Clamp(speed / 100f, 0.25f, 3f);
                    if(ImGui.IsItemDeactivatedAfterEdit()) save();
                    if(ImGui.IsItemHovered() && !ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0) { config.GrabTitsSpeed = Math.Clamp(MathF.Round((speed + ImGui.GetIO().MouseWheel * 5f) / 5f) * 5f / 100f, 0.25f, 3f); save(); }
                    if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.GrabTitsSpeed = 1f; save(); }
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
                        buttons.DepthMarks(draw, $"dpsrow{who}{which}", bobbed, barLeft, barY - 0.5f * Scale, barRight - barLeft);
                    }
                } else {
                    sliderWidth = MathF.Min(right - x, 170 * Scale);
                    sliderLeft = right - sliderWidth;
                    if(DpsLink.Hand(which) && sliderLeft - x > 18 * Scale) IconText(draw, new Vector2(sliderLeft - 12 * Scale, at.Y + height / 2), FontAwesomeIcon.HandPaper, Muted, 0.75f);
                }
                var (least, most) = DpsRates.RateRange[sliding.Kind];
                var shown = dpsRates.RateShown(sliding.Owner, sliding.Kind);
                var value = float.IsFinite(shown) ? Math.Clamp(shown, least, most) : least;
                // (what it's doing said too, where it fits)
                var format = ImGui.CalcTextSize($"{word}000 / min").X + 14 * Scale <= sliderWidth ? $"{word}%.0f / min" : ImGui.CalcTextSize("000 / min").X + 14 * Scale <= sliderWidth ? "%.0f / min" : "%.0f";
                ImGui.SetCursorScreenPos(new Vector2(sliderLeft, at.Y + (height - ImGui.GetFrameHeight()) / 2));
                ImGui.SetNextItemWidth(sliderWidth);
                ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2);
                ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, ImGui.GetFrameHeight() / 2);
                if(ImGui.SliderFloat($"##dpsnowrate{i}", ref value, least, most, format)) dpsRates.RateChange(sliding.Owner, sliding.Kind, value);
                ImGui.PopStyleVar(2);
                if(ImGui.IsItemHovered() && !ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0) dpsRates.RateChange(sliding.Owner, sliding.Kind, MathF.Round((value + ImGui.GetIO().MouseWheel * 5f) / 5f) * 5f);
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) dpsRates.RateReset(sliding.Owner, sliding.Kind);
                if(ImGui.IsItemHovered()) {
                    const string note = "Both partners can adjust the speed.";
                    if(dpsRates.RateMine(sliding.Owner, sliding.Kind))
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
                    buttons.DepthMarks(draw, $"dpsrow{who}{which}", inside, barLeft, barY - 0.5f * Scale, barRight - barLeft);
                }
            }
            ImGui.SetCursorScreenPos(new Vector2(left, at.Y + height + 3 * Scale));
        }
        if(rows.Count > 0) ImGui.Dummy(new Vector2(1, 4 * Scale));
        return rows.Count > 0;
    }

    private bool DrawStart(float left, float width, float gap, bool active) {
        var changed = false;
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
            // (Toys: right after Give / Receive - lit while one's held, and there then with 18+ options out of sight too)
            var toysOut = toyboxWindow.IsOpen || toybox.Holds;
            var toysSize = new Vector2(ImGui.CalcTextSize("Toys").X + 36 * Scale, segment.Y);
            var toysAt = new Vector2(segAt.X + segmentWidth + 8 * Scale, segAt.Y);
            if(toysOut || AdultOptions.AdultShown(config)) {
                ImGui.SetCursorScreenPos(toysAt);
                if(ToyButton("dpstoybox", "Toys", toysSize, toysOut)) toyboxWindow.Toggle();
                Tip("Toys to hold in either hand");
            } else toysSize.X = 0;
            if(active) {
                // (Stop all: between the switch and Auto align - only while something's going on)
                var stopSize = new Vector2(ImGui.CalcTextSize("STOP").X + 14 * Scale, ImGui.GetTextLineHeight() + 4 * Scale);
                var alignWidth = ImGui.CalcTextSize("Align").X + 8 * Scale + 36 * Scale;
                var stopX = MathF.Max(toysAt.X + toysSize.X + 6 * Scale, left + inner - alignWidth - 22 * Scale - stopSize.X);
                ImGui.SetCursorScreenPos(new Vector2(stopX, segAt.Y + (segment.Y - stopSize.Y) / 2));
                if(DpsPill("dpsstopall", "STOP", stopSize, Look.Stop)) { dpsCommands.DpsStopAll(); testToy.Drop(); }
                Tip("Ends every one going on with you - yours, and anyone's");
            }
            ImGui.SetCursorScreenPos(afterSwitch);
            ImGui.SetCursorScreenPos(new Vector2(left, segAt.Y + segment.Y + gap));
            // (the spots: short words, as many across as fit - the rest wrap)
            var least = 58 * Scale;
            var spots = DpsButtons.Spots;
            var across = Math.Clamp((int)MathF.Floor((inner + gap) / (least + gap)), 1, spots.Length);
            var tile = (inner - gap * (across - 1)) / across;
            var spotsAt = ImGui.GetCursorScreenPos();
            for(var k = 0; k < spots.Length; k++) {
                var spot = spots[k];
                var which = spot.Which;
                var column = k % across;
                var row = k / across;
                ImGui.SetCursorScreenPos(spotsAt + new Vector2(column * (tile + gap), row * (tileHeight + gap)));
                var lit = buttons.Lit(which, bottom);
                if(TextTile($"dpsgo{(bottom ? "r" : "g")}{which}", spot.Short, tile, tileHeight, lit, bottom ? DpsPinkLit : AmberLit)) buttons.DpsSpotClicked(which, bottom);
                bindings.BindPopup($"{(bottom ? "r" : "g")}{which}", spot.Name, null, DpsButtons.DpsCommandText(which, bottom));
            }
            buttons.DpsPartPicker();
            var spotRows = (spots.Length + across - 1) / across;
            ImGui.SetCursorScreenPos(new Vector2(left, spotsAt.Y + spotRows * (tileHeight + gap) + 3 * Scale));
            // (how fast you and your partner go - right-click: back to 100%)
            changed |= buttons.DpsSpeedSlider(width, "How fast you and your partner go");
            ImGui.SetCursorScreenPos(new Vector2(left, ImGui.GetCursorScreenPos().Y + 3 * Scale));
        } else {
            dpsPosePage.DpsPose();
            ImGui.Dummy(new Vector2(1, 8 * Scale));
        }
        return changed;
    }

    private bool DrawSettings(ImDrawListPtr draw, float left, float width, float gap) {
        var changed = false;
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
                if(ActionButton("##dpssyncanims", FontAwesomeIcon.Sync, compact ? null : syncLabel, syncSize, false, Sky, TileBg)) lineUps.SyncAll();
                Tip("Start everyone's DPS animations around you over together - on your screen");
            }
        }
        ImGui.SetCursorScreenPos(new Vector2(left, barAt.Y + barHeight + 4 * Scale));
        if(!open) return changed;   // (folded: just its name)
        // (GPose, or an actor of yours about: whose settings these are - yours, or an actor's own - above the presets)
        dpsProfiles.DrawGposeProfilePicker(Scale);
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
            changed |= dpsPresets.Draw(Scale, presetWidth / Scale, false);
            DpsComboStyle(false);
            var presetEnd = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(new Vector2(left + width - setupSize.X, rowAt.Y));
            if(ActionButton("##dpssetup", FontAwesomeIcon.SlidersH, setupLabel, setupSize, false, Amber, TileBg)) dpsConfigWindow.Toggle();
            Tip("Where your spots are and how they're entered");
            ImGui.SetCursorScreenPos(new Vector2(left + width - setupSize.X - gap - toySize.X, rowAt.Y));
            var toyOn = testToy.On;
            if(ToyButton("dpstoy", toyLabel, toySize, toyOn)) testToy.Toggle();
            Tip(toyOn ? "Put the test toy away" : "A pink toy of your own, on your screen only, going in and out by itself - you react to it as to a pair's");
            ImGui.SetCursorScreenPos(new Vector2(left, MathF.Max(presetEnd.Y, rowAt.Y + pillHeight + 4 * Scale)));
        }
        optionsWindow.DpsSearchBox(width);
        // (the sections: thin dropdowns, each lit while in use - scrolling in whatever height the window has left)
        var rest = MathF.Max(ImGui.GetContentRegionAvail().Y, 60 * Scale);
        var sectionsTop = ImGui.GetCursorPosY();
        if(ImGui.BeginChild("##dpssections", new Vector2(width, rest), false)) {
            DpsHeaderStyle(true);
            ImGui.PushItemWidth(MathF.Min(200 * Scale, width - 120 * Scale));
            changed |= optionsWindow.DpsResults(config);
            ImGui.PopItemWidth();
            DpsHeaderStyle(false);
            WantHeight = sectionsTop + ImGui.GetCursorPosY();   // (all of what's open in there, whole)
        }
        ImGui.EndChild();
        return changed;
    }
}
