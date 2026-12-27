using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;

namespace GrabbySlappy;

// The triangles near a prop and a look along its way, including walls the triangles miss.
internal sealed record TumbleMap(Action<RagWorld, Vector3, float> Look, Func<Vector3, Vector3, float, (Vector3 At, Vector3 Normal)?> Hits) {
    internal (Vector3 At, Vector3 Normal)? Crosses(Vector3 from, Vector3 to) {
        var go = to - from; var far = go.Length();
        return far > 1e-4f ? Hits(from, go / far, far) : null;
    }
}

// A fall, worked out ahead: the moment something's let go of, all of it is gone through at once - till everything lies still - and then only
// played. So it costs once, a millisecond or so spread over a few frames, and nothing while it flies. And whoever threw it knows where it
// ends before it has, and can say both in one word: everybody else goes through it by themselves and comes out at the same place.
// While something's in the mouse's hand or a leg's in it, it goes step by step instead. No game in here.
internal sealed class TumbleRun(TumbleMap map) {
    internal const float Tick = 1 / 60f;
    internal struct Frame { public Vector3 At; public Quaternion Turn; public Vector3 Speed, Spin; public bool Asleep; }
    internal sealed class Thing {
        internal Tumble.Body B = null!;
        internal Frame[] Path = Array.Empty<Frame>(); internal int Count; internal long From;   // (Path[k]: how it is after step From + k)
        internal Vector3 At; internal Quaternion Turn = Quaternion.Identity;                      // (as it's to be seen now - its middle)
        internal bool Moving => Count > 0;
        internal (Vector3 At, Quaternion Turn)? End; internal bool Bent; internal (int K, Frame How)? Via; internal bool? Clean;   // (where it has to come to lie, as somebody else said; its way's been bent to that)
        internal int Hit = -1;                                                                    // (when it first touched something)
        internal bool Told; internal bool Lost;
        internal Smash? Breaks; internal bool Broken;                                            // (glass: where it goes to pieces, on its way; it has, to be seen)
        internal Vector3 SlipAt; internal Quaternion SlipTurn = Quaternion.Identity;             // (seen somewhere a little else before: over to the new way bit by bit)
        internal Landing? Due;                                                                    // (yours, thrown: where the game itself says it comes to first, as it was shown while aiming)
        internal Tumble.Leg[]? Meets; internal Met? Hits; internal bool HitSeen; internal nint Whom;   // (thrown at somebody: them, as they stood when it set off; when and how it hits them)
        internal long Seen; internal object? Of;
    }
    /// <summary>How something set off, and where it ends: all anyone else needs of it.</summary>
    internal readonly record struct Flight(Thing Thing, int After, Vector3 At, Quaternion Turn, Vector3 Speed, Vector3 Spin, Vector3 EndAt, Quaternion EndTurn, Smash? Breaks = null, Met? Hits = null, int First = 0);
    /// <summary>What it comes to first: after so many steps, where, which way that faces.</summary>
    internal readonly record struct Landing(int K, Vector3 At, Vector3 Normal);
    /// <summary>Hit whoever it was thrown at: so many steps on its way, how fast it was going, how hard that was.</summary>
    internal readonly record struct Met(int K, Vector3 Speed, float Hard);
    /// <summary>Gone to pieces: so many steps on its way, where it was hit (from its middle), which way that faces, how fast it came, how hard that was.</summary>
    internal readonly record struct Smash(int K, Vector3 At, Vector3 Way, Vector3 Speed, Vector3 Spin, float Hard);

