using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ape.Posing;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.BallGame;
using static GrabbySlappy.Tumbling;

namespace GrabbySlappy;

// Thrown where you point. The arm goes back and stays there while you aim; a ring's drawn where it first hits something -
// worked out just as it'll fly, so that's where it lands. Straight at it, as hard as an arm throws. A click, and it goes; Shift with it, and the
// next one's in your hand. How it flies and falls: Tumble.cs. Glass that breaks: RpBreaking.cs. The arm itself: RpWindUp.cs.
internal sealed partial class Throwing(Settings config, Props props, PropHands propHands, PropDoings propDoings, PropWaits propWaits,
    PropSharing propSharing, PropMessages propMessages, PropFaces propFaces, PlacedProps placedProps, PropGhost propGhost,
    MouseOwner mouseOwner, Sounds soundPlayer, Tumbling tumbling, BallGame ballGame, BallKeys ballKeys, Wrecks wrecks, PropPack propPack,
    PropEffects propEffects, Companions companions, IPropConsent consent, Consents.Participants participants, TumbleMap map) {
    private const float ThrowFar = 18;
    private long rpAimsAt_; private double rpAimsSince, rpAimsFrom; private (float Out, float Up) rpAimWay; private int rpAimSaid;
    /// <summary>One that's leaving a hand: whose arm, how far it's on.</summary>
    private sealed class RpSwing { public long Id; public nint Who; public int Side; public float Since; public Vector3 To; public float Arc; public bool Mine, Let, Again; public nint At; public RpGoal Goal; public Vector3 AtSpot; public (Vector3 Was, Vector3 Speed, bool Seen) AtGoes; public Prop P = null!; public string Type = string.Empty, Dyes = string.Empty; public float Fill; }
    private readonly List<RpSwing> rpSwings = new();

    // (a six held, the other hand free: a bottle out of it's what's thrown, and the next one's had right after. Of: the six; One: that's on its way out of it)
    private (long Of, long One) rpSix;
    internal bool FromSix(long id) => rpSix.One == id;
    /// <summary>One out of that six, to be thrown. False: none to be had, or no hand for it.</summary>
    private bool RpSixNext(RpItem six) {
        if(six.P is not { Rig.Kind: "crate", Count: > 0, Side: { } with } || SelfActor() is not { } me || !propDoings.FreeHand(me.Address, 1 - RpSide(with))) return false;
        rpSix = propDoings.RpTakeFrom(six, 1 - RpSide(with)) && propWaits.Together is { } next ? (six.P.Id, next) : default;
        return true;
    }
    /// <summary>It's out, and in the hand: aimed with.</summary>
    private void RpSixOn() {
        if(rpSix.One == 0) { if(rpAimsAt_ == 0 && rpSwings.Count == 0) rpSix = default; return; }
        if(!props.Find(rpSix.One, out var one) || one.Going) { rpSix = default; return; }
        if(propWaits.Together == rpSix.One || one.P.Busy || one.P.Pack != null || one.P.Side == null) return;
        rpSix.One = 0;
        RpAimThrow(one);
    }
    /// <summary>Never mind: the right button - not on the bubble, that has it for itself - or Esc.</summary>
    private static bool RpAimOff(bool bubbleInput) => ImGui.IsMouseClicked(ImGuiMouseButton.Right) && !bubbleInput || ImGui.IsKeyPressed(ImGuiKey.Escape);

    private bool RpAiming => rpAimsAt_ != 0;

    /// <summary>(Its button) aim it - or never mind.</summary>
    internal void RpAimThrow(RpItem held) {
        if(rpAimsAt_ == held.P.Id || rpSix.Of == held.P.Id && (rpSix.One != 0 || rpAimsAt_ != 0) || rpSix.One == held.P.Id && rpSix.One != 0) { rpAimsAt_ = 0; rpSix = default; return; }
        if(held.P.Busy && !PropScene.Plays(held.P)) { propDoings.Say("Finish this first."); return; }
        if(RpSixNext(held)) { rpAimsAt_ = 0; return; }
        if(!tumbling.RpTumbles(held.P) || held.P.Side == null || held.P.Mouth) { propDoings.Say("Not that one."); return; }
        (rpAimsAt_, rpAimsSince) = (held.P.Id, RpClock); propDoings.Say(string.Empty);
        // (bounced, tossed up till now: caught first. On a finger: into the hand first)
        rpAimsFrom = 0;
        if(PropScene.Plays(held.P) && props.Scene is { } scene) { if(held.P.Busy) { scene.Stop(held.P.Owner, held.P.Id); rpAimsFrom = RpClock + .1; } if(held.P is { Rig.Kind: "ball", Pose: 2 }) { scene.SetPose(held.P.Owner, held.P.Id, 1); rpAimsFrom = RpClock + .5; } }
        if(placedProps.Placing(held.P.Id)) { placedProps.StopPlacing(); propGhost.Drop(); }
    }

    /// <summary>What's under the mouse, a wall too. Nothing there: far out that way.</summary>
    private unsafe (Vector3 At, Vector3 Normal, bool There) RpUnder(Vector2 mouse) {
        if(!GameGui.ScreenToWorld(mouse, out var seen, 60f) || !CameraPosition(out var camera)) return default;
        var way = SafeNormal(seen - camera, Vector3.UnitZ);
        return map.Hits(camera, way, 60) is { } hit ? (hit.At, hit.Normal, true) : (camera + way * 30, Vector3.UnitY, false);
    }

    /// <summary>(Drawing) aiming: where it comes down. A click: off it goes. False: not aiming.</summary>
    internal bool RpThrowAims(bool bubbleInput, TipsyScreen tipsyScreen) {
        if(rpSix.One != 0) { if(RpAimOff(bubbleInput)) rpSix = default; return true; }
        if(rpAimsAt_ == 0) return false;
        if(props.Find(rpAimsAt_, out var plays_) && PropScene.Plays(plays_.P) && plays_.P is { Busy: true, Side: not null }) { if(RpAimOff(bubbleInput)) rpAimsAt_ = 0; return true; }
        if(props.Scene is not { } scene || SelfActor() is not { } me || !props.Find(rpAimsAt_, out var item) || item.Going || item.P is not { Side: { } hand, Busy: false, Mouth: false } p || !tumbling.RpTumbles(p) || RpShape(p) is not { } shape
           || PassedOut.Me || RpAimOff(bubbleInput) || !Root(me.Address, out var at, out var turn, out _) || rpSwings.Any(s => s.Mine && !s.Let)) { if(!rpSwings.Any(s => s.Mine)) rpAimsAt_ = 0; return rpAimsAt_ != 0; }
        tumbling.RpMayBreak(p.Id);                                        // (its pieces fetched, in case)
        if(ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup)) return true;
        ImGui.SetNextFrameWantCaptureMouse(true);
        mouseOwner.BlockGrab();
        var io = ImGui.GetIO();
        var draw = ImGui.GetForegroundDrawList();
        var mouse = tipsyScreen.Mouse(io.MousePos);
        var under = RpUnder(mouse);
        // (something of the props standing there: that, not what's behind it)
        RpItem? on = null; var near = 26f * UiScale;
        foreach(var other in props.All) if(other.P is { Placed: true, Busy: false } && other != item && RpShape(other.P) is { } s && GameGui.WorldToScreen(RpMiddle(other.P, s, other.P.Grip), out var dot) && Vector2.Distance(dot, mouse) is var gap && gap < near) (near, on) = (gap, other);
        // (somebody under the mouse, nearer than what's behind them: at them, just there)
        var them = on == null && CameraPosition(out var eye) ? RpPersonUnder(me.Address, eye, SafeNormal(under.At - eye, Vector3.UnitZ), Vector3.Distance(eye, under.At)) : default;
        var plays = PropScene.Plays(p); var goal = plays ? RpGoalUnder(p, mouse, them.Hit) : default;
        var to = goal.What != RpAt.Spot ? goal.At : on != null ? RpMiddle(on.P, RpShape(on.P)!, on.P.Grip) : them.Hit != 0 ? them.At : under.At + under.Normal * MathF.Min(shape.Far * .5f, .07f);
        var mark = ballGame.RpMarkOf(goal, at); if(goal.What is RpAt.Hoop or RpAt.Board) to = mark.At;
        // (further than an arm throws: as far as that, that way)
        var flat = new Vector3(to.X - at.X, 0, to.Z - at.Z); var far = flat.Length();
        if(far > ThrowFar || !under.There && on == null && them.Hit == 0 && goal.What == RpAt.Spot) {
            (them, goal) = (default, default);
            var end = at + SafeNormal(flat, Vector3.Transform(Vector3.UnitZ, turn)) * MathF.Min(far, ThrowFar);
            to = map.Hits(new Vector3(end.X, MathF.Max(at.Y + 2.5f, to.Y + .3f), end.Z), -Vector3.UnitY, 30) is { } ground ? ground.At + Vector3.UnitY * .05f : end with { Y = MathF.Min(to.Y, at.Y + 4) };
        }
        var whom = goal.What == RpAt.Spot ? them.Hit : 0;
        var outward = RpSide(hand) == 0 ? 1f : -1f; var from = RpLetsGoAt(me.Address, item);
        var speed = plays ? RpPlaySpeed(p, goal, from, to, 0) : RpThrowSpeed(from, to, 0);
        // (to a hoop, a board, a friend: no further than there)
        var takes = goal.What == RpAt.Spot ? 99 : new Vector2(to.X - from.X, to.Z - from.Z).Length() / MathF.Max(new Vector2(speed.X, speed.Z).Length(), .1f);
        (rpAimWay.Out, rpAimWay.Up) = RpAimAngles(me.Address, speed, outward, turn);
        var fits = far > .6f && MathF.Abs(rpAimWay.Out) < (rpAimWay.Out > 0 ? 1.95f : 1.35f);
        // where it first hits something: just as it'll fly, a stretch at a time
        Vector3 was = from, lands = to, normal = Vector3.UnitY; var hit = false;
        for(var i = 1; i < 60 && !hit; i++) {
            var time = MathF.Min(i * .04f, takes); var spot = plays ? RpFreeAt(from, speed, time) : RpThrownAt(from, speed, time); var go = spot - was; var length = go.Length();
            if(length > 1e-4f && whom != 0 && RpOnParts(them.Parts!, was, go / length, length) is { } skin && !(map.Hits(was, go / length, length + .02f) is { } first && Vector3.Distance(was, first.At) < Vector3.Distance(was, skin.At))) { (spot, lands, normal, hit) = (skin.At, skin.At, skin.Normal, true); }
            else if(length > 1e-4f && map.Hits(was, go / length, length + .02f) is { } stop) { (spot, lands, normal, hit) = (stop.At, stop.At, stop.Normal, true); }
            if(!hit && time >= takes) (lands, normal, hit) = (to, goal.What == RpAt.Hoop ? Vector3.UnitY : SafeNormal(from - to, Vector3.UnitY), true);
            was = spot;
            if(spot.Y < at.Y - 25) break;
        }
        if(!hit) (lands, fits) = (was, false);
        if(goal.What == RpAt.Hoop) RpShotMark(draw, goal.At, to, mark.Side, mark.Most, fits);
        else if(goal.What == RpAt.Board && fits) { if(GameGui.WorldToScreen(to, out var dot)) { draw.AddCircle(dot, 7 * UiScale, 0x90000000u, 20, 4.4f * UiScale); draw.AddCircle(dot, 7 * UiScale, 0xFF66CCFFu, 20, 2.2f * UiScale); draw.AddCircleFilled(dot, 2 * UiScale, 0xFF66CCFFu); } } else RpLandMark(draw, lands, normal, fits, tumbling.RpBreaksAt(item) > 0, shape.Far);
        var why = fits ? null : far <= .6f ? "Too close." : !hit ? "Nothing there to hit." : "That's behind you.";
        if(plays) {
            var title = goal.What == RpAt.Spot && them.Hit != 0 ? $"{RpName(p.Type)} at {propSharing.RpFirstName(them.Hit)}" : RpName(p.Type);
            if(ballKeys.Draw(p.Rig.Kind == "dart", goal.What == RpAt.Hoop, title, why, UiScale)) return true;
        } else PluginTip.Show(whom != 0 ? $"{RpName(p.Type)} at {propSharing.RpFirstName(whom)}" : RpName(p.Type), why, ("Throw", "LMB"), ("Throw, take another", "Shift + LMB"), ("Never mind", "RMB"));
        propFaces.Heads.LookAt(me.Address, lands, .2f);
        if(fits && RpClock - rpAimsSince > .15 && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) RpThrowTo(item, to, 0, plays ? p.Rig.Kind == "dart" : io.KeyShift, whom, goal);
        return true;
    }

    /// <summary>A ring on whatever's there, flat on it; glass: cracks in it.</summary>
    private static void RpLandMark(ImDrawListPtr draw, Vector3 at, Vector3 up, bool fits, bool breaks, float big) {
        Vector3 u = SafeNormal(Vector3.Cross(up, MathF.Abs(up.Y) < .9f ? Vector3.UnitY : Vector3.UnitX), Vector3.UnitX), w = Vector3.Cross(up, u); var o = at + up * .012f; var r = Math.Clamp(big * 1.15f, .10f, .24f);
        uint ink = fits ? 0xFF66CCFFu : 0xFF6A6AFFu, dark = 0x90000000u;
        for(var ring = 0; ring < 2; ring++) {
            var wide = r * (ring == 0 ? 1 : .30f); Vector2 last = default; var had = false;
            for(var i = 0; i <= 32; i++) { var (s, c) = MathF.SinCos(i * MathF.Tau / 32); if(!GameGui.WorldToScreen(o + (u * c + w * s) * wide, out var dot)) { had = false; continue; } if(had) { draw.AddLine(last, dot, dark, 4.5f * UiScale); draw.AddLine(last, dot, ink, 2.2f * UiScale); } (last, had) = (dot, true); }
        }
        if(!breaks || !fits) return;
        for(var i = 0; i < 6; i++) {
            var a = i * 1.047f + .35f; Vector3 On(float far, float off) { var (s, c) = MathF.SinCos(a + off); return o + (u * c + w * s) * (r * far); }
            if(GameGui.WorldToScreen(On(.38f, 0), out var p0) && GameGui.WorldToScreen(On(.66f, i % 2 == 0 ? .16f : -.16f), out var p1) && GameGui.WorldToScreen(On(.95f, 0), out var p2)) { draw.AddLine(p0, p1, ink, 1.6f * UiScale); draw.AddLine(p1, p2, ink, 1.6f * UiScale); }
        }
    }

    /// <summary>Which way that is for an arm: out to its own side from straight ahead, up.</summary>
    private static (float Out, float Up) RpAimAngles(nint who, Vector3 speed, float outward, Quaternion turn) {
        var d = Vector3.Transform(speed, Quaternion.Conjugate(turn));
        return (MathF.Atan2(d.X * outward, d.Z), MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()));
    }

    /// <summary>Where it'll leave that hand, thrown as it's aimed now.</summary>
    private Vector3 RpLetsGoAt(nint who, RpItem item) {
        var p = item.P;
        if(p.Side is not { } hand || propHands.RpArmOf(who, RpSide(hand)) is not { } arm || arm.Length < .01f || arm.FrameWorld == default) return item.Shown ? item.DrawnAt : p.Grip.At;
        var outward = RpSide(hand) == 0 ? 1f : -1f; var out_ = PropScene.ThrownArm(p, PropScene.SwingLets);
        return arm.ShoulderWorld + Vector3.Transform(PlacedHands.OwnSide(out_.Wrist() * (arm.Length * arm.WorldScale) + (out_.Fingers * .085f + out_.Palm * .03f) * arm.WorldScale, outward), arm.FrameWorld);
    }

    private void RpThrowTo(RpItem item, Vector3 to, float arc, bool again, nint at = 0, RpGoal goal = default) {
        if(SelfActor() is not { } me || item.P.Side is not { } hand || rpSwings.Any(s => s.Mine && !s.Let)) return;
        rpSwings.Add(new RpSwing { Id = item.P.Id, Who = me.Address, Side = RpSide(hand), Since = 0, To = to, Arc = arc, Mine = true, Again = again, At = at, Goal = goal, AtSpot = at != 0 && Root(at, out var stand, out _, out _) ? to - stand : default, P = item.P, Type = item.P.Type, Dyes = item.Dyes, Fill = item.P.Fill });
        if(!again) rpAimsAt_ = 0;
        propMessages.Changed(item.P.Id);
    }

    /// <summary>Arms going back to throw, and throwing: yours, and pairs' as they've said.</summary>
    private void RpWinds(PropScene scene, float dt) {
        RpSixOn();
        if(!RpAiming && rpSwings.Count == 0 && !RpWinding()) return;
        // yours, back while it's aimed
        foreach(var item in props.All) {
            var p = item.P; var swings = RpSwinging(p.Id);
            if(item.From.Length > 0) {
                var tells = propMessages.Tells(p.Id);
                if(!tells.Winds && p.Wind <= 0 || p.Wind <= 0 && !RpArmUp((nint)p.Owner, p)) continue;
                // (theirs: back as long as they aim. Off as soon as they've let it go over there)
                var way = tells.Aims; scene.Wind(p.Id, Math.Clamp(p.Wind + (tells.Winds ? dt : -dt) / PropScene.WindTakes, 0, 1), way.X, way.Y);
                if(p.Wind > 0 && Root((nint)p.Owner, out var at, out var turn, out _)) { var o = p.Side is { } on_ && RpSide(on_) == 0 ? 1f : -1f; propFaces.Heads.LookAt((nint)p.Owner, at + Vector3.UnitY * 1.35f + Vector3.Transform(new Vector3(MathF.Sin(p.AimOut) * o, MathF.Sin(p.AimUp) - .15f, MathF.Cos(p.AimOut)), turn) * 3, .2f); }
                if(tells.Swings && p.Wind > 0 && !swings && p.Side is { } theirs) rpSwings.Add(new RpSwing { Id = p.Id, Who = (nint)p.Owner, Side = RpSide(theirs), P = p });
            } else if(p.Id == rpAimsAt_ || swings || p.Wind > 0) {
                var on = p.Id == rpAimsAt_ || swings; if(p.Wind <= 0 && (!RpArmUp((nint)p.Owner, p) || RpClock < rpAimsFrom)) continue; var k = 1 - MathF.Exp(-dt * 9);
                scene.Wind(p.Id, Math.Clamp(p.Wind + (on ? dt : -dt) / PropScene.WindTakes, on ? .01f : 0, 1), p.Wind <= 0 ? rpAimWay.Out : p.AimOut + (rpAimWay.Out - p.AimOut) * k, p.Wind <= 0 ? rpAimWay.Up : p.AimUp + (rpAimWay.Up - p.AimUp) * k);
                // (which way, as pairs are told: only as it's turned a good bit)
                var say = (int)MathF.Round(p.AimOut * 4); if(say != rpAimSaid) { rpAimSaid = say; propMessages.Changed(item.P.Id); }
            }
        }
        for(var i = rpSwings.Count - 1; i >= 0; i--) {
            var s = rpSwings[i]; var there = props.Find(s.Id, out var item);
            // (put away, taken from them, in the lips: never mind)
            if(!s.Let && (!there || item!.P.Side == null || item.P.Busy || item.P.Mouth)) { if(!s.Mine && there && item!.P.Placed) { s.Let = true; s.Since = MathF.Max(s.Since, PropScene.SwingLets); } else { rpSwings.RemoveAt(i); continue; } }
            // (the arm's all the way back first)
            if(!s.Let && s.Since <= 0 && item!.P.Wind < .97f) { if(s.Mine) continue; }
            s.Since += dt;
            if(s.At != 0 && !s.Let) RpFollowThem(s, dt);
            if(!s.Let) {
                scene.Swing(s.Id, s.Since);
                if(s.Since >= PropScene.SwingLets) {
                    s.Let = true;
                    if(item!.P.Rig.Kind == "dart") soundPlayer.Play("rp_dart_throw", item.DrawnAt != default ? item.DrawnAt : item.P.Grip.At, .18f, far: 7, source: s.Who);
                    if(s.Mine) {
                        // (from its middle, as it flies: a bag hangs well under the hand)
                        var grip = item!.Shown && item.DrawnAt != default ? new SlappyProps.Pose(item.DrawnAt, item.DrawnTurn) : item.P.Grip;
                        var from = RpShape(item.P) is { } shape ? RpMiddle(item.P, shape, grip) : grip.At; var goes = s.At != 0 ? s.AtGoes.Speed : Vector3.Zero;
                        // (walking: where they'll be by then)
                        var to = s.To + goes * (RpThrowTime(from, s.To, s.Arc) * (item.P.Rig.Kind == "ball" ? RpBallSlower : 1)); var spin = Vector3.Zero;
                        var speed = PropScene.Plays(item.P) ? ballGame.RpHowFast(item, from, to, s.Goal, s.Arc, out spin) : RpThrowSpeed(from, to, s.Arc); if(!PropScene.Plays(item.P)) spin = RpThrowSpin(item.P, speed);
                        if(LoggingOn) Log.Trace("props", $"aimed at {to:0.00}, arc {s.Arc:0.0}, from {from:0.00}, {new OurText(s.At != 0 ? "somebody" : s.Goal.What.ToString())}, {Vector3.Distance(from, to):0.0} m");
                        if(!tumbling.RpLetFly(item, speed, spin, s.At, s.At != 0 ? RpBodyParts(s.At, goes) : null, true)) { scene.Wind(s.Id, 0); rpSwings.RemoveAt(i); continue; }
                    }
                }
            }
            if(s.Since < PropScene.SwingDone + (s.Again ? .10f : 0)) continue;
            rpSwings.RemoveAt(i);
            // (out of the six in the other hand: the next one)
            if(s.Mine && props.Has(s.Who, 1 - s.Side) is { P: { Rig.Kind: "crate", Count: > 0 } } six && six.P.Rig.Gives == PropScene.LikeOf(s.Type) && props.Has(s.Who, s.Side) == null && RpSixNext(six)) { rpAimsAt_ = 0; continue; }
            // (another of the same, still aiming)
            if(!s.Again) continue;
            if(s.Type == "rp_dart") {
                if(SelfActor() is { } me) {
                    var dart = ballGame.RpDartNext(me.Address, s.Side, s.Dyes);
                    if(dart == null) rpAimsAt_ = 0;
                    else if(RpAiming) (rpAimsAt_, rpAimsSince) = (dart.P.Id, RpClock);
                }
                continue;
            }
            if(props.Has(s.Who, s.Side) == null && propDoings.Equip(s.Who, s.Side, s.Type, s.Fill) is { } next) { if(s.Dyes.Length > 0) { next.Dyes = s.Dyes; } (rpAimsAt_, rpAimsSince) = (next.P.Id, RpClock); } else rpAimsAt_ = 0;
        }
        if(rpAimsAt_ != 0 && !props.Has(rpAimsAt_) && rpSwings.Count == 0) rpAimsAt_ = 0;
    }

    /// <summary>It's really in the hand by now: from there, then.</summary>
    private bool RpArmUp(nint who, Prop p) => p.Side is { } hand && propHands.RpArmWeight(who, RpSide(hand)) >= .95f && propHands.RpArmGrip(who, RpSide(hand), RpArmType(p)) != null;

    /// <summary>End over end, the way it goes: a bottle more than a glass that's pushed.</summary>
    private static Vector3 RpThrowSpin(Prop p, Vector3 speed) {
        var ahead = SafeNormal(new Vector3(speed.X, 0, speed.Z), Vector3.UnitZ); var over = Vector3.Cross(Vector3.UnitY, ahead);
        var much = p.Rig.Kind == "drink" && !PropScene.Shut(p) && p.Fill > .02f ? 2.5f : 6 + speed.Length() * .55f;
        return over * (much * (.85f + .3f * Random.Shared.NextSingle())) + RpSomeSpin(.9f);
    }

    /// <summary>An arm still coming down, or a pair just starting to aim.</summary>
    private bool RpWinding() {
        foreach(var item in props.All) if(item.P.Wind > 0 || item.From.Length > 0 && propMessages.Tells(item.P.Id).Winds) return true;
        return false;
    }
    /// <summary>On its way out of a hand, not let go of yet.</summary>
    private bool RpSwinging(long id) { foreach(var s in rpSwings) if(s.Id == id && !s.Let) return true; return false; }

    internal RpFollowThrough? RpFollows(nint who, int side) {
        foreach(var s in rpSwings) if(s.Let && s.Who == who && s.Side == side) return new(PropScene.ThrownArm(s.P, MathF.Max(s.Since, PropScene.SwingLets)), s.Since);
        return null;
    }
}

