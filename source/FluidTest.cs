using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The fluids demo (DPS dev window, /slappy squirt, /slappy milk): on your screen only, to see the new models in game.
//  - squirting: gushes out of the pussy's opening (its hole set up in Configure Holes) - a spray of thin jets arcing
//    forward and down, and drops thrown off them, splashing on the floor (LeashFiles/m8146b0001_squirt.mdl: 128 drops
//    drawn out behind, 12 round jets of five bones each);
//  - lactating: both nipples squeezed in a rhythm - fine streams fanning out of each, and tiny drops (…_milk.mdl: 108
//    drops, 16 streams of five bones).
// Each a stand-in of the plugin's own on the cum skeleton. A jet's five bones lie along the arc its fluid flies - the
// fluid that left 0, 1, 2.. steps ago - so it grows out of the opening when it starts and comes away from it when it stops.
public sealed partial class Plugin {
    internal const string SquirtType = "squirt", MilkType = "milk";
    private static readonly nint SquirtSlot = 45, MilkSlot = 46;

    internal sealed class FluidDrop {
        public bool On, Down;
        public Vector3 At, Speed;
        public float Size, Floor;
        public double Since;
        public double HangUntil;   // (a drip: hanging at the opening, growing, till then - then it falls)
        public int Source;
    }

    internal sealed class FluidJet {
        public double Start = -100, Stop = -100;   // (it flows between these)
        public Vector3 Aim;                        // (off the source's way: its own)
        public float Speed, Width;
        public int Source;
    }

    // (a stream: one jet of fluid from the opening to where it lands - its length made of several of the model's jets,
    // end to end: the first the fluid of its first moments out, the next the fluid older than that...)

    internal sealed class FluidRun {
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
        public bool Busy(double now) => Flowing(now) || now < DripUntil || Array.Exists(DropList, d => d.On) || Array.Exists(JetList, j => now - j.Stop < 1.0);
    }

    /// <summary>How someone's liquids look and go: their spots, thickness, aim, power - yours from your settings, a pair's
    /// as they sent them.</summary>
    internal sealed class FluidLook {
        public bool SquirtSet, MilkSet;
        public Vector3 SquirtSpot, MilkSpot;
        public float SquirtThick = 1f, MilkThick = 1f, SquirtAim, MilkAim, SquirtSide, MilkSide, SquirtPower = 1f, MilkPower = 1f;
    }

    private FluidLook FluidLookOf(nint who) {
        if(who == (SelfActor()?.Address ?? 0)) return FluidLookFrom(SettingsFor(who));   // (yours - or, posed as an actor with its own, those)
        if(FluidActor(who)) return FluidLookFrom(SettingsFor(who));   // (an actor of yours: its own settings)
        return RemoteFor(who)?.Fluids ?? new FluidLook();
    }

    internal static FluidLook FluidLookFrom(Settings c) {
        {
            return new FluidLook {
                SquirtSet = c.SquirtSpotSet, MilkSet = c.MilkSpotSet, SquirtSpot = c.SquirtSpot, MilkSpot = c.MilkSpot,
                SquirtThick = c.SquirtThickness, MilkThick = c.MilkThickness, SquirtAim = c.SquirtAim, MilkAim = c.MilkAim,
                SquirtSide = c.SquirtAimSide, MilkSide = c.MilkAimSide, SquirtPower = c.SquirtPower, MilkPower = c.MilkPower,
            };
        }
    }

    private const float FluidSeenWithin = 8f;   // (m: someone else's liquids shown only this near you)

    private readonly FluidRun squirtRun = new(SquirtType, SquirtSlot, 128, 12);
    private readonly FluidRun milkRun = new(MilkType, MilkSlot, 108, 16);
    private readonly Random fluidRandom = new();
    private const float FluidTubeSpacing = 0.02f;
    private static readonly Vector3 SquirtColour = new(0.5f, 0.56f, 0.64f), MilkColour = new(1f, 1f, 0.98f);   // (squirting dark: its glow its colour - light, it glowed white)

    internal bool SquirtBusy => squirtRun.Busy(clock.Elapsed.TotalSeconds);
    internal bool MilkBusy => milkRun.Busy(clock.Elapsed.TotalSeconds);
    internal bool squirtLoop, milkLoop;

