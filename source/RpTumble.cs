using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using SlappyProps;
using static GrabbySlappy.Tumbling;

namespace GrabbySlappy;

// A prop that lands upright keeps its longer viewing distance and its timer after we stop telling pairs how it flew.
internal sealed class PropFlights {
    private sealed class Flight {
        public bool Flew, Thrown;
        public double Lain, InBoard;
        public int LainFor;
    }

    private readonly Dictionary<long, Flight> flights = new();
    private Flight For(long id) => flights.TryGetValue(id, out var one) ? one : flights[id] = new();
    internal void Forget(long id) => flights.Remove(id);
    internal (bool Flew, bool Thrown) Status(long id) => flights.TryGetValue(id, out var one) ? (one.Flew, one.Thrown) : default;

    internal void SetOff(long id) => For(id).Flew = true;
    internal void Thrown(long id, double now) {
        var one = For(id);
        (one.Thrown, one.Lain) = (true, now);
    }

    internal void Landed(long id, bool adopted, double now) {
        var one = For(id);
        if(one.Thrown || adopted && one.Flew) (one.Thrown, one.Lain) = (true, now);
        one.Flew = true;
    }

    internal void HitBoard(long id, double now) => For(id).InBoard = now;

    internal bool UpdatePlacement(Prop p) {
        if(!flights.TryGetValue(p.Id, out var one)) return false;
        if(p.Placed) return one.Flew;
        one.Flew = false;
        if(one.Thrown && p.Side != null) (one.Thrown, one.InBoard) = (false, 0);
        return false;
    }

    internal (double Lain, double InBoard) UpdateRest(long id, int touched, bool active, double now) {
        var one = flights[id];
        if(active || touched != one.LainFor) (one.Lain, one.LainFor) = (now, touched);
        return (one.Lain, one.InBoard);
    }
}

