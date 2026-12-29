using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

namespace SlappyProps;

/// <summary>How far a race has got.</summary>
public enum RacePhase { Waits, Lights, Races, Over }

/// <summary>How a race stands, as whoever put the track up tells it: who sits in which kart, how many rounds, when it starts, how it came out.</summary>
public sealed class RaceTold {
    public const int Karts = 8, KartsWere = 16;   // (KartsWere: what an older plugin still tells of. Whoever sits in one past the eighth isn't in it here)
    public int Race, Laps = 3, Speed = 1; public bool Things = true; public RacePhase Phase; public double Start, Ended;   // (Ended: when the last of them was home)
    public readonly string[] Who = new string[Karts]; public readonly bool[] Ready = new bool[Karts]; public readonly double[] Times = new double[Karts]; public readonly int[] Spot = new int[Karts];
    public RaceTold() { Array.Fill(Who, string.Empty); }
    public int Of(string who) => Array.IndexOf(Who, who); public int People { get { var n = 0; for(var i = 0; i < Karts; i++) if(Sits(i)) n++; return n; } } public int All { get { var n = 0; foreach(var w in Who) if(w.Length > 0) n++; return n; } }
    /// <summary>Somebody's in it. Left: they were home already and got out, their kart's gone, how they came in stays.</summary>
    public bool Sits(int kart) => Who[kart].Length > 0 && Who[kart][0] != Left; public const char Left = '~';
    public string Say() {
        var t = new StringBuilder(260); t.Append(CultureInfo.InvariantCulture, $"2.{Race}.{(int)Phase}.{Laps}.{Speed}.{(Things ? 1 : 0)}.0.1.{(int)Math.Round(Start * 100)}.{(int)Math.Round(Ended * 100)}");
        for(var i = 0; i < Karts; i++) if(Who[i].Length > 0) t.Append(CultureInfo.InvariantCulture, $".{i}:{Who[i]}:{Spot[i]}:{(Ready[i] ? 1 : 0)}:{(int)Math.Round(Times[i] * 100)}"); return t.ToString();
    }
    public static RaceTold? Hear(string line) {
        if(line.Length is < 10 or > 700) return null; var q = line.Split('.'); if(q.Length is < 10 or > 10 + KartsWere || q[0] != "2") return null; var n = new int[10]; for(var i = 1; i < 10; i++) if(!int.TryParse(q[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i])) return null;
        if(n[2] is < 0 or > 3) return null; var g = new RaceTold { Race = n[1] & 63, Phase = (RacePhase)n[2], Laps = Math.Clamp(n[3], 1, 9), Speed = Math.Clamp(n[4], 0, 2), Things = n[5] != 0, Start = Math.Clamp(n[8], 0, 100000000) / 100.0, Ended = Math.Clamp(n[9], 0, 100000000) / 100.0 };
        for(var i = 10; i < q.Length; i++) { var p = q[i].Split(':'); if(p.Length != 5 || !int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var k) || k >= KartsWere || p[1].Length is 0 or > 24 || k < Karts && g.Who[k].Length > 0 || !int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var spot) || spot >= KartsWere || !int.TryParse(p[4], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var time)) return null; if(p[1] == "*" || k >= Karts) continue; if(g.Of(p[1]) >= 0) return null; (g.Who[k], g.Spot[k], g.Ready[k], g.Times[k]) = (p[1], spot % Karts, p[3] == "1", Math.Clamp(time, -1, 1000000) / 100.0); }
        return g;
    }
}
/// <summary>What somebody at a track asks of whoever runs it.</summary>
public sealed class RaceWish {
    public int Kart = -1, Race; public bool Ready;
    public string Say() => $"{Kart + 1}.{Race}.{(Ready ? 1 : 0)}";
    public static RaceWish? Hear(string line) { var q = line.Split('.'); return line.Length < 16 && q.Length == 3 && int.TryParse(q[0], out var k) && k is >= 0 and <= RaceTold.Karts && int.TryParse(q[1], out var r) ? new RaceWish { Kart = k - 1, Race = r & 63, Ready = q[2] == "1" } : null; }
}