    /// <summary>Squirting: a few gushes out of the pussy (false: its hole isn't set up, or not now).</summary>
    internal bool SquirtStart() {
        var me = SelfActor()?.Address ?? 0;
        var caged = me != 0 && CageSquirtMode(me) != 0;   // (in a cage set to squirt: out of its hole)
        if(SelfLalafell || !CumOn || (!caged && !SettingsFor(me).SquirtSpotSet && DpsHoleFor(me, 0) is not { Set: true })) return false;
        RunStart(squirtRun);
        squirtSent++;   // (sent: your pairs see it too)
        return true;
    }

    /// <summary>Lactating: both nipples squeezed a few times.</summary>
    internal bool MilkStart() {
        if(SelfLalafell || !CumOn) return false;
        RunStart(milkRun);
        milkSent++;
        return true;
    }

    private void RunStart(FluidRun run) {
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
        var now = clock.Elapsed.TotalSeconds;
        foreach(var run in new[] { squirtRun, milkRun }) {
            run.Until = Math.Min(run.Until, now);
            run.DripUntil = Math.Min(run.DripUntil, now);
            foreach(var j in run.JetList) if(j.Stop > now) j.Stop = now;
        }
    }

    private double squirtPendingAt = -1, milkPendingAt = -1;   // (asked by a climax: started then)
    private bool fromHeartButtonNow;   // (the climax coming from the heart's Cum / Squirt / Aimed cum button - no milk with it)
    private double heartNoMilkUntil = -1;   // (...and a moment after: between the breasts, the climax comes a little later)
    private bool fromHeartButton {
        get => fromHeartButtonNow || clock.Elapsed.TotalSeconds < heartNoMilkUntil;
        set { fromHeartButtonNow = value; if(value) heartNoMilkUntil = clock.Elapsed.TotalSeconds + TitsBuildFor + 0.5; }
    }

    /// <summary>You came: squirting (a pussy - unless turned off), lactating (if ticked) - <paramref name="delay"/> seconds on,
    /// at the climax's peak. Each once, whichever way the climax came.</summary>
    /// <summary>Coming in a cage set to squirt: it squirts out of the hole (once - not again if it's going).</summary>
    private void CageSquirtStart(double delay) {
        var at = clock.Elapsed.TotalSeconds + delay;
        if(!squirtRun.Flowing(at - delay) && squirtPendingAt < 0) squirtPendingAt = at;
    }

    internal void FluidsOnClimax(double delay) {
        if(SelfLalafell || !CumOn || SelfActor() is not { } me) return;
        var at = clock.Elapsed.TotalSeconds + delay;
        var s = SettingsFor(me.Address);
        if(s.SquirtOnClimax && FingeredInWords(me.Address) && !squirtRun.Flowing(at - delay) && squirtPendingAt < 0) squirtPendingAt = at;
        // (milk: with coming as it builds, or together - not from the heart's Cum / Squirt: there it's its own button, Shoot milk)
        if(s.LactateOnClimax && !fromHeartButton && !milkRun.Flowing(at - delay) && milkPendingAt < 0) milkPendingAt = at;
    }

    private double pussyFingeredSince = -1, dpsMilkSince = -1;

    /// <summary>Your mouth, anus or pussy in use - or your penis.</summary>
    private bool InOwnDps(nint me) {
        foreach(var (from, on, which, _) in dpsNow) if(from == me || (on == me && which is 0 or 1 or 2)) return true;
        return false;
    }

    /// <summary>A shaft between your breasts.</summary>
    private bool TakingTits(nint me) {
        if(GrabbedTitsNow(me)) return true;   // (hands on them by Grab Tits: as a titjob)
        foreach(var (_, on, which, _) in dpsNow) if(on == me && which == DpsTits) return true;
        return false;
    }

    /// <summary>Fingers in your pussy - anyone's, yours.</summary>
    private bool PussyFingered(nint me) {
        foreach(var (from, on, which, _) in dpsNow) if(from == me && DpsHand(which) && HandFingers(from, on, which) && !DpsAnal(from, on, which)) return true;
        return false;
    }

