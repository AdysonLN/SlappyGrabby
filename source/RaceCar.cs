using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

/// <summary>What's done at the wheel: gas (below 0: brake, then backwards), the wheel (left is more than nothing), sliding.</summary>
public struct RaceInput { public float Gas, Steer; public bool Slide, Nitro; }
/// <summary>Another kart, as it's seen here: to be bumped into.</summary>
public readonly record struct RaceOther(Vector3 At, Vector2 Speed, float Size, int Who);

/// <summary>What there is to pick up on the road.</summary>
public enum RaceThing { None, Fizz, Soap, Cork, Umbrella, Cake }
/// <summary>What came of a step, for sounds and such.</summary>
[Flags] public enum RaceDid { None = 0, Bumped = 1, Hit = 2, Landed = 4, Boost = 8, Lap = 16, Done = 32, Hopped = 64, Shielded = 128, Wrong = 256, Rocket = 512, Draft = 1024, Trick = 2048, Spark = 4096, Pad = 8192, Target = 16384, Perfect = 32768, Launch = 65536, Nitro = 131072, Early = 262144, Turn = 524288 }

// A little kart: how it drives. Sixty steps a second, whatever the game's frames do. Each one's worked out where it's driven; the others are told where it is. Metres and seconds, as on the track.
public sealed class RaceCar {
    public const float Dt = 1 / 60f, Round = .078f, Wide = .064f, Drop = 6.5f;   // (Round: how near two of them get, each; Wide: from its middle to its side; Drop: how fast things fall)
    public static readonly float[] Tops = { 2.70f, 3.38f, 4.06f }; public const float TrickNear = .22f, JumpHigh = .48f;   // (TrickNear: how near the top of a jump a trick's a perfect one, seconds)
    public RaceTrack Track { get; } private Vector3 at; public Vector2 Speed { get; private set; } public float Yaw { get; private set; }   // (Yaw: 0 along x, turning left)
    public float Top { get; private set; } = Tops[1]; public float Steer { get; private set; } public float Slip { get; private set; }
    public int Slide { get; private set; } private float Charge, last3; private bool slideWas, OffRoad; private int hint = -1;
    // (off the ground, what's in the tank, what's hit it, how far round: below)
    private RaceAir air = RaceAir.Down; private RaceTank tank; private RaceKnocks knocks = RaceKnocks.None; private RaceLap course = RaceLap.Of(3);

    public Vector3 At => at; public bool InAir => air.In; public float Flip => air.Flip;
    public float Boost => tank.Boost; public bool Burns => tank.Burns; public float Nitro => tank.Nitro;
    public float Spin => knocks.Spin; public float Safe => knocks.Safe; public float Big => knocks.Big; public float Size => knocks.Size; public float Dizzy => knocks.Dizzy; public bool Umbrella => knocks.Umbrella;
    public float S => course.S; public float Off => course.Off; public float Run => course.Run; public int Laps => course.Laps; public int Lap => course.Lap; public double Time => course.Time; public double DoneAt => course.DoneAt; public bool Backwards => course.Backwards;
    /// <summary>How fast it is at the most, and for how many laps.</summary>
    internal void Runs(int speed, int laps) => (Top, course.Laps) = (Tops[speed], laps);
    internal void Shields(bool on) => knocks.Umbrella = on;
    /// <summary>Bigger than the others, for so many seconds.</summary>
    internal void Grows(float lasts) => knocks.Big = lasts;
    /// <summary>How long yet to the top of the jump it's on (below 0: past it). Null: not on one, or the trick's been done.</summary>
    public float? ToTop => air.Ramp >= 0 && air.In && !air.Tricked ? air.Apex - air.For : null;
    private void Push(float long_) => tank.Boost = MathF.Min(3.4f, tank.Boost + long_);
    /// <summary>Somebody's hopped right beside it.</summary>
    public void Shoved(Vector2 way) { if(knocks.Safe > 0 || air.In || knocks.Spin > 0 || Done) return; Speed += way * 1.25f; (Slide, Charge) = (0, 0); knocks.Safe = MathF.Max(knocks.Safe, .65f); }
    public const float NitroLasts = 2.6f, NitroLeast = .10f, StartBest = .30f, StartGood = .80f;
    /// <summary>Some more in the tank: for a slide, a trick, landing where it's painted.</summary>
    public void Fills(float some) => tank.Nitro = Math.Clamp(tank.Nitro + some, 0, 1);
    // (how it was a step ago: what's shown lies between that and now, however many frames there are to a step)
    public (Vector3 At, float Yaw, float S, float Off, float Slip, float Size, float Steer, float Flip) Before { get; private set; }
    public RaceCar(RaceTrack track) => Track = track;
    public Vector2 Front => new(MathF.Cos(Yaw), MathF.Sin(Yaw)); public float Along => Vector2.Dot(Speed, Front); public bool Done => course.DoneAt >= 0;
    /// <summary>How well the slide's been held: 1 a little push when it's let go, 2 a longer one, 3 a long one.</summary>
    public int Sparks => Slide == 0 ? 0 : Charge > 1.7f ? 3 : Charge > 1.0f ? 2 : Charge > .42f ? 1 : 0;
    /// <summary>How far round it's turned off the way it goes, sliding.</summary>
    public static float SlipOf(int slide, float steer) => slide == 0 ? 0 : slide * (.42f + .20f * steer * slide);

