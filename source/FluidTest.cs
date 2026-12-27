using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The fluids demo (DPS dev window, /slappy squirt, /slappy milk): on your screen only, to see the new models in game.
//  - squirting: gushes out of the pussy's opening (its hole set up in Configure Holes) - a spray of thin jets arcing
//    forward and down, and drops thrown off them, splashing on the floor (LeashFiles/m8146b0001_squirt.mdl: 128 drops
//    drawn out behind, 12 round jets of five bones each);
//  - lactating: both nipples squeezed in a rhythm - fine streams fanning out of each, and tiny drops (…_milk.mdl: 108
//    drops, 16 streams of five bones).
// Each a stand-in of the plugin's own on the cum skeleton. A jet's five bones lie along the arc its fluid flies - the
// fluid that left 0, 1, 2.. steps ago - so it grows out of the opening when it starts and comes away from it when it stops.
internal sealed partial class Jets(Settings mainConfig, ActorSettings whose, Scene scene, HoleSpots holeSpots, TestToy testToy,
    FluidPick pick, PropModels propModels, Puddles puddles, Dictionary<string, RemotePlayer> remotes, Jets.Needs needs) {
    internal sealed class Needs {
        internal delegate bool Hole(nint actor, CageSetup cage, bool drip, out Vector3 at, out Vector3 dir);
        internal delegate ReadOnlySpan<(nint Actor, int Spot)> ToysTaken();
        internal delegate ReadOnlySpan<(nint From, nint On)> GrabsNow();
        internal required Func<nint, Settings> SettingsFor { get; init; }
        internal required Func<nint, RemotePlayer?> RemoteFor { get; init; }
        internal required Func<bool> SceneMode { get; init; }
        internal required Func<nint, bool> IsActor { get; init; }
        internal required Func<nint, bool> PosedPairOrSelf { get; init; }
        internal required GrabsNow Grabs { get; init; }
        internal required Func<nint, bool> GrabbedTitsNow { get; init; }
        internal required Func<nint, bool> FingeredInWords { get; init; }
        internal required Func<nint, nint, int, bool> HandFingers { get; init; }
        internal required Func<nint, bool> OralLickOf { get; init; }
        internal required ToysTaken ToyboxTaken { get; init; }
        internal required Func<nint, int> CageSquirtMode { get; init; }
        internal required Func<nint, CageSetup?> CageOf { get; init; }
        internal required Hole CageHole { get; init; }
        internal required KeptDrawing.Needs.StandIn StandInFor { get; init; }
        internal required Func<bool> DevOpen { get; init; }
        internal required Action<List<nint>> AddLegMeasures { get; init; }
        internal required Func<nint, bool> MeasureLegs { get; init; }
        internal required Action<List<nint>> PreviewMeasures { get; init; }
    }

    internal const string SquirtType = "squirt", MilkType = "milk";

    private sealed class FluidDrop {
        public bool On, Down;
        public Vector3 At, Speed;
        public float Size, Floor;
        public double Since;
        public double HangUntil;   // (a drip: hanging at the opening, growing, till then - then it falls)
        public int Source;
    }

    private sealed class FluidJet {
        public double Start = -100, Stop = -100;   // (it flows between these)
        public Vector3 Aim;                        // (off the source's way: its own)
        public float Speed, Width;
        public int Source;
    }

    // (a stream: one jet of fluid from the opening to where it lands - its length made of several of the model's jets,
    // end to end: the first the fluid of its first moments out, the next the fluid older than that...)

    private sealed class FluidRun {
        public readonly string Type;
        public readonly nint Slot;
        public readonly int Drops, Jets, JetBase;
        public readonly FluidDrop[] DropList;
        public readonly FluidJet[] JetList;
        public double Start = -100, Until = -100, LastAt, NextDrop, DripUntil = -100, NextDrip;
        public bool Burst;   // (squirting with something in the pussy: bursting out round it in drops, no stream)
        public bool Steady;  // (dripping on and on - a titjob, fingered a while: a drop every so often, not slowing)
        public float Strength;   // (eased: how hard it's coming now)
        public int Streams => Jets / Segments;
        public readonly int Segments = 4;
        public readonly float[] Floor = new float[2];
        public double FloorAt = -100;
        // (milked by hand - MilkKey.cs: till when; which nipples (1 left, 2 right - 3: both, as ever); the frame it was last
        // asked; and till when a squirt of its own - both nipples - is going)
        public double HandUntil = -100, FullUntil = -100;
        public int Sides = 3, HandFrame = -1;
        public nint Who;   // (whose: 0 yours - else a pair's, shown here as they sent it)
        public FluidRun(string type, nint slot, int drops, int jets, nint who = 0) {
            Type = type; Slot = slot; Drops = drops; Jets = jets; JetBase = drops; Who = who;
            DropList = new FluidDrop[drops]; for(var i = 0; i < drops; i++) DropList[i] = new FluidDrop();
            JetList = new FluidJet[jets]; for(var i = 0; i < jets; i++) JetList[i] = new FluidJet();
        }
        public bool Flowing(double now) => now < Until;
        public bool Busy(double now) {
            if(Flowing(now) || now < DripUntil) return true;
            foreach(var d in DropList) if(d.On) return true;
            foreach(var j in JetList) if(now - j.Stop < 1.0) return true;
            return false;
        }
    }

    /// <summary>How someone's liquids look and go: their spots, thickness, aim, power - yours from your settings, a pair's
    /// as they sent them.</summary>
    internal sealed class FluidLook {
        public bool SquirtSet, MilkSet;
        public Vector3 SquirtSpot, MilkSpot;
        public float SquirtThick = 1f, MilkThick = 1f, SquirtAim, MilkAim, SquirtSide, MilkSide, SquirtPower = 1f, MilkPower = 1f;
    }

    private FluidLook FluidLookOf(nint who) {
        if(who == (SelfActor()?.Address ?? 0)) return FluidLookFrom(needs.SettingsFor(who));   // (yours - or, posed as an actor with its own, those)
        if(FluidActor(who)) return FluidLookFrom(needs.SettingsFor(who));   // (an actor of yours: its own settings)
        return needs.RemoteFor(who)?.Liquids.Fluids ?? new FluidLook();
    }

    private static FluidLook FluidLookFrom(Settings c) {
        {
            return new FluidLook {
                SquirtSet = c.SquirtSpotSet, MilkSet = c.MilkSpotSet, SquirtSpot = c.SquirtSpot, MilkSpot = c.MilkSpot,
                SquirtThick = c.SquirtThickness, MilkThick = c.MilkThickness, SquirtAim = c.SquirtAim, MilkAim = c.MilkAim,
                SquirtSide = c.SquirtAimSide, MilkSide = c.MilkAimSide, SquirtPower = c.SquirtPower, MilkPower = c.MilkPower,
            };
        }
    }

    private const float FluidSeenWithin = 8f;   // (m: someone else's liquids shown only this near you)

    private readonly Random fluidRandom = new();
    private static readonly Vector3 SquirtColour = new(0.5f, 0.56f, 0.64f), MilkColour = new(1f, 1f, 0.98f);   // (squirting dark: its glow its colour - light, it glowed white)

    private bool squirtLoop, milkLoop;
    internal bool JetLoop(bool milk) => milk ? milkLoop : squirtLoop;
    internal void LoopJet(bool milk, bool on) { if(milk) milkLoop = on; else squirtLoop = on; }

    internal bool JetsBusy {
        get {
            var now = clock.Elapsed.TotalSeconds;
            return fluidRuns.TryGetValue(0, out var runs) && (runs.Squirt.Busy(now) || runs.Milk.Busy(now));
        }
    }

    internal bool JetFlowing(nint who, bool milk, double now) => fluidRuns.TryGetValue(who, out var runs) && (milk ? runs.Milk : runs.Squirt).Flowing(now);

    /// <summary>Yours (0) or an actor's. A pair's starts when they say so.</summary>
    internal bool StartJet(nint who, bool milk) {
        if(!mainConfig.CumOn || (who == 0 ? SelfLalafell : !FluidActor(who))) return false;
        if(!milk) {
            var actor = who != 0 ? who : SelfActor()?.Address ?? 0;
            var caged = who == 0 && actor != 0 && needs.CageSquirtMode(actor) != 0;   // (in a cage set to squirt: out of its hole)
            if(!caged && !needs.SettingsFor(actor).SquirtSpotSet && holeSpots.For(actor, 0) is not { Set: true }) return false;
        }
        RunStart(who, milk);
        if(who == 0) { if(milk) milkSent++; else squirtSent++; }   // (only yours sent)
        return true;
    }

    private void RunStart(nint who, bool milk) {
        var runs = FluidRunsOf(who);
        var run = milk ? runs.Milk : runs.Squirt;
        var now = clock.Elapsed.TotalSeconds;
        run.Start = now;
        run.Until = now + (run.Type == SquirtType ? 3.4 : 4.6);
        run.DripUntil = run.Until + (run.Type == SquirtType ? 5 : 7);
        run.FloorAt = -100;
        run.FullUntil = run.Until;
        run.Sides = 3;
    }

    internal void FluidStop() {
        squirtLoop = milkLoop = false;
        if(!fluidRuns.TryGetValue(0, out var runs)) return;
        var now = clock.Elapsed.TotalSeconds;
        Stop(runs.Squirt);
        Stop(runs.Milk);
        void Stop(FluidRun run) {
            run.Until = Math.Min(run.Until, now);
            run.DripUntil = Math.Min(run.DripUntil, now);
            foreach(var j in run.JetList) if(j.Stop > now) j.Stop = now;
        }
    }

    // (a squeeze every so long, s - milk coming for this much of it)
    internal const double MilkHandEvery = 0.95, MilkHandFlow = 0.7;

    /// <summary>Milk out of these breasts for the next moment - called again each frame it's to go on.</summary>
    internal void MilkByHand(nint who, int sides) {
        var run = FluidRunsOf(who).Milk;
        var now = clock.Elapsed.TotalSeconds;
        var going = now < run.HandUntil;
        if(!going && !run.Flowing(now)) { run.Start = now; run.FloorAt = -100; }
        // (a squirt of its own going - a climax's: both, as that has them)
        run.Sides = now < run.FullUntil ? 3 : going && run.HandFrame == renderFrame ? run.Sides | (sides & 3) : sides & 3;
        run.HandFrame = renderFrame;
        run.HandUntil = now + 0.3;
        run.Until = Math.Max(run.Until, run.HandUntil);
        run.DripUntil = Math.Max(run.DripUntil, run.Until + 3);
    }

    private double squirtPendingAt = -1, milkPendingAt = -1;   // (asked by a climax: started then)

    /// <summary>Coming in a cage set to squirt: it squirts out of the hole (once - not again if it's going).</summary>
    internal void CageSquirtStart(double delay) {
        var at = clock.Elapsed.TotalSeconds + delay;
        if(!JetFlowing(0, false, at - delay) && squirtPendingAt < 0) squirtPendingAt = at;
    }

    /// <summary>Yours at the climax's peak, once each, whichever way it came.</summary>
    internal void FluidsOnClimax(double delay, bool fromHeartButton) {
        if(SelfLalafell || !mainConfig.CumOn || SelfActor() is not { } me) return;
        var at = clock.Elapsed.TotalSeconds + delay;
        var s = needs.SettingsFor(me.Address);
        if(s.SquirtOnClimax && needs.FingeredInWords(me.Address) && !JetFlowing(0, false, at - delay) && squirtPendingAt < 0) squirtPendingAt = at;
        // (milk: with coming as it builds, or together - not from the heart's Cum / Squirt: there it's its own button, Shoot milk)
        if(s.LactateOnClimax && !fromHeartButton && !JetFlowing(0, true, at - delay) && milkPendingAt < 0) milkPendingAt = at;
    }

    private double pussyFingeredSince = -1, dpsMilkSince = -1;

    /// <summary>Your mouth, anus or pussy in use - or your penis.</summary>
    private bool InOwnDps(nint me) => scene.Dps.Gives(me) || scene.Dps.Takes(me, 0) || scene.Dps.Takes(me, 1) || scene.Dps.Takes(me, 2);

    /// <summary>A shaft between your breasts.</summary>
    private bool TakingTits(nint me) {
        if(needs.GrabbedTitsNow(me)) return true;   // (hands on them by Grab Tits: as a titjob)
        return scene.Dps.Takes(me, DpsTits);
    }

    /// <summary>Fingers in your pussy - anyone's, yours.</summary>
    private bool PussyFingered(nint me) {
        foreach(var (from, on, which, _) in scene.Dps) if(from == me && DpsLink.Hand(which) && needs.HandFingers(from, on, which) && !scene.Dps.Anal(from, on, which)) return true;
        return false;
    }

    /// <summary>A pussy to squirt from: a female body (or fingered as set), not a Lalafell.</summary>
    internal bool MeHasPussy => SelfActor() is { } me && needs.FingeredInWords(me.Address);

    /// <summary>(The bone update) your starts and steady drips, before the Milk key adds its own.</summary>
    internal void PrepareJets() {
        var (squirtRun, milkRun) = FluidRunsOf(0);
        var t = clock.Elapsed.TotalSeconds;
        if(squirtPendingAt >= 0 && t >= squirtPendingAt) { squirtPendingAt = -1; StartJet(0, milk: false); }
        if(milkPendingAt >= 0 && t >= milkPendingAt) { milkPendingAt = -1; StartJet(0, milk: true); }
        // (dripping on and on: milk while your breasts are round a shaft; your pussy once fingered half a minute)
        var me = SelfActor()?.Address ?? 0;
        var s = needs.SettingsFor(me);
        var ok = me != 0 && whose.Yours().Enabled && mainConfig.CumOn && !SelfLalafell;
        var titjob = ok && s.MilkDrips && TakingTits(me);
        var inDps = ok && s.MilkDripsDps && InOwnDps(me);
        if(!inDps) dpsMilkSince = -1;
        else if(dpsMilkSince < 0) dpsMilkSince = t;
        milkRun.Steady = titjob || (inDps && t - dpsMilkSince >= 30);
        if(milkRun.Steady) milkRun.DripUntil = Math.Max(milkRun.DripUntil, t + 0.5);
        var fingered = ok && s.PussyDrips && MeHasPussy && PussyFingered(me);
        if(!fingered) pussyFingeredSince = -1;
        else if(pussyFingeredSince < 0) pussyFingeredSince = t;
        squirtRun.Steady = fingered && t - pussyFingeredSince >= 30;
        if(squirtRun.Steady && (s.SquirtSpotSet || holeSpots.For(me, 0) is { Set: true })) squirtRun.DripUntil = Math.Max(squirtRun.DripUntil, t + 0.5);
    }

    internal void ApplyFluidTest() {
        var runs = FluidRunsOf(0);
        ApplyFluid(runs.Squirt, squirtLoop);
        ApplyFluid(runs.Milk, milkLoop);
    }

    internal void MeasureFluidSpots() {
        // (the spots follow your skin as it's really drawn - Customize+ and all - only for whoever's measured each frame:
        // you, while they're in use or shown. Not measured, the last measure was used - from another pose: off the spot)
        var using_ = pick.Picking != 0 || needs.DevOpen() || pick.SpotsShown || JetsBusy;
        // (followed only at the very end - FluidRecordPre: till then the limits and the finger watch go by those the others pose)
        using var lentMeasured = Spare.List(out System.Collections.Generic.List<nint> measured);
        if(using_ && SelfActor() is { } self && (needs.SettingsFor(self.Address) is { SquirtSpotSet: true } or { MilkSpotSet: true } || pick.Picking != 0)) measured.Add(self.Address);
        // (the actor being edited: its spots measured the same, while they're picked or shown)
        if((pick.Picking != 0 || pick.SpotsShown) && pick.Edited is var edited and not 0 && Presence.Has(edited)) {
            measured.Add(edited);
            if(Client.IsGPosing && whose.GposeSelfCopy()?.Address is { } mine && !measured.Contains(mine)) measured.Add(mine);   // (yours, picked from the general settings meanwhile)
        }
        // (whoever's legs are posed - crouched, knelt: measured too - where their feet and knees are really drawn, KissLegs.cs)
        needs.AddLegMeasures(measured);
        needs.PreviewMeasures(measured);
        fluidMeasured = Spare.Same(fluidMeasured, measured);
    }

    private nint[] fluidMeasured = Array.Empty<nint>();
    internal int MeasuredCount => fluidMeasured.Length;

    /// <summary>(The bone update, last) the liquids' ones as we leave them - after the jiggle, the holes and all that
    /// move the breasts and the pussy after the liquids are posed: taken before those, Customize+'s measure carried
    /// them too, and the dots came out off by that. Held by the hands: theirs stands (it's measured with them).</summary>
    internal void FluidRecordPre() {
        foreach(var actor in fluidMeasured) {
            if(!Presence.Has(actor)) continue;
            // (posed legs: always taken here, at the very end - the hands' own record is from the middle of the frame)
            var legs = needs.MeasureLegs(actor);
            if(legs || !Follows(actor)) RecordPre(actor);
            Follow(actor);
            if(legs && BodyFor(actor) is { Pre: { } left } body) body.Legs.Left(left, renderFrame);
        }
    }   // (measured for the liquids' spots - Customize+: the draw step's, with the hands')

    /// <summary>Where it comes out (world) and which way, by source: the pussy's opening - or a nipple (0 left, 1 right).</summary>
    private unsafe bool FluidSource(FluidRun run, nint who, FluidLook look, int source, out Vector3 at, out Vector3 dir) {
        at = dir = default;
        // (in a cage set to squirt: out of its hole, the way it's set to aim)
        if(run.Type == SquirtType && needs.CageSquirtMode(who) != 0 && needs.CageOf(who) is { } cage) return needs.CageHole(who, cage, false, out at, out dir);
        if(!Root(who, out _, out var turn, out var scale)) return false;
        var forward = Vector3.Transform(Vector3.UnitZ, turn);
        // (squirting: the way the hips face as posed, not the character's - an idle with the hips turned sent it off to a side)
        if(run.Type == SquirtType && Pose(who, out _) is var hipPose && hipPose != null) {
            var hipBody = HandBody(who);
            if(Read(hipPose, BoneIndex(hipBody, hipPose, "j_asi_a_l"), out var thighL, out _) && Read(hipPose, BoneIndex(hipBody, hipPose, "j_asi_a_r"), out var thighR, out _)) {
                var across = thighL - thighR;   // (to the left: +X)
                var hips = Vector3.Cross(across, Vector3.UnitY);
                hips.Y = 0;
                if(hips.LengthSquared() > 1e-6f) forward = SafeNormal(Vector3.Transform(Vector3.Normalize(hips), turn), forward);
            }
        }
        // (milk: the way the chest faces as posed - not the character's way: turned, bent over, a twist of the upper body,
        // the milk went off the way the character faced instead of the way the breasts do)
        var chestModel = Vector3.UnitZ;
        if(run.Type == MilkType && Pose(who, out _) is var chestPose && chestPose != null) {
            var chestBody = HandBody(who);
            var chest = BoneIndex(chestBody, chestPose, "j_sebo_c");
            if(chest >= 0 && Read(chestPose, chest, out _, out var chestTurn)) {
                var bent = Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTransform(chestPose, chest).Turn));
                var facing = Vector3.Transform(Vector3.UnitZ, bent);
                if(float.IsFinite(facing.X) && facing.LengthSquared() > 0.5f) {
                    chestModel = Vector3.Normalize(facing);
                    forward = SafeNormal(Vector3.Transform(chestModel, turn), forward);
                }
            }
        }
        // (a spot picked on the skin: out of it, the skin's way out - squirting bent forward, milk a little down)
        if(run.Type == SquirtType ? look.SquirtSet : look.MilkSet) {
            var rest = run.Type == SquirtType ? look.SquirtSpot : look.MilkSpot;
            if(pick.FluidSpotNow(who, rest, run.Type == MilkType && source == 1, out var spot, out var normal)) {
                at = spot + normal * 0.003f * scale.Y;
                dir = FluidAim(run, look, run.Type == SquirtType ? forward : SafeNormal(normal + forward, forward));
                return float.IsFinite(at.X + dir.X);
            }
        }
        if(run.Type == SquirtType) {
            if((run.Who == 0 ? HoleIn(whose.Yours(), 0) : holeSpots.For(who, 0)) is not { Set: true } hole || !holeSpots.World(who, 0, hole, out var opening, out var way)) return false;
            var outward = SafeNormal(-way, -Vector3.UnitY);
            at = opening + outward * 0.004f * scale.Y;
            dir = FluidAim(run, look, forward);
            return float.IsFinite(at.X + dir.X);
        }
        // (milk, with no spot picked, on a measured body: out of the nipple, as out of a picked one - MeasuredParts.cs)
        if(!look.MilkSet && MeasuredNipple(who, source, 0.003f, out var front, out var skinOut)) {
            MeasuredUsed(who);
            at = front;
            dir = FluidAim(run, look, SafeNormal(skinOut + forward, forward));
            return float.IsFinite(at.X + dir.X);
        }
        var pose = Pose(who, out _);
        if(pose == null || !Root(who, out var rootAt, out _, out _)) return false;
        var body = HandBody(who);
        var s = SideName[source];
        if(!Read(pose, BoneIndex(body, pose, $"j_mune_{s}"), out var baseAt, out _)) return false;
        var tipAt = baseAt;
        var w = Vector3.UnitZ;
        if(Read(pose, BoneIndex(body, pose, $"iv_c_mune_{s}"), out var tip, out _)) { tipAt = tip; w = SafeNormal(tip - baseAt, Vector3.UnitZ); }
        if(Vector3.Dot(w, chestModel) < 0.2f) w = SafeNormal(w + chestModel, chestModel);
        var local = tipAt + w * (tipAt != baseAt ? 0.012f : 0.07f);
        at = rootAt + Vector3.Transform(local * scale, turn);
        dir = FluidAim(run, look, SafeNormal(Vector3.Transform(w, turn) + forward, forward));
        return float.IsFinite(at.X + dir.X);
    }

    /// <summary>Something in the pussy: a shaft, fingers, a toy, a mouth on it.</summary>
    private bool PussyBusy(nint me) {
        if(me == (SelfActor()?.Address ?? 0) && testToy.On && testToy.Shown == 0) return true;
        foreach(var (on, spot) in needs.ToyboxTaken()) if(on == me && spot == 0) return true;   // (a toy in it - the wand on it: it bursts out, no stream)
        foreach(var (from, on, which, _) in scene.Dps) {
            if(on == me && which == 0) return true;
            if(from == me && DpsLink.Hand(which) && needs.HandFingers(from, on, which) && !scene.Dps.Anal(from, on, which)) return true;
            if(from == me && which == 2 && needs.OralLickOf(me) && !scene.Dps.Anal(from, on, which)) return true;
        }
        return false;
    }

    /// <summary>The way it shoots: the way given, tipped up or down by the aim set (degrees).</summary>
    private static Vector3 FluidAim(FluidRun run, FluidLook look, Vector3 way) {
        var pitch = (run.Type == SquirtType ? look.SquirtAim : look.MilkAim) * MathF.PI / 180f;
        var yaw = (run.Type == SquirtType ? look.SquirtSide : look.MilkSide) * MathF.PI / 180f;
        var flat = SafeNormal(new Vector3(way.X, 0, way.Z), Vector3.UnitZ);
        flat = Vector3.Transform(flat, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -yaw));   // (+: to its right)
        var tilt = MathF.Asin(Math.Clamp(way.Y, -1f, 1f)) + pitch;
        tilt = Math.Clamp(tilt, -1.4f, 1.4f);
        return SafeNormal(flat * MathF.Cos(tilt) + Vector3.UnitY * MathF.Sin(tilt), way);
    }

    private readonly record struct JetFlow(double Now, float Dt, float Size, float Thick, float Power, float Strength);

    private void ApplyFluid(FluidRun run, bool loop) {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(run.LastAt > 0 ? now - run.LastAt : 0, 0, 0.05);
        run.LastAt = now;
        if(loop && !run.Flowing(now)) StartJet(0, run.Type == MilkType);
        if(!run.Busy(now)) return;
        var who = run.Who != 0 ? run.Who : SelfActor()?.Address ?? 0;
        // (someone else's: only while they're near you)
        var tooFar = run.Who != 0 && (!Presence.Has(who) || !FluidActor(who) && (Objects.LocalPlayer is not { } viewer || !Root(who, out var theirAt, out _, out _) || Vector3.Distance(theirAt, viewer.Position) > FluidSeenWithin));   // (an actor of yours: wherever it is)
        if(who == 0 || tooFar || !whose.Yours().Enabled || !mainConfig.CumOn || DrawnLalafell(who)) { run.Until = Math.Min(run.Until, now); run.DripUntil = Math.Min(run.DripUntil, now); foreach(var d in run.DropList) d.On = false; foreach(var j in run.JetList) j.Stop = Math.Min(j.Stop, now - 2); return; }
        var look = FluidLookOf(who);
        var sources = run.Type == SquirtType ? 1 : 2;
        var colour = run.Type == SquirtType ? SquirtColour : MilkColour;
        propModels.Want(who, run.Slot, LookKey(run.Type, "silver", colour));
        if(!Root(who, out var standFrom, out _, out var bodyScale)) return;
        var size = Math.Clamp(MathF.Max(bodyScale.Y, 0.3f), 0.3f, 3f);
        var thick = run.Type == SquirtType ? Math.Clamp(look.SquirtThick, 0.3f, 6f) : Math.Clamp(look.MilkThick, 0.3f, 6f);   // (the slider: how thick)
        var gravity = new Vector3(0, -9.8f, 0);
        using var lentAt = Spare.Array(sources, out Vector3[] at);
        using var lentDir = Spare.Array(sources, out Vector3[] dir);
        for(var s = 0; s < sources; s++) if(!FluidSource(run, who, look, s, out at[s], out dir[s])) return;
        // (the floor under it: found as it starts - and again every second, dripping on and on as they move about)
        if(now - run.FloorAt > 1.0) { run.FloorAt = now; for(var s = 0; s < sources; s++) run.Floor[s] = CumFloor(at[s], who); }

        var strength = JetStrength(run, now);
        // (squirting with something in the pussy - a shaft, fingers, a toy, a mouth: it bursts out round it in drops)
        // (in a cage: a stream, or a splash - as its owner set it)
        if(run.Type == SquirtType) run.Burst = needs.CageSquirtMode(who) is var caged && caged != 0 ? caged == 2 : PussyBusy(who);
        // (eased: a hose opening and closing, not a switch)
        run.Strength += (strength - run.Strength) * Math.Min(1f, dt * 14f);
        var power = run.Type == SquirtType ? Math.Clamp(look.SquirtPower, 0.3f, 2.5f) : Math.Clamp(look.MilkPower, 0.3f, 2.5f);
        var flow = new JetFlow(now, dt, size, thick, power, strength);
        StartStreams(run, flow);
        SprayDrops(run, flow, at, dir);
        StepDrops(run, flow, at, gravity);

        // (the game's fade, the higher the more see-through as it turns out: milk at 1 was all but gone, squirting at
        // 0.35 as solid as milk - so milk low, squirting high)
        if(!needs.StandInFor(who, run.Slot, null, standFrom, 2f, run.Type == SquirtType ? 0.75f : 0.15f, out var stand, nameof(ApplyFluid))) return;
        DrawJetDrops(run, now, stand, standFrom);
        DrawStreams(run, now, stand, standFrom, at, dir, gravity);
    }

    /// <summary>How hard it's coming now (0..1) - squirting in gushes, each weaker; milk in squeezes.</summary>
    private static float JetStrength(FluidRun run, double now) {
        var t = now - run.Start;
        float strength;
        if(run.Type == SquirtType) {
            ReadOnlySpan<double> gush = [0.0, 0.75, 1.4, 2.0, 2.55, 3.05];
            ReadOnlySpan<float> gushPower = [1f, 0.9f, 0.75f, 0.6f, 0.45f, 0.3f];
            strength = 0f;
            for(var g = 0; g < gush.Length; g++) {
                var into = t - gush[g];
                if(into is >= 0 and < 0.45) strength = MathF.Max(strength, gushPower[g] * (float)Math.Sin(Math.PI * Math.Min(into / 0.45, 1.0)) * 0.6f + gushPower[g] * 0.4f);
            }
        } else {
            // (milked by hand: with each of the hand's squeezes - MilkKey.cs)
            var byHand = now < run.HandUntil && now >= run.FullUntil;
            var every = byHand ? MilkHandEvery : 1.15;   // (a squeeze every 1.15 s, flowing for 0.55 of it)
            var flow = byHand ? MilkHandFlow : 0.55;
            var phase = t % every;
            strength = phase < flow ? (float)Math.Sin(Math.PI * phase / flow) : 0f;
        }
        return run.Flowing(now) ? strength : 0f;
    }

    private void StartStreams(FluidRun run, in JetFlow flow) {
        var (now, _, size, thick, power, strength) = flow;
        // the streams: each on while it's coming hard enough for it - the first always, the others only at its strongest;
        // nearly together (squirting: one gush, a stream or two beside it), milk fanned a little out of each nipple
        var streams = run.Streams;
        for(var j = 0; j < streams; j++) {
            var jet = run.JetList[j];
            var on = jet.Stop > now;
            var need = run.Type == SquirtType ? (j == 0 ? 0.12f : 0.45f + 0.2f * j) : (j < 2 ? 0.15f : 0.5f);
            var want = strength > need && !run.Burst && (run.Type == SquirtType || (run.Sides & (1 << (j % 2))) != 0);
            if(want && !on) {
                jet.Start = now; jet.Stop = now + 30;
                jet.Source = run.Type == SquirtType ? 0 : j % 2;
                var spread = run.Type == SquirtType ? (j == 0 ? 0.015f : 0.06f) : 0.12f;
                jet.Aim = new Vector3((float)fluidRandom.NextDouble() - 0.5f, (float)fluidRandom.NextDouble() - 0.5f, (float)fluidRandom.NextDouble() - 0.5f) * 2f * spread;
                jet.Speed = (run.Type == SquirtType ? 2.6f : 1.25f) * power * (0.92f + 0.16f * (float)fluidRandom.NextDouble()) * (j == 0 ? 1f : 0.85f);
                jet.Width = (run.Type == SquirtType ? (j == 0 ? 1.6f : 1.0f) : 1.15f) * size * thick * (0.9f + 0.2f * (float)fluidRandom.NextDouble());
            } else if(!want && on) jet.Stop = now;
        }
    }

    private void SprayDrops(FluidRun run, in JetFlow flow, Vector3[] at, Vector3[] dir) {
        var (now, dt, size, thick, power, strength) = flow;
        var streams = run.Streams;
        // the drops: thrown off the streams as they break up - going the way the stream goes, a little apart
        var rate = run.Type == SquirtType ? 45f : 18f;
        if(strength > 0.1f && !run.Burst && now >= run.NextDrop) {
            run.NextDrop = now + 1.0 / Math.Max(rate * strength, 1f);
            var count = Math.Max(1, (int)(rate * strength * Math.Max(dt, 0.016f)));
            for(var c = 0; c < count; c++) {
                var free = Array.FindIndex(run.DropList, d => !d.On);
                if(free < 0) break;
                var stream = run.JetList[fluidRandom.Next(Math.Max(1, run.Type == SquirtType ? 1 + (strength > 0.65f ? 2 : 0) : streams))];
                if(stream.Stop <= now) foreach(var one in run.JetList) if(one.Stop > now) { stream = one; break; }
                if(stream.Stop <= now) break;   // (none going - only one nipple's, and not yet)
                var d = run.DropList[free];
                var s = stream.Source;
                var aim = SafeNormal(dir[s] + stream.Aim, dir[s]);
                var jitter = new Vector3((float)fluidRandom.NextDouble() - 0.5f, (float)fluidRandom.NextDouble() - 0.5f, (float)fluidRandom.NextDouble() - 0.5f) * (run.Type == SquirtType ? 0.14f : 0.1f);
                var speed = MathF.Max(stream.Speed, 0.5f) * (0.82f + 0.2f * (float)fluidRandom.NextDouble()) * (0.55f + 0.45f * run.Strength);
                d.On = true; d.Down = false; d.Since = now; d.HangUntil = 0; d.Source = s;
                d.At = at[s];
                d.Speed = SafeNormal(aim + jitter, aim) * speed;
                d.Size = (run.Type == SquirtType ? 0.8f + 0.6f * (float)fluidRandom.NextDouble() : 0.7f + 0.5f * (float)fluidRandom.NextDouble()) * size * thick;
                d.Floor = run.Floor[s];
            }
        }
        // (bursting: each gush a spray of drops out round what's in it - every way out of the opening, fast)
        if(run.Burst && strength > 0.1f) {
            var burst = (int)(140f * strength * Math.Max(dt, 0.016f));
            for(var c = 0; c < burst; c++) {
                var free = Array.FindIndex(run.DropList, d => !d.On);
                if(free < 0) break;
                var d = run.DropList[free];
                var spray = new Vector3((float)fluidRandom.NextDouble() - 0.5f, (float)fluidRandom.NextDouble() - 0.5f, (float)fluidRandom.NextDouble() - 0.5f) * 2.2f;
                var way = SafeNormal(dir[0] * 0.8f + spray, dir[0]);
                d.On = true; d.Down = false; d.Since = now; d.HangUntil = 0; d.Source = 0;
                d.At = at[0];
                d.Speed = way * (0.8f + 1.6f * (float)fluidRandom.NextDouble()) * power * (0.5f + 0.5f * run.Strength);
                d.Size = (0.6f + 0.7f * (float)fluidRandom.NextDouble()) * size * thick;
                d.Floor = run.Floor[0];
            }
        }
    }

    private void StepDrops(FluidRun run, in JetFlow flow, Vector3[] at, Vector3 gravity) {
        var (now, dt, size, thick, _, _) = flow;
        var sources = at.Length;
        // (after: it drips - from the opening / each nipple, a drop at a time hanging there, growing, then falling)
        if(!run.Flowing(now) && now < run.DripUntil && now >= run.NextDrip) {
            var left = run.Steady ? 0.6f : (float)((run.DripUntil - now) / (run.Type == SquirtType ? 5.0 : 7.0));
            run.NextDrip = now + (0.35 + fluidRandom.NextDouble() * 0.7) / Math.Max(left, 0.25f) / sources;
            var free = Array.FindIndex(run.DropList, d => !d.On);
            if(free >= 0) {
                var d = run.DropList[free];
                d.On = true; d.Down = false; d.Since = now;
                d.Source = fluidRandom.Next(sources);
                // (milked by hand a moment ago: only what was milked drips after)
                if(sources == 2 && run.Sides is 1 or 2 && now < run.HandUntil + 3.5) d.Source = run.Sides - 1;
                d.HangUntil = now + 0.45 + fluidRandom.NextDouble() * 0.6;
                d.At = at[d.Source];
                d.Speed = Vector3.Zero;
                d.Size = (run.Type == SquirtType ? 1.0f : 1.2f) * (0.7f + 0.5f * (float)fluidRandom.NextDouble()) * size * thick;
                d.Floor = run.Floor[d.Source];
            }
        }
        foreach(var d in run.DropList) {
            if(!d.On) continue;
            if(d.HangUntil > now) { d.At = at[Math.Min(d.Source, sources - 1)] + Vector3.UnitY * -0.002f * size; continue; }   // (hanging at the opening)
            if(!d.Down) {
                d.Speed += gravity * dt;
                d.At += d.Speed * dt;
                if(d.At.Y <= d.Floor + 0.001f) { d.Down = true; d.Since = now; d.At.Y = d.Floor + 0.0012f; }
                else if(now - d.Since > 4) d.On = false;
            } else if(now - d.Since > 1.4) d.On = false;
        }
    }

    private static void DrawJetDrops(FluidRun run, double now, in StandInFrame stand, Vector3 standFrom) {
        var teardrop = run.Type == SquirtType;   // (its drops long along +Z; milk's round)
        for(var k = 0; k < run.Drops; k++) {
            var d = run.DropList[k];
            if(!d.On) { PutShotBone(stand, k, standFrom, Quaternion.Identity, new Vector3(0.0001f)); continue; }
            if(d.HangUntil > now) {
                // (a drip hanging: growing, drawn down - long the way it'll fall)
                var grown = (float)Math.Clamp((now - d.Since) / Math.Max(d.HangUntil - d.Since, 0.05), 0.15, 1.0);
                var w = d.Size * grown;
                var hangAt = d.At - Vector3.UnitY * 0.004f * w;
                if(teardrop) PutShotBone(stand, k, hangAt, FromTo(Vector3.UnitZ, -Vector3.UnitY), new Vector3(w, w, w * (1f + 0.8f * grown)));
                else PutShotBone(stand, k, hangAt, Quaternion.Identity, new Vector3(w, w * (1f + 0.8f * grown), w));
                continue;
            }
            if(!d.Down) {
                var fast = d.Speed.Length();
                var way = SafeNormal(d.Speed, -Vector3.UnitY);
                var longer = 1f + Math.Clamp(fast / 3f, 0f, 1f) * (teardrop ? 1.2f : 1.6f);
                if(teardrop) PutShotBone(stand, k, d.At, FromTo(Vector3.UnitZ, way), new Vector3(d.Size, d.Size, d.Size * longer));
                else PutShotBone(stand, k, d.At, FromTo(Vector3.UnitY, way), new Vector3(d.Size, d.Size * longer, d.Size));
            } else {
                // (on the floor: a flat splash, spreading then soaking away)
                var into = (float)(now - d.Since);
                var grow = Math.Min(1f, 0.4f + into / 0.25f) * (1f - 0.6f * Math.Clamp((into - 0.6f) / 0.8f, 0f, 1f));
                var flat = new Vector3(d.Size * 2.4f * grow, d.Size * 0.12f, d.Size * 2.4f * grow);
                PutShotBone(stand, k, d.At, Quaternion.Identity, flat);
            }
        }
    }

    private static void DrawStreams(FluidRun run, double now, in StandInFrame stand, Vector3 standFrom, Vector3[] at, Vector3[] dir, Vector3 gravity) {
        var streams = run.Streams;
        // the streams: each its model jets end to end along the arc its fluid flies - jet n the fluid that left the
        // opening between n and n+1 lengths of time ago (five points each); what left before it started, or after it
        // stopped, isn't there: it grows out, and comes away and falls when it stops
        var segment = run.Type == SquirtType ? 0.14 : 0.11;
        using var lentPoints = Spare.Array(5, out Vector3[] points);
        for(var j = 0; j < run.Jets; j++) {
            var stream = run.JetList[j % streams];
            var part = j / streams;
            var s = stream.Source;
            var flowing = now - stream.Stop < 1.2 && stream.Start > 0;
            var aim = SafeNormal(dir[s] + stream.Aim, dir[s]);
            var v0 = aim * stream.Speed * (0.55f + 0.45f * MathF.Max(run.Strength, 0.25f));
            var lo = Math.Max(0, now - stream.Stop);
            var hi = now - stream.Start;
            for(var k = 0; k < 5; k++) {
                var age = Math.Clamp(segment * (part + k / 4.0), lo, Math.Max(lo, hi));
                var a = (float)age;
                var p = at[s] + v0 * a + 0.5f * gravity * a * a;
                if(p.Y < run.Floor[s] + 0.002f) p.Y = run.Floor[s] + 0.002f;   // (on the floor: lies there)
                points[k] = p;
            }
            var visible = flowing && Vector3.Distance(points[0], points[4]) > 0.003f;
            for(var k = 0; k < 5; k++) {
                if(!visible) { PutTubeBone(stand, run.JetBase + j * 5 + k, FluidTubeSpacing, standFrom, Quaternion.Identity, 0.0001f, k); continue; }
                var along = SafeNormal(points[Math.Min(k + 1, 4)] - points[Math.Max(k - 1, 0)], aim);
                var up = Vector3.UnitY - along * Vector3.Dot(Vector3.UnitY, along);
                if(up.LengthSquared() < 1e-6f) up = Vector3.Cross(along, Vector3.UnitX);
                up = Vector3.Normalize(up);
                var across = Vector3.Cross(up, along);
                var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
                // (thinner the further it's flown - stretched out, breaking up - and with how hard it's coming)
                var far = (part + k / 4f) / run.Segments;
                var grow = stream.Width * (1f - 0.45f * far) * (0.65f + 0.35f * MathF.Max(run.Strength, 0.2f));
                PutTubeBone(stand, run.JetBase + j * 5 + k, FluidTubeSpacing, points[k], turn, MathF.Max(grow, 0.0001f), k);
            }
        }
    }
}
