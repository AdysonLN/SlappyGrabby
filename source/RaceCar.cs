using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

/// <summary>What's done at the wheel: gas (below 0: brake, then backwards), the wheel (left is more than nothing), sliding.</summary>
public struct RaceInput { public float Gas, Steer; public bool Slide, Nitro; }
/// <summary>Another kart, as it's seen here: to be bumped into.</summary>
public readonly record struct RaceOther(Vector3 At, Vector2 Speed, float Size, int Who);
public enum RaceThing { None, Fizz, Soap, Cork, Umbrella, Cake }
/// <summary>What came of a step, for sounds and such.</summary>
[Flags] public enum RaceDid { None = 0, Bumped = 1, Hit = 2, Landed = 4, Boost = 8, Lap = 16, Done = 32, Hopped = 64, Shielded = 128, Wrong = 256, Rocket = 512, Draft = 1024, Trick = 2048, Spark = 4096, Pad = 8192, Target = 16384, Perfect = 32768, Launch = 65536, Nitro = 131072, Early = 262144, Turn = 524288 }

// A little kart: how it drives. Sixty steps a second, whatever the game's frames do. Each one's worked out where it's driven; the others are told where it is. Metres and seconds, as on the track.
public sealed class RaceCar {
    public const float Dt = 1 / 60f, Round = .078f, Wide = .064f, Drop = 6.5f;   // (Round: how near two of them get, each; Wide: from its middle to its side; Drop: how fast things fall)
    public static readonly float[] Tops = { 2.70f, 3.38f, 4.06f }; public const float TrickNear = .22f, JumpHigh = .48f;   // (TrickNear: how near the top of a jump a trick's a perfect one, seconds)
    public readonly RaceTrack Track; public Vector3 At; public Vector2 Speed; public float Yaw, Up;   // (Yaw: 0 along x, turning left)
    public float Top = Tops[1], Handy = 1, Steer, Charge, Boost, Spin, Safe, Big, Size = 1, Slip, Ground; public int Slide, Hint = -1; public float Flip, Draft; private float revs, last3; private bool slideWas, hopped, tricked; public bool Pulled = true; public int Ramp = -1; public float AirFor; private float fall = Drop; private bool perfect;   // (Ramp: the one it's been thrown by; AirFor: how long it's been up)
    /// <summary>How long yet to the top of the jump it's on (below 0: past it). Null: not on one, or the trick's been done.</summary>
    public float? ToTop => Ramp >= 0 && InAir && !tricked ? apex - AirFor : null; private float apex;
    private void Push(float long_) => Boost = MathF.Min(3.4f, Boost + long_);
    /// <summary>Somebody's hopped right beside it.</summary>
    public void Shoved(Vector2 way) { if(Safe > 0 || InAir || Spin > 0 || Done) return; Speed += way * 1.25f; (Slide, Charge) = (0, 0); Safe = MathF.Max(Safe, .65f); }   // (Flip: over in the air, 0 to 1; Draft: how long right behind somebody; revs: gas before it's green)
    public bool Umbrella, InAir, OffRoad, Backwards, Burns; public float Nitro, Dizzy; private bool left_; private float against;   // (Nitro: how full that is, 0 to 1; Burns: it's being used; Dizzy: seconds yet, after something's hit it)
    public const float NitroLasts = 2.6f, NitroLeast = .10f, StartBest = .30f, StartGood = .80f;
    /// <summary>Some more in the tank: for a slide, a trick, landing where it's painted.</summary>
    public void Fills(float some) => Nitro = Math.Clamp(Nitro + some, 0, 1);
    // (how it was a step ago: what's shown lies between that and now, however many frames there are to a step)
    public (Vector3 At, float Yaw, float S, float Off, float Slip, float Size, float Steer, float Flip) Before;
    public float S, Off, Run; public int Laps = 3, Lap; public double Time, DoneAt = -1; private float wrong;
    public RaceCar(RaceTrack track) => Track = track;
    public Vector2 Front => new(MathF.Cos(Yaw), MathF.Sin(Yaw)); public float Along => Vector2.Dot(Speed, Front); public bool Done => DoneAt >= 0;
    /// <summary>How well the slide's been held: 1 a little push when it's let go, 2 a longer one, 3 a long one.</summary>
    public int Sparks => Slide == 0 ? 0 : Charge > 1.7f ? 3 : Charge > 1.0f ? 2 : Charge > .42f ? 1 : 0;
    /// <summary>How far round it's turned off the way it goes, sliding.</summary>
    public static float SlipOf(int slide, float steer) => slide == 0 ? 0 : slide * (.42f + .20f * steer * slide);