// Props with weight, in the game: dropped, thrown, kicked, lifted with the mouse. What's where and how it falls is worked out in TumbleRun.cs,
// on the game's own collision (RagAround.cs). Whoever set it going has it (RpPlaced.cs) and says it once: how it went off and how it ends.
internal sealed partial class Tumbling(Settings config, Props props, PropOwners propOwners, PropMessages propMessages, PlacedProps placedProps,
    PropGhost propGhost, PropFaces propFaces, MouseOwner mouseOwner, Sounds soundPlayer, Wrecks wrecks, LeashYanks leashYanks,
    Pairs pairs, IPropConsent consent, TumbleMap map) {
    private sealed class RpFall { public int Word = -1, Heard = -1; public string Said = string.Empty; public double SaidTill; public bool Pending, Thrown; public Vector3 Foot; public string Broke = string.Empty, Hits = string.Empty, Via = string.Empty; }
    private readonly TumbleRun rpRun = new(map);
    private readonly Dictionary<long, RpFall> rpFalls = new();
    private readonly Vector3[] rpFeetWas = new Vector3[6]; private double rpFeetAt;
    private long rpLifted; private float rpLiftFar; private Vector3 rpLiftPlace;
    private double rpKnockAt; private bool rpRunReady;
    private readonly List<long> rpRunGone = new();

    internal long Lifted => rpLifted;

    internal static Tumble.Shape? RpShape(Prop p) => p.Rig.Kind == "hoop" ? BallShapes.Of("hoop", p.Size, p.Pose) : p.Type.Length > 3 ? TumbleShapes.Of(p.Type[3..], p.Size) : null;
    /// <summary>Falls, and can be thrown: not what's fixed to something or stands for good.</summary>
    internal bool RpTumbles(Prop p) => config.RpTumble && p.Rig.Kind is not ("hookah" or "hose" or "rope" or "hoop" or "dartboard" or "race" or "board" or "cards" or "pool" or "firework") && p.On == null && p.Pack == null && RpShape(p) != null;
    internal static Vector3 RpMiddle(Prop p, Tumble.Shape s, SlappyProps.Pose grip) => grip.At + Vector3.Transform(s.Middle - p.Rig.Anchor * p.Size, grip.Turn);
    internal static SlappyProps.Pose RpGripOf(Prop p, Tumble.Shape s, Vector3 middle, Quaternion turn) => new(middle - Vector3.Transform(s.Middle - p.Rig.Anchor * p.Size, turn), turn);
    private static bool RpMayMove(RpItem item, bool room) => item.From.Length == 0 || item.Key.Length > 0 && room;
    private bool RpRoomForOne() {
        var n = 0;
        foreach(var i in props.All) if(i.From.Length == 0 && !i.Going && !i.Test && ++n >= RpMost) return false;
        return true;
    }

    // ---------------------------------------------------------------- every frame

    /// <summary>(Nothing moves them from here on) yours that are on their way: where they'd have come to lie, else on the floor under them - not left
    /// in the air. A pair's go where they're said to be by themselves.</summary>
    internal void RpAllDown() {
        if(props.Scene is not { } scene || SelfActor() == null) return;
        foreach(var (id, t) in rpRun.Things) {
            if(!t.Moving || !props.Find(id, out var item) || item.From.Length > 0 || item.P is not { Placed: true, Smashed: false } p) continue;
            try {
                if(TumbleRun.EndOf(t) is { } end) scene.Lie(id, RpGripOf(p, t.B.S, end.At, end.Turn), end.At - Vector3.UnitY * TumbleWords.Under(t.B.S, end.Turn));
                else if(rpRun.Map.Hits(t.At + Vector3.UnitY * .1f, -Vector3.UnitY, 25) is { } floor) scene.Put(id, floor.At, RpYawOf(t.Turn));
                else props.Remove(id);   // (nothing under it: gone, as what falls out of the world is)
            } catch(Exception ex) { Log.Error(ex, "[props] one that was on its way isn't down"); }
        }
    }
    internal bool RpRunActive => !rpRun.Idle || rpRun.Things.Count > 0;
    internal bool RpMoving(long id) => rpRun.Things.TryGetValue(id, out var t) && t.Moving;
    internal void RpStopLift() => rpLifted = 0;
    internal void RpRunStops() {
        rpRun.Clear(); rpFalls.Clear(); rpRunGone.Clear(); rpRunBroke.Clear();
        RpStopLift();
    }

    internal void RpReadyRun() {
        if(rpRunReady) return;
        rpRunReady = true;
        TumbleRun.Warm();
    }

    internal bool RpTumbleStep(PropScene scene, nint me, Vector3 here, float dt) {
        var legs = RpFeet(me, here, dt);
        if(rpRun.Idle && rpLifted == 0 && !legs) return false;
        RpRunSet();
        rpRun.Step(dt);
        foreach(var (id, t) in rpRun.Things) {
            if(!props.Find(id, out var item)) { rpRunGone.Add(id); continue; }
            var p = item.P;
            if(p.Smashed) { if(t.Told) rpRunBroke.Add(id); continue; }
            // (come to stand after all: standing, as if it had been put there)
            if(!t.Moving && p.Lies is { } lies && RpUpright(p, lies)) { var foot = t.At - Vector3.UnitY * TumbleWords.Under(t.B.S, t.Turn); scene.Put(id, foot, RpYawOf(lies)); if(item.From.Length == 0) rpFalls.Remove(id); continue; }
            if(t.Lost) { if(item.From.Length == 0) props.Remove(id); else rpRunGone.Add(id); continue; }
            if(t.At == RpMiddle(p, t.B.S, p.Grip) && t.Turn == p.Grip.Turn) continue;
            if(t.Moving || p.Lies != null) scene.Lie(id, RpGripOf(p, t.B.S, t.At, t.Turn), rpFalls.TryGetValue(id, out var f) && !t.B.Held ? f.Foot : t.At - Vector3.UnitY * TumbleWords.Under(t.B.S, t.Turn));
        }
        foreach(var id in rpRunGone) RpTumbleGone(id);
        return true;
    }

    // (a ball may have gone through a hoop or been caught on this step)
    internal void RpFinishStep() {
        rpRunGone.Clear();
        foreach(var id in rpRunBroke) rpRun.Forget(id);          // (in pieces: what's been said of it is still to be told for a while)
        rpRunBroke.Clear();
        foreach(var hit in rpRun.Struck) if(hit.Hits is { } how) RpStruck(hit.Whom, how, hit.B.S.Mass);
        foreach(var broke in rpRun.Smashed) RpSmashes(broke);
        foreach(var one in rpRun.Done) RpFellTo(one);
        rpRun.Done.Clear();
        foreach(var k in rpRun.Heard) RpKnocks(k);
    }

    private static bool RpUpright(Prop p, Quaternion turn) => !p.Rig.Lies && Vector3.Transform(Vector3.UnitZ, turn).Y > .985f;
    private static float RpYawOf(Quaternion turn) { var x = Vector3.Transform(Vector3.UnitX, turn); return MathF.Atan2(-x.Z, x.X); }

    /// <summary>What's standing about, told to it: only while something's going on.</summary>
    private void RpRunSet() {
        var room = RpRoomForOne();
        foreach(var item in props.All) {
            var p = item.P;
            if(!p.Placed || p.Busy) {
                // (picked up since the last throw: out of the way before the first step)
                if(!p.Smashed && rpRun.Things.ContainsKey(p.Id)) RpTumbleGone(p.Id);
                continue;
            }
            if(item.Going || p.On != null || p.Pack != null || RpShape(p) is not { } s) continue;
            var t = rpRun.Rest(p.Id, s, RpMiddle(p, s, p.Grip), p.Grip.Turn, !RpTumbles(p) || !RpMayMove(item, room) || p.Rig.Kind == "dart");
            if(item.From.Length == 0) t.B.Breaks = RpBreaksAt(item);
        }
    }

    /// <summary>One of yours has come to its end - ahead of time: said now, how it went off and where that is.</summary>
    private void RpFellTo(TumbleRun.Flight one) {
        var id = one.Thing.B.Id;
        if(!props.Find(id, out var item) || props.Scene is not { } scene) return;
        // (somebody else's you've knocked over: yours now)
        var theirs = item.From.Length > 0;
        // (there may have been room for one, and two knocked over)
        if(theirs && !propOwners.RpAdopt(item)) { rpRun.Forget(id); rpFalls.Remove(id); return; }
        var fall = RpFallOf(id); fall.Pending = false;
        props.Flights.Landed(id, theirs, RpClock);
        fall.Foot = one.EndAt - Vector3.UnitY * TumbleWords.Under(one.Thing.B.S, one.EndTurn); fall.Word = (fall.Word + 1) & 63;
        fall.Said = "q" + RpTurnSaid(one.EndTurn) + (one.Speed == default && one.Spin == default ? string.Empty : ";v" + TumbleWords.Say(fall.Word, one.After, one.At, one.Turn, one.Speed, one.Spin, fall.Foot)); fall.Via = RpViaSaid(item, one, fall.Foot);
        fall.SaidTill = RpClock + rpRun.Ahead * TumbleRun.Tick + 2;
        scene.Lie(id, RpGripOf(item.P, one.Thing.B.S, one.Thing.At, one.Thing.Turn), fall.Foot);
        fall.Broke = one.Breaks is { } broke ? TumbleWords.SayBroke(broke) : string.Empty;
        fall.Hits = one.Hits is { } hit && pairs.IdentOf(one.Thing.Whom) is { Length: > 0 } whom ? TumbleWords.SayHit(hit) + whom : string.Empty;
        propMessages.Changed(item.P.Id);
    }
    private static string RpTurnSaid(Quaternion q) { var to = new StringBuilder(TumbleWords.Turned); TumbleWords.Say(to, q); return to.ToString(); }
    private RpFall RpFallOf(long id) { if(!rpFalls.TryGetValue(id, out var f)) rpFalls[id] = f = new RpFall(); return f; }

    internal void RpTumbleGone(long id) {
        rpRun.Forget(id);      // (even at rest, or the next throw can hit it)
        rpFalls.Remove(id);    // (we may have heard how it lies without ever seeing it fly)
    }

    // ---------------------------------------------------------------- dropped, thrown, lifted, kicked

    /// <summary>Out of a hand: like that, so fast.</summary>
    internal bool RpLetFly(RpItem item, Vector3 speed, Vector3 spin, nint whom = 0, Tumble.Leg[]? meets = null, bool aimed = false) {
        var p = item.P;
        if(props.Scene is not { } scene || p.Placed || p.Busy || p.Mouth || item.From.Length > 0 || !RpTumbles(p) || RpShape(p) is not { } s) return false;
        var grip = item.Shown && item.DrawnAt != default ? new SlappyProps.Pose(item.DrawnAt, item.DrawnTurn) : p.Grip;
        var at = RpMiddle(p, s, grip); var foot = at - Vector3.UnitY * TumbleWords.Under(s, grip.Turn);
        if(!scene.Lie(p.Id, grip, foot)) return false;
        props.Flights.SetOff(p.Id);
        item.Way.Dropped();  // (from where it's seen: nothing to go over from)
        var fall = RpFallOf(p.Id); (fall.Pending, fall.Said, fall.Foot, fall.Thrown, fall.Broke, fall.Hits) = (true, string.Empty, foot, false, string.Empty, string.Empty);
        RpRunSet(); if(!rpRun.Things.TryGetValue(p.Id, out var t)) return false;
        var due = aimed ? RpComesTo(at, speed, PropScene.Plays(p)) : null;
        if(aimed && LoggingOn) Log.Trace("props", $"throw {p.Type}: from {at:0.00} at {speed:0.0}, comes to {(due is { } d ? $"{d.At:0.00} facing {d.Normal:0.00} after {d.K}" : "nothing")}");
        rpRun.Throw(t, at, grip.Turn, speed, spin, whom, meets, due);
        if(placedProps.Placing(p.Id)) { placedProps.StopPlacing(); propGhost.Drop(); }
        propOwners.RpCountAbove(item, item.Touched); propOwners.RpNote(item.Key, (item.Touched, item.Host));
        if(aimed) { props.Flights.Thrown(p.Id, RpClock); fall.Thrown = true; t.B.Breaks = RpBreaksAt(item); }
        return true;
    }
    /// <summary>What it comes to first, flying like that: as it's shown while it's aimed, asked of the game a step at a time.</summary>
    private TumbleRun.Landing? RpComesTo(Vector3 from, Vector3 speed, bool free) {
        var was = from;
        for(var k = 1; k < 170; k++) {
            var time = k * TumbleRun.Tick; var spot = free ? RpFreeAt(from, speed, time) : RpThrownAt(from, speed, time); var go = spot - was; var far = go.Length();
            if(far > 1e-4f && rpRun.Map.Hits(was, go / far, far + .01f) is { } hit) return new(k, hit.At, hit.Normal);
            was = spot;
        }
        return null;
    }
    /// <summary>/slappy drop: whatever's in your hands. (And as you pass out or go limp: RpTumbleLimp.cs)</summary>
    internal void RpDropAll() { if(SelfActor() is { } me) for(var side = 0; side < 2; side++) if(props.Has(me.Address, side) is { } item) RpLetFly(item, RpGoing(me.Address), RpSomeSpin(1.5f)); }

    internal static Vector3 RpSomeSpin(float most) => new Vector3(Random.Shared.NextSingle() - .5f, Random.Shared.NextSingle() - .5f, Random.Shared.NextSingle() - .5f) * 2 * most;
    private Vector3 RpGoing(nint me) => rpFeetSpeed;
    private Vector3 rpFeetSpeed, rpStoodWas;

    /// <summary>(Shift and drag, on something that lies there) up with it: it hangs from the mouse, and flies on as it's let go of.</summary>
    internal void RpLift(RpItem item, Vector3 camera, Vector3 way) {
        if(RpShape(item.P) is not { } s) return;
        var at = RpMiddle(item.P, s, item.P.Grip); var far = Vector3.Dot(at - camera, way);
        var place = Vector3.Transform(camera + way * far - at, Quaternion.Conjugate(item.P.Grip.Turn));
        (rpLifted, rpLiftFar, rpLiftPlace) = (item.P.Id, far, Vector3.Clamp(place, -s.Half * .9f, s.Half * .9f));
        RpRunSet();
    }
    internal void RpLiftStep(Vector3 rootAt, Vector3 camera, Vector2 mouse) {
        var on = rpRun.Things.TryGetValue(rpLifted, out var t) && props.Find(rpLifted, out _);
        if(!on || !ImGui.IsMouseDown(ImGuiMouseButton.Left) || !GameGui.ScreenToWorld(mouse, out var seen, 30f)) { if(on) { rpRun.LetGo(t!); var let = RpFallOf(rpLifted); (let.Pending, let.Said, let.Foot) = (true, string.Empty, t!.At - Vector3.UnitY * TumbleWords.Under(t.B.S, t.Turn)); } rpLifted = 0; return; }
        ImGui.SetNextFrameWantCaptureMouse(true); mouseOwner.BlockGrab();
        rpLiftFar = Math.Clamp(rpLiftFar + ImGui.GetIO().MouseWheel * .25f, .8f, 14);
        var to = camera + SafeNormal(seen - camera, Vector3.UnitZ) * rpLiftFar; var chest = rootAt + Vector3.UnitY * 1.1f; var off = to - chest;
        if(off.Length() > 3) to = chest + off * (3 / off.Length());   // (as far as an arm and a bit)
        rpRun.Hold(t!, rpLiftPlace, to); var fall = RpFallOf(rpLifted); fall.Pending = false; fall.Said = string.Empty;
        if(SelfActor() is { } me) propFaces.Heads.LookAt(me.Address, t!.At, .25f);
    }

    private static readonly bool RpKicks = false;           // (walked into, props stay as they are: off for now, for everyone, whatever's set)

    /// <summary>Your feet and shins, how fast they're going: only while you walk, only with something lying near.</summary>
    private unsafe bool RpFeet(nint me, Vector3 here, float dt) {
        rpRun.T.Legs.Clear();
        var v = dt > 1e-4f ? (here - rpStoodWas) / dt : Vector3.Zero; rpStoodWas = here; if(v.Length() > 14) v = Vector3.Zero;
        rpFeetSpeed = Vector3.Lerp(rpFeetSpeed, v, 1 - MathF.Exp(-dt * 14));
        if(!RpKicks || rpFeetSpeed.LengthSquared() < .3f * .3f || Conditions[ConditionFlag.InCombat] || SelfRiding()) return false;
        var near = false;
        foreach(var item in props.All) if(item.P is { Placed: true } && MathF.Abs(item.P.Grip.At.Y - here.Y) < .7f && Vector2.DistanceSquared(new(item.P.Grip.At.X, item.P.Grip.At.Z), new(here.X, here.Z)) < 1.1f) { near = true; break; }
        if(!near) return false;
        var pose = Pose(me, out _);
        if(pose == null || pose->Skeleton == null || !Root(me, out var at, out var turn, out var scale)) return false;
        var body = HandBody(me); var now = RpClock; var fresh = now - rpFeetAt < .12; rpFeetAt = now;
        for(var side = 0; side < 2; side++) {
            Span<Vector3> p = stackalloc Vector3[3];
            for(var i = 0; i < 3; i++) if(!Read(pose, BoneIndex(body, pose, $"j_asi_{"bde"[i]}_{SideName[side]}"), out p[i], out _)) return near; else p[i] = at + Vector3.Transform(p[i] * scale, turn);
            var speed = fresh && dt > 1e-4f ? (p[1] - rpFeetWas[side]) / dt : rpFeetSpeed; rpFeetWas[side] = p[1];
            if(speed.Length() > 12) speed = rpFeetSpeed;
            rpRun.T.Legs.Add(new(p[0], p[1], .055f * scale.Y, speed)); rpRun.T.Legs.Add(new(p[1], p[2] + (p[2] - p[1]) * .3f, .045f * scale.Y, speed));
        }
        return true;
    }

    /// <summary>What it sounds like, dropped, that isn't glass or a ball: which clips, how many of them there are, how loud against the others. Null: nothing to hear (paper, flowers, plastic).</summary>
    internal static (string Name, int Many, float Loud)? RpKnockOf(string type, string made) => type switch {
        "rp_dumbbell" => ("rp_knock_heavy_", 1, 1.3f),
        "rp_apple" or "rp_sandwich" or "rp_burger" or "rp_pizza" or "rp_taco" or "rp_hotdog" or "rp_donut" or "rp_cookie" or "rp_icecream" or "rp_onigiri" or "rp_chocolate" => ("rp_knock_food_", 3, .9f),
        "rp_crisps" or "rp_popcorn" or "rp_fries" => ("rp_knock_bag_", 2, .9f),
        "rp_cigarbox" or "rp_novel" or "rp_tome" => ("rp_knock_wood_", 3, 1),
        "rp_pizzabox" or "rp_matchbox" or "rp_pack" or "rp_togo" => ("rp_knock_wood_", 2, .55f),
        "rp_mic" or "rp_pressmic" => ("rp_knock_metal_", 2, .9f),
        _ => made == "metal" ? ("rp_knock_metal_", 3, 1) : null,
    };
    /// <summary>Something's hit something: heard - glass, a ball, metal, a box, food - and not too often.</summary>
    private void RpKnocks(Tumble.Knock k) {
        var now = RpClock;
        if(k.Speed < .6f || now - rpKnockAt < .05 && k.Speed < 2.5f || !props.Find(k.Id, out var item) || RpShape(item.P) is not { } s) return;
        if(s.Sounds is not ("glass" or "ball")) {
            // (only as it comes down, softly: what rolls about after that isn't heard)
            if(k.Speed < .8f || RpKnockOf(item.P.Type, s.Sounds) is not { } like) return; rpKnockAt = now;
            soundPlayer.Play(like.Name + (1 + (int)(now * 977) % like.Many), k.At, Math.Clamp(k.Speed / 9, .06f, .30f) * like.Loud, far: 8, source: (nint)item.P.Owner); return;
        }
        rpKnockAt = now;
        if(s.Sounds == "ball") soundPlayer.Play("rp_knock_basketball", k.At, Math.Clamp(k.Speed / 8, .06f, .45f), far: 11, source: (nint)item.P.Owner);
        else soundPlayer.Play("rp_knock_glass", k.At, Math.Clamp(k.Speed / 5, .08f, .7f), far: 14, source: (nint)item.P.Owner);
    }

    // ---------------------------------------------------------------- pairs

    internal void RpSayFall(RpItem item, Action<char, string> add) {
        var p = item.P;
        if(!p.Placed || p.Lies is not { } turn) return;
        if(rpFalls.TryGetValue(p.Id, out var fall) && fall.Said.Length > 0 && rpLifted != p.Id) {
            add('q', fall.Said[1..(1 + TumbleWords.Turned)]);
            if((item.P.Smashed || RpClock < fall.SaidTill) && fall.Said.Length > TumbleWords.Turned + 3) { add('v', fall.Said[(TumbleWords.Turned + 3)..]); if(fall.Via.Length > 0) add('i', fall.Via); }
            if(fall.Hits.Length > 0 && (item.P.Smashed || RpClock < fall.SaidTill)) add('y', fall.Hits);
            if(fall.Broke.Length > 0) add('z', fall.Broke);      // (...and that it goes to pieces there)
        } else add('q', RpTurnSaid(turn));
    }
    /// <summary>Just let go of, not known yet where to: nothing's said of it for these few frames.</summary>
    internal bool RpTumbleWaits(RpItem item) => rpFalls.TryGetValue(item.P.Id, out var fall) && fall.Pending;

    /// <summary>A pair's, that lies somewhere: there, or on its way there. False: it stands, as ever.</summary>
    internal bool RpTumbleHears(RpItem item, Vector3 at, string lies, string flies) {
        var p = item.P; var id = p.Id; var run = rpRun.Things.TryGetValue(id, out var t);
        if(run && t!.Moving && t.B.Wakes) return true;            // (you've just set it going yourself: yours in a moment)
        // (stands again by now, over there: here it's still on the last of its way)
        if(run && t!.Moving && lies.Length == 0 && rpFalls.TryGetValue(id, out var last) && Vector3.Distance(last.Foot, at) < .3f) return true;
        if(props.Scene is not { } scene || lies.Length == 0 || RpShape(p) is not { } s || !TumbleWords.Read(lies, out var turn)) { if(run && t!.Moving) rpRun.Forget(id); rpFalls.Remove(id); return false; }
        var end = at + Vector3.UnitY * TumbleWords.Under(s, turn); var fall = RpFallOf(id); fall.Foot = at;
        if(flies.Length > 0 && TumbleWords.Read(flies, at, out var word, out var after, out var from, out var fromTurn, out var speed, out var spin) && word != fall.Heard) {
            // (only just come, too far off, too much going on: there, without the way there)
            var see = fall.Heard >= 0 || item.Shown; fall.Heard = word; var flying = 0; foreach(var one in rpRun.Things.Values) if(one.Moving) flying++;
            if(config.RpTumble && see && flying < rpRun.T.Most && CameraPosition(out var camera) && Vector3.Distance(camera, at) < PropRoom.FlewSeen) {
                props.Flights.SetOff(id);
                if(!p.Placed && scene.Lie(id, RpGripOf(p, s, from, fromTurn), at)) item.Way.Dropped();   // (whoever takes it next: from where it is, not from the hand it was thrown from)
                RpRunSet();
                if(rpRun.Things.TryGetValue(id, out t)) {
                    var tells = propMessages.Tells(id); var (via, clean) = RpViaRead(tells.Via, at);
                    var (who, met) = RpHitsWhom(item, tells.Hits);
                    rpRun.Fly(t, after, from, fromTurn, speed, spin, end, turn, TumbleWords.ReadBroke(tells.Broke, out var broke) ? broke : null,
                        who, met == null ? null : RpBodyParts(who, default), met, via, clean);
                    return true;
                }
            }
        }
        if(run && t!.Moving) return true;
        if(RpUpright(p, turn)) { if(p.Lies != null || !p.Placed || Vector3.Distance(p.PutAt, at) > .001f) scene.Put(id, at, RpYawOf(turn)); return true; }
        var to = RpGripOf(p, s, end, turn);
        // (being carried about by the mouse over there: after it, smoothly)
        if(p.Lies != null && Vector3.Distance(p.Grip.At, to.At) is > .002f and < 2) { var k = 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 14); to = new(Vector3.Lerp(p.Grip.At, to.At, k), Quaternion.Slerp(p.Grip.Turn, to.Turn, k)); }
        if(p.Grip != to || p.Lies == null) scene.Lie(id, to, at);
        return true;
    }
}

