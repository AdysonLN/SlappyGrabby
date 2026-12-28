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

/// <summary>Generates unique sync keys and a per-session host tie-breaker ID for shared RP props.</summary>
internal sealed class PropKeys {
    internal const int RpNumbersUnder = 1_000_000;          // (a prop with a number from here on isn't taken in - by older plugins neither)
    internal int Host { get; } = Random.Shared.Next(1, 999_000);   // (who touched it last, for this: a number of the day, nobody's code)
    internal static string RpNewKey() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5));
}

// Props put down, for you and your pairs to use: hovered, they light up; a click takes one, a drag slides it along, with a bottle in
// hand it's poured into. Whoever touched one last has it: it's theirs to tell the others of, and goes when they do. Nobody's asked and
// nothing's waited for - two at once are told apart by a count every screen compares the same way.
internal sealed partial class PropOwners(IPropConsent consent, PropKeys keys, Props props, PropHands propHands, PropDoings propDoings,
    LooseModels looseModels, Dictionary<string, RemotePlayer> remotes, PlacedProps placedProps, Func<nint, string> pairNames) {
    private readonly Dictionary<string, (int Touched, int Host)> rpNewest = new();   // (what each was last heard to be at - gone ones too: a late word brings none back)

    internal event Action<long>? TakenElsewhere;
    internal event Action<RpItem, RpSaid?>? Passed;

    private static bool RpNewer((int Touched, int Host) a, (int Touched, int Host) b) => a.Touched != b.Touched ? a.Touched > b.Touched : a.Host < b.Host;

    /// <summary>Touched by you: one above that count. One nobody could read any more (RpSync.cs) isn't given: it has a new name then, and starts anew.</summary>
    internal void RpCountAbove(RpItem item, int count) {
        (item.Touched, item.Host) = (count + 1, keys.Host);
        if(item.Touched >= PropKeys.RpNumbersUnder) (item.Key, item.Touched, item.StillSay, item.Refused) = (PropKeys.RpNewKey(), 0, null, null);
    }

    internal void RpNote(string key, (int Touched, int Host) at) {
        if(key.Length == 0) return;
        if(rpNewest.Count > 4000) rpNewest.Clear();
        if(!rpNewest.TryGetValue(key, out var had) || RpNewer(at, had)) rpNewest[key] = at;
    }

    /// <summary>Whether this is where it is now - not what someone still says who's had it since.</summary>
    internal bool RpStill(string key, int touched, int host) => key.Length == 0 || !rpNewest.TryGetValue(key, out var newest) || !RpNewer(newest, (touched, host));

    /// <summary>(Before the pairs' are looked at) who has what: anything of yours someone's taken since is theirs now.</summary>
    internal void RpWhoseIsIt() {
        foreach(var item in props.All) if(item.From.Length == 0) {
            RpKeepInHand(item);
            RpNote(item.Key, (item.Touched, item.Host));
        }
        foreach(var remote in remotes.Values) foreach(var said in remote.Props.RpProps) RpNote(said.Key, (said.Touched, said.Host));
        RpPassedOn();
        foreach(var item in props.All.Where(i => i.From.Length == 0 && !RpStill(i.Key, i.Touched, i.Host)).ToArray()) {
            // (a card table I've only minded: whoever put it up has it again)
            if(item.Minds.Length > 0) { item.Unminded(); continue; }
            // (a hoop, a board, a table of yours: an older version still takes it for its own as it's dragged there. Yours again)
            if(PropScene.Fixture(item.P.Rig.Kind) && rpNewest.TryGetValue(item.Key, out var newest)) { RpCountAbove(item, newest.Touched); RpNote(item.Key, (item.Touched, item.Host)); continue; }
            // (there with them, from where it was: no two of it for a moment)
            propDoings.ForgetPress(item.P.Id);
            props.Remove(item.P.Id);
        }
    }

    /// <summary>Touched by you: yours from now on, where it is.</summary>
    internal bool RpAdopt(RpItem item) {
        if(SelfActor() is not { } me || props.Scene is not { } scene) return false;
        if(GameList.NotYours(item)) { propDoings.Say($"Only {PropSharing.FirstName(pairNames((nint)item.P.Owner))} can do that: it's theirs."); return false; }
        if(item.From.Length == 0) { RpCountAbove(item, item.Touched); RpNote(item.Key, (item.Touched, item.Host)); return true; }
        if(item.Key.Length == 0) { propDoings.Say("That one's not to be shared."); return false; }
        if(props.CountOf(me.Address) >= RpMost) { propDoings.Say($"{RpMost} props at once at most."); return false; }
        var slot = props.FreeSlot(me.Address);
        if(slot == 0 || !propHands.RpTrack(me.Address) || !scene.Adopt(item.P.Id, me.Address)) return false;
        propHands.RpForgetEdit(item.P.Id);
        item.StillSay = RpWhoSays(item.Key);
        item.BelongsTo(string.Empty, 0);
        (item.Slot, item.Near) = (slot, true);
        RpCountAbove(item, item.Touched);
        RpNote(item.Key, (item.Touched, item.Host));
        return true;
    }
}