    /// <summary>A pussy to squirt from: a female body (or fingered as set), not a Lalafell.</summary>
    internal bool MeHasPussy => SelfActor() is { } me && FingeredInWords(me.Address);

    /// <summary>(The bone update) both demos a frame on.</summary>
    private void ApplyFluidTest() {
        {
            var t = clock.Elapsed.TotalSeconds;
            if(squirtPendingAt >= 0 && t >= squirtPendingAt) { squirtPendingAt = -1; SquirtStart(); }
            if(milkPendingAt >= 0 && t >= milkPendingAt) { milkPendingAt = -1; MilkStart(); }
            // (dripping on and on: milk while your breasts are round a shaft; your pussy once fingered half a minute)
            var me = SelfActor()?.Address ?? 0;
            var s = SettingsFor(me);
            var ok = me != 0 && config.Enabled && CumOn && !SelfLalafell;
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
            if(squirtRun.Steady && (s.SquirtSpotSet || DpsHoleFor(me, 0) is { Set: true })) squirtRun.DripUntil = Math.Max(squirtRun.DripUntil, t + 0.5);
        }
        ApplyMilkHands();   // (the Milk key: the breasts held, milked - MilkKey.cs)
        ApplyFluid(squirtRun, squirtLoop);
        ApplyFluid(milkRun, milkLoop);
        ApplyActorFluids();
        ApplyOthersFluids();
        // (the spots follow your skin as it's really drawn - Customize+ and all - only for whoever's measured each frame:
        // you, while they're in use or shown. Not measured, the last measure was used - from another pose: off the spot)
        var now = clock.Elapsed.TotalSeconds;
        var using_ = fluidPicking != 0 || dpsDevWindow.IsOpen || renderFrame - fluidSpotsShownFrame < 10 || squirtRun.Busy(now) || milkRun.Busy(now);
        // (kept in a list of their own: the hands' list is made again each frame without them - measured only now and then, off)
        using var lentMeasured = Spare.List(out System.Collections.Generic.List<nint> measured);
        if(using_ && SelfActor() is { } self && (SettingsFor(self.Address) is { SquirtSpotSet: true } or { MilkSpotSet: true } || fluidPicking != 0)) measured.Add(self.Address);
        // (the actor being edited: its spots measured the same, while they're picked or shown)
        if((fluidPicking != 0 || renderFrame - fluidSpotsShownFrame < 10) && EditingAnActor && gposeEditing is var edited and not 0 && ObjectAlive(edited)) measured.Add(edited);
        // (whoever's legs are posed - crouched, knelt: measured too - where their feet and knees are really drawn, KissLegs.cs)
        foreach(var legs in legMeasure) if(!measured.Contains(legs) && ObjectAlive(legs)) measured.Add(legs);
        fluidDeltaActors = Spare.Same(fluidDeltaActors, measured);
    }

    private volatile nint[] fluidDeltaActors = Array.Empty<nint>();

    /// <summary>(The bone update, last) the liquids' ones as we leave them - after the jiggle, the holes and all that
    /// move the breasts and the pussy after the liquids are posed: taken before those, Customize+'s measure carried
    /// them too, and the dots came out off by that. Held by the hands: theirs stands (it's measured with them).</summary>
    private void FluidRecordPre() {
        var followed = deltaActors;
        foreach(var actor in fluidDeltaActors) {
            if(!ObjectAlive(actor)) continue;
            // (posed legs: always taken here, at the very end - the hands' own record is from the middle of the frame)
            var legs = legMeasure.Contains(actor);
            // (one of the hands' list from before, with no hand on anyone now: theirs isn't taken any more)
            if(legs || Array.IndexOf(followed, actor) < 0 || MeasuredUnrecorded(actor)) RecordPre(actor);
            if(legs && BodyFor(actor) is { Pre: { } left } body) body.Legs.Left(left, renderFrame);
        }
        // (spots measured: whoever has a remote's nipple clamps on - and whose measured spots something went by this frame -
        // MeasuredBody.cs. Whoever took their bones earlier: these go on once the breasts have bounced)
        if(config.MeasuredSpots)
            foreach(var run in toyRuns)
                if(run.Gear[RemoteClamps] is { On: true, Own: false }) MeasuredRecord(run.Receiver);
        foreach(var actor in measuredUsed) MeasuredRecord(actor);
        measuredUsed.Clear();
    }   // (measured for the liquids' spots - Customize+: the draw step's, with the hands')