    public void Place(float s, float off) {
        at = Track.Point(s, off); var w = Track.Along(s); Yaw = MathF.Atan2(w.Y, w.X); Speed = default; hint = (int)(Track.Wrap(s) / Track.Step) % Track.Count;
        course = RaceLap.Of(course.Laps) with { S = Track.Wrap(s), Off = off, Run = s > Track.Length / 2 ? s - Track.Length : s }; air = RaceAir.Down with { Ground = at.Z, Apex = air.Apex, Rose = air.Rose }; tank = default; knocks = RaceKnocks.None;
        (Steer, Charge, Slip, Slide) = (0, 0, 0, 0); slideWas = OffRoad = false; Before = (at, Yaw, course.S, course.Off, 0, 1, 0, 0);
    }
    public bool Hit() { if(knocks.Safe > 0 || knocks.Spin > 0 || knocks.Big > 0) return false; if(knocks.Umbrella) { knocks.Umbrella = false; knocks.Safe = .8f; return false; } (knocks.Spin, Slide, Charge, tank.Boost, knocks.Dizzy, tank.Burns) = (1.05f, 0, 0, 0, 2.6f, false); air.Up = MathF.Max(air.Up, .55f); air.In = true; at.Z += .002f; return true; }
    public void Fizz(float long_) => tank.Boost = MathF.Max(tank.Boost, long_);