    internal readonly Tumble T = new();
    internal readonly Dictionary<long, Thing> Things = new();
    internal TumbleMap Map { get; } = map;
    internal float Budget = .6f; internal int AtOnce = 45;           // (ms and steps a frame, at most)
    internal readonly List<Flight> Done = new();                     // (come to an end since you last looked: yours)
    internal readonly List<Thing> Smashed = new();                   // (gone to pieces, this frame)
    internal readonly List<Thing> Struck = new();                    // (hit somebody, this frame)
    internal readonly List<Tumble.Knock> Heard = new();              // (this frame's)
    private readonly List<(long Step, Tumble.Knock What)> knocks = new();
    private readonly List<(long Step, long Id, Frame How, bool Wakes)> starts = new();
    private readonly List<(Vector3 At, RagWorld World, long Used)> worlds = new();
    private readonly Stack<RagWorld> spare = new();                  // (all was still since: some 100 KB each, for what's next looked at)
    private const float Reach = 3; private const int Worlds = 8;
    private double time; private long ahead, lastLive; private int looked; private bool untold;
    private static readonly RagWorld nothing = new();
    internal long Now => (long)(time / Tick);
    internal bool Idle { get; private set; } = true;
    internal int Ahead => (int)Math.Max(0, ahead - Now);
    internal bool Live;                                              // (set each frame: something's got hold of one)

    private static int warm;
    /// <summary>Gone through once with nothing to see, on a thread of its own: or the first throw of the day would be the slow one (the runtime only makes code quick once it's been used).</summary>
    internal static void Warm() {
        if(System.Threading.Interlocked.Exchange(ref warm, 1) != 0) return;
        Background.Run("props that fall, once ahead", stopping => {
            var room = new TumbleMap(static (w, at, reach) => {
                w.Clear(at, reach);
                w.AddBox(new(at.X, -.5f, at.Z), new(8, .5f, 8), Quaternion.Identity);
                w.AddBox(new(0, .35f, 0), new(.6f, .35f, .4f), Quaternion.Identity);
            }, static (_, _, _) => null);
            for(var n = 0; n < 12; n++) {
                var run = new TumbleRun(room) { Budget = 50, AtOnce = 400 };
                var i = 0; foreach(var name in new[] { "highball", "winebottle", "pack", "can_cola", "ashtray" }) { var s = TumbleShapes.Of(name, 1)!; run.Rest(++i, s, new Vector3(i * .12f - .3f, .72f + s.Half.Z, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), false); }
                var t = run.Things[4]; run.Throw(t, new(-1.2f, 1.1f, 0), t.Turn, new(4, 1, 0), new(3, n, 2));
                for(var f = 0; f < 400; f++) { run.T.Legs.Clear(); if(f is > 300 and < 330) run.T.Legs.Add(new(new(0, .3f, f * .02f - 6.3f), new(0, .05f, f * .02f - 6.3f), .05f, new(0, 0, 1.2f))); run.Step(Tick); }
                if(stopping.WaitHandle.WaitOne(60)) return;
            }
        });
    }

    /// <summary>Something that's there: standing, lying. Told again: moved there - unless it's on its way.</summary>
    internal Thing Rest(long id, Tumble.Shape s, Vector3 at, Quaternion turn, bool still) {
        if(!Things.TryGetValue(id, out var t)) { Things[id] = t = new Thing { At = at, Turn = turn }; t.B = T.Add(id, s, at, turn, default, default, nothing); t.B.Asleep = true; }
        t.Seen = Now; if(t.Broken) return t; t.B.Fixed = still && !t.Moving;
        if(t.Moving) return t;
        if(t.B.S != s) t.B.S = s;
        if(t.B.At != at || t.B.Turn != turn) (t.B.At, t.B.Turn, t.At, t.Turn, t.B.Asleep, t.B.Speed, t.B.Spin) = (at, turn, at, turn, true, default, default);
        return t;
    }
    internal void Forget(long id) { if(Things.Remove(id, out _)) { T.Remove(id); starts.RemoveAll(s => s.Id == id); } }
    internal void Clear() { Things.Clear(); T.All.Clear(); starts.Clear(); knocks.Clear(); Done.Clear(); worlds.Clear(); spare.Clear(); Idle = true; untold = false; }