    public void Place(float s, float off) {
        S = Track.Wrap(s); Off = off; Run = s > Track.Length / 2 ? s - Track.Length : s; At = Track.Point(s, off); var w = Track.Along(s); Yaw = MathF.Atan2(w.Y, w.X); Speed = default; Hint = (int)(S / Track.Step) % Track.Count; Ground = At.Z;
        (Up, Steer, Charge, Boost, Spin, Safe, Big, Size, Slip, Slide, Lap, Time, DoneAt, wrong) = (0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, -1, 0); Umbrella = InAir = OffRoad = Backwards = slideWas = hopped = tricked = false; (Flip, Draft, revs, Ramp, AirFor, fall, perfect) = (0, 0, 0, -1, 0, Drop, false); (Nitro, Dizzy, Burns, left_, against) = (0, 0, false, false, 0); Before = (At, Yaw, S, Off, 0, 1, 0, 0);
    }
    public bool Hit() { if(Safe > 0 || Spin > 0 || Big > 0) return false; if(Umbrella) { Umbrella = false; Safe = .8f; return false; } (Spin, Slide, Charge, Boost, Dizzy, Burns) = (1.05f, 0, 0, 0, 2.6f, false); Up = MathF.Max(Up, .55f); InAir = true; At.Z += .002f; return true; }
    public void Fizz(float long_) => Boost = MathF.Max(Boost, long_);