internal sealed partial class Throwing {
    /// <summary>All of this let go of: what's on its way or in pieces, whatever's aimed, thrown, played.</summary>
    internal void RpTumbleClear() { tumbling.RpAllDown(); RpTumbleStops(); wrecks.RpWrecksClear(); }

    /// <summary>Leave the pieces where they are. An arm that's back to throw comes down again.</summary>
    internal void RpTumbleStops() {
        tumbling.RpRunStops();
        rpSwings.Clear();
        ballGame.RpGameStops();
        (rpAimsAt_, rpSix) = (0, default);
        foreach(var item in props.All) if(item.P.Wind > 0) props.Scene?.Wind(item.P.Id, 0);
    }

    /// <summary>(The UI, every frame, after the props) what's on its way, a step on.</summary>
    internal void UpdateRpTumble() {
        tumbling.UpdateRpWrecks(Math.Clamp(lastDt, 0, .1f));
        if(!config.Enabled || !config.RpTumble || props.Scene is not { } scene || props.Count == 0 || SelfActor() is not { } me) {
            // (the last prop may be gone while its throw or a round of darts is still going)
            if(tumbling.RpRunActive || rpSwings.Count > 0 || ballGame.RpGameToClear || props.All.Any(i => i.P.Wind > 0)) { tumbling.RpAllDown(); RpTumbleStops(); }
            else tumbling.RpStopLift();
            return;
        }
        if(!Root(me.Address, out var here, out _, out _)) return;   // (you're being drawn anew: all of it waits that long, and goes on - what flies, a throw, a round of darts)
        tumbling.RpReadyRun();
        var dt = Math.Clamp(lastDt, 0, .1f);
        ballGame.RpRoundsHere();
        RpWinds(scene, dt);
        var stepped = tumbling.RpTumbleStep(scene, me.Address, here, dt);
        if(stepped || ballGame.RpGameOn()) ballGame.RpGameStep(scene);
        if(stepped) tumbling.RpFinishStep();
    }

