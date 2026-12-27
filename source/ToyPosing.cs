using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The toys in the hands as posed, and what the next frame and the handles need of them.
internal sealed class ToyPosing {
    internal sealed class Others {
        internal required Func<Settings> Settings { get; init; }
        internal required Func<nint, RemotePlayer?> RemoteFor { get; init; }
        internal required Func<bool> PhoneUp { get; init; }
        internal required Func<nint, int> PhoneSideOf { get; init; }
        internal required Func<nint, int, (float Weight, Vector3 WristOwn, Vector3 Fingers, Vector3 Palm)?> FromProp { get; init; }
        internal required Func<nint, int, float?> PropWeight { get; init; }
        internal required Action<nint, nint, nint> ShowStandIn { get; init; }
        internal required Func<Body, nint, int, hkQsTransformf, hkQsTransformf> StartAfterHands { get; init; }
        internal required Action<Body, nint, int, hkQsTransformf, hkQsTransformf, bool> RememberAfterHands { get; init; }
        internal required Func<double> RpClock { get; init; }
        internal required Func<nint, bool?> Fingered { get; init; }
        internal required Func<nint, int> PenisModeOf { get; init; }
        internal required int PenisZone { get; init; }
        internal required Func<nint, Vector3?> Tip { get; init; }
        internal required Func<int, string[]> BallBones { get; init; }
        internal delegate bool TipWay(nint who, int side, out Vector3 point, out Vector3 outWay, bool front);
        internal required TipWay NipplePoint { get; init; }
        internal required Func<nint, double> SoloT { get; init; }
        internal required Func<nint, float> SoloStrokeSpeed { get; init; }
        internal required Func<ToyRun[]> RemoteRuns { get; init; }
        internal required Func<string, float> RemoteShake { get; init; }
    }

    private readonly Scene scene;
    private readonly HandPoser handPoser;
    private readonly PlacedHands placedHands;
    private readonly HoleSpots spots;
    private readonly TestToy testToy;
    private readonly PropModels models;
    private readonly Jiggles jiggles;
    private readonly OpenMouths openMouths;
    private readonly OpenHoles openHoles;
    private readonly ToysOnBodies toysOnBodies;
    private readonly Others others;
    private readonly Wand wand;
    private Settings config => others.Settings();

    internal ToyPosing(Scene scene, HandPoser handPoser, PlacedHands placedHands, HoleSpots spots, TestToy testToy, PropModels models,
        Jiggles jiggles, OpenMouths openMouths, OpenHoles openHoles, ToysOnBodies toysOnBodies, Others others) {
        this.scene = scene;
        this.handPoser = handPoser;
        this.placedHands = placedHands;
        this.spots = spots;
        this.testToy = testToy;
        this.models = models;
        this.jiggles = jiggles;
        this.openMouths = openMouths;
        this.openHoles = openHoles;
        this.toysOnBodies = toysOnBodies;
        this.others = others;
        wand = new Wand(ShaftLineWorld, (actor, spot, at) => toyTakenSeen[(actor, spot)] = at, toysOnBodies, spots, others);
    }

    private static readonly nint[] ToyHandSlots = { 56, 57 };   // (the stand-ins: the left hand's, the right hand's)
    private const float ToyNear = 0.45f, ToyLetGo = 0.9f;   // (a spot this near the tip: gone for; this far: let go of)
    private const float SleeveInner = 0.0132f;   // (its tightest: the ribs and the openings)           // (the sleeve's channel, its ribs in: toy-model metres)
    private const float WandNeck = 0.216f;               // (the wand: past here it buzzes)
    private const float ToyArcMost = 110f * MathF.PI / 180f;   // (into a spot: curved at most this much (Arch 1), from the way it's held to the way in)
    private const float ToyApproachMost = 75f * MathF.PI / 180f;   // (the hand comes at a spot from in front of it - at most this far round)
    private const float ToyLeaveMost = 80f * MathF.PI / 180f;      // (the toy leaves the hand at most this far off the way to the spot)

    /// <summary>(The bone update) one hand's toy as it goes.</summary>
    private sealed class ToyboxRun {
        public double Phase, LastAt;
        public float Weight;                   // (into the motion: 0 held where set, 1 going)
        public nint Target; public int Spot = -1, End = 1;
        public bool Fixed; public Vector3 FixedAt, FixedWay;
        public ArmJoints Joints;               // (the arm as posed: for the elbow's handle)
        public Vector3 GizmoAt; public Quaternion GizmoHeading = Quaternion.Identity; public float GizmoLength; public int GizmoFrame = -100;
        public readonly PutArm Put = new();
        public readonly PlacedHand Placed = new();   // (the arm that goes with the hand - HandPlaceArm.cs)
        public readonly ArmRise Rise = new();  // (up with it, and down again: ArmLife.cs)
        public readonly HandLife Life = new();
        public (Vector3 Wrist, Quaternion Hand) From; public float Over = 1;   // (in the place of a prop: over from where that had the hand - the chest's frame, arm lengths)
        public ToyHeld? Last; public bool Mine, Leaving;   // (put away: on its way down with the hand)
        public bool Engaged; public float HandIn;   // (at an opening - its tip caught, or further in: how much it's bent to go there)
        public Vector3 GripOwn, AimOwn; public bool WantKnown;   // (where the motion last had the hand, the chest's frame: eased back from as it stops)
        public Vector3 GripHeld, GripNow, Approach; public float DepthSpan;   // (for the handle: the grip as put and as the motion has it, the way in from there, how long the whole depth is - model space)
        public int Kind = -1;
        public Vector3[]? TipAt, TipSpeed, TipWas;   // (each free end: where it's swung to, how fast, where it'd be if hard last frame)
        public bool Pressing; public Vector3 PressWay;
        public float[]? Curl;                  // (each finger's curl round it)
        public bool HandKnown; public Vector3 HandAt, HandAxis, HandUp; public float HalfHand;   // (the toy in the hand as posed - model space)
        public bool AtBase, WasAtBase;         // (the sleeve: down at the shaft's base)
        public float ClimaxHold;               // (the one it's in coming: how much it's held deep)
        public float WantInside = float.NaN;   // (into a spot: how far in it's meant to be now - world metres)   // (the wand: on a spot now, and which way)
        public float[]? Expand;
        public List<Vector3>? Shaft; public float ShaftRadius, SleeveAt = float.NaN;   // (the sleeve: the shaft it's on, how far up it its opening is)
    }

    // (bone update -> UI: the spot each of your hands' toys went for)
    private readonly (nint Actor, int Spot, int End, Vector3 At, Vector3 Way)[] myToyPick = new (nint, int, int, Vector3, Vector3)[2];
    private readonly Dictionary<(nint Actor, int Side), ToyboxRun> toyboxRuns = ByAddress.Map<(nint Actor, int Side), ToyboxRun>(k => k.Actor);
    private volatile nint[] toyboxStandIns = Array.Empty<nint>();
    // (bone update -> UI: who's taking a toy now, and where - their moans, their face)
    private readonly Dictionary<(nint Actor, int Spot), double> toyTakenSeen = ByAddress.Map<(nint Actor, int Spot), double>(k => k.Actor);
    private volatile (nint Actor, int Spot)[] toyTakenNow = Array.Empty<(nint, int)>();
    private readonly Random toyboxRandom = new();

    /// <summary>A stand-in that's a toy with no one behind it - the test toy, a Toybox toy: no moans of its own, never counted.</summary>
    internal bool IsStandIn(nint from) => from != 0 && (from == testToy.Actor || Array.IndexOf(toyboxStandIns, from) >= 0);

    /// <summary>Who's taking a Toybox toy now, and in what (0..2 a spot, ToySpotShaft their shaft).</summary>
    internal ReadOnlySpan<(nint Actor, int Spot)> Taken() => toyTakenNow;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, nint> toyPropHolders = ByAddress.Shared<nint>();
    // (a toy from the Toys window: whoever held it when the depth or stroke was noted)
    internal nint ToyFrom(nint from) => toyPropHolders.TryGetValue(from, out var holder) ? holder : from;
    internal bool HasStandIns => toyboxStandIns.Length != 0;
    // (even with motion off, the hand may still be easing out of a spot)
    internal bool HasTarget(nint actor) {
        for(var side = 0; side < 2; side++)
            if(toyboxRuns.TryGetValue((actor, side), out var run) && run.Mine && run.Target != 0) return true;
        return false;
    }

    internal void ClearTaken() => toyTakenNow = Array.Empty<(nint, int)>();
    internal (nint Actor, int Spot, int End, Vector3 At, Vector3 Way) Pick(int side) => myToyPick[side];
    internal float? Leaving(nint actor, int side) => toyboxRuns.TryGetValue((actor, side), out var run) && run.Leaving ? run.Rise.At : null;

    internal SignEditData EditForPair(nint actor, in ToyHeld toy) {
        var e = toy.Edit;
        if(toyboxRuns.TryGetValue((actor, toy.Side), out var run) && run.Kind == toy.Kind) {
            e = e with { Move = run.Placed.Taken(e.Move) };
            if(e.Swing != 0) e = e with { Elbow = ElbowPull(run.Joints.Way) };
        }
        return e;
    }

    internal readonly record struct Handle(int GizmoFrame, Vector3 GizmoAt, Quaternion GizmoHeading, float GizmoLength, ArmJoints Joints,
        Vector3 GripNow, Vector3 GripHeld, Vector3 Approach, float DepthSpan);
    internal Handle? HandleOf(nint actor, int side) => toyboxRuns.TryGetValue((actor, side), out var run)
        ? new Handle(run.GizmoFrame, run.GizmoAt, run.GizmoHeading, run.GizmoLength, run.Joints, run.GripNow, run.GripHeld, run.Approach, run.DepthSpan) : null;