    /// <summary>Off it goes: yours - it sets others going, and where it ends is yours to say.</summary>
    internal void Throw(Thing t, Vector3 at, Quaternion turn, Vector3 speed, Vector3 spin, nint whom = 0, Tumble.Leg[]? meets = null, Landing? due = null) {
        Back(Now); t.Due = due; (t.Whom, t.Meets, t.Hits, t.HitSeen, t.B.Meets) = (whom, meets, null, false, null); (t.Via, t.Clean) = (null, null); t.B.Fixed = false; t.B.Wakes = true; t.B.Patience = 9; t.End = null; t.Bent = false; t.Told = false; t.Breaks = null; t.Broken = t.B.Broke = false;
        Set(t, new Frame { At = at, Turn = turn, Speed = speed, Spin = spin }); lastLive = Now; untold = true; Idle = false;
    }
    /// <summary>A pair's: off after so many steps, to end there.</summary>
    internal void Fly(Thing t, int after, Vector3 at, Quaternion turn, Vector3 speed, Vector3 spin, Vector3 endAt, Quaternion endTurn, Smash? breaks = null, nint whom = 0, Tumble.Leg[]? meets = null, Met? hits = null, (int K, Frame How)? via = null, bool? clean = null) {
        Back(Now); t.Due = null; (t.Whom, t.Meets, t.Hits, t.HitSeen, t.B.Meets) = (whom, meets, hits, false, null); (t.Via, t.Clean) = (via, clean); (t.Breaks, t.Broken, t.B.Broke, t.B.Breaks) = (breaks, false, false, 0);
        t.End = (endAt, endTurn); t.Bent = false; t.Told = true; t.B.Fixed = false; t.B.Patience = 6; starts.RemoveAll(s => s.Id == t.B.Id);
        starts.Add((Now + Math.Clamp(after, 0, 600), t.B.Id, new Frame { At = at, Turn = turn, Speed = speed, Spin = spin }, false)); Idle = false;
    }
    /// <summary>In the mouse's hand: which place of it (from its middle, its own axes), and where to.</summary>
    internal void Hold(Thing t, Vector3 place, Vector3 to) {
        if(!t.B.Held) { Back(Now); t.B.Fixed = false; t.B.Wakes = true; t.End = null; t.Told = false; Tumble.Wake(t.B); }
        (t.B.Held, t.B.HeldAt, t.B.HeldTo) = (true, place, to); t.B.Stuck = t.B.Flies = false; Live = true; untold = true; Idle = false;
    }
    internal void LetGo(Thing t) { if(!t.B.Held) return; Back(Now); t.B.Held = false; lastLive = Now; }

    private void Set(Thing t, in Frame f) {
        t.SlipAt = t.At - f.At; t.SlipTurn = Quaternion.Normalize(t.Turn * Quaternion.Conjugate(f.Turn)); if(t.SlipAt.LengthSquared() > 4) { t.SlipAt = default; t.SlipTurn = Quaternion.Identity; }
        (t.B.At, t.B.Turn, t.B.Speed, t.B.Spin) = (f.At, Quaternion.Normalize(f.Turn), f.Speed, f.Spin); (t.B.Stuck, t.B.Flies, t.B.Fixed) = (false, t.B.S.Tip > 0, false); Tumble.Wake(t.B); t.Count = 0; t.Hit = -1; t.Lost = false; t.From = ahead - 1; Keep(t);
    }
    private static void Keep(Thing t) {
        if(t.Count == t.Path.Length) Array.Resize(ref t.Path, Math.Max(128, t.Path.Length * 2));
        t.Path[t.Count++] = new Frame { At = t.B.At, Turn = t.B.Turn, Speed = t.B.Speed, Spin = t.B.Spin, Asleep = t.B.Asleep };
    }

    /// <summary>What's been worked out past that step isn't so any more: everything as it was then.</summary>
    private void Back(long step) {
        if(Idle) { ahead = step + 1; return; }
        if(ahead <= step + 1) return;
        foreach(var t in Things.Values) {
            if(t.Count == 0) continue;
            var k = step - t.From;
            if(k >= t.Count - 1) continue;
            // (not begun yet: it stands there)
            var f = t.Path[Math.Max(k, 0)]; if(k <= 0 && t.Path[0].Speed == default && t.Path[0].Spin == default) f.Asleep = true;
            t.Count = f.Asleep && k <= 0 ? 0 : (int)Math.Max(k, 0) + 1; t.Bent = false; if(t.Hit >= t.Count) t.Hit = -1; if(t.Breaks != null) { t.B.Broke = false; if(!t.Told) t.Breaks = null; } if(!t.Told && !t.HitSeen && t.Hits is { } hits && hits.K >= t.Count) t.Hits = null;
            (t.B.At, t.B.Turn, t.B.Speed, t.B.Spin, t.B.Asleep, t.B.Still, t.B.Restless) = (f.At, f.Turn, f.Speed, f.Spin, f.Asleep, 0, 0); t.B.Stuck = false; t.B.Flies = t.B.S.Tip > 0 && !f.Asleep;
        }
        knocks.RemoveAll(q => q.Step > step); ahead = step + 1;
    }

