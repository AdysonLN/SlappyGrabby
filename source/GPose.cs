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

// GPose: your GPose target is the one who grabs and kisses (their hands, their lips) - switch target and the last one's
// grabs stay where they are, so a scene can be built up one actor at a time. Export: an actor's pose as it's drawn now
// (our grab / kiss in it) saved as a .pose file a posing tool (Brio, Anamnesis) can load and carry on from.
// /slappy gpose - the window (it opens on going into GPose).
public sealed partial class Plugin {
    internal Window gposeWindow = null!;
    private static nint gposePuppet;                                // (who your hands are, in GPose: 0 - your GPose copy)
    private static bool GposePuppetOn => gposePuppet != 0 && Client.IsGPosing;   // (GPose: someone targeted is "you" there)
    private readonly Dictionary<nint, HandHold?[]> gposeHands = new();   // (the others' grabs, kept while you work on someone else)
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
                handLock = true; GposeSaveHands(); GposeSceneEnter();
            } else {
                if(gposeOpenedDps) dpsWindow.IsOpen = false;   // (up only for GPose: away with it)
                gposeOpenedDps = false;
                heartForced = gposeHeartWas;
                sceneCarries.Clear();
                sceneHoldPicks.Clear();
                gposeWindow.IsOpen = false; GposeClear(); handLock = false; GposeGiveHandsBack(); GposeSceneLeave();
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
        // (your GPose target, if it's someone - else your own GPose copy)
        nint want = 0;
        if(Targets.GPoseTarget is ICharacter target && target.ObjectIndex >= 200) want = target.Address;
        if(want == gposePuppet) return;
        var was = SelfActor()?.Address ?? 0;
        if(was != 0 && (hands[0] != null || hands[1] != null)) gposeHands[was] = new[] { hands[0], hands[1] };
        else if(was != 0) gposeHands.Remove(was);
        gposePuppet = want;
        var now = SelfActor()?.Address ?? 0;
        if(now != 0 && gposeHands.Remove(now, out var theirs)) { hands[0] = theirs[0]; hands[1] = theirs[1]; }
        else hands[0] = hands[1] = null;
        press = null;
        worldGrabSide = -1;
        kissMine = null; kissLocked = false; kissTilt = default;
        Log.Warning($"[gpose] your hands are {(now == 0 ? "nobody's" : NameOf(now))} now");
    }

    // ---- holding hands going in: the hands you hold (and the ones holding yours) taken over onto the GPose actors, and
    // put back as they were coming out
    private readonly HandHold?[] preGposeHands = new HandHold?[2];

    /// <summary>The GPose actor standing in for this character (the same name, the GPose ones) - 0: none.</summary>
    internal nint GposeCopyOf(nint actor) {
        if(actor == 0) return 0;
        string? name = null;
        foreach(var obj in Objects) if(obj.Address == actor) { if(obj.ObjectIndex >= 200) return actor; name = obj.Name.TextValue; break; }
        if(string.IsNullOrEmpty(name)) return 0;
        foreach(var obj in Objects) if(obj.ObjectIndex >= 200 && obj is ICharacter && obj.Name.TextValue == name) return obj.Address;
        return 0;
    }

    /// <summary>The character a GPose actor stands in for (itself if it's not one).</summary>
    internal nint GposeOriginalOf(nint actor) {
        string? name = null;
        foreach(var obj in Objects) if(obj.Address == actor) { if(obj.ObjectIndex < 200) return actor; name = obj.Name.TextValue; break; }
        if(string.IsNullOrEmpty(name)) return actor;
        foreach(var obj in Objects) if(obj.ObjectIndex < 200 && obj is ICharacter && obj.Name.TextValue == name) return obj.Address;
        return actor;
    }

    private float gposeTakeFor;   // (s left to try taking the hands over)

    private void GposeSaveHands() {
        for(var s = 0; s < 2; s++) { preGposeHands[s] = hands[s]; hands[s] = null; }
        var any = false;
        foreach(var h in preGposeHands) if(h is { Releasing: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand) any = true;
        if(Objects.LocalPlayer is { } me) foreach(var remote in remotes.Values) if(remote.Owner != 0 && HoldsMyHandOnly(remote, me.Address)) any = true;
        gposeTakeFor = any ? 4f : 0f;
    }

    /// <summary>True: done (every hand held going in found its GPose actor).</summary>
    private bool GposeTakeHands() {
        var self = Objects.LocalPlayer;
        var missing = false;
        for(var s = 0; s < 2; s++) {
            if(hands[s] != null) continue;
            if(preGposeHands[s] is not { Releasing: false } h || ZoneDef.All[h.Zone].Kind != ZoneKind.Hand || h.Leash || self == null || h.Actor == self.Address) continue;
            var copy = GposeCopyOf(PairOfCopy(h.Actor) is var r and not 0 ? r : h.Actor);
            if(copy == 0 || SelfActor() is not { } me || me.ObjectIndex < 200) { missing = true; continue; }
            hands[s] = new HandHold { Side = s, Actor = copy, Zone = h.Zone, HasTarget = true, Size = h.Size, Weight = 1,
                SurfaceWorld = h.SurfaceWorld, OutwardWorld = h.OutwardWorld, UpWorld = h.UpWorld };
            StartGrip(hands[s]!, hands[s]!.SurfaceWorld);
        }
        // (a pair holding your hand: your hand holds theirs here - their GPose actor's arm comes to it)
        if(self != null)
            foreach(var remote in remotes.Values) {
                if(remote.Owner == 0) continue;
                foreach(var t in remote.Hands) {
                    if(t is not { Releasing: false, Leash: false } || t.Actor != self.Address || ZoneDef.All[t.Zone].Kind != ZoneKind.Hand) continue;
                    var mySide = ZoneDef.HandSideOf(t.Zone);
                    if(hands[mySide] != null) continue;
                    var copy = GposeCopyOf(PairOfCopy(remote.Owner) is var r and not 0 ? r : remote.Owner);
                    if(copy == 0 || SelfActor() is not { } me || me.ObjectIndex < 200) { missing = true; continue; }
                    hands[mySide] = new HandHold { Side = mySide, Actor = copy, Zone = ZoneDef.HandZone(t.Side), HasTarget = true, Size = 1, Weight = 1,
                        SurfaceWorld = t.SurfaceWorld, OutwardWorld = t.OutwardWorld, UpWorld = t.UpWorld };
                    StartGrip(hands[mySide]!, hands[mySide]!.SurfaceWorld);
                }
            }
        if(!missing && (hands[0] != null || hands[1] != null)) Log.Warning("[gpose] holding hands: taken into GPose");
        return !missing;
    }

    private bool gposeDrawerOpen, gposeOpenedDps, gposeHeartWas;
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
                SettingsWindow.DpsComboStyle(true);
                try { if(gposeWindow is GposeWindow settings) settings.GrabKiss(); } finally { SettingsWindow.DpsComboStyle(false); }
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
            SettingsWindow.IconText(draw, at + size / 2, Dalamud.Interface.FontAwesomeIcon.Cog, style.Colors[(int)ImGuiCol.Text], 0.75f);
            if(hovered) ImGui.SetTooltip(gposeDrawerOpen ? "Put the GPose settings away" : "GPose settings: hand lock, crouch to reach, letting go, exporting a pose");
        }
        ImGui.End();
    }

    private void GposeGiveHandsBack() {
        for(var s = 0; s < 2; s++) {
            hands[s] = preGposeHands[s] is { } h && ObjectAlive(h.Actor) ? h : null;
            preGposeHands[s] = null;
        }
    }

    private void GposeClear() {
        gposePuppet = 0;
        gposeHands.Clear();
        exportAsked.Clear();
        hands[0] = hands[1] = null;
        press = null;
    }

    /// <summary>The other actors' kept grabs, posed.</summary>
    private void ApplyGposeHands(List<nint> followed) {
        if(gposeHands.Count == 0) return;
        List<nint>? done = null;
        foreach(var (who, set) in gposeHands) {
            if(!ObjectAlive(who) || (set[0] == null && set[1] == null)) { (done ??= new()).Add(who); continue; }
            // (the actor whose hands the mouse has - Actor Hands: posed as yours are, as its own)
            if(who == actorHandsShown && actorHandsObject is { } asActor && asActor.Address == who) {
                if(HandsAfterKissFor(who, set)) { handsAfterKiss.Add((who, set, true)); continue; }
                handsScoped = set; selfScoped = asActor;
                try { ApplyHandSet(who, set, true, followed, true); } finally { handsScoped = null; selfScoped = null; }
                continue;
            }
            ApplyHandSet(who, set, false, followed);
        }
        if(done != null) foreach(var who in done) gposeHands.Remove(who);
    }

    private void RefreshGposeHands() {
        foreach(var set in gposeHands.Values) foreach(var hold in set) RefreshHold(hold);
    }

    // ---- export: the pose as it's drawn at the end of a frame (everything we did in it), every skeleton's bones by
    // name in model space - as Brio's .pose files have them
    private readonly HashSet<nint> exportAsked = new();
    private string exportSaid = string.Empty;

    private string PosesFolder => System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "Poses");

    /// <summary>(Render, last.) Exports asked for: written out now.</summary>
    private unsafe void GposeExportFrame() {
        if(exportAsked.Count == 0) return;
        var asked = exportAsked.ToList();
        exportAsked.Clear();
        foreach(var who in asked) {
            try {
                var json = PoseJson(who);
                if(json == null) { exportSaid = "Couldn't read their skeleton."; continue; }
                System.IO.Directory.CreateDirectory(PosesFolder);
                var file = System.IO.Path.Combine(PosesFolder, $"pose_{DateTime.Now:yyyyMMdd_HHmmss}.pose");
                System.IO.File.WriteAllText(file, json);
                exportSaid = $"Saved {System.IO.Path.GetFileName(file)}";
                Log.Information($"[gpose] pose saved: {file}");
            } catch(Exception ex) {
                exportSaid = $"Couldn't save it ({ex.GetType().Name}).";
                Log.Warning($"[gpose] pose export failed: {ex}");
            }
        }
    }

    private static string F3(Vector3 v) => FormattableString.Invariant($"{v.X}, {v.Y}, {v.Z}");
    private static string Q4(Quaternion q) => FormattableString.Invariant($"{q.X}, {q.Y}, {q.Z}, {q.W}");
    private static string BoneJson(Vector3 at, Quaternion turn, Vector3 scale) =>
        $"{{\"Position\":\"{F3(at)}\",\"Rotation\":\"{Q4(turn)}\",\"Scale\":\"{F3(scale)}\"}}";

    /// <summary>A Brio .pose file of this actor as drawn now (null: no skeleton).</summary>
    private static unsafe string? PoseJson(nint actor) {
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
    private sealed class GposeWindow : Window {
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
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("DPS settings, each actor's own - and, in its pink panel, who gives and receives here.");
            if(!ImGui.BeginTabBar("##gposetabs")) return;
            if(ImGui.BeginTabItem("Grab & Kiss")) { GrabKiss(); ImGui.EndTabItem(); }
            ImGui.EndTabBar();
        }

        internal void GrabKiss() {
            var me = SelfActor();
            var locked = plugin.handLock;
            if(ImGui.Checkbox("Hand lock##gposelock", ref locked)) {
                if(locked) plugin.handLock = true; else plugin.UnlockGrabs();
            }
            if(plugin.config.HandLockKey != 0) { ImGui.SameLine(); ImGui.TextDisabled($"({ComboLabel(plugin.config.HandLockKey)})"); }
            // (GPose only: the legs take them down to a grab or a kiss - off, anyone down gets back up)
            ImGui.Checkbox("Crouch to reach##gposecrouch", ref plugin.gposeCrouch);
            // (off: the DPS window isn't brought up going into GPose - up already, it stays; /slappy dps still brings it up)
            if(ImGui.Checkbox("Auto Open in GPose##gposeautoopen", ref plugin.config.GposeAutoOpen)) plugin.Save();
            // letting go: each hand, the kiss, or all of it
            var hands = plugin.hands;
            if(ImGui.Button("Let go: left hand##gposeletl") && hands[0] != null) hands[0]!.Releasing = true;
            ImGui.SameLine();
            if(ImGui.Button("Right hand##gposeletr") && hands[1] != null) hands[1]!.Releasing = true;
            ImGui.SameLine();
            if(ImGui.Button("Kiss##gposeletk")) { plugin.kissMine = null; plugin.kissLocked = false; }
            ImGui.SameLine();
            if(ImGui.Button("All##gposeleta")) {
                foreach(var h in hands) if(h != null) h.Releasing = true;
                plugin.kissMine = null; plugin.kissLocked = false;
            }
            ImGui.Separator();
            ImGui.TextUnformatted(me != null ? $"Grabbing and kissing as: {plugin.NameOf(me.Address)}" : "Target someone in GPose.");
            if(me != null) {
                if(ImGui.Button("Export pose##gposeexportme")) plugin.exportAsked.Add(me.Address);
            }
            // everyone else with grabs kept
            var others = plugin.gposeHands.Keys.Where(a => me == null || a != me.Address).ToList();
            if(others.Count > 0) {
                ImGui.Separator();
                foreach(var who in others) {
                    if(!plugin.ObjectAlive(who)) continue;
                    ImGui.TextUnformatted(plugin.NameOf(who));
                    ImGui.SameLine();
                    if(ImGui.SmallButton($"Export pose##gposeexport{who}")) plugin.exportAsked.Add(who);
                    ImGui.SameLine();
                    if(ImGui.SmallButton($"Let go##gposeletgo{who}") && plugin.gposeHands.TryGetValue(who, out var set))
                        foreach(var h in set) if(h != null) h.Releasing = true;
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