/// <summary>Numbers as letters: 91 of them, none that would need care in a message.</summary>
public static class RaceText {
    public static void Put(StringBuilder t, double v, int letters) { long most = 1; for(var i = 0; i < letters; i++) most *= 91; var n = double.IsFinite(v) ? Math.Clamp((long)Math.Round(v), 0, most - 1) : 0; for(var i = letters - 1; i >= 0; i--) { long by = 1; for(var j = 0; j < i; j++) by *= 91; var d = (int)(n / by % 91) + 35; t.Append((char)(d >= 92 ? d + 1 : d)); } }
    public static bool Good(string s) { foreach(var c in s) if(c is < (char)35 or > (char)126 or '\\') return false; return true; }
    public static long Get(string s, ref int at, int letters) { long n = 0; for(var i = 0; i < letters; i++) { var c = s[at++]; n = n * 91 + (c > 92 ? c - 36 : c - 35); } return n; }
}

/// <summary>A kart at one moment, as it's told: thirteen letters.</summary>
public struct RaceSeen {
    public const int Letters = 13; public double At; public float S, Off, Turn, Pace, Hop, Steer; public int Slide, Sparks, Lap; public bool Spin, Umbrella, Big, Boost, Done, InAir, Burns; public RaceThing Has, Next;
    public static RaceSeen Of(RaceCar c, RaceThing has, RaceThing next, double at) { var w = c.Track.Along(c.S); return new RaceSeen { At = at, S = c.S, Off = c.Off, Turn = RaceWorld.Wrapped(c.Yaw - MathF.Atan2(w.Y, w.X)), Pace = c.Along, Hop = c.At.Z - c.Track.High(c.S), Steer = c.Steer, Slide = c.Slide, Sparks = c.Sparks, Lap = (int)MathF.Floor(c.Run / c.Track.Length), Spin = c.Spin > 0, Umbrella = c.Umbrella, Big = c.Big > 0, Boost = c.Boost > 0, Done = c.Done, InAir = c.InAir, Burns = c.Burns, Has = has, Next = next }; }
    public readonly void Put(StringBuilder t, float length, double now) {
        RaceText.Put(t, S / length * 8280, 2); RaceText.Put(t, (Off / 4 + .5f) * 8280, 2); RaceText.Put(t, (Turn / MathF.Tau + .5f) * 8280, 2); RaceText.Put(t, (Pace + 1.25f) / 8.25f * 90, 1); RaceText.Put(t, Hop * 110, 1); RaceText.Put(t, (int)MathF.Round((Steer + 1) * 3) * 12 + (Slide + 1) * 4 + Sparks, 1);
        RaceText.Put(t, (Spin ? 1 : 0) + (Umbrella ? 2 : 0) + (Big ? 4 : 0) + (Boost ? 8 : 0) + (Done ? 16 : 0) + (InAir ? 32 : 0), 1); RaceText.Put(t, (int)Has + 6 * (int)Next + (Burns ? 36 : 0), 1); RaceText.Put(t, Lap + 1, 1); RaceText.Put(t, (now - At) * 100, 1);
    }
    public static RaceSeen Get(string s, ref int at, float length, double now) {
        var r = new RaceSeen { S = RaceText.Get(s, ref at, 2) / 8280f * length, Off = (RaceText.Get(s, ref at, 2) / 8280f - .5f) * 4, Turn = (RaceText.Get(s, ref at, 2) / 8280f - .5f) * MathF.Tau, Pace = RaceText.Get(s, ref at, 1) / 90f * 8.25f - 1.25f, Hop = RaceText.Get(s, ref at, 1) / 110f }; var w = (int)RaceText.Get(s, ref at, 1); r.Steer = Math.Min(w / 12, 6) / 3f - 1; r.Slide = w % 12 / 4 - 1; r.Sparks = w % 4; if(r.Slide > 1) r.Slide = 0;
        var f = RaceText.Get(s, ref at, 1); (r.Spin, r.Umbrella, r.Big, r.Boost, r.Done, r.InAir) = ((f & 1) != 0, (f & 2) != 0, (f & 4) != 0, (f & 8) != 0, (f & 16) != 0, (f & 32) != 0); var h = RaceText.Get(s, ref at, 1); r.Burns = h is >= 36 and < 72; h %= 36; (r.Has, r.Next) = ((RaceThing)(h % 6), (RaceThing)(h / 6)); r.Lap = (int)RaceText.Get(s, ref at, 1) - 1; r.At = now - RaceText.Get(s, ref at, 1) / 100.0; return r;
    }
}
/// <summary>Something on the road: soap where it was put, a cork on its way.</summary>
public sealed class RaceLaid {
    public int Id, By, To = -1; public RaceThing What; public float S, Off; public double Born; public bool Gone;   // (Gone: something's driven into it here)
    public const float CorkFast = 6.5f, CorkLives = 3.2f, SoapLives = 40; public float Life => What == RaceThing.Cork ? CorkLives : SoapLives;
    public (float S, float Off) Where(RaceWorld w, double clock) { if(What != RaceThing.Cork) return (S, Off); var age = (float)Math.Clamp(clock - Born, 0, CorkLives); var off = Off; if(To >= 0) off += (Math.Clamp(w.Karts[To].Off, -.7f * RaceTrack.Grown, .7f * RaceTrack.Grown) - off) * MathF.Min(1, age * 1.1f); return (w.Track.Wrap(S + CorkFast * age), off); }
}

