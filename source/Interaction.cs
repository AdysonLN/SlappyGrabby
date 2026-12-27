using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using static GrabbySlappy.GrabMath;

namespace GrabbySlappy;

/// <summary>A part's circle this frame.</summary>
internal readonly record struct Target(nint Actor, int Zone, Vector3 Centre, Vector2 Screen, float Pixels,
    Vector3 Outward, Vector3 SpinAxis, float Size, Quaternion RootRotation, Vector3 RootScale,
    Vector3 SlapWay,    // model space: which way a slap pushes it (zero: away from the camera)
    Vector3 BodyUp,     // model space: the body's up (for the penis's up / down limits)
    float Along = float.NaN,   // an ear / the tail: how far along it this circle is (0 base .. 1 tip) - a hand holds it there
    float Lever = 0,           // an ear / the tail: how far out from its base (model units) - a pull there turns it that much
    string? Lock = null);      // hair: which lock (its tip bone) - the one taken when this is pressed

internal static class GrabMath {
    // the strength slider's 100% is 2x the parts' own push (it used to be the 200% setting)
    internal static float Strength(Settings config) => config.Strength * 2f;

    /// <summary>From world space into the character's model space (for a direction or a move).</summary>
    internal static Vector3 ToModel(Vector3 world, Target t) =>
        Vector3.Transform(world, Quaternion.Inverse(t.RootRotation)) / new Vector3(
            MathF.Max(t.RootScale.X, 0.01f), MathF.Max(t.RootScale.Y, 0.01f), MathF.Max(t.RootScale.Z, 0.01f));

    /// <summary>A part's side: 0 left, 1 right, -1 neither.</summary>
    internal static int SideOf(int zone) {
        var bone = ZoneDef.All[zone].Bone;
        return bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
    }

    internal static int PartnerZone(int zone) {
        var def = ZoneDef.All[zone];
        if(def.Kind is ZoneKind.Belly or ZoneKind.Penis) return -1;
        for(var i = 0; i < ZoneDef.All.Length; i++) if(i != zone && ZoneDef.All[i].Kind == def.Kind) return i;
        return -1;
    }
}

internal sealed class Press {
    public Target Target;
    public Vector2 StartMouse;
    public Vector2? LeanMouse;        // where the mouse was as your other hand last slid along something (null: it's moved on since)
    public double StartTime;
    public bool Grabbing;
    public Target? Pair;          // group grab: the other cheek / breast, moved along with it
    public bool Hands;            // grabbed with your character's hand(s), not by dragging
    public ImGuiMouseButton Button;   // left click: your left hand; right click: your right hand
    internal int Side => Button == ImGuiMouseButton.Right ? 1 : 0;
    public int Vertex = -1;           // the skin point clicked (the hand goes there), -1: by circle
    public SurfaceHit Hit;            // (...and where on the skin's surface: a hand resting on the skin lands right there)
    public HandHold? Touch;           // a hand resting on the skin (anywhere): it slides along under the mouse
    public bool Approaching;          // too far for your hand: walking over to them (the button still held) - grabbed once in reach
    public DateTime ApproachAt;
    public DateTime? ArrivedAt;       // (got there and the hand still doesn't reach: a moment more, then the normal grab)
    public bool Closer;               // (got there and still not: stepping right up to them)
    public Vector3 ActorAtPress;      // (where they stood when it started: the part moves on with them)
}

// Holding the key: circles over the parts in reach; click = slap, hold = grab and pull.
internal sealed partial class Grabbing(Settings config, Holds holds, MouseOwner mouseOwner, HandleScreen handleScreen, HandleGhost handleGhost,
    FreeArms freeArms, ActorSettings actorSettings, Dictionary<string, RemotePlayer>.ValueCollection pairs,
    Func<float> uiScale, Func<int, string> comboLabel, Grabbing.ShowTip showTip, Perf perf, Names names, TipsyScreen tipsyScreen,
    PropDoings propDoings, GrabCircles grabCircles, GrabMesh grabMesh, HandPreview handPreview, SlapImpacts slapImpacts,
    Springs springs, LooseChains looseChains,
    Grabbing.Controls controls, Grabbing.Permissions permissions, Grabbing.SkinPicks skinPicks, Grabbing.Surfaces surfaces,
    Grabbing.HandActions handActions, Grabbing.Swings swings) {
    internal sealed record Controls(Func<bool> HandLocked, Func<int?> PhoneHand, Action SayGrabKeyUp, Action Save);
    internal sealed record Permissions(Func<bool> GrabAllowed, Func<nint, bool> TouchRefused, Func<nint, bool> HairRefused);
    internal sealed record SkinPicks(HandPreview.FindSkinTarget SkinTarget, Func<nint, ZoneKind, bool> SkinHidesCircle, Func<nint, ZoneKind, bool> SkinReady);
    internal delegate bool PreferSurface(Vector2 mouse, in Target target, int vertex);
    internal sealed record Surfaces(PreferSurface LeanInstead, Action<Vector2, bool> AimAtSurface);
    internal sealed record HandActions(Func<Press, float, (GrabReach Result, string Why)> ReachForGrab,
        Action<HandHold, Target, Vector2, Vector2> DragGrip, Func<Target, ImGuiMouseButton, bool> TailDragClicked);
    internal sealed record Swings(Func<Target, int, Target> SlapSpotNow, Func<SlapQueue.Click, (HandHold? Left, HandHold? Right)?> TrySwingHands,
        Action<int, HandHold, HandHold?, Action?> BeginSlapSwing);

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
            started.Grip.StartBend = started.Grip.BendWorld;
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
        var phoneHand = controls.PhoneHand();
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
        // (a table, a wall seen right next to them: that, if it's what the mouse is on - SurfaceHands.cs)
        if(hovered >= 0 && press == null && grabOn && !group && !slideDown && surfaces.LeanInstead(mouse, targets[hovered], meshVertex)) (hovered, meshVertex) = (-1, -1);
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
        // nobody under the mouse: a hand on whatever's there, if it reaches (SurfaceHands.cs)
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && hovered < 0 && config.UseHands &&
           (press == null || press is { Grabbing: true, Hands: true, Approaching: false, Pair: null } && handDown[1 - press.Side]) &&
           (grabOn || group)) surfaces.AimAtSurface(mouse, grabOn);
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
            handActions.DragGrip(gripHold, press.Target, mouse, press.StartMouse);
        else if(press.Target.Zone != ZoneDef.SkinZone) Drag(press, mouse, upDownMirror);   // (resting on the skin: nothing to pull)
    }

    internal enum GrabReach { Hold, Walk, Drag }

    private void StartGrab(Press p) {
        p.Grabbing = true;
        var reach = handActions.ReachForGrab(p, 1f).Result;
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
        var (reach, why) = handActions.ReachForGrab(walking, factor);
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
}

public sealed partial class Plugin {
    private int CapturingKey => keys.Capturing;

    /// <summary>In a duty or PvP: nobody moves you there - no following, no leash holding your keys, no /follow, no hops.</summary>
    private static bool NoFollowHere => InDuty;   // (a PvP match is a duty - the PvP lobby, the Wolves' Den, isn't)

    /// <summary>In a PvP match - a duty. Not the PvP areas outside one (the Wolves' Den): the game calls those PvP too.</summary>
    private static bool InPvPMatch => Client.IsPvP && InDuty;

