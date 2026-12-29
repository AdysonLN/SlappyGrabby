using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SlappyProps;

// Runs the race, where the track's from: who sits in which kart, the lights, what lies on the road, the times. Everybody tells it where they are, it tells everybody where all of them are.
public sealed class RaceKeeper {
    public const double Gone = 12, LightsFor = 4.2, Waits = 45, CountsFor = 10;   // (CountsFor: from when it's started till the lights, for the others to get in)
    public RaceTold Told { get; } = new(); public RaceWorld World { get; } private readonly Random any; private int id;
    private sealed class Racer { public double At; public bool Ready; public int Since; public int Throws = -1, Takes = -1, Hits = -1, Race = -1; public bool Asked; public int AskedRace; }
    private readonly Dictionary<string, Racer> racers = new(); private double first = -1, overAt, satAt = -99, startsAt = -1; private int sat; private bool changed = true;
    public RaceKeeper(RaceTrack track, int seed) { any = new Random(seed); World = new RaceWorld(track, seed + 1); World.OwnClock(); }
    /// <summary>(It's been changed since that was last asked.)</summary>
    public bool Changed { get { var c = changed; changed = false; return c; } }
    public bool Running => Told.Phase is RacePhase.Lights or RacePhase.Races;

    /// <summary>Whoever put it up. Theirs to start while they're in it.</summary>
    private string Owner = string.Empty; internal void Owned(string by) => Owner = by;
    /// <summary>Whose it is to start: the owner's, else whoever's been in it the longest. Empty: nobody's in it.</summary>
    public string Starter { get { if(Told.Of(Owner) >= 0 && Owner.Length > 0) return Owner; var (who, since) = (string.Empty, int.MaxValue); foreach(var (one, r) in racers) if(Told.Of(one) >= 0 && r.Since < since) (who, since) = (one, r.Since); return who; } }
    /// <summary>Seconds till the lights. Below nothing: it hasn't been started.</summary>
    public double Left(double now) => startsAt < 0 || Running ? -1 : Math.Max(0, startsAt - now);

    public void Set(int laps, int speed, bool things) { if(Running) return; (Told.Laps, Told.Speed, Told.Things) = (Math.Clamp(laps, 1, 9), Math.Clamp(speed, 0, 2), things); changed = true; }

    /// <summary>What somebody wants: a kart - and whether it's to start, asked of whoever's it is to say (Starter).</summary>
    public void Take(string who, RaceWish w, double now) {
        if(who.Length == 0) return; if(!racers.TryGetValue(who, out var r)) racers[who] = r = new(); r.At = now; var at = Told.Of(who);
        if(w.Kart < 0) { if(at >= 0) Leaves(at); return; }
        if(at != w.Kart) { if(Running && at >= 0) return; if(Running || Told.Sits(w.Kart)) return; if(at >= 0) Empties(at); else r.Since = ++sat; Empties(w.Kart); (Told.Who[w.Kart], Told.Spot[w.Kart]) = (who, Free(w.Kart)); changed = true; at = w.Kart; satAt = now; }
        r.Ready = w.Ready && w.Race == Told.Race && !Running;
    }
    private int Free(int kart) { for(var s = 0; s < RaceTold.Karts; s++) { var taken = false; for(var i = 0; i < RaceTold.Karts; i++) taken |= i != kart && Told.Sits(i) && Told.Spot[i] == s; if(!taken) return s; } return 0; }
    /// <summary>Out of it: in the middle of a race the kart goes with them. Home already: how they came in stays.</summary>
    private void Leaves(int i) { if(Told.Phase is not (RacePhase.Races or RacePhase.Over) || Told.Times[i] <= 0) { Empties(i); return; } (Told.Who[i], Told.Ready[i], changed) = (RaceTold.Left + Told.Who[i], false, true); }
    private void Empties(int i) { (Told.Who[i], Told.Ready[i], Told.Times[i]) = (string.Empty, false, 0); changed = true; }
    private List<string>? left_;

    /// <summary>Off they go: everybody's put behind the line.</summary>
    public void Go(double now) {
        if(Running || Told.People == 0) return; var last = Told.Phase == RacePhase.Over ? World.Order() : null; for(var i = 0; i < RaceTold.Karts; i++) if(!Told.Sits(i)) Empties(i);
        // (who came in last starts at the front, the first time it's drawn)
        var spots = Enumerable.Range(0, RaceTold.Karts).Where(i => Told.Who[i].Length > 0).OrderBy(i => last != null && Array.IndexOf(last, i) is >= 0 and var p ? -p : any.Next(1, 90)).ToArray(); for(var s = 0; s < spots.Length; s++) Told.Spot[spots[s]] = s;
        startsAt = -1; Array.Clear(Told.Times); Array.Clear(Told.Ready); (Told.Race, Told.Phase, Told.Start, first) = ((Told.Race + 1) & 63, RacePhase.Lights, now + LightsFor, -1); World.Is(Told, World.Mine >= 0 ? Told.Who[World.Mine] : string.Empty);
        changed = true;
    }
    public void Stop() { if(Told.Phase == RacePhase.Waits) return; for(var i = 0; i < RaceTold.Karts; i++) { Told.Ready[i] = false; if(!Told.Sits(i)) Empties(i); } Told.Phase = RacePhase.Waits; Array.Clear(Told.Times); changed = true; }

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