    /// <summary>One step. goes: the lights are out.</summary>
    public RaceDid Step(RaceInput on, bool goes, List<RaceOther>? others = null) {
        var did = RaceDid.None; Before = (At, Yaw, S, Off, Slip, Size, Steer, Flip); Dizzy = MathF.Max(0, Dizzy - Dt);
        // (gas right before it's green, or as it is: off like a rocket. Too early: nothing)
        if(!goes && !Done) { revs = on.Gas > .5f ? revs + Dt : 0; left_ = false; }
        else if(!left_ && !Done) {
            if(revs > 0) { left_ = true; if(revs <= StartGood) { Boost = revs <= StartBest ? 1.7f : .85f; did |= RaceDid.Rocket | RaceDid.Boost | (revs <= StartBest ? RaceDid.Perfect : 0); if(revs <= StartBest) Fills(.25f); } else did |= RaceDid.Early; revs = 0; }
            else if(on.Gas > .5f) { left_ = true; if(Time < .25) { Boost = Time < .10 ? 1.7f : .85f; did |= RaceDid.Rocket | RaceDid.Boost | (Time < .10 ? RaceDid.Perfect : 0); } } else if(Time > .25) left_ = true;
        }
        // (the tank: as long as it's held)
        var burnt = Burns; Burns = on.Nitro && goes && !Done && Spin <= 0 && Nitro > (Burns ? 0 : NitroLeast); if(Burns) { Nitro = MathF.Max(0, Nitro - Dt / NitroLasts); Boost = MathF.Max(Boost, .12f); if(!burnt) did |= RaceDid.Nitro | RaceDid.Boost; }
        var pressed = on.Slide && !slideWas; slideWas = on.Slide; if(goes) Time += Dt; if(!goes || Done && Spin <= 0 && Along < .02f && Done) on = goes ? new RaceInput { Steer = 0 } : new RaceInput { Steer = on.Steer };
        Safe = MathF.Max(0, Safe - Dt); Big = MathF.Max(0, Big - Dt); Size += ((Big > 0 ? 1.55f : 1) - Size) * (1 - MathF.Exp(-Dt * 9)); // (into it by and by, a tap's only a little; out of it at once)
        var wants = Math.Clamp(on.Steer, -1, 1); var eases = Dt * (Slide != 0 ? 7f : MathF.Abs(wants) < MathF.Abs(Steer) || wants * Steer < 0 ? 11f : 4.6f); Steer += Math.Clamp(wants - Steer, -eases, eases);
        var f = Front; var v = Vector2.Dot(Speed, f); var side = Speed - f * v; var top = Top * Handy * (Slide != 0 ? .98f : 1) * (Big > 0 ? 1.08f : 1); if(OffRoad && Boost <= 0 && Big <= 0) top *= .60f; if(Boost > 0) top = Top * (Burns ? 1.52f : 1.40f) * Handy;
        if(Spin > 0) { Spin -= Dt; v *= MathF.Exp(-Dt * 3.2f); side *= MathF.Exp(-Dt * 4); if(Spin <= 0) Safe = 1.6f; }
        else {
            if(Boost > 0) { Boost -= Dt; v += (top - v) * (1 - MathF.Exp(-Dt * 9)); }
            else if(on.Gas > .05f) v += v < top ? on.Gas * Dt * 6.3f * Handy * MathF.Max(.10f, 1.05f - MathF.Max(0, v) / top) * (v < 0 ? 2.5f : 1) : -Dt * MathF.Min(4.0f, (v - top) * 2.6f + .2f);
            else if(on.Gas < -.05f) v += v > .02f ? on.Gas * Dt * 5.0f : v > -Top * .32f ? on.Gas * Dt * 2.0f : 0;
            else v -= MathF.Sign(v) * MathF.Min(MathF.Abs(v), Dt * (.45f + .40f * MathF.Abs(v)));
            // (the slide: begun while it's turned or the road does, over once it's let go, or too slow)
            var road = Track.BendAt(S + v * .10f);
            if(Slide == 0) { if(on.Slide && !InAir && goes && v > Top * .40f && (MathF.Abs(on.Steer) > .3f || MathF.Abs(road) > .14f / RaceTrack.Grown && !pressed)) { Slide = MathF.Abs(on.Steer) > .3f ? MathF.Sign(on.Steer) : MathF.Sign(road); Charge = against = 0; last3 = 0; Up = .30f; InAir = hopped = true; At.Z += .001f; did |= RaceDid.Hopped; } else if(pressed && !InAir && goes && v > Top * .3f) { Up = .36f; InAir = hopped = true; At.Z += .001f; did |= RaceDid.Hopped; } }
            else if(!on.Slide || v < Top * .35f) { var s = Sparks; Slide = 0; Charge = 0; if(s > 0 && v >= Top * .35f) { Fills(s * .05f); Push(s switch { 3 => 1.6f, 2 => 1.05f, _ => .55f }); did |= RaceDid.Boost; } }
            float turn;
            // (sliding, it goes round with the road by itself; the wheel only takes it further in or further out, and no further than there's road. Turned the other way for a moment, it's a slide that way)
            if(Slide != 0) {
                var w = Track.Along(S); var lies = MathF.Atan2(w.X * f.Y - w.Y * f.X, Vector2.Dot(w, f)); var room = Track.HalfAt(S); var side_ = MathF.Sign(Steer); var over = Math.Clamp((Off * side_ / room - .42f) / .34f, 0, 1); turn = v * road / MathF.Max(.4f, 1 - road * Off) + (Steer * .50f * (1 - over) - side_ * over * .10f - lies) * 6f; if(!InAir) { Charge += Dt; Fills(Dt * .11f); } if(Sparks > last3) did |= RaceDid.Spark; last3 = Sparks; against = Steer * Slide < -.5f && turn * Slide < 0 ? against + Dt : 0; if(against > .22f) (Slide, against) = (-Slide, 0); }
            else { var t = Math.Clamp(MathF.Abs(v) / Top, 0, 1.3f); turn = Steer * MathF.Max(MathF.Abs(v), on.Gas > .05f && MathF.Abs(Steer) > .3f ? .14f : 0) * MathF.Sign(v < -.02f ? -1 : 1) / (.30f + 1.36f * t); }
            // (near the edge and on the way out: turned back along the road a little, as much as it needs. Steered out on purpose, less)
            if(goes && v > 0) { var w = Track.Along(S); var out_ = MathF.Sign(Off); var go = Speed.LengthSquared() > .05f ? Vector2.Normalize(Speed) : f; var aim = MathF.Atan2(w.X * go.Y - w.Y * go.X, Vector2.Dot(w, go));   // (by the way it goes, not by its nose)
                 var near = Math.Clamp((MathF.Abs(Off) / MathF.Max(.1f, Track.HalfAt(S)) - Helps) / (1 - Helps), 0, 1); if(aim * out_ > 0) turn -= aim * near * (on.Steer * out_ > .3f && Slide == 0 ? 4.5f : Slide != 0 ? 11.0f : 8.0f) * MathF.Min(1, v / Top + .2f); }
            Yaw += turn * Dt * (InAir ? Ramp >= 0 ? .75f : .55f : 1); if(!InAir) side *= MathF.Exp(-Dt * 12);
        }
        // (the front's turned: what it had is a bit sideways now)
        Speed = f * v + side; Slip += (SlipOf(Slide, Steer) - Slip) * (1 - MathF.Exp(-Dt * 10)); var pace = Speed.Length(); f = Front;
        if((!InAir || Ramp >= 0) && Spin <= 0 && pace > .01f) { var grip = 1 - MathF.Exp(-Dt * (InAir ? 7 : 15));   // (thrown by a ramp it's steered as well: over to where it's to land)
            var dir = Vector2.Lerp(Speed / pace, v < 0 ? -f : f, grip); Speed = Vector2.Normalize(dir) * pace; }
        // right behind somebody for a while: pulled along, and past them
        var behind = false; if(others != null && Pulled && goes && v > Top * .7f && Spin <= 0 && Boost <= 0) foreach(var o in others) { var d = new Vector2(o.At.X - At.X, o.At.Y - At.Y); if(Vector2.Dot(d, f) is > .16f and < 2.2f && MathF.Abs(f.X * d.Y - f.Y * d.X) < .15f && Vector2.Dot(o.Speed, f) > Top * .55f) { behind = true; break; } }
        Draft = behind ? Draft + Dt : MathF.Max(0, Draft - Dt * 2); if(Draft > 1.1f) { Draft = 0; Push(.75f); Fills(.08f); did |= RaceDid.Draft | RaceDid.Boost; }
        // others: apart again, and what they had in them shared
        if(others != null) foreach(var o in others) {
            var d = new Vector2(At.X - o.At.X, At.Y - o.At.Y); var near = Round * (Size + o.Size); var far = d.Length(); if(far >= near || MathF.Abs(At.Z - o.At.Z) > .12f) continue; var n = far > .001f ? d / far : new Vector2(-f.Y, f.X); var light = o.Size * o.Size / (o.Size * o.Size + Size * Size);
            At.X += n.X * (near - far) * light; At.Y += n.Y * (near - far) * light; var closing = Vector2.Dot(o.Speed - Speed, n); if(closing > 0) { Speed += n * MathF.Min(closing, 1.6f) * 1.55f * light; if(closing > .30f) did |= RaceDid.Bumped; }
        }
        At.X += Speed.X * Dt; At.Y += Speed.Y * Dt; var was = S; (S, Off) = Track.On(At, ref Hint); var half = Track.HalfAt(S); OffRoad = MathF.Abs(Off) > half - .01f; var most = half + RaceTrack.Grass - Wide * Size;
        if(MathF.Abs(Off) > most) {
            var out_ = MathF.Sign(Off); var w = Track.Along(S); var n = new Vector2(-w.Y, w.X) * out_; var by = MathF.Abs(Off) - most; At.X -= n.X * by; At.Y -= n.Y * by; Off = out_ * most; var hard = Vector2.Dot(Speed, n);
            if(hard > 0) { Speed -= n * hard * 1.55f; Speed *= 1 - MathF.Min(.22f, hard * .16f) * (hard > .20f ? 1 : .15f); if(hard > .35f) { did |= RaceDid.Bumped; if(hard > 1.0f) (Slide, Charge) = (0, 0); } }
            // (its nose along the fence again: nobody gets stuck there)
            var nose = Vector2.Dot(Front, n); if(nose > 0) { var turn = w.X * Front.Y - w.Y * Front.X; Yaw += (Vector2.Dot(Front, w) >= 0 ? -MathF.Sign(turn) : MathF.Sign(turn)) * Dt * (1.2f + 2.2f * nose); }
        }
        var high = Track.Floor(S, Off); var rises = (high - Ground) / Dt; Ground = high;
        if(InAir) {
            // (over a jump, not a hop: Space, and it goes over once - a push when it's down again)
            if(pressed && !hopped && !tricked && Spin <= 0) { tricked = true; Flip = .001f; perfect = Ramp >= 0 && MathF.Abs(apex - AirFor) < TrickNear; if(Ramp < 0) Up += .30f; did |= perfect ? RaceDid.Trick | RaceDid.Perfect : RaceDid.Trick; }
            AirFor += Dt; Up -= fall * Dt; At.Z += Up * Dt;
            if(At.Z <= high) {
                if(Up < rises - .35f) did |= RaceDid.Landed; if(tricked) { Push(perfect ? 1.1f : .50f); Fills(perfect ? .24f : .10f); did |= RaceDid.Boost; }
                if(Ramp >= 0) { var j = Track.Jumps[Ramp]; if(Track.From(j.From, S) >= 0 && Track.From(S, j.To) >= 0 && MathF.Abs(Off - j.Land) < RaceJump.LandHalf + .03f) { Push(.80f); Fills(.14f); did |= RaceDid.Target | RaceDid.Boost; } }
                (At.Z, Up, InAir, hopped, tricked, perfect, Ramp, AirFor, fall) = (high, 0, false, false, false, false, -1, 0, Drop);
            }
        }
        else if(At.Z - high > .5f * Drop * Dt * Dt * 9 + .0015f || rises < last - Drop * Dt * 6) { InAir = true; hopped = false; Up = Math.Clamp(last > 0 ? last * 1.5f : last, -.3f, 1.2f); At.Z += Up * Dt; if(At.Z <= high) (At.Z, InAir) = (high, false); } else At.Z = high;
        // up a ramp and off it: up there as long as that one throws you, however fast it was taken. Over a pad: a push
        if(goes && Ramp < 0 && Spin <= 0 && At.Z < high + RaceJump.High + .05f && Along > Top * .40f) { var on_ = Track.From(was, S); for(var i = 0; i < Track.Jumps.Length; i++) { var j = Track.Jumps[i]; if(Track.From(was, j.S) is >= 0 and var to && to < on_ && MathF.Abs(Off - j.Off) < RaceJump.Half) { fall = 8 * JumpHigh / (j.Air * j.Air); At.Z = Track.High(S) + RaceJump.High + .002f; var drops = At.Z - Track.High(S + Along * j.Air); (Up, InAir, hopped, tricked, Ramp, AirFor, Slide, Charge) = (fall * j.Air / 2 - drops / j.Air, true, false, false, i, 0, 0, 0); apex = Up / fall;   // (down again when it's meant to, whether the road goes on up or down behind it)
                did |= RaceDid.Launch; break; } }
            if(!InAir) foreach(var p in Track.Pads) if(Track.From(was, p.S) is >= 0 and var to && to < on_ && MathF.Abs(Off - p.Off) < RacePad.Half + .04f) { Push(.75f); did |= RaceDid.Pad | RaceDid.Boost; } }
        if(Flip > 0 && (Flip += Dt / .42f) >= 1) Flip = 0; last = rises; var ds = S - was; if(ds > Track.Length / 2) ds -= Track.Length; else if(ds < -Track.Length / 2) ds += Track.Length; Run += ds;
        wrong = goes && Vector2.Dot(Speed, Track.Along(S)) < -.15f ? wrong + Dt : 0; Backwards = wrong > .8f; if(Backwards) did |= RaceDid.Wrong;
        var lap = (int)MathF.Floor(Run / Track.Length); if(lap > Lap) { Lap = lap; if(!Done) { did |= RaceDid.Lap; if(Lap >= Laps) { DoneAt = Time - (Run - Laps * Track.Length) / MathF.Max(.3f, pace); did |= RaceDid.Done; } } }
        return did;
    }
    private float last; private const float Helps = .58f;         // (from how far out on the road it's helped)
}