    /// <summary>One step. goes: the lights are out.</summary>
    public RaceDid Step(RaceInput on, bool goes, List<RaceOther>? others = null) {
        var did = RaceDid.None; Before = (at, Yaw, course.S, course.Off, Slip, knocks.Size, Steer, air.Flip); knocks.Dizzy = MathF.Max(0, knocks.Dizzy - Dt);
        // (gas right before it's green, or as it is: off like a rocket. Too early: nothing)
        if(!goes && !Done) { tank.Revs = on.Gas > .5f ? tank.Revs + Dt : 0; tank.Left = false; }
        else if(!tank.Left && !Done) {
            if(tank.Revs > 0) { tank.Left = true; if(tank.Revs <= StartGood) { tank.Boost = tank.Revs <= StartBest ? 1.7f : .85f; did |= RaceDid.Rocket | RaceDid.Boost | (tank.Revs <= StartBest ? RaceDid.Perfect : 0); if(tank.Revs <= StartBest) Fills(.25f); } else did |= RaceDid.Early; tank.Revs = 0; }
            else if(on.Gas > .5f) { tank.Left = true; if(course.Time < .25) { tank.Boost = course.Time < .10 ? 1.7f : .85f; did |= RaceDid.Rocket | RaceDid.Boost | (course.Time < .10 ? RaceDid.Perfect : 0); } } else if(course.Time > .25) tank.Left = true;
        }
        // (the tank: as long as it's held)
        var burnt = tank.Burns; tank.Burns = on.Nitro && goes && !Done && knocks.Spin <= 0 && Slide == 0 && tank.Nitro > (tank.Burns ? 0 : NitroLeast); if(tank.Burns) { tank.Nitro = MathF.Max(0, tank.Nitro - Dt / NitroLasts); tank.Boost = MathF.Max(tank.Boost, .12f); if(!burnt) did |= RaceDid.Nitro | RaceDid.Boost; }
        var pressed = on.Slide && !slideWas; slideWas = on.Slide; if(goes) course.Time += Dt; if(!goes || Done && knocks.Spin <= 0 && Along < .02f && Done) on = goes ? new RaceInput { Steer = 0 } : new RaceInput { Steer = on.Steer };
        knocks.Safe = MathF.Max(0, knocks.Safe - Dt); knocks.Big = MathF.Max(0, knocks.Big - Dt); knocks.Size += ((knocks.Big > 0 ? 1.55f : 1) - knocks.Size) * (1 - MathF.Exp(-Dt * 9)); // (into it by and by, a tap's only a little; out of it at once)
        var wants = Math.Clamp(on.Steer, -1, 1); var eases = Dt * (Slide != 0 ? 7f : MathF.Abs(wants) < MathF.Abs(Steer) || wants * Steer < 0 ? 11f : 4.6f); Steer += Math.Clamp(wants - Steer, -eases, eases);
        var f = Front; var v = Vector2.Dot(Speed, f); var side = Speed - f * v; var top = Top * (Slide != 0 ? .98f : 1) * (knocks.Big > 0 ? 1.08f : 1); if(OffRoad && tank.Boost <= 0 && knocks.Big <= 0) top *= .60f; if(tank.Boost > 0) top = Top * (tank.Burns ? 1.52f : 1.40f);
        if(knocks.Spin > 0) { knocks.Spin -= Dt; v *= MathF.Exp(-Dt * 3.2f); side *= MathF.Exp(-Dt * 4); if(knocks.Spin <= 0) knocks.Safe = 1.6f; }
        else {
            if(tank.Boost > 0) { tank.Boost -= Dt; v += (top - v) * (1 - MathF.Exp(-Dt * 9)); }
            else if(on.Gas > .05f) v += v < top ? on.Gas * Dt * 6.3f * MathF.Max(.10f, 1.05f - MathF.Max(0, v) / top) * (v < 0 ? 2.5f : 1) : -Dt * MathF.Min(4.0f, (v - top) * 2.6f + .2f);
            else if(on.Gas < -.05f) v += v > .02f ? on.Gas * Dt * 5.0f : v > -Top * .32f ? on.Gas * Dt * 2.0f : 0;
            else v -= MathF.Sign(v) * MathF.Min(MathF.Abs(v), Dt * (.45f + .40f * MathF.Abs(v)));
            // (the slide: begun as it's steered, over once it's let go, or too slow)
            if(Slide == 0) { if(on.Slide && !air.In && goes && v > Top * .40f && MathF.Abs(on.Steer) > .3f) { Slide = MathF.Sign(on.Steer); Charge = 0; last3 = 0; air.Up = .30f; air.In = air.Hopped = true; at.Z += .001f; did |= RaceDid.Hopped; } else if(pressed && !air.In && goes && v > Top * .3f) { air.Up = .36f; air.In = air.Hopped = true; at.Z += .001f; did |= RaceDid.Hopped; } }
            else if(!on.Slide || v < Top * .35f) { var s = Sparks; Slide = 0; Charge = 0; if(s > 0 && v >= Top * .35f) { Fills(s * .05f); Push(s switch { 3 => 1.6f, 2 => 1.05f, _ => .55f }); did |= RaceDid.Boost; } }
            float turn;
            // (sliding, it goes round the way it was thrown, whatever the road does: steered in it's tight, left alone it runs wide, steered out it's next to straight on. It's yours to keep on the road)
            if(Slide != 0) {
                var into = Steer * Slide; turn = Slide * MathF.Max(0, v) * (into >= 0 ? float.Lerp(SlideFree, SlideIn, into) : float.Lerp(SlideFree, SlideOut, -into)); var w = Track.Along(course.S);
                if(!air.In && Vector2.Dot(Speed, w) > Top * .3f) { Charge += Dt; Fills(Dt * .11f); } if(Sparks > last3) did |= RaceDid.Spark; last3 = Sparks; }
            else { var t = Math.Clamp(MathF.Abs(v) / Top, 0, 1.3f); turn = Steer * MathF.Max(MathF.Abs(v), on.Gas > .05f && MathF.Abs(Steer) > .3f ? .14f : 0) * MathF.Sign(v < -.02f ? -1 : 1) / (.30f + 1.36f * t); }
            // (near the edge and on the way out: turned back along the road a little, as much as it needs. Steered out on purpose, less; in a slide, not at all)
            if(goes && v > 0 && Slide == 0) { var w = Track.Along(course.S); var out_ = MathF.Sign(course.Off); var go = Speed.LengthSquared() > .05f ? Vector2.Normalize(Speed) : f; var aim = MathF.Atan2(w.X * go.Y - w.Y * go.X, Vector2.Dot(w, go));   // (by the way it goes, not by its nose)
                 var near = Math.Clamp((MathF.Abs(course.Off) / MathF.Max(.1f, Track.HalfAt(course.S)) - Helps) / (1 - Helps), 0, 1); if(aim * out_ > 0) turn -= aim * near * (on.Steer * out_ > .3f ? 4.5f : 8.0f) * MathF.Min(1, v / Top + .2f); }
            Yaw += turn * Dt * (air.In ? air.Ramp >= 0 ? .75f : .55f : 1); if(!air.In) side *= MathF.Exp(-Dt * 12);
        }
        // (the front's turned: what it had is a bit sideways now)
        Speed = f * v + side; Slip += (SlipOf(Slide, Steer) - Slip) * (1 - MathF.Exp(-Dt * 10)); var pace = Speed.Length(); f = Front;
        if((!air.In || air.Ramp >= 0) && knocks.Spin <= 0 && pace > .01f) { var grip = 1 - MathF.Exp(-Dt * (air.In ? 7 : Slide != 0 ? 8.5f : 15));   // (thrown by a ramp it's steered as well: over to where it's to land)
            var dir = Vector2.Lerp(Speed / pace, v < 0 ? -f : f, grip); Speed = Vector2.Normalize(dir) * pace; }
        // right behind somebody for a while: pulled along, and past them
        var behind = false; if(others != null && goes && v > Top * .7f && knocks.Spin <= 0 && tank.Boost <= 0) foreach(var o in others) { var d = new Vector2(o.At.X - at.X, o.At.Y - at.Y); if(Vector2.Dot(d, f) is > .16f and < 2.2f && MathF.Abs(f.X * d.Y - f.Y * d.X) < .15f && Vector2.Dot(o.Speed, f) > Top * .55f) { behind = true; break; } }
        tank.Draft = behind ? tank.Draft + Dt : MathF.Max(0, tank.Draft - Dt * 2); if(tank.Draft > 1.1f) { tank.Draft = 0; Push(.75f); Fills(.08f); did |= RaceDid.Draft | RaceDid.Boost; }
        // others: apart again, and what they had in them shared
        if(others != null) foreach(var o in others) {
            var d = new Vector2(at.X - o.At.X, at.Y - o.At.Y); var near = Round * (knocks.Size + o.Size); var far = d.Length(); if(far >= near || MathF.Abs(at.Z - o.At.Z) > .12f) continue; var n = far > .001f ? d / far : new Vector2(-f.Y, f.X); var light = o.Size * o.Size / (o.Size * o.Size + knocks.Size * knocks.Size);
            at.X += n.X * (near - far) * light; at.Y += n.Y * (near - far) * light; var closing = Vector2.Dot(o.Speed - Speed, n); if(closing > 0) { Speed += n * MathF.Min(closing, 1.6f) * 1.55f * light; if(closing > .30f) did |= RaceDid.Bumped; }
        }
        at.X += Speed.X * Dt; at.Y += Speed.Y * Dt; var was = course.S; (course.S, course.Off) = Track.On(at, ref hint); var half = Track.HalfAt(course.S); OffRoad = MathF.Abs(course.Off) > half - .01f; var most = half + RaceTrack.Grass - Wide * knocks.Size;
        if(MathF.Abs(course.Off) > most) {
            var out_ = MathF.Sign(course.Off); var w = Track.Along(course.S); var n = new Vector2(-w.Y, w.X) * out_; var by = MathF.Abs(course.Off) - most; at.X -= n.X * by; at.Y -= n.Y * by; course.Off = out_ * most; var hard = Vector2.Dot(Speed, n);
            if(hard > 0) { Speed -= n * hard * 1.55f; Speed *= 1 - MathF.Min(.22f, hard * .16f) * (hard > .20f ? 1 : .15f); if(hard > .35f) { did |= RaceDid.Bumped; if(hard > 1.0f) (Slide, Charge) = (0, 0); } }
            // (its nose along the fence again: nobody gets stuck there)
            var nose = Vector2.Dot(Front, n); if(nose > 0) { var turn = w.X * Front.Y - w.Y * Front.X; Yaw += (Vector2.Dot(Front, w) >= 0 ? -MathF.Sign(turn) : MathF.Sign(turn)) * Dt * (1.2f + 2.2f * nose); }
        }
        var high = Track.Floor(course.S, course.Off); var rises = (high - air.Ground) / Dt; air.Ground = high;
        if(air.In) {
            // (over a jump, not a hop: Space, and it goes over once - a push when it's down again)
            if(pressed && !air.Hopped && !air.Tricked && knocks.Spin <= 0) { air.Tricked = true; air.Flip = .001f; air.Perfect = air.Ramp >= 0 && MathF.Abs(air.Apex - air.For) < TrickNear; if(air.Ramp < 0) air.Up += .30f; did |= air.Perfect ? RaceDid.Trick | RaceDid.Perfect : RaceDid.Trick; }
            air.For += Dt; air.Up -= air.Falls * Dt; at.Z += air.Up * Dt;
            if(at.Z <= high) {
                if(air.Up < rises - .35f) did |= RaceDid.Landed; if(air.Tricked) { Push(air.Perfect ? 1.1f : .50f); Fills(air.Perfect ? .24f : .10f); did |= RaceDid.Boost; }
                if(air.Ramp >= 0) { var j = Track.Jumps[air.Ramp]; if(Track.From(j.From, course.S) >= 0 && Track.From(course.S, j.To) >= 0 && MathF.Abs(course.Off - j.Land) < RaceJump.LandHalf + .03f) { Push(.80f); Fills(.14f); did |= RaceDid.Target | RaceDid.Boost; } }
                (at.Z, air.Up, air.In, air.Hopped, air.Tricked, air.Perfect, air.Ramp, air.For, air.Falls) = (high, 0, false, false, false, false, -1, 0, Drop);
            }
        }
        else if(at.Z - high > .5f * Drop * Dt * Dt * 9 + .0015f || rises < air.Rose - Drop * Dt * 6) { air.In = true; air.Hopped = false; air.Up = Math.Clamp(air.Rose > 0 ? air.Rose * 1.5f : air.Rose, -.3f, 1.2f); at.Z += air.Up * Dt; if(at.Z <= high) (at.Z, air.In) = (high, false); } else at.Z = high;
        // up a ramp and off it: up there as long as that one throws you, however fast it was taken. Over a pad: a push
        if(goes && air.Ramp < 0 && knocks.Spin <= 0 && at.Z < high + RaceJump.High + .05f && Along > Top * .40f) { var on_ = Track.From(was, course.S); for(var i = 0; i < Track.Jumps.Length; i++) { var j = Track.Jumps[i]; if(Track.From(was, j.S) is >= 0 and var to && to < on_ && MathF.Abs(course.Off - j.Off) < RaceJump.Half) { air.Falls = 8 * JumpHigh / (j.Air * j.Air); at.Z = Track.High(course.S) + RaceJump.High + .002f; var drops = at.Z - Track.High(course.S + Along * j.Air); (air.Up, air.In, air.Hopped, air.Tricked, air.Ramp, air.For, Slide, Charge) = (air.Falls * j.Air / 2 - drops / j.Air, true, false, false, i, 0, 0, 0); air.Apex = air.Up / air.Falls;   // (down again when it's meant to, whether the road goes on up or down behind it)
                did |= RaceDid.Launch; break; } }
            if(!air.In) foreach(var p in Track.Pads) if(Track.From(was, p.S) is >= 0 and var to && to < on_ && MathF.Abs(course.Off - p.Off) < RacePad.Half + .04f) { Push(.75f); did |= RaceDid.Pad | RaceDid.Boost; } }
        if(air.Flip > 0 && (air.Flip += Dt / .42f) >= 1) air.Flip = 0; air.Rose = rises; var ds = course.S - was; if(ds > Track.Length / 2) ds -= Track.Length; else if(ds < -Track.Length / 2) ds += Track.Length; course.Run += ds;
        course.Wrong = goes && Vector2.Dot(Speed, Track.Along(course.S)) < -.15f ? course.Wrong + Dt : 0; course.Backwards = course.Wrong > .8f; if(course.Backwards) did |= RaceDid.Wrong;
        var lap = (int)MathF.Floor(course.Run / Track.Length); if(lap > course.Lap) { course.Lap = lap; if(!Done) { did |= RaceDid.Lap; if(course.Lap >= course.Laps) { course.DoneAt = course.Time - (course.Run - course.Laps * Track.Length) / MathF.Max(.3f, pace); did |= RaceDid.Done; } } }
        return did;
    }
    private const float Helps = .58f; public const float SlideFree = .14f, SlideIn = .58f, SlideOut = -.03f;   // (how tight a slide is, 1/m: left alone, steered in, steered out. The bends are up to .32)
            // (from how far out on the road it's helped)
}