    /// <summary>A frame. me: you, if you're in it (the owner's own kart's driven in its world); there: whether somebody's still about.</summary>
    public void Step(double now, string me, Func<string, bool> there) {
        foreach(var (who, r) in racers) if(who != me && (now - r.At > Gone || !there(who))) (left_ ??= new()).Add(who); if(left_ != null) { foreach(var who in left_) { if(Told.Of(who) is >= 0 and var i) Leaves(i); racers.Remove(who); } left_ = null; }
        if(me.Length > 0 && Told.Of(me) is >= 0 and var own && World.Karts[own].Car is { } car) { if(!racers.TryGetValue(me, out var r)) racers[me] = r = new(); r.At = now; if(own == World.Mine) Did(r, own, World.Threw.Nr % 91, World.Threw.What, World.Threw.S, World.Threw.Off, World.Takes % 91, World.TookBox, World.Hits % 91, World.HitId, car.Done ? car.DoneAt : 0, now); }
        if(!Running && Told.People > 0) Counts(now);
        if(Told.Phase == RacePhase.Lights && now >= Told.Start) { Told.Phase = RacePhase.Races; changed = true; }
        if(Told.People == 0) { Stop(); return; }   // (nobody left in it, over or not: all eight stand on the line again)
        if(Told.Phase == RacePhase.Races) {
            var left = 0; for(var i = 0; i < RaceTold.Karts; i++) if(Told.Sits(i) && Told.Times[i] == 0) left++; if(left == 0) { if(overAt == 0) overAt = now + 1.2; } else overAt = first >= 0 && now - first > Waits ? now : 0;
            if(overAt > 0 && now >= overAt) { overAt = 0; Told.Phase = RacePhase.Over; Told.Ended = now; for(var i = 0; i < RaceTold.Karts; i++) if(Told.Who[i].Length > 0 && Told.Times[i] == 0) Told.Times[i] = -1; changed = true; }
        }
    }
    /// <summary>Started by whoever's it is to: off once the time's up, stopped again if they take it back. An older plugin, where all have to be ready, sees them all ready for that long.</summary>
    private void Counts(double now) {
        var wants = racers.TryGetValue(Starter, out var r) && r.Ready;
        if(!wants != startsAt < 0) { startsAt = wants ? now + (Told.People > 1 ? CountsFor : 0) : -1; changed = true; }
        for(var i = 0; i < RaceTold.Karts; i++) if(Told.Ready[i] != (wants && Told.Sits(i))) { Told.Ready[i] = !Told.Ready[i]; changed = true; }
        // (somebody's only just getting in: a moment more - but nobody holds it up by changing karts)
        if(wants && now >= startsAt && (now - satAt > 1.5 || now >= startsAt + 4)) Go(now);
    }
    public string SayAll(double now) {
        var w = World; var t = new StringBuilder(420); t.Append('b'); RaceText.Put(t, Told.Race, 1); RaceText.Put(t, now * 100, 4); long mask = 0; for(var i = 0; i < w.Track.Boxes.Length; i++) if(!w.BoxThere(i, now)) mask |= 1L << i; RaceText.Put(t, mask, 8); var laid = w.Laid.Where(l => !l.Gone && now - l.Born < l.Life).ToList(); RaceText.Put(t, laid.Count, 1);
        foreach(var l in laid) { RaceText.Put(t, l.Id, 1); RaceText.Put(t, l.By + (l.What == RaceThing.Cork ? 16 : 0), 1); RaceText.Put(t, l.S / w.Track.Length * 8280, 2); RaceText.Put(t, (l.Off / 4 + .5f) * 8280, 2); RaceText.Put(t, (now - l.Born) * 100, 2); RaceText.Put(t, l.To + 1, 1); }
        for(var i = 0; i < RaceTold.Karts; i++) { var k = w.Karts[i]; if(!k.In) continue; var seen = k.Car is { } c ? RaceSeen.Of(c, w.Got[0], w.Got[1], now) : k.Last; if(seen.At < 0) seen.At = now; RaceText.Put(t, i, 1); seen.Put(t, w.Track.Length, now); } return t.ToString();
    }
}