// A race as it's seen on one screen: the karts, what's on the road. Your own you drive here (Mine); the others are where they'd be by now, going by what was last heard of them. Whoever put the track up passes on what each one tells (RaceKeeper).
public sealed class RaceWorld {
    public sealed class Kart {
        public bool In, Heard, Burns; public RaceSeen Last; public RaceCar? Car; public RaceThing Has, Next; public float Dizzy; public float S, Off, Turn, Pace, Hop, Steer, Slip, Size = 1, SpinAt, Wheel; public int Slide, Sparks, Lap; public bool Umbrella, Boost, Spin, Done, InAir;
        public float Flip; public bool Flew; public float Goes, Drifts;                                // (how fast it's shown to move, along the road and across it)
        public Vector3 At; public float Yaw; public double DoneAt; public float Run(float length) => Lap * length + S;
    }
    public RaceTrack Track { get; } public Kart[] Karts { get; } = new Kart[RaceTold.Karts]; public List<RaceLaid> Laid { get; } = new(); public double[] BoxBack { get; } = new double[RaceTrack.MostBoxes]; public RaceTold Told { get; private set; } = new(); public int Race { get; private set; } = -1;
    private double Ahead; private double aheadAt = -99; private bool timed;                // (their clock, against yours)
    public const double BoxGone = 3.0, CakeFor = 5;
    // yours
    public int Mine { get; private set; } = -1; public RaceThing[] Got { get; } = new RaceThing[2]; public float[] Roll { get; } = new float[2]; public RaceThing Has { get => Got[0]; set => Got[0] = value; } public bool Rolls => Roll[0] > 0 || Roll[1] > 0; public bool Room => Free() >= 0; public int Takes { get; private set; } public int Hits { get; private set; } public int TookBox { get; private set; }
    public int HitId { get; private set; }
    /// <summary>The last you threw: how many that makes, what, where on the road.</summary>
    public (int Nr, RaceThing What, float S, float Off) Threw { get; private set; } private float owed; private double umbrellaTill; private readonly Random any; private readonly RaceThing[] coming = new RaceThing[2]; public List<(Vector3 At, double When, bool Big)> Booms { get; } = new();   // (where a rocket's gone off)
    private int Free() { for(var i = 0; i < 2; i++) if(Got[i] == RaceThing.None && Roll[i] <= 0) return i; return -1; }
    /// <summary>A rocket that's got there: a bang.</summary>
    public void Bangs(RaceLaid l, double clock, Vector3? at = null) { if(l.What != RaceThing.Cork || Booms.Exists(b => clock - b.When < .5 && at is { } a && Vector3.Distance(a, b.At) < .3f)) return; var (s, off) = l.Where(this, clock); Booms.Add((at ?? Track.Point(s, off) + new Vector3(0, 0, .05f), clock, true)); if(Booms.Count > 12) Booms.RemoveAt(0); }
    public RaceDid Did { get; private set; } public List<RaceThing> Used { get; } = new(); internal void Heard() { Did = 0; Used.Clear(); }                       // (since they were last looked at)
    public RaceWorld(RaceTrack track, int seed = 0) { Track = track; any = new Random(seed); for(var i = 0; i < Karts.Length; i++) Karts[i] = new(); }
    public static float Wrapped(float a) { if(!float.IsFinite(a)) return 0; while(a > MathF.PI) a -= MathF.Tau; while(a < -MathF.PI) a += MathF.Tau; return a; }
    public double Clock(double now) => now + Ahead + late; public bool Goes(double now) => Told.Phase is RacePhase.Races or RacePhase.Over || Told.Phase == RacePhase.Lights && timed && Clock(now) >= Told.Start;
    /// <summary>What the time is where the track's run: heard, never early, so the latest there's been is the nearest.</summary>
    public void Hears(double theirs, double now) { var a = theirs - now; if(!timed || a > Ahead || now - aheadAt > 6) { if(timed && a < Ahead && Ahead - a < .4) a = Ahead - (Ahead - a) * .15; (Ahead, aheadAt, timed) = (a, now, true); } }
    public void OwnClock() => (Ahead, timed) = (0, true);
    /// <summary>What you tell comes back with all the others': how old it's by then is there and back again. Half of that's how late their clock gets here.</summary>
    private void Returned(double age, double now) { least = Math.Min(least, age); if(now - leastAt < 0 || leastAt < 0) leastAt = now; if(now - leastAt < 1.2) return; late = Math.Clamp(late + ((least + late) / 2 - late) * .7, 0, .45); (least, leastAt) = (9, now); }
    private double late, least = 9, leastAt = -1;

