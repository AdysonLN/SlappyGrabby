using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;
using static GrabbySlappy.CardTables;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// What a race looks like besides its karts: fire out of the back of them, sparks off a slide, a rocket's tail and its bang, a bubble round whoever's safe, stars round a head that's been hit - and how it ends: the screen
// goes dark, and there they are, the first three on their steps, small as they are, everybody else as big as ever round the table.
/// <summary>What there is to see once a race is over: the podium, the sparks, who stands where.</summary>
internal sealed class RacePodium(GameParts parts, GameHub games) : Game(parts, games) {
    internal const double RacePodiumFor = 13.4, RacePodiumDark = 2.35; internal int racePodiumSkipped { get; private set; } = -1; internal void RaceSkips(int race) => racePodiumSkipped = race;
    /// <summary>How long the podium's been on, as whoever runs the race has it. Below 0: it isn't.</summary>
    internal double RacePodiumAge(Races.RaceLive live) { var g = live.World.Told; if(g.Phase != RacePhase.Over || g.Ended <= 0 || live.World.Track.PodiumAt == default) return -1; var t = live.World.Clock(Games.Races.RaceNow) - g.Ended; return t is >= 0 and < RacePodiumFor + .8 ? t : -1; }
    internal bool RacePodiumOn(Races.RaceLive live) => RacePodiumAge(live) is >= RacePodiumDark and < RacePodiumFor;
    /// <summary>How dark the screen is: into it, out of it, the same again at its end.</summary>
    internal static float RaceDark(double t) { if(t < 0) return 0; static float Bump(double by, double into, double out_) => (float)Math.Clamp(by < 0 ? 1 + by / into : by < .18 ? 1 : 1 - (by - .18) / out_, 0, 1); return MathF.Max(Bump(t - RacePodiumDark, .45, .55), Bump(t - RacePodiumFor, .45, .5)); }
    /// <summary>Who's on it: the first three that came home.</summary>
    internal static int[] RaceWinners(RaceWorld w) { var o = w.Order(); var l = new List<int>(3); foreach(var i in o) if(l.Count < 3 && w.Karts[i].DoneAt > 0) l.Add(i); return l.ToArray(); }
    internal int RaceStep_(Races.RaceLive live, int kart) => RacePodiumOn(live) ? Array.IndexOf(RaceWinners(live.World), kart) : -1;
    /// <summary>Where that one of them stands, on the track, and which way they look.</summary>
    internal static (Vector3 At, float Yaw) RaceStands(RaceTrack t, int step, double now) { var own = RaceTrack.PodiumSteps[step]; var (s, c) = MathF.SinCos(t.PodiumYaw); var hop = step == 0 ? .035f * RaceTrack.Grown * MathF.Abs(MathF.Sin((float)(now % 100) * 5.2f)) : 0; return (t.PodiumAt + new Vector3(own.X * c - own.Y * s, own.X * s + own.Y * c, own.Z + hop), t.PodiumYaw + own.Y * -.35f / RaceTrack.Grown); }
    /// <summary>Seen from in front of it, a little from below, slowly round. Null: it isn't on.</summary>
    internal (Vector3 Eye, Vector3 At)? RacePodiumEye(Races.RaceLive live) {
        if(!RacePodiumOn(live) || racePodiumSkipped == live.World.Race) return null; var t = live.World.Track; var age = (float)RacePodiumAge(live); var round = t.PodiumYaw + .42f * MathF.Sin(age * .33f - .75f); var near = 1.15f - .20f * SmoothStep(Math.Clamp(age / 6, 0, 1)); var at = t.PodiumAt + new Vector3(0, 0, .235f) * RaceTrack.Grown; return (at + new Vector3(MathF.Cos(round) * near, MathF.Sin(round) * near, .02f + .05f * MathF.Sin(age * .5f)) * RaceTrack.Grown, at);
    }

    // ---- fire and sparks: the fireworks' own (FireShow.cs), as small as the karts are