    internal Vector3 TakenMove(nint actor, int side, Vector3 move) => toyboxRuns.TryGetValue((actor, side), out var run) ? run.Placed.Taken(move) : move;

    internal IReadOnlySet<nint> WandOn => wand.On;
    internal long WandTicks => wand.Ticks;
    internal float WandTaken => wand.Taken;
    internal float WandGiven => wand.Given;

    // ---------------------------------------------------------------- the bone update

    private readonly Retry toyboxRest = new();

    internal unsafe void ApplyToybox((nint Actor, bool Mine, ToyHeld Toy)[] list, (nint Actor, int Spot)[] toyTargetsNow) {
        var now = clock.Elapsed.TotalSeconds;
        if(list.Length == 0 && toyboxRuns.Count == 0 || toyboxRest.Rests(now)) {
            if(toyboxRuns.Count > 0) toyboxRuns.Clear();
            if(toyboxStandIns.Length > 0) toyboxStandIns = Array.Empty<nint>();
            myToyPick[0] = myToyPick[1] = default;
        } else {
            using var lent4 = Spare.List(out List<nint> standIns);
            using var lent5 = Spare.List(out List<nint> posed);
            toyPropHolders.Clear();
            using var lent6 = Spare.Set(out HashSet<(nint, int)> seen);
            try {
                foreach(ref readonly var held in list.AsSpan()) {
                    var (actor, mine) = (held.Actor, held.Mine);
                    ref readonly var toy = ref held.Toy;
                    if(!Presence.Has(actor)) continue;
                    seen.Add((actor, toy.Side));
                    if(!toyboxRuns.TryGetValue((actor, toy.Side), out var run))
                    {
                        toyboxRuns[(actor, toy.Side)] = run = new ToyboxRun();
                        // (in the place of a prop: the arm's up already)
                        if(others.FromProp(actor, toy.Side) is { } had) {
                            run.Rise.To(had.Weight);
                            (run.From, run.Over) = ((had.WristOwn, RpFrame(had.Fingers, had.Palm)), 0);
                        }
                    }
                    (run.Last, run.Mine, run.Leaving) = (toy, mine, false);
                    try {
                        if(ApplyOneToy(toyTargetsNow, actor, mine, toy, run, now, out var prop, out var armPosed) && prop != 0) standIns.Add(prop);
                        if(armPosed && !posed.Contains(actor)) posed.Add(actor);
                    } catch(Exception ex) {
                        Log.Warning($"[toybox] {ex}");
                    }
                }
                // (put away: down with the hand, and gone by then - unless that's got something else to hold)
                if(toyboxRuns.Count > seen.Count) foreach(var (key, run) in new List<KeyValuePair<(nint Actor, int Side), ToyboxRun>>(toyboxRuns)) {
                    if(seen.Contains(key) || run.Last is not { } last || run.Rise.At <= 0 || now - run.LastAt > .5 || !Presence.Has(key.Actor)) continue;
                    // (a prop in its place: down till that's ready to be held, then the arm's its - RpProps.cs)
                    if(others.PropWeight(key.Actor, key.Side) > 0) continue;
                    if(!run.Leaving) (run.Leaving, run.Last) = (true, last = last.PutAway());
                    seen.Add(key);
                    try {
                        if(ApplyOneToy(toyTargetsNow, key.Actor, run.Mine, last, run, now, out var prop, out var armPosed) && prop != 0) standIns.Add(prop);
                        if(armPosed && !posed.Contains(key.Actor)) posed.Add(key.Actor);
                    } catch(Exception ex) {
                        Log.Warning($"[toybox] {ex}");
                    }
                }
                wand.WandReactions(now);
            } catch(Exception ex) {
                Log.Warning($"[toybox] left out for {toyboxRest.Failed(now):0} s: {ex}");
                // (whoever it was about isn't still there the next time)
                wand.Failed();
            }
            if(toyboxRuns.Count > seen.Count) foreach(var key in new List<(nint, int)>(toyboxRuns.Keys)) if(!seen.Contains(key)) toyboxRuns.Remove(key);
            toyboxStandIns = Spare.Same(toyboxStandIns, standIns);
            foreach(var who in posed) { RecordPre(who); Follow(who); }
        }
        // (who's taking one: kept a moment past the last frame it was in, so the moans don't stutter)
        if(toyTakenSeen.Count > 0) {
            using var lent8 = Spare.List(out List<(nint, int)> taken);
            using var lent9 = Spare.List(toyTakenSeen, out var now9);
            foreach(var (key, at) in now9)
                if(now - at > 0.6) toyTakenSeen.Remove(key); else taken.Add(key);
            toyTakenNow = Spare.Same(toyTakenNow, taken);
        } else if(toyTakenNow.Length > 0) toyTakenNow = Array.Empty<(nint, int)>();
    }