    /// <summary>What's told of it has changed: a new race, somebody in or out of a kart.</summary>
    public void Is(RaceTold g, string me) {
        Told = g; var fresh = Race != g.Race; if(fresh) { Race = g.Race; Laid.Clear(); Booms.Clear(); Array.Clear(BoxBack); }
        var mine = me.Length > 0 ? g.Of(me) : -1; if(mine != Mine) { if(Mine >= 0) Karts[Mine].Car = null; Mine = mine; Array.Clear(Got); Array.Clear(Roll); }
        for(var i = 0; i < Karts.Length; i++) { var k = Karts[i]; k.In = g.Sits(i); if(!k.In) { k.Heard = false; k.Car = null; k.DoneAt = g.Who[i].Length > 0 ? g.Times[i] : 0; continue; } if(g.Phase == RacePhase.Waits || g.Phase == RacePhase.Lights && fresh || !k.Heard) Parks(i); k.DoneAt = g.Times[i]; }
        if(Mine >= 0) { var k = Karts[Mine]; if(k.Car == null || k.Car.Laps != g.Laps) { var had = k.Car; (k.Car = new RaceCar(Track)).Runs(g.Speed, g.Laps); if(had == null && g.Phase is RacePhase.Races or RacePhase.Over && k.Heard) k.Car.Place(k.S, k.Off); else Parks(Mine); } }
    }
    private void Parks(int i) {
        var k = Karts[i]; var (s, off) = Track.Grid(Told.Spot[i]); if(k.Car is { } car) { if(car.Time > 0 || !k.Heard || MathF.Abs(car.Off - off) > .01f || MathF.Abs(car.Run - s) > .01f) car.Place(s, off); car.Runs(Told.Speed, Told.Laps); car.Shields(false); if(i == Mine) { Array.Clear(Got); Array.Clear(coming); Array.Clear(Roll); } }
        k.Last = new RaceSeen { At = -1, S = Track.Wrap(s), Off = off, Lap = -1 }; (k.S, k.Off, k.Turn, k.Pace, k.Hop, k.Slip, k.SpinAt, k.Steer) = (k.Last.S, off, 0, 0, 0, 0, 0, 0); (k.Lap, k.Has, k.Next, k.Heard, k.Done, k.Spin, k.Boost, k.Umbrella, k.Burns, k.Dizzy) = (-1, RaceThing.None, RaceThing.None, true, false, false, false, false, false, 0);
    }

