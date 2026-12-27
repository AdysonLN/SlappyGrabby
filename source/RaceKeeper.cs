using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SlappyProps;

// Runs the race, where the track's from: who sits in which kart, the lights, the dolls in the karts nobody's in, what lies on the road, the times. Everybody tells it where they are, it tells everybody where all of them are.
public sealed class RaceKeeper {
    public const double Gone = 12, LightsFor = 4.2, Waits = 45;
    public readonly RaceTold Told = new(); public readonly RaceWorld World; private readonly Random any; private int id;
    private sealed class Racer { public double At; public int Throws = -1, Takes = -1, Hits = -1, Race = -1; public bool Asked; public int AskedRace; }
    private sealed class Dolly { public RaceDoll Doll = null!; public RaceThing Has, Next; public float Holds; public double Umbrella; }
    private readonly Dictionary<string, Racer> racers = new(); private readonly Dolly?[] dolls = new Dolly?[RaceTold.Karts]; private double first = -1, overAt, satAt = -99; private float owed; private bool changed = true;
    public RaceKeeper(RaceTrack track, int seed) { any = new Random(seed); World = new RaceWorld(track, seed + 1); World.OwnClock(); }
    /// <summary>(It's been changed since that was last asked.)</summary>
    public bool Changed { get { var c = changed; changed = false; return c; } }
    public bool Running => Told.Phase is RacePhase.Lights or RacePhase.Races;

    public void Set(int laps, int speed, bool things, int dolls_, int level) { if(Running) return; (Told.Laps, Told.Speed, Told.Things, Told.Dolls, Told.Level) = (Math.Clamp(laps, 1, 9), Math.Clamp(speed, 0, 2), things, Math.Clamp(dolls_, 0, RaceTold.Karts), Math.Clamp(level, 0, 2)); changed = true; }

    /// <summary>What somebody wants: a kart, to be off.</summary>
    public void Take(string who, RaceWish w, double now) {
        if(who.Length == 0 || who == RaceTold.Doll) return; if(!racers.TryGetValue(who, out var r)) racers[who] = r = new(); r.At = now; var at = Told.Of(who);
        if(w.Kart < 0) { if(at >= 0) Leaves(at); return; }
        if(at != w.Kart) { if(Running && at >= 0) return; if(Running || Told.Who[w.Kart].Length > 0 && Told.Who[w.Kart] != RaceTold.Doll) return; if(at >= 0) Empties(at); Empties(w.Kart); (Told.Who[w.Kart], Told.Spot[w.Kart]) = (who, Free(w.Kart)); changed = true; at = w.Kart; satAt = now; }
        var ready = w.Ready && w.Race == Told.Race && !Running; if(!Running && Told.Ready[at] != ready) { Told.Ready[at] = ready; changed = true; }
    }
    private int Free(int kart) { for(var s = 0; s < RaceTold.Karts; s++) { var taken = false; for(var i = 0; i < RaceTold.Karts; i++) taken |= i != kart && Told.Who[i].Length > 0 && Told.Spot[i] == s; if(!taken) return s; } return 0; }
    private void Empties(int i) { (Told.Who[i], Told.Ready[i], Told.Times[i]) = (string.Empty, false, 0); dolls[i] = null; changed = true; }
    private void Leaves(int i) {
        if(!Running) { Empties(i); return; }
        // (in the middle of it: a doll goes on in its place)
        var k = World.Karts[i]; (Told.Who[i], Told.Ready[i]) = (RaceTold.Doll, false); changed = true; var c = new RaceCar(World.Track) { Laps = Told.Laps }; if(k.Car is { } had) c = had; else { c.Place(k.S, k.Off); c.Run = k.Run(World.Track.Length); c.Lap = Math.Max(0, k.Lap); c.Time = Math.Max(0, World.Clock(lastNow) - Told.Start); if(k.Done) c.DoneAt = Math.Max(.01, Told.Times[i]); }
        dolls[i] = new Dolly { Doll = new RaceDoll(c, Told.Level, any.Next(), RaceCar.Tops[Told.Speed]) };
    }
    private double lastNow; private List<string>? left_;