    /// <summary>A frame: a little further ahead, and everything where it is by now.</summary>
    internal void Step(float dt) {
        Heard.Clear(); Smashed.Clear(); Struck.Clear(); looked = 0;
        var before = Now; time += Math.Clamp(dt, 0, .1f);
        if(Idle && !Live && !LegsAt()) { ahead = Now + 1; return; }
        if(Idle) { Idle = false; ahead = before + 1; }
        var live = Live || LegsAt();
        if(live) { Back(before); lastLive = Now; untold = true; }
        var began = Stopwatch.GetTimestamp(); var n = 0; var must = Now + 1;
        while(ahead <= must || !live && !Rests() && n < AtOnce && Stopwatch.GetElapsedTime(began).TotalMilliseconds < Budget) { if(!One(ahead <= must)) break; n++; }
        if(Rests() && !live) Finished();
        Show(dt); Live = false;
    }
    private bool LegsAt() { foreach(var leg in T.Legs) if(leg.Speed.LengthSquared() > .2f * .2f) foreach(var t in Things.Values) if(!t.B.Fixed && Tumble.LegTouches(leg with { }, t.At, t.B.S.Far, .03f)) return true; return false; }
    private bool Rests() { if(starts.Count > 0) return false; foreach(var b in T.All) if(!b.Asleep) return false; return true; }

    private bool One(bool must) {
        for(var i = starts.Count - 1; i >= 0; i--) if(starts[i].Step <= ahead) { var s = starts[i]; starts.RemoveAt(i); if(Things.TryGetValue(s.Id, out var t)) { t.B.Wakes = s.Wakes; Set(t, s.How); } }
        // (thrown: nothing's in its way till it's nearly where it comes to - whatever else there may be that nobody sees)
        flying.Clear(); foreach(var t in Things.Values) if(t.Due is { } due && t.Count > 0 && ahead - t.From < due.K - 1) flying.Add(t.B);
        // the world round each of them. A look or two a frame: the rest of the way waits for the next one
        foreach(var b in T.All) if(!b.Asleep) {
            if(flying.Contains(b)) { b.World = nothing; continue; }
            if(WorldOf(b.At) is { } w) { b.World = w; continue; }
            if(looked >= 2 && !must) return false;
            looked++; b.World = LookAt(b.At + b.Speed * .2f, b.At);
        }
        foreach(var t in Things.Values) { t.B.Knocked = 0; t.B.Touched = false; if(t.Meets != null) Meet(t); }
        T.Step(Tick);
        foreach(var k in T.Knocks) knocks.Add((ahead, k));
        foreach(var t in Things.Values) {
            var b = t.B;
            if(b.Asleep && (t.Count == 0 || t.Path[t.Count - 1].Asleep)) continue;
            if(t.Count == 0) { t.From = ahead - 1; t.Hit = -1; (var at, var turn, b.At, b.Turn) = (b.At, b.Turn, t.At, t.Turn); var (v, s) = (b.Speed, b.Spin); (b.Speed, b.Spin) = (default, default); Keep(t); (b.At, b.Turn, b.Speed, b.Spin) = (at, turn, v, s); t.End = null; t.Told = !b.Wakes; }
            while(t.From + t.Count < ahead) { var last = t.Path[t.Count - 1]; if(t.Count == t.Path.Length) Array.Resize(ref t.Path, t.Path.Length * 2); t.Path[t.Count++] = last; }
            // (something of ours was in its way first, a hoop: the game knows nothing of that. Another way it goes from there)
            if(t.Due is { } off && ahead - t.From < off.K - 1 && (b.Knocked > .15f || b.Stuck || Vector3.Distance(b.Speed, t.Path[t.Count - 1].Speed) > 9.81f * Tick + .35f)) t.Due = null;
            if(t.Due is { } comes && ahead - t.From >= comes.K - 1) {
                // (there, and nothing's stopped it: that does. Thrown at somebody and off them: never mind)
                if(b.Knocked > .5f || b.Broke || b.Stuck || t.Hits != null) t.Due = null; else if(ahead - t.From >= comes.K + 1) { if(Vector3.Distance(b.At, comes.At) < b.S.Far + b.Speed.Length() * Tick * 3 + .1f) Comes(b, comes); t.Due = null; }
            }
            if(!b.Stuck && !b.Broke && !b.Held) Caught(b, t.Path[t.Count - 1].At);
            if(t.Hit < 0 && b.Knocked > .2f) t.Hit = t.Count;
            // (out of the world: that's the end of it)
            if(b.At.Y < t.Path[0].At.Y - 25) { t.Lost = true; b.Asleep = true; b.Speed = b.Spin = default; }
            Keep(t);
            if(t.Via is { } via && t.Count - 1 == via.K) Through(t, via.How);
            if(b.Touched && t.Hits == null && !t.Told) t.Hits = new(t.Count - 1, b.TouchSpeed, b.TouchHard);
            // (glass: yours, hit too hard. A pair's: as they've said)
            if(b.Broke && t.Breaks == null) t.Breaks = new(t.Count - 1, b.HitAt - b.At, b.HitWay, b.HitSpeed, b.HitSpin, b.Hard);
            else if(t.Told && !b.Broke && t.Breaks is { } said && (t.Count - 1 >= said.K || b.Asleep)) { t.Breaks = said with { K = t.Count - 1 }; b.Broke = b.Asleep = true; b.Speed = b.Spin = default; t.Path[t.Count - 1].Asleep = true; }
            if(b.Asleep) Bend(t);
        }
        ahead++;
        return true;
    }

