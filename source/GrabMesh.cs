using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using static GrabbySlappy.GrabMath;

namespace GrabbySlappy;

/// <summary>Caches skin mesh picks during hover and drag and slides resting hands across skin, breasts, and butt.</summary>
internal sealed class GrabMesh(Settings config, Perf perf, Func<float> uiScale, GrabMesh.PickFromSkin MeshPick, HandPreview.FindSkinTarget SkinTarget) {
    internal delegate bool PickFromSkin(Vector2 mouse, Vector3 camera, IEnumerable<nint> actors, out nint actor, out ZoneKind kind,
        out int side, out int vertex, out SurfaceHit hit, int? hand);

    internal readonly record struct MeshInput(HandSlots Hands, Press? Press, int Hand, bool Group, bool Slide, bool Preview,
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
            (Vector2.DistanceSquared(pickAt, lastPickMouse) < 1f ? sincePick < (input.Preview ? 120 : 50) : input.Preview && sincePick < 45);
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
    internal void MoveHandTo(HandSlots hands, nint actor, ZoneKind kind, int side, int vertex, SurfaceHit hit, bool both, bool upDownMirror) {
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