    /// <summary>/slappy throw: aimed with the mouse, or off with it if that's being done already. With "target": at your target.</summary>
    internal void RpThrowNow(string at = "") {
        if(SelfActor() is not { } me) return;
        var item = props.Has(me.Address, 1) is { } right && tumbling.RpTumbles(right.P) ? right : props.Has(me.Address, 0);
        if(item == null || !tumbling.RpTumbles(item.P)) { Say("[Slappy & Grabby] Nothing in your hands to throw."); return; }
        // (at their chest; at their feet, if they're not to be touched)
        if(at.Trim().StartsWith("target", StringComparison.OrdinalIgnoreCase) && Targets.Target is { } them && Root(them.Address, out var stand, out _, out _) && Root(me.Address, out var here, out _, out _)) {
            var way = SafeNormal(new Vector3(here.X - stand.X, 0, here.Z - stand.Z), Vector3.UnitZ); var hits = RpMayHit(them); var spot = hits && RpBodyParts(them.Address, default) is { } parts ? Vector3.Lerp(parts[0].A, parts[0].B, .7f) : stand + way * .75f;
            if(Vector3.Distance(spot, here) > ThrowFar) { Say("[Slappy & Grabby] Too far away."); return; }
            rpAimWay = RpAimAngles(me.Address, RpThrowSpeed(RpLetsGoAt(me.Address, item), spot, 0), RpSide(item.P.Side!.Value) == 0 ? 1 : -1, Root(me.Address, out _, out var turn, out _) ? turn : Quaternion.Identity);
            if(MathF.Abs(rpAimWay.Out) > 1.9f) { Say("[Slappy & Grabby] Turn to them first."); return; }
            RpThrowTo(item, spot, 0, false, hits ? them.Address : 0); return;
        }
        RpAimThrow(item);
    }

    /// <summary>(Putting something down, Shift held) thrown there instead: aimed from here on.</summary>
    internal bool RpThrowAim(nint me, Prop p, bool click) {
        if(!tumbling.RpTumbles(p) || !props.Find(p.Id, out var item)) return false;
        placedProps.StopPlacing(); propGhost.Drop(); if(rpAimsAt_ != p.Id) RpAimThrow(item);
        return true;
    }

    /// <summary>(As they're told of it) how it lies, and how it got there while that's news.</summary>
    internal void RpTumbleSay(RpItem item, Action<char, string> add) {
        var p = item.P;
        // (aimed: their arm goes back too, that way. 2: it's on its way out of the hand)
        if(p.Wind > 0) add('w', FormattableString.Invariant($"{(p.Swung > 0 || RpSwinging(p.Id) ? 2 : 1)}:{MathF.Round(p.AimOut * 4) / 4:0.##}:{MathF.Round(p.AimUp * 4) / 4:0.##}"));
        tumbling.RpSayFall(item, add);
    }
}