    private readonly HashSet<Tumble.Body> flying = new();
    /// <summary>It's come to what it was thrown at: to pieces there, or off it again.</summary>
    private static void Comes(Tumble.Body b, in Landing on) {
        var off = b.S.Ball > 0 ? b.S.Ball : b.S.Tip > 0 ? .004f : MathF.Min(b.S.Half.X, MathF.Min(b.S.Half.Y, b.S.Half.Z)); var into = Vector3.Dot(b.Speed, on.Normal);
        (b.At, b.Knocked) = (on.At + on.Normal * off, MathF.Max(b.Knocked, -into));
        if(into >= 0) return;
        if(b.Breaks > 0 && -into > b.Breaks * .6f) { (b.Hard, b.HitAt, b.HitWay, b.HitSpeed, b.HitSpin) = (MathF.Max(-into, b.Breaks + .1f), on.At, on.Normal, b.Speed, b.Spin); b.Broke = b.Asleep = true; b.Speed = b.Spin = default; return; }
        b.Speed -= on.Normal * (into * (1 + b.S.Bounce)); b.Speed -= (b.Speed - on.Normal * Vector3.Dot(b.Speed, on.Normal)) * .3f; b.Spin *= .7f;
    }

    /// <summary>Whatever the triangles near it said: it never goes into anything deeper than a little, let alone through it. Back out of it, off it again.</summary>
    private void Caught(Tumble.Body b, Vector3 was) {
        var go = b.At - was; var far = go.Length(); if(far < .002f) return;
        var off = b.S.Ball > 0 ? b.S.Ball : MathF.Min(b.S.Half.X, MathF.Min(b.S.Half.Y, b.S.Half.Z)); go /= far;
        if(Map.Crosses(was, was + go * (far + off)) is not { } hit) return;
        // (on it, as it should be: nothing to do. In it: out again, but for what lets it come to rest there)
        var over = Vector3.Dot(b.At - hit.At, hit.Normal); var least = off - MathF.Min(.015f, off * .4f); if(over >= least || Vector3.Dot(go, hit.Normal) >= 0) return;
        b.At += hit.Normal * (least - over + .001f); var into = Vector3.Dot(b.Speed, hit.Normal);
        if(into < 0) { b.Speed -= hit.Normal * (into * (into < -.8f ? 1 + b.S.Bounce * .7f : 1)); b.Speed -= (b.Speed - hit.Normal * Vector3.Dot(b.Speed, hit.Normal)) * .03f; b.Spin *= .95f; b.Knocked = MathF.Max(b.Knocked, -into); }
    }