    /// <summary>Who's where: the first one first. (Times as they're told, to a hundredth: the same for everybody, also of two who came in together.)</summary>
    public int[] Order() => Enumerable.Range(0, Karts.Length).Where(i => Told.Who[i].Length > 0).OrderBy(i => Karts[i].DoneAt > 0 ? Math.Round(Karts[i].DoneAt, 2) : Told.Phase == RacePhase.Over && Told.Times[i] == 0 ? 1e7 : 1e6).ThenByDescending(i => Karts[i].DoneAt > 0 ? 0 : Karts[i].Run(Track.Length)).ThenBy(i => Told.Spot[i]).ToArray();
    /// <summary>Who's won it. Below 0: nobody yet.</summary>
    public int First() { var best = -1; for(var i = 0; i < Karts.Length; i++) if(Told.Who[i].Length > 0 && Karts[i].DoneAt > 0 && (best < 0 || (Math.Round(Karts[i].DoneAt, 2), Told.Spot[i]).CompareTo((Math.Round(Karts[best].DoneAt, 2), Told.Spot[best])) < 0)) best = i; return best; }
    public int Place(int kart) => Array.IndexOf(Order(), kart) + 1;
    /// <summary>What a capsule has in it: further back, better things.</summary>
    public static RaceThing Gives(int place, int of, Random any) { var t = of <= 1 ? .5f : (place - 1f) / (of - 1); float[] w = { 1.2f + 2.6f * t, 2.4f - 1.9f * t, 1.6f + .4f * t - .8f * MathF.Abs(t - .5f), 1.8f - 1.0f * t, .1f + 1.7f * t * t }; if(place == 1) w[2] *= .4f; var x = (float)any.NextDouble() * w.Sum(); for(var i = 0; i < w.Length; i++) if((x -= w[i]) <= 0) return (RaceThing)(i + 1); return RaceThing.Soap; }

    private readonly List<RaceOther> others = new();
    public List<RaceOther> Others(int but) { others.Clear(); for(var i = 0; i < Karts.Length; i++) if(i != but && Karts[i] is { In: true } k) { var w = new Vector2(MathF.Cos(k.Yaw), MathF.Sin(k.Yaw)); others.Add(new(k.At, k.Car?.Speed ?? w * k.Pace, k.Size, i)); } return others; }