    /// <summary>One hand's toy: the arm where it's held (or taking it in and out), the toy in the grip - sagging, wobbling,
    /// bent into the spot or stretched over the shaft.</summary>
    private unsafe bool ApplyOneToy((nint Actor, int Spot)[] toyTargetsNow, nint actor, bool mine, in ToyHeld toy, ToyboxRun run, double now, out nint prop, out bool armPosed) {
        prop = 0;
        armPosed = false;
        var def = Toys[toy.Kind];
        var side = toy.Side;
        if(run.Kind != toy.Kind) { run.Kind = toy.Kind; run.TipAt = null; run.Expand = null; run.Weight = 0; run.Target = 0; }
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return false;
        // (the phone in this hand: no toy in it)
        var onPhone = mine ? others.PhoneUp() : others.RemoteFor(actor)?.Phone.PhoneUp == true;
        if(onPhone && side == others.PhoneSideOf(actor)) { run.Rise.To(0); return false; }
        var body = HandBody(actor);
        var s = SideName[side];
        int upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", s)), fore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", s)), hand = BoneIndex(body, pose, Sided.Bone("j_te_", s));
        if(upper < 0 || fore < 0 || hand < 0) return false;
        var lenM = Math.Clamp(toy.Length, 0.3f, 3f);             // (the toy's length and thickness in the body's own units...)
        var widM = Math.Clamp(toy.Width, 0.3f, 3f) * def.Thick;
        var bodyScale = MathF.Max(rootScale.Y, 0.05f);
        var lenW = lenM * bodyScale;                              // (...and in the world's)
        var widW = widM * bodyScale;
        var outward = side == 0 ? 1f : -1f;
        var dt = run.LastAt > 0 ? (float)Math.Clamp(now - run.LastAt, 0, 0.1) : 0f;
        run.LastAt = now;
        var toModel = Quaternion.Inverse(rootTurn);
        Vector3 ModelOf(Vector3 world) => Vector3.Transform(world - rootAt, toModel) / rootScale;
        Vector3 WorldOf(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);

        // ---- the arm (a hand doing something else - a grab: the toy stays in it as it is)
        run.Pressing = false;
        run.HandKnown = false;
        var elsewhere = scene.Posed.Has(actor, hand) || scene.Posed.Has(actor, fore);
        run.Rise.Step(MathF.Min(dt, .05f), !run.Leaving && !elsewhere, run.Leaving ? .54f : elsewhere ? .25f : .56f);
        if(elsewhere) run.Weight = 0;
        else armPosed = PoseToyArm(toyTargetsNow, actor, body, pose, side, outward, def, toy, run, lenM, widM, dt, mine, ModelOf, WorldOf);

        // ---- the toy in the hand, as the hand is now: gripped across the palm - or a one-sided one's base on it, cupped
        Vector3 gripModel, axis, up;
        float halfHand;
        if(armPosed && run.HandKnown) { gripModel = run.HandAt; axis = run.HandAxis; up = run.HandUp; halfHand = run.HalfHand; }
        else if(!ToyInHand(body, pose, side, def, lenM, widM * ToySwell(def, run), out gripModel, out axis, out up, out halfHand)) return false;
        var zHand = ToyHandZ(def, halfHand, lenM);
        var axisW = SafeNormal(Vector3.Transform(axis, rootTurn), Vector3.UnitY);
        var upW = SafeNormal(Vector3.Transform(up, rootTurn), SafeNormal(Vector3.Cross(axisW, Vector3.UnitX), Vector3.UnitY));
        upW = SafeNormal(upW - axisW * Vector3.Dot(upW, axisW), Vector3.UnitY);
        var baseTurn = Basis(Vector3.Cross(upW, axisW), upW, axisW);   // (the toy's underside on the palm, its top - the veins, the buttons - out)
        var baseAt = WorldOf(gripModel) - axisW * (zHand * lenW);

        // ---- its joints as it'd lie if it were hard (the tentacle curled), then bent as a shaft bends: its free end
        // swinging on a firm spring, sagging a little under its weight
        var ends = def.Form == ToyForm.Double ? 2 : 1;
        var count = def.Joints;
        var step = def.Form == ToyForm.Sleeve ? def.Tip / (count - 1) : def.Tip / count;
        var tipPast = def.Form == ToyForm.Sleeve ? step * 0.5f : def.Tip - (count - 1) * step;   // (the tip past the last joint)
        using var lentPoints = Spare.Array(ends, out Vector3[][] points);
        using var lentTurns = Spare.Array(ends, out Quaternion[][] turns);
        using var lentTips = Spare.Array(ends, out Vector3[] tips);
        using var lentPoints0 = Spare.Array(count, out points[0]);
        using var lentTurns0 = Spare.Array(count, out turns[0]);
        using var lentPoints1 = Spare.Array(ends > 1 ? count : 0, out Vector3[] points1);
        using var lentTurns1 = Spare.Array(ends > 1 ? count : 0, out Quaternion[] turns1);
        if(ends > 1) (points[1], turns[1]) = (points1, turns1);
        if(run.TipAt == null || run.TipAt.Length != ends) {
            run.TipAt = new Vector3[ends];
            run.TipSpeed = new Vector3[ends];
            run.TipWas = new Vector3[ends];
            Array.Fill(run.TipAt, new Vector3(float.NaN));
        }
        for(var e = 0; e < ends; e++) {
            var way = e == 0 ? 1f : -1f;
            using var lentRigid = Spare.Array(count + 1, out Vector3[] rigid);
            using var lentRigidTurn = Spare.Array(count + 1, out Quaternion[] rigidTurn);
            using var lentZs = Spare.Array(count + 1, out float[] zs);
            var at = baseAt;
            var turn = baseTurn;
            for(var i = 0; i <= count; i++) {
                rigid[i] = at;
                zs[i] = way * (i < count ? i * step : (count - 1) * step + tipPast);
                if(i == count) { rigidTurn[i] = turn; break; }
                var length = i < count - 1 ? step : tipPast;
                // (each joint turned the way of the bit after it - the tentacle's curl a little more each one, past the hand)
                if(def.Curl != 0 && i * step >= zHand) turn = Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -def.Curl * length / def.Tip));
                rigidTurn[i] = turn;
                at += Vector3.Transform(Vector3.UnitZ * way, turn) * (length * lenW);
            }
            // (held - hard: inside the hand, and the wand's handle)
            using var lentPinned = Spare.Array(count + 1, out bool[] pinned);
            for(var i = 0; i <= count; i++) {
                var z = MathF.Abs(zs[i]);
                pinned[i] = def.Form switch {
                    ToyForm.Double => z <= halfHand / lenM,
                    ToyForm.Sleeve => MathF.Abs(zs[i] - def.Tip / 2) <= halfHand / lenM,
                    _ => zs[i] <= def.HandAt + 1e-4f || zs[i] <= def.RigidTo,
                };
            }
            if(Array.IndexOf(pinned, true) < 0) pinned[0] = true;
            using var lentBent = Spare.Array(count + 1, out Vector3[] bent);
            ToyBend(rigid, zs, pinned, bent, ref run.TipAt[e], ref run.TipSpeed![e], ref run.TipWas![e], def.Flop * toy.Flop, dt);
            for(var i = 0; i < count; i++) {
                points[e][i] = bent[i];
                var was = rigid[i + 1] - rigid[i];
                var nowWay = bent[i + 1] - bent[i];
                turns[e][i] = was.LengthSquared() > 1e-12f && nowWay.LengthSquared() > 1e-12f ? Quaternion.Normalize(FromTo(was, nowWay) * rigidTurn[i]) : rigidTurn[i];
            }
            tips[e] = bent[count];
        }

        // ---- the stand-in
        var slot = ToyHandSlots[side];
        models.Want(actor, slot, ToyLook(toy.Kind, toy.Color, toy.Accent, toy.Clear));
        prop = models.Of(actor, slot);
        if(prop != 0) toyPropHolders[prop] = actor;   // (your real toys: what it does is its holder's - Toys.cs)

        // ---- into the spot: the leading end bent along its way in, as a body's shaft is
        Vector3 entry = default, wayIn = default, midAt = default, insideAt = default;
        var bend = MathF.Max(SmoothStep(run.HandIn), SmoothStep(run.Weight));
        var spotOk = bend > 0.01f && def.Form is ToyForm.Single or ToyForm.Double && ToySpotWorld(run, out entry, out wayIn, out midAt, out insideAt);
        if(spotOk) {
            var e = def.Form == ToyForm.Double && run.End < 0 ? 1 : 0;
            var first = 0;
            for(var i = 0; i < count; i++) if(i * step <= (def.Form == ToyForm.Double ? halfHand / lenM : def.HandAt + 1e-4f)) first = i;
            if(ArcToyInto(points[e], turns[e], ref tips[e], first, entry, wayIn, midAt, insideAt, run.WantInside, bend, out var far, out var length, out var weight)) {
                var inside = length - far;
                var girth = def.Radius / 0.0175f * toy.Width;
                if(!run.Fixed && run.Target != 0) {
                    if(prop != 0) jiggles.Note(prop, run.Target, run.Spot, far, length, weight, entry - points[e][first], entry);
                    if(run.Spot == 2) openMouths.Note(run.Target, inside, weight, girth);
                    else openHoles.Note(run.Target, run.Spot, inside, weight, girth);
                    if(weight > 0.3f && inside > 0f) toyTakenSeen[(run.Target, run.Spot)] = now;
                }
                // (its free end carries on from the bend - pulled back out, it springs straight)
                run.TipAt[e] = Vector3.Lerp(run.TipAt[e], tips[e], weight);
                run.TipSpeed![e] *= 1 - weight;
            }
        }
        // ---- the wand: its head buzzing; pressed on a spot, the one it's on feels it
        if(def.Form == ToyForm.Wand) {
            var buzzOn = toy.Buzzing;
            var buzz = buzzOn ? toy.Vibe : 0f;   // (steady - no patterns for now)
            if(buzz > 0.01f) toysOnBodies.VibeSound((actor, 200 + toy.Side), points[0][count - 1], Math.Clamp(buzz, 0f, 1f), actor);
            if(buzz > 0.01f) {
                var shake = new Vector3((float)toyboxRandom.NextDouble() - 0.5f, (float)toyboxRandom.NextDouble() - 0.5f, (float)toyboxRandom.NextDouble() - 0.5f) * (0.0016f * widW * buzz);
                for(var i = 0; i < count; i++) {
                    var z = i * step;
                    if(z >= WandNeck - step) points[0][i] += shake * Math.Clamp((z - WandNeck + step) / (2 * step), 0.3f, 1f);
                }
            }
            if(buzzOn) {
                var at = Math.Clamp((int)(def.HeadAt / step), 0, count - 2);
                var head = Vector3.Lerp(points[0][at], points[0][at + 1], Math.Clamp(def.HeadAt / step - at, 0f, 1f));
                wand.WandTouches(toyTargetsNow, actor, mine, head, def.HeadRadius * widW, Math.Clamp(buzz, 0f, 2f), toy.WandOn);
            }
        }
        // ---- the sleeve: each ring on the shaft, snug round it - past the tip, back to its own size
        if(def.Form == ToyForm.Sleeve) {
            run.Expand ??= new float[count];
            if(run.Expand.Length != count) run.Expand = new float[count];
            using var lentWant = Spare.Array(count, out float[] want);
            for(var i = 0; i < count; i++) want[i] = 1f;
            if(run.Weight > 0.01f && run.Shaft is { Count: >= 2 } && float.IsFinite(run.SleeveAt)) {
                var shaftLength = LineLength(run.Shaft!);
                var w = SmoothStep(Math.Clamp(run.Weight, 0f, 1f));
                for(var i = 0; i < count; i++) {
                    var along = run.SleeveAt + i * step * lenW;
                    LineAt(run.Shaft!, along, out var p, out var d);
                    points[0][i] = Vector3.Lerp(points[0][i], p, w);
                    var turnNow = turns[0][i];
                    turns[0][i] = Quaternion.Normalize(Quaternion.Slerp(turnNow, FromTo(Vector3.Transform(Vector3.UnitZ, turnNow), d) * turnNow, w));
                    if(along > -0.004f && along < shaftLength + 0.002f) {
                        var radius = run.ShaftRadius * (along > shaftLength - 0.015f ? 0.9f : 1f);   // (narrower round the head's tip)
                        want[i] = 1f + (Math.Clamp(radius * 0.95f / (SleeveInner * widW), 0.7f, 4f) - 1f) * w;
                    }
                }
                LineAt(run.Shaft!, run.SleeveAt + ((count - 1) * step + tipPast) * lenW, out var past, out _);
                tips[0] = Vector3.Lerp(tips[0], past, w);
                if(run.Target != 0 && run.Weight > 0.5f) toyTakenSeen[(run.Target, ToySpotShaft)] = now;
            }
            // (each ring a little like its neighbours - eased, not snapped)
            for(var i = 0; i < count; i++) {
                var near = want[i] * 0.6f + 0.2f * ((i > 0 ? want[i - 1] : want[i]) + (i < count - 1 ? want[i + 1] : want[i]));
                run.Expand[i] = run.Expand[i] <= 0 ? near : run.Expand[i] + (near - run.Expand[i]) * Math.Clamp(dt * 14f, 0f, 1f);
            }
        }

        // ---- the stand-in's bones
        if(prop == 0) return false;
        var standPose = MinionPose(prop, out var skeleton);
        if(standPose == null || skeleton == null) return true;
        others.ShowStandIn(prop, actor, slot);
        PlaceStandIn(prop, skeleton, baseAt, 2f);
        var root = skeleton->Transform;
        var standAt = (Vector3)root.Position;
        Quaternion standTurn = root.Rotation;
        var standScale = MathF.Max(root.Scale.Y, 0.01f);
        var toStand = Quaternion.Inverse(standTurn);
        var there = elsewhere && !run.Leaving ? 1 : MathF.Max(.0001f, SmoothStep(Math.Clamp((run.Rise.Share - .02f) / .30f, 0, 1)));
        var heldAt = WorldOf(gripModel);
        for(var k = 0; k <= 15; k++) {
            Vector3 jointAt, jointRest;
            Quaternion jointTurn;
            float along = lenW, round = widW;   // (along the toy: its length; round it: its thickness)
            int e = 0, i = -1;
            if(k > 0) {
                if(def.Form == ToyForm.Double) { if(k <= count) i = k - 1; else if(k - 1 - count < count) { e = 1; i = k - 1 - count; } }
                else if(k <= count) i = k - 1;
            }
            if(i < 0) { jointAt = baseAt; jointTurn = baseTurn; jointRest = Vector3.Zero; }
            else {
                jointAt = points[e][i];
                jointTurn = turns[e][i];
                jointRest = new Vector3(0, 0, (e == 0 ? 1 : -1) * i * step);
                if(def.Form == ToyForm.Sleeve && run.Expand != null && run.Expand[i] > 0) round = widW * run.Expand[i];
            }
            // (from nothing as the hand sets off with it, to nothing as it's down again)
            if(there < 1) {
                jointAt = heldAt + (jointAt - heldAt) * there;
                (along, round) = (along * there, round * there);
            }
            var index = LeashBoneN(standPose, k);
            var bone = BoneAt(standPose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var (boneRest, boneRestTurn) = DpsPropRest(standPose, index);
            var from = boneRest - jointRest;
            var world = jointAt + Vector3.Transform(new Vector3(from.X * round, from.Y * round, from.Z * along), jointTurn);
            var t = Vector3.Transform(world - standAt, toStand) / standScale;
            var q = Quaternion.Normalize(toStand * jointTurn * boneRestTurn);
            if(!float.IsFinite(t.X + t.Y + t.Z) || !float.IsFinite(q.W)) return true;
            bone->Translation.X = t.X; bone->Translation.Y = t.Y; bone->Translation.Z = t.Z; bone->Translation.W = 1;
            bone->Rotation.X = q.X; bone->Rotation.Y = q.Y; bone->Rotation.Z = q.Z; bone->Rotation.W = q.W;
            // (the bone's own axis that lies along the toy takes its length; the other two its thickness)
            var scale = new Vector3(round / standScale);
            var ax = MathF.Abs(Vector3.Transform(Vector3.UnitX, boneRestTurn).Z);
            var ay = MathF.Abs(Vector3.Transform(Vector3.UnitY, boneRestTurn).Z);
            var az = MathF.Abs(Vector3.Transform(Vector3.UnitZ, boneRestTurn).Z);
            if(ax >= ay && ax >= az) scale.X = along / standScale; else if(ay >= az) scale.Y = along / standScale; else scale.Z = along / standScale;
            bone->Scale.X = scale.X; bone->Scale.Y = scale.Y; bone->Scale.Z = scale.Z; bone->Scale.W = 1;
        }
        return true;
    }

    /// <summary>The spot a toy's going into (world): a body's, or one sent as a place (an NPC's on a pair's screen).</summary>
    private bool ToySpotWorld(ToyboxRun run, out Vector3 entry, out Vector3 way, out Vector3 midAt, out Vector3 insideAt) {
        entry = way = midAt = insideAt = default;
        if(run.Fixed) {
            entry = run.FixedAt;
            way = SafeNormal(run.FixedWay, -Vector3.UnitZ);
            midAt = entry + way * 0.06f;
            insideAt = entry + way * 0.16f;
            return float.IsFinite(entry.X);
        }
        if(run.Target == 0 || run.Spot is < 0 or > 2 || !Presence.Has(run.Target)) return false;
        return spots.World(run.Target, run.Spot, spots.For(run.Target, run.Spot), out entry, out way, out midAt, out insideAt);
    }

    /// <summary>(The bone update) a body's shaft, base to tip (world), and how thick it is - false: none.</summary>
    internal unsafe bool ShaftLineWorld(nint actor, out List<Vector3> line, out float radius) {
        line = new List<Vector3>();
        radius = 0f;
        var mode = others.PenisModeOf(actor);
        if(mode == PenisNone || others.PenisZone < 0 || ZoneDef.All[others.PenisZone].Chains is not { Length: > 0 } chains) return false;
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return false;
        var body = HandBody(actor);
        var chain = mode == PenisFlaccid && chains.Length > 1 ? chains[1] : chains[0];
        foreach(var name in chain) {
            if(!Read(pose, BoneIndex(body, pose, name), out var p, out _)) break;
            line.Add(rootAt + Vector3.Transform(p * rootScale, rootTurn));
        }
        if(line.Count < 2) return false;
        if(others.Tip(actor) is { } tip && Vector3.Dot(tip - line[^1], line[^1] - line[^2]) > 0 && Vector3.Distance(tip, line[^1]) < 0.15f)
            line.Add(tip);
        var measured = MeasuredRadius(actor);
        radius = measured > 0 ? measured * config.PenisFit : config.PenisRadius * MathF.Max(rootScale.Y, 0.05f);
        return true;
    }

    /// <summary>The arm holding a toy: where its edit has the hand - or, in motion, taking it in and out of the spot / up and
    /// down the shaft / pressing the wand's head on. Model space throughout (the hand's and the elbow's handles kept in it). True: posed.</summary>
    private unsafe bool PoseToyArm((nint Actor, int Spot)[] toyTargetsNow, nint actor, Body body, hkaPose* pose, int side, float outward, ToyDef def, in ToyHeld toy, ToyboxRun run, float lenM, float widM,
        float dt, bool mine, Func<Vector3, Vector3> modelOf, Func<Vector3, Vector3> worldOf) {
        if(ArmBonesOf(body, pose, side) == null) return false;
        var s = SideName[side];
        int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
        int chestIndex = BoneIndex(body, pose, "j_sebo_c");
        int indexI = BoneIndex(body, pose, $"j_hito_a_{s}"), littleI = BoneIndex(body, pose, $"j_ko_a_{s}");
        var top = handPoser.ArmTop(body, pose, side, upper);
        var touched = new HashSet<int>();
        var starts = new Dictionary<int, FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf>();
        // (the upper body helps a hand held out - not one going in and out: what it goes into may be on that body)
        var placed = run.Placed;
        var bodyHelps = run.Weight <= 0 && run.HandIn <= 0 && handPoser.UpperBodyFree(actor, body, pose, side);
        var bodyTurns = placed.Body > 0 || bodyHelps && placed.Share > 0;
        var bodyTurned = Quaternion.Identity;
        foreach(var index in Subtree(body, pose, top)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = others.StartAfterHands(body, actor, index, *bone);
            *bone = start;
            starts[index] = start;
        }
        if(bodyTurns) handPoser.StartUpperBody(actor, body, pose, starts);
        var animated = Read(pose, upper, out var animUpper, out _) && Read(pose, hand, out var animHand, out _) ? animHand - animUpper : Vector3.Zero;
        var risen = run.Rise.Share;
        ResetToReference(body, pose, upper, touched);
        if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wristRest, out _)) return false;
        var heading = Quaternion.Identity;
        if(chestIndex >= 0 && Read(pose, chestIndex, out _, out var chestTurn))
            heading = Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chestIndex)));
        Vector3 Chest(Vector3 v) => Vector3.Transform(v, heading);
        var length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wristRest);
        var holderScale = MathF.Max(ModelScaleOf(worldOf), 0.05f);
        // (the hand's own size - at rest)
        var handLength = handPoser.PalmNormal(body, pose, side, out _, out var fingersRest, out _) ? Math.Clamp(fingersRest.Length(), 0.03f, 0.2f) : 0.08f;
        var halfHand = Read(pose, indexI, out var indexRest, out _) && Read(pose, littleI, out var littleRest, out _) ? Vector3.Distance(indexRest, littleRest) * 0.75f : 0.04f;
        var zHand = ToyHandZ(def, halfHand, lenM);
        var cup = def.Cup > 0f;
        // (off the palm: a gripped toy's middle - a cupped one's base)
        widM *= ToySwell(def, run);
        // (where it sits in the hand, by its size against the hand's - Grip hand logic / Grip cup)
        var gripDiameter = cup ? 2f * def.Cup * widM : 2f * def.Radius * widM;
        var place = GripPlaceAt(cup, Math.Clamp(gripDiameter / (2.11f * handLength), 0.02f, 6f));
        var slant = cup ? 0f : place[3] * MathF.PI / 180;

        // ---- held: in front of the belly, pointing forward and up out of the fist, the palm in - then the edit
        var spot = shoulder + Chest(new Vector3(outward * 0.12f, -0.62f, 0.5f)) * length;
        var axis = Chest(Vector3.Normalize(new Vector3(0, 0.65f, 0.76f)));
        var palmWay = Chest(new Vector3(-outward, -0.15f, 0));
        palmWay = SafeNormal(palmWay - axis * Vector3.Dot(palmWay, axis), Chest(-Vector3.UnitX * outward));
        // (cupped: the palm under its base, facing along it; the fingers forward and a little in)
        var cupFingers = Chest(new Vector3(-outward * 0.4f, -0.3f, 1f));
        if(cup) {
            palmWay = axis;
            cupFingers = SafeNormal(cupFingers - axis * Vector3.Dot(cupFingers, axis), Chest(Vector3.UnitZ));
            spot = shoulder + Chest(new Vector3(outward * 0.12f, -0.55f, 0.55f)) * length;
        }
        var want = toy.Edit;
        placedHands.EaseEdit(placed, want, Vector3.Transform(spot - shoulder, Quaternion.Inverse(heading)) / MathF.Max(length, .001f));
        // (an elbow set by its own handle, on an older plugin: as they have it)
        placedHands.EaseShare(placed, want.Elbow.LengthSquared() > 4e-4f ? 0 : 1, bodyHelps);
        var edit = placed.Shown;
        spot += Chest(edit.Move) * length;
        var twist = Quaternion.Normalize(heading * edit.Turn * Quaternion.Inverse(heading));
        axis = Vector3.Transform(axis, twist);
        palmWay = Vector3.Transform(palmWay, twist);
        cupFingers = Vector3.Transform(cupFingers, twist);
        var reach = spot - shoulder;
        if(reach.Length() > length * PlacedHands.ReachMost(placed)) spot = shoulder + Vector3.Normalize(reach) * length * PlacedHands.ReachMost(placed);
        // (the fingers' way for that: across the toy, slanted toward the thumb as the shaft grip is)
        Vector3 FingersFor(Vector3 a, Vector3 palm) {
            if(cup) return SafeNormal(cupFingers - a * Vector3.Dot(cupFingers, a), Chest(Vector3.UnitZ));
            var cross = SafeNormal(Vector3.Cross(a, palm) * outward, Chest(Vector3.UnitZ));
            return SafeNormal(cross * MathF.Cos(slant) + a * MathF.Sin(slant), cross);
        }
        // (where the grip is for a wrist there - and the wrist for a grip there)
        var outOfPalm = cup ? handLength * place[1] + def.Bottom * lenM : handLength * place[1] + def.Radius * widM;
        Vector3 GripFrom(Vector3 wrist, Vector3 a, Vector3 palm) => wrist + FingersFor(a, palm) * (handLength * place[0]) + palm * outOfPalm;
        Vector3 WristFor(Vector3 grip, Vector3 a, Vector3 palm) => grip - FingersFor(a, palm) * (handLength * place[0]) - palm * outOfPalm;
        var gripHeld = GripFrom(spot, axis, palmWay);
        // (the part that goes for a spot, as held: the tip - the double's either end; the wand's head; the sleeve's opening)
        Vector3 Lead(float end) => def.Form switch {
            ToyForm.Wand => gripHeld + axis * ((def.HeadAt - zHand) * lenM),
            ToyForm.Sleeve => gripHeld - axis * ((def.Tip / 2) * lenM),
            ToyForm.Double => gripHeld + axis * (end * def.Tip * lenM),
            _ => gripHeld + axis * ((def.Tip - zHand) * lenM),
        };

        // ---- the spot. Yours, in motion: the nearest to the toy as held (kept till it's far); by hand: the opening it's put
        // to - in and out as you move it. A pair's: as sent
        var wand = def.Form == ToyForm.Wand;
        var inHand = cup ? def.HandAt * lenM : halfHand;   // (past the grip, still in the hand)
        var free = MathF.Max(0.02f, (def.Form == ToyForm.Double ? def.Tip : def.Tip - zHand) * lenM - inHand);   // (what sticks out of it)
        if(!mine) {
            var said = !wand && (toy.Target != 0 || toy.Fixed) && run.Rise.At > .92f;   // (up there first)
            run.Engaged = said;
            if(said) {   // (none any more: let go of once it's eased out, below)
                run.Target = toy.Target;
                run.Spot = toy.Spot;
                run.End = toy.End < 0 ? -1 : 1;
                run.Fixed = toy.Fixed;
                run.FixedAt = toy.FixedAt;
                run.FixedWay = toy.FixedWay;
            }
        } else {
            run.Fixed = false;
            var gone = run.Target != 0 && (!Presence.Has(run.Target) || !ToyTargetStill(toyTargetsNow, run.Target, run.Spot));
            if(wand || gone) { run.Engaged = false; run.Target = 0; run.Spot = -1; }
            else if(run.Leaving || run.Rise.At <= .92f) run.Engaged = false;
            else if(toy.Motion) {
                if(run.Target != 0 && ToySpotDistance(run.Target, run.Spot, worldOf(Lead(run.End))) > ToyLetGo) { run.Target = 0; run.Spot = -1; }
                if(run.Target == 0) {
                    var best = ToyNear;
                    foreach(var (who, which) in toyTargetsNow) {
                        if(!ToyGoesIn(def, which)) continue;
                        for(var end = 1; end >= (def.Form == ToyForm.Double ? -1 : 1); end -= 2) {
                            var far = ToySpotDistance(who, which, worldOf(Lead(end)));
                            if(far < best) { best = far; run.Target = who; run.Spot = which; run.End = end; }
                        }
                    }
                }
                run.Engaged = run.Target != 0;
            } else run.Engaged = ToyByHand(toyTargetsNow, run, def, run.Engaged, gripHeld, axis, inHand, free, modelOf);
        }
        run.HandIn = Math.Clamp(run.HandIn + dt / 0.18f * (run.Engaged ? 1 : -1), 0f, 1f);
        if(!run.Engaged && run.HandIn <= 0f && run.Weight <= 0f) { run.Target = 0; run.Spot = -1; run.Fixed = false; }
        var lead = def.Form == ToyForm.Double && run.End < 0 ? -1f : 1f;
        var going = toy.Motion && run.Engaged && ToyGoesIn(def, run.Spot);
        if(going && run.Weight <= 0f) run.Phase = 0;
        run.GripHeld = gripHeld;
        run.DepthSpan = 0f;
        run.WasAtBase = run.AtBase;
        run.Weight = Math.Clamp(run.Weight + dt / 0.6f * (going ? 1 : -1), 0f, 1f);
        Vector3 gripWant = default, axisWant = default;
        var haveWant = false;
        run.Shaft = null;
        run.AtBase = false;
        run.WantInside = float.NaN;
        var shallow = Math.Clamp(MathF.Min(toy.DepthMin, toy.DepthMax), 0f, 1f);
        var deep = Math.Clamp(MathF.Max(toy.DepthMin, toy.DepthMax), 0.05f, 1f);
        if(run.Weight > 0f && going) {
            var pattern = def.Form == ToyForm.Wand ? 0 : toy.Pattern;
            ToyMaths.ToyStroke(pattern, run.Phase, out var pace);
            if(run.WasAtBase) pace *= 0.45f;   // (the sleeve down at the base: it stays there a while)
            run.Phase += dt * toy.Speed / 60.0 * run.Weight * pace * others.SoloStrokeSpeed(run.Target);   // (the one it's in building to a climax: quicker)
            var x = ToyMaths.ToyStroke(pattern, run.Phase, out _);           // (0 the shallow end, 1 the deep end)
            // (...coming: pushed in deep and held, in again on each wave)
            var holding = ToyClimaxHold(run.Target, out var heldAt);
            run.ClimaxHold += ((holding ? 1f : 0f) - run.ClimaxHold) * MathF.Min(1f, dt * 5f);
            if(run.ClimaxHold > 0.001f) x += ((holding ? heldAt : 0.85f) - x) * run.ClimaxHold;
            var depthNow = shallow + (deep - shallow) * x;         // (how far in this moment: between the two depths)
            if(run.Spot == ToySpotShaft) {
                if(run.Target != 0 && ShaftLineWorld(run.Target, out var line, out var shaftRadius) && Root(run.Target, out _, out var theirTurn, out var theirScale)) {
                    var shaftLength = LineLength(line);
                    if(def.Form == ToyForm.Sleeve) {
                        // (down the shaft from its tip and back: at the deep end the tip comes out the far end)
                        // (deep past the base: it's down at the base - and stays a moment)
                        var travel = (shaftLength - 0.012f) * depthNow * 1.5f;
                        run.AtBase = travel >= shaftLength - 0.042f;
                        var sleeve = def.Tip * lenM * holderScale;
                        var at = SleeveOpening(shaftLength, travel);
                        run.Shaft = line;
                        run.ShaftRadius = shaftRadius;
                        run.SleeveAt = at;
                        LineAt(line, at + sleeve / 2, out var middle, out var dir);
                        gripWant = modelOf(middle);
                        axisWant = SafeNormal(modelOf(middle + dir) - gripWant, axis);
                        haveWant = true;
                        if(mine) myToyPick[side] = (run.Target, ToySpotShaft, 1, line[^1], dir);
                    } else {
                        // (the wand: its head pressed up under the shaft, just below its head - rubbed up and down it)
                        var rub = MathF.Sin((float)(run.Phase * Math.PI * 2)) * 0.008f * theirScale.Y;
                        LineAt(line, Math.Clamp(shaftLength - 0.03f * theirScale.Y + rub, 0.01f, shaftLength), out var on, out var along);
                        var under = Vector3.Transform(-Vector3.UnitY, theirTurn) + Vector3.Transform(-Vector3.UnitZ, theirTurn) * 0.6f;
                        under = SafeNormal(under - along * Vector3.Dot(under, along), SafeNormal(Vector3.Cross(along, Vector3.UnitX), -Vector3.UnitY));
                        var headW = on + under * (shaftRadius + def.HeadRadius * widM * holderScale * (0.92f - 0.12f * x));
                        var head = modelOf(headW);
                        var toShaft = SafeNormal(modelOf(on) - head, axis);
                        var comeFrom = SafeNormal(head - gripHeld, toShaft);
                        axisWant = SafeNormal(toShaft * 0.7f + comeFrom * 0.3f, toShaft);
                        gripWant = head - axisWant * ((def.HeadAt - zHand) * lenM);
                        haveWant = true;
                        run.Pressing = run.Weight > 0.5f;
                        run.PressWay = -under;
                        if(mine) myToyPick[side] = (run.Target, ToySpotShaft, 1, line[^1], along);
                    }
                }
            } else if(ToySpotWorld(run, out var entryW, out var wayW, out _, out _)) {
                var entry = modelOf(entryW);
                var wayIn = SafeNormal(modelOf(entryW + wayW) - entry, axis);
                var comeFrom = SafeNormal(entry - gripHeld, SafeNormal(entry - shoulder, Chest(Vector3.UnitZ)));
                if(def.Form == ToyForm.Wand) {
                    // (the head resting on it from outside - never in: rubbing round in small circles, pressing a little and easing off)
                    axisWant = SafeNormal(wayIn * 0.55f + comeFrom * 0.45f, comeFrom);
                    var p1 = SafeNormal(Vector3.Cross(wayIn, Vector3.UnitY), Vector3.UnitX);
                    var p2 = Vector3.Cross(wayIn, p1);
                    var phase = (float)(run.Phase * Math.PI * 2);
                    var head = entry - wayIn * (def.HeadRadius * widM + 0.008f - 0.003f * x) + (p1 * MathF.Cos(phase * 0.5f) + p2 * MathF.Sin(phase * 0.5f)) * (0.006f * widM);
                    gripWant = head - axisWant * ((def.HeadAt - zHand) * lenM);
                    run.Pressing = run.Weight > 0.5f;
                    run.PressWay = wayW;
                } else {
                    // (it goes in from wherever the hand's been put, pointing at the spot - and the hand turned from there bends
                    // it. An older plugin's: curved from the way it's held, by its Arch)
                    var most = MathF.Max(0.02f, free - 0.012f * lenM) * (run.Spot == 2 ? 0.6f : 1f);
                    var depth = -0.03f * lenM + (most + 0.03f * lenM) * depthNow;
                    var outside = MathF.Max(0.004f, free - depth);
                    var held = SafeNormal(axis * lead, wayIn);
                    Vector3 approach, aim;
                    if(toy.Arch > 1f) (approach, aim) = ToyAim(entry - gripHeld, wayIn, twist, outside / (def.Radius * widM * 2.1f));
                    else {
                        var fromWay = entry - gripHeld - held * inHand;
                        approach = TurnWithin(fromWay.LengthSquared() > 0.0004f ? Vector3.Normalize(fromWay) : wayIn, wayIn, ToyApproachMost);
                        aim = TurnWithin(TurnWithin(held, wayIn, Math.Clamp(toy.Arch, 0f, 1f) * ToyArcMost), approach, ToyLeaveMost);   // (never leaving the hand away from the spot: no loop)
                    }
                    run.WantInside = depth * holderScale;
                    var chord = outside / ToyCurveRatio(aim, wayIn, approach);   // (the curve's ends this far apart, for that much of it outside)
                    axisWant = aim;
                    gripWant = entry - approach * chord - aim * inHand;
                    // (for the handle: the line it was put on - not the one it's brought to, nearly all of it in)
                    run.Approach = TurnWithin(SafeNormal(entry - gripHeld, wayIn), wayIn, ToyRound);
                    run.GripNow = entry - run.Approach * Vector3.Distance(entry, gripWant);
                    run.DepthSpan = most + 0.03f * lenM;
                }
                haveWant = true;
                if(mine) myToyPick[side] = (run.Target, run.Spot, (int)lead, entryW, wayW);
            }
        }
        if(mine && !haveWant)
            myToyPick[side] = run.Engaged && ToySpotWorld(run, out var byHandAt, out var byHandWay, out _, out _) ? (run.Target, run.Spot, (int)lead, byHandAt, byHandWay) : default;
        // (stopped: the hand eased back to where it was put, not there at once)
        if(haveWant) { run.GripOwn = Vector3.Transform(gripWant - shoulder, Quaternion.Inverse(heading)); run.AimOwn = Vector3.Transform(axisWant, Quaternion.Inverse(heading)); run.WantKnown = true; }
        else if(run.Weight > 0f && run.WantKnown) { gripWant = shoulder + Chest(run.GripOwn); axisWant = Chest(run.AimOwn); haveWant = true; }
        else run.WantKnown = false;
        if(haveWant) {
            var turnTo = FromTo(axis * lead, axisWant);
            var w = SmoothStep(run.Weight);
            var part = Quaternion.Slerp(Quaternion.Identity, turnTo, w);
            var axisNow = Vector3.Transform(axis, turnTo);
            var palmNow = Vector3.Transform(palmWay, turnTo);
            var spotWant = WristFor(gripWant, axisNow, palmNow);
            spot = Vector3.Lerp(spot, spotWant, w);
            axis = Vector3.Transform(axis, part);
            palmWay = Vector3.Transform(palmWay, part);
            cupFingers = Vector3.Transform(cupFingers, part);
            reach = spot - shoulder;
            if(reach.Length() > length * 0.99f) spot = shoulder + Vector3.Normalize(reach) * length * 0.99f;
        }

        // ---- the arm reaching it: the elbow, the collarbone and the upper body as they go for a hand there
        var arm = placed.Share <= 0 ? null : placedHands.PlaceHand(placed, body, shoulder, spot, FingersFor(axis, palmWay), palmWay, heading, length, outward, mine && run.Weight <= 0f);
        var share = arm != null ? placed.Share : 0;
        if(arm is { } goes && bodyTurns && placed.Body > 0) bodyTurned = handPoser.TurnUpperBody(actor, body, pose, heading, goes.Body * (placed.Body * risen), outward, starts, touched);
        // (the little it moves by itself, while it's only held: on top of where it's been put - that's where the handle stays)
        var putAt = spot;
        var loose = risen * (1 - SmoothStep(run.Weight)) * (1 - SmoothStep(run.HandIn)) * (wand ? .5f : 1);
        if(length > .01f && Root(actor, out var standsAt, out var standsTurn, out var standsScale)) {
            var bodyWay = Quaternion.Inverse(heading);
            var (move, turned) = run.Life.Step(MathF.Min(dt, .1f), loose, (uint)(80 + side), toy.Edit, (standsAt + Vector3.Transform(shoulder * standsScale, standsTurn)) * (HandPlace.Arm / (length * MathF.Max(standsScale.Y, .05f))),
                Quaternion.Normalize(standsTurn * heading), Vector3.Transform(animated, bodyWay) * (HandPlace.Arm / length), outward, false, others.RpClock());
            spot += Chest(move * length);
            reach = spot - shoulder;
            if(reach.Length() > length * 0.99f) spot = shoulder + Vector3.Normalize(reach) * length * 0.99f;
            var by = Quaternion.Normalize(heading * turned * bodyWay);
            (axis, palmWay, cupFingers) = (Vector3.Transform(axis, by), Vector3.Transform(palmWay, by), Vector3.Transform(cupFingers, by));
        }
        if(run.Over < 1) {
            run.Over = MathF.Min(1, run.Over + dt / .42f);
            var over = SmoothStep(run.Over);
            spot = Vector3.Lerp(shoulder + Chest(run.From.Wrist) * length, spot, over);
            var back = Quaternion.Slerp(Quaternion.Normalize(heading * run.From.Hand * Quaternion.Inverse(RpFrame(FingersFor(axis, palmWay), palmWay))), Quaternion.Identity, over);
            (axis, palmWay, cupFingers) = (Vector3.Transform(axis, back), Vector3.Transform(palmWay, back), Vector3.Transform(cupFingers, back));
        }
        var local = Vector3.Transform(spot - shoulder, Quaternion.Inverse(heading)) / MathF.Max(length, .001f);
        run.GizmoHeading = heading;
        run.GizmoLength = length;
        run.GizmoFrame = renderFrame;
        var pole = Chest(new Vector3(outward * 0.6f, -1f, -0.18f));
        if(edit.Elbow != Vector3.Zero) pole = SafeNormal(pole, Chest(-Vector3.UnitY)) + Chest(edit.Elbow);
        if(top != upper && Read(pose, top, out var collar, out _)) {
            var swing = SignShoulder(local.Y, local.Z, outward, false);
            if(arm is { } lifts) swing = Quaternion.Slerp(swing, lifts.Collar, share);
            var frame = Quaternion.Normalize(bodyTurned * heading);
            RotateSubtree(body, pose, top, collar, frame * swing * Quaternion.Inverse(frame), touched);
        }
        if(Read(pose, upper, out var lifted, out _)) shoulder = lifted;
        if(arm is { } bends) pole = PlacedHands.ElbowBetween(pole, bends.Elbow, spot - shoulder, share);
        // (the hand turned: its fingers round the toy, the palm on it)
        var swung = handPoser.PlaceArm(body, pose, side, spot, FingersFor(axis, palmWay), palmWay, pole, edit.Swing, run.Put, touched);
        run.GizmoAt = putAt;
        run.Joints = ArmJointsOf(pose, upper, fore, hand, heading, swung);
        // (the fingers round it: from the grip opened up, each curled in till it touches - round the toy, or up round a base)
        // (the hand's shape for its size - from the tables - then each finger settled onto it: a small touch pass)
        if(!handPoser.TableGrip(actor, body, pose, side, touched, gripDiameter, cup, dt)) handPoser.GripFingersPose(body, pose, side, touched, cup ? 1f : 0.8f);
        if(ToyInHand(body, pose, side, def, lenM, widM, out var lineAt, out var lineWay, out _, out _))
            ToyWrapFingers(body, pose, side, touched, run, cup ? lineAt - lineWay * (def.Bottom * lenM) : lineAt, lineWay,
                cup ? def.Cup * widM : def.Radius * widM, cup ? -0.002f : float.NegativeInfinity, dt, -0.6f, 0.6f);
        // (on its way up, or down)
        if(run.Rise.At < 1) BlendArmRise(body, pose, Subtree(body, pose, top), fore, hand, starts, touched, run.Rise.At);
        // (the toy where this hand holds it, as posed - before Customize+ & co's turns on the arm are undone below, which
        // leaves the bones set so that it's drawn just here; the toy placed from this, it sits in the hand as drawn)
        run.HandKnown = ToyInHand(body, pose, side, def, lenM, widM, out run.HandAt, out run.HandAxis, out run.HandUp, out run.HalfHand);
        if(config.CancelArmChanges && BodyFor(actor).LocalDelta != null && CancelAfterUs(BodyFor(actor), body, pose, upper, hand, out _, fingers: false, share: risen))
            foreach(var index in Subtree(body, pose, upper)) touched.Add(index);
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            others.RememberAfterHands(body, actor, index, start, *bone, touched.Contains(index));
        }
        placedHands.NotePlaced(actor, body, pose, top, touched, bodyTurns);
        return true;
    }

    /// <summary>By hand: the opening your toy's at - the nearest its shaft or its tip is put to, kept while it reaches there and
    /// points anywhere near it. (Model space.)</summary>
    private bool ToyByHand((nint Actor, int Spot)[] toyTargetsNow, ToyboxRun run, ToyDef def, bool had, Vector3 grip, Vector3 axis, float inHand, float free, Func<Vector3, Vector3> modelOf) {
        if(def.Form is not (ToyForm.Single or ToyForm.Double)) return false;
        bool At(nint who, int spot, int end, float room, out float gap) {
            gap = float.MaxValue;
            if(spot is < 0 or > 2 || !spots.World(who, spot, spots.For(who, spot), out var atW, out var wayW)) return false;
            Vector3 at = modelOf(atW), way = SafeNormal(modelOf(atW + wayW) - at, Vector3.UnitZ);
            return ToyReaches(grip + axis * (end * inHand), axis * end, free, at, way, room, out gap);
        }
        if(had) return At(run.Target, run.Spot, run.End, ToyDrop, out _);
        var best = float.MaxValue;
        foreach(var (who, which) in toyTargetsNow) {
            if(!ToyGoesIn(def, which)) continue;
            for(var end = 1; end >= (def.Form == ToyForm.Double ? -1 : 1); end -= 2)
                if(At(who, which, end, ToyCatch, out var gap) && gap < best) (best, run.Target, run.Spot, run.End) = (gap, who, which, end);
        }
        return best < float.MaxValue;
    }

    // ---- the wand: whoever its head is held against - near a pussy, on a shaft, on breasts - feels it, as the toy remote's
    // toys are felt (RemoteToyProps.cs ToyReact): the flesh quivering, the body trembling, moans, the face. Stronger the
    // closer it is and the harder it buzzes.
    private sealed class Wand(ToysOnBodies.ShaftLine shaft, Action<nint, int, double> taken, ToysOnBodies toysOnBodies, HoleSpots spots, Others others) {
        private readonly Dictionary<nint, ToyRun> wandFelt = new();   // (this frame's, by who)
        // (your real toys - Toys.cs: the wand on you, yours on someone - this frame's, and when)
        private volatile float wandToyTaken, wandToyGiven;
        private float wandGivenNow;
        private long wandToyTicks;
        private readonly HashSet<nint> wandOn = ByAddress.Set();                 // (who a wand was on last frame - their reactions' timers kept)
        private const float WandPussyArea = 0.12f, WandShaftArea = 0.03f, WandBreastArea = 0.05f, WandBallArea = 0.035f;   // (metres past the head's edge, a body's size)
        private const float WandBall = 0.022f;   // (a ball's size round its bone)
        private Settings config => others.Settings();
        internal IReadOnlySet<nint> On => wandOn;
        internal long Ticks => System.Threading.Volatile.Read(ref wandToyTicks);
        internal float Taken => wandToyTaken;
        internal float Given => wandToyGiven;

        internal void Failed() {
            wandFelt.Clear();
            wandOn.Clear();
            wandGivenNow = 0f;
        }

        /// <summary>How far a point (world) is off a breast's surface, about: off the line from its bone out to its tip, less
        /// how thick it is round that - measured: off the ball it is (MeasuredParts.cs). False: no breast bone.</summary>
        private unsafe bool BreastGap(nint actor, int side, Vector3 point, out float gap) {
            if(MeasuredBreastGap(actor, side, point, out gap)) return true;
            gap = float.MaxValue;
            var pose = Pose(actor, out _);
            if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
            var body = HandBody(actor);
            var s = SideName[side];
            if(!Read(pose, BoneIndex(body, pose, $"j_mune_{s}"), out var baseAt, out _)) return false;
            var tipAt = Read(pose, BoneIndex(body, pose, $"iv_c_mune_{s}"), out var tip, out _) ? tip : baseAt + Vector3.UnitZ * 0.08f;
            var local = Vector3.Transform(point - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            var thick = Math.Clamp(Vector3.Distance(baseAt, tipAt) * 0.8f, 0.035f, 0.12f);
            gap = (DistanceToSegment(local, baseAt, tipAt) - thick) * MathF.Max(rootScale.Y, 0.3f);
            return float.IsFinite(gap);
        }

        /// <summary>How far a point (world) is off one of the balls, round its bone - measured: off its skin. False: no such bone.</summary>
        private bool BallGap(nint actor, int side, Vector3 point, float body, out float gap) {
            if(MeasuredBreastGap(actor, side, point, out gap, testicle: true)) return true;
            if(!ToyBoneWorld(actor, others.BallBones(side), out var ball)) return false;
            gap = Vector3.Distance(point, ball) - WandBall * body;
            return true;
        }

        /// <summary>A bone (the first of these it has) in the world.</summary>
        private unsafe bool ToyBoneWorld(nint actor, string[] names, out Vector3 world) {
            world = default;
            var pose = Pose(actor, out _);
            if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
            var body = HandBody(actor);
            foreach(var name in names)
                if(Read(pose, BoneIndex(body, pose, name), out var model, out _)) { world = rootAt + Vector3.Transform(model * rootScale, rootTurn); return true; }
            return false;
        }

        /// <summary>(The bone update) a buzzing wand's head (world): who it's on, and how much.</summary>
        internal void WandTouches((nint Actor, int Spot)[] toyTargetsNow, nint holder, bool mine, Vector3 head, float headRadius, float buzz, nint[]? allowed) {
            using var lent = Spare.List(out List<nint> who);
            if(mine) { foreach(var (actor, _) in toyTargetsNow) if(!who.Contains(actor)) who.Add(actor); }
            else if(allowed != null) { foreach(var actor in allowed) if(!who.Contains(actor)) who.Add(actor); }
            foreach(var actor in who) {
                if(!Presence.Has(actor) || DrawnLalafell(actor) || !Root(actor, out _, out _, out var scale)) continue;
                var strength = buzz <= 0.01f ? 0f : Math.Clamp((0.3f + 0.45f * buzz) * ToyClimaxBoost(actor), 0f, 1f);
                var body = MathF.Max(scale.Y, 0.3f);
                var most = 0f;
                var now = clock.Elapsed.TotalSeconds;
                float Near(float distance, float area) => distance <= headRadius ? 1f : Math.Clamp(1f - (distance - headRadius) / (area * body), 0f, 1f);
                // (the pussy: round its opening)
                if(others.Fingered(actor) == true) {
                    var hole = spots.For(actor, 0) is { Set: true } set ? set : DpsDefault(0);
                    if(spots.World(actor, 0, hole, out var entry, out _, out _, out _)) {
                        var near = Near(Vector3.Distance(head, entry), WandPussyArea);
                        if(near > 0.05f) taken(actor, 0, now);
                        most = MathF.Max(most, near);
                    }
                }
                // (a shaft: anywhere along it, off its skin)
                if(PenisShown(actor) == true && shaft(actor, out var line, out var radius)) {
                    var least = float.MaxValue;
                    for(var i = 1; i < line.Count; i++) least = MathF.Min(least, DistanceToSegment(head, line[i - 1], line[i]));
                    var near = Near(least - radius, WandShaftArea);
                    if(near > 0.05f) taken(actor, ToySpotShaft, now);
                    most = MathF.Max(most, near);
                }
                // (breasts: anywhere on them - off each one's surface, and round the nipple)
                for(var side = 0; side < 2; side++) {
                    var near = BreastGap(actor, side, head, out var gap) ? Near(gap, WandBreastArea) : 0f;
                    if(others.NipplePoint(actor, side, out var nipple, out _, false)) near = MathF.Max(near, Near(Vector3.Distance(head, nipple), WandBreastArea));
                    if(near > 0.05f) taken(actor, ToySpotBreasts, now);
                    most = MathF.Max(most, near);
                }
                // (the balls: round each - measured: off its skin)
                if(PenisShown(actor) == true)
                    for(var side = 0; side < 2; side++)
                        if(BallGap(actor, side, head, body, out var off)) {
                            var near = Near(off, WandBallArea);
                            if(near > 0.05f) taken(actor, ToySpotShaft, now);
                            most = MathF.Max(most, near);
                        }
                if(most <= 0.01f) continue;
                if(!wandFelt.TryGetValue(actor, out var felt)) wandFelt[actor] = felt = new ToyRun { Receiver = actor, Shake = ToyShakeOf(actor) };
                felt.Most = MathF.Max(felt.Most, SmoothStep(most) * strength);
                if(mine && actor != holder) wandGivenNow = MathF.Max(wandGivenNow, SmoothStep(most) * strength);
            }
        }


        /// <summary>How hard a toy's felt by one in a climax: more and more as it builds, all of it as they come, little just
        /// after - then back to as it was.</summary>
        private float ToyClimaxBoost(nint actor) {
            var t = others.SoloT(actor);
            if(t < 0) return 1f;
            if(t < SoloBuild) return 1f + 0.6f * SmoothStep((float)(t / SoloBuild));
            if(t < SoloBuild + SoloCome) return 1.6f;
            return others.SoloStrokeSpeed(actor);   // (slow after, back up to as it was)
        }

        /// <summary>(The bone update, after the toys) each one a wand's on, reacting.</summary>
        internal void WandReactions(double now) {
            wandOn.Clear();
            foreach(var felt in wandFelt.Values) {
                if(!Presence.Has(felt.Receiver)) continue;
                wandOn.Add(felt.Receiver);
                toysOnBodies.React(felt, now);
            }
            // (your real toys: the wand on you, yours on someone)
            var self = config.ToysOn ? OwnToys.ToySelf()?.Address ?? 0 : 0;
            wandToyTaken = self != 0 && wandFelt.TryGetValue(self, out var onMe) ? onMe.Most : 0f;
            wandToyGiven = self != 0 ? wandGivenNow : 0f;
            wandGivenNow = 0f;
            System.Threading.Volatile.Write(ref wandToyTicks, clock.ElapsedTicks);
            wandFelt.Clear();
        }

        /// <summary>How hard this one's body trembles with a toy: yours as you've set it (My toys), a pair's as they have.</summary>
        private float ToyShakeOf(nint who) =>
            SelfActor() is { } me && who == me.Address ? (config.RemoteToyShake ? Math.Clamp(config.RemoteToyShakeStrength, 0f, 3f) : 0f)
            : others.RemoteFor(who) is { } r ? others.RemoteShake(r.Uid) : 1f;
    }

    /// <summary>One coming with a toy in them: how deep it's held now (0 the shallow end .. 1 the deep end) - false: not coming.</summary>
    private bool ToyClimaxHold(nint actor, out float hold) {
        hold = 0f;
        var t = others.SoloT(actor);
        var coming = t - SoloBuild;
        if(t < 0 || coming < 0 || coming >= SoloCome) return false;
        var wave = coming > ReceiverBuild ? ReceiverWave(coming - ReceiverBuild) : 0f;
        hold = 0.8f + 0.2f * MathF.Min(1f, wave * 1.3f);
        return true;
    }

    /// <summary>A toy on you now - a Toybox toy in you or on you (yours, a pair's - the wand anywhere), the toy remote's
    /// buzzing on you: the climax heart's out, your climax built up to as by your own hand. OnShaft: on your shaft or balls;
    /// Elsewhere: in you, on your pussy or breasts.</summary>
    internal bool ToyOnMe() => ToyOnMe(out _, out _);

    internal bool ToyOnMe(out bool onShaft, out bool elsewhere) {
        onShaft = elsewhere = false;
        var me = SelfActor()?.Address ?? 0;
        if(me == 0 || SelfLalafell) return false;
        foreach(var (on, spot) in Taken())
            if(on == me && spot != 2) { if(spot == ToySpotShaft) onShaft = true; else elsewhere = true; }
        foreach(var run in others.RemoteRuns()) if(run.Active && run.Receiver == me && run.Most > 0.03f) elsewhere = true;
        return onShaft || elsewhere;
    }

    /// <summary>Where a toy lies in the hand as posed now (model space): its line's point at the hand (a gripped one: the middle
    /// of the grip; a cupped one: its base, z 0), the line's way (base to tip), its top's way. Gripped: across the palm, slanted
    /// toward the thumb as the shaft grip is, the palm on it. Cupped: standing out of the palm, its base on it.</summary>
    private unsafe bool ToyInHand(Body body, hkaPose* pose, int side, ToyDef def, float lenM, float widM, out Vector3 at, out Vector3 axis, out Vector3 up, out float halfHand) {
        at = axis = up = default;
        halfHand = 0.04f;
        var s = SideName[side];
        if(!handPoser.PalmNormal(body, pose, side, out var palmFacing, out var fingers, out var palmCentre)) return false;
        if(!Read(pose, BoneIndex(body, pose, $"j_hito_a_{s}"), out var indexKnuckle, out _) || !Read(pose, BoneIndex(body, pose, $"j_ko_a_{s}"), out var littleKnuckle, out _)) return false;
        var f = SafeNormal(fingers, Vector3.UnitZ);
        var across = indexKnuckle - littleKnuckle;
        halfHand = across.Length() * 0.75f;
        // (where the tables put a thing its size: a cup's flat end - the base's underside - or a bar's middle line)
        if(def.Cup > 0f) {
            if(!handPoser.GripPlace(body, pose, side, 2f * def.Cup * widM, true, out var flatEnd, out axis, out var cupFingers)) return false;
            at = flatEnd + axis * (def.Bottom * lenM);
            up = SafeNormal(cupFingers - axis * Vector3.Dot(cupFingers, axis), Vector3.UnitY);   // (its underside toward the wrist)
            return true;
        }
        if(!handPoser.GripPlace(body, pose, side, 2f * def.Radius * widM, false, out at, out axis, out _)) return false;
        up = SafeNormal(palmFacing - axis * Vector3.Dot(palmFacing, axis), Vector3.UnitY);
        return true;
    }

    /// <summary>The sleeve stretched over a shaft: how much wider it is where the hand holds it (1: as it is).</summary>
    private static float ToySwell(ToyDef def, ToyboxRun run) =>
        def.Form == ToyForm.Sleeve && run.Expand is { Length: > 0 } ex && float.IsFinite(ex[ex.Length / 2]) ? Math.Clamp(ex[ex.Length / 2], 1f, 4f) : 1f;

    /// <summary>Each finger curled in (both its joints together, toward the palm) till it just touches the toy - a round bar:
    /// a line, its radius; from `from` along it on (a cupped base: only above the palm). Eased over a few frames.</summary>
    private unsafe void ToyWrapFingers(Body body, hkaPose* pose, int side, HashSet<int> touched, ToyboxRun run, Vector3 lineAt, Vector3 lineWay, float radius, float from, float dt,
        float curlLo = -0.5f, float curlHi = 1.9f) {
        if(!handPoser.HandFrame(body, pose, side, out var f, out var n, out _)) return;
        var hinge = SafeNormal(Vector3.Cross(f, n), Vector3.UnitX);   // (turning round it takes the fingers toward the palm side)
        var s = SideName[side];
        run.Curl ??= new float[ToyFingers.Length];
        // (which way curls them in: toward the palm side - checked on the middle finger, in case this hand's mirrored)
        {
            int a0 = BoneIndex(body, pose, $"j_naka_a_{s}"), b0 = BoneIndex(body, pose, $"j_naka_b_{s}");
            if(a0 >= 0 && b0 >= 0 && Read(pose, a0, out var pa0, out _) && Read(pose, b0, out var before, out _)) {
                RotateSubtree(body, pose, a0, pa0, Quaternion.CreateFromAxisAngle(hinge, 0.3f), touched);
                if(Read(pose, b0, out var after, out _) && Vector3.Dot(after - before, n) < 0f) hinge = -hinge;
                if(Read(pose, a0, out pa0, out _)) RotateSubtree(body, pose, a0, pa0, Quaternion.CreateFromAxisAngle(SafeNormal(Vector3.Cross(f, n), Vector3.UnitX), -0.3f), touched);
            }
        }
        const float Thick = 0.0075f;   // (a finger's half thickness)
        for(var d = 0; d < ToyFingers.Length; d++) {
            int a = BoneIndex(body, pose, $"j_{ToyFingers[d]}_a_{s}"), b = BoneIndex(body, pose, $"j_{ToyFingers[d]}_b_{s}"), c = BoneIndex(body, pose, $"iv_{ToyFingers[d]}_c_{s}");
            if(a < 0 || b < 0) continue;
            void Curl(float angle) {
                if(!Read(pose, a, out var pa, out _)) return;
                RotateSubtree(body, pose, a, pa, Quaternion.CreateFromAxisAngle(hinge, angle * 0.45f), touched);
                if(Read(pose, b, out var pb, out _)) RotateSubtree(body, pose, b, pb, Quaternion.CreateFromAxisAngle(hinge, angle * 0.55f), touched);
            }
            void Uncurl(float angle) {
                if(Read(pose, b, out var pb, out _)) RotateSubtree(body, pose, b, pb, Quaternion.CreateFromAxisAngle(hinge, -angle * 0.55f), touched);
                if(Read(pose, a, out var pa, out _)) RotateSubtree(body, pose, a, pa, Quaternion.CreateFromAxisAngle(hinge, -angle * 0.45f), touched);
            }
            float Clearance() {
                if(!Read(pose, a, out var pa, out _) || !Read(pose, b, out var pb, out _)) return 1f;
                var pc = c >= 0 && Read(pose, c, out var got, out _) ? got : pb + (pb - pa) * 0.6f;
                var tip = pc + (pc - pb) * 0.8f;
                var least = 1f;
                foreach(var p in stackalloc[] { Vector3.Lerp(pa, pb, 0.5f), pb, Vector3.Lerp(pb, pc, 0.5f), pc, Vector3.Lerp(pc, tip, 0.5f), tip }) {
                    var w = p - lineAt;
                    var along = Vector3.Dot(w, lineWay);
                    if(along < from) continue;
                    least = MathF.Min(least, (w - lineWay * along).Length() - radius - Thick);
                }
                return least;
            }
            // (the most it can curl and stay clear of it)
            float lo = curlLo, hi = curlHi;
            Curl(lo);
            var clearOpen = Clearance();
            Uncurl(lo);
            float want;
            if(clearOpen < 0f) want = lo;
            else {
                Curl(hi);
                var clearShut = Clearance();
                Uncurl(hi);
                if(clearShut >= 0f) want = hi;
                else {
                    for(var step = 0; step < 7; step++) {
                        var mid = 0.5f * (lo + hi);
                        Curl(mid);
                        var clear = Clearance();
                        Uncurl(mid);
                        if(clear >= 0f) lo = mid; else hi = mid;
                    }
                    want = lo;
                }
            }
            var had = run.Curl[d];
            run.Curl[d] = dt <= 0f || !float.IsFinite(had) ? want : had + (want - had) * Math.Clamp(dt * 16f, 0f, 1f);
            Curl(run.Curl[d]);
        }
    }

    /// <summary>How far a spot is from a point (world): a hole's opening, a shaft's tip.</summary>
    private float ToySpotDistance(nint who, int which, Vector3 from) {
        if(which == ToySpotShaft) return ShaftLineWorld(who, out var line, out _) ? Vector3.Distance(line[^1], from) : float.MaxValue;
        return spots.World(who, which, spots.For(who, which), out var at, out _) ? Vector3.Distance(at, from) : float.MaxValue;
    }

    /// <summary>(The bone update) one of the spots yours may go for still.</summary>
    private static bool ToyTargetStill((nint Actor, int Spot)[] toyTargetsNow, nint who, int which) {
        foreach(var (actor, spot) in toyTargetsNow) if(actor == who && spot == which) return true;
        return false;
    }
}