    /// <summary>Whoever it's thrown at, where they'll be by then: going on as they went. Hit, or past them: not there for long any more.</summary>
    private void Meet(Thing t) {
        var on = t.Count == 0 ? 0 : (int)(ahead - t.From);
        if(on > 110 || t.Hits is { } hit && on > hit.K + 30) { t.Meets = null; t.B.Meets = null; return; }
        var them = t.B.Meets ??= new Tumble.Leg[t.Meets!.Length];
        for(var i = 0; i < them.Length; i++) { var part = t.Meets![i]; var gone = part.Speed * (on * Tick); them[i] = part with { A = part.A + gone, B = part.B + gone }; }
    }

    private RagWorld? WorldOf(Vector3 at) {
        for(var i = 0; i < worlds.Count; i++) if(Vector3.DistanceSquared(worlds[i].At, at) < (Reach - .7f) * (Reach - .7f)) { worlds[i] = worlds[i] with { Used = ahead }; return worlds[i].World; }
        return null;
    }
    private RagWorld LookAt(Vector3 at, Vector3 from) {
        if(Vector3.Distance(at, from) > Reach - 1) at = from + Vector3.Normalize(at - from) * (Reach - 1);
        RagWorld w; { var old = 0; for(var i = 1; i < worlds.Count; i++) if(worlds[i].Used < worlds[old].Used) old = i;
            // (never one that something's on just now, however many that makes: it'd fall through)
            if(worlds.Count < Worlds || worlds[old].Used >= ahead) w = spare.TryPop(out var kept) ? kept : new RagWorld(); else { w = worlds[old].World; worlds.RemoveAt(old); } }
        Map.Look(w, at, Reach); worlds.Add((at, w, ahead));
        return w;
    }
    /// <summary>Where one that's on its way comes to lie. Null: not worked out that far yet, held, out of the world, or in pieces by then.</summary>
    internal static Frame? EndOf(Thing t) => t.Count > 0 && t.Breaks == null && !t.Lost && !t.B.Held && t.Path[t.Count - 1] is { Asleep: true } last ? last : null;

    /// <summary>What's been looked at may be out of date: looked at again.</summary>
    internal void WorldChanged() => worlds.Clear();

    /// <summary>Somewhere it's come by, on its way: there exactly, and on from there as it did over there.</summary>
    private void Through(Thing t, in Frame there) {
        t.Via = null; var last = t.Count - 1; var off = there.At - t.Path[last].At;
        if(off.LengthSquared() > 1) return;
        var from = (int)Math.Clamp(Math.Max(t.Hit, Now - t.From + 1), 1, last);
        for(var k = from; k <= last; k++) { var x = (k - from + 1f) / (last - from + 1); t.Path[k].At += off * (x * x * (3 - 2 * x)); }
        (t.Path[last].Turn, t.Path[last].Speed, t.Path[last].Spin) = (there.Turn, there.Speed, there.Spin); (t.B.At, t.B.Turn, t.B.Speed, t.B.Spin) = (there.At, Quaternion.Normalize(there.Turn), there.Speed, there.Spin); Tumble.Wake(t.B);
    }

