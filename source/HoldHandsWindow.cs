using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// Holding hands: a small window like the carry one - who, the ways of holding them (both hands one of them), where they
// stand (left / right, forward / back of you), and let go. Opens as the hands join; gone once nobody's hand is held.
public sealed partial class Plugin {
    internal Window holdHandsWindow = null!;
    private nint holdWindowFor;   // (who it was opened for: a new partner opens it again)

    /// <summary>(Every frame.) Opened as a hand's joined with someone new; closed once no hand's held.</summary>
    private void HoldHandsWindowTick() {
        var partner = HandPartner();
        if(partner == 0) { holdWindowFor = 0; if(holdHandsWindow.IsOpen) holdHandsWindow.IsOpen = false; return; }
        if(partner != holdWindowFor) { holdWindowFor = partner; holdHandsWindow.IsOpen = true; }
    }

    /// <summary>The ways of holding hands, in the order /slappy cpose goes: hand in hand ones, then both hands.</summary>
    internal static string HoldName(int kind, bool facing) => kind >= 0 ? HoldKinds[kind].Name : facing ? "Both hands" : "Hand in hand";

    /// <summary>This way (an index into the side or face list) for you two: your step set so the two counts add up to it.</summary>
    private void SetHoldPose(nint partner, int index, bool facing) {
        var list = facing ? FaceKinds : SideKinds;
        PickHoldStep(partner, index);
        Log.Trace("hands", $"hold pose: {HoldName(list[index], facing)}");
    }

    /// <summary>Your hand that holds theirs - its side (-1: none of yours does).</summary>
    private int MyHandOn(nint partner) {
        for(var s = 0; s < 2; s++)
            if(hands[s] is { Releasing: false, Leash: false } h && h.Actor == partner && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand) return s;
        return -1;
    }

    /// <summary>Both hands held (face to face) - or back to one. False: you don't hold their hand (they hold yours: theirs to change).</summary>
    private unsafe bool SetBothHands(nint partner, bool both) {
        var mine = MyHandOn(partner);
        if(mine < 0) { Say("[Slappy & Grabby] they're the one holding your hand - they can change that."); return false; }
        var other = 1 - mine;
        if(both) {
            if(hands[other] is { Releasing: false } busy && busy.Actor == partner) return true;
            if(hands[other] is { Releasing: false }) { Say("[Slappy & Grabby] your other hand's busy."); return false; }
            var them = ObjectAt(partner);
            if(them == null) return false;
            var theirAt = (Vector3)them->Position;
            var hold = new HandHold {
                Side = other, Actor = partner, Zone = ZoneDef.HandZone(1 - other),
                Part = { HasTarget = true, Size = 1, SurfaceWorld = theirAt + Vector3.UnitY, OutwardWorld = Vector3.UnitZ, UpWorld = Vector3.UnitY },
            };
            hands.Take(other, hold);
            StartGrip(hold, hold.Part.SurfaceWorld);
            bothFaceNow.Add(LedKey(partner));   // (face to face straight away - not only once you walk: LeadWalk.cs)
            Log.Trace("hands", "hold pose: both hands");
        } else {
            // (the hand in the other side's hand let go - the one toward them kept)
            if(hands[other] is { Releasing: false } h && h.Actor == partner) h.LetGo(HandRelease.HandsParted);
            Log.Trace("hands", "hold pose: back to one hand");
        }
        return true;
    }

    // ---- where they stand: left / right and forward / back of you, as you hold their hand (one way for hand in hand
    // and arm round, one for face to face) - kept in your settings, sent to them. Either of you can move it: the last
    // one to has it (theirs, set as you're placed by them, turned round to you placed by you)
    private double holdNudgeAt;   // (when you last moved it: unix seconds)

    // (three of them: your left hand's one, your right hand's one, and both hands face to face - for the plain way first,
    // then three more for each further way: each way its own)
    private Vector3 HoldNudge(int slot, int kind = -1) {
        var kept = config.HoldNudges;
        var at = (slot + 3 * (kind + 1)) * 3;
        if(kept == null || kept.Length < at + 3) return Vector3.Zero;
        var v = new Vector3(kept[at], 0, kept[at + 2]);
        return float.IsFinite(v.X) && float.IsFinite(v.Z) ? HoldClamp(slot, v) : Vector3.Zero;
    }

