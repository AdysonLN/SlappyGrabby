using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

internal sealed partial class Holds {
    private readonly Dictionary<nint, HandHold?[]> gposeHands = ByAddress.Map<HandHold?[]>();   // (the others' grabs, kept while you work on someone else)
    internal View<nint, HandHold?[]> Others => new(gposeHands);
    internal void ForgetOther(nint who) => gposeHands.Remove(who);
    internal void ClearOthers() => gposeHands.Clear();

    internal HandHold?[] KeepFor(nint owner) {
        if(!gposeHands.TryGetValue(owner, out var set)) gposeHands[owner] = set = new HandHold?[2];
        return set;
    }

    internal void LeaveTarget(nint was, HandHold?[] hands) {
        if(was != 0 && (hands[0] != null || hands[1] != null)) gposeHands[was] = new[] { hands[0], hands[1] };
        else if(was != 0) gposeHands.Remove(was);
    }

    internal void TakeTarget(nint now, HandHold?[] hands) {
        if(now != 0 && gposeHands.Remove(now, out var theirs)) { hands[0] = theirs[0]; hands[1] = theirs[1]; }
        else hands[0] = hands[1] = null;
    }

    // ---- holding hands going in: the hands you hold (and the ones holding yours) taken over onto the GPose actors, and
    // put back as they were coming out
    private readonly HandHold?[] preGposeHands = new HandHold?[2];
    internal HandHold? BeforeGPose(int side) => preGposeHands[side];

    internal void GposeSaveHands(HandHold?[] hands, bool[] gposeHandTaken) {
        // (a hand resting on someone in a DPS: not taken in - rested again after, as the DPS goes on: DpsRestHands.cs)
        for(var s = 0; s < 2; s++) { preGposeHands[s] = hands[s] is { DpsRest: true } ? null : hands[s]; hands[s] = null; gposeHandTaken[s] = false; }
    }

    internal void GposeGiveHandsBack(HandHold?[] hands) {
        for(var s = 0; s < 2; s++) {
            hands[s] = preGposeHands[s] is { } h && Presence.Has(h.Actor) ? h : null;
            preGposeHands[s] = null;
            // (a drag by the tail's hand - nothing keeps it now, no mouse holds it: let go, not left stuck on the tail)
            if(hands[s] is { TailDrag: true } dragged) {
                dragged.TailDrag = false;
                if(!dragged.Releasing) dragged.LetGo(HandRelease.TailDragEnded);
            }
        }
    }
}

// GPose: your GPose target is the one who grabs and kisses (their hands, their lips) - switch target and the last one's
// grabs stay where they are, so a scene can be built up one actor at a time. Export: an actor's pose as it's drawn now
// (our grab / kiss in it) saved as a .pose file a posing tool (Brio, Anamnesis) can load and carry on from.
// /slappy gpose - the window (it opens on going into GPose).
public sealed partial class Plugin {
    internal Window gposeWindow = null!;
    private static nint gposePuppet;                                // (who your hands are, in GPose: 0 - your GPose copy)
    private static bool GposePuppetOn => gposePuppet != 0 && Client.IsGPosing;   // (GPose: someone targeted is "you" there)
    private bool wasGposing;