    private static bool InDuty =>
        Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BoundByDuty] ||
        Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BoundByDuty56] ||
        Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BoundByDuty95];

    /// <summary>Cutscenes always work (a duty's cutscene too).</summary>
    private static bool InCutscene =>
        Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.OccupiedInCutSceneEvent] ||
        Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.WatchingCutscene] ||
        Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.WatchingCutscene78];

    /// <summary>Where you are, for what a drink shows (Tipsiness).</summary>
    private static Tipsiness.Place TipsyPlace() {
        var swims = Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Swimming] || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Diving];
        return new(Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Casting], InDuty, InPvPMatch, InCutscene, swims,
            Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted] || swims || InCutscene);
    }

    // (a mouse button: straight from the mouse - the game's key state doesn't have them all; only with the game in front)
    internal static bool MouseKey(VirtualKey key) => key is VirtualKey.LBUTTON or VirtualKey.RBUTTON or VirtualKey.MBUTTON or VirtualKey.XBUTTON1 or VirtualKey.XBUTTON2;
    internal static bool MouseKeyDown(VirtualKey key) => (GetAsyncKeyState((int)key) & 0x8000) != 0 && GameInFront();
    internal static bool KeyDown(VirtualKey key) => MouseKey(key) ? MouseKeyDown(key) : Services.Keys.IsVirtualKeyValid(key) && Services.Keys[key];

    private int? GrabPhoneHand => phoneUp ? PhoneHandSide : null;

    private (bool Left, bool RightClicked, bool Slide) UpdateHandButtons() {
        var slide = CapturingKey == 0 && keys.Down(config.SlideKey);
        var left = CapturingKey == 0 && keys.Down(config.LeftHandKey);
        var right = CapturingKey == 0 && keys.Down(config.RightHandKey);
        return grabbing.MapHandButtons(left, right, slide);
    }

    /// <summary>Whether anyone's grabbed or slapped at all now, whatever's pressed.</summary>
    private bool GrabAllowed() => config.Enabled && HandsRunning && Client.IsLoggedIn &&
        !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] && !InPvPMatch &&   // never in combat / PvP
        (config.InGpose || !Client.IsGPosing) && (config.InDuty || !InDuty || InCutscene);

    private void UpdateInteraction(Acting acting, Lips mouth) {
        using var scope = acting.Begin();
        var now = clock.Elapsed.TotalSeconds;
        handModes.UpdateHandLock();
        handModes.UpdateUpDownMirror();
        var buttons = UpdateHandButtons();
        grabbing.SlapsWaitingTick(now);
        handPreview.DropUnusedNativeGhost();
        grabbing.UpdateGrabOverlay(acting, now, GrabKeys(acting, mouth, buttons), out grabOverlayUp);
    }

    private Grabbing.GrabInput? GrabKeys(Acting acting, Lips mouth, (bool Left, bool RightClicked, bool Slide) buttons) {
        var group = CapturingKey == 0 && keys.Down(config.GroupKey);
        var grabOn = keys.Down(config.Key);
        var kissKey = CapturingKey == 0 && config.KissKey != 0 && keys.Down(config.KissKey);
        kissControls.KissKeyPress(mouth, kissKey);
        var held = GrabAllowed() && CapturingKey == 0 && (grabOn || group || kissKey) && !(SelfLalafell && kissKey);
        // (the kiss key held - or, kissing on, the group key: the mouse is the lips'; the grab key still grabs)
        {
            var lips = held && (kissKey || (kissControls.KissMode && group));
            if(lips || !(grabOn || group)) held = false;
            kissControls.UpdateKissInput(acting, mouth, lips, handModes.Locked, buttons.RightClicked, buttons.Left, buttons.Slide);
        }
        return held ? new Grabbing.GrabInput(group, grabOn, GrabPhoneHand, PickHandNow, handModes.Mirror) : null;
    }

    private void SayGrabKeyUp() =>
        Log.Trace("hands", $"let go: the grab key's off / not allowed now (enabled {config.Enabled}, hands running {HandsRunning}, combat {Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]}, duty {InDuty})");

    private bool SkinHidesCircle(nint actor, ZoneKind kind) => SkinCovers(actor, kind) || SkinLacks(actor, kind);

    private void AimAtSurface(Vector2 mouse, bool grabOn) {
        // The group key alone can still put a prop down.
        if(!RpPlaceByGrab(mouse) && grabOn) LeanHover(mouse);
    }

    /// <summary>Try the hand of the button you clicked with, or both for a group grab. On the way over, keep trying
    /// unless a hand DPS has taken that hand.</summary>
    private (Grabbing.GrabReach Result, string Why) ReachForGrab(Press p, float reachFactor) {
        var t = p.Target;
        var zone = ZoneDef.All[t.Zone];
        if((p.Approaching || config.UseHands || zone.Kind == ZoneKind.Hand && IsPair(t.Actor)) &&
            handGrabs.TryStartHands(t, p.Pair, p.Pair == null ? p.Side : null, p.Vertex, reachFactor, p.Hit))
            return (Grabbing.GrabReach.Hold, string.Empty);
        if(p.Approaching) return (dpsHands.DpsHasHandFor(p) ? Grabbing.GrabReach.Drag : Grabbing.GrabReach.Walk, handPlans.MissWhy);

        var acting = holds.ActingNow;
        if(acting.Self is { } why)
            Log.Trace("hands", $"no hand on {Who(t.Actor)}'s {new OurText(zone.Name)}: hands {config.UseHands}, walk over {config.GrabApproach}, " +
                $"movement hook {walker.IsOn}, hands grab it {HandPlans.HandsGrab(zone)}, riding {SelfRiding()}, " +
                $"{FlatDistance(ActorAt(t.Actor), why.Position):0.0} m away - {handPlans.MissWhy}");
        var walk = !dpsHands.DpsHasHandFor(p) && config.UseHands && config.GrabApproach && walker.IsOn && acting.Self is { } approacher &&
            t.Actor != approacher.Address && HandPlans.HandsGrab(zone) && !SelfRiding() && FlatDistance(ActorAt(t.Actor), approacher.Position) < 12f;
        return (walk ? Grabbing.GrabReach.Walk : Grabbing.GrabReach.Drag, handPlans.MissWhy);
    }

    private bool MayPickPlayer(nint actor) => IsPair(actor) || StrangersTest || ownActors.IsLocal(actor);   // (test: anyone; your test copy)

    private void DropUnusedGrabBody(nint actor, Body body) {
        // nothing touched it: don't keep it - unless it's still in use: Customize+ measured on it (your own, while
        // your hands hold someone else - dropped, its measuring was lost every frame the key was held, and your
        // profile's arm turns came back)
        foreach(var spring in body.Springs) if(spring != null) return;
        if(grabbing.PressedPart?.Actor != actor && hands[0]?.Actor != actor && hands[1]?.Actor != actor && !RemoteHolds(actor) &&
            !Follows(actor) && body.Pre == null) bodies.Remove(actor);
    }

    /// <summary>What was clicked, where that is by now: they may be walking.</summary>
    private Target SlapSpotNow(Target t, int vertex) =>
        t.Lock == null && float.IsNaN(t.Along) && (t.Zone == ZoneDef.SkinZone ? SkinTarget(t.Actor, vertex, out var here) : handGrips.TargetFor(t.Actor, t.Zone, out here)) ? here : t;
}