    /// <summary>Where it comes out (world) and which way, by source: the pussy's opening - or a nipple (0 left, 1 right).</summary>
    private unsafe bool FluidSource(FluidRun run, nint who, FluidLook look, int source, out Vector3 at, out Vector3 dir) {
        at = dir = default;
        // (in a cage set to squirt: out of its hole, the way it's set to aim)
        if(run.Type == SquirtType && CageSquirtMode(who) != 0 && CageOf(who) is { } cage) return CageHole(who, cage, false, out at, out dir);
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
            if(FluidSpotNow(who, rest, run.Type == MilkType && source == 1, out var spot, out var normal)) {
                at = spot + normal * 0.003f * scale.Y;
                dir = FluidAim(run, look, run.Type == SquirtType ? forward : SafeNormal(normal + forward, forward));
                return float.IsFinite(at.X + dir.X);
            }
        }
        if(run.Type == SquirtType) {
            if((run.Who == 0 ? MyHole(0) : DpsHoleFor(who, 0)) is not { Set: true } hole || !DpsHoleWorld(who, 0, hole, out var opening, out var way)) return false;
            var outward = SafeNormal(-way, -Vector3.UnitY);
            at = opening + outward * 0.004f * scale.Y;
            dir = FluidAim(run, look, forward);
            return float.IsFinite(at.X + dir.X);
        }
        // (milk, with no spot picked, on a measured body: out of the nipple, as out of a picked one - MeasuredBody.cs)
        if(!look.MilkSet && MeasuredNipple(who, source, 0.003f, out var front, out var skinOut)) {
            measuredUsed.Add(who);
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
        if(me == (SelfActor()?.Address ?? 0) && dpsPropOn && dpsPropShown == 0) return true;
        foreach(var (on, spot) in ToyboxTaken()) if(on == me && spot == 0) return true;   // (a toy in it - the wand on it: it bursts out, no stream)
        foreach(var (from, on, which, _) in dpsNow) {
            if(on == me && which == 0) return true;
            if(from == me && DpsHand(which) && HandFingers(from, on, which) && !DpsAnal(from, on, which)) return true;
            if(from == me && which == 2 && OralLickOf(me) && !DpsAnal(from, on, which)) return true;
        }
        return false;
    }