    /// <summary>How far left / right each can go: your left hand's one -0.5 to +2 m, your right hand's -2 to +0.5 m;
    /// face to face 2 m either way. (Back / forward: 2 m either way.)</summary>
    internal static (float Min, float Max) HoldXRange(int slot) => slot switch { 0 => (-0.5f, 2f), 1 => (-2f, 0.5f), _ => (-2f, 2f) };
    internal static Vector3 HoldClamp(int slot, Vector3 v) {
        var (min, max) = HoldXRange(slot);
        return new Vector3(Math.Clamp(v.X, min, max), 0, Math.Clamp(v.Z, -2f, 2f));
    }

    /// <summary>Which of your hands this one's in (0 left, 1 right; -1: neither).</summary>
    private int HoldSideOf(nint who) {
        var real = PairOfCopy(who) is var r and not 0 ? r : who;
        for(var s = 0; s < 2; s++) {
            var held = HoldSlotOf(s);
            if(held == 0) continue;
            if(held == who || (PairOfCopy(held) is var hr and not 0 ? hr : held) == real) return s;
        }
        return -1;
    }

    /// <summary>Where this one stands off their spot beside / in front of you: yours, or theirs if they moved it since.</summary>
    internal Vector3 HoldNudgeFor(nint who, bool facing) {
        var side = HoldSideOf(who);
        var slot = facing ? 2 : side < 0 ? 0 : side;
        var mine = HoldNudge(slot, NudgeKind(who, facing));
        var real = PairOfCopy(who) is var r and not 0 ? r : who;
        if(RemoteFor(real) is { HoldNudges: { Length: 6 } theirs } remote && remote.HoldNudgeAt > holdNudgeAt) {
            // (theirs for you: in their other hand to yours - you on their left, they're on your right)
            var theirSlot = facing ? 2 : 1 - slot;
            var v = new Vector3(theirs[theirSlot * 2], 0, theirs[theirSlot * 2 + 1]);
            // (theirs: you off them, as they face - beside you, facing your way: the other way round; face to face: the same)
            return HoldClamp(slot, facing ? v : -v);
        }
        return mine;
    }

    private int NudgeKind(nint who, bool facing) => who != 0 && SelfActor() is { } self ? HoldKindFor(self.Address, who, facing) : -1;

    private void SetHoldNudge(int slot, Vector3 v, nint who = 0, bool facing = false) {
        var size = 9 * (HoldKinds.Length + 1);
        if(config.HoldNudges == null || config.HoldNudges.Length < size) {
            var grown = new float[size];
            if(config.HoldNudges != null) Array.Copy(config.HoldNudges, grown, Math.Min(config.HoldNudges.Length, size));
            config.HoldNudges = grown;
        }
        var at = (slot + 3 * (NudgeKind(who, facing) + 1)) * 3;
        config.HoldNudges[at] = v.X; config.HoldNudges[at + 1] = 0; config.HoldNudges[at + 2] = v.Z;
        holdNudgeAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
    }

    private string HoldNudgeState() {
        if(holdNudgeAt <= 0) return string.Empty;
        // (as for the one you hold hands with now - the way you two hold them)
        var partner = HandPartner();
        int sideKind = NudgeKind(partner, false), faceKind = NudgeKind(partner, true);
        Vector3 left = HoldNudge(0, sideKind), right = HoldNudge(1, sideKind), face = HoldNudge(2, faceKind);
        // ("hnd": "hn" is who your hands just said no to, too - sent after this, it was the one read)
        return FormattableString.Invariant($",\"hnd\":[{left.X:0.###},{left.Z:0.###},{right.X:0.###},{right.Z:0.###},{face.X:0.###},{face.Z:0.###},{holdNudgeAt:0.###}]");
    }