internal sealed partial class Tumbling {
    private const float ThrowFast = 15.8f;                // (Tumble.cs lets nothing go faster than 16)
    private const float AirDrag = .08f;                         // (as Tumble.cs has it)

    internal static float RpThrowTime(Vector3 from, Vector3 to, float arc) {
        var d = to - from; var flat = new Vector2(d.X, d.Z).Length();
        // (straight at it, hard)
        var t = Math.Clamp(.10f + flat * .052f, .16f, 1.2f);
        t *= arc >= 0 ? 1 + arc * (.45f + 1.1f / (1 + flat * .22f)) : 1 + arc * .45f;
        for(var i = 0; i < 40 && RpThrowBy(d, t).Length() > ThrowFast && t < 2.4f; i++) t *= 1.05f;
        return t;
    }
    /// <summary>How fast it's to go to be there after so long: the air holds it back a little, as it will.</summary>
    private static Vector3 RpThrowBy(Vector3 d, float t) { var slow = (1 - MathF.Exp(-AirDrag * t)) / AirDrag; return new Vector3(d.X / slow, (d.Y + 9.81f * t / AirDrag) / slow - 9.81f / AirDrag, d.Z / slow); }
    internal static Vector3 RpThrowSpeed(Vector3 from, Vector3 to, float arc) { var v = RpThrowBy(to - from, RpThrowTime(from, to, arc)); var fast = v.Length(); return fast > ThrowFast * 1.02f ? v * (ThrowFast / fast) : v; }
    internal static Vector3 RpThrownAt(Vector3 from, Vector3 v, float t) { var slow = (1 - MathF.Exp(-AirDrag * t)) / AirDrag; return from + new Vector3(v.X * slow, (v.Y + 9.81f / AirDrag) * slow - 9.81f * t / AirDrag, v.Z * slow); }