// Whoever nobody's driving: a wooden doll. Looks along the road, a bit to the inside of the bends, brakes where it has to, slides where that's quicker.
public sealed class RaceDoll {
    public readonly RaceCar Car; public readonly int Level; private readonly Random any; private float line, wants, thinks, stuck, push = 1; private int way = -1; private bool ramps, tries; private readonly int seed; public float Holds;   // (Holds: how long yet it keeps what it's got)
    public RaceDoll(RaceCar car, int level, int seed, float top) { (this.top, this.seed) = (top, seed); (Car, Level, any) = (car, level, new Random(seed)); line = (float)(any.NextDouble() * 2 - 1); Car.Handy = new[] { .81f, .89f, .97f }[level] * (1 + (float)(any.NextDouble() - .5) * .05f); Car.Pulled = false; }   // (Pulled: not dolls, a row of them was never to be caught)
    /// <summary>ahead: how far in front of the nearest player it is (metres of road): waits a bit for them, hurries a bit after them. soap: what lies on the road.</summary>
    public RaceInput Drive(float ahead, List<(float S, float Off)> soap, List<RaceOther> others, bool wantsBox, Func<int, bool> box) {
        var c = Car; var t = c.Track; var v = MathF.Max(0, c.Along); thinks -= RaceCar.Dt; if(thinks <= 0) { thinks = .7f + (float)any.NextDouble() * 1.6f; line = (float)(any.NextDouble() * 2 - 1) * (Level == 0 ? .8f : .5f); }
        push += (Math.Clamp(1 - ahead * (Level == 2 ? .008f : .016f), Level == 2 ? .88f : .78f, Level == 2 ? 1.05f : 1.08f) - push) * RaceCar.Dt * 1.6f; c.Top = top * push;
        // where to: a bit on, to the inside of what's coming
        var look = .36f + .36f * v; float bend = 0, sharp = 0; for(var i = 0; i < 8; i++) { var k = t.BendAt(c.S + (.2f + i * .28f) * RaceTrack.Grown) * RaceTrack.Grown; bend += k / 8; if(MathF.Abs(k) > MathF.Abs(sharp)) sharp = k; }
        var half = t.HalfAt(c.S + look) - .075f; var to = Math.Clamp(bend * 2.4f, -1, 1) * half * .75f + line * half * .60f * (1 - Math.Min(1, MathF.Abs(bend) * 2.6f));
        // the ramp, or the pad beside it: one of them's taken; thrown up, over to where it's to land
        if(c.Ramp >= 0) to = t.Jumps[c.Ramp].Land; else for(var i = 0; i < t.Jumps.Length; i++) { var j = t.Jumps[i]; var d = t.From(c.S, j.S); if(d is < 0 or > 3.4f * RaceTrack.Grown) continue; if(way != i) { way = i; ramps = (seed * 7 + i * 5 + c.Lap * 3) % 8 < 3 + Level * 2; tries = any.NextDouble() < .25 + Level * .3; } if(ramps) to = j.Off; else foreach(var pad in t.Pads) if(MathF.Abs(t.From(j.S, pad.S)) < 1.2f * RaceTrack.Grown) to = pad.Off; break; }
        if(wantsBox) for(var i = 0; i < t.Boxes.Length; i++) { var d = t.Wrap(t.Boxes[i].S - c.S); if(d < 2.4f * RaceTrack.Grown && box(i)) { var o = t.Boxes[i].Off; if(MathF.Abs(o - c.Off) < .30f) { to = o; break; } } }
        foreach(var (s, off) in soap) { var d = t.Wrap(s - c.S); if(d < .9f && MathF.Abs(off - to) < .12f && (Level > 0 || (int)(s * 10) % 3 == 0)) to = off > 0 ? off - .15f : off + .15f; }
        foreach(var o in others) { var d = new Vector2(o.At.X - c.At.X, o.At.Y - c.At.Y); var f = c.Front; var on = Vector2.Dot(d, f); var by = f.X * d.Y - f.Y * d.X; if(on is > .05f and < .42f && MathF.Abs(by) < .13f && Vector2.Dot(o.Speed, f) < v + .05f) to += by > 0 ? -.13f : .13f; }
        wants += (Math.Clamp(to, -half, half) - wants) * (1 - MathF.Exp(-RaceCar.Dt * 7)); var p = t.Point(c.S + look, wants); var turn = Wrapped(MathF.Atan2(p.Y - c.At.Y, p.X - c.At.X) - c.Yaw);
        var input = new RaceInput { Gas = 1, Steer = Math.Clamp(turn * (c.Slide != 0 ? 2.6f : 3.4f), -1, 1) };
        // how fast the next stretch lets it
        var slow = false; for(var d = .08f; d < 1.4f; d += .12f) { var k = MathF.Abs(t.BendAt(c.S + d * RaceTrack.Grown)) * RaceTrack.Grown; if(k < .5f) continue; var r = 1 / k + .25f; var can = c.Top * Math.Clamp((r - .26f) / 1.2f, .5f, 2) + d * (Level == 0 ? .6f : 1.1f); if(c.Slide != 0 || Level > 0 && k > .55f) can *= 1.35f; if(v > can) slow = true; }
        input.Nitro = MathF.Abs(sharp) < .30f && !slow && c.Nitro > (c.Burns ? 0 : .45f + .15f * (seed % 3)); if(slow) input.Gas = v > c.Top * .5f ? -.6f : .1f;
        if(Level > 0 && MathF.Abs(sharp) > (Level == 2 ? .27f : .33f) && c.Slide == 0 && MathF.Sign(sharp) == MathF.Sign(input.Steer) && MathF.Abs(input.Steer) > .32f && v > c.Top * .55f) input.Slide = true;
        if(c.Slide != 0) { input.Slide = MathF.Abs(bend) > .16f && MathF.Sign(bend) == c.Slide || c.Charge is > .28f and < .55f && MathF.Abs(turn) < .5f; if(turn * c.Slide < -.25f) input.Slide = false; }
        if(c.Ramp >= 0) input.Slide = tries && c.ToTop is < .10f; else if(c.Slide == 0) foreach(var j in t.Jumps) if(t.From(c.S, j.S) is > 0 and < 2.2f) input.Slide = false;
        // (nose in something: back a bit)
        stuck = MathF.Abs(v) < .10f && c.Spin <= 0 && c.Time > 1 ? stuck + RaceCar.Dt : MathF.Max(0, stuck - RaceCar.Dt * 2); if(stuck > 1.2f) backs = .7f; if(backs > 0) { backs -= RaceCar.Dt; stuck = 0; input = new RaceInput { Gas = -1, Steer = -input.Steer }; } return input;
    }
    private float backs; private readonly float top;
    private static float Wrapped(float a) { while(a > MathF.PI) a -= MathF.Tau; while(a < -MathF.PI) a += MathF.Tau; return a; }
}