    /// <summary>Its way bent, so it ends where it has to: from where it first hits something on, or from now.</summary>
    private void Bend(Thing t) {
        if(t.End is not { } end || t.Bent) return;
        t.Bent = true;
        var last = t.Path[t.Count - 1]; var off = end.At - last.At; var by = Quaternion.Normalize(end.Turn * Quaternion.Conjugate(last.Turn)); if(by.W < 0) by = new(-by.X, -by.Y, -by.Z, -by.W);
        var from = (int)Math.Max(Math.Max(t.Hit, 0), Now - t.From + 1);
        // (hardly any way left: a little longer)
        if(t.Breaks != null) from = (int)Math.Clamp(Now - t.From + 1, 1, Math.Max(1, t.Count - 4)); else   // (it's gone as it gets there: over all of its way)
        while(t.Count - from < 16) Keep(t);
        for(var k = Math.Max(from, 1); k < t.Count; k++) {
            var x = (k - from + 1f) / (t.Count - from); var w = x * x * (3 - 2 * x); ref var f = ref t.Path[k];
            f.At += off * w; f.Turn = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, by, w) * f.Turn);
        }
        (t.B.At, t.B.Turn) = end; t.Path[t.Count - 1].At = end.At; t.Path[t.Count - 1].Turn = end.Turn;
    }

    /// <summary>All of it's come to an end, ahead of time: what of it's yours is told.</summary>
    private void Finished() {
        if(!untold) return;
        untold = false;
        foreach(var t in Things.Values) {
            if(t.Count == 0 || t.Told) continue;
            t.Told = true;
            var last = t.Path[t.Count - 1]; var first = t.Path[0];
            // (only shaken: as if nothing had been)
            var k = (int)Math.Clamp(lastLive - t.From, 0, t.Count - 1);
            while(k < t.Count - 1 && t.Path[k].Speed.LengthSquared() < .12f * .12f && t.Path[k].Spin.LengthSquared() < 1) k++;
            var s = t.Path[k];
            Done.Add(new(t, (int)(t.From + k - lastLive), s.At, s.Turn, k == t.Count - 1 ? default : s.Speed, k == t.Count - 1 ? default : s.Spin, last.At, last.Turn, t.Breaks is { } broke ? broke with { K = Math.Max(0, broke.K - k) } : null, t.Hits is { } hits ? hits with { K = Math.Max(0, hits.K - k) } : null, k));
        }
    }

    private void Show(float dt) {
        var all = true; var at = time / Tick; var keep = MathF.Exp(-dt * 11);
        foreach(var t in Things.Values) {
            if(t.Count == 0) continue;
            if(t.Hits is { } hits && !t.HitSeen && at - t.From >= hits.K) { t.HitSeen = true; Struck.Add(t); }
            if(t.Breaks is { } breaks && !t.Broken && at - t.From >= breaks.K) { t.Broken = true; Smashed.Add(t); }
            var k = at - t.From; var i = (int)Math.Clamp(Math.Floor(k), 0, t.Count - 1); ref var a = ref t.Path[i];
            if(i >= t.Count - 1) { (t.At, t.Turn) = (a.At, a.Turn); if(a.Asleep && !t.B.Held) { if(t.SlipAt.LengthSquared() < 1e-7f) { t.Count = 0; t.SlipTurn = Quaternion.Identity; } } }
            else { ref var b = ref t.Path[i + 1]; var u = (float)Math.Clamp(k - i, 0, 1); t.At = Vector3.Lerp(a.At, b.At, u); t.Turn = Quaternion.Slerp(a.Turn, b.Turn, u); }
            if(t.SlipAt != default || t.SlipTurn != Quaternion.Identity) {
                t.SlipAt *= keep; t.SlipTurn = Quaternion.Slerp(Quaternion.Identity, t.SlipTurn, keep); if(t.SlipAt.LengthSquared() < 1e-8f && MathF.Abs(t.SlipTurn.W) > .99999f) { t.SlipAt = default; t.SlipTurn = Quaternion.Identity; }
                t.At += t.SlipAt; t.Turn = Quaternion.Normalize(t.SlipTurn * t.Turn);
            }
            all &= t.Count == 0;
        }
        for(var i = 0; i < knocks.Count; i++) if(knocks[i].Step <= Now) { Heard.Add(knocks[i].What); knocks.RemoveAt(i--); }
        if(all && Rests()) { Idle = true; Spare(); knocks.Clear(); }
    }

    /// <summary>Keep the lists for the next throw. Nothing still on the floor should use the old triangles.</summary>
    private void Spare() {
        foreach(var w in worlds) if(spare.Count < Worlds) spare.Push(w.World);
        worlds.Clear();
        foreach(var b in T.All) b.World = nothing;
    }
}