    /// <summary>The way it shoots: the way given, tipped up or down by the aim set (degrees).</summary>
    internal static Vector3 FluidAim(FluidRun run, FluidLook look, Vector3 way) {
        var pitch = (run.Type == SquirtType ? look.SquirtAim : look.MilkAim) * MathF.PI / 180f;
        var yaw = (run.Type == SquirtType ? look.SquirtSide : look.MilkSide) * MathF.PI / 180f;
        var flat = SafeNormal(new Vector3(way.X, 0, way.Z), Vector3.UnitZ);
        flat = Vector3.Transform(flat, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -yaw));   // (+: to its right)
        var tilt = MathF.Asin(Math.Clamp(way.Y, -1f, 1f)) + pitch;
        tilt = Math.Clamp(tilt, -1.4f, 1.4f);
        return SafeNormal(flat * MathF.Cos(tilt) + Vector3.UnitY * MathF.Sin(tilt), way);
    }

    private unsafe void ApplyFluid(FluidRun run, bool loop) {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(run.LastAt > 0 ? now - run.LastAt : 0, 0, 0.05);
        run.LastAt = now;
        if(loop && !run.Flowing(now)) { if(run.Type == SquirtType) SquirtStart(); else MilkStart(); }
        if(!run.Busy(now)) return;
        var who = run.Who != 0 ? run.Who : SelfActor()?.Address ?? 0;
        // (someone else's: only while they're near you)
        var tooFar = run.Who != 0 && (!ObjectAlive(who) || !FluidActor(who) && (Objects.LocalPlayer is not { } viewer || !Root(who, out var theirAt, out _, out _) || Vector3.Distance(theirAt, viewer.Position) > FluidSeenWithin));   // (an actor of yours: wherever it is)
        if(who == 0 || tooFar || !config.Enabled || !CumOn || DrawnLalafell(who)) { run.Until = Math.Min(run.Until, now); run.DripUntil = Math.Min(run.DripUntil, now); foreach(var d in run.DropList) d.On = false; foreach(var j in run.JetList) j.Stop = Math.Min(j.Stop, now - 2); return; }
        var look = FluidLookOf(who);
        var sources = run.Type == SquirtType ? 1 : 2;
        var colour = run.Type == SquirtType ? SquirtColour : MilkColour;
        WantLeashActor(who, run.Slot, LookKey(run.Type, "silver", colour));
        if(!Root(who, out var standFrom, out _, out var bodyScale)) return;
        var size = Math.Clamp(MathF.Max(bodyScale.Y, 0.3f), 0.3f, 3f);
        var thick = run.Type == SquirtType ? Math.Clamp(look.SquirtThick, 0.3f, 6f) : Math.Clamp(look.MilkThick, 0.3f, 6f);   // (the slider: how thick)
        var gravity = new Vector3(0, -9.8f, 0);
        using var lentAt = Spare.Array(sources, out Vector3[] at);
        using var lentDir = Spare.Array(sources, out Vector3[] dir);
        for(var s = 0; s < sources; s++) if(!FluidSource(run, who, look, s, out at[s], out dir[s])) return;
        // (the floor under it: found as it starts - and again every second, dripping on and on as they move about)
        if(now - run.FloorAt > 1.0) { run.FloorAt = now; for(var s = 0; s < sources; s++) run.Floor[s] = CumFloor(at[s], who); }

        // how hard it's coming now (0..1) - squirting in gushes, each weaker; milk in squeezes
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
        if(!run.Flowing(now)) strength = 0f;

        // (squirting with something in the pussy - a shaft, fingers, a toy, a mouth: it bursts out round it in drops)
        // (in a cage: a stream, or a splash - as its owner set it)
        if(run.Type == SquirtType) run.Burst = CageSquirtMode(who) is var caged && caged != 0 ? caged == 2 : PussyBusy(who);
        // (eased: a hose opening and closing, not a switch)
        run.Strength += (strength - run.Strength) * Math.Min(1f, dt * 14f);
        var power = run.Type == SquirtType ? Math.Clamp(look.SquirtPower, 0.3f, 2.5f) : Math.Clamp(look.MilkPower, 0.3f, 2.5f);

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

        // onto the stand-in
        var actor = LeashActorOf(who, run.Slot);
        if(actor == 0) return;
        var pose = MinionPose(actor, out var skeleton);
        if(pose == null || skeleton == null) return;
        var ready = StandInChecked(who, run.Slot);
        if(((GameObjectStruct*)actor)->DrawObject is var shown && shown != null) {
            if(shown->IsVisible != ready) shown->IsVisible = ready;
            var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)shown;
            // (the game's fade, the higher the more see-through as it turns out: milk at 1 was all but gone, squirting at
            // 0.35 as solid as milk - so milk low, squirting high)
            var fade = run.Type == SquirtType ? 0.75f : 0.15f;
            if(MathF.Abs(model->GetTransparency() - fade) > 0.005f) model->SetTransparency(fade);
        }
        PlaceStandIn(actor, skeleton, standFrom, 2f);
        var root = skeleton->Transform;
        var standAt = (Vector3)root.Position;
        var toModel = Quaternion.Inverse(root.Rotation);
        var standScale = MathF.Max(root.Scale.Y, 0.01f);
        var teardrop = run.Type == SquirtType;   // (its drops long along +Z; milk's round)
        for(var k = 0; k < run.Drops; k++) {
            var d = run.DropList[k];
            if(!d.On) { PutShotBone(pose, k, standAt, toModel, standScale, standFrom, Quaternion.Identity, new Vector3(0.0001f)); continue; }
            if(d.HangUntil > now) {
                // (a drip hanging: growing, drawn down - long the way it'll fall)
                var grown = (float)Math.Clamp((now - d.Since) / Math.Max(d.HangUntil - d.Since, 0.05), 0.15, 1.0);
                var w = d.Size * grown;
                var hangAt = d.At - Vector3.UnitY * 0.004f * w;
                if(teardrop) PutShotBone(pose, k, standAt, toModel, standScale, hangAt, FromTo(Vector3.UnitZ, -Vector3.UnitY), new Vector3(w, w, w * (1f + 0.8f * grown)));
                else PutShotBone(pose, k, standAt, toModel, standScale, hangAt, Quaternion.Identity, new Vector3(w, w * (1f + 0.8f * grown), w));
                continue;
            }
            if(!d.Down) {
                var fast = d.Speed.Length();
                var way = SafeNormal(d.Speed, -Vector3.UnitY);
                var longer = 1f + Math.Clamp(fast / 3f, 0f, 1f) * (teardrop ? 1.2f : 1.6f);
                if(teardrop) PutShotBone(pose, k, standAt, toModel, standScale, d.At, FromTo(Vector3.UnitZ, way), new Vector3(d.Size, d.Size, d.Size * longer));
                else PutShotBone(pose, k, standAt, toModel, standScale, d.At, FromTo(Vector3.UnitY, way), new Vector3(d.Size, d.Size * longer, d.Size));
            } else {
                // (on the floor: a flat splash, spreading then soaking away)
                var into = (float)(now - d.Since);
                var grow = Math.Min(1f, 0.4f + into / 0.25f) * (1f - 0.6f * Math.Clamp((into - 0.6f) / 0.8f, 0f, 1f));
                var flat = new Vector3(d.Size * 2.4f * grow, d.Size * 0.12f, d.Size * 2.4f * grow);
                PutShotBone(pose, k, standAt, toModel, standScale, d.At, Quaternion.Identity, flat);
            }
        }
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
                if(!visible) { PutFluidTubeBone(pose, run.JetBase + j * 5 + k, standAt, toModel, standScale, standFrom, Quaternion.Identity, 0.0001f, k); continue; }
                var along = SafeNormal(points[Math.Min(k + 1, 4)] - points[Math.Max(k - 1, 0)], aim);
                var up = Vector3.UnitY - along * Vector3.Dot(Vector3.UnitY, along);
                if(up.LengthSquared() < 1e-6f) up = Vector3.Cross(along, Vector3.UnitX);
                up = Vector3.Normalize(up);
                var across = Vector3.Cross(up, along);
                var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
                // (thinner the further it's flown - stretched out, breaking up - and with how hard it's coming)
                var far = (part + k / 4f) / run.Segments;
                var grow = stream.Width * (1f - 0.45f * far) * (0.65f + 0.35f * MathF.Max(run.Strength, 0.2f));
                PutFluidTubeBone(pose, run.JetBase + j * 5 + k, standAt, toModel, standScale, points[k], turn, MathF.Max(grow, 0.0001f), k);
            }
        }
    }

    /// <summary>One jet bone: its ring (k along the model, a tube round the origin along +Z) on the point - as PutStrandBone,
    /// for a model whose jets start past its drops' bones.</summary>
    internal static unsafe void PutFluidTubeBone(hkaPose* pose, int bone, Vector3 standAt, Quaternion toModel, float standScale, Vector3 point, Quaternion turn, float grow, int ring) {
        var index = LeashBoneN(pose, bone);
        var b = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(b == null) return;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        var at = point - Vector3.Transform(new Vector3(0, 0, ring * FluidTubeSpacing) * grow, turn);
        var world = at + Vector3.Transform(boneRest * grow, turn);
        var tr = Vector3.Transform(world - standAt, toModel) / standScale;
        var q = Quaternion.Normalize(toModel * turn * boneRestTurn);
        if(!float.IsFinite(tr.X + tr.Y + tr.Z + q.W)) return;
        b->Translation.X = tr.X; b->Translation.Y = tr.Y; b->Translation.Z = tr.Z; b->Translation.W = 1;
        b->Rotation.X = q.X; b->Rotation.Y = q.Y; b->Rotation.Z = q.Z; b->Rotation.W = q.W;
        b->Scale.X = b->Scale.Y = b->Scale.Z = grow / standScale; b->Scale.W = 1;
    }
}