    internal static void ReceiveHoldNudge(RemotePlayer remote, System.Text.Json.JsonElement d) {
        // (an older version sends them as "hn": seven numbers there - the hands' "no" is names)
        if(!(d.TryGetProperty("hnd", out var list) || d.TryGetProperty("hn", out list)) || list.ValueKind != System.Text.Json.JsonValueKind.Array || list.GetArrayLength() != 7 || list[0].ValueKind != System.Text.Json.JsonValueKind.Number) { remote.HoldNudges = null; remote.HoldNudgeAt = 0; return; }
        var v = new float[6];
        for(var i = 0; i < 6; i++) v[i] = list[i].ValueKind == System.Text.Json.JsonValueKind.Number && list[i].TryGetSingle(out var f) && float.IsFinite(f) ? Math.Clamp(f, -2f, 2f) : 0f;
        remote.HoldNudges = v;
        remote.HoldNudgeAt = list[6].ValueKind == System.Text.Json.JsonValueKind.Number && list[6].TryGetDouble(out var t) && double.IsFinite(t) ? remote.PickedAt("hnd", t) : 0;
    }

    // ---- the two hands: who each holds (yours on theirs, or theirs on yours)
    private nint HoldSlotOf(int side) {
        if(hands[side] is { Releasing: false, Leash: false } h && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && SelfActor() is { } me && h.Actor != me.Address) return h.Actor;
        if(holds.Parked[side] is { } parked) return parked.Actor;   // (put aside for a grab)
        if(SelfActor() is not { } self) return 0;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            foreach(var t in remote.Hands)
                if(t is { Releasing: false, Leash: false } && t.Actor == self.Address && ZoneDef.All[t.Zone].Kind == ZoneKind.Hand && ZoneDef.HandSideOf(t.Zone) == side) return remote.Owner;
        }
        return 0;
    }

    /// <summary>Your target's hand taken in this hand of yours (they have to be right by you).</summary>
    private unsafe void HoldTargetWith(int side) {
        if(Objects.LocalPlayer is not { } self) return;
        var who = PickHoldHands(self);
        if(who == 0) { Say("[Slappy & Grabby] target someone within 5 m to hold hands with."); return; }
        if(hands[side] is { Releasing: false }) { Say("[Slappy & Grabby] that hand's busy."); return; }
        var theirAt = (Vector3)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->Position;
        if(Horizontal(theirAt - self.Position).Length() > 1.5f) { Say("[Slappy & Grabby] stand right by them to take their hand."); return; }
        var hold = new HandHold {
            Side = side, Actor = who, Zone = ZoneDef.HandZone(1 - side),
            Part = { HasTarget = true, Size = 1, SurfaceWorld = theirAt + Vector3.UnitY, OutwardWorld = Vector3.UnitZ, UpWorld = Vector3.UnitY },
        };
        hands.Take(side, hold);
        StartGrip(hold, hold.Part.SurfaceWorld);
        if(RemoteFor(who) is { } asked && !HandsAgreed(asked)) Say($"[Slappy & Grabby] asked {NameOf(who)} to hold hands - waiting for them to accept.");
        Log.Trace("hands", $"holding hands ({new OurText(SideName[side])} hand) from the window");
    }

    private readonly HashSet<nint> bothFaceNow = ByAddress.Set();   // (both hands picked: face to face now, standing or not)
    private double holdSwapUntil;   // (two swapped over: they're walked round to their new sides till then)
    private readonly System.Collections.Generic.Dictionary<nint, float> holdSwapSide = ByAddress.Map<float>();   // (...each one's new side: 1 your left, -1 your right)

    /// <summary>The two hands' people swapped over (or one moved to the other hand): each walks round to their new side.</summary>
    private void SwapHoldSlots() {
        var people = new nint[2];
        var mine = new bool[2];
        for(var s = 0; s < 2; s++) {
            people[s] = HoldSlotOf(s);
            mine[s] = hands[s] is { Releasing: false, Leash: false } h && h.Actor == people[s];
        }
        if(people[0] == 0 && people[1] == 0) return;
        if(people[0] != 0 && people[0] == people[1]) return;   // (both hands, one person: face to face)
        // a chain: the one in your hand holds someone else's too (or is held) - you swap places with them: whoever was on
        // their other side holds your hand now, and they go on past you (each one's own plugin sees to their own hands)
        var only = people[0] != 0 && people[1] == 0 ? 0 : people[1] != 0 && people[0] == 0 ? 1 : -1;
        if(only >= 0 && SelfActor() is { } me && LinkedElsewhere(people[only], me.Address) && IdentOf(people[only]) is { Length: > 0 } swapIdent) {
            holdChainTo = swapIdent;
            holdChainCount++;
            holdChainUntil = DateTime.UtcNow.AddSeconds(6);
            Log.Trace("hands", $"holding hands: swapping places with {Who(people[only])} (a chain)");
            if(!mine[only]) return;   // (they hold your hand: their side moves it)
        }
        else if((people[0] != 0 && !mine[0]) || (people[1] != 0 && !mine[1])) { Say("[Slappy & Grabby] they're the one holding your hand - they can change that."); return; }
        // (the hand they'd go to holds something else - a grab, a leash: that stays, nobody's moved onto it)
        for(var s = 0; s < 2; s++)
            if(people[1 - s] != 0 && people[s] == 0 && hands[s] is { Releasing: false }) { Say("[Slappy & Grabby] that hand's busy."); return; }
        var old = new[] { hands[0], hands[1] };
        for(var s = 0; s < 2; s++) {
            var who = people[1 - s];
            if(who == 0) { hands.Drop(s); continue; }
            var was = old[1 - s]!;
            var hold = new HandHold {
                Side = s, Actor = who, Zone = ZoneDef.HandZone(1 - s),
                Part = { HasTarget = true, Size = was.Part.Size, SurfaceWorld = was.Part.SurfaceWorld, OutwardWorld = was.Part.OutwardWorld, UpWorld = was.Part.UpWorld },
            };
            hands.Take(s, hold);
            StartGrip(hold, hold.Part.SurfaceWorld);
            holdSwapSide[LedKey(who)] = s == 0 ? 1f : -1f;
            if(led.TryGetValue(LedKey(who), out var l)) l.Side = s == 0 ? 1f : -1f;
        }
        holdSwapUntil = clock.Elapsed.TotalSeconds + 4;
        Log.Trace("hands", "holding hands: swapped sides");
    }

    // ---- swapping places along a chain: sent to everyone (each one does their own hands)
    private string holdChainTo = string.Empty;
    private int holdChainCount;
    private DateTime holdChainUntil;

    private string HoldChainState() =>
        holdChainTo.Length > 0 && DateTime.UtcNow < holdChainUntil ? $",\"hsw\":\"{holdChainTo}\",\"hswn\":{holdChainCount}" : $",\"hswn\":{holdChainCount}";

    /// <summary>Someone in the chain holds hands with somebody besides you (either holding theirs or theirs holding).</summary>
    private bool LinkedElsewhere(nint who, nint me) {
        var real = PairOfCopy(who) is var r and not 0 ? r : who;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            var theirs = PairOfCopy(remote.Owner) is var ro and not 0 ? ro : remote.Owner;
            foreach(var t in remote.Hands) {
                if(t is not { Releasing: false, Leash: false } || ZoneDef.All[t.Zone].Kind != ZoneKind.Hand) continue;
                var on = PairOfCopy(t.Actor) is var ra and not 0 ? ra : t.Actor;
                if(theirs == real && on != me && on != real) return true;            // (they hold someone else's)
                if(on == real && theirs != me && theirs != real) return true;         // (someone else holds theirs)
            }
        }
        return false;
    }

    /// <summary>(A pair's state:) they swap places with whoever they say. Here: if that's you, let go of everyone but them
    /// (and take theirs in the hand toward who you let go of); if you hold hands with that one, theirs is yours now.</summary>
    private void ReceiveHoldChain(RemotePlayer remote, System.Text.Json.JsonElement d) {
        var count = d.TryGetProperty("hswn", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.Number && n.TryGetInt32(out var c) ? c : 0;
        var was = remote.HoldChainCount;
        remote.HoldChainCount = count;
        if(was < 0 || count <= was || !d.TryGetProperty("hsw", out var to) || to.ValueKind != System.Text.Json.JsonValueKind.String) return;
        var swapper = remote.Owner;
        if(swapper == 0 || !byIdent.TryGetValue(to.GetString() ?? string.Empty, out var swapped) || swapped == 0 || SelfActor() is not { } me) return;
        // (three a second: more than anyone clicks, and each takes seconds to walk - not a stream of them)
        var now = DateTime.UtcNow;
        if((now - remote.HoldSwapsFrom).TotalSeconds >= 1) (remote.HoldSwapsFrom, remote.HoldSwaps) = (now, 0);
        if(++remote.HoldSwaps > 3) return;
        var swapperReal = PairOfCopy(swapper) is var sr and not 0 ? sr : swapper;
        Log.Trace("hands", $"{Who(swapper)} swaps places with {(swapped == me.Address ? "you" : NameOf(swapped))} (a chain)");
        if(swapped == me.Address) {
            // you: everyone but them let go of; their hand moved to the hand toward whoever that was
            var toward = -1;
            for(var s = 0; s < 2; s++) {
                var other = HoldSlotOf(s);
                if(other == 0 || (PairOfCopy(other) is var o and not 0 ? o : other) == swapperReal) continue;
                toward = s;
                if(hands[s] is { Releasing: false } h && h.Actor == other) h.LetGo(HandRelease.HandsParted);
            }
            var mineOn = MyHandOn(swapper) is var m and >= 0 ? m : MyHandOn(swapperReal);
            if(toward >= 0 && mineOn >= 0 && mineOn != toward) MoveHoldTo(mineOn, toward);
            return;
        }
        if(!ObjectAlive(swapperReal)) return;   // (gone since: no hand of theirs to take)
        // you hold hands with the one they swap with: the swapper's hand instead, in the same hand of yours
        for(var s = 0; s < 2; s++) {
            var other = HoldSlotOf(s);
            if(other == 0 || (PairOfCopy(other) is var o and not 0 ? o : other) != (PairOfCopy(swapped) is var so and not 0 ? so : swapped)) continue;
            if(hands[s] is { Releasing: false } h && h.Actor == other) h.LetGo(HandRelease.HandsParted);
            var hold = new HandHold {
                Side = s, Actor = swapperReal, Zone = ZoneDef.HandZone(1 - s),
                Part = { HasTarget = true, Size = 1, SurfaceWorld = hands[s]?.Part.SurfaceWorld ?? Vector3.Zero, OutwardWorld = Vector3.UnitZ, UpWorld = Vector3.UnitY },
            };
            unsafe { hold.Part.SurfaceWorld = (Vector3)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)swapperReal)->Position + Vector3.UnitY; }
            hands.Take(s, hold);
            StartGrip(hold, hold.Part.SurfaceWorld);
            holdSwapSide[LedKey(swapperReal)] = s == 0 ? 1f : -1f;
            holdSwapUntil = clock.Elapsed.TotalSeconds + 4;
            return;
        }
    }

    /// <summary>Your hold moved from one hand to the other (they walk round to that side).</summary>
    private void MoveHoldTo(int from, int to) {
        if(hands[from] is not { Releasing: false } was) return;
        var hold = new HandHold {
            Side = to, Actor = was.Actor, Zone = ZoneDef.HandZone(1 - to),
            Part = { HasTarget = true, Size = was.Part.Size, SurfaceWorld = was.Part.SurfaceWorld, OutwardWorld = was.Part.OutwardWorld, UpWorld = was.Part.UpWorld },
        };
        hands.Drop(from);
        hands.Take(to, hold);
        StartGrip(hold, hold.Part.SurfaceWorld);
        holdSwapSide[LedKey(was.Actor)] = to == 0 ? 1f : -1f;
        holdSwapUntil = clock.Elapsed.TotalSeconds + 4;
    }

    internal bool HoldSwapping {
        get {
            if(clock.Elapsed.TotalSeconds < holdSwapUntil) return true;
            if(holdSwapSide.Count > 0) holdSwapSide.Clear();
            return false;
        }
    }

    internal sealed class HoldHandsWindow(Plugin plugin)
        : ZoomWindow("Holding hands###GrabbySlappyHoldHands", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
        private int dragFrom = -1;

        protected override void DrawBody() {
            var scale = UiScale;
            if(SelfActor() is not { } self || plugin.HandPartner() == 0) { IsOpen = false; return; }
            var width = 170 * scale;
            var height = 26 * scale;
            // the two hands: who's in each (a click on a free one: your target's hand in it; on someone: the next pose -
            // a right click, all of them; drag one onto the other, or the arrows between: swapped), and under each, where
            // that one stands
            var hovered = -1;
            nint[] people = { plugin.HoldSlotOf(0), plugin.HoldSlotOf(1) };
            var partner = people[0] != 0 ? people[0] : people[1];
            var facing = plugin.FacingPair(self.Address, partner);
            var keep = false;
            var swapWidth = plugin.IconButtonWidth(Dalamud.Interface.FontAwesomeIcon.ArrowsAltH);
            // (as wide as its columns, whatever the window is now - see the carry window's)
            if(ImGui.BeginTable("##holdslots", 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoHostExtendX, new Vector2(width * 2 + swapWidth + ImGui.GetStyle().CellPadding.X * 6, 0))) {
                ImGui.TableSetupColumn("##l", ImGuiTableColumnFlags.WidthFixed, width);
                ImGui.TableSetupColumn("##m", ImGuiTableColumnFlags.WidthFixed, swapWidth);
                ImGui.TableSetupColumn("##r", ImGuiTableColumnFlags.WidthFixed, width);
                ImGui.TableNextRow();
                for(var column = 0; column < 3; column++) {
                    ImGui.TableNextColumn();
                    if(column == 1) {
                        // (the arrows: the two swapped over)
                        ImGui.Dummy(new Vector2(0, ImGui.GetTextLineHeightWithSpacing() - ImGui.GetStyle().ItemSpacing.Y));
                        if(IconButton("holdswap", Dalamud.Interface.FontAwesomeIcon.ArrowsAltH)) plugin.SwapHoldSlots();
                        continue;
                    }
                    var side = column == 0 ? 0 : 1;
                    var who = people[side];
                    // (over each: the way you hold that one's hand)
                    if(who != 0) ImGui.TextUnformatted(plugin.FacingPair(self.Address, who) ? HoldName(plugin.HoldKindFor(self.Address, who, true), true) : HoldName(plugin.HoldKindFor(self.Address, who, false), false));
                    else ImGui.TextDisabled(" ");
                    var label = $"{(who != 0 ? plugin.NameOf(who) : "-")}##holdslot{side}";
                    if(who == 0) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.2f, 0.2f, 0.2f, 0.35f));
                    if(dragFrom == side) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.25f, 0.45f, 0.75f, 0.9f));
                    var clicked = ImGui.Button(label, new Vector2(who != 0 ? width - height - 3 * scale : width, height));
                    if(dragFrom == side) ImGui.PopStyleColor();
                    if(who == 0) ImGui.PopStyleColor();
                    {
                        // (which hand: L at the left button's left end, R at the right one's right end)
                        var min = ImGui.GetItemRectMin();
                        var max = ImGui.GetItemRectMax();
                        var letter = side == 0 ? "L" : "R";
                        var size = ImGui.CalcTextSize(letter);
                        var pad = ImGui.GetStyle().FramePadding.X;
                        var at = new Vector2(side == 0 ? min.X + pad : max.X - pad - size.X, (min.Y + max.Y - size.Y) / 2);
                        ImGui.GetWindowDrawList().AddText(at, ImGui.GetColorU32(ImGuiCol.TextDisabled), letter);
                    }
                    if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)) hovered = side;
                    if(who != 0 && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4 * scale)) dragFrom = side;
                    if(clicked && who == 0 && dragFrom < 0) plugin.HoldTargetWith(side);
                    if(who == 0) continue;
                    if(clicked && dragFrom < 0) plugin.NextHoldPose(who);
                    if(PluginTip.BeginPopup($"##holdposes{side}", contextItem: true)) { PosesMenu(self.Address, who, people); PluginTip.EndPopup(); }
                    ImGui.SameLine(0, 3 * scale);
                    ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.62f, 0.12f, 0.12f, 0.9f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.18f, 0.18f, 1f));
                    if(ImGui.Button($"x##holdgo{side}", new Vector2(height, height))) {
                        if(plugin.hands[side] is { Releasing: false } h && h.Actor == who) h.LetGo(HandRelease.HandsParted);
                        else plugin.ReleaseHandsOn(who);
                        if(people[1 - side] == 0 || people[1 - side] == who) { plugin.holdHandsMode.On = false; plugin.holdHandsCommand = false; }
                    }
                    ImGui.PopStyleColor(2);
                    // where this one stands (both hands, face to face: the one pair of sliders, under the left)
                    if(facing && people[0] == people[1] && side == 1) continue;
                    var slot = facing && people[0] == people[1] ? 2 : side;
                    var nudge = plugin.HoldNudgeFor(who, facing && people[0] == people[1]);
                    // (each with a little reset button before it)
                    var reset = height * 0.8f;
                    var sliderWidth = width - reset - ImGui.GetStyle().ItemInnerSpacing.X - ImGui.CalcTextSize("L/R").X - ImGui.GetStyle().ItemInnerSpacing.X;
                    if(ResetButton($"holdresetx{side}", reset)) { nudge.X = 0; plugin.SetHoldNudge(slot, nudge, who, facing && people[0] == people[1]); keep = true; }
                    ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                    var x = nudge.X;
                    var (xMin, xMax) = HoldXRange(slot);
                    ImGui.SetNextItemWidth(sliderWidth);
                    if(ImGui.SliderFloat($"L/R##holdx{side}", ref x, xMin, xMax, "%.2f m")) { nudge.X = Math.Clamp(x, xMin, xMax); plugin.SetHoldNudge(slot, nudge, who, facing && people[0] == people[1]); }
                    keep |= ImGui.IsItemDeactivatedAfterEdit();
                    if(ResetButton($"holdresetz{side}", reset)) { nudge.Z = 0; plugin.SetHoldNudge(slot, nudge, who, facing && people[0] == people[1]); keep = true; }
                    ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                    var z = nudge.Z;
                    ImGui.SetNextItemWidth(sliderWidth);
                    if(ImGui.SliderFloat($"B/F##holdz{side}", ref z, -2f, 2f, "%.2f m")) { nudge.Z = z; plugin.SetHoldNudge(slot, nudge, who, facing && people[0] == people[1]); }
                    keep |= ImGui.IsItemDeactivatedAfterEdit();
                }
                ImGui.EndTable();
            }
            if(keep) plugin.Save();
            if(dragFrom >= 0 && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
                if(hovered >= 0 && hovered != dragFrom) plugin.SwapHoldSlots();
                dragFrom = -1;
            }
        }

        /// <summary>A small square button with the reset arrow in it.</summary>
        private static bool ResetButton(string id, float size) {
            using var iconFont = SharpFonts.Icon();
            return ImGui.Button($"{Dalamud.Interface.FontAwesomeIcon.Redo.ToIconString()}##{id}", new Vector2(size, ImGui.GetFrameHeight()));
        }

        private void PosesMenu(nint me, nint who, nint[] people) {
            var facing = plugin.FacingPair(me, who);
            var current = facing ? -2 : plugin.HoldKindFor(me, who, false);
            for(var i = 0; i < SideKinds.Length; i++)
                if(ImGui.Selectable($"{HoldName(SideKinds[i], false)}##holdkind{i}", !facing && SideKinds[i] == current) && (facing || SideKinds[i] != current))
                    if(!facing || plugin.SetBothHands(who, false)) plugin.SetHoldPose(who, i, false);
            // (both hands: only with nobody in your other hand)
            var one = people[0] == 0 || people[1] == 0 || people[0] == people[1];
            // (and each way of holding both - face to face)
            if(one) {
                var currentFacing = facing ? plugin.HoldKindFor(me, who, true) : -2;
                for(var i = 0; i < FaceKinds.Length; i++)
                    if(ImGui.Selectable($"{HoldName(FaceKinds[i], true)}##holdface{i}", facing && FaceKinds[i] == currentFacing) && (!facing || FaceKinds[i] != currentFacing))
                        if(facing || plugin.SetBothHands(who, true)) plugin.SetHoldPose(who, i, true);
            }
        }
    }
}