    /// <summary>(Every frame, UI.) In and out of GPose; whose hands yours are.</summary>
    private void GposeTick() {
        var gposing = Client.IsGPosing;
        GposeStanceTick();   // (everyone's legs as they were, onto their actors there - GposeStance.cs)
        if(gposing != wasGposing) {
            wasGposing = gposing;
            // (going in: the window, and the hand lock on - grabs stay where they're put)
            // (going in: the DPS window up - unless that's turned off: then only if it was up already - its GPose settings
            // out; and the hand lock on - grabs stay where they're put)
            if(gposing) {
                // (the DPS window and the heart: as they were going in, when you come out - up before: still up; brought
                // up in here: away again)
                gposeOpenedDps = !dpsWindow.IsOpen;
                gposeHeartWas = heartForced;
                if(config.GposeAutoOpen) dpsWindow.IsOpen = true;
                gposeDrawerOpen = true;
                actorDrawerOpen = true;   // (...and the actors' panel)
                gposeLockWas = handLock;
                TailDragStop("GPose - you let go of their tail.");   // (not taken in: its hand lets go - TailDrag.cs)
                handLock = true; GposeSaveHands(); GposeSceneEnter();
            } else {
                if(gposeOpenedDps) dpsWindow.IsOpen = false;   // (up only for GPose: away with it)
                gposeOpenedDps = false;
                heartForced = gposeHeartWas;
                sceneCarries.Clear();
                sceneHoldPicks.Clear();
                gposeWindow.IsOpen = false; GposeClear(); handLock = gposeLockWas; GposeGiveHandsBack(); GposeSceneLeave();
            }
        }
        if(!gposing) return;
        GposeSceneTick();   // (a DPS going as you went in: onto the actors here - GposeScene.cs)
        FollowGposeTarget();   // (whose settings are edited: the actor targeted - whichever window's open)
        GposeSelfMirror();
        // (the hands you held going in: onto the GPose actors - they turn up a moment after going in, so tried for a while)
        if(gposeTakeFor > 0) {
            gposeTakeFor -= Math.Clamp(ImGui.GetIO().DeltaTime, 0, 0.1f);
            if(GposeTakeHands() || gposeTakeFor <= 0) gposeTakeFor = 0;
        }
        // (your GPose target, if it's someone - else your own GPose copy. Never a stand-in of ours, picked in another plugin's
        // list: as "you" it got liquids of its own and yours were let go of, over and over - the next one made in its slot
        // was the target again)
        nint want = 0;
        if(Targets.GPoseTarget is ICharacter target && target.ObjectIndex >= 200 && !IsStandIn(target.Address) && !ownObjects.ObjectGoing(target.Address)) want = target.Address;
        if(want == gposePuppet) return;
        var was = SelfActor()?.Address ?? 0;
        holds.LeaveTarget(was, hands);
        gposePuppet = want;
        var now = SelfActor()?.Address ?? 0;
        holds.TakeTarget(now, hands);
        press = null;
        if(now != was) { kissMine = null; kissLocked = false; kissTilt = default; }   // (the same one still - your own actor, named as the target: its kiss stays)
        Log.Trace("gpose", $"your hands are {(now == 0 ? "nobody's" : NameOf(now))} now");
    }

    /// <summary>The GPose actor standing in for this character - 0: none.</summary>
    internal nint GposeCopyOf(nint actor) {
        if(Presence.At(actor) is not { } who) return 0;
        return who.ObjectIndex >= 200 ? actor : Presence.CopyOf(who)?.Address ?? 0;
    }

    /// <summary>The character a GPose actor stands in for (itself if it's not one).</summary>
    internal nint GposeOriginalOf(nint actor) {
        if(Presence.At(actor) is not { ObjectIndex: >= 200 } copy) return actor;
        return Presence.OriginalOf(copy)?.Address ?? actor;
    }

    private float gposeTakeFor;   // (s left to try taking the hands over)

    private (nint Actor, int Vertex)? preGposeKiss;   // (the kiss you were in going in - and how the head was tilted)
    private Vector2 preGposeKissTilt;
    private bool preGposeKissLocked, gposeKissTaken;
    private readonly bool[] gposeHandTaken = new bool[2];
    private readonly HashSet<(nint Owner, int Side)> gposeOthersTaken = new();
    private readonly List<(HandHold Hold, nint Was)> gposeRetargeted = new();   // (an actor's hand on you: on your actor there - and back)

    private void GposeSaveHands() {
        holds.GposeSaveHands(hands, gposeHandTaken);
        preGposeKiss = kissMine; preGposeKissTilt = kissTilt; preGposeKissLocked = kissLocked; gposeKissTaken = false;
        preGposeSwing = (freeSwing[0], freeSwing[1]);
        gposeOthersTaken.Clear();
        gposeRetargeted.Clear();
        // (every grab, hand held and kiss going - yours, your pairs', your actors': taken in, tried for a while)
        gposeTakeFor = 4f;
    }

    /// <summary>What's going as you go in - your grabs and the hands you hold, the kiss you're in, your pairs' hands, your
    /// actors' hands on you - put onto the actors there, each as it was. True: done (everyone found there).</summary>
    private bool GposeTakeHands() {
        if(Objects.LocalPlayer is not { } self) return true;
        // (your own actor there turns up a moment after going in)
        if(GposeSelfCopy() is not { } me || SelfActor() is not { ObjectIndex: >= 200 } posedAs) return false;
        var missing = false;
        nint There(nint who) {
            if(who == 0) return 0;
            if(who == self.Address) return me.Address;
            if(IsActor(who)) return ObjectAlive(who) ? who : 0;
            var copy = GposeCopyOf(PairOfCopy(who) is var r and not 0 ? r : who);
            if(copy == 0) missing = true;
            return copy;
        }
        // (whose hands are "the hands" there: the one you pose as - anyone else's are kept beside)
        HandHold?[] SetOf(nint owner) => owner == posedAs.Address ? hands : holds.KeepFor(owner);
        HandHold? Taken(HandHold h, nint onto) {
            var copy = h.Copy();
            copy.Actor = onto;
            copy.TakeBack();
            copy.TailDrag = false;   // (a drag by the tail isn't taken into GPose: a plain hold there)
            copy.PairHolds = false;  // (nothing says they still have it there: let go of by reach, as ever)
            return copy;
        }
        // yours
        var mine = SetOf(me.Address);
        for(var s = 0; s < 2; s++) {
            if(gposeHandTaken[s] || holds.BeforeGPose(s) is not { Releasing: false, Leash: false, Slap: false } h) continue;
            var onto = There(h.Actor);
            if(onto == 0) continue;
            gposeHandTaken[s] = true;
            if(mine[s] == null) Holds.Take(mine, s, Taken(h, onto));
            gposeCrouch = true;   // (as it was going: the legs down to it there too - Crouch to reach)
        }
        // your pairs'
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            for(var s = 0; s < 2; s++) {
                if(remote.Hands[s] is not { Releasing: false, Leash: false, Slap: false } h || gposeOthersTaken.Contains((remote.Owner, s))) continue;
                var owner = There(remote.Owner);
                var onto = There(h.Actor);
                if(owner == 0 || onto == 0) continue;
                gposeOthersTaken.Add((remote.Owner, s));
                var set = SetOf(owner);
                if(set[s] == null) Holds.Take(set, s, Taken(h, onto));
            }
        }
        // your actors' hands on you: on your actor there
        foreach(var a in actorsShown)
            for(var s = 0; s < 2; s++)
                if(a.Hands[s] is { Releasing: false } h && h.Actor == self.Address) { gposeRetargeted.Add((h, h.Actor)); h.Actor = me.Address; }
        // the kiss
        if(!gposeKissTaken && preGposeKiss is { } kiss) {
            var onto = There(kiss.Actor);
            if(onto != 0 && posedAs.Address != me.Address) missing = true;   // (posed as someone else just now: once it's you again)
            else if(onto != 0) {
                gposeKissTaken = true;
                kissMine = (onto, kiss.Vertex); kissTilt = preGposeKissTilt; kissLocked = true;
                gposeCrouch = true;
            }
        }
        if(!missing) Log.Event("gpose", "grabs, hands held and kisses going: taken into GPose");
        return !missing;
    }