    /// <summary>A frame. input: what you do at the wheel.</summary>
    public void Step(double now, float dt, RaceInput input) {
        var clock = Clock(now); var goes = Goes(now); dt = Math.Clamp(dt, 0, .25f);
        if(Mine >= 0 && Karts[Mine].Car is { } car) { owed = MathF.Min(owed + dt, .25f); for(; owed >= RaceCar.Dt; owed -= RaceCar.Dt) { var near = Others(Mine); Did |= car.Step(car.Done ? Coast(car) : input, goes, near); if(goes) Meets(car, Mine, clock); if(car.Umbrella && clock > umbrellaTill) car.Shields(false); }
            for(var g = 0; g < 2; g++) if(Roll[g] > 0 && (Roll[g] -= dt) <= 0) (Got[g], coming[g]) = (coming[g], RaceThing.None); }
        for(var i = 0; i < Karts.Length; i++) { var k = Karts[i]; if(!k.In) continue; if(k.Car is { } c) { FromCar(k, c, Got[0], Got[1], owed / RaceCar.Dt); } else FromHeard(k, clock, dt);
            if(k.Car == null) { k.At = Track.Point(k.S, k.Off) + new Vector3(0, 0, k.Hop); var w = Track.Along(k.S); k.Yaw = MathF.Atan2(w.Y, w.X) + k.Turn; k.Dizzy = k.Spin ? 2.4f : MathF.Max(0, k.Dizzy - dt); } k.SpinAt = k.Spin ? k.SpinAt + dt * 11 : MathF.Max(0, k.SpinAt > 0 ? (MathF.Ceiling(k.SpinAt / MathF.Tau) * MathF.Tau - k.SpinAt < .3f ? 0 : k.SpinAt + dt * 11) : 0); k.Wheel += k.Pace * dt / .021f; if(k.Wheel > 1000) k.Wheel -= MathF.Tau * 150; }
        // somebody hops right beside you: you're shoved. (Not off a ramp)
        for(var i = 0; i < Karts.Length; i++) { var k = Karts[i]; var up = k.In && k.InAir; if(up && !k.Flew && i != Mine && goes && Mine >= 0 && Karts[Mine].Car is { InAir: false } me && k.At.Z < Karts[Mine].At.Z + .10f) { var d = new Vector2(me.At.X - k.At.X, me.At.Y - k.At.Y); var ramp = false; foreach(var j in Track.Jumps) ramp |= MathF.Abs(Track.From(k.S, j.S)) < 1.0f; if(!ramp && d.Length() < .34f) { me.Shoved(d.LengthSquared() > 1e-5f ? Vector2.Normalize(d) : new(1, 0)); Did |= RaceDid.Bumped; } } k.Flew = up; }
        for(var i = Laid.Count - 1; i >= 0; i--) if(clock - Laid[i].Born > Laid[i].Life + .5) Laid.RemoveAt(i);
    }
    /// <summary>Through the finish: it rolls out by itself.</summary>
    private RaceInput Coast(RaceCar c) { var p = Track.Point(c.S + .5f, c.Off * .8f); return new RaceInput { Gas = c.Along > c.Top * .45f ? -.3f : .3f, Steer = Math.Clamp(Wrapped(MathF.Atan2(p.Y - c.At.Y, p.X - c.At.X) - c.Yaw) * 3, -1, 1) }; }
    /// <summary>As it's shown: between its last step and the one before, by as much as there's gone by since.</summary>
    private static void FromCar(Kart k, RaceCar c, RaceThing has, RaceThing next, float by) {
        by = Math.Clamp(by, 0, 1); var b = c.Before; static float L(float a, float z, float t) => a + (z - a) * t; k.At = Vector3.Lerp(b.At, c.At, by); k.Yaw = b.Yaw + Wrapped(c.Yaw - b.Yaw) * by; k.S = c.Track.Wrap(b.S + c.Track.From(b.S, c.S) * by); k.Off = L(b.Off, c.Off, by); var w = c.Track.Along(k.S); k.Flip = c.Flip <= 0 ? 0 : L(MathF.Min(b.Flip, c.Flip), c.Flip, by);
        (k.Pace, k.Hop, k.Steer, k.Slip, k.Size, k.Slide, k.Sparks, k.Umbrella, k.Boost, k.Burns, k.Spin, k.Done, k.InAir, k.Has, k.Next, k.Dizzy) = (c.Along, MathF.Max(0, k.At.Z - c.Track.High(k.S)), L(b.Steer, c.Steer, by), L(b.Slip, c.Slip, by), L(b.Size, c.Size, by), c.Slide, c.Sparks, c.Umbrella, c.Boost > 0, c.Burns, c.Spin > 0, c.Done, c.InAir, has, next, c.Dizzy); k.Turn = Wrapped(k.Yaw - MathF.Atan2(w.Y, w.X)); k.Lap = (int)MathF.Floor(c.Run / c.Track.Length); if(c.Done) k.DoneAt = c.DoneAt; }
    private void FromHeard(Kart k, double clock, float dt) {
        var h = k.Last; var still = h.At < 0; var age = still ? 0 : (float)Math.Clamp(clock - h.At, 0, .7); var fades = still ? 0 : clock - h.At > .7 ? MathF.Exp(-(float)Math.Min(20, clock - h.At - .7) * 2) : 1; var pace = h.Pace * fades; var on = pace * MathF.Cos(h.Turn); var half = Track.HalfAt(k.S) + RaceTrack.Grass - RaceCar.Wide;
        var s = h.S + h.Pace * MathF.Cos(h.Turn) * age; var off = Math.Clamp(h.Off + h.Pace * MathF.Sin(h.Turn) * MathF.Min(age, .25f) * .7f, -half, half); k.Pace += (pace - k.Pace) * (1 - MathF.Exp(-dt * 12));
        // (after where it should be, never from one place to another at once: like a spring that doesn't swing)
        const float firm = 10; var by = Track.Wrap(s - k.S + Track.Length / 2) - Track.Length / 2; if(MathF.Abs(by) > 5.0f || still) { (k.S, k.Off, k.Goes, k.Drifts) = (Track.Wrap(s), off, on, 0); by = 0; }
        k.Goes += (firm * firm * by + 2 * firm * (on - k.Goes)) * dt / (1 + firm * dt); k.S = Track.Wrap(k.S + k.Goes * dt); k.Drifts += (firm * firm * (off - k.Off) - 2 * firm * k.Drifts) * dt / (1 + firm * dt); k.Off = Math.Clamp(k.Off + k.Drifts * dt, -half, half); k.Turn = Wrapped(k.Turn + Wrapped(h.Turn - k.Turn) * (1 - MathF.Exp(-dt * 11))); k.Hop = MathF.Max(0, k.Hop + (h.Hop - k.Hop) * (1 - MathF.Exp(-dt * 20))); k.Steer += (h.Steer - k.Steer) * (1 - MathF.Exp(-dt * 10));
        k.Size += ((h.Big ? 1.55f : 1) - k.Size) * (1 - MathF.Exp(-dt * 9)); k.Slip += (RaceCar.SlipOf(h.Slide, h.Steer) - k.Slip) * (1 - MathF.Exp(-dt * 10)); (k.Slide, k.Sparks, k.Umbrella, k.Boost, k.Burns, k.Spin, k.Done, k.InAir, k.Has, k.Next) = (h.Slide, h.Sparks, h.Umbrella, h.Boost, h.Burns, h.Spin, h.Done, h.InAir, h.Has, h.Next);
        // (its round goes with where it's shown: over the line a moment before it's heard, or after)
        k.Lap = h.Lap; if(h.S > Track.Length * .7f && k.S < Track.Length * .3f) k.Lap++; else if(h.S < Track.Length * .3f && k.S > Track.Length * .7f) k.Lap--;
    }