    /// <summary>Off they go: the empty karts get their dolls, everybody's put behind the line.</summary>
    public void Go(double now) {
        if(Running || Told.People == 0) return; var last = Told.Phase == RacePhase.Over ? World.Order() : null;
        for(var i = 0; i < RaceTold.Karts; i++) if(Told.Who[i] == RaceTold.Doll) Empties(i); var free = Enumerable.Range(0, RaceTold.Karts).Where(i => Told.Who[i].Length == 0).OrderBy(_ => any.Next()).Take(Told.Dolls).ToList(); foreach(var i in free) Told.Who[i] = RaceTold.Doll;
        // (who came in last starts at the front, the first time it's drawn)
        var spots = Enumerable.Range(0, RaceTold.Karts).Where(i => Told.Who[i].Length > 0).OrderBy(i => last != null && Array.IndexOf(last, i) is >= 0 and var p && Told.Who[i] != RaceTold.Doll ? -p : any.Next(1, 90)).ToArray(); for(var s = 0; s < spots.Length; s++) Told.Spot[spots[s]] = s;
        Array.Clear(Told.Times); Array.Clear(Told.Ready); (Told.Race, Told.Phase, Told.Start, first) = ((Told.Race + 1) & 63, RacePhase.Lights, now + LightsFor, -1); World.Is(Told, World.Mine >= 0 ? Told.Who[World.Mine] : string.Empty);
        foreach(var i in free) { var car = new RaceCar(World.Track) { Laps = Told.Laps }; var (s, off) = World.Track.Grid(Told.Spot[i]); car.Place(s, off); World.Karts[i].Car = car; dolls[i] = new Dolly { Doll = new RaceDoll(car, Told.Level, any.Next(), RaceCar.Tops[Told.Speed]) }; } changed = true;
    }
    public void Stop() { if(Told.Phase == RacePhase.Waits) return; for(var i = 0; i < RaceTold.Karts; i++) { if(Told.Who[i] == RaceTold.Doll) Empties(i); Told.Ready[i] = false; } Told.Phase = RacePhase.Waits; Array.Clear(Told.Times); changed = true; }

    /// <summary>Where somebody is, as they tell it, and what they've done on the way.</summary>
    public bool Hear(string who, string s, double now) {
        var i = Told.Of(who); if(i < 0 || s.Length != 32 || s[0] != 'a' || !RaceText.Good(s)) return false; if(!racers.TryGetValue(who, out var r)) racers[who] = r = new(); r.At = now; var at = 1; if((int)RaceText.Get(s, ref at, 1) != Told.Race) return false; var clock = Math.Min(now, RaceText.Get(s, ref at, 4) / 100.0); var seen = RaceSeen.Get(s, ref at, World.Track.Length, clock); var k = World.Karts[i]; if(k.Car == null && seen.At >= k.Last.At) (k.Last, k.Heard) = (seen, true);
        int throws = (int)RaceText.Get(s, ref at, 1), threw = (int)RaceText.Get(s, ref at, 1); var on = RaceText.Get(s, ref at, 2) / 8280f * World.Track.Length; var off = (RaceText.Get(s, ref at, 2) / 8280f - .5f) * 4; int takes = (int)RaceText.Get(s, ref at, 1), box = (int)RaceText.Get(s, ref at, 1), hits = (int)RaceText.Get(s, ref at, 1), hit = (int)RaceText.Get(s, ref at, 1); var done = RaceText.Get(s, ref at, 3) / 100.0;
        Did(r, i, throws, (RaceThing)threw, on, off, takes, box, hits, hit, done, now); return true;
    }
    private void Did(Racer r, int i, int throws, RaceThing threw, float s, float off, int takes, int box, int hits, int hit, double done, double now) {
        if(r.Race != Told.Race || r.Throws < 0) (r.Race, r.Throws, r.Takes, r.Hits) = (Told.Race, throws, takes, hits);
        if(throws != r.Throws) { r.Throws = throws; if(Running) Lays(i, threw, s, off, now); } if(takes != r.Takes) { r.Takes = takes; if(box < World.Track.Boxes.Length) World.BoxBack[box] = now + RaceWorld.BoxGone; } if(hits != r.Hits) { r.Hits = hits; Gone_(hit, now, i); }
        if(done > 0 && Told.Times[i] == 0 && Told.Phase == RacePhase.Races) { Told.Times[i] = done; changed = true; if(first < 0) first = now; }
    }
    private void Gone_(int id_, double now, int kart) { if(World.Laid.Find(l => l.Id == id_) is not { } l) return; if(!l.Gone) World.Bangs(l, now, World.Karts[kart].At + new System.Numerics.Vector3(0, 0, .04f)); World.Laid.Remove(l); }
    private void Lays(int by, RaceThing what, float s, float off, double now) {
        if(what is not (RaceThing.Soap or RaceThing.Cork)) return; if(World.Laid.Count >= 14) World.Laid.RemoveAt(World.Laid.FindIndex(l => l.What == RaceThing.Soap) is >= 0 and var q ? q : 0); id = id % 89 + 1; while(World.Laid.Exists(l => l.Id == id)) id = id % 89 + 1; var to = -1;
        if(what == RaceThing.Cork) { var near = 6.5f; for(var i = 0; i < RaceTold.Karts; i++) if(i != by && World.Karts[i].In && !World.Karts[i].Done) { var d = World.Track.Wrap(World.Karts[i].S - s); if(d < near) (near, to) = (d, i); } }
        World.Laid.Add(new RaceLaid { Id = id, By = by, What = what, S = s, Off = off, Born = now, To = to });
    }