    internal static readonly Vector3 RaceFlame = new(1, .50f, .12f), RaceFlameOut = new(1, .12f, .04f), RaceNitro = new(.30f, .62f, 1), RaceNitroOut = new(.55f, .20f, 1); internal static readonly Vector3[] RaceSparkInk = { new(1, .86f, .60f), new(.30f, .66f, 1), new(1, .56f, .14f), new(1, .28f, .78f) };
    private readonly Dictionary<string, double> raceBangs = new(); internal bool RaceFire => Games.Races.raceLives.Count > 0;
    /// <summary>(The bone update, with the fireworks)</summary>
    internal void RaceSparks(List<FireEmitter> to, List<FireLight> lights) {
        foreach(var live in Games.Races.raceLives.Values) {
            var w = live.World; if(live.Seen < renderFrame - 2 || live.Off > 16 || w.Told.Phase == RacePhase.Waits || !props.Find(live.Item, out var item)) continue; var p = item.P; var m = p.Size / RaceTrack.Big * (RacePodiumOn(live) ? RaceTrack.Grown : 1); var clock = w.Clock(Games.Races.RaceNow); var time = (float)(rpSmokeTime % 600);
            Vector3 W(Vector3 v) => Races.RaceAt(p, v); Vector3 D(Vector3 v) => Races.RaceWay(p, v); FireEmitter Glow(Vector3 at, float wide, Vector3 tint, float strong) => new() { At = at, Kind = 4, Axis = Vector3.UnitY, First = tint, Strong = strong, Thick = wide * m, Many = 1 };
            var stood = RacePodiumOn(live); if(!stood) for(var i = 0; i < RaceTold.Karts; i++) {
                var k = w.Karts[i]; if(!k.In) continue; var at = live.At[i]; var q = live.Turn[i]; var size = k.Size; var way = new Vector3(MathF.Cos(k.Yaw), MathF.Sin(k.Yaw), 0); var goes = D(way) * (k.Pace * m); var back = SafeNormal(D(Vector3.Transform(-Vector3.UnitX, q)), Vector3.UnitY); Vector3 On(float x, float y, float z) => W(at + Vector3.Transform(new Vector3(x, y, z) * size, q));
                // out of the back: orange as something pushes, blue out of the tank
                if(k.Boost) { var (a, b) = k.Burns ? (RaceNitro, RaceNitroOut) : (RaceFlame, RaceFlameOut); for(var s = -1; s <= 1; s += 2) { var from = On(-.103f, s * .027f, .040f); to.Add(new() { At = from, Age = time + 2, Axis = back, Kind = 1, Side = goes * .55f, Own = i * 2.3f + s, First = Vector3.Lerp(a, Vector3.One, .25f), Strong = 1.25f, Then = b, Turns = .45f, Speed = (k.Burns ? 2.3f : 1.7f) * m * size, Drag = 5, Falls = -.5f * m, Unlike = .45f, Lasts = k.Burns ? .20f : .16f, LastsUnlike = .5f, Tail = .055f, Thick = .0085f * m * size, Many = 34, Cone = .955f, Until = 1e9f, Glow = 3.4f }); to.Add(Glow(from + back * (.03f * m), .085f * size, a, (.85f + .25f * MathF.Sin(time * 41 + i + s)))); } }
                // off the back wheels, sliding: white, then blue, orange, pink as it's held on
                if(k.Slide != 0 && !k.InAir) { var ink = RaceSparkInk[k.Sparks]; for(var s = -1; s <= 1; s += 2) { var from = On(-.062f, s * .062f, .006f); to.Add(new() { At = from, Age = time + 2, Axis = SafeNormal(back + Vector3.Transform(Vector3.UnitY, p.Grip.Turn) * .55f, back), Kind = 1, Side = goes * .35f, Own = i * 1.7f + s + 20, First = ink, Strong = k.Sparks == 0 ? .6f : 1.3f, Then = ink, Turns = 2, Speed = 1.35f * m, Drag = 2.5f, Falls = 4.2f * m, Unlike = .55f, Lasts = .26f, LastsUnlike = .5f, Tail = .035f, Thick = .0036f * m, Many = k.Sparks == 0 ? 9 : 16 + 5 * k.Sparks, Cone = .72f, Until = 1e9f, Glow = 3.0f }); if(k.Sparks > 0) to.Add(Glow(from, .055f, ink, .55f)); } }
            }
            // rockets on their way
            foreach(var l in w.Laid) if(l is { What: RaceThing.Cork, Gone: false }) { var (s, off) = l.Where(w, clock); var along = w.Track.Along(s); var at = w.Track.Point(s, off) + new Vector3(0, 0, Races.RaceLift + .045f); var way = new Vector3(along.X, along.Y, 0); var from = W(at - way * .062f); var back = -D(way); to.Add(new() { At = from, Age = time + 2, Axis = SafeNormal(back, Vector3.UnitY), Kind = 1, Side = D(way) * (RaceLaid.CorkFast * m * .75f), Own = l.Id % 50, First = Vector3.Lerp(RaceFlame, Vector3.One, .3f), Strong = 1.4f, Then = RaceFlameOut, Turns = .5f, Speed = 1.2f * m, Drag = 4, Falls = 0, Unlike = .5f, Lasts = .24f, LastsUnlike = .5f, Tail = .06f, Thick = .008f * m, Many = 40, Cone = .90f, Until = 1e9f, Glow = 3.2f }); to.Add(Glow(from, .11f, RaceFlame, 1.0f)); if(((int)(rpSmokeTime * 30) + l.Id) % 2 == 0) Games.Fire.FireSmoke(from, .012f * m, .055f * m, .22f, .5f, .05f * m); }
            // where one's gone off
            foreach(var b in w.Booms) {
                var age = (float)(clock - b.When); if(age is < 0 or > 1.3f) continue; var at = W(b.At); var own = (float)(b.When * 7 % 50); FireEmitter E(float wide, float drag, float lasts, int many) => new() { At = at, Age = age, Axis = Vector3.UnitY, Side = Vector3.UnitX, Own = own, First = Vector3.Lerp(RaceFlame, Vector3.One, .35f), Strong = 1.8f, Then = RaceFlameOut, Turns = .40f, Speed = wide * drag * m, Drag = drag, Falls = .9f * m, Unlike = .35f, Lasts = lasts, LastsUnlike = .3f, Tail = .06f, Thick = .010f * m, Many = many, Cone = -1, Until = 1e9f, Glow = 4.2f };
                to.Add(E(.42f, 5, .62f, 120)); to.Add(E(.20f, 5, .40f, 60) with { First = Vector3.One, Then = RaceFlame, Own = own + 3 }); to.Add(E(.60f, 3, .95f, 26) with { Own = own + 9, Tail = .10f, Falls = 2.6f * m, Thick = .006f * m }); var flash = MathF.Exp(-age * 9); if(flash > .02f) { to.Add(Glow(at, .55f, Vector3.Lerp(RaceFlame, Vector3.One, .5f), flash * 1.8f)); lights.Add(new(at, 2.2f * m, RaceFlame * (flash * 1.2f))); } var glows = MathF.Exp(-age * 3.2f); if(glows > .05f) to.Add(Glow(at, .34f, RaceFlame, glows * .8f));
                var key = live.Key + "/" + b.When.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture); if(!raceBangs.ContainsKey(key)) { raceBangs[key] = clock; if(raceBangs.Count > 60) { raceBangs.Clear(); raceBangs[key] = clock; } for(var i = 0; i < 9; i++) Games.Fire.FireSmoke(at + new Vector3(Air(-.10f, .10f), Air(0, .10f), Air(-.10f, .10f)) * m, .05f * m, .30f * m, .42f, 1.0f, .16f * m); PlaySound($"rp_fw_boom_{rpAir.Next(1, 4)}", at, .55f, far: 9 * MathF.Max(.6f, p.Size)); }
            }
            // the podium: two fountains beside it, now and then something over it
            if(stood) {
                var t = w.Track; var age = (float)RacePodiumAge(live) - (float)RacePodiumDark; var (sn, cs) = MathF.SinCos(t.PodiumYaw); Vector3 Beside(float x, float y, float z) => W(t.PodiumAt + new Vector3(x * cs - y * sn, x * sn + y * cs, z) * RaceTrack.Grown); for(var s = -1; s <= 1; s += 2) { var from = Beside(-.05f, s * .56f, .03f); to.Add(new() { At = from, Age = age + .01f, Axis = Vector3.UnitY, Kind = 1, Own = 7 + s, First = FireShow.Hues[0].At, Strong = 1.3f, Then = FireShow.Hues[8].At, Turns = .6f, Speed = 2.5f * m, Drag = 1.6f, Falls = 3.4f * m, Unlike = .30f, Lasts = .75f, LastsUnlike = .35f, Tail = .05f, Thick = .0045f * m, Many = 130, Cone = .955f, Until = 1e9f, Glow = 3.2f, Pops = .5f }); to.Add(Glow(from, .12f, FireShow.Hues[0].At, .8f)); }
                for(var n = (int)(age / .8f); n >= Math.Max(0, (int)(age / .8f) - 2); n--) { var since = age - n * .8f; if(since > 1.7f || age > RacePodiumFor - 1.5) continue; var hue = FireShow.Hues[(n * 5 + 1) % 6].At; var at = Beside(-.55f, ((n * 37 % 11) / 10f - .5f) * 1.9f, .80f + (n * 53 % 7) / 14f); to.Add(new() { At = at, Age = since, Axis = Vector3.UnitY, Side = Vector3.UnitX, Own = n % 50, First = hue, Strong = 1.6f, Then = Vector3.One, Turns = 2, Speed = .85f * m, Drag = 2.2f, Falls = .45f * m, Unlike = .08f, Lasts = 1.35f, LastsUnlike = .2f, Tail = .13f, Thick = .006f * m, Many = 90, Cone = -1, Until = 1e9f, Glow = 4 }); if(since < .3f) to.Add(Glow(at, .35f, hue, 1 - since / .3f)); }
            }
        }
    }
    /// <summary>A bubble round each that nothing can get to (with the soap bubbles).</summary>
    internal int RaceBubbles(SmokePuff[] puffs, int n, Vector3 anchor) {
        foreach(var live in Games.Races.raceLives.Values) { var w = live.World; if(live.Seen < renderFrame - 2 || live.Off > 16 || w.Told.Phase is not (RacePhase.Races or RacePhase.Lights) || !props.Find(live.Item, out var item)) continue; var m = item.P.Size / RaceTrack.Big; for(var i = 0; i < RaceTold.Karts && n < SmokeMost; i++) if(w.Karts[i] is { In: true, Umbrella: true } k) { var t = (float)(rpSmokeTime % 100) * 5 + i; puffs[n++] = new SmokePuff { At = Races.RaceAt(item.P, live.At[i] + new Vector3(0, 0, .060f * k.Size)) - anchor, Size = .135f * m * k.Size * (1 + .025f * MathF.Sin(t)), Thick = 1, Turn = t * .11f, Tile = .85f, Own = i * 3 + 1, Stretch = 1 + .03f * MathF.Sin(t * 1.3f), Light = 1, Hot = 7 }; } } return n;
    }
    internal bool RaceBubbled { get { foreach(var live in Games.Races.raceLives.Values) if(live.Off < 16) foreach(var k in live.World.Karts) if(k is { In: true, Umbrella: true }) return true; return false; } }

    /// <summary>The bend of a head that's been hit: round and round, less and less.</summary>
    internal static Quaternion RaceDizzy(float left, double now) { if(left <= 0) return Quaternion.Identity; var much = SmoothStep(Math.Clamp(left / 1.2f, 0, 1)) * .42f; var t = (float)(now % 100) * 8.5f; return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Sin(t) * much) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Cos(t) * much)); }
}
