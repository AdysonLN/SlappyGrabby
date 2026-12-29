using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using SlappyProps;

namespace GrabbySlappy;

internal sealed partial class PropHandles(Settings config, Props props, PlacedProps placedProps, PropGhost propGhost, PropModels propModels,
    PropDoings propDoings, PropOwners propOwners, PropFaces propFaces, MouseOwner mouseOwner, SurfaceLook surfaceLook, TipsyScreen tipsyScreen,
    PropHands propHands, HandleGhost handleGhost, HandleScreen handleScreen, Grabbing grabbing, PropOffers propOffers, Overlay overlay, Action Save, LeanView leanView,
    PropMenus menus, BallGame ballGame, Tumbling tumbling, Throwing throwing) {
    private long rpPlacedOn, rpPressed;
    private Vector2 rpPressedAt;
    private bool OverPlaced => rpPlacedOn != 0;

    private readonly PlacedBoxes boxes = new();

    private RpItem? UnderMouse(Vector3 rootAt, Vector3 camera, Vector3 way) {
        using var lent = Spare.List(out List<RpItem> near);
        boxes.Clear();
        foreach(var item in props.All) {
            var p = item.P;
            if(!p.Placed || p.Busy || p.Fly != null || !item.Shown || props.Games.Of(item)?.MineIs(item) == true || item.From.Length != 0 && item.Key.Length == 0) continue;
            var reach = PropScene.Fixture(p.Rig.Kind) ? PlacedProps.RpSetUpFar : PropScene.PutReach;
            if(Vector3.Distance(p.Grip.At, rootAt) < reach && propModels.ModelOf((nint)p.Owner, item.Slot) != 0) {
                near.Add(item);
                var b = p.Rig.Box;
                boxes.Add(new(p.Grip.At - Vector3.Transform(p.Rig.Anchor * p.Size, p.Grip.Turn), p.Grip.Turn,
                    new Vector3(b[0], b[1], b[2]) * p.Size, new Vector3(b[3], b[4], b[5]) * p.Size));
            }
        }
        if(near.Count == 0) return null;
        var pixel = .82f / MathF.Max(ImGui.GetMainViewport().Size.Y, 1);
        return boxes.On(camera, way, pixel) is >= 0 and var picked ? near[picked] : null;
    }

    private static readonly (string Label, string Key)[] PourActions = { ("Pour into it", "Hold LMB"), ("More", "RMB") };
    private static readonly (string Label, string Key)[] MoveActions = { ("Move", "Shift + drag"), ("Turn", "Wheel while moving"), ("More", "RMB") };
    private static readonly (string Label, string Key)[] TakeActions = { ("Take", "LMB"), ("Slide", "LMB + drag"), ("Lift", "Shift + drag"), ("More", "RMB") };
    private readonly (string Label, string Key)[] firstActions = { (string.Empty, "LMB"), ("Slide", "LMB + drag"), ("More", "RMB") };
    private static readonly (string Label, string Key)[] MoreActions = { ("More", "RMB") };
    private readonly (string Label, string Key)[] gameActions = { (string.Empty, "LMB"), ("More", "RMB") };
    private (string Name, float? Fill, string Text) lastTitle;

    private string PlacedTitle(Prop p) {
        float? fill = p.Capacity > 0 ? p.Fill : null;
        var name = RpName(p);
        if(lastTitle.Name != name || lastTitle.Fill != fill) {
            lastTitle = (name, fill, fill == null ? name : $"{name}, {p.Fill * 100:0}%");
        }
        return lastTitle.Text;
    }

    /// <summary>(Drawing) the one the mouse is on.</summary>
    private void RpPlacedHover() {
        if(props.Scene is not { } scene || placedProps.IsPlacing || !config.Enabled || GameGui.GameUiHidden || SelfActor() is not { } me || Conditions[ConditionFlag.InCombat] || !placedProps.AnyPlaced ||
           !Root(me.Address, out var rootAt, out _, out _) || !CameraPosition(out var camera)) { RpPlacedNone(); return; }
        // (a window of its own for its menu: nothing to see of it, nothing to click)
        ImGui.SetNextWindowSize(Vector2.One);
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().Pos);
        if(ImGui.Begin("##rpplaced", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove)) RpPlacedMenu(me.Address);
        ImGui.End();
        var io = ImGui.GetIO();
        var mouse = tipsyScreen.Mouse(io.MousePos);
        if(placedProps.Lifting) { tumbling.RpLiftStep(rootAt, camera, mouse); return; }
        // (being slid along)
        if(placedProps.IsSliding) {
            if(placedProps.Slid is not { } slid || !slid.P.Placed || !ImGui.IsMouseDown(ImGuiMouseButton.Left) || props.Games.HeldFast(slid)) { placedProps.StopSliding(); surfaceLook.Drop(); return; }
            ImGui.SetNextFrameWantCaptureMouse(true);
            if(PropScene.Fixture(slid.P.Rig.Kind)) { ballGame.RpSlideStand(scene, slid, mouse, rootAt); propGhost.Show(slid.P, slid.P.Grip, true); propFaces.Heads.LookAt(me.Address, slid.P.PutAt, .25f); return; }
            var flat = surfaceLook.SpotFor(mouse, rootAt, slid.P, true, out var spot, out _);
            var can = flat && Vector3.Distance(spot, rootAt) < PropScene.PutReach - .6f && MathF.Abs(spot.Y - slid.P.PutAt.Y) < .12f;
            if(can) scene.Put(slid.P.Id, Vector3.Lerp(slid.P.PutAt, spot, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 16)), slid.P.PutYaw + io.MouseWheel * 15 * MathF.PI / 180);
            propGhost.Show(slid.P, slid.P.Grip, can);
            propFaces.Heads.LookAt(me.Address, slid.P.PutAt, .25f);
            return;
        }
        if(props.Games.Over() || ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) || grabbing.GrabPressed && rpPressed == 0 || !GameGui.ScreenToWorld(mouse, out var seen, 30f)) { RpPlacedNone(); return; }
        var way = SafeNormal(seen - camera, Vector3.UnitZ);
        if(UnderMouse(rootAt, camera, way) is not { } here || RpBehindWall(camera, here.P.Grip.At)) { if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) RpPlacedNone(); return; }
        rpPlacedOn = here.P.Id;
        mouseOwner.BlockGrab();
        ImGui.SetNextFrameWantCaptureMouse(true);
        // (with something to pour in a hand, into an open glass)
        RpItem? pours = null;
        if(here.P.Lies == null && here.P.Rig.Kind == "drink" && here.P.Rig.Cap.Length == 0 && !here.P.Rig.Can && here.P.Fill < 1)
            for(var side = 0; side < 2; side++) if(props.Has(me.Address, side) is { P: { Busy: false } } held && PropScene.Actions(held.P).Contains(Use.Pour)) pours = held;
        var hand = propDoings.RpHandFor(me.Address, here.P.Grip.At);
        var first = pours == null ? RpPlacedFirst(here, me.Address, hand) : null;
        propGhost.Show(here.P, here.P.Grip, pours != null || hand >= 0 || first != null);
        var name = PlacedTitle(here.P);
        if(pours != null) PluginTip.Show(name, null, PourActions);
        else if(GameList.NotYours(here) || props.Games.HeldFast(here)) {
            var stays = GameList.NotYours(here) ? $"{propOffers.FirstNameOf((nint)here.P.Owner)}'s. Only they can move it." : props.Games.Played(here) ? "Locked while there's a game on." : "Locked.";
            if(first is { } can) { gameActions[0].Label = can.Name; PluginTip.Show(name, stays, gameActions); } else PluginTip.Show(name, stays, MoreActions);
        }
        else if(first is { } does) { firstActions[0].Label = does.Name; PluginTip.Show(name, null, firstActions); }
        else if(PropScene.Fixture(here.P.Rig.Kind)) PluginTip.Show(name, null, MoveActions);
        else PluginTip.Show(name, hand < 0 ? "Your hands are full." : null, TakeActions);
        if(ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { rpMenuFor = here.P.Id; rpMenuOpens = true; return; }
        if(ImGui.IsMouseClicked(ImGuiMouseButton.Left)) {
            if(pours != null) { if(propOwners.RpAdopt(here)) propDoings.RpDo(pours, Use.Pour, here.P.Id, fast: io.KeyShift, hold: true); return; }
            (rpPressed, rpPressedAt) = (here.P.Id, io.MousePos);
        }
        if(rpPressed != here.P.Id) return;
        if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
            if(Vector2.Distance(io.MousePos, rpPressedAt) > 6 * UiScale) { rpPressed = 0; if(!GameList.NotYours(here) && !props.Games.HeldFast(here) && (io.KeyShift || !PropScene.Fixture(here.P.Rig.Kind)) && propOwners.RpAdopt(here)) { if(io.KeyShift && !PropScene.Fixture(here.P.Rig.Kind) && tumbling.RpTumbles(here.P)) tumbling.RpLift(here, camera, way); else placedProps.StartSliding(here); } }
            return;
        }
        rpPressed = 0;
        if(first is { } now) now.Does(); else if(PropScene.Fixture(here.P.Rig.Kind)) { } else if(hand < 0) propDoings.Say("Your hands are full."); else propDoings.RpTakeUp(here, hand);
    }

    private void RpPlacedNone() {
        rpPressed = 0;
        if(rpPlacedOn == 0) return;
        rpPlacedOn = 0;
        if(!placedProps.IsPlacing) propGhost.Drop();
    }

    internal static unsafe bool RpBehindWall(Vector3 camera, Vector3 at) {
        var way = at - camera;
        var far = way.Length();
        return far > .3f && BGCollisionModule.RaycastMaterialFilter(camera, way / far, out var hit, far - .12f) && Vector3.Distance(camera, hit.Point) < far - .12f;
    }

    private long rpMenuFor;
    private bool rpMenuOpens;
    /// <summary>Its menu, from something of its own that's drawn over it (a game's strip).</summary>
    internal void OpenFor(long id) => (rpMenuFor, rpMenuOpens) = (id, true);
    private void RpPlacedMenu(nint me) {
        if(rpMenuOpens) { ImGui.OpenPopup("##menu"); rpMenuOpens = false; }
        if(!PluginTip.BeginPopup("##menu")) return;
        if(props.Find(rpMenuFor, out var item) && item.P is { Placed: true, Busy: false }) {
            var game = item.P.Rig.Kind is "hoop" or "dartboard" || props.Games.Of(item) != null;
            if(game) {
                ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 7) * UiScale);
                try {
                    Look.PanelHeading(RpName(item.P), Dalamud.Interface.FontAwesomeIcon.Gamepad, 234 * UiScale);
                    menus.RpDrawOwner(item);
                    if(!GameList.NotYours(item)) {
                        var playing = props.Games.Played(item);
                        var locked = item.Locked || playing;
                        ImGui.BeginDisabled(playing);
                        if(UiToggle(playing ? "Locked during play" : "Lock position", ref locked)) item.Locks(locked);
                        ImGui.EndDisabled();
                    }
                    if(item.P.Rig.Kind is "cards" or "board" or "pool") {
                        ImGui.Separator();
                        if(GameWindowTools.ResetButton()) {
                            switch(item.P.Rig.Kind) {
                                case "pool": config.RpPoolAt = new(-1, -1); break;
                                case "board": GameWindowTools.Reset(config.RpGameViews, "boardtop"); break;
                                default: config.RpCardAt = new(-1, -1); break;
                            }
                            Save();
                        }
                    }
                    var keys = Game.KeysOf(item.P);
                    var shown = GamePanels.ControlsShown(config, keys);
                    if(UiToggle("Show controls", ref shown)) { GamePanels.ShowControls(config, keys, shown); Save(); }
                    RpPlacedMore(item, me);
                    if(!GameList.NotYours(item)) {
                        ImGui.Separator();
                        ImGui.PushStyleColor(ImGuiCol.Text, Look.Coral);
                        var remove = ImGui.Selectable("Put away");
                        ImGui.PopStyleColor();
                        if(remove && propOwners.RpAdopt(item)) props.Remove(item.P.Id);
                    }
                } finally { ImGui.PopStyleVar(); }
            } else {
                ImGui.TextDisabled(RpName(item.P));
                menus.RpDrawOwner(item);
                RpPlacedMore(item, me);
                if(!PropScene.Fixture(item.P.Rig.Kind)) for(var side = 0; side < 2; side++) {
                    ImGui.BeginDisabled(!propDoings.FreeHand(me, side));
                    if(ImGui.Selectable(side == 0 ? "Take in left hand" : "Take in right hand")) propDoings.RpTakeUp(item, side);
                    ImGui.EndDisabled();
                }
                if(!GameList.NotYours(item) && ImGui.Selectable("Put away") && propOwners.RpAdopt(item)) props.Remove(item.P.Id);
            }
        } else ImGui.CloseCurrentPopup();
        PluginTip.EndPopup();
    }
}