internal sealed partial class PropDoings {
    internal void RpTakeUp(RpItem item, int side, bool asGripped = false) {
        // (your hand's on it already: that one)
        if(!asGripped && Sips.RpBarAt(item.P.Id) is { Resting: true }) { Sips.RpBarTake(item); return; }
        if(SelfActor() is not { } me || props.Scene is not { } scene) return;
        if(!FreeHand(me.Address, side)) { Say("Your hands are full."); return; }
        if(!placed.Adopt(item)) return;
        if(!asGripped || item.P.Rig.Kind == "drink" && item.P.Pose > 0) item.P.AsGripped = null;
        Say(scene.PickUp(me.Address, item.P.Id, RpHand(side)) ? string.Empty : scene.Reason);
        item.Resize = !asGripped;
    }

    /// <summary>The free hand nearer to it - one that's on something only if the other can't. -1: none.</summary>
    internal int RpHandFor(nint me, Vector3 at) {
        var best = -1;
        var near = float.MaxValue;
        bool Rests(int side) => surfaces.Leans.Rests(me, side);
        for(var side = 0; side < 2; side++) {
            if(!FreeHand(me, side) || Rests(side) && !Rests(1 - side) && FreeHand(me, 1 - side)) continue;
            var from = propHands.RpArmOf(me, side) is { } arm && arm.Length > .01f && Root(me, out var rootAt, out var rootTurn, out var rootScale) ? rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn)
                : Root(me, out rootAt, out rootTurn, out _) ? rootAt + Vector3.Transform(new Vector3(side == 0 ? .2f : -.2f, 1.2f, 0), rootTurn) : at;
            var far = Vector3.Distance(from, at);
            if(far < near) (near, best) = (far, side);
        }
        return best;
    }
}

/// <summary>Tracks prop placement, sliding, distance timeouts, and rest expiry for props set down in the world.</summary>
internal sealed class PlacedProps(Props props, Func<long> lifted, Func<long, bool> moving) {
    private const float RpPlacedWithin = 60, RpPlacedGrace = 15;     // (metres from whose it is, seconds: further, longer, and it's gone)
    internal const float RpPlacedFar = 2 * RpPlacedWithin;            // (...at once)
    internal const float RpSetUpFar = 12;
    private readonly Dictionary<long, float> left = new();   // (seconds away, only for those out of reach)
    private long rpPlacing;                     // (the one being put down: the next click's where)
    private float rpPlaceYaw;
    private long rpSliding;

    internal bool AnyPlaced { get { foreach(var item in props.All) if(item.P.Placed) return true; return false; } }
    internal bool IsPlacing => rpPlacing != 0;
    internal bool Placing(long id) => rpPlacing == id;
    internal void StartPlacing(long id) => (rpPlacing, rpPlaceYaw) = (id, 0);
    internal void TogglePlacing(long id) => StartPlacing(Placing(id) ? 0 : id);
    internal void StopPlacing(long? id = null) { if(id == null || rpPlacing == id) rpPlacing = 0; }
    internal void Forget(long id) { StopPlacing(id); left.Remove(id); }
    internal Prop? PuttingDown(PropScene scene) => scene.Props.GetValueOrDefault(rpPlacing);
    internal float TurnBy(float radians) => rpPlaceYaw += radians;