// What a kart keeps between two steps (RaceCar.cs), by what it's about: put back all at once as it's placed.

/// <summary>A kart off the ground.</summary>
internal struct RaceAir {
    public float Up, Ground, Rose, Falls, For, Apex;   // (Ground: the road under it; Rose: how fast that came up, the last step; Falls: how fast it comes down; For: up there so long; Apex: ...till it's at the top)
    public int Ramp;                                   // (the one it's been thrown by; -1: none)
    public bool In, Hopped, Tricked, Perfect;
    public float Flip;                                 // (over in the air, 0 to 1)
    public static RaceAir Down => new() { Ramp = -1, Falls = RaceCar.Drop };
}

/// <summary>What pushes a kart on.</summary>
internal struct RaceTank {
    public float Nitro, Boost, Draft, Revs;            // (Nitro: how full that is, 0 to 1; Draft: how long right behind somebody; Revs: gas before it's green)
    public bool Burns, Left;                           // (Burns: the nitro's being used; Left: it's off)
}

/// <summary>What's hit a kart, and what keeps it from that.</summary>
internal struct RaceKnocks {
    public float Safe, Big, Spin, Dizzy, Size;         // (Dizzy: seconds yet, after something's hit it)
    public bool Umbrella;
    public static RaceKnocks None => new() { Size = 1 };
}

/// <summary>How far round a kart is.</summary>
internal struct RaceLap {
    public float S, Off, Run, Wrong;
    public int Laps, Lap;
    public double Time, DoneAt;                        // (DoneAt: less than nothing, it isn't yet)
    public bool Backwards;
    public static RaceLap Of(int laps) => new() { Laps = laps, DoneAt = -1 };
}