internal sealed class GrabCircles(Settings config, Companions companions, LooseChains looseChains, Func<Nearby> NearYou, Func<nint, bool> MayPickPlayer,
    Func<nint, bool> HairRefused, Action<nint, Body> DropUnusedGrabBody) {
    // a body on the bind pose of the example character: hip to knee is 0.356 m
    private const float ThighLength = 0.356f;

    /// <summary>The circles of every part in reach: on screen, not too far from the camera, sized to the character.</summary>
    internal void FindTargets(Acting acting, List<Target> targets, List<nint> pickActors) {
        targets.Clear();
        pickActors.Clear();
        if(!CameraPosition(out var camera)) return;
        var self = Objects.LocalPlayer;
        var gpose = Client.IsGPosing;
        var range = config.MaxDistance * 2.5f + 2;
        var near = NearYou();
        foreach(var obj in Objects) {
            if(obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter) continue;   // (Lalafell too: only some parts - LalaGuard)
            // in GPose the world's characters stay behind, hidden, under the GPose copies: only the copies count
            if(gpose && obj.ObjectIndex < 200) continue;
            if(Vector3.DistanceSquared(camera, obj.Position) > range * range) continue;
            // (only those near you, as their skin is picked: from you, not the camera - zoomed out, you'd be too far yourself.
            // Not in GPose: its actors are put about as you like)
            if(!gpose && !near.Has(obj.Address)) continue;
            if(companions.HiddenForClone(obj.Address)) continue;   // (an NPC hidden while its copy walks with you)
            // (Actor Hands: "yourself" is the actor whose hands they are)
            var isSelf = acting.Actor is { } actor ? obj.Address == actor.Address
                : self != null && (obj.Address == self.Address || (gpose && Presence.IsCopyOf(obj, self)));
            if(isSelf ? !config.Self : !config.Others) continue;
            // other players: only your pairs (GPose's own copies aside); NPCs: anyone
            if(!isSelf && obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && !gpose && !MayPickPlayer(obj.Address)) continue;
            pickActors.Add(obj.Address);
            AddTargets(obj.Address, camera, targets);
        }
    }

    private readonly List<Target> hairAimTargets = new();

    /// <summary>The lock of hair a point of the hair mesh hangs from (HairAtVertex): its circle there, as AddTargets
    /// makes hair's.</summary>
    internal bool HairTarget(nint actor, int vertex, Vector3 camera, out Target target) {
        target = default;
        return LooseChains.HairZone >= 0 && looseChains.HairAtVertex(actor, vertex, out var key, out var along) && HairTargetOn(actor, key, along, camera, out target);
    }

    /// <summary>Hair's circle on that lock (by its tip bone), that far along it - as it is now.</summary>
    internal bool HairTargetOn(nint actor, string key, float along, Vector3 camera, out Target target) {
        target = default;
        if(LooseChains.HairZone < 0) return false;
        hairAimTargets.Clear();
        AddTargets(actor, camera, hairAimTargets, aimedHair: (key, along));
        var found = hairAimTargets.FindIndex(t => t.Zone == LooseChains.HairZone);
        if(found < 0) return false;
        target = hairAimTargets[found];
        return true;
    }

    private (string Key, float Along, Vector3 At, Vector3 Dir, float Lever)? HairForCircle(nint actor, Vector3 camera,
        float radius, bool held, (string Key, float Along)? aimedHair) {
        if(HairRefused(actor)) return null;
        if(aimedHair is { } aim) looseChains.AimHair((actor, aim.Key, aim.Along));
        try {
            return looseChains.HairSpot(actor, camera, radius, held, out var key, out var along, out var at, out var dir, out var lever)
                ? (key, along, at, dir, lever) : null;
        } finally {
            if(aimedHair.HasValue) looseChains.AimHair(null);
        }
    }

    private IReadOnlyList<Vector3>? LineForCircles(nint actor, ZoneDef zone) {
        if(looseChains.CircleLine(actor, zone) is not { } line) {
            SayLooseCircles(zone, 0);
            return null;
        }
        // (the tail: only where one's drawn - not tail bones with no tail on them, a tail a mod hides. A hand
        // on it already keeps it)
        return zone.Kind == ZoneKind.Tail && !HasTailMesh(actor) && !looseChains.HandOnTail(actor) ? null : line;
    }

    private void SayLooseCircles(ZoneDef zone, int count) {
        if(!looseChains.FirstLog($"circle {zone.Name}")) return;
        if(count == 0) Log.Debug($"[zones] {new OurText(zone.Name)}: none of its bones found - no circle");
        else Log.Debug($"[zones] {new OurText(zone.Name)}: {count} circles");
    }

    internal void AddTargets(nint actor, Vector3 camera, List<Target> into, int? heldZone = null, (string Key, float Along)? aimedHair = null) {
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
        var body = BodyFor(actor);
        try {
            if(!ModelPoint(actor, body, "j_kosi", out var pelvis) || !ModelPoint(actor, body, "j_sebo_a", out var waist) ||
                !ModelPoint(actor, body, "j_sebo_b", out var chest) || !ModelPoint(actor, body, "j_sebo_c", out var upperChest) ||
                !ModelPoint(actor, body, "j_asi_a_l", out var hipL) || !ModelPoint(actor, body, "j_asi_a_r", out var hipR) ||
                !ModelPoint(actor, body, "j_asi_b_l", out var kneeL) || !ModelPoint(actor, body, "j_asi_b_r", out var kneeR)) return;
            // how big the character is, from the length of the thigh (doesn't change with the pose)
            var size = Math.Clamp((Vector3.Distance(hipL, kneeL) + Vector3.Distance(hipR, kneeR)) / 2 / ThighLength * rootScale.Y, 0.3f, 3f);
            // (too far from the camera for any of their circles - AddCircle's own limit, and the 2.5 m a part could be from
            // the hips: none worked out, only to be thrown away)
            if(!heldZone.HasValue && Vector3.Distance(camera, rootAt + Vector3.Transform(pelvis * rootScale, rootTurn)) >
                (config.MaxDistance + 2.5f) * Math.Max(0.6f, size)) return;
            // the body's own directions, so circles stay on the right side however it's posed
            var up = SafeNormal(upperChest - pelvis, Vector3.UnitY);
            var left = SafeNormal(hipL - hipR, Vector3.UnitX);
            var forward = SafeNormal(Vector3.Cross(left, up), Vector3.UnitZ);
            var chestUp = SafeNormal(upperChest - chest, up);
            var chestForward = forward;
            if(ModelPoint(actor, body, "j_mune_l", out var muneL) && ModelPoint(actor, body, "j_mune_r", out var muneR))
                chestForward = SafeNormal(Vector3.Cross(SafeNormal(muneL - muneR, left), chestUp), forward);
            // (near enough for a circle - a part that's looked for: anywhere)
            bool InReach(Vector3 world) => heldZone.HasValue || Vector3.Distance(camera, world) <= config.MaxDistance * Math.Max(0.6f, size);
            void AddCircle(int z, ZoneDef zone, Vector3 centre, Vector3 outward, Vector3 spin, Vector3 slapWay, float alongAt = float.NaN, float lever = 0, string? hairLock = null, (Vector3 At, float Radius)? ball = null) {
                var world = rootAt + Vector3.Transform(centre * rootScale, rootTurn);
                // (measured: the circle is the ball itself, the part's spot its front on the skin - where a hand goes)
                var round = ball is { } b ? rootAt + Vector3.Transform(b.At * rootScale, rootTurn) : world;
                var radius = ball is { } r ? r.Radius * rootScale.Y : zone.Radius * size;
                if(!InReach(world)) return;
                // the circle's size on screen: its radius, side-on to the camera. Off the screen (behind the camera,
                // first person): no circle - the mouse's pick skips it, but a part looked for (held, grabbed) is still
                // found where it is
                Vector2 screen = default;
                var pixels = 0f;
                if(GameGui.WorldToScreen(round, out var projected)) {
                    var view = SafeNormal(round - camera, Vector3.UnitZ);
                    var side = SafeNormal(Vector3.Cross(view, Vector3.UnitY), Vector3.UnitX);
                    if(GameGui.WorldToScreen(round + side * radius, out var edge)) {
                        screen = projected;
                        pixels = Math.Clamp(Vector2.Distance(projected, edge), 6f, 400f);
                    }
                }
                if(!heldZone.HasValue && pixels <= 0f) return;
                into.Add(new Target(actor, z, world, screen, pixels, outward, spin, size, rootTurn, rootScale, slapWay, up, alongAt, lever, hairLock));
            }
            for(var z = 0; z < ZoneDef.All.Length; z++) {
                var zone = ZoneDef.All[z];
                if(heldZone.HasValue ? z != heldZone.Value : !config.ZoneOn(zone.Kind)) continue;
                if(LalaOff(zone.Kind) && LalaGuard(actor)) continue;
                if(zone.Kind is ZoneKind.Skin or ZoneKind.Hand) continue;   // (by the skin itself, no circle)
                if(zone.Kind == ZoneKind.Hair) {
                    // hair: one circle, on the lock nearest the mouse where it's nearest (everything: on the lock being
                    // pulled - where a hand on it is looked for). Their hair set not to be grabbed: none
                    if(HairForCircle(actor, camera, zone.Radius * size, heldZone.HasValue, aimedHair) is { } hair)
                        AddCircle(z, zone, hair.At, hair.Dir, hair.Dir, Vector3.Zero, hair.Along, hair.Lever, hair.Key);
                    continue;
                }
                if(zone.Chains != null) {
                    // one circle, near the tip of the first chain the skeleton has (the erect one; the flaccid one if
                    // there's no erect one) - the other chain's bones sit somewhere you can't see; grabbing bends both
                    var loose = zone.Kind is ZoneKind.Ears or ZoneKind.Tail;   // (ears in the face's skeleton; the tail's in the body's)
                    if(loose) {
                        // an ear / the tail: a circle on each of its bones (near each one's end), so it can be taken
                        // anywhere along it
                        if(LineForCircles(actor, zone) is not { } line) continue;
                        var total = 0f;
                        for(var k = 1; k < line.Count; k++) total += Vector3.Distance(line[k - 1], line[k]);
                        if(total < 1e-4f) continue;
                        var sofar = 0f;
                        for(var k = 1; k < line.Count; k++) {
                            var piece = Vector3.Distance(line[k - 1], line[k]);
                            var share = line.Count == 2 ? 0.7f : 0.8f;   // (a single-bone ear: a bit in from its tip)
                            var at = sofar + piece * share;
                            var dirHere = SafeNormal(line[k] - line[k - 1], forward);
                            AddCircle(z, zone, line[k - 1] + dirHere * piece * share, dirHere, dirHere, Vector3.Zero, at / total, at);
                            sofar += piece;
                        }
                        SayLooseCircles(zone, line.Count - 1);
                        continue;
                    }
                    var placed = false;
                    foreach(var chain in zone.Chains) {
                        Vector3 chainBase, chainTip;
                        if(!ModelPoint(actor, body, chain[0], out chainBase) || !ModelPoint(actor, body, chain[^1], out chainTip)) continue;
                        var along = SafeNormal(chainTip - chainBase, forward);
                        AddCircle(z, zone, Vector3.Lerp(chainBase, chainTip, 0.85f), along, along, Vector3.Zero);
                        placed = true;
                        break;
                    }
                    _ = placed;
                    continue;
                }
                Vector3 centre, outward, spin;
                var slapWay = Vector3.Zero;
                switch(zone.Kind) {
                    case ZoneKind.Butt:
                        if(!ModelPoint(actor, body, zone.Bone, out var cheek)) continue;
                        outward = -forward;
                        centre = cheek + outward * 0.06f * size - up * 0.01f * size;
                        spin = outward;
                        // a butt slap: from the outside of the cheek in - into the body and toward the middle
                        var toMiddle = zone.Bone.EndsWith("_l", StringComparison.Ordinal) ? -left : left;
                        slapWay = SafeNormal(-outward + toMiddle * 0.6f, -outward);
                        break;
                    case ZoneKind.Breasts:
                        if(!ModelPoint(actor, body, zone.Bone, out var breast)) continue;
                        outward = chestForward;
                        centre = breast + outward * 0.08f * size - chestUp * 0.01f * size;
                        spin = outward;
                        break;
                    case ZoneKind.Balls:
                        if(!ModelPoint(actor, body, zone.Bone, out var ball)) continue;
                        outward = SafeNormal(forward - up, forward);
                        centre = ball + outward * 0.025f * size - up * 0.015f * size;
                        spin = up;
                        break;
                    case ZoneKind.Belly:
                        outward = forward;
                        centre = waist + forward * 0.11f * size - up * 0.03f * size;
                        spin = up;
                        break;
                    default:
                        var leftSide = zone.Bone.EndsWith("_l", StringComparison.Ordinal);
                        var hip = leftSide ? hipL : hipR;
                        var knee = leftSide ? kneeL : kneeR;
                        outward = forward;
                        centre = Vector3.Lerp(hip, knee, 0.35f) + forward * 0.06f * size;
                        spin = SafeNormal(knee - hip, -up);
                        break;
                }
                (Vector3 At, float Radius)? asMeasured = null;
                // (measured only for those near enough: a crowd further off would take the few places there are)
                if(zone.Kind is ZoneKind.Butt or ZoneKind.Breasts or ZoneKind.Balls && InReach(rootAt + Vector3.Transform(centre * rootScale, rootTurn)) &&
                   MeasuredBall(actor, zone, out var itsBall, out var itsFront)) { asMeasured = itsBall; centre = itsFront; }
                AddCircle(z, zone, centre, outward, spin, slapWay, ball: asMeasured);
            }
        } finally { DropUnusedGrabBody(actor, body); }
    }
}