    private readonly List<(float, float)> soap = new();
    /// <summary>A frame. me: you, if you're in it (the owner's own kart's driven in its world); there: whether somebody's still about.</summary>
    public void Step(double now, float dt, string me, Func<string, bool> there) {
        lastNow = now;
        foreach(var (who, r) in racers) if(who != me && (now - r.At > Gone || !there(who))) (left_ ??= new()).Add(who); if(left_ != null) { foreach(var who in left_) { if(Told.Of(who) is >= 0 and var i) Leaves(i); racers.Remove(who); } left_ = null; }
        if(me.Length > 0 && Told.Of(me) is >= 0 and var own && World.Karts[own].Car is { } car) { if(!racers.TryGetValue(me, out var r)) racers[me] = r = new(); r.At = now; if(own == World.Mine) Did(r, own, World.Throws % 91, World.Threw, World.ThrewS, World.ThrewOff, World.Takes % 91, World.TookBox, World.Hits % 91, World.HitId, car.Done ? car.DoneAt : 0, now); }
        // all of them ready: off
        if(!Running && Told.People > 0 && now - satAt > 1.5) { var all = true; for(var i = 0; i < RaceTold.Karts; i++) all &= Told.Who[i].Length == 0 || Told.Who[i] == RaceTold.Doll || Told.Ready[i]; if(all) Go(now); }
        if(Told.Phase == RacePhase.Lights && now >= Told.Start) { Told.Phase = RacePhase.Races; changed = true; } if(Told.Phase is RacePhase.Races or RacePhase.Over || Told.Phase == RacePhase.Lights) Dolls(now, dt);
        if(Running && Told.People == 0) { Stop(); return; }
        if(Told.Phase == RacePhase.Races) {
            var left = 0; for(var i = 0; i < RaceTold.Karts; i++) if(Told.Who[i].Length > 0 && Told.Who[i] != RaceTold.Doll && Told.Times[i] == 0) left++; if(left == 0) { if(overAt == 0) overAt = now + 1.2; } else overAt = first >= 0 && now - first > Waits ? now : 0;
            if(overAt > 0 && now >= overAt) { overAt = 0; Told.Phase = RacePhase.Over; Told.Ended = now; for(var i = 0; i < RaceTold.Karts; i++) if(Told.Who[i].Length > 0 && Told.Times[i] == 0) Told.Times[i] = Told.Who[i] != RaceTold.Doll ? -1 : now - Told.Start + Math.Max(.1, (Told.Laps * World.Track.Length - World.Karts[i].Run(World.Track.Length)) / (RaceCar.Tops[Told.Speed] * .85f)); changed = true; }
        }
    }
    private void Dolls(double now, float dt) {
        owed = MathF.Min(owed + Math.Clamp(dt, 0, .25f), .25f); var goes = now >= Told.Start; var lead = 0f; var any_ = false; for(var i = 0; i < RaceTold.Karts; i++) if(World.Karts[i].In && dolls[i] == null) { lead = any_ ? MathF.Max(lead, World.Karts[i].Run(World.Track.Length)) : World.Karts[i].Run(World.Track.Length); any_ = true; } soap.Clear(); foreach(var l in World.Laid) if(l.What == RaceThing.Soap) soap.Add((l.S, l.Off)); int[]? order = null;
        for(; owed >= RaceCar.Dt; owed -= RaceCar.Dt) for(var i = 0; i < RaceTold.Karts; i++) if(dolls[i] is { } d) {
            var car = d.Doll.Car; World.Karts[i].Car = car; var others = World.Others(i); car.Step(car.Done ? new RaceInput { Gas = car.Along > .5f ? -.4f : .4f, Steer = d.Doll.Drive(0, soap, others, false, _ => false).Steer } : d.Doll.Drive(any_ ? car.Run - lead : 0, soap, others, (d.Has == RaceThing.None || d.Next == RaceThing.None) && Told.Things, b => World.BoxThere(b, now)), goes, others); if(!goes) continue;
            var (box, hit) = World.Meets(car, i, now); if(box >= 0 && (d.Has == RaceThing.None || d.Next == RaceThing.None)) { order ??= World.Order(); var gets = RaceWorld.Gives(Array.IndexOf(order, i) + 1, order.Length, any); if(d.Has == RaceThing.None) { d.Has = gets; d.Holds = 1.2f + (float)any.NextDouble() * 5; } else d.Next = gets; } if(hit >= 0) World.Laid.RemoveAll(l => l.Id == hit);
            if(car.Umbrella && now > d.Umbrella) car.Umbrella = false; if(d.Has != RaceThing.None && (d.Holds -= RaceCar.Dt) <= 0 && car.Spin <= 0 && !car.Done) Uses(d, car, i, now); if(car.Done && Told.Times[i] == 0 && Told.Phase == RacePhase.Races) { Told.Times[i] = car.DoneAt; changed = true; } (World.Karts[i].Has, World.Karts[i].Next) = (d.Has, d.Next);
        }
        World.Between = owed / RaceCar.Dt;
    }
    private void Uses(Dolly d, RaceCar car, int i, double now) {
        // (a cork only when there's somebody to have it, a fizz not into a bend)
        if(d.Has == RaceThing.Fizz && MathF.Abs(World.Track.BendAt(car.S + .8f)) > .3f) { d.Holds = .3f; return; } if(d.Has == RaceThing.Cork && d.Holds > -4) { var near = false; foreach(var o in World.Others(i)) near |= World.Karts[o.Who].S is var s && World.Track.Wrap(s - car.S) is > .4f and < 4.5f; if(!near) return; }
        var what = d.Has; (d.Has, d.Next) = (d.Next, RaceThing.None); d.Holds = 1.5f + (float)any.NextDouble() * 5; switch(what) { case RaceThing.Fizz: car.Fizz(1.35f); break; case RaceThing.Umbrella: car.Umbrella = true; d.Umbrella = now + 12; break; case RaceThing.Cake: car.Big = (float)RaceWorld.CakeFor; break; default: var (s, off) = World.From(car, what); Lays(i, what, s, off, now); break; }
    }
    public string SayAll(double now) {
        var w = World; var t = new StringBuilder(420); t.Append('b'); RaceText.Put(t, Told.Race, 1); RaceText.Put(t, now * 100, 4); long mask = 0; for(var i = 0; i < w.Track.Boxes.Length; i++) if(!w.BoxThere(i, now)) mask |= 1L << i; RaceText.Put(t, mask, 8); var laid = w.Laid.Where(l => !l.Gone && now - l.Born < l.Life).ToList(); RaceText.Put(t, laid.Count, 1);
        foreach(var l in laid) { RaceText.Put(t, l.Id, 1); RaceText.Put(t, l.By + (l.What == RaceThing.Cork ? 16 : 0), 1); RaceText.Put(t, l.S / w.Track.Length * 8280, 2); RaceText.Put(t, (l.Off / 4 + .5f) * 8280, 2); RaceText.Put(t, (now - l.Born) * 100, 2); RaceText.Put(t, l.To + 1, 1); }
        for(var i = 0; i < RaceTold.Karts; i++) { var k = w.Karts[i]; if(!k.In) continue; var seen = k.Car is { } c ? RaceSeen.Of(c, i == w.Mine ? w.Got[0] : k.Has, i == w.Mine ? w.Got[1] : k.Next, now) : k.Last; if(seen.At < 0) seen.At = now; RaceText.Put(t, i, 1); seen.Put(t, w.Track.Length, now); } return t.ToString();
    }
}