    /// <summary>The same with nothing holding it back in the air: a ball, a dart.</summary>
    internal static Vector3 RpFreeThrow(Vector3 from, Vector3 to, float arc, float slower = 1) { var d = to - from; var t = RpThrowTime(from, to, arc) * slower; var v = d / t + Vector3.UnitY * (4.905f * t); var fast = v.Length(); return fast > ThrowFast * 1.02f ? v * (ThrowFast / fast) : v; }
    internal static Vector3 RpFreeAt(Vector3 from, Vector3 v, float t) => from + v * t - Vector3.UnitY * (4.905f * t * t);
}

internal sealed partial class PropHands {
    /// <summary>The empty hand after it: on the way it was going, and only then down.</summary>
    internal readonly record struct RpFollowThrough(ArmSample Arm, float Since);

    private void RpThrowPast(RpArm arm, nint who, int side, RpFollowThrough past) {
        if(!Root(who, out var rootAt, out var rootTurn, out var rootScale)) return;
        (arm.ShoulderWorld, arm.FrameWorld) = (rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn), Quaternion.Normalize(rootTurn * arm.Heading));
        arm.Throwing = past.Since < .40f;
        RpThrowHand(arm, null, past.Arm, 1, MathF.Max(rootScale.Y, .05f), side == 0 ? 1f : -1f);
    }

    // ---- the arm

    /// <summary>The arm that throws: from how it had it, back; then as the scene has it. What's in the hand stays in it as it was.</summary>
    private void RpThrowHand(RpArm arm, RpItem? item, ArmSample at, float share, float scale, float outward) {
        if(arm.ThrowsFrom is not { } from) {
            from = at;
            if(item != null && RpFrom(arm, item.P, RpCarries(item.P) && arm.Carry != null, outward, scale)) { from = arm.Over.Arm; arm.ThrowsIn = arm.Over.InHand; }
            else arm.ThrowsIn = item == null ? null : new SlappyProps.Pose(Vector3.Transform(arm.GripWorld - arm.WristWorld, Quaternion.Inverse(RpFrame(arm.FingersWorld, arm.PalmWorld))), Quaternion.Normalize(Quaternion.Inverse(RpFrame(arm.FingersWorld, arm.PalmWorld)) * item.P.Grip.Turn));
            arm.ThrowsFrom = from;
        }
        if(share < 1) at = SceneArm.Between(from, at, SmoothStep(share)).Eased(.70f, .26f);   // (a book, a bag: held so far round, half way over no wrist goes there)
        var (frame, own_) = (arm.FrameWorld, at.Wrist());
        (arm.Second, arm.Brought, arm.WasBusy, arm.WasAway, arm.NaturalPalm) = (false, false, false, 0, Vector3.Zero);
        arm.Off *= MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9);
        (arm.WristOwn, arm.Fingers, arm.Palm) = (PlacedHands.OwnSide(own_, outward), PlacedHands.OwnSide(at.Fingers, outward), PlacedHands.OwnSide(at.Palm, outward));
        var wrist = arm.ShoulderWorld + Vector3.Transform(arm.WristOwn, frame) * (arm.Length * scale) + arm.Off;
        (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (wrist, Vector3.Transform(arm.Fingers, frame), Vector3.Transform(arm.Palm, frame));
        arm.Carried = new PlacedPose(Vector3.Transform(PlacedHands.OwnSide(at.Upper, outward), arm.Heading), SignShoulder(own_.Y, own_.Z, outward, false), Vector3.Zero);
        arm.Placed.Arm.Reset();
        arm.Placed.Solved = false;
        if(item == null || arm.ThrowsIn is not { } own) { if(arm.Hold is { } let) arm.ShapeNow = RpShapeNow(arm, let, 0, 1); return; }
        var hand = RpFrame(arm.FingersWorld, arm.PalmWorld);
        item.P.Grip = new SlappyProps.Pose(wrist + Vector3.Transform(own.At, hand), Quaternion.Normalize(hand * own.Turn));
        arm.GripWorld = item.P.Grip.At;
        arm.HeldTurn = item.P.Grip.Turn;
        item.Idle = 1;
        if(arm.Hold is { } hold) arm.ShapeNow = RpShapeNow(arm, hold, 0, item.P.HoldOpen);
    }
}