    private bool gposeDrawerOpen, gposeOpenedDps, gposeHeartWas, gposeLockWas;
    private float gposeDrawerShown;

    /// <summary>(The DPS window, GPose) a third tab at its side - a cogwheel, under the actors': GPose's own settings (the
    /// hand lock, crouching to reach, letting go, exporting a pose) - for the actor you pose as. Out by itself going in.</summary>
    internal void DrawGposeDrawer(Vector2 windowAt, Vector2 windowSize) {
        if(!Client.IsGPosing) { gposeDrawerShown = 0f; return; }
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var tab = 16f * scale;
        var tabHeight = 40f * scale;
        var wide = 390f * scale;
        var view = ImGui.GetMainViewport();
        var right = windowAt.X - (tab + wide) < view.Pos.X;
        var tabTop = windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale + (ActorTabDown + 44f) * scale;
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        if(gposeDrawerOpen) {
            // (under whichever of the other two panels is out)
            var alignBottom = alignDrawerShown > 0.01f ? windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale + 8f * scale * 2 + ImGui.GetFrameHeight() * 5 + style.ItemSpacing.Y * 4 : 0f;
            var top = MathF.Max(tabTop, MathF.Max(alignBottom, actorPanelBottom) + 4f * scale);
            ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X + tab : windowAt.X - tab - wide, top), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(wide, 0f), ImGuiCond.Always);
            if(ImGui.Begin("##dpsgposedrawer", flags)) {
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), "GPose");
                // (as the DPS window itself: rounded, the tiles' colours)
                Look.DpsComboStyle(true);
                try { if(gposeWindow is GposeWindow settings) settings.GrabKiss(); } finally { Look.DpsComboStyle(false); }
            }
            ImGui.End();
        }
        // the tab: a cogwheel
        ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X : windowAt.X - tab, tabTop), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(tab, tabHeight), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));
        var shown = ImGui.Begin("##dpsgposetab", flags | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
        if(shown) {
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetWindowPos();
            var size = new Vector2(tab, tabHeight);
            ImGui.SetCursorScreenPos(at);
            if(ImGui.InvisibleButton("##gposedrawertab", size)) gposeDrawerOpen = !gposeDrawerOpen;
            var hovered = ImGui.IsItemHovered();
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(hovered ? ImGuiCol.ButtonHovered : ImGuiCol.Button), style.WindowRounding, right ? ImDrawFlags.RoundCornersRight : ImDrawFlags.RoundCornersLeft);
            Look.IconText(draw, at + size / 2, Dalamud.Interface.FontAwesomeIcon.Cog, style.Colors[(int)ImGuiCol.Text], 0.75f);
            if(hovered) PluginTip.Text(gposeDrawerOpen ? "Put the GPose settings away" : "GPose settings: hand lock, crouch to reach, letting go, exporting a pose");
        }
        ImGui.End();
    }

    private void GposeGiveHandsBack() {
        holds.GposeGiveHandsBack(hands);
        foreach(var (hold, was) in gposeRetargeted) if(ObjectAlive(was)) hold.Actor = was;
        gposeRetargeted.Clear();
        (freeSwing[0], freeSwing[1]) = preGposeSwing;
        // (the kiss you were in: back in it)
        if(preGposeKiss is { } kiss && ObjectAlive(kiss.Actor)) { kissMine = kiss; kissTilt = preGposeKissTilt; kissLocked = preGposeKissLocked; }
        preGposeKiss = null;
    }

    private void GposeClear() {
        gposePuppet = 0;
        holds.ClearOthers();
        exportAsked.Clear();
        Holds.Clear(hands);
        press = null;
    }

    /// <summary>The other actors' kept grabs, posed.</summary>
    private void ApplyGposeHands(List<nint> followed) {
        if(holds.Others.Count == 0) return;
        List<nint>? done = null;
        foreach(var (who, set) in holds.Others) {
            if(!ObjectAlive(who) || (set[0] == null && set[1] == null)) { (done ??= new()).Add(who); continue; }
            // (the actor whose hands the mouse has - Actor Hands: posed as yours are, as its own)
            if(who == actorHandsShown && actorHandsObject is { } asActor && asActor.Address == who) {
                if(HandsAfterKissFor(who, set)) { handsAfterKiss.Add((who, set, true)); continue; }
                handsScoped = set; selfScoped = asActor;
                try { handPoser.ApplyHandSet(who, set, true, followed, true); } finally { handsScoped = null; selfScoped = null; }
                continue;
            }
            // (anyone else's kept there - an actor's of yours, let go of the mouse: the body still leans and turns to the reach)
            handPoser.ApplyHandSet(who, set, false, followed, true);
        }
        if(done != null) foreach(var who in done) holds.ForgetOther(who);
    }

    private void RefreshGposeHands() {
        foreach(var set in holds.Others.Values) foreach(var hold in set) RefreshHold(hold);
    }

    // ---- export: the pose as it's drawn at the end of a frame (everything we did in it), every skeleton's bones by
    // name in model space - as Brio's .pose files have them
    private readonly HashSet<nint> exportAsked = ByAddress.Set();
    private string exportSaid = string.Empty;

    private string PosesFolder => System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "Poses");

    /// <summary>(Render, last.) Exports asked for: the pose taken now, its file written off the game's thread.</summary>
    private unsafe void GposeExportFrame() {
        if(exportAsked.Count == 0) return;
        var asked = exportAsked.ToList();
        exportAsked.Clear();
        foreach(var who in asked) {
            try {
                var json = PoseJson(who);
                if(json == null) { exportSaid = "Couldn't read their skeleton."; continue; }
                var folder = PosesFolder;
                var stamp = $"pose_{DateTime.Now:yyyyMMdd_HHmmss}";
                filesAhead.Surely(() => PoseWrite(folder, stamp, json));
            } catch(Exception ex) { PoseNotSaved(ex); }
        }
    }

    /// <summary>(Off the game's thread, one after another.)</summary>
    private void PoseWrite(string folder, string stamp, string json) {
        try {
            System.IO.Directory.CreateDirectory(folder);
            // (two in the same second - both asked at once: _2, _3, not one written over the other)
            var file = System.IO.Path.Combine(folder, $"{stamp}.pose");
            for(var n = 2; System.IO.File.Exists(file); n++) file = System.IO.Path.Combine(folder, $"{stamp}_{n}.pose");
            System.IO.File.WriteAllText(file, json);
            exportSaid = $"Saved {System.IO.Path.GetFileName(file)}";
            Log.Information($"[gpose] pose saved: {file}");
        } catch(Exception ex) { PoseNotSaved(ex); }
    }

    private void PoseNotSaved(Exception ex) {
        exportSaid = $"Couldn't save it ({ex.GetType().Name}).";
        Log.Warning($"[gpose] pose export failed: {ex}");
    }

    internal static string F3(Vector3 v) => FormattableString.Invariant($"{v.X}, {v.Y}, {v.Z}");
    internal static string Q4(Quaternion q) => FormattableString.Invariant($"{q.X}, {q.Y}, {q.Z}, {q.W}");
    internal static string BoneJson(Vector3 at, Quaternion turn, Vector3 scale) =>
        $"{{\"Position\":\"{F3(at)}\",\"Rotation\":\"{Q4(turn)}\",\"Scale\":\"{F3(scale)}\"}}";

    /// <summary>A Brio .pose file of this actor as drawn now (null: no skeleton).</summary>
    internal static unsafe string? PoseJson(nint actor) {
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return null;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return null;
        var bones = new System.Text.StringBuilder();
        var seen = new HashSet<string>();
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose == null || pose->Skeleton == null) continue;
            var names = pose->Skeleton->Bones;
            var count = Math.Min(names.Length, pose->ModelPose.Length);
            // (each further skeleton's first bone is the one it hangs on - the body's own: left to it)
            for(var i = p == 0 ? 0 : 1; i < count; i++) {
                var name = names[i].Name.String;
                if(string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                var t = pose->ModelPose[i];
                if(bones.Length > 0) bones.Append(',');
                bones.Append('"').Append(name).Append("\":").Append(BoneJson(
                    new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z),
                    new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W),
                    new Vector3(t.Scale.X, t.Scale.Y, t.Scale.Z)));
            }
        }
        if(bones.Length == 0) return null;
        Root(actor, out var at, out var turn, out var scale);
        var none = BoneJson(Vector3.Zero, Quaternion.Identity, Vector3.Zero);
        var model = BoneJson(at, turn, scale);
        return "{\"FileExtension\":\".pose\",\"FileVersion\":3,\"TypeName\":\"Brio Pose\",\"ModelId\":0," +
            $"\"ModelDifference\":{none},\"ModelAbsoluteValues\":{model}," +
            $"\"Bones\":{{{bones}}},\"MainHand\":{{}},\"OffHand\":{{}},\"Prop\":{{}},\"Ornament\":{{}}," +
            $"\"Position\":\"{F3(at)}\",\"Rotation\":\"{Q4(turn)}\",\"Scale\":\"{F3(scale)}\"}}";
    }

    // (a plain window, not a ZoomWindow: resizing it gives what's in it more or less room - text and buttons keep Dalamud's size)
    internal sealed class GposeWindow : Window {
        private readonly Plugin plugin;

        public GposeWindow(Plugin plugin) : base("Slappy & Grabby - GPose###GrabbySlappyGpose", ImGuiWindowFlags.NoCollapse) {
            this.plugin = plugin;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 200), MaximumSize = new Vector2(4000, 4000) };
            Size = new Vector2(480, 560);
            SizeCondition = ImGuiCond.FirstUseEver;
        }

        // (fields as wide as before, not stretched with the window)
        public override void Draw() {
            ImGui.PushItemWidth(ImGui.GetFontSize() * 16f);
            try { DrawBody(); } finally { ImGui.PopItemWidth(); }
        }

        private void DrawBody() {
            if(!Client.IsGPosing) { ImGui.TextDisabled("Only in GPose."); return; }
            // which actor: picked here, they're your GPose target (who grabs and kisses)
            var current = Targets.GPoseTarget is ICharacter t && t.ObjectIndex >= 200 ? t : null;
            ImGui.SetNextItemWidth(240 * UiScale);
            if(ImGui.BeginCombo("Actor##gposeactor", current != null ? plugin.GposeActorName(current.Address) : "-")) {
                foreach(var obj in Objects) {
                    if(obj.ObjectIndex < 200 || obj is not ICharacter || plugin.IsStandIn(obj.Address)) continue;   // (our own stand-ins - fluid, leashes: not actors)
                    var label = $"{plugin.GposeActorName(obj.Address)}##gposeactor{obj.ObjectIndex}";
                    if(ImGui.Selectable(label, current != null && current.Address == obj.Address)) {
                        try { Targets.GPoseTarget = obj; } catch(Exception) { }
                    }
                }
                ImGui.EndCombo();
            }
            // (the DPS: its own window - the same one as out of GPose, with the actors' panel beside it)
            ImGui.SameLine();
            if(ImGui.Button("DPS window##gposedps")) plugin.dpsWindow.IsOpen = !plugin.dpsWindow.IsOpen;
            if(ImGui.IsItemHovered()) PluginTip.Text("DPS settings, each actor's own - and, in its pink panel, who gives and receives here.");
            if(!ImGui.BeginTabBar("##gposetabs")) return;
            if(ImGui.BeginTabItem("Grab & Kiss")) { GrabKiss(); ImGui.EndTabItem(); }
            ImGui.EndTabBar();
        }

        internal void GrabKiss() {
            var me = SelfActor();
            var locked = plugin.handLock;
            if(UiToggle("Hand lock##gposelock", ref locked)) {
                if(locked) plugin.handLock = true; else plugin.UnlockGrabs();
            }
            if(plugin.config.HandLockKey != 0) { ImGui.SameLine(); ImGui.TextDisabled($"({ComboLabel(plugin.config.HandLockKey)})"); }
            // (GPose only: the legs take them down to a grab or a kiss - off, anyone down gets back up)
            UiToggle("Crouch to reach##gposecrouch", ref plugin.gposeCrouch);
            // (off: the DPS window isn't brought up going into GPose - up already, it stays; /slappy dps still brings it up)
            if(UiToggle("Auto Open in GPose##gposeautoopen", ref plugin.config.GposeAutoOpen)) plugin.Save();
            // letting go: each hand, the kiss, or all of it
            var hands = plugin.hands;
            if(ImGui.Button("Let go: left hand##gposeletl")) hands[0]?.LetGo(HandRelease.GPose);
            ImGui.SameLine();
            if(ImGui.Button("Right hand##gposeletr")) hands[1]?.LetGo(HandRelease.GPose);
            ImGui.SameLine();
            if(ImGui.Button("Kiss##gposeletk")) { plugin.kissMine = null; plugin.kissLocked = false; }
            ImGui.SameLine();
            if(ImGui.Button("All##gposeleta")) {
                foreach(var h in hands) h?.LetGo(HandRelease.GPose);
                plugin.kissMine = null; plugin.kissLocked = false;
            }
            ImGui.Separator();
            ImGui.TextUnformatted(me != null ? $"Grabbing and kissing as: {plugin.NameOf(me.Address)}" : "Target someone in GPose.");
            if(me != null) {
                if(ImGui.Button("Export pose##gposeexportme")) plugin.exportAsked.Add(me.Address);
            }
            // everyone else with grabs kept
            var others = plugin.holds.Others.Keys.Where(a => me == null || a != me.Address).ToList();
            if(others.Count > 0) {
                ImGui.Separator();
                foreach(var who in others) {
                    if(!plugin.ObjectAlive(who)) continue;
                    ImGui.TextUnformatted(plugin.NameOf(who));
                    ImGui.SameLine();
                    if(ImGui.SmallButton($"Export pose##gposeexport{who}")) plugin.exportAsked.Add(who);
                    ImGui.SameLine();
                    if(ImGui.SmallButton($"Let go##gposeletgo{who}") && plugin.holds.Others.TryGetValue(who, out var set))
                        foreach(var h in set) h?.LetGo(HandRelease.GPose);
                }
            }
            ImGui.Separator();
            if(plugin.exportSaid.Length > 0) ImGui.TextDisabled(plugin.exportSaid);
            if(ImGui.SmallButton("Open the poses folder##gposefolder")) {
                try {
                    System.IO.Directory.CreateDirectory(plugin.PosesFolder);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = plugin.PosesFolder, UseShellExecute = true });
                } catch(Exception) { }
            }
        }
    }
}
