using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Aftertouch.Render;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using static GrabbySlappy.LeanSpots;

namespace GrabbySlappy;

/// <summary>Probes world geometry under the mouse to pick, drag, and rotate surface spots where hands can lean.</summary>
internal sealed class LeanPicker(Settings config, Leans leans, LeanAgain leanAgain, LeanPlans plans, LeanView leanView, StandingBody standing,
    Props props, PropPack propPack, PropHands propHands, HandPreview handPreview, SurfaceLook surfaceLook, Overlay overlay, GhostPicture ghosts,
    MouseOwner mouseOwner, PhoneMouse phoneMouse, Grabbing grabbing, Func<int, bool> handBusy, SkinPicker skinPicker,
    float pickUnderCursor, Func<float> uiScale) {
    private const float LeanApart = .115f;                       // (two hands next to each other: no nearer)
    private const int LookEvery = 50;                            // (ms: each look's gone through for a spot. One every frame was most of what a hover cost)
    private (DepthPatch? Patch, LeanSpot? Spot, Vector3?[] From) leanSeen = (null, null, new Vector3?[DepthProbe.Side * DepthProbe.Side]);
    private long leanPutAt, leanTriedAt;
    private int leanTries = -1;                                  // (the hand whose button's down, not on anything yet)

    internal int HandToLight => leanOnHand >= 0 && Environment.TickCount64 - leanOnHandAt < 120 ? leanOnHand : -1;
    internal void HideWish() => leanWish = null;

    internal void LeanGlideFrom(Vector3 at) {
        leanTries = -1;
        (leanAt, leanMouse, leanMoved, leanTurned) = (at, ImGui.GetMousePos(), 0, false);
        leanWish = null;
    }

    /// <summary>The way the mouse points, from the camera.</summary>
    private static bool MouseRay(Vector2 mouse, out Vector3 camera, out Vector3 way) {
        way = default;
        var view = ImGui.GetMainViewport();
        return CameraPosition(out camera) && RpViewNow() is { } m && ViewRay((mouse - view.Pos) / view.Size, camera, m, out way);
    }

    // (held: where on it you've got it - it's only the mouse that slides it from there. Not whatever comes under it as the camera goes: that
    // may go with your head, that with the body stepping up, and so on and on)
    private Vector3 leanAt;
    private Vector2 leanMouse;
    private long leanMoved;
    private bool leanTurned;

    /// <summary>The place the mouse has taken it to: so much further over the screen, on what it's on.</summary>
    private void LeanDrag(Vector2 by, LeanHand held) {
        if(!GameGui.WorldToScreen(leanAt, out var on) || !MouseRay(on + by, out var camera, out var way)) return;
        leanAt = LeanDragged(leanAt, held.At, held.Out, camera, way);
    }

    private long leanOnHandAt;                                   // (seen with the grab key held, just now)
    private int leanOnHand = -1;                                 // (your own hand, lying on something, right under the mouse)
    private readonly LeanAsk leanAsk = new();

    /// <summary>What a place that's seen is really: you in the way of it, it's what your hand's on, as that goes on behind you there. (Your hand on a
    /// table doesn't make a hole in it, all round where it lies.)</summary>
    private Func<Vector3, Vector3?> LeanBehind(nint me, Vector3 camera, Vector3 way) {
        // (as much of you as is anywhere near between there and the camera)
        var line = SafeNormal(way - camera, Vector3.UnitZ);
        var skin = leanView.LeanSkinOf(me).Where(s => {
            var from = Math.Clamp(Vector3.Dot((s.A + s.B) / 2 - camera, line), 0, 40);
            return SegmentTo(camera + line * from, s.A, s.B) < s.Thick + .34f;
        }).ToArray();
        var on = new List<(Vector3 At, Vector3 Out, Vector3 Wrist, Vector3 Tips, LeanHand Hand)>();
        for(var one = 0; one < 2; one++) if(leans.At(me, one) is { Going: false } lean && lean.Thick <= 0 && propHands.RpArmOf(me, one) is { } its)
            on.Add((lean.At, lean.Out, its.WristWorld, its.WristWorld + its.FingersWorld * (.19f * its.WorldScale), lean));
        return p => {
            var mine = false;
            foreach(var (a, b, thick) in skin) if(SegmentTo(p, a, b) < thick) { mine = true; break; }
            // (a cuff, a ring: over it, right at the hand)
            if(!mine) foreach(var (at, out_, wrist, tips, _) in on) if(Vector3.Dot(p - at, out_) is > .006f and < .09f && SegmentTo(p, wrist, tips) < .055f) { mine = true; break; }
            if(!mine) return p;
            var goes = SafeNormal(p - camera, Vector3.UnitZ);
            foreach(var (at, out_, _, _, hand) in on) {
                var down = Vector3.Dot(goes, out_);
                if(down < -.05f && camera + goes * (Vector3.Dot(at - camera, out_) / down) is var there && Vector3.Distance(there, camera) > Vector3.Distance(p, camera) - .01f && hand.Knows(there)) return there;
            }
            return null;
        };
    }

    /// <summary>That's one of their arms that lies on something, or the hand at the end of it.</summary>
    private bool LeanArmHas(nint who, int arms, Vector3 at) {
        for(var side = 0; side < 2; side++) {
            if((arms >> side & 1) == 0 || propHands.RpArmOf(who, side) is not { } arm || arm.Joints.Frame == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) continue;
            Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
            var size = arm.WorldScale;
            if(SegmentTo(at, World(arm.Joints.Elbow), arm.WristWorld) < .075f * size || SegmentTo(at, World(arm.Joints.Shoulder), World(arm.Joints.Elbow)) < .095f * size || SegmentTo(at, arm.WristWorld, arm.WristWorld + arm.FingersWorld * (.19f * size)) < .065f * size) return true;
        }
        return false;
    }

    /// <summary>Not on your other hand: next to it.</summary>
    private LeanSpot LeanNext(nint me, int side, LeanSpot spot) {
        if(leans.At(me, 1 - side) is not { Going: false } other) return spot;
        var off = spot.At - other.At;
        var bar = spot.Thick > 0;
        if(bar) off = spot.Along * Vector3.Dot(off, spot.Along);
        else if(Vector3.Dot(spot.Out, other.Out) < .8f) return spot;
        else off -= spot.Out * Vector3.Dot(off, spot.Out);
        if(Vector3.Distance(spot.At, other.At) > .25f || off.Length() >= LeanApart || !Root(me, out _, out var turn, out var scale)) return spot;
        var outward = Vector3.Transform(new Vector3(side == 0 ? 1 : -1, 0, 0), turn);
        outward = bar ? spot.Along * (Vector3.Dot(outward, spot.Along) < 0 ? -1 : 1) : outward - spot.Out * Vector3.Dot(outward, spot.Out);
        var way = off.Length() > .03f ? SafeNormal(off, outward) : SafeNormal(outward, off);
        return spot with { At = spot.At + way * (LeanApart * MathF.Max(scale.Y, .05f) - Vector3.Dot(off, way)), Seen = spot.Seen };
    }

    /// <summary>What's under the mouse to put a hand on - as last seen, and looked at again.</summary>
    private LeanSpot? LeanUnder(nint me, Vector2 mouse, Vector3 near, LeanHand? sliding) {
        var now = Environment.TickCount64;
        leanView.Look(now);
        var view = ImGui.GetMainViewport();
        if(!MouseRay(mouse, out var camera, out var way)) return null;
        var byCollision = ImGui.GetIO().KeyShift;
        var looks = !byCollision && !surfaceLook.Rests && ghosts.GhostHostReady(now, PictureFor.Look);
        if(!looks && !byCollision) leanOnHand = -1;   // (nobody looks any more: what the last look said of your hand doesn't go on)
        if(looks && view.Size.Y > 1 && RpViewNow() is { } through) {
            var tall = new Vector3(through.M12, through.M22, through.M32).Length() / 2;
            var far = MathF.Max(sliding != null ? Vector3.Distance(camera, sliding.At) : surfaceLook.HowFar, .4f);
            overlay.Show(OverlayLayer.Surface, new SurfaceWish((mouse - view.Pos) / view.Size, Math.Clamp(LeanRound * tall / far, .02f, .45f), near, now, OverlayView()) { Every = sliding != null ? 0 : LookEvery });
            if(overlay.Seen is { } seen && now - seen.At < 300) {
                // (that look gone through already, a spot in it or none: with none, the game's collision, where the mouse is now)
                if(ReferenceEquals(leanSeen.Patch, seen.Patch)) return leanSeen.Spot ?? LeanCollides(camera, way);
                const int side = DepthProbe.Side;
                var places = leanPlaces;
                for(var y = 0; y < side; y++) for(var x = 0; x < side; x++) places[y * side + x] = seen.Patch[x, y];
                leanOnHand = -1;
                if(sliding == null && places[side / 2 * side + side / 2] is { } seenAt) for(var one = 0; one < 2; one++)
                    if(leans.Rests(me, one) && propHands.RpArmOf(me, one) is { } its && SegmentTo(seenAt, its.WristWorld, its.WristWorld + its.FingersWorld * (.16f * its.WorldScale)) < .05f * its.WorldScale) leanOnHand = one;
                if(places[side / 2 * side + side / 2] is { } m) surfaceLook.Saw(camera, m);
                // (nothing moved since that spot was found: it, not another one just like it)
                if(sliding == null && !grabbing.HandDown(0) && !grabbing.HandDown(1) && leanSeen.Spot is { } still && LeanAlike(places, leanSeen.From, camera)) { leanSeen.Patch = seen.Patch; return still; }
                var spot = LeanFrom(places, side, camera, LeanBehind(me, camera, camera + way * 3));
                places.CopyTo(leanSeen.From, 0);
                (leanSeen.Patch, leanSeen.Spot) = (seen.Patch, spot);
                if(spot != null) return spot;
            }
        }
        return LeanCollides(camera, way);
    }
    private readonly Vector3?[] leanPlaces = new Vector3?[DepthProbe.Side * DepthProbe.Side];   // (a look's places, while it's gone through)
    private static LeanSpot? LeanCollides(Vector3 camera, Vector3 way) => BGCollisionModule.RaycastMaterialFilter(camera, way, out var hit, 30f) ? new LeanSpot(hit.Point, PropGhost.RpNormal(hit, way), Array.Empty<Vector3>(), Array.Empty<Vector3>()) : null;

    /// <summary>What the preview's being worked out for: one hand a frame, then the better of the two's shown.</summary>
    private sealed class LeanAsk {
        public LeanSpot? From, To;                               // (the spot as seen; with how near you can go to it)
        public LeanSpot? For;                                    // (being worked out for: null none)
        public int Next, Side;                                   // (whose turn it is; whose is best yet)
        public LeanHand? Best;
        public long Began;
        public int Frame;                                        // (last asked for: looked away since, it's begun anew)
        public (Vector3 At, Quaternion Turn, int May) Stood;     // (you, as it began: where, and which hands were free to)
        public bool Stands((Vector3 At, Quaternion Turn, int May) now) => now.May == Stood.May && Vector3.Distance(now.At, Stood.At) < .005f && MathF.Abs(Quaternion.Dot(now.Turn, Stood.Turn)) > .99999f;
    }

    /// <summary>(The grab key held, nobody under the mouse) your hand there, as it'd be - the preview a body's grabbed with; clicked, it goes.</summary>
    internal void LeanHover(Vector2 mouse) {
        if(!config.GrabObjects || mouseOwner.Dragging != null || leans.Self is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out _) || !propPack.Ready()) return;
        props.SceneNow();
        RequestSkin(me.Address, ghostHand: true);
        var now = Environment.TickCount64;
        var under = LeanUnder(me.Address, mouse, rootAt, null);
        // (your own hand, lying there: that one's button takes hold of it as it lies, whatever's seen under it)
        leanOnHandAt = leanOnHand >= 0 ? now : 0;
        if(leanOnHand is >= 0 and var lying && grabbing.HandClicked(lying) && leans.At(me.Address, lying) is { Going: false, Bar: 0 } its) {
            if(!mouseOwner.TryTakeByHand(new(MouseOwner.Kind.Lean, me.Address, lying), lying)) return;
            handPreview.RememberHand(lying);
            LeanGlideFrom(its.At);
            return;
        }
        // (nothing pressed: that hand lit, no other one shown on top of it)
        if(leanOnHand >= 0 && !grabbing.HandDown(0) && !grabbing.HandDown(1)) { leanWish = null; return; }
        if(under is not { } spot || Vector3.Distance(spot.At, rootAt) > 6 || leanView.LeanOnSomeone(me.Address, spot.Seen) || !propHands.RpTrack(me.Address)) return;
        leanView.LeanLookWide(me.Address, spot.At);
        // (the same look, the same spot: how near you can go is known a moment later)
        var keep = standing.Keep(me.Address, spot.At);
        var ask = leanAsk;
        if(ask.From is { } known && ReferenceEquals(known, spot) && MathF.Abs(ask.To!.Keep - keep) < .05f) spot = ask.To;
        else { var with = spot with { Keep = keep, Seen = spot.Seen }; (ask.From, ask.To) = (spot, with); spot = with; }
        // (held on: tried again and again till it gets there - you may be walking up to it)
        var clicked = grabbing.HandClicked(1) && !grabbing.HandClicked(0) ? 1 : grabbing.HandClicked(0) ? 0 : leanTries >= 0 && grabbing.HandDown(leanTries) ? leanTries : -1;
        leanTries = clicked;
        if(clicked >= 0) {
            if(!leanAgain.May(me.Address, clicked) || propHands.RpArmOf(me.Address, clicked) is not { } arm || !grabbing.HandClicked(clicked) && now - leanTriedAt < 60) { if(leanWish is { } shown) leanWish = shown with { At = now }; return; }
            leanTriedAt = now;
            ask.For = null;
            if(leans.At(me.Address, clicked) is not { Going: false } lean) lean = new LeanHand();
            spot = LeanNext(me.Address, clicked, spot);
            lean.ResetTurn();
            if(!plans.LeanPut(me.Address, clicked, arm, lean, spot, out var goes)) {
                if(goes is { } short_) leanWish = new LeanWish(spot, short_, clicked, true, now, now);
                if(grabbing.HandClicked(clicked)) Log.Trace("hands", $"no {new OurText(SideName[clicked])} hand on what's there: {(goes is { } far ? $"{far.Short:0.00} m short" : "its form or grip isn't known yet")}, {Vector3.Distance(spot.At, rootAt):0.00} m off, body measured {standing.Known(me.Address)}, free {standing.Free(me.Address)}");
                return;
            }
            Log.Trace("hands", $"{new OurText(SideName[clicked])} hand on what's there, {Vector3.Distance(spot.At, rootAt):0.00} m off{(spot.Thick > 0 ? $", a bar {spot.Thick * 200:0.0} cm thick" : "")}");
            if(!mouseOwner.TryTakeByHand(new(MouseOwner.Kind.Lean, me.Address, clicked), clicked)) return;
            leanAgain.LeanLeaves(clicked);
            standing.FromCrouch();
            leans.Rest(me.Address, clicked, lean);
            handPreview.RememberHand(clicked);
            LeanGlideFrom(spot.Seen);
            return;
        }
        LeanChoose(me.Address, spot, rootAt, rootTurn, CameraPosition(out var eye) ? eye : rootAt, now);
    }

    /// <summary>Which hand of yours the preview is, and how it lies there.</summary>
    private void LeanChoose(nint me, LeanSpot spot, Vector3 rootAt, Quaternion rootTurn, Vector3 eye, long now) {
        var ask = leanAsk;
        if(renderFrame - ask.Frame > 3) ask.For = null;
        ask.Frame = renderFrame;
        // (worked out again as what's there changes, twenty times a second at most. All of it as it was: now and then only - you breathe, your skin gets known)
        if(ask.For == null || now - ask.Began > 500) {
            var stood = (rootAt, rootTurn, (leanAgain.May(me, 0) ? 1 : 0) | (leanAgain.May(me, 1) ? 2 : 0));
            if(leanWish is { } had && now - had.Planned < (LeanSame(had.Spot, spot, eye) && ask.Stands(stood) ? 500 : 50)) { leanWish = had with { At = now }; return; }
            (ask.For, ask.Next, ask.Side, ask.Best, ask.Began, ask.Stood) = (spot, 0, -1, null, now, stood);
        }
        while(ask.Next < 2) {
            var one = ask.Next++;
            if(!leanAgain.May(me, one) || propHands.RpArmOf(me, one) is not { } arm || plans.LeanPlan(me, one, arm, LeanNext(me, one, ask.For), 0) is not { } plan) continue;
            // (the one that gets there, the easier; the one it was, unless the other's a good deal better)
            plan.AddCost((leanWish is { } last && last.Side == one ? -8 : 0) + (plan.Short > LeanPlans.LeanSlack ? 200 : 0) + (handBusy(one) ? 60 : 0));   // (one that's on somebody: only if the other can't)
            if(ask.Best == null || plan.Cost < ask.Best.Cost) (ask.Best, ask.Side) = (plan, one);
            // (the other hand's the next frame: both in one were a good part of it)
            if(ask.Next < 2) { if(leanWish is { } shown) leanWish = shown with { At = now }; return; }
        }
        leanWish = ask.Best is { } best ? new LeanWish(ask.For, best, ask.Side, best.Short > LeanPlans.LeanSlack, now, now) : null;
        (ask.For, ask.Best) = (null, null);
    }

    /// <summary>Is it something else that's under the mouse, not that skin next to it? By what's seen there: a look's some frames old, so it's asked for the
    /// place the mouse is at now, not for where it was then. Not known: the body stays.</summary>
    internal bool LeanInstead(Vector2 mouse, in Target target, int vertex) {
        var actor = target.Actor;
        if(!config.GrabObjects || !config.UseHands || surfaceLook.Rests || !ghosts.PictureOn || !ghosts.PreviewsOn || mouseOwner.Dragging != null || leans.Self is not { } me || !Root(me.Address, out var rootAt, out _, out _)) return false;
        LeanUnder(me.Address, mouse, rootAt, null);                    // (looked at, for the next frames)
        var now = Environment.TickCount64;
        if(leanSeen.Patch is not { } seen || overlay.Seen is not { } last || !ReferenceEquals(last.Patch, seen) || now - last.At > 300 || leanSeen.Spot == null || !MouseRay(mouse, out var camera, out var way)) return false;
        var resting = actor == me.Address ? leans.ArmsOf(actor) : 0;
        if(resting != 0 && leanOnHand >= 0 && LeanSeenAt(seen, camera, way) != null) return true;
        // (it was something else till now: on that body, or not on any)
        var still = now - leanOver.At < 150 && leanOver.Actor == actor;
        if(!still) leanBesideAt = 0;
        var was = still ? leanOver.Off : leanWish is { } shown && now - shown.At < 150;
        var skinAt = vertex >= 0 && skinPicker.SkinTarget(actor, vertex, out var skin) ? (At: skin.Centre, On: skin.Screen, Near: .05f) : (At: target.Centre, On: target.Screen, Near: .12f);
        var beside = Vector2.Distance(mouse, skinAt.On);
        var there = LeanSeenAt(seen, camera, way);
        var flesh = false;
        if(there is { } at) foreach(var (a, b, thick) in leanView.LeanSkinOf(actor)) if(SegmentTo(at, a, b) < thick + .012f && !(resting != 0 && LeanArmHas(actor, resting, at))) { flesh = true; break; }
        // (in front of them: only what's there to bump into - not a sword on their back, a bag, a strand of hair)
        var before = there is { } front && !flesh && Vector3.Distance(camera, skinAt.At) - Vector3.Distance(camera, front) > (was ? .02f : .04f) &&
            BGCollisionModule.RaycastMaterialFilter(camera, way, out var hit, 30f) && MathF.Abs(Vector3.Distance(camera, hit.Point) - Vector3.Distance(camera, front)) < .12f;
        var off = LeanTakes(was, there != null, flesh || there is { } spot && Vector3.Distance(skinAt.At, spot) < skinAt.Near, before, beside,
            Vector3.Cross(skinAt.At - camera, way).Length(), pickUnderCursor * uiScale(), Math.Clamp(config.PickDistance, 2f, 200f) * uiScale(), ref leanBesideAt, now);
        if(off && there is { } on && leanView.LeanOnSomeone(me.Address, on)) off = false;
        leanOver = (actor, off, now);
        return off;
    }
    private (nint Actor, bool Off, long At) leanOver;            // (the mouse by someone's body: is it on something else?)

    private long leanBesideAt;                                   // (since when it's been next to them)

    internal sealed record LeanWish(LeanSpot Spot, LeanHand Plan, int Side, bool Far, long At, long Planned);
    private LeanWish? leanWish;
    internal LeanWish? Wish => Volatile.Read(ref leanWish);

    internal void Slide(nint me, int leanSide) {
        if(leans.At(me, leanSide) is not { Going: false } held) mouseOwner.End(MouseOwner.Kind.Lean);
        else if(propHands.RpArmOf(me, leanSide) is { } arm && Root(me, out var rootAt, out _, out _)) {
            // (the crouch key held, the wheel's how far you're bent)
            var wheel = phoneMouse.CrouchHasWheel ? 0 : ImGui.GetIO().MouseWheel;
            held.TurnWheel(wheel, leanSide);
            leanTurned |= wheel != 0;
            var now = Environment.TickCount64;
            var mouse = ImGui.GetMousePos();
            if(Vector2.DistanceSquared(mouse, leanMouse) > .2f) { LeanDrag(mouse - leanMouse, held); (leanMouse, leanMoved) = (mouse, now); }
            if((leanTurned || now - leanMoved < 250) && GameGui.WorldToScreen(leanAt, out var on)) {
                var before = leanSeen.Patch;
                var spot = LeanUnder(me, on, rootAt, held);
                if(spot != null) { leanView.LeanLookWide(me, spot.At);
                    var again = held.TrackKeep(spot.At);
                    spot = LeanNext(me, leanSide, spot with { Keep = again ? standing.Keep(me, spot.At) : MathF.Max(.10f, held.Keep + Vector3.Dot(spot.At - held.Stands, held.Way)), Seen = spot.Seen });
                }
                // (a new look at it, or turned: put there - if it's got to and nobody's there)
                if(spot != null && (leanTurned || !ReferenceEquals(before, leanSeen.Patch) && now - leanPutAt >= 30) && (leanTurned || Vector3.Distance(spot.At, held.At) > .004f || Vector3.Dot(spot.Out, held.Out) < .995f || spot.Thick > 0 != held.Thick > 0) && !leanView.LeanOnSomeone(me, spot.Seen)) { leanPutAt = now; leanTurned = false; plans.LeanPut(me, leanSide, arm, held, spot); }
            }
        }
    }
}