    // ---- capsules, what's in them, what's on the road
    public bool BoxThere(int i, double clock) => Told.Things && clock >= BoxBack[i];
    /// <summary>What this kart, driven here, drives into.</summary>
    public (int Box, int Hit) Meets(RaceCar car, int kart, double clock) {
        int box = -1, hit = -1; if(car.Done) return (box, hit);
        if(Told.Things) for(var i = 0; i < Track.Boxes.Length; i++) if(clock >= BoxBack[i]) { var d = Track.Wrap(Track.Boxes[i].S - car.S + 1) - 1; if(MathF.Abs(d) < .12f + .04f * car.Size && MathF.Abs(Track.Boxes[i].Off - car.Off) < .105f + .045f * car.Size && car.At.Z - Track.High(car.S) < .24f) { BoxBack[i] = clock + BoxGone; box = i; if(kart == Mine) { Takes++; TookBox = i; if(Free() is >= 0 and var into) { coming[into] = Gives(Place(kart), Told.All, any); Roll[into] = 1.1f; Used.Add(RaceThing.None); } } break; } }
        foreach(var l in Laid) if(!l.Gone && clock >= l.Born && clock - l.Born < l.Life && !(l.By == kart && clock - l.Born < .7)) { var (s, off) = l.Where(this, clock); var d = Track.Wrap(s - car.S + 1) - 1; if(MathF.Abs(d) < (l.What == RaceThing.Cork ? .13f : .10f) * MathF.Max(1, car.Size * .8f) && MathF.Abs(off - car.Off) < .10f * car.Size && car.At.Z - Track.High(car.S) < .05f) { l.Gone = true; hit = l.Id; Bangs(l, clock, car.At + new Vector3(0, 0, .04f)); var had = car.Umbrella; var spun = car.Hit(); if(kart == Mine) { Hits++; HitId = l.Id; Did |= spun ? RaceDid.Hit : had ? RaceDid.Shielded : 0; } break; } }
        // (a big one's run into: that's the same)
        if(car.Big <= 0 && car.Spin <= 0 && car.Safe <= 0) foreach(var o in others) if(o.Size > 1.3f && o.Who != kart && MathF.Abs(o.At.Z - car.At.Z) < .12f && Vector2.Distance(RaceTrack.Flat(o.At), RaceTrack.Flat(car.At)) < RaceCar.Round * (o.Size + car.Size) + .012f) { var had = car.Umbrella; var spun = car.Hit(); if(kart == Mine) Did |= spun ? RaceDid.Hit : had ? RaceDid.Shielded : 0; break; }
        return (box, hit);
    }
    /// <summary>What you've got in one of your two places, used.</summary>
    public void Use(double now, int which = 0) {
        if(Mine < 0 || Got[which & 1] == RaceThing.None || Karts[Mine].Car is not { } car || car.Spin > 0 || !Goes(now) || car.Done) return; var what = Got[which & 1]; Got[which & 1] = RaceThing.None; Used.Add(what);
        switch(what) {
            case RaceThing.Fizz: car.Fizz(1.35f); Did |= RaceDid.Boost; break; case RaceThing.Umbrella: car.Shields(true); umbrellaTill = Clock(now) + 12; break; case RaceThing.Cake: car.Grows((float)CakeFor); break;
            default: var from = From(car, what); Threw = (Threw.Nr + 1, what, from.S, from.Off); break;
        }
    }
    public (float S, float Off) From(RaceCar car, RaceThing what) => (Track.Wrap(car.S + (what == RaceThing.Cork ? .16f : -.17f) * car.Size), car.Off);

