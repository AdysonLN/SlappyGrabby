using System;
using System.Numerics;
using NAudio.Wave;
using SlappyProps;

namespace GrabbySlappy;

// What's to be heard of a race: little engines, made up as they run (no clip can go up and down with how fast somebody is), and clips for the rest.
/// <summary>What's heard of a race: the engines, the bumps, what's said to you.</summary>
internal sealed class RaceSounds(GameParts parts, GameHub games) : Game(parts, games) {
    /// <summary>Up to five little engines at once: how fast each turns, how loud, from which side.</summary>
    internal sealed class RaceEngine : ISampleProvider {
        public const int Most = 5; public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 2); private volatile bool off; internal void Ends() => off = true;
        private readonly float[] wants = new float[Most * 4], has = new float[Most * 4]; private readonly double[] turns = new double[Most]; private readonly float[] low = new float[Most]; private uint seed = 22222; private float fades = 1;
        /// <summary>fast: 0 to 1.4.</summary>
        public void Is(int i, float fast, float loud, float pan) { wants[i * 4] = 62 + 150 * MathF.Min(fast, 1.5f); wants[i * 4 + 1] = loud; wants[i * 4 + 2] = pan; }
        public int Read(float[] buffer, int offset, int count) {
            if(off && (fades -= count / 2f / SoundRate * 12) <= 0) return 0; var n = count / 2; Array.Clear(buffer, offset, count);
            for(var i = 0; i < Most; i++) {
                float hz = wants[i * 4], loud = wants[i * 4 + 1] * MathF.Max(0, fades); if(loud < 1e-4f && has[i * 4 + 1] < 1e-4f) { has[i * 4] = hz; continue; } var by = 1f / MathF.Max(1, n); float h0 = has[i * 4] <= 0 ? hz : has[i * 4], l0 = has[i * 4 + 1], h1 = h0 + (hz - h0) * .35f, l1 = l0 + (loud - l0) * .35f; var angle = (wants[i * 4 + 2] + 1) * MathF.PI / 4; var (sin, cos) = MathF.SinCos(angle);
                for(var j = 0; j < n; j++) {
                    var t = j * by; turns[i] += (h0 + (h1 - h0) * t) / SoundRate; if(turns[i] >= 1) turns[i] -= 1; var p = (float)turns[i]; seed = seed * 1664525 + 1013904223; var noise = (seed >> 16) / 32768f - 1;
                    // (two strokes: a bang and a softer one, and what rattles along)
                    var bang = MathF.Exp(-p * 7) * MathF.Sin(p * 25f) + .62f * MathF.Exp(-MathF.Abs(p - .5f) * 15) * MathF.Sin(p * 38f) + .16f * MathF.Sin(p * MathF.Tau) + noise * .05f; low[i] += (bang - low[i]) * .20f; var s = low[i] * .62f * (l0 + (l1 - l0) * t); buffer[offset + j * 2] += s * cos; buffer[offset + j * 2 + 1] += s * sin;
                }
                (has[i * 4], has[i * 4 + 1]) = (h1, l1);
            }
            return count;
        }
    }
    private RaceEngine? raceEngine; private object? raceEngineOn; private readonly (float Far, int Kart)[] raceNearest = new (float, int)[RaceTold.Karts];

    /// <summary>(The UI, every frame) the engines of the karts nearest to you.</summary>
    internal void RaceEngines() {
        Races.RaceLive? near = null; foreach(var l in Games.Races.raceLives.Values) if(l.Seen >= renderFrame - 2 && l.World.Told.Phase != RacePhase.Waits && l.Off < 7 && (near == null || l.Off < near.Off)) near = l; var on = near != null && config.RpSounds && !its.Engine.Hush.Se && config.Enabled;
        if(!on) { if(raceEngine != null) { raceEngine.Ends(); raceEngine = null; } return; } if(!props.Find(near!.Item, out var item) || !CameraPosition(out var eye)) return;
        try { if(!its.Engine.Ready) return; if(raceEngine == null || !ReferenceEquals(raceEngineOn, its.Engine.On)) { if(raceEngine != null) raceEngine.Ends(); raceEngine = new(); raceEngineOn = its.Engine.Adds(raceEngine); } } catch(Exception) { return; }
        var w = near.World; var n = 0; for(var i = 0; i < RaceTold.Karts; i++) if(w.Karts[i].In) raceNearest[n++] = (Vector3.DistanceSquared(eye, Races.RaceAt(item.P, near.At[i])), i); Array.Sort(raceNearest, 0, n); var loud = config.SoundVolume * its.Sounds.GameVolume();
        for(var j = 0; j < RaceEngine.Most; j++) { if(j >= n) { raceEngine!.Is(j, 0, 0, 0); continue; } var i = raceNearest[j].Kart; var k = w.Karts[i]; var gain = its.Sounds.From(Races.RaceAt(item.P, near.At[i]), 6 * MathF.Max(.6f, item.P.Size), out var pan, out _); if(near.Who[i] != 0 && !its.PairSounds.Allow(near.Who[i], out _)) gain = 0; var own = i == w.Mine && near.Key == Games.Races.raceMine; raceEngine!.Is(j, MathF.Abs(k.Pace) / 2.1f + (k.Boost ? .35f : 0), loud * gain * (own ? .20f : .11f) * (k.Done ? .6f : 1), own ? 0 : pan); }
    }

    internal string raceNews { get; private set; } = string.Empty; internal double raceNewsAt { get; private set; } = -9; internal bool raceNewsGood { get; private set; } private void RaceSaysToYou(string what, bool good = true) => (raceNews, raceNewsAt, raceNewsGood) = (what, Games.Races.RaceNow, good);
    private void PlayRace(string name, RpItem item, Vector3 on, float loud, nint who = 0) => PlaySound("rp_kart_" + name, Races.RaceAt(item.P, on), loud, far: 9 * MathF.Max(.6f, item.P.Size), source: who);
    /// <summary>What goes on for as long as it's said: tyres, the tank burning, a rocket on its way.</summary>
    private void RaceGoes(long id, string name, RpItem item, Vector3 on, float loud, nint who) { its.Effects.Sounds(id, "rp_kart_" + name, Races.RaceAt(item.P, on), loud, 9 * MathF.Max(.6f, item.P.Size), who); }
    /// <summary>What's happened to each of them since the last frame.</summary>
    internal void RaceHeardOf(Races.RaceLive live, RpItem item, double now) {
        var w = live.World; var g = w.Told; for(var i = 0; i < RaceTold.Karts; i++) {
            var k = w.Karts[i]; if(!k.In) { live.Was[i] = default; continue; } ref var was = ref live.Was[i]; var at = live.At[i]; var who = live.Who[i]; var own = i == w.Mine ? 1f : .7f;
            if(k.Boost && !was.Boost && !k.Burns) PlayRace("boost", item, at, .75f * own, who); if(k.Burns && !was.Burns) PlayRace("nitro", item, at, .75f * own, who); if(k.Burns) RaceGoes(live.Item * 100 + i, "nitro_loop", item, at, .60f * own, who); if(k.Slide != 0 && !k.InAir) RaceGoes(live.Item * 100 + i, "drift_loop", item, at, .42f * own, who); if(k.Spin && !was.Spin) PlayRace("spin", item, at, .8f * own, who); if(k.Umbrella && !was.Umbrella) PlayRace("umbrella", item, at, .7f * own, who); if(k.Size > 1.12f && !was.Big) PlayRace("grow", item, at, .7f * own, who); if(!k.InAir && was.InAir && MathF.Abs(k.Pace) > .3f) PlayRace("land", item, at, .35f * own, who);
            if(k.Done && !was.Done && g.Phase == RacePhase.Races && i != w.Mine && w.Place(i) == 1) PlayRace("lap", item, at, .6f, who); was = new Races.RaceHeard { Boost = k.Boost, Burns = k.Burns, Spin = k.Spin, Umbrella = k.Umbrella, InAir = k.InAir, Big = k.Size > 1.12f, Done = k.Done };
        }
        var clock = w.Clock(now); foreach(var l in w.Laid) if(l is { What: RaceThing.Cork, Gone: false }) { var (s, off) = l.Where(w, clock); RaceGoes(live.Item * 100 + 20 + l.Id, "rocket_loop", item, w.Track.Point(s, off) + new Vector3(0, 0, .1f), .75f, live.Who[Math.Clamp(l.By, 0, RaceTold.Karts - 1)]); }
        var left = g.Start - clock; var lamp = g.Phase is RacePhase.Lights or RacePhase.Races ? left > 3.2 ? 0 : left > 2.1 ? 1 : left > 1.05 ? 2 : left > 0 ? 3 : left > -1 ? 4 : 5 : -1; if(lamp != live.Lamp) { if(lamp is >= 1 and <= 4 && live.Off < 8) PlayRace(lamp == 4 ? "go" : "lamp", item, w.Track.At[0] + new Vector3(0, 0, .3f), .8f); live.Lamp = lamp; }
        // yours
        if(w.Mine >= 0 && Games.Races.raceMine == live.Key) {
            var at = live.At[w.Mine]; var did = w.Did; if((did & RaceDid.Bumped) != 0) { if(now - raceBumpedAt > .18) Games.Races.Camera.RaceShakes(.55f); if(now - raceBumpedAt > .40) PlayRace("bump", item, at, .6f); raceBumpedAt = now; } if((did & RaceDid.Hit) != 0) Games.Races.Camera.RaceShakes(1); if((did & RaceDid.Landed) != 0) Games.Races.Camera.RaceShakes(.30f); if((did & RaceDid.Boost) != 0) Games.Races.Camera.RaceShakes(.40f); if((did & RaceDid.Spark) != 0) PlayRace("spark", item, at, .45f);
            if((did & RaceDid.Rocket) != 0) RaceSaysToYou((did & RaceDid.Perfect) != 0 ? "Perfect start" : "Good start"); else if((did & RaceDid.Early) != 0) RaceSaysToYou("Too early", false); else if((did & RaceDid.Draft) != 0) RaceSaysToYou("Slipstream"); else if((did & RaceDid.Target) != 0) { RaceSaysToYou("Right on the stars"); PlayRace("lap", item, at, .4f); } else if((did & RaceDid.Trick) != 0) { RaceSaysToYou((did & RaceDid.Perfect) != 0 ? "Perfect trick" : "Trick"); PlayRace("box", item, at, (did & RaceDid.Perfect) != 0 ? .7f : .5f); } else if((did & RaceDid.Launch) != 0) PlayRace("umbrella", item, at, .45f); if((did & RaceDid.Lap) != 0 && w.Karts[w.Mine].Car is { } car && !car.Done) { PlayRace("lap", item, at, .7f); RaceSaysToYou(car.Lap == g.Laps - 1 ? "Last lap!" : $"Lap {car.Lap + 1}"); } if((did & RaceDid.Done) != 0) { PlayRace("win", item, at, .9f); } if((did & RaceDid.Shielded) != 0) RaceSaysToYou("Your shield took that");
            foreach(var used in w.Used) PlayRace(used switch { RaceThing.None => "box", RaceThing.Soap => "soap", RaceThing.Cork => "cork", _ => "box" }, item, at, used == RaceThing.None ? .7f : .8f); for(var u = 0; u < 2; u++) if(Games.Races.Keys.raceUse[u]) { Games.Races.Keys.raceUse[u] = false; w.Use(now, u); }
        } else if(Games.Races.raceMine == live.Key) Games.Races.Keys.raceUse[0] = Games.Races.Keys.raceUse[1] = false; w.Heard();
    }
    private double raceBumpedAt; internal static string RaceNth(int n) => n + (n % 100 is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
}
