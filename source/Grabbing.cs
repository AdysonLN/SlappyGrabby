using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using static GrabbySlappy.GrabMath;

namespace GrabbySlappy;

// Holding the key: circles over the parts in reach; click = slap, hold = grab and pull.
internal sealed partial class Grabbing(Settings config, Holds holds, MouseOwner mouseOwner, HandleScreen handleScreen, HandleGhost handleGhost,
    FreeArms freeArms, ActorSettings actorSettings, Dictionary<string, RemotePlayer>.ValueCollection pairs,
    Func<float> uiScale, Func<int, string> comboLabel, Grabbing.ShowTip showTip, Perf perf, Names names, TipsyScreen tipsyScreen,
    PropDoings propDoings, GrabCircles grabCircles, GrabMesh grabMesh, HandPreview handPreview, SlapImpacts slapImpacts,
    Springs springs, LooseChains looseChains,
    HandModes handModes, HandPlans handPlans, HandGrips handGrips, HandGrabs handGrabs, SlapBack slapBack, HandDps dpsHands, Walker walker, Leading.People people,
    Grabbing.Controls controls, Grabbing.Permissions permissions, Grabbing.SkinPicks skinPicks, Grabbing.Surfaces surfaces,
    Func<Target, ImGuiMouseButton, bool> tailDragClicked) {
    internal sealed record Controls(Phone Phone, Action SayGrabKeyUp, Action Save);
    internal sealed record Permissions(Func<bool> GrabAllowed, Func<nint, bool> TouchRefused, Func<nint, bool> HairRefused);
    internal sealed record SkinPicks(HandPreview.FindSkinTarget SkinTarget, Func<nint, ZoneKind, bool> SkinHidesCircle, Func<nint, ZoneKind, bool> SkinReady);
    internal delegate bool PreferSurface(Vector2 mouse, in Target target, int vertex);
    internal sealed record Surfaces(PreferSurface LeanInstead, Action<Vector2, bool> AimAtSurface);

    private Press? press;                                  // (of whoever the mouse works for now)
    private Press? otherPress;                             // (put by meanwhile: yours while an actor's is worked out, the actor's the rest of the time)

    internal bool GrabPressed => press != null;
    internal (nint Actor, int Zone, bool Grabbing)? PressedPart => press is { } p ? (p.Target.Actor, p.Target.Zone, p.Grabbing) : null;
    /// <summary>The mouse has been pressed on this part, for you or for an actor.</summary>
    internal bool MouseOn(nint actor, int zone) => PressedOn(press, actor, zone) || PressedOn(otherPress, actor, zone);
    /// <summary>...and is pulling it: the one pressed, or the group grab's other one.</summary>
    internal bool MousePulls(nint actor, int zone) => PulledBy(press, actor, zone) || PulledBy(otherPress, actor, zone);

    private static bool PressedOn(Press? press, nint actor, int zone) => press is { } p && p.Target.Actor == actor && p.Target.Zone == zone;
    private static bool PulledBy(Press? press, nint actor, int zone) => press is { Grabbing: true } p &&
        (PressedOn(p, actor, zone) || p.Pair is { } other && other.Actor == actor && other.Zone == zone);
    internal bool GrabOnSkin => press is { Grabbing: true, Touch.Releasing: false };
    internal bool GrabApproaching() => press is { Approaching: true };

    /// <summary>The mouse works for the actor now - or for you again.</summary>
    internal void SwapPress() => (press, otherPress) = (otherPress, press);
    internal void ForgetActorPress() => otherPress = null;

    // Changing hands drops the press without turning a click into a slap.
    internal void ForgetGrabPress() => press = null;
    internal void ForgetHandPress() {
        if(press is { Hands: true }) ForgetGrabPress();
    }

    // Arrival and cancellation belong to the same press the walk started with.
    internal readonly struct GrabWalk(Press walking) {
        internal ref readonly Target Target => ref walking.Target;
        internal Vector3 ActorAtPress => walking.ActorAtPress;
        internal DateTime ApproachAt => walking.ApproachAt;
        internal bool Closer => walking.Closer;
        internal void Arrived() => walking.ArrivedAt ??= DateTime.UtcNow;
        internal void Stop() => walking.Approaching = false;
    }

    internal GrabWalk? WalkingForGrab => press is { Grabbing: true, Approaching: true } p ? new GrabWalk(p) : null;

    private HandHold? PressHand(Press p) => holds.HandOn(hands, p.Target.Actor, p.Target.Zone, p.Side);

    /// <summary>Your hand(s) just took hold for this press: where they started (to stroke / drag from), the skin touch.</summary>
    private void HandsStarted(Press p) {
        if(PressHand(p) is { } started) {
            started.Grip.StartT = started.Grip.GripT;
        }
        if(p.Target.Zone == ZoneDef.SkinZone)
            foreach(var h in hands) if(h is { Releasing: false, Slap: false } && h.Zone == ZoneDef.SkinZone && h.Actor == p.Target.Actor && h.Spot.ClickedVertex == p.Vertex) p.Touch = h;
    }
    private readonly List<Target> targets = new();

    // ---- the two hands' buttons: the left and the right mouse button, unless set to something else
    private readonly bool[] handDown = new bool[2], handClicked = new bool[2];
    private readonly int?[] handOfButton = new int?[2];   // (null while the button's up)
    private bool buttonsChanged;

    private bool slideDown;   // (the slide button: the hand - or the mouth - follows the mouse over the skin; the middle mouse button, unless changed)

    internal bool HandDown(int side) => handDown[side];
    internal bool HandClicked(int side) => handClicked[side];
    private bool AnyHandDown => handDown[0] || handDown[1];
    private bool AnyHandClicked => handClicked[0] || handClicked[1];

    // (the kiss goes by the buttons themselves, whichever hand they're for)
    internal (bool Left, bool RightClicked, bool Slide) MapHandButtons(bool left, bool right, bool slide) {
        var phoneHand = controls.Phone.TakenHand;
        slideDown = slide;
        var rightClicked = right && handOfButton[1] == null;
        for(var button = 0; button < 2; button++) {
            // (the phone out: either button is the free hand's. Settled as the button goes down - the phone put away or
            // changing hands with it held: still that hand's, till it's let go)
            if(button == 0 ? left : right) handOfButton[button] ??= phoneHand is { } busy ? 1 - busy : button;
            else handOfButton[button] = null;
        }
        buttonsChanged = false;
        for(var side = 0; side < 2; side++) {
            var wasDown = handDown[side];
            // (the hand the phone's in: not that one's to grab with)
            handDown[side] = side != phoneHand && (handOfButton[0] == side || handOfButton[1] == side);
            handClicked[side] = handDown[side] && !wasDown;
            buttonsChanged |= handDown[side] != wasDown;
        }
        // (what a hand's button had lets go before this frame's clicks are tried)
        mouseOwner.HandButtons(handDown[0], handDown[1]);
        return (left, rightClicked, slide);
    }

    internal readonly record struct GrabInput(bool Group, bool GrabOn, int? PhoneHand, int Hand, bool UpDownMirror);

    internal void UpdateGrabOverlay(Acting acting, double now, GrabInput? keys, out bool grabOverlayUp) {
        grabOverlayUp = keys.HasValue;
        if(keys is not { } input) { GrabKeyUp(now); return; }
        var (fixedGrab, previewHover) = FindGrabTargets(acting);

        // a see-through window over the whole screen, so clicks go to us and not to the game
        var viewport = ImGuiHelpers.MainViewport;
        ImGui.SetNextWindowPos(viewport.Pos);
        ImGui.SetNextWindowSize(viewport.Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var open = ImGui.Begin("##GrabbySlappyOverlay", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav);
        ImGui.PopStyleVar();
        if(!open) { grabMesh.ResetSlidePick(); handPreview.Stop(); ImGui.End(); return; }
        // (the mouse on it, not on a window over it: the wheel and leash clicks are the world's only then)
        grabOverlayUp = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        var mouse = tipsyScreen.Mouse(ImGui.GetMousePos());
        var draw = ImGui.GetWindowDrawList();
        // (slap fights: the other hand's button down before this click's let go of - this one slaps now, the other's a press of its own)
        if(press is { Grabbing: false } click && grabOverlayUp && ObjectAlive(click.Target.Actor) && SlapRolled(click, now)) Release(now);
        // (a grab with its button still down: no elbow in its way - only the other button takes one. Not while the grab's only just begun: that
        // button's a slap then)
        var holding = press is { Grabbing: true, Hands: true } grab && !SlapRolled(grab, now) ? grab.Side : -1;
        // (an elbow of yours under the mouse, or in hand: the rest waits, held as it is)
        if(UpdateHoldElbow(mouse, now, draw, input, holding, grabOverlayUp)) {
            grabMesh.ResetSlidePick();
            handPreview.Stop();
            ImGui.InvisibleButton("##GrabbySlappyArea", viewport.Size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            if(press != null && !handDown[press.Side]) Release(now);
        } else {
            var pick = PickGrabTarget(mouse, now, input, fixedGrab, previewHover);
            var (hovered, pair) = AimGrab(acting, pick, mouse, now, input, viewport);
            UpdateGrabPress(mouse, now, input.UpDownMirror);
            if(grabOverlayUp) GrabWheel(mouse);
            DrawGrabCircles(draw, mouse, hovered, pair);
        }
        slapImpacts.DrawRings(draw, now);
        ImGui.End();
    }

    private void GrabKeyUp(double now) {
        mouseOwner.End(MouseOwner.Kind.HoldElbow);
        grabMesh.ResetSlidePick();
        if(press != null) {
            controls.SayGrabKeyUp();
            Release(now);
        }
        targets.Clear();
        handPreview.ForgetTargets();
        handPreview.Stop();
        slapImpacts.DrawRings(ImGui.GetForegroundDrawList(), now);
    }

    private (bool FixedGrab, bool PreviewHover) FindGrabTargets(Acting acting) {
        // A fixed grab uses the targets captured on press. Keep picking for sliding
        // touches, walking into range, visible circles and fresh button input.
        var fixedGrab = press is { Grabbing: true, Approaching: false, Touch: null } activeGrab &&
            handDown[activeGrab.Side] &&
            !slideDown && !AnyHandClicked && !config.ShowCircles;
        var previewHover = !slideDown && !AnyHandDown && press == null && config.UseHands &&
            config.ShowHandPreview;
        var searchAt = Environment.TickCount64;
        var searchActor = previewHover ? acting.Self?.Address ?? 0 : 0;
        if(fixedGrab) {
            targets.Clear();
            pickActors.Clear();
            handPreview.ForgetTargets();
            grabMesh.ExpirePick();
        } else if(!previewHover || !handPreview.TryHoverTargets(searchActor, searchAt, targets, pickActors)) {
            using(perf.Time("preview: target search")) grabCircles.FindTargets(acting, targets, pickActors);
            if(previewHover) handPreview.KeepHoverTargets(searchActor, searchAt, targets, pickActors);
            else handPreview.ForgetTargets();
        }
        return (fixedGrab, previewHover);
    }

    private (int Hovered, bool HaveCamera, Vector3 Camera) GrabCircle(Vector2 mouse) {
        var hovered = -1;
        var best = float.MaxValue;
        // (circles over each other - a part and the one on the far side of the body, seen side on: the nearer to the
        // camera wins, not just the one whose middle is nearer the mouse)
        var haveCamera = CameraPosition(out var circleCamera);
        var nearestCircle = float.MaxValue;
        if(haveCamera)
            for(var i = 0; i < targets.Count; i++)
                if(Vector2.Distance(mouse, targets[i].Screen) <= targets[i].Pixels) nearestCircle = MathF.Min(nearestCircle, Vector3.Distance(circleCamera, targets[i].Centre));
        for(var i = 0; i < targets.Count; i++) {
            var distance = Vector2.Distance(mouse, targets[i].Screen);
            if(distance > targets[i].Pixels) continue;
            var score = distance / targets[i].Pixels + (haveCamera ? (Vector3.Distance(circleCamera, targets[i].Centre) - nearestCircle) * 8f : 0);
            if(score < best) { best = score; hovered = i; }
        }
        return (hovered, haveCamera, circleCamera);
    }

    private readonly record struct GrabPick(int Hovered, int Vertex, SurfaceHit Hit, bool OtherSlaps);

    private GrabPick PickGrabTarget(Vector2 mouse, double now, GrabInput input, bool fixedGrab, bool previewHover) {
        var (hovered, haveCamera, circleCamera) = GrabCircle(mouse);
        // (slap fights: that button in a grab only just begun - a click of its own on what's there, not something for this hand to slide onto)
        var otherSlaps = press is { Grabbing: true } begun && SlapRolled(begun, now);
        // on the body itself: the part whose real skin is under the mouse (its circle only where the skin isn't known)
        var meshVertex = -1;
        SurfaceHit meshHit = default;
        // a lock of hair: an ear / the tail under the mouse nearer the camera wins over it
        if(haveCamera && hovered >= 0 && ZoneDef.All[targets[hovered].Zone].Kind == ZoneKind.Hair) {
            var front = Vector3.Distance(circleCamera, targets[hovered].Centre);
            for(var i = 0; i < targets.Count; i++)
                if(ZoneDef.All[targets[i].Zone].Kind is ZoneKind.Ears or ZoneKind.Tail && Vector2.Distance(mouse, targets[i].Screen) <= targets[i].Pixels &&
                   Vector3.Distance(circleCamera, targets[i].Centre) < front) { front = Vector3.Distance(circleCamera, targets[i].Centre); hovered = i; }
        }
        // ears / tail (no skin dots of their own yet): their circle under the mouse wins over the skin round them (hair,
        // butt). A lock of hair's circle only where the skin in front under the mouse is the hair itself, or there's none
        // (not to a hand sliding over them: what's really under the mouse says where it goes - the tail's circles lie over the butt)
        var looseHovered = hovered >= 0 && ZoneDef.All[targets[hovered].Zone].Kind is ZoneKind.Ears or ZoneKind.Tail && (otherSlaps || !SlidesOn(targets[hovered].Actor));
        var hairHovered = hovered >= 0 && ZoneDef.All[targets[hovered].Zone].Kind == ZoneKind.Hair;
        if(!fixedGrab && config.MeshPick && !looseHovered && haveCamera) {
            var pickCamera = circleCamera;
            var pickHand = previewHover && !input.Group ? handPreview.PreferredSide(input.PhoneHand) : input.Hand;
            var mesh = new GrabMesh.MeshInput(hands, press, pickHand, input.Group, slideDown, previewHover,
                Clicked: AnyHandClicked, ButtonsUnchanged: !buttonsChanged);
            var (picked, pickedActor, pickedKind, pickedSide, pickedVertex, pickedHit) =
                grabMesh.PickGrabMesh(mouse, pickCamera, pickActors, mesh, out var reprojectedVertex, out var reprojected);
            // (someone's hand: grabbed at the wrist, like any skin - holding hands is the hold hands key's only)
            if(picked && pickedKind == ZoneKind.Hand && pickedSide is 0 or 1 && Skin(pickedActor) is { } handCloud &&
               WristSkin(handCloud, pickedSide) is var wristAt and >= 0) {
                pickedKind = ZoneKind.Skin;
                pickedVertex = wristAt;
                pickedHit = default;   // (not where the mouse is)
            }
            if(picked && permissions.TouchRefused(pickedActor)) picked = false;   // (their Touch off for you: nothing of theirs to grab)
            // the hair itself under the mouse: the lock that bit of it hangs from, taken there - anywhere on the hair, not
            // only near a lock's bones. No lock for it: the lock of hair's circle kept over that same one's hair - the
            // skin's pick left (over the face, a breast, someone else in front...: the skin's)
            if(picked && Skin(pickedActor) is { } hairCloud && pickedVertex >= 0 && pickedVertex < hairCloud.Vertices.Count &&
               hairCloud.Vertices[pickedVertex].Area == TouchArea.Hair) {
                if(config.ZoneOn(ZoneKind.Hair) && !permissions.HairRefused(pickedActor) && grabCircles.HairTarget(pickedActor, pickedVertex, pickCamera, out var hairTarget)) {
                    targets.RemoveAll(t => t.Actor == pickedActor && t.Zone == LooseChains.HairZone);   // (their circle on the lock nearest the mouse: this one instead)
                    targets.Add(hairTarget);
                    hovered = targets.Count - 1;
                    picked = false;
                } else if((hairHovered && pickedActor == targets[hovered].Actor) || !config.UseHands) picked = false;   // (hands off: the hair's only picked for its locks)
            }
            if(picked) {
                meshVertex = pickedVertex;
                meshHit = pickedHit;
                // middle mouse held: the hand already on that part slides to this spot (the group key: both, mirrored)
                if(mesh.Slide) grabMesh.MoveHandTo(mesh.Hands, pickedActor, pickedKind, pickedSide, pickedVertex, pickedHit, input.Group, input.UpDownMirror);
                if(pickedKind == ZoneKind.Hand) hovered = -1;
                else if(config.UseHands && (ZoneDef.Touchable(pickedKind) || !otherSlaps && SlidesOn(pickedActor) && grabMesh.GlidesOn(pickedActor, pickedKind))) {
                    // anywhere else on the body (with hands): the hand rests there - and slides along while held (on over the
                    // breasts and butt too, with the rebuilt arm)
                    hovered = -1;
                    // A wrist remap can replace the original vertex. Only reuse the exact projection.
                    if(reprojectedVertex == pickedVertex) {
                        targets.Add(reprojected);
                        hovered = targets.Count - 1;
                    } else if(skinPicks.SkinTarget(pickedActor, pickedVertex, out var skinTarget)) {
                        targets.Add(skinTarget);
                        hovered = targets.Count - 1;
                    }
                    if(press is { Grabbing: true, Touch: { Releasing: false } touching } && touching.Actor == pickedActor && !LeanHeldStill(press, mouse) &&
                        touching.Spot.ClickedVertex != pickedVertex && Skin(pickedActor) is { } touchCloud)
                        grabMesh.SlideTouch(touching, touchCloud, pickedVertex, pickedHit);
                } else if(pickedKind is ZoneKind.Ears or ZoneKind.Tail) {
                    // an ear / the tail: the circle (of its bones) nearest the mouse
                    hovered = -1;
                    var nearest = float.MaxValue;
                    for(var i = 0; i < targets.Count; i++) {
                        var t = targets[i];
                        if(t.Actor != pickedActor || ZoneDef.All[t.Zone].Kind != pickedKind || (pickedSide >= 0 && SideOf(t.Zone) != pickedSide)) continue;
                        var d = Vector2.Distance(mouse, t.Screen);
                        if(d < nearest) { nearest = d; hovered = i; }
                    }
                } else
                hovered = targets.FindIndex(t => t.Actor == pickedActor && ZoneDef.All[t.Zone].Kind == pickedKind &&
                    (pickedSide < 0 || SideOf(t.Zone) == pickedSide));
            } else if(hovered >= 0 && skinPicks.SkinHidesCircle(targets[hovered].Actor, ZoneDef.All[targets[hovered].Zone].Kind)) hovered = -1;
        } else grabMesh.ResetSlidePick();
        if(hovered >= 0 && permissions.TouchRefused(targets[hovered].Actor)) hovered = -1;
        if(hovered >= 0 && ZoneDef.All[targets[hovered].Zone].Kind == ZoneKind.Hand) hovered = -1;   // (hands: the hold hands key's only)
        return new(hovered, meshVertex, meshHit, otherSlaps);
    }

    private (int Hovered, int Pair) AimGrab(Acting acting, GrabPick pick, Vector2 mouse, double now, GrabInput input, ImGuiViewportPtr viewport) {
        var (hovered, meshVertex, meshHit, otherSlaps) = pick;
        var (group, grabOn, phoneHand, hand, _) = input;
        // (a table, a wall seen right next to them: that, if it's what the mouse is on - LeanPicker.cs)
        if(hovered >= 0 && press == null && grabOn && !group && !slideDown)
            using(perf.Time("lean: next to a body"))
                if(surfaces.LeanInstead(mouse, targets[hovered], meshVertex)) (hovered, meshVertex) = (-1, -1);
        ImGui.InvisibleButton("##GrabbySlappyArea", viewport.Size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        // group: the other cheek / breast of the same character goes with it (belly and thighs stay solo)
        var pair = -1;
        if(group && hovered >= 0 && ZoneDef.All[targets[hovered].Zone].Kind is ZoneKind.Butt or ZoneKind.Breasts or ZoneKind.Balls) {
            var other = PartnerZone(targets[hovered].Zone);
            pair = targets.FindIndex(t => t.Actor == targets[hovered].Actor && t.Zone == other);
        }
        // (something in one hand: the other one alone, not both on them)
        if(pair >= 0 && config.UseHands && (propDoings.RpHandFull(0) || propDoings.RpHandFull(1))) pair = -1;
        propDoings.RpFullSay();
        var canAim = hovered >= 0 && press == null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        if(config.UseHands && config.ShowHandPreview && press == null &&
           !AnyHandDown && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
            handPreview.Update(acting, canAim ? targets[hovered] : null, pair >= 0 ? targets[pair] : null, meshVertex, meshHit, phoneHand);
        else handPreview.Stop();
        if(canAim && AnyHandClicked && !propDoings.RpFullPress(hand)) {
            press = new Press {
                Target = targets[hovered], StartMouse = mouse, StartTime = now, Pair = pair >= 0 ? targets[pair] : null,
                Button = hand == 1 ? ImGuiMouseButton.Right : ImGuiMouseButton.Left,
                Vertex = meshVertex, Hit = meshHit,
            };
            looseChains.PickHair(press.Target.Actor, press.Target.Lock);   // (hair: the lock under the mouse is the one slapped / pulled)
        }
        if(otherSlaps && hovered >= 0 && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)) SlapOther(press!, targets[hovered], meshVertex, meshHit, now);
        // nobody under the mouse: a hand on whatever's there, if it reaches (LeanPicker.cs)
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && hovered < 0 && config.UseHands &&
           (press == null || press is { Grabbing: true, Hands: true, Approaching: false, Pair: null } && handDown[1 - press.Side]) &&
           (grabOn || group))
            using(perf.Time("lean: under the mouse")) surfaces.AimAtSurface(mouse, grabOn);
        return (hovered, pair);
    }

    private void UpdateGrabPress(Vector2 mouse, double now, bool upDownMirror) {
        // (your other hand slid along something meanwhile: what this one holds stays as it's pulled)
        if(press != null && mouseOwner.Drags(MouseOwner.Kind.Lean)) {
            if(ImGui.GetIO().MouseDelta is var slid && slid != Vector2.Zero) press.StartMouse += slid;
            press.LeanMouse = mouse;
        }
        // (who it's on gone - out of range, zoned: the press is over; their holds go in DropGoneHolds)
        if(press != null && !ObjectAlive(press.Target.Actor)) {
            Log.Trace("hands", "let go: who it was on is gone");
            press = null;
        }
        if(press == null) return;
        if(!handDown[press.Side]) {
            if(press.Grabbing) Log.Trace("hands", $"let go: the {press.Button} mouse button's not held any more (as ImGui sees it - wants mouse {ImGui.GetIO().WantCaptureMouse})");
            Release(now);
            return;
        }
        if(!press.Grabbing && (now - press.StartTime > config.ClickTime || Vector2.Distance(mouse, press.StartMouse) > 8 * uiScale()))
            StartGrab(press);
        // walking over to them: the hand tries again as you go - in reach, it takes hold
        if(press is { Grabbing: true, Approaching: true } walking) WalkToGrab(walking);
        if(press is not { Grabbing: true, Approaching: false }) return;
        // (with hands too: the part follows the mouse and the hand follows the part - except the penis in a hand:
        // there the hand moves, strokes along it and pulls it about)
        if(press.Hands && PressHand(press) is { Grip.HasChain: true } gripHold)
            handGrips.DragGrip(gripHold, press.Target, mouse, press.StartMouse);
        else if(press.Target.Zone != ZoneDef.SkinZone) Drag(press, mouse, upDownMirror);   // (resting on the skin: nothing to pull)
    }

    internal enum GrabReach { Hold, Walk, Drag }

    private void StartGrab(Press p) {
        p.Grabbing = true;
        var reach = ReachForGrab(p, 1f).Result;
        p.Hands = reach == GrabReach.Hold;
        if(p.Hands) HandsStarted(p);
        if(reach == GrabReach.Walk) {
            p.Approaching = true;
            p.ApproachAt = DateTime.UtcNow;
            p.ActorAtPress = ActorAt(p.Target.Actor);
            Log.Trace("hands", $"out of reach - walking over to {names.Who(p.Target.Actor)}");
        }
        GrabPart(p.Target);
        if(p.Pair is { } both) GrabPart(both);
    }

    private void GrabPart(Target t) => springs.Of(BodyFor(t.Actor), t.Zone).Grab(Strength(config), config.GrabSqueeze);

    private void WalkToGrab(Press walking) {
        // (where the part is now - it may have moved: its circle as found this frame)
        // (a lock of hair: that same lock, at that same spot along it - not whichever lock is nearest the mouse now)
        if(walking.Target.Lock is { } walkLock && CameraPosition(out var walkCamera) &&
           grabCircles.HairTargetOn(walking.Target.Actor, walkLock, walking.Target.Along, walkCamera, out var hairNow)) { walking.Target = hairNow; walking.ActorAtPress = ActorAt(hairNow.Actor); }
        else foreach(var t in targets)
            if(t.Actor == walking.Target.Actor && t.Zone == walking.Target.Zone && t.Lock == walking.Target.Lock) { walking.Target = t; walking.ActorAtPress = ActorAt(t.Actor); break; }
        // (a little inside your reach - 10% - not at its very edge; got there and still not: as far as it does reach)
        var factor = walking.ArrivedAt is { } got && (DateTime.UtcNow - got).TotalSeconds > 0.6 ? 1f : 0.9f;
        var (reach, why) = ReachForGrab(walking, factor);
        if(reach == GrabReach.Hold) {
            walking.Hands = true;
            walking.Approaching = false;
            HandsStarted(walking);
            Log.Trace("hands", "in reach now - grabbed");
        } else if(reach == GrabReach.Drag) {
            walking.Approaching = false;   // (a hand DPS took that hand on the way)
            Log.Trace("hands", $"{why} - the normal grab");
        } else if(walking.ArrivedAt is { } there && (DateTime.UtcNow - there).TotalSeconds > 1.2 && !walking.Closer) {
            walking.Closer = true;   // (there and still not: right up to them)
            walking.ArrivedAt = null;
            Log.Trace("hands", $"there, but still not in reach ({why}) - stepping closer");
        } else if(walking.ArrivedAt is { } close && (DateTime.UtcNow - close).TotalSeconds > 1.2 || (DateTime.UtcNow - walking.ApproachAt).TotalSeconds > 8) {
            walking.Approaching = false;   // (right up to them and still not: the normal grab)
            Log.Trace("hands", $"can't reach it from here ({why}) - the normal grab");
        }
    }

    /// <summary>Try the hand of the button you clicked with, or both for a group grab. On the way over, keep trying
    /// unless a hand DPS has taken that hand.</summary>
    private (GrabReach Result, string Why) ReachForGrab(Press p, float reachFactor) {
        var t = p.Target;
        var zone = ZoneDef.All[t.Zone];
        if((p.Approaching || config.UseHands || zone.Kind == ZoneKind.Hand && people.Roster.IsPair(t.Actor)) &&
            handGrabs.TryStartHands(t, p.Pair, p.Pair == null ? p.Side : null, p.Vertex, reachFactor, p.Hit))
            return (GrabReach.Hold, string.Empty);
        if(p.Approaching) return (dpsHands.DpsHasHandFor(p) ? GrabReach.Drag : GrabReach.Walk, handPlans.MissWhy);

        var acting = holds.ActingNow;
        if(acting.Self is { } why)
            Log.Trace("hands", $"no hand on {names.Who(t.Actor)}'s {new OurText(zone.Name)}: hands {config.UseHands}, walk over {config.GrabApproach}, " +
                $"movement hook {walker.IsOn}, hands grab it {HandPlans.HandsGrab(zone)}, riding {SelfRiding()}, " +
                $"{FlatDistance(ActorAt(t.Actor), why.Position):0.0} m away - {handPlans.MissWhy}");
        var walk = !dpsHands.DpsHasHandFor(p) && config.UseHands && config.GrabApproach && walker.IsOn && acting.Self is { } approacher &&
            t.Actor != approacher.Address && HandPlans.HandsGrab(zone) && !SelfRiding() && FlatDistance(ActorAt(t.Actor), approacher.Position) < 12f;
        return (walk ? GrabReach.Walk : GrabReach.Drag, handPlans.MissWhy);
    }

    private void GrabWheel(Vector2 mouse) {
        // the mouse wheel (with the key held - no click needed): how thick what's held is (the elbow's dragged: HoldElbow.cs)
        var wheelTurn = ImGui.GetIO().MouseWheel;
        if(wheelTurn != 0) {
            // which hand: the mouse button held (left = your left hand, right = your right), else the hand nearest the
            // mouse on screen
            var current = hands;
            HandHold? focus = null;
            if(handDown[0] && current[0] is { Releasing: false } heldLeft) focus = heldLeft;
            else if(handDown[1] && current[1] is { Releasing: false } heldRight) focus = heldRight;
            if(focus == null) {
                var nearest = float.MaxValue;
                foreach(var h in current) {
                    if(h is not { Releasing: false }) continue;
                    var at = h.Arm.IntendedPalm != Vector3.Zero ? h.Arm.IntendedPalm : h.Part.SurfaceWorld;
                    var distance = GameGui.WorldToScreen(at, out var onScreen) ? Vector2.Distance(onScreen, mouse) : 1e6f;
                    if(distance < nearest) { nearest = distance; focus = h; }
                }
            }
            if(focus != null) {
                // the penis without its skin known: the wheel sets how thick it is (the hand wraps round it)
                if(ZoneDef.All[focus.Zone].Kind == ZoneKind.Penis && !(config.SnapToSkin && skinPicks.SkinReady(focus.Actor, ZoneKind.Penis))) {
                    if(MeasuredRadius(focus.Actor) > 0)
                        config.PenisFit = Math.Clamp(config.PenisFit - wheelTurn * 0.03f, 0.5f, 2f);
                    else config.PenisRadius = Math.Clamp(config.PenisRadius - wheelTurn * 0.001f, 0.006f, 0.06f);
                }
                // an ear / the tail / a lock of hair (as thick as an ear): the wheel sets how thick it is (the fingers wrap round it)
                else if(ZoneDef.All[focus.Zone].Kind == ZoneKind.Tail) config.TailRadius = Math.Clamp(config.TailRadius - wheelTurn * 0.002f, 0.005f, 0.1f);
                else if(ZoneDef.All[focus.Zone].Kind is ZoneKind.Ears or ZoneKind.Hair) config.EarRadius = Math.Clamp(config.EarRadius - wheelTurn * 0.001f, 0.003f, 0.05f);
                controls.Save();   // (written once you stop scrolling)
            }
        }
    }

    private void DrawGrabCircles(ImDrawListPtr draw, Vector2 mouse, int hovered, int pair) {
        // the circles
        var pink = ImGui.GetColorU32(new Vector4(1f, 0.45f, 0.75f, 0.9f));
        var pinkFill = ImGui.GetColorU32(new Vector4(1f, 0.45f, 0.75f, 0.18f));
        var gold = ImGui.GetColorU32(new Vector4(1f, 0.85f, 0.35f, 0.95f));
        for(var i = 0; i < targets.Count; i++) {
            var t = targets[i];
            if(!config.ShowCircles) continue;
            var active = press != null && press.Target.Actor == t.Actor &&
                (press.Target.Zone == t.Zone || press.Pair is { } p && p.Zone == t.Zone);
            if(i == hovered || i == pair || active) draw.AddCircleFilled(t.Screen, t.Pixels, pinkFill, 32);
            draw.AddCircle(t.Screen, t.Pixels, active ? gold : pink, 32, active ? 3f : 1.5f);
        }
        if(press is { Grabbing: true, Hands: false } && config.ShowCircles) draw.AddLine(press.StartMouse, mouse, gold, 2f);
    }

    // (anyone in reach - not only those with a circle: a Lalafell has few of them, the skin's what's picked)
    // (everyone with a circle is in it already: added before any of their circles are made)
    private readonly List<nint> pickActors = new();

    internal IReadOnlyList<nint> PickCandidates => pickActors;

    /// <summary>Holding: the part follows the mouse, flat to the camera, as far as its limit lets it.</summary>
    private void Drag(Press grab, Vector2 mouse, bool upDownMirror) {
        DragOne(grab, grab.Target, mouse, upDownMirror);
        if(grab.Pair is { } both) DragOne(grab, both, mouse, upDownMirror, mirror: true);
    }

    /// <param name="mirror">the group grab's other part: it moves the mirror way (left breast pulled left, the right one goes right)</param>
    private void DragOne(Press grab, Target t, Vector2 mouse, bool upDownMirror, bool mirror = false) {
        const float step = 0.02f;
        if(!GameGui.WorldToScreen(t.Centre, out var at) ||
            !GameGui.WorldToScreen(t.Centre + Vector3.UnitX * step, out var x) ||
            !GameGui.WorldToScreen(t.Centre + Vector3.UnitY * step, out var y) ||
            !GameGui.WorldToScreen(t.Centre + Vector3.UnitZ * step, out var z)) return;
        var move = GrabRules.ScreenToWorldMove((x - at) / step, (y - at) / step, (z - at) / step, mouse - grab.StartMouse);
        var spring = springs.Of(BodyFor(t.Actor), t.Zone);
        // an ear / the tail / a lock of hair: the spot you took goes where you drag it (it bends there - as far as it can reach)
        if(spring.Zone.Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair && !float.IsNaN(t.Along) && !mirror &&
            Root(t.Actor, out var partAt, out var partTurn, out var partScale)) {
            var to = Vector3.Transform(t.Centre + move - partAt, Quaternion.Inverse(partTurn)) / partScale;
            looseChains.Drag((t.Actor, spring.Zone.Name), t.Along, to, pair: false);
            spring.Pull(Vector3.Zero, Vector3.Zero);
            return;
        }
        var local = ToModel(move, t);
        if(mirror) local.X = -local.X;   // model X = the body's left / right
        if(mirror && upDownMirror) local.Y = -local.Y;   // (up / down mirrored too: one up, the other down)
        var (offset, turn) = GrabRules.GrabTargets(spring.Zone, local, t.Outward, t.SpinAxis, t.Size, Strength(config) * config.PullLimit, t.Lever);
        if(spring.Zone.Chains != null) {
            spring.BendFrom(t.Outward, t.BodyUp);
            if(spring.Zone.Kind == ZoneKind.Penis) GrabRules.ClampBend(ref turn, t.Outward, t.BodyUp);
        }
        spring.Pull(offset, turn);
    }

    internal void Release(double now) {
        if(press == null) return;
        var t = press.Target;
        var spring = springs.Of(BodyFor(t.Actor), t.Zone);
        if(press.Hands) {
            handModes.ReleaseHands();
            controls.Save();   // keeps a hand distance changed with the wheel
        }
        if(press.Grabbing && press.Hands && handModes.Locked) {
            // hand lock: it stays where it's held (and pulled) - only the lock key lets go
            press = null;
            return;
        }
        if(press.Grabbing) {
            // let go: it springs back on its own (the pull it had becomes the wobble)
            spring.LetGo();
            if(press.Pair is { } both) springs.Of(BodyFor(both.Actor), both.Zone).LetGo();
        }
        // (a click on the tail you drag them by, with that hand's button: it lets go - TailDrag.cs)
        else if(tailDragClicked(t, press.Button)) { press = null; return; }
        var brief = MeantAsSlap(press, now);
        if(!press.Grabbing || brief) SlapClicked(t, press.Pair, press.Side, press.Vertex, press.Hit, brief, now);
        press = null;
    }

    private const float BriefTouch = 0.5f, BriefDrag = 24f;   // (a hand on their butt let go this soon after the press (s), the mouse not moved further (px))

    /// <summary>Your hand sent to someone else's butt and let go again at once, nothing pulled: meant as a slap. Told as it's
    /// let go, so taking hold never waits for it.</summary>
    private bool MeantAsSlap(Press p, double now) => p is { Grabbing: true, Hands: true } && config.HandSlaps && SwungSlap(p.Target.Zone, p.Target.Actor, holds.ActingNow.Self?.Address ?? 0) &&
        now - p.StartTime < BriefTouch && Vector2.Distance(tipsyScreen.Mouse(ImGui.GetMousePos()), p.StartMouse) < BriefDrag * uiScale();

    /// <summary>Where a hand let go at once is meant as a slap: on someone else's butt.</summary>
    private static bool SwungSlap(int zone, nint on, nint slapper) => ZoneDef.All[zone].Kind == ZoneKind.Butt && on != slapper;

    /// <summary>Asked as it goes, not as it's clicked: fighting by now, them gone, or their Touch off for you since - not any more.</summary>
    private bool SlapAllowed(Target t) => permissions.GrabAllowed() && ObjectAlive(t.Actor) && !permissions.TouchRefused(t.Actor) && !(ZoneDef.All[t.Zone].Kind == ZoneKind.Hair && permissions.HairRefused(t.Actor));

    private int slapCounter;
    private readonly SlapQueue slaps = new();
    private const double SlapRollTime = .5;   // (a press younger than this (s): the other hand's button is a slap of its own, not its elbow)

    /// <summary>Your hands with a slap that hasn't touched yet: 1 the left, 2 the right.</summary>
    private int SlapsSwinging => (hands[0] is { Slap: true, Strike.SlapHit: false } ? 1 : 0) | (hands[1] is { Slap: true, Strike.SlapHit: false } ? 2 : 0);

    /// <summary>The other hand's button just went down, this single press still young: one click rolled into the next.</summary>
    private bool SlapRolled(Press p, double now) => p is { Approaching: false, Pair: null } && now - p.StartTime < SlapRollTime && handClicked[1 - p.Side];

    /// <summary>(A grab only just begun) the other hand slaps what's under the mouse, this one holds on.</summary>
    private void SlapOther(Press p, Target t, int vertex, SurfaceHit hit, double now) {
        var side = 1 - p.Side;
        var button = side == 1 ? ImGuiMouseButton.Right : ImGuiMouseButton.Left;
        if(!propDoings.RpFullPress(side) && !tailDragClicked(t, button)) SlapClicked(t, null, side, vertex, hit, false, now);
    }

    /// <summary>A click: a slap - now, or as soon as that hand's last one has landed.</summary>
    private void SlapClicked(Target t, Target? pair, int side, int vertex, SurfaceHit hit, bool brief, double now) {
        if(!SlapAllowed(t)) return;
        var click = new SlapQueue.Click(t, pair, side, vertex, hit, brief, holds.ActingNow.Self?.Address ?? 0, now, hands[0], hands[1]);
        if(!slaps.Waits(click, SlapsSwinging, now)) SlapNow(click, now);
    }

    /// <summary>With your hand, if it reaches (the part jolts when the hand gets there), else at once.</summary>
    private void SlapNow(SlapQueue.Click click, double now) {
        var (t, pair, vertex) = (click.Target, click.Pair, click.Vertex);
        looseChains.PickHair(t.Actor, t.Lock);   // (hair: the lock that was under the mouse at the click, however long the slap waited)
        // (by hand: harder - a real swing behind it)
        if(config.UseHands && config.HandSlaps && HandSlap(click, () => slapImpacts.SlapHit(t, pair, vertex, now, SlapImpacts.HandSlapBoost))) return;
        if(click.Brief) return;
        slaps.Handless(click, now);
        // (a slap by hand is the watch's; one without a hand had no line)
        Log.Act("hands", $"{names.Who(click.By)} slapped {names.Who(t.Actor)}, {new OurText(ZoneDef.All[t.Zone].Name)}{new OurText(pair is { } both ? " and " + ZoneDef.All[both.Zone].Name : "")} (no hand)");
        slapImpacts.SlapHit(t, pair, vertex, now);
    }

    /// <summary>(The UI, every frame) a click that waited goes as soon as its hand's free - if it still may.</summary>
    internal void SlapsWaitingTick(double now) {
        for(var side = 0; side < 2; side++)
            if(slaps.Waiting(side) is { } click && slaps.Next(side, SlapsSwinging, SlapStillMeant(click), now) != null)
                SlapNow(click with { Target = SlapSpotNow(click.Target, click.Vertex), Pair = click.Pair is { } both ? SlapSpotNow(both, -1) : null }, now);
    }

    /// <summary>What was clicked, where that is by now: they may be walking.</summary>
    private Target SlapSpotNow(Target t, int vertex) =>
        t.Lock == null && float.IsNaN(t.Along) && (t.Zone == ZoneDef.SkinZone ? skinPicks.SkinTarget(t.Actor, vertex, out var here) : handGrips.TargetFor(t.Actor, t.Zone, out here)) ? here : t;

    /// <summary>Not for somebody else's hands meanwhile (an actor's, yours again), nor with one that's grabbing now, has something in it, or has taken
    /// hold of what it didn't have at the click.</summary>
    private bool SlapStillMeant(SlapQueue.Click click) {
        if(!SlapAllowed(click.Target) || click.By != (holds.ActingNow.Self?.Address ?? 0)) return false;
        for(var side = 0; side < 2; side++)
            if(click.Needs(side) && (press is { Grabbing: true } p && (p.Pair != null || p.Side == side) || propDoings.RpHandFull(side) || controls.Phone.TakenHand == side ||
               hands[side] is { Slap: false, Releasing: false } held && held != click.Had(side))) return false;
        return true;
    }

    /// <summary>Clicks still waiting: none any more.</summary>
    internal void SlapsForget() => slaps.Clear();

    /// <summary>Your arms the mouse goes through: 1 the left, 2 the right. The one of the button that's down, holding or reaching: what's under it
    /// is meant, so the same hand can be put again where it lies, and never takes itself - to the other hand's button, and with none pressed, it's there.
    /// Any in the middle of a slap, and to a slap of the other hand's the one that's only just taken hold: what's behind it is slapped, not your own arm.</summary>
    internal int ArmsNotThere(int pickHand) {
        var holding = press is { Grabbing: true, Hands: true } p && SlapRolled(p, clock.Elapsed.TotalSeconds) ? p.Side : -1;
        var gone = 0;
        for(var side = 0; side < 2; side++) if(hands[side] is { } on && (on.Slap || side == holding || side == pickHand && !on.Releasing)) gone |= 1 << side;
        return gone;
    }

    /// <summary>A slap with your hand (the button's - both for a group slap): it swings in, the hit when it lands, and
    /// it's straight back. False: no free hand / out of reach (the slap's done without one).</summary>
    private bool HandSlap(SlapQueue.Click click, Action hit) {
        if(ZoneDef.All[click.Target.Zone].Kind is not (ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Penis or ZoneKind.Skin or ZoneKind.Balls)) return false;
        if(TrySwingHands(click) is not { } was) return false;
        var first = true;
        for(var s = 0; s < 2; s++) {
            var before = s == 0 ? was.Left : was.Right;
            if(hands[s] is not { } swung || swung == before) continue;
            swung.Slap = true;
            swung.Strike.SlapId = ++slapCounter;   // (pairs see it too: RemoteHands.cs)
            swung.Strike.SlapGroup = click.Pair != null;
            HandPoser.SlapAfter(swung, before);
            slapBack.SlapLeaves(s, before);
            if(first) swung.Strike.SlapImpact = hit;
            handGrips.SlapShaftSide(swung);
            first = false;
        }
        return !first;
    }

    /// <summary>What the hands held just before the swing, which may have changed while the click waited.</summary>
    private (HandHold? Left, HandHold? Right)? TrySwingHands(SlapQueue.Click click) {
        int? side = click.Pair == null ? click.Side : null;
        // (a hand that's holding on to something: off that for it, and back after - SlapBack.cs. Not a leash, a tail, what isn't by the mouse)
        if(side is { } one ? !slapBack.SlapMay(hands[one]) : !slapBack.SlapMay(hands[0]) || !slapBack.SlapMay(hands[1])) return null;
        var (left, right) = (hands[0], hands[1]);
        SlapBack.SlapKeeps(left);
        SlapBack.SlapKeeps(right);
        return handGrabs.TryStartHands(click.Target, click.Pair, side, click.Vertex, clickedHit: click.Hit) ? (left, right) : null;
    }

    /// <summary>The mouse is your other hand's, sliding along a table or a wall - or hasn't moved since: the hand resting on skin stays where it is.</summary>
    private bool LeanHeldStill(Press p, Vector2 mouse) {
        if(mouseOwner.Drags(MouseOwner.Kind.Lean)) return true;
        if(p.LeanMouse is not { } stood) return false;
        if(Vector2.Distance(stood, mouse) <= 2 * uiScale()) return true;
        p.LeanMouse = null;
        return false;
    }

    /// <summary>The mouse is sliding a resting hand of yours over this one, its arm the rebuilt one: that slides over all of the
    /// body's skin, so it isn't stopped at the edge of a part. (An arm placed the plain way is.)</summary>
    private bool SlidesOn(nint actor) => press is { Grabbing: true, Touch: { Releasing: false, Arm.NewArm: true } hold } && hold.Actor == actor;
    /// <summary>...over yourself: your hair, ears and tail lying over the skin don't stop it either.</summary>
    internal bool SlidesOnSelf(nint actor) => SlidesOn(actor) && press!.Touch!.Spot.OwnBody;

    internal void EndGrab() {
        mouseOwner.End(MouseOwner.Kind.HoldElbow);
        if(press is { Hands: true }) handModes.ReleaseHands();
        LetPartsGo(ref press);
        // (one with a hand waits for its button: that lets the hand go)
        if(otherPress is { Hands: false }) LetPartsGo(ref otherPress);
    }

    private static void LetPartsGo(ref Press? of) {
        if(of is not { } press) return;
        // (ending a grab on someone who's gone: don't make a body for them)
        bodies.GetValueOrDefault(press.Target.Actor)?.Springs[press.Target.Zone]?.LetGo();
        if(press.Pair is { } both) bodies.GetValueOrDefault(both.Actor)?.Springs[both.Zone]?.LetGo();
        of = null;
    }
}