    // ---- told
    /// <summary>Yours, for whoever runs the track.</summary>
    public string SayMine(double now) {
        if(Mine < 0 || Karts[Mine].Car is not { } car) return string.Empty; var clock = Clock(now); var t = new StringBuilder(48); t.Append('a'); RaceText.Put(t, Race, 1); RaceText.Put(t, clock * 100, 4); RaceSeen.Of(car, Got[0], Got[1], clock).Put(t, Track.Length, clock);
        RaceText.Put(t, Threw.Nr % 91, 1); RaceText.Put(t, (int)Threw.What, 1); RaceText.Put(t, Threw.S / Track.Length * 8280, 2); RaceText.Put(t, (Threw.Off / 4 + .5f) * 8280, 2); RaceText.Put(t, Takes % 91, 1); RaceText.Put(t, TookBox, 1); RaceText.Put(t, Hits % 91, 1); RaceText.Put(t, HitId, 1); RaceText.Put(t, car.Done ? car.DoneAt * 100 : 0, 3); return t.ToString();
    }
    /// <summary>All of them, from whoever runs it. me: yours isn't taken from there.</summary>
    public bool HearAll(string s, double now) {
        if(s.Length is < 17 or > 900 || s[0] != 'b' || !RaceText.Good(s)) return false; var at = 1; if((int)RaceText.Get(s, ref at, 1) != Race) return false; var clock = RaceText.Get(s, ref at, 4) / 100.0; Hears(clock, now); var mask = RaceText.Get(s, ref at, 8); for(var i = 0; i < Track.Boxes.Length; i++) { if((mask >> i & 1) != 0) { if(BoxBack[i] < clock) BoxBack[i] = clock + .5; } else if(BoxBack[i] > clock + .1 && BoxBack[i] < clock + BoxGone - .8) BoxBack[i] = clock; }
        var n = (int)RaceText.Get(s, ref at, 1); if(n > 24 || at + n * 9 > s.Length) return false; Span<bool> still = stackalloc bool[92];
        for(var i = 0; i < n; i++) {
            var id = (int)RaceText.Get(s, ref at, 1); var what = RaceText.Get(s, ref at, 1); var on = RaceText.Get(s, ref at, 2) / 8280f * Track.Length; var off = (RaceText.Get(s, ref at, 2) / 8280f - .5f) * 4; var born = clock - RaceText.Get(s, ref at, 2) / 100.0; var to = (int)RaceText.Get(s, ref at, 1) - 1; if(what > 31 || to >= RaceTold.KartsWere) return false; if(to >= Karts.Length) to = -1; still[id] = true; var kind = what >= 16 ? RaceThing.Cork : RaceThing.Soap;
            if(Laid.Find(l => l.Id == id) is { } had) { if(had.What == kind && had.By == (int)what % 16 && Math.Abs(had.Born - born) < .5) continue; Laid.Remove(had); } Laid.Add(new RaceLaid { Id = id, By = (int)what % 16, What = kind, S = on, Off = off, Born = born, To = to });
        }
        for(var i = Laid.Count - 1; i >= 0; i--) if(!still[Laid[i].Id]) { if(!Laid[i].Gone && clock - Laid[i].Born < Laid[i].Life - .3) Bangs(Laid[i], clock); Laid.RemoveAt(i); }
        while(at + 1 + RaceSeen.Letters <= s.Length) { var i = (int)RaceText.Get(s, ref at, 1); var seen = RaceSeen.Get(s, ref at, Track.Length, clock); if(i >= RaceTold.KartsWere) return false; if(i >= Karts.Length) continue; var k = Karts[i]; if(i == Mine) Returned(clock - seen.At, now); if(!k.In || i == Mine || k.Heard && k.Last.At > seen.At) continue; if(!k.Heard || k.Last.At < 0 && MathF.Abs(k.S - seen.S) > 2 && k.S - seen.S < Track.Length - 2) (k.S, k.Off, k.Turn) = (seen.S, seen.Off, seen.Turn); (k.Last, k.Heard) = (seen, true); }
        return true;
    }
}