internal sealed partial class Grabbing {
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
            holds.ReleaseHands(holds.ActingNow, controls.HandLocked());
            controls.Save();   // keeps a hand distance changed with the wheel
        }
        if(press.Grabbing && press.Hands && controls.HandLocked()) {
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
        else if(handActions.TailDragClicked(t, press.Button)) { press = null; return; }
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
        if(!propDoings.RpFullPress(side) && !handActions.TailDragClicked(t, button)) SlapClicked(t, null, side, vertex, hit, false, now);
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
        slapImpacts.SlapHit(t, pair, vertex, now);
    }

    /// <summary>(The UI, every frame) a click that waited goes as soon as its hand's free - if it still may.</summary>
    internal void SlapsWaitingTick(double now) {
        for(var side = 0; side < 2; side++)
            if(slaps.Waiting(side) is { } click && slaps.Next(side, SlapsSwinging, SlapStillMeant(click), now) != null)
                SlapNow(click with { Target = swings.SlapSpotNow(click.Target, click.Vertex), Pair = click.Pair is { } both ? swings.SlapSpotNow(both, -1) : null }, now);
    }

    /// <summary>Not for somebody else's hands meanwhile (an actor's, yours again), nor with one that's grabbing now, has something in it, or has taken
    /// hold of what it didn't have at the click.</summary>
    private bool SlapStillMeant(SlapQueue.Click click) {
        if(!SlapAllowed(click.Target) || click.By != (holds.ActingNow.Self?.Address ?? 0)) return false;
        for(var side = 0; side < 2; side++)
            if(click.Needs(side) && (press is { Grabbing: true } p && (p.Pair != null || p.Side == side) || propDoings.RpHandFull(side) || controls.PhoneHand() == side ||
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
        if(swings.TrySwingHands(click) is not { } was) return false;
        var first = true;
        for(var s = 0; s < 2; s++) {
            var before = s == 0 ? was.Left : was.Right;
            if(hands[s] is not { } swung || swung == before) continue;
            swung.Slap = true;
            swung.Strike.SlapId = ++slapCounter;   // (pairs see it too: RemoteHands.cs)
            swung.Strike.SlapGroup = click.Pair != null;
            swings.BeginSlapSwing(s, swung, before, first ? hit : null);
            first = false;
        }
        return !first;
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
        if(press is { Hands: true }) holds.ReleaseHands(holds.ActingNow, controls.HandLocked());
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

internal sealed class SlapImpacts(Settings config, Holds holds, Jiggles jiggles, System.Collections.Concurrent.ConcurrentQueue<Action> slapsFelt,
    OwnToys ownToys, SoundClips clips, Sounds soundPlayer, Springs springs, SlapImpacts.FindTarget TargetFor, SlapImpacts.CountStat Count) {
    internal delegate bool FindTarget(nint actor, int zone, out Target target);
    internal delegate void CountStat(ref int stat);

    private readonly List<(Vector2 At, float Pixels, double Time)> slapRings = new();

    internal void DrawRings(ImDrawListPtr draw, double now) {
        for(var i = slapRings.Count - 1; i >= 0; i--) {
            var (at, pixels, time) = slapRings[i];
            var age = (float)(now - time) / 0.3f;
            if(age >= 1) { slapRings.RemoveAt(i); continue; }
            draw.AddCircle(at, pixels * (1 + age), ImGui.GetColorU32(new Vector4(1f, 0.85f, 0.4f, 1 - age)), 32, 3f);
        }
    }

    /// <summary>A slap cut short - that hand's wanted for something else: it lands now, never silently gone.</summary>
    internal static void SlapLandsNow(HandHold? hold) {
        if(hold is not { Slap: true, Strike.SlapHit: false }) return;
        hold.LetGo(HandRelease.SlapLanded);
        try { hold.Strike.SlapImpact?.Invoke(); } catch(Exception ex) { Log.Warning($"[hands] the slap's hit failed ({ex})"); }
        hold.Strike.SlapImpact = null;
    }

    /// <summary>What's been slapped takes it, where a plain hand on the skin pulls nothing: a thigh twists round itself, the way the
    /// hand pushed it; a head's knocked; a hip passes some of it on to the thigh and the cheek on that side. <paramref name="outward"/>:
    /// the skin's facing there (world).</summary>
    private void SlapFlesh(nint actor, ZoneKind kind, SkinCloud? cloud, int vertex, Vector3 spot, Vector3 from, Vector3 outward, float boost = HandSlapBoost) {
        if(!config.Enabled) return;
        var v = cloud != null && vertex >= 0 && vertex < cloud.Vertices.Count ? cloud.Vertices[vertex] : null;
        if(kind is ZoneKind.Hair or ZoneKind.Ears || kind == ZoneKind.Skin && v != null && SlapOnHead(cloud!, v)) {
            if(!Root(actor, out var stands, out var facing, out var size) || !ModelPoint(actor, HandBody(actor), "j_kubi", out var neck)) return;
            var undo = Quaternion.Inverse(facing);
            // (the way the skin's pushed in, and a little the way the hand came)
            var push = SafeNormal(-SafeNormal(outward, Vector3.UnitZ) * .7f + SafeNormal(spot - from, -outward) * .3f, -outward);
            Vector3 arm = Vector3.Transform(spot - stands, undo) / size - neck, into = Vector3.Transform(push, undo);
            slapsFelt.Enqueue(() => jiggles.HeadSlap(actor, arm, into));
            return;
        }
        if(kind != ZoneKind.Skin || v == null || DrawnLalafell(actor)) return;
        // (a thigh under something more that's worn: that's skin as any, by its bone it's still the thigh)
        var thigh = v.Kind == ZoneKind.Thighs || v.PartBone.StartsWith("j_asi_a_", StringComparison.Ordinal);
        var onHip = !thigh && v.Area == TouchArea.Hips;
        var side = onHip ? v.Rest.X > 0 ? 0 : 1 : !thigh ? -1 : v.PartBone.EndsWith("_l", StringComparison.Ordinal) ? 0 : v.PartBone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
        if(side < 0) return;
        if(onHip) HipToCheek(actor, side, SafeNormal(spot - from, -outward), boost);
        var way = side == 0 ? -1f : 1f;                    // (hit square on: outward, as a thrust has it)
        var body = HandBody(actor);
        var s = SideName[side];
        if(ModelPoint(actor, body, $"j_asi_a_{s}", out var hip) && ModelPoint(actor, body, $"j_asi_b_{s}", out var knee) && Root(actor, out var at, out var turn, out var scale))
            way = SlapTwist(at + Vector3.Transform(hip * scale, turn), at + Vector3.Transform(knee * scale, turn), spot, from, way);
        var round = way;
        slapsFelt.Enqueue(() => jiggles.JiggleSlap(actor, side, round, onHip ? HipToThighShare : 1));
    }
    private const float HipToThighShare = .5f, HipToCheekShare = .4f;   // (of a slap right on them)
    private const float HipMost = 2.8f;   // (a cheek slapped harder than this goes no further, it's at its stop: from the hip it stays under half of that)

    /// <summary>A slap on the hip, as the cheek beside it feels it: its own slap, only weaker - the other one not at all.</summary>
    private void HipToCheek(nint actor, int side, Vector3 push, float boost) {
        if(!config.ZoneOn(ZoneKind.Butt) || LalaGuard(actor) || !Root(actor, out _, out var turn, out _)) return;
        var zone = Array.FindIndex(ZoneDef.All, z => z.Kind == ZoneKind.Butt && z.Bone.EndsWith(side == 0 ? "_l" : "_r", StringComparison.Ordinal));
        if(zone < 0) return;
        // (not to be found on the screen just now: about as it'd be)
        var there = TargetFor(actor, zone, out var cheek);
        var back = there ? cheek.Outward : -Vector3.UnitZ;
        GrabRules.Slap(springs.Of(BodyFor(actor), zone), Vector3.Transform(push, Quaternion.Inverse(turn)), back, there ? cheek.SpinAxis : back, there ? cheek.Size : 1, MathF.Min(Strength(config) * boost, HipMost) * HipToCheekShare, random);
    }

    /// <summary>Skin (or hair) that goes with the head.</summary>
    internal static bool SlapOnHead(SkinCloud cloud, SkinVertex v) {
        if(v.Area == TouchArea.Hair) return true;
        var main = 0;
        for(var k = 1; k < v.Weights.Length && k < v.Bones.Length; k++) if(v.Weights[k] > v.Weights[main]) main = k;
        if(v.Bones.Length == 0 || v.Bones[main] < 0 || v.Bones[main] >= cloud.BoneNames.Count) return false;
        var name = cloud.BoneNames[v.Bones[main]];
        foreach(var start in new[] { "j_kao", "j_f_", "j_kami", "j_ex_h", "j_mimi", "j_zer" }) if(name.StartsWith(start, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Which way round a thigh goes, slapped there from there.</summary>
    internal static float SlapTwist(Vector3 hip, Vector3 knee, Vector3 spot, Vector3 from, float square) {
        var axis = SafeNormal(knee - hip, -Vector3.UnitY);
        var off = spot - hip;
        off = SafeNormal(off - axis * Vector3.Dot(off, axis), Vector3.UnitZ);
        var push = Vector3.Dot(Vector3.Cross(off, SafeNormal(spot - from, -off)), axis);
        return MathF.Abs(push) < .12f ? square : MathF.Sign(push);
    }

    /// <summary>A pair's hand slap landing here: the part jolts (from their side), its sound - a group slap's two hands:
    /// each its own part, one sound. Their slap sounds: a few a second at most, however many come.</summary>
    internal void RemoteSlapHit(RemotePlayer remote, HandHold hold) {
        if(!ObjectAlive(hold.Actor)) return;
        if(Objects.LocalPlayer is { } slapped && slapped.Address == hold.Actor) Count(ref config.StatSlapsTaken);
        ownToys.ToyHitNote(ToyHit.Slap, hold.Strike.Slapper, hold.Actor, config.Strength * HandSlapBoost);   // (your toy: if it's you slapped)
        // (anywhere on the skin, or a part that isn't to be found just now: no part to jolt - but it's heard, where the hand is)
        if(!TargetFor(hold.Actor, hold.Zone, out var t)) {
            var there = hold.Arm.IntendedPalm != Vector3.Zero ? hold.Arm.IntendedPalm : hold.Part.SurfaceWorld;
            SlapFlesh(hold.Actor, ZoneDef.All[hold.Zone].Kind, hold.Spot.ClickedCloud, hold.Spot.ClickedVertex, there, SlapCameFrom(hold, there), hold.Part.OutwardWorld);
            RemoteSlapHeard(remote, hold, there);
            return;
        }
        var spring = springs.Of(BodyFor(hold.Actor), hold.Zone);
        var into = t.SlapWay != Vector3.Zero ? t.SlapWay
            : ToModel(SafeNormal(t.Centre - SlapCameFrom(hold, t.Centre), -Vector3.Transform(t.Outward, t.RootRotation)), t);
        if(spring.Zone.Chains != null) spring.BendFrom(t.Outward, t.BodyUp);
        GrabRules.Slap(spring, into, t.Outward, t.SpinAxis, t.Size, Strength(config) * HandSlapBoost, random);
        var partner = PartnerZone(t.Zone);
        if(!hold.Strike.SlapGroup && partner >= 0 && config.ZoneOn(ZoneDef.All[partner].Kind))
            GrabRules.Slap(springs.Of(BodyFor(t.Actor), partner), t.SlapWay != Vector3.Zero ? -t.Outward : into, t.Outward, t.SpinAxis, t.Size, Strength(config) * 0.35f * HandSlapBoost, random);
        SlapFlesh(t.Actor, ZoneDef.All[t.Zone].Kind, null, -1, t.Centre, SlapCameFrom(hold, t.Centre), hold.Part.OutwardWorld);
        RemoteSlapHeard(remote, hold, t.Centre);
    }

    /// <summary>The slapper's shoulders, about - gone meanwhile: from right in front of it.</summary>
    private Vector3 SlapCameFrom(HandHold hold, Vector3 spot) =>
        hold.Strike.Slapper != 0 && ObjectAlive(hold.Strike.Slapper) ? ActorAt(hold.Strike.Slapper) + Vector3.UnitY * 1.2f : spot + SafeNormal(hold.Part.OutwardWorld, Vector3.UnitZ);

    private void RemoteSlapHeard(RemotePlayer remote, HandHold hold, Vector3 at) {
        if(hold.Strike.SlapGroup && hold.Side == 1) return;   // (a group slap: the left hand's sound is the one)
        var now = DateTime.UtcNow;
        if((now - remote.Grabs.SlapSoundsFrom).TotalSeconds > 1) { remote.Grabs.SlapSoundsFrom = now; remote.Grabs.SlapSounds = 0; }
        if(++remote.Grabs.SlapSounds > 5) return;
        SlapSound(at, remote.Owner);
    }

    internal const float HandSlapBoost = 1.4f;   // (a slap by hand: this much harder)

    /// <summary>A group slap hits both parts at full strength, with one count and one sound.</summary>
    internal void SlapHit(Target t, Target? pair, int vertex, double now, float boost = 1f) {
        Count(ref config.StatSlapsGiven);
        ownToys.ToyHitNote(ToyHit.Slap, holds.ActingNow.Self?.Address ?? 0, t.Actor, config.Strength * boost);
        if(pair is { } both) {
            Full(t);
            Full(both);
        } else SlapOne(t, now, boost, vertex);
        SlapSound(t.Centre);

        void Full(Target one) {
            GrabRules.Slap(springs.Of(BodyFor(one.Actor), one.Zone), SlapInto(one), one.Outward, one.SpinAxis, one.Size, Strength(config) * boost, random);
            if(config.ShowCircles && one.Pixels > 0f) slapRings.Add((one.Screen, one.Pixels, now));
        }
    }

    /// <summary>A slap: into the body from the camera's side (the cheek next to it feels it too, a bit).</summary>
    private void SlapOne(Target t, double now, float boost, int vertex) {
        var spring = springs.Of(BodyFor(t.Actor), t.Zone);
        var into = SlapInto(t);
        if(spring.Zone.Chains != null) spring.BendFrom(t.Outward, t.BodyUp);   // its limits for the swing
        GrabRules.Slap(spring, into, t.Outward, t.SpinAxis, t.Size, Strength(config) * boost, random);
        var partner = PartnerZone(t.Zone);
        if(partner >= 0 && config.ZoneOn(ZoneDef.All[partner].Kind))
            GrabRules.Slap(springs.Of(BodyFor(t.Actor), partner), t.SlapWay != Vector3.Zero ? -t.Outward : into, t.Outward, t.SpinAxis, t.Size, Strength(config) * 0.35f * boost, random);
        if(config.ShowCircles && t.Pixels > 0f) slapRings.Add((t.Screen, t.Pixels, now));
        SlapFlesh(t.Actor, ZoneDef.All[t.Zone].Kind, Skin(t.Actor), vertex, t.Centre, holds.ActingNow.Self is { } slapper ? slapper.Position + Vector3.UnitY * 1.2f : t.Centre + Vector3.Transform(t.Outward, t.RootRotation), Vector3.Transform(t.Outward, t.RootRotation), boost);
    }

    /// <summary>A slap's sound, there: one of the takes at random (none there yet: nothing).</summary>
    private void SlapSound(Vector3 at, nint source = 0) {
        if(clips.SlapTakes() is var takes and > 0) soundPlayer.Play($"slap_{random.Next(1, takes + 1)}", at, 0.9f, source: source);
    }

    /// <summary>Which way a slap pushes (model space): the part's own way (a butt cheek: from outside in),
    /// or else away from the camera.</summary>
    internal static Vector3 SlapInto(Target t) {
        if(t.SlapWay != Vector3.Zero) return t.SlapWay;
        var into = CameraPosition(out var camera) ? SafeNormal(t.Centre - camera, -t.Outward) : -t.Outward;
        return ToModel(into, t);
    }
}

public sealed partial class Plugin {
    private bool statsDirty;
    private DateTime statsSavedAt = DateTime.UtcNow;
    private void Count(ref int stat) { if(!mainConfig.StatsOn) return; stat++; statsDirty = true; }
    private double climaxCountedAt = -100;
    /// <summary>A climax for the stats - shooting and the body's waves at the same time: one.</summary>
    private void CountClimax() {
        var now = clock.Elapsed.TotalSeconds;
        if(now - climaxCountedAt < 8) return;
        climaxCountedAt = now;
        Count(ref config.StatClimaxes);
    }
    /// <summary>Every stat back to 0 (yours - and the GPose actor's, if that's who's set).</summary>
    internal void ResetStats() {
        foreach(var settings in new[] { mainConfig, config })
            foreach(var f in CountFields) f.SetValue(settings, 0);
        mainConfig.CountsReset++;
        Save();
        (statsDirty, statsSavedAt) = (true, default);   // (in their file too, at once)
    }

    // ---- the stats' own file: CountsFile.cs
    private static readonly System.Reflection.FieldInfo[] CountFields = Array.FindAll(typeof(Settings).GetFields(), f => f.FieldType == typeof(int) && f.Name.StartsWith("Stat", StringComparison.Ordinal));
    private System.Threading.Tasks.Task countsWriting = System.Threading.Tasks.Task.CompletedTask;
    private volatile bool countsFailed;
    private bool countsAhead;                   // (the settings have fewer than their file)
    private static string StatsFile => System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "stats.json");
    private CountsFile.Kept CountsNow() {
        var counts = new Dictionary<string, int>(CountFields.Length);
        foreach(var f in CountFields) counts[f.Name] = (int)f.GetValue(mainConfig)!;
        return new(mainConfig.CountsReset, counts);
    }

    /// <summary>(Loading) as many as the settings or the file have.</summary>
    private void LoadCounts() {
        var kept = CountsFile.Together(CountsNow(), CountsFile.Read(StatsFile));
        mainConfig.CountsReset = kept.Resets;
        foreach(var f in CountFields) f.SetValue(mainConfig, kept.Counts[f.Name]);
    }

    /// <summary>Written off this thread, as they are now. False: the last ones are still being written. (now: these after them.)</summary>
    private bool WriteCounts(bool now = false) {
        if(!now && !countsWriting.IsCompleted) return false;
        statsDirty = false;
        tally.Take(clock.Elapsed.TotalSeconds);
        countsAhead = true;
        statsSavedAt = DateTime.UtcNow;
        var (path, counts) = (StatsFile, CountsNow());
        countsWriting = filesAhead.Surely(() => {
            try { CountsFile.Write(path, counts); }
            catch(Exception ex) { countsFailed = true; Log.Warning($"[stats] couldn't be written, in the settings instead: {ex}"); }
        });
        return true;
    }
    /// <summary>Every frame: the counts saved now and then (not on every slap). now: unloading - what isn't written yet is, and waited for with all else.</summary>
    private void SaveStats(bool now = false) {
        knownCodes.SaveKnownCodes(now, now);
        if(now ? statsDirty || tally.Waiting : statsDirty && (DateTime.UtcNow - statsSavedAt).TotalSeconds >= 60) WriteCounts(now);
        // (unloading: in the settings as well - an older version run next knows only those, and whether the file could be written nobody waits to hear)
        if(countsFailed || now && countsAhead) { countsFailed = countsAhead = false; Save(); }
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

    private void BeginSlapSwing(int side, HandHold swung, HandHold? before, Action? hit) {
        HandPoser.SlapAfter(swung, before);
        slapBack.SlapLeaves(side, before);
        if(hit != null) swung.Strike.SlapImpact = hit;
        handGrips.SlapShaftSide(swung);
    }
}

internal sealed class GrabMesh(Settings config, Perf perf, Func<float> uiScale, GrabMesh.PickFromSkin MeshPick, HandPreview.FindSkinTarget SkinTarget) {
    internal delegate bool PickFromSkin(Vector2 mouse, Vector3 camera, IEnumerable<nint> actors, out nint actor, out ZoneKind kind,
        out int side, out int vertex, out SurfaceHit hit, int? hand);

    internal readonly record struct MeshInput(Holds.Slots Hands, Press? Press, int Hand, bool Group, bool Slide, bool Preview,
        bool Clicked, bool ButtonsUnchanged);

    internal (bool Picked, nint Actor, ZoneKind Kind, int Side, int Vertex, SurfaceHit Hit) PickGrabMesh(
        Vector2 mouse, Vector3 pickCamera, List<nint> actors, MeshInput input, out int? reprojectedVertex, out Target reprojected) {
        bool picked;
        int pickedVertex, pickedSide;
        nint pickedActor;
        ZoneKind pickedKind;
        SurfaceHit pickedHit;   // (where on the surface: kept with the pick - a hand resting on the skin lands there)
        // hover samples can wait for the next preview update; a click always checks the current skin point
        var pickNow = DateTime.UtcNow;
        var pickAt = MeetMouse(mouse, input);   // (the mouse - your other arm come out from under it: ArmMeet.cs)
        var sincePick = (pickNow - lastPickAt).TotalMilliseconds;
        reprojected = default;
        var sliding = !input.Preview && config.UseHands && !input.Clicked && input.ButtonsUnchanged &&
            (input.Press is { Grabbing: true, Approaching: false, Touch: { Releasing: false } } ||
             input.Slide && (input.Hands[0] is { Releasing: false } || input.Hands[1] is { Releasing: false }));
        if(!sliding) ResetSlidePick();
        var reuse = input.Hand == lastPickHand && input.Preview == lastPickWasPreview && !input.Clicked &&
            (input.Preview ? sincePick < 45 : sincePick < 50 && Vector2.DistanceSquared(pickAt, lastPickMouse) < 1f);
        if(sliding) {
            var stamp = Stopwatch.GetTimestamp();
            var same = slideDeadline != 0 && input.Hand == lastPickHand && slidePress == input.Press &&
                slideMode == (input.Slide, input.Group, Client.IsGPosing) && slideActors.SequenceEqual(actors) &&
                Vector3.DistanceSquared(pickCamera, slideCamera) < 0.01f &&
                Vector2.DistanceSquared(pickAt, lastPickMouse) <= 64f * 64f;
            var due = SlidePickDue(ref slideDeadline, stamp, !same);
            var radius = Math.Clamp(config.PickDistance, 2f, 200f) * uiScale();
            // Preserve the stationary miss cache, but never drag an empty pick onto a new pixel.
            if(lastPick is { } hit) {
                reuse = same && (!due || reuse) && actors.Contains(hit.Actor) &&
                    Skin(hit.Actor) is { } current && current.Read == slideSkinRead &&
                    SkinTarget(hit.Actor, hit.Vertex, out reprojected) &&
                    Vector2.DistanceSquared(reprojected.Screen, pickAt) <= radius * radius;
            } else reuse &= same;
            perf.SlideSought(reuse);
            if(!reuse) {
                slideCamera = pickCamera;
                slidePress = input.Press;
                slideMode = (input.Slide, input.Group, Client.IsGPosing);
                slideActors.Clear();
                slideActors.AddRange(actors);
            }
        }
        lastPickHand = input.Hand;
        lastPickWasPreview = input.Preview;
        if(reuse && (lastPick == null || actors.Contains(lastPick.Value.Actor))) {
            picked = lastPick.HasValue;
            (pickedActor, pickedKind, pickedSide, pickedVertex, pickedHit) = lastPick.GetValueOrDefault();
        } else {
            using(perf.Time("interaction: mesh pick"))
                picked = MeshPick(pickAt, pickCamera, actors, out pickedActor, out pickedKind, out pickedSide, out pickedVertex, out pickedHit, input.Hand);
            lastPick = picked ? (pickedActor, pickedKind, pickedSide, pickedVertex, pickedHit) : null;
            if(sliding) slideSkinRead = picked && Skin(pickedActor) is { } skin ? skin.Read : -1;
            (lastPickMouse, metPicked) = (pickAt, mouse);
            lastPickAt = pickNow;
        }
        reprojectedVertex = sliding && reuse ? lastPick?.Vertex : null;
        return (picked, pickedActor, pickedKind, pickedSide, pickedVertex, pickedHit);
    }

    /// <summary>Whether a hand sliding over the skin may go on over that part of theirs: only one it could grab there (its
    /// setting; never a Lalafell's or a child's, nor yours as one).</summary>
    internal bool GlidesOn(nint actor, ZoneKind kind) => ZoneDef.GlidesOver(kind) && config.ZoneOn(kind) && !LalaGuard(actor);

    /// <summary>The part a resting hand has slid onto: a breast, the butt. Skin: neither.</summary>
    internal static ZoneKind SlidOnto(HandHold hold) =>
        ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin && hold.Spot.ClickedCloud is { } cloud && hold.Spot.ClickedVertex >= 0 && hold.Spot.ClickedVertex < cloud.Vertices.Count &&
        ZoneDef.GlidesOver(cloud.Vertices[hold.Spot.ClickedVertex].Kind) ? cloud.Vertices[hold.Spot.ClickedVertex].Kind : ZoneKind.Skin;

    /// <summary>Middle-drag: the hand holding that part (the one on that side) slides to that skin point - the penis:
    /// to that point along the shaft. With the group key the other hand goes to the same spot mirrored. <paramref name="hit"/>:
    /// where on the skin's surface the mouse is (the hand lands right there; the mirrored one by its point).</summary>
    internal void MoveHandTo(Holds.Slots hands, nint actor, ZoneKind kind, int side, int vertex, SurfaceHit hit, bool both, bool upDownMirror) {
        if(Skin(actor) is not { } cloud || vertex < 0 || vertex >= cloud.Vertices.Count) return;
        // anywhere on the body: the hand resting nearest there slides over (just the one)
        // (a breast, the butt that no hand has hold of: one with the measured arm does)
        var glides = GlidesOn(actor, kind) &&
            !hands.Exists(h => h is { Releasing: false } && h.Actor == actor && ZoneDef.All[h.Zone].Kind == kind && (both || SideOf(h.Zone) == side));
        if(ZoneDef.Touchable(kind) || glides) {
            HandHold? nearest = null;
            var nearestDistance = float.MaxValue;
            foreach(var hold in hands) {
                if(hold == null || hold.Releasing || hold.Actor != actor || hold.Zone != ZoneDef.SkinZone || (glides && hold.Arm.NewArm != true)) continue;
                var from = hold.Spot.ClickedVertex >= 0 && hold.Spot.ClickedCloud == cloud && hold.Spot.ClickedVertex < cloud.Vertices.Count
                    ? Vector3.DistanceSquared(cloud.Vertices[hold.Spot.ClickedVertex].Rest, cloud.Vertices[vertex].Rest) : 1e6f;
                if(from < nearestDistance) { nearestDistance = from; nearest = hold; }
            }
            if(nearest != null && nearest.Spot.ClickedVertex != vertex) SlideTouch(nearest, cloud, vertex, hit);
            return;
        }
        foreach(var hold in hands) {
            if(hold == null || hold.Releasing || hold.Actor != actor || ZoneDef.All[hold.Zone].Kind != kind) continue;
            var holdSide = SideOf(hold.Zone);
            int spot;
            if(holdSide < 0 || holdSide == side) spot = vertex;                       // the part under the mouse
            else if(both) spot = MirroredVertex(cloud, vertex, upDownMirror);          // the other one: mirrored
            else continue;
            if(spot < 0) continue;
            var v = cloud.Vertices[spot];
            if(v.Kind == ZoneKind.Penis) {
                if(!float.IsNaN(v.T)) hold.Grip.GripGoal = Math.Clamp(v.T, HandPoser.GripMin, HandPoser.GripMax);   // (slides there)
                continue;
            }
            if(hold.Spot.ClickedVertex == spot && hold.Spot.ClickedCloud == cloud) continue;
            if(!SlideDue(hold)) continue;
            hold.Spot.ClickedVertex = spot;
            hold.Spot.ClickedCloud = cloud;
            hold.Spot.ClickedHit = spot == vertex ? hit : default;
            hold.Spot.AnchorWheel = float.NaN;   // lands again there (the bone update picks it up)
        }
    }

    // (lands again there, gliding over: Hands.cs)
    internal void SlideTouch(HandHold hold, SkinCloud cloud, int vertex, SurfaceHit hit) {
        if(MeetStill(hold) || !SlideDue(hold)) return;
        hold.Spot.SlideHit = hit;   // (before SlideTo: the bone update goes by that)
        hold.Spot.SlideTo = vertex;
        hold.Spot.SlideCloud = cloud;
        if(hold is { Spot.OwnBody: true, Arm.NewArm: true }) MeetChose(hold, cloud, vertex, metPicked, lastPickMouse);
    }

    private (nint Actor, ZoneKind Kind, int Side, int Vertex, SurfaceHit Hit)? lastPick;
    private Vector2 lastPickMouse = new(-1e6f);
    private int lastPickHand = -1;   // (whose button was down at the last pick)
    private DateTime lastPickAt;
    private bool lastPickWasPreview;
    private long slideDeadline;
    private int slideSkinRead;
    private Vector3 slideCamera;
    private Press? slidePress;
    private (bool Slide, bool Group, bool GPose) slideMode;
    private readonly List<nint> slideActors = new();

    internal bool GrabSliding => slideDeadline != 0;
    internal (nint Actor, int Vertex)? PickedForElbow =>
        lastPick is { } pick && (DateTime.UtcNow - lastPickAt).TotalMilliseconds <= 500 ? (pick.Actor, pick.Vertex) : null;
    internal (nint Actor, ZoneKind Kind, int Vertex)? PickedWithin(double milliseconds) =>
        lastPick is { } pick && (DateTime.UtcNow - lastPickAt).TotalMilliseconds < milliseconds ? (pick.Actor, pick.Kind, pick.Vertex) : null;

    internal void ExpirePick() => lastPickAt = default;

    internal void ResetSlidePick() {
        if(slideDeadline == 0) return;
        slideDeadline = 0;
        slidePress = null;
        ExpirePick();
    }

    // Accumulate deadlines, not frame durations. At 80 FPS this admits 3 searches
    // per 4 draws instead of rounding 16.67 ms up to two full frames each time.
    private static bool SlidePickDue(ref long deadline, long now, bool restart) {
        var period = Stopwatch.Frequency / 60;
        if(restart || deadline == 0) deadline = now;
        if(now < deadline) return false;
        deadline += ((now - deadline) / period + 1) * period;
        return true;
    }

    /// <summary>Dragging a hand over the skin: it lands again at most ~12 times a second (landing works the skin out
    /// afresh - every frame was a big slowdown); the last spot is caught up with as soon as the mouse rests.</summary>
    private static bool SlideDue(HandHold hold) {
        var now = DateTime.UtcNow;
        if((now - hold.Spot.SlidAt).TotalSeconds < 0.08) return false;
        hold.Spot.SlidAt = now;
        return true;
    }

    // ---- the drag of a hand on yourself

    private (HandHold? Hold, SkinCloud? Cloud, int Vertex, Vector2 Mouse, Vector2 Off, bool Met) metDrag;   // the spot it was last sent to: with the mouse where, and how far (px) that was from the spot; and whether an arm has come out from under the mouse since the drag began
    private Vector2 metMouse, metPick, metPicked;   // this frame's: the mouse, and where the skin's picked for it; and where the mouse was as it was last picked (lastPickMouse)

    /// <summary>Where the skin's picked for the mouse: right there - but with your other arm come to meet the hand, from the spot on it
    /// as it's drawn, on by what the mouse has moved since. So to the end of the drag, off that arm too: back at the mouse, the hand would jump.</summary>
    private Vector2 MeetMouse(Vector2 mouse, MeshInput input) {
        metMouse = metPick = mouse;
        var hold = input.Press is { Grabbing: true, Touch: { Releasing: false, Spot.OwnBody: true, Arm.NewArm: true } touch } ? touch
            : input.Slide && metDrag.Hold is { Releasing: false } moved && (input.Hands[0] == moved || input.Hands[1] == moved) ? moved : null;
        if(hold == null) { metDrag = default; return mouse; }
        if(metDrag.Hold != hold) {
            metDrag = default;
            MeetChose(hold, hold.Spot.ClickedCloud, hold.Spot.ClickedVertex, mouse, mouse);
            return mouse;
        }
        metDrag.Met |= hold.Arm.Meet != default;
        // (dressed anew: sent to the same spot of the new skin - with the mouse still nothing else sends it)
        var cloud = Skin(hold.Actor);
        if(cloud != null && cloud != metDrag.Cloud && metDrag.Cloud is { } was && (uint)metDrag.Vertex < (uint)was.Vertices.Count &&
           SkinNearest(cloud, was.Vertices[metDrag.Vertex].Rest, was.Vertices[metDrag.Vertex].RestNormal) is >= 0 and var same) {
            (metDrag.Cloud, metDrag.Vertex) = (cloud, same);
            (hold.Spot.SlideHit, hold.Spot.SlideTo, hold.Spot.SlideCloud) = (default, same, cloud);
        }
        if(metDrag.Met && cloud == metDrag.Cloud && SkinTarget(hold.Actor, metDrag.Vertex, out var at)) metPick = at.Screen + metDrag.Off + mouse - metDrag.Mouse;
        return metPick;
    }

    /// <summary>The hand's been sent to that spot: picked with the mouse there, at <paramref name="pick"/>.</summary>
    private void MeetChose(HandHold hold, SkinCloud? cloud, int vertex, Vector2 mouse, Vector2 pick) =>
        metDrag = (hold, cloud, vertex, mouse, SkinTarget(hold.Actor, vertex, out var at) ? pick - at.Screen : default, metDrag.Met && metDrag.Hold == hold);

    /// <summary>The mouse hasn't moved since: what's under it now came there by itself (this arm gone out from under it), and the hand stays.</summary>
    private bool MeetStill(HandHold hold) => metDrag.Hold == hold && Vector2.Distance(metMouse, metDrag.Mouse) < 2 * uiScale();
}