    internal bool Lifting => lifted() != 0;
    internal bool IsSliding => rpSliding != 0;
    internal bool Sliding(long id) => rpSliding == id;
    internal RpItem? Slid => props.Find(rpSliding, out var item) ? item : null;
    internal void StartSliding(RpItem item) => rpSliding = item.P.Id;
    internal void StopSliding() => rpSliding = 0;

    /// <summary>(The UI, every frame) yours that you've walked away from.</summary>
    internal void RpPlacedLeft(float dt) {
        if(SelfActor() is not { } me || !Root(me.Address, out var here, out _, out _)) return;
        using var lent = Spare.List(out List<RpItem> mine);
        foreach(var item in props.All) if(item.From.Length == 0 && item.P.Placed) mine.Add(item);
        foreach(var item in mine) {
            if(item.Test) continue;
            var id = item.P.Id;
            var (flew, thrown) = props.Flights.Status(id);
            if(thrown && RpLeftLying(item)) { props.Remove(id); continue; }
            var far = Vector3.Distance(here, item.P.PutAt);
            var within = flew ? PropRoom.FlewSeen : RpPlacedWithin;
            var was = left.GetValueOrDefault(id);
            var seconds = far > (was > 0 ? within - 2 : within) ? was + dt : 0;
            if(seconds > RpPlacedGrace || far > RpPlacedFar) props.Remove(id);
            else if(seconds > 0) left[id] = seconds;
            else if(was > 0) left.Remove(id);
        }
    }

    private const double RpLiesFor = 15;                    // (seconds)
    private const double RpInBoard = 10;                    // (seconds one stays in the board)
    /// <summary>One that was thrown and nobody's touched since, for so long: it goes. Drunk from, moved, knocked about - from the start again.</summary>
    private bool RpLeftLying(RpItem item) {
        var now = RpClock; var id = item.P.Id;
        var (lain, inBoard) = props.Flights.UpdateRest(id, item.Touched, item.P.Busy || lifted() == id || rpSliding == id || moving(id), now);
        // (in a board: not that long)
        return inBoard > 0 && lifted() != id ? now - inBoard > RpInBoard : now - lain > RpLiesFor;
    }
}

internal sealed partial class PropHandles(Settings config, Props props, PlacedProps placedProps, PropGhost propGhost, PropModels propModels,
    PropDoings propDoings, PropOwners propOwners, PropFaces propFaces, MouseOwner mouseOwner, SurfaceLook surfaceLook, TipsyScreen tipsyScreen,
    PropHands propHands, HandleGhost handleGhost, HandleScreen handleScreen, Grabbing grabbing, PropOffers propOffers, Overlay overlay, Action Save, LeanView leanView,
    PropMenus menus, BallGame ballGame, Tumbling tumbling, Throwing throwing, PropMakers makers) {
    private long rpPlacedOn, rpPressed;
    private Vector2 rpPressedAt;
    private bool OverPlaced => rpPlacedOn != 0;

    private List<RpPlacedPick.Box> boxes = new(), lastBoxes = new();
    private (Vector3 From, Vector3 Way, float Pixel) lastRay;
    private int picked = -1;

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
        // (the same boxes in the same order give the same index, even if it's another glass there now)
        var pixel = .82f / MathF.Max(ImGui.GetMainViewport().Size.Y, 1);
        var all = CollectionsMarshal.AsSpan(boxes);
        if(lastRay != (camera, way, pixel) || !all.SequenceEqual(CollectionsMarshal.AsSpan(lastBoxes))) {
            picked = RpPlacedPick.On(camera, way, pixel, all);
            lastRay = (camera, way, pixel);
            (boxes, lastBoxes) = (lastBoxes, boxes);
        }
        return picked < 0 ? null : near[picked];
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
                    ImGui.TextDisabled("Owner: " + makers.NameOf(item));
                    if(!GameList.NotYours(item)) {
                        var playing = props.Games.Played(item);
                        var locked = item.Locked || playing;
                        ImGui.BeginDisabled(playing);
                        if(UiToggle(playing ? "Locked during play" : "Lock position", ref locked)) item.Locked = locked;
                        ImGui.EndDisabled();
                    }
                    var keys = GameHub.KeysOf(item.P);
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
                ImGui.TextDisabled("Owner: " + makers.NameOf(item));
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
