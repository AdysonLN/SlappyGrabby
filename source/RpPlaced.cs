using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using SlappyProps;

namespace GrabbySlappy;

internal sealed class PropKeys {
    internal const int RpNumbersUnder = 1_000_000;          // (a prop with a number from here on isn't taken in - by older plugins neither)
    internal int Host { get; } = Random.Shared.Next(1, 999_000);   // (who touched it last, for this: a number of the day, nobody's code)
    internal static string RpNewKey() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5));
}

// Props put down, for you and your pairs to use: hovered, they light up; a click takes one, a drag slides it along, with a bottle in
// hand it's poured into. Whoever touched one last has it: it's theirs to tell the others of, and goes when they do. Nobody's asked and
// nothing's waited for - two at once are told apart by a count every screen compares the same way.
internal sealed partial class PropOwners(IPropConsent consent, PropKeys keys, Props props, PropHands propHands, PropDoings propDoings,
    LooseModels looseModels, Dictionary<string, RemotePlayer> remotes, Action<long?> RpStopPlacing) {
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
            // (there with them, from where it was: no two of it for a moment)
            propDoings.ForgetPress(item.P.Id);
            props.Remove(item.P.Id);
        }
    }

    /// <summary>Touched by you: yours from now on, where it is.</summary>
    internal bool RpAdopt(RpItem item) {
        if(SelfActor() is not { } me || props.Scene is not { } scene) return false;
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

public sealed partial class Plugin {
    private const float RpPlacedWithin = 60, RpPlacedGrace = 15;     // (metres from whose it is, seconds: further, longer, and it's gone)
    internal const float RpPlacedFar = 2 * RpPlacedWithin;            // (...at once)
    private long rpPlacedOn, rpSliding, rpPressed;
    private Vector2 rpPressedAt;

    private void RpTakeUp(RpItem item, int side, bool asGripped = false) {
        // (your hand's on it already: that one)
        if(!asGripped && propDoings.Sips.RpBarAt(item.P.Id) is { Resting: true }) { propDoings.Sips.RpBarTake(item); return; }
        if(SelfActor() is not { } me || props.Scene is not { } scene) return;
        if(!propDoings.FreeHand(me.Address, side)) { propDoings.Say("Your hands are full."); return; }
        if(!propOwners.RpAdopt(item)) return;
        if(!asGripped || item.P.Rig.Kind == "drink" && item.P.Pose > 0) item.P.AsGripped = null;
        propDoings.Say(scene.PickUp(me.Address, item.P.Id, RpHand(side)) ? string.Empty : scene.Reason);
        item.Resize = !asGripped;
    }

    /// <summary>The free hand nearer to it - one that's on something only if the other can't. -1: none.</summary>
    private int RpHandFor(nint me, Vector3 at) {
        var best = -1;
        var near = float.MaxValue;
        bool Rests(int side) => leans.TryGetValue((me, side), out var on) && !on.Going;
        for(var side = 0; side < 2; side++) {
            if(!propDoings.FreeHand(me, side) || Rests(side) && !Rests(1 - side) && propDoings.FreeHand(me, 1 - side)) continue;
            var from = propHands.RpArmOf(me, side) is { } arm && arm.Length > .01f && Root(me, out var rootAt, out var rootTurn, out var rootScale) ? rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn)
                : Root(me, out rootAt, out rootTurn, out _) ? rootAt + Vector3.Transform(new Vector3(side == 0 ? .2f : -.2f, 1.2f, 0), rootTurn) : at;
            var far = Vector3.Distance(from, at);
            if(far < near) (near, best) = (far, side);
        }
        return best;
    }

    /// <summary>(The UI, every frame) yours that you've walked away from.</summary>
    private void RpPlacedLeft(float dt) {
        if(SelfActor() is not { } me || !Root(me.Address, out var here, out _, out _)) return;
        foreach(var item in props.All.Where(i => i.From.Length == 0 && i.P.Placed).ToArray()) {
            var far = Vector3.Distance(here, item.P.PutAt);
            if(item.Test) continue;
            if(item.Thrown && RpLeftLying(item)) { props.Remove(item.P.Id); continue; }
            var within = item.Flew ? PropRoom.FlewSeen : RpPlacedWithin;
            item.Left = far > (item.Left > 0 ? within - 2 : within) ? item.Left + dt : 0;
            if(item.Left > RpPlacedGrace || far > RpPlacedFar) props.Remove(item.P.Id);
        }
    }

    private const double RpLiesFor = 15;                    // (seconds)
    /// <summary>One that was thrown and nobody's touched since, for so long: it goes. Drunk from, moved, knocked about - from the start again.</summary>
    private bool RpLeftLying(RpItem item) {
        var now = RpClock; var id = item.P.Id;
        if(item.P.Busy || rpLifted == id || rpSliding == id || item.Touched != item.LainFor || rpRun.Things.TryGetValue(id, out var t) && t.Moving) (item.Lain, item.LainFor) = (now, item.Touched);
        // (in a board: not that long)
        return item.InBoard > 0 && rpLifted != id ? now - item.InBoard > RpInBoard : now - item.Lain > RpLiesFor;
    }

    /// <summary>(Drawing) the one the mouse is on.</summary>
    private void RpPlacedHover() {
        if(props.Scene is not { } scene || rpPlacing != 0 || !config.Enabled || GameGui.GameUiHidden || SelfActor() is not { } me || Conditions[ConditionFlag.InCombat] || !props.All.Any(i => i.P.Placed) ||
           !Root(me.Address, out var rootAt, out _, out _) || !CameraPosition(out var camera)) { RpPlacedNone(); return; }
        // (a window of its own for its menu: nothing to see of it, nothing to click)
        ImGui.SetNextWindowSize(Vector2.One);
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().Pos);
        if(ImGui.Begin("##rpplaced", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove)) RpPlacedMenu(me.Address);
        ImGui.End();
        var io = ImGui.GetIO();
        var mouse = tipsyScreen.Mouse(io.MousePos);
        if(rpLifted != 0) { RpLiftStep(rootAt, camera, mouse); return; }
        // (being slid along)
        if(rpSliding != 0) {
            if(!props.Find(rpSliding, out var slid) || !slid.P.Placed || !ImGui.IsMouseDown(ImGuiMouseButton.Left)) { rpSliding = 0; surfaceLook.Drop(); return; }
            ImGui.SetNextFrameWantCaptureMouse(true);
            if(PropScene.Fixture(slid.P.Rig.Kind)) { RpSlideStand(scene, slid, mouse, rootAt); ShowRpGhost(slid.P, slid.P.Grip, true); propFaces.Heads.LookAt(me.Address, slid.P.PutAt, .25f); return; }
            var flat = surfaceLook.SpotFor(mouse, rootAt, slid.P, true, out var spot, out _);
            var can = flat && Vector3.Distance(spot, rootAt) < PropScene.PutReach - .6f && MathF.Abs(spot.Y - slid.P.PutAt.Y) < .12f;
            if(can) scene.Put(slid.P.Id, Vector3.Lerp(slid.P.PutAt, spot, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 16)), slid.P.PutYaw + io.MouseWheel * 15 * MathF.PI / 180);
            ShowRpGhost(slid.P, slid.P.Grip, can);
            propFaces.Heads.LookAt(me.Address, slid.P.PutAt, .25f);
            return;
        }
        if(ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) || grabbing.GrabPressed && rpPressed == 0 || !GameGui.ScreenToWorld(mouse, out var seen, 30f)) { RpPlacedNone(); return; }
        var way = SafeNormal(seen - camera, Vector3.UnitZ);
        var all = new List<RpItem>();
        foreach(var item in props.All)
            if(item.P is { Placed: true, Busy: false, Fly: null } && item.Shown && propModels.ModelOf((nint)item.P.Owner, item.Slot) != 0 && (item.From.Length == 0 || item.Key.Length > 0) && Vector3.Distance(item.P.Grip.At, rootAt) < (PropScene.Fixture(item.P.Rig.Kind) ? RpSetUpFar : PropScene.PutReach)) all.Add(item);
        var boxes = all.Select(i => new RpPlacedPick.Box(i.P.Grip.At - Vector3.Transform(i.P.Rig.Anchor * i.P.Size, i.P.Grip.Turn), i.P.Grip.Turn,
            new Vector3(i.P.Rig.Box[0], i.P.Rig.Box[1], i.P.Rig.Box[2]) * i.P.Size, new Vector3(i.P.Rig.Box[3], i.P.Rig.Box[4], i.P.Rig.Box[5]) * i.P.Size)).ToArray();
        var on = RpPlacedPick.On(camera, way, .82f / MathF.Max(ImGui.GetMainViewport().Size.Y, 1), boxes);
        if(on < 0 || RpBehindWall(camera, all[on].P.Grip.At)) { if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) RpPlacedNone(); return; }
        var here = all[on];
        rpPlacedOn = here.P.Id;
        mouseOwner.BlockGrab();
        ImGui.SetNextFrameWantCaptureMouse(true);
        // (with something to pour in a hand, into an open glass)
        RpItem? pours = null;
        if(here.P.Lies == null && here.P.Rig.Kind == "drink" && here.P.Rig.Cap.Length == 0 && !here.P.Rig.Can && here.P.Fill < 1)
            for(var side = 0; side < 2; side++) if(props.Has(me.Address, side) is { P: { Busy: false } } held && PropScene.Actions(held.P).Contains(Use.Pour)) pours = held;
        var hand = RpHandFor(me.Address, here.P.Grip.At);
        ShowRpGhost(here.P, here.P.Grip, pours != null || hand >= 0 || RpPlacedFirst(here, me.Address, hand) != null);
        var name = here.P.Capacity > 0 ? $"{RpName(here.P.Type)}, {here.P.Fill * 100:0}%" : RpName(here.P.Type);
        var first = pours == null ? RpPlacedFirst(here, me.Address, hand) : null;
        if(pours != null) PluginTip.Show(name, null, ("Pour into it", "Hold LMB"), ("More", "RMB"));
        else if(first is { } does) PluginTip.Show(name, null, (does.Name, "LMB"), ("Slide", "LMB + drag"), ("More", "RMB"));
        else if(PropScene.Fixture(here.P.Rig.Kind)) PluginTip.Show(name, null, ("Move", "LMB + drag"), ("Turn", "Wheel while moving"), ("More", "RMB"));
        else PluginTip.Show(name, hand < 0 ? "Your hands are full." : null, ("Take", "LMB"), ("Slide", "LMB + drag"), ("Lift", "Shift + drag"), ("More", "RMB"));
        if(ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { rpMenuFor = here.P.Id; rpMenuOpens = true; return; }
        if(ImGui.IsMouseClicked(ImGuiMouseButton.Left)) {
            if(pours != null) { if(propOwners.RpAdopt(here)) propDoings.RpDo(pours, Use.Pour, here.P.Id, fast: io.KeyShift, hold: true); return; }
            (rpPressed, rpPressedAt) = (here.P.Id, io.MousePos);
        }
        if(rpPressed != here.P.Id) return;
        if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
            if(Vector2.Distance(io.MousePos, rpPressedAt) > 6 * UiScale) { rpPressed = 0; if(propOwners.RpAdopt(here)) { if(io.KeyShift && RpTumbles(here.P)) RpLift(here, camera, way); else rpSliding = here.P.Id; } }
            return;
        }
        rpPressed = 0;
        if(first is { } now) now.Does(); else if(PropScene.Fixture(here.P.Rig.Kind)) { } else if(hand < 0) propDoings.Say("Your hands are full."); else RpTakeUp(here, hand);
    }

    private void RpPlacedNone() {
        rpPressed = 0;
        if(rpPlacedOn == 0) return;
        rpPlacedOn = 0;
        if(rpPlacing == 0) DropRpGhost();
    }

    internal static unsafe bool RpBehindWall(Vector3 camera, Vector3 at) {
        var way = at - camera;
        var far = way.Length();
        return far > .3f && BGCollisionModule.RaycastMaterialFilter(camera, way / far, out var hit, far - .12f) && Vector3.Distance(camera, hit.Point) < far - .12f;
    }

    private long rpMenuFor;
    private bool rpMenuOpens;
    private void RpPlacedMenu(nint me) {
        if(rpMenuOpens) { ImGui.OpenPopup("##menu"); rpMenuOpens = false; }
        if(!PluginTip.BeginPopup("##menu")) return;
        if(props.Find(rpMenuFor, out var item) && item.P is { Placed: true, Busy: false }) {
            ImGui.TextDisabled(RpName(item.P.Type));
            RpPlacedMore(item, me);
            if(!PropScene.Fixture(item.P.Rig.Kind)) for(var side = 0; side < 2; side++) {
                ImGui.BeginDisabled(!propDoings.FreeHand(me, side));
                if(ImGui.Selectable(side == 0 ? "Take in left hand" : "Take in right hand")) RpTakeUp(item, side);
                ImGui.EndDisabled();
            }
            if(ImGui.Selectable("Put away") && propOwners.RpAdopt(item)) props.Remove(item.P.Id);
        } else ImGui.CloseCurrentPopup();
        PluginTip.EndPopup();
    }
}
