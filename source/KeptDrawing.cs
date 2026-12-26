using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>The kept cum's stand-ins: which has whose colour, for whose body, and what's on their bones this frame.</summary>
internal sealed unsafe class KeptDrawing(KeptOwners keptOwners, SkinNow skinNow, KeptDrawing.Needs needs) {
    internal sealed class Needs {
        internal delegate bool StandIn(nint holder, nint slot, string? look, Vector3 at, float size, float? fade, out StandInFrame stand, string reader = nameof(KeptDrawing));
        internal delegate bool SkinSpot(nint actor, int vertex, int[] around, out Vector3 at, out Vector3 normal, out Quaternion rootTurn, OwnPoint? own = null);
        /// <summary>A stand-in found, shown and put somewhere.</summary>
        internal required StandIn StandInFor { get; init; }
        /// <summary>Where a point of somebody's skin is now, and its facing.</summary>
        internal required SkinSpot SkinSpotNow { get; init; }
        /// <summary>Your cum's look.</summary>
        internal required Func<string> ShotLook { get; init; }
        /// <summary>Somebody's coming, or what they shot is still settling: till then.</summary>
        internal required Func<double> ShotUntil { get; init; }
    }

    private const float KeptShowWithin = 25f, KeptHideBeyond = 35f;
    private readonly Dictionary<nint, double> keptSlotSince = new();
    private int keptMade;   // (how many of each kept stand-in are made - kept while any of it's near)
    private readonly (string Look, int Part, nint Body)?[] keptSlotHolds = new (string, int, nint)?[FluidSlots.Kept.Length];   // (each kept stand-in's colour, which of that colour's stand-ins it is - and whose body it was given for)
    private readonly double[] keptSlotHeldAt = new double[FluidSlots.Kept.Length];   // (when its colour was last wanted on it)
    private readonly string?[] keptSlotLook = new string?[FluidSlots.Kept.Length];   // (the colour last asked of each - one asked for again isn't made again)
    private const int KeptMineFirst = 2;          // (your own colour: this many of its stand-ins before anyone else's)
    private const double KeptSlotRest = 0.5;      // (s: a colour gone from its stand-in - kept there, folded away, in case it's back)
    private string CumShotLook => needs.ShotLook();
    private double cumShotUntil => needs.ShotUntil();

    // ---- a body read again (a new outfit, even one piece of it): the points kept cum's on are numbers in the reading
    // before, and mean nothing in the new one. Each kept point is put back where it sat on the body at rest - the same in
    // any outfit - on the same kind of thing it was on:
    //  - the skin itself: on skin again, never on anything worn - a top put on over it (its skin under it not drawn, so
    //    not read - or read, but with the top right over it) hides it; the top off again, it's back. What was already
    //    worn right there when it was kept (a neckline, a strap beside it) doesn't;
    //  - something worn: only on that same piece again, about where it was.
    // Nothing that near, or another race: hidden, and tried again at the next reading - always from where it first sat,
    // never from a point it was moved to. A body without a game id of its own isn't moved at all (KeptOwnBody).
    // (Right where it landed between those points - Own - is on in a new reading of the very same clothes; in any others
    // it's let go of for good, and the points alone are gone by.)

    private const int KeptRemapEachFrame = 64;     // (points looked for in a frame - a whole outfit's worth over a few)
    private int keptRemapLeft;
    private bool keptRemapBusy;                    // (something put back this frame, or waiting its turn: the log waits)
    private int keptBack, keptWornOver, keptNothingNear;

    /// <summary>(The bone update) a kept blob on a body read again: put on the new reading. False: not yet (being read, or
    /// waiting its turn), or nowhere to go - hidden till the next reading.</summary>
    private bool KeptRemapBlob(KeptBlob b, SkinCloud cloud, nint body) {
        if(!keptOwners.KeptOwnBody(body)) {                                                // (not one to move: as it always was)
            if(cloud.Vertices.Count != b.Points) return false;
            (b.Own, b.BehindOwn) = (b.Own?.In(cloud), b.BehindOwn?.In(cloud));
            return true;
        }
        if(cloud.Vertices.Count == 0 || cloud.RestGrid == null) return false;   // (nothing read: wait for a reading that has it)
        keptRemapBusy = true;
        if(keptRemapLeft <= 0) return false;
        keptRemapLeft -= b.BehindAnchor.Known ? 2 : 1;
        var sameRace = cloud.Race == b.Race;
        var wornOver = false;
        b.Vertex = sameRace ? KeptPlace(cloud, b.Anchor, out wornOver) : -1;
        b.Around = SkinAround(cloud, b.Vertex);
        b.BehindVertex = sameRace ? KeptPlace(cloud, b.BehindAnchor, out _) : -1;
        b.BehindAround = SkinAround(cloud, b.BehindVertex);
        (b.Own, b.BehindOwn) = (b.Own?.In(cloud), b.BehindOwn?.In(cloud));
        b.Read = cloud.Read;
        if(b.Vertex >= 0) keptBack++; else if(wornOver) keptWornOver++; else keptNothingNear++;
        return b.Vertex >= 0;
    }

    /// <summary>(The bone update) a kept strand on a body read again: each of its points on the skin put on the new reading.
    /// False: not yet, or a point of it with nowhere to go - the whole strand hidden till the next reading.</summary>
    private bool KeptRemapStrand(KeptStrand s, SkinCloud cloud, nint body) {
        if(!keptOwners.KeptOwnBody(body)) {                                                // (not one to move: as it always was)
            if(cloud.Vertices.Count != s.Points) return false;
            foreach(var p in s.P) p.Own = p.Own?.In(cloud);
            return true;
        }
        if(cloud.Vertices.Count == 0 || cloud.RestGrid == null) return false;   // (nothing read: wait for a reading that has it)
        keptRemapBusy = true;
        if(keptRemapLeft <= 0) return false;
        var sameRace = cloud.Race == s.Race;
        bool all = true, anyWornOver = false;
        foreach(var p in s.P) {
            if(p.State != 2) continue;
            keptRemapLeft--;
            var wornOver = false;
            p.Vertex = sameRace ? KeptPlace(cloud, p.Anchor, out wornOver) : -1;
            p.Around = SkinAround(cloud, p.Vertex);
            p.Own = p.Own?.In(cloud);
            if(p.Vertex < 0) all = false;
            anyWornOver |= wornOver;
        }
        s.Read = cloud.Read;
        s.Points = cloud.Vertices.Count;   // (still on a body: never 0 - that's a strand on the floor)
        if(all) keptBack++; else if(anyWornOver) keptWornOver++; else keptNothingNear++;
        return all;
    }

    /// <summary>Kept cum that found no place on the reading of its body that's the one now (something worn over it,
    /// nothing near): hidden till the next reading - it takes no stand-in meanwhile.</summary>
    private bool KeptHiddenNow(nint body, int read) => Skin(body) is { } cloud && cloud.Read == read;

    /// <summary>(The bone update, each frame first) a new frame's lookups - and, logging on, what a reading put back, once
    /// it's all been done.</summary>
    internal void KeptRemapFrame() {
        if(!keptRemapBusy && keptBack + keptWornOver + keptNothingNear > 0) {
            Log.Event("kept", $"body read again: {keptBack} back on, {keptWornOver} hidden under something worn, {keptNothingNear} hidden (nothing of theirs near)");
            keptBack = keptWornOver = keptNothingNear = 0;
        }
        keptRemapBusy = false;
        keptRemapLeft = KeptRemapEachFrame;
    }

    /// <summary>None kept: the stand-ins let go - but while a shot's going, one of yours is made ahead.</summary>
    internal void DrawNothingKept(nint me, double now) {
        Array.Clear(keptSlotHolds);
        Array.Clear(keptSlotLook);   // (their stand-ins let go: a colour coming back starts afresh)
        keptMade = 0;
        if(CumStays && now < cumShotUntil && Root(me, out var meAt, out _, out _)) {
            keptMade = 1;
            keptSlotLook[0] = CumShotLook;
            WarmKept(me, FluidSlots.Kept[0], meAt, now);
        }
    }

    // ---- this frame's: what's near, and whose colour gets which stand-in
    private readonly List<(KeptGroup G, KeptBlob B, nint Body, float Far)> blobsNear = new();
    private readonly List<(KeptGroup G, KeptStrand S, nint Body, float Far)> strandsNear = new();
    private readonly List<nint> bodiesNow = new();
    private readonly Dictionary<string, List<(KeptGroup G, KeptBlob B, nint Body, float Far)>> lookBlobs = new();
    private readonly Dictionary<string, List<(KeptGroup G, KeptStrand S, nint Body, float Far)>> lookStrands = new();
    private readonly Dictionary<string, float> lookNear = new();
    private readonly Dictionary<nint, float> bodyNear = new();
    private readonly Dictionary<nint, List<string>> bodyLooks = new();
    private readonly HashSet<(string, int, nint)> held = new();   // (as the frame before left them)
    private readonly Dictionary<string, int> granted = new();
    private readonly Dictionary<(string, int), nint> grantedFor = new();   // (each stand-in given: for whose body)
    private readonly Dictionary<nint, int> perBody = new();

    /// <summary>The groups near the camera, each piece on a stand-in.</summary>
    /// <param name="at">Whose bodies are around, and where they're known by.</param>
    internal void DrawKeptCum(Dictionary<string, KeptGroup>.ValueCollection groups, Dictionary<uint, nint> at, nint me, Vector3 camera, double now) {
        FindNear(groups, at, camera);
        // (the bodies' skin as drawn this frame - Customize+ and all)
        if(bodiesNow.Count > 0) {
            foreach(var body in bodiesNow) skinNow.Forget(body);
            foreach(var body in bodiesNow) { RecordPre(body); Follow(body); }
        }
        KeepNearest();
        var myLook = CumShotLook;
        var shooting = CumStays && now < cumShotUntil;
        SortByLook(myLook);
        Grant(me, myLook);
        foreach(var (look, has) in granted) {
            if(lookBlobs.TryGetValue(look, out var lb) && lb.Count > ShotPerStandIn) Arrange(lb, x => x.Body, ShotPerStandIn, look, has);
            if(lookStrands.TryGetValue(look, out var ls) && ls.Count > StrandTubes) Arrange(ls, x => x.Body, StrandTubes, look, has);
        }
        HoldStandIns(myLook, shooting, now);
        DrawStandIns(me, myLook, shooting, now);
    }

    /// <summary>Every kept piece near the camera - packed onto as few stand-ins as can hold them (16 blobs to one, 3 strands):
    /// only the ones needed are made, so nothing else is starved of the game's few object slots.</summary>
    private void FindNear(Dictionary<string, KeptGroup>.ValueCollection groups, Dictionary<uint, nint> at, Vector3 camera) {
        blobsNear.Clear();
        strandsNear.Clear();
        bodiesNow.Clear();
        foreach(var g in groups) {
            nint body = 0;
            var bodyAt = g.Anchor;
            if(g.Owner != 0) {
                if(!at.TryGetValue(g.Owner, out body) || body == 0 || !Root(body, out bodyAt, out _, out _)) continue;   // (not around now: waits)
                if(KeptLeftOut(body)) continue;   // (never shown on a Lalafell)
                bodiesNow.Add(body);
            }
            foreach(var b in g.Blobs) {
                if(b.OnSkin && b.Vertex < 0 && KeptHiddenNow(body, b.Read)) { b.Shown = false; continue; }   // (no place on this reading: no stand-in)
                var far = Vector3.Distance(camera, b.OnSkin ? bodyAt : b.Centre);
                if(far < KeptShowWithin || (far < KeptHideBeyond && b.Shown)) { b.Shown = true; blobsNear.Add((g, b, body, far)); } else b.Shown = false;
            }
            foreach(var k in g.Strands) {
                if(k.Points != 0 && KeptStrandLost(k) && KeptHiddenNow(body, k.Read)) { k.Shown = false; continue; }
                var far = Vector3.Distance(camera, k.Points != 0 ? bodyAt : k.P[0].At);
                if(far < KeptShowWithin || (far < KeptHideBeyond && k.Shown)) { k.Shown = true; strandsNear.Add((g, k, body, far)); } else k.Shown = false;
            }
        }
    }

    private void KeepNearest() {
        // (the nearest as many as can be shown - then put back in their groups' order, so each stand-in holds pieces lying
        // together, and the same ones frame to frame: sorted by distance alone they swapped stand-ins as the camera moved)
        blobsNear.Sort((a, b) => a.Far.CompareTo(b.Far));
        strandsNear.Sort((a, b) => a.Far.CompareTo(b.Far));
        if(blobsNear.Count > FluidSlots.Kept.Length * ShotPerStandIn) blobsNear.RemoveRange(FluidSlots.Kept.Length * ShotPerStandIn, blobsNear.Count - FluidSlots.Kept.Length * ShotPerStandIn);
        if(strandsNear.Count > FluidSlots.Kept.Length * StrandTubes) strandsNear.RemoveRange(FluidSlots.Kept.Length * StrandTubes, strandsNear.Count - FluidSlots.Kept.Length * StrandTubes);
        blobsNear.Sort((a, b) => a.G.Born != b.G.Born ? a.G.Born.CompareTo(b.G.Born) : a.B.Nth.CompareTo(b.B.Nth));
        strandsNear.Sort((a, b) => a.G.Born != b.G.Born ? a.G.Born.CompareTo(b.G.Born) : a.S.Nth.CompareTo(b.S.Nth));
    }

    /// <summary>What's near, by whose colour it has - and which colours each body has on it.</summary>
    private void SortByLook(string myLook) {
        Spare.Empty(lookBlobs);
        Spare.Empty(lookStrands);
        Spare.Empty(bodyLooks);
        lookNear.Clear();
        bodyNear.Clear();
        foreach(var x in blobsNear) {
            var look = x.B.Look ?? myLook;
            Spare.Under(lookBlobs, look).Add(x);
            Note(look, x.Body, x.Far);
        }
        foreach(var x in strandsNear) {
            var look = x.S.Look ?? myLook;
            Spare.Under(lookStrands, look).Add(x);
            Note(look, x.Body, x.Far);
        }
        foreach(var on in bodyLooks.Values)   // (the nearest first)
            for(var i = 1; i < on.Count; i++)
                for(var k = i; k > 0 && lookNear[on[k]] < lookNear[on[k - 1]]; k--) (on[k], on[k - 1]) = (on[k - 1], on[k]);
    }

    private void Note(string look, nint body, float far) {
        if(!lookNear.TryGetValue(look, out var was) || far < was) lookNear[look] = far;
        if(!bodyNear.TryGetValue(body, out var bodyWas) || far < bodyWas) bodyNear[body] = far;
        var on = Spare.Under(bodyLooks, body);
        if(!on.Contains(look)) on.Add(look);
    }

    // (each look - whose colour - on stand-ins of its own, shared out fairly: yours first (a couple of its stand-ins),
    // then a round at a time every body near (the floor counts as one) one more stand-in, the nearest first - a colour
    // of theirs not shown yet, or else the next stand-in of one that needs more. By the colours' names alone, as it
    // was, one body in many colours took every stand-in, and what landed on anyone else didn't show. A stand-in keeps
    // its colour, and the body it was given for, from frame to frame where it can - one given another colour is made
    // again)
    private void Grant(nint me, string myLook) {
        held.Clear();
        granted.Clear();
        grantedFor.Clear();
        perBody.Clear();
        foreach(var hold in keptSlotHolds) if(hold is { } h) held.Add(h);
        var free = FluidSlots.Kept.Length;
        if(lookNear.ContainsKey(myLook)) {
            // (yours: for your body if it's on it - else the nearest body it's on; your body counted only for what's on it)
            var onMe = bodyLooks.TryGetValue(me, out var mineOn) && mineOn.Contains(myLook);
            var mineFor = onMe ? me : 0;
            var nearest = float.PositiveInfinity;
            if(!onMe) foreach(var (body, on) in bodyLooks) if(on.Contains(myLook) && bodyNear[body] < nearest) { mineFor = body; nearest = bodyNear[body]; }
            var mine = Math.Min(Need(myLook), KeptMineFirst);
            granted[myLook] = mine;
            for(var part = 0; part < mine; part++) grantedFor[(myLook, part)] = mineFor;
            free -= mine;
            if(onMe) perBody[me] = 1;
        }
        using var lent = Spare.List(out List<(nint Body, float Key)> waiting);
        for(var round = 1; free > 0 && round <= FluidSlots.Kept.Length + 1; round++) {
            waiting.Clear();
            foreach(var body in bodyLooks.Keys)
                if(perBody.GetValueOrDefault(body) < round && Next(me, body) is { } w) waiting.Add((body, w.Key));
            waiting.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach(var (body, _) in waiting) {
                if(free == 0) break;
                if(Next(me, body) is not { } w) continue;   // (nothing left for it: given already this round, with someone else's)
                granted[w.Look] = w.Part + 1;
                grantedFor[(w.Look, w.Part)] = body;
                free--;
                perBody[body] = perBody.GetValueOrDefault(body) + 1;
            }
        }
    }

    /// <summary>How many stand-ins all of that colour takes.</summary>
    private int Need(string look) => Math.Max(((lookBlobs.TryGetValue(look, out var lb) ? lb.Count : 0) + ShotPerStandIn - 1) / ShotPerStandIn,
        ((lookStrands.TryGetValue(look, out var ls) ? ls.Count : 0) + StrandTubes - 1) / StrandTubes);

    // (what a body would get next - and how near it counts for that: 3 m nearer for a stand-in it has already, so a
    // camera moving about doesn't swap the last ones back and forth)
    private (string Look, int Part, float Key)? Next(nint me, nint body) {
        string? pick = null;
        var part = 0;
        var pickKey = float.MaxValue;
        foreach(var look in bodyLooks[body])
            if(!granted.ContainsKey(look)) {
                var key = lookNear[look] - (held.Contains((look, 0, body)) ? 3f : 0f);
                if(key < pickKey) { pick = look; pickKey = key; }
            }
        if(pick == null)
            foreach(var look in bodyLooks[body])
                if(granted.TryGetValue(look, out var has) && has < Need(look)) {
                    var key = lookNear[look] - (held.Contains((look, has, body)) ? 3f : 0f);
                    if(key < pickKey) { pick = look; part = has; pickKey = key; }
                }
        if(pick == null) return null;
        return (pick, part, body == me ? float.MinValue : bodyNear[body] - (held.Contains((pick, part, body)) ? 3f : 0f));
    }

    // (a colour on more than one stand-in: each stand-in filled with what's on the body it was given for first, then
    // with what's left - so each holds its own body's, not the oldest from anywhere)
    private void Arrange<T>(List<T> pieces, Func<T, nint> bodyOf, int each, string look, int parts) {
        using var lentLeft = Spare.List(pieces, out var left);
        pieces.Clear();
        for(var part = 0; part < parts && left.Count > 0; part++) {
            var owner = grantedFor.GetValueOrDefault((look, part));
            var taken = 0;
            for(var i = 0; i < left.Count && taken < each; ) {
                if(bodyOf(left[i]) == owner) { pieces.Add(left[i]); left.RemoveAt(i); taken++; } else i++;
            }
            while(taken < each && left.Count > 0) { pieces.Add(left[0]); left.RemoveAt(0); taken++; }
        }
        pieces.AddRange(left);
    }

    private bool Wanted((string Look, int Part, nint Body) h) => granted.TryGetValue(h.Look, out var has) && h.Part < has;

    // (the stand-ins: each colour where it was; one just gone rests where it was a moment, folded away, in case it's
    // back - a body drawn again by a sync plugin; the rest where that colour was last, else the first free - while a
    // shot's going, not the spare one of yours)
    private void HoldStandIns(string myLook, bool shooting, double now) {
        for(var i = 0; i < FluidSlots.Kept.Length; i++) {
            if(keptSlotHolds[i] is not { } h) continue;
            if(Wanted(h)) { keptSlotHeldAt[i] = now; keptSlotHolds[i] = (h.Look, h.Part, grantedFor.GetValueOrDefault((h.Look, h.Part))); }
            else if(now - keptSlotHeldAt[i] > KeptSlotRest) keptSlotHolds[i] = null;
        }
        foreach(var (look, has) in granted)
            for(var part = 0; part < has; part++) {
                if(Held(look, part)) continue;
                var i = FreeSlot(look, myLook, shooting);
                if(i < 0) break;
                keptSlotHolds[i] = (look, part, grantedFor.GetValueOrDefault((look, part)));
                keptSlotHeldAt[i] = now;
            }
    }

    private int FreeSlot(string look, string myLook, bool shooting) {
        int any = -1, mySpare = -1, resting = -1;
        for(var i = 0; i < FluidSlots.Kept.Length; i++) {
            if(keptSlotHolds[i] is { } h) {
                if(!Wanted(h) && resting < 0) resting = i;   // (a resting one: given up only when nothing else is free)
                continue;
            }
            if(keptSlotLook[i] == look) return i;
            if(shooting && look != myLook && keptSlotLook[i] == myLook) { if(mySpare < 0) mySpare = i; continue; }
            if(any < 0) any = i;
        }
        return any >= 0 ? any : mySpare >= 0 ? mySpare : resting;
    }

    private bool Held(string look, int part) {
        foreach(var hold in keptSlotHolds) if(hold is { } h && h.Look == look && h.Part == part) return true;
        return false;
    }

    /// <summary>Each stand-in with what it holds on it - and the spare ones, in their colour, nothing on them.</summary>
    private void DrawStandIns(nint me, string myLook, bool shooting, double now) {
        var top = 0;
        var hasRoot = Root(me, out var meAt, out _, out _);
        for(var i = 0; i < FluidSlots.Kept.Length; i++) {
            if(keptSlotHolds[i] is not { } h) continue;
            top = i + 1;
            keptSlotLook[i] = h.Look;
            if(Wanted(h))
                DrawKept(me, FluidSlots.Kept[i], Spare.Under(lookBlobs, h.Look), h.Part * ShotPerStandIn,
                    Spare.Under(lookStrands, h.Look), h.Part * StrandTubes, now, h.Look);
            else if(hasRoot) WarmKept(me, FluidSlots.Kept[i], meAt, now, h.Look);   // (resting: kept, nothing on it)
        }
        // (while a shot's still going: a stand-in of yours made ahead, nothing on it - so what's kept next shows at once,
        // not after a gap while one's made)
        var spare = false;
        for(var a = 0; a < Math.Max(keptMade, top); a++) if(keptSlotHolds[a] == null) { spare = true; break; }
        if(shooting && !spare) keptMade = Math.Max(keptMade, top + 1);
        // (while any of it's near - or resting: every stand-in made so far kept - a spare one in the colour it had, so none
        // is made again for it (one made where another was just taken away can come out with the other's model); the
        // shot's own too, between shots)
        if(blobsNear.Count + strandsNear.Count > 0 || shooting || top > 0) {
            keptMade = Math.Min(Math.Max(keptMade, top), FluidSlots.Kept.Length);
            if(hasRoot) {
                var mineSpare = !shooting;
                for(var a = 0; a < keptMade; a++) if(keptSlotHolds[a] == null && keptSlotLook[a] == myLook) mineSpare = true;
                for(var a = 0; a < keptMade; a++) {
                    if(keptSlotHolds[a] != null) continue;
                    var look = keptSlotLook[a] ?? myLook;
                    if(!mineSpare) { look = myLook; mineSpare = true; }
                    keptSlotLook[a] = look;
                    WarmKept(me, FluidSlots.Kept[a], meAt, now, look);
                }
                if(now >= cumShotUntil) WarmKept(me, FluidSlots.Shots[0], meAt, now);
            }
        } else keptMade = 0;
        for(var a = keptMade; a < FluidSlots.Kept.Length; a++)
            if(keptSlotHolds[a] == null) { keptSlotSince.Remove(FluidSlots.Kept[a]); keptSlotLook[a] = null; }   // (let go: its colour forgotten)
    }

    /// <summary>Where a stand-in goes for these pieces (their middle) and how big (to take in the furthest, and then some).</summary>
    internal static (Vector3 Spot, float Size) KeptSpread(List<Vector3> where) {
        if(where.Count == 0) return (default, 2f);
        var middle = Vector3.Zero;
        foreach(var w in where) middle += w;
        middle /= where.Count;
        var furthest = 0f;
        foreach(var w in where) furthest = MathF.Max(furthest, Vector3.Distance(w, middle));
        return (middle, 2f + furthest * 2f);
    }

    /// <summary>A kept stand-in made ahead of time: wanted, everything on it folded away out of sight.</summary>
    private void WarmKept(nint me, nint slot, Vector3 spot, double now, string? look = null) {
        var there = KeptStandIn(me, slot, look ?? CumShotLook, spot, 2f, now, out var stand);
        keptSlotSince[slot] = now - 10;   // (used straight from a shot: solid at once - no blink as the live piece hands over)
        if(!there) return;
        FoldBlobs(stand, 0, spot);
        FoldTubes(stand, 0, spot);
    }

    private const float KeptSwingSpeed = 0.8f;   // (m/s: a pulled strand's point, on top of how fast the skin it's on moves)
    private const float KeptSwingTurn = 6f;      // (radians a second: its facing)

    /// <summary>A strand pulled along by its skin: where what it's tied to passes under where it lay, it turns from up to down
    /// all at once, and one stretched between two bodies as it settled is back to its length at once - it swings over there in
    /// a moment instead, its facing too. Come to rest it's just where it was pulled to.</summary>
    private void KeptStrandSwing(KeptStrand s, Quaternion turned, Vector3[] from, Vector3[] points, Vector3[] normals) {
        var now = clock.Elapsed.TotalSeconds;
        if(s.Drawn.Length != s.Count) s.Drawn = new (Vector3, Vector3, Vector3)[s.Count];
        var dt = now - s.DrawnAt;
        if(dt is >= 0 and < 0.25) {   // (not drawn a while: from here on)
            var most = KeptSwingSpeed * (float)dt;
            var round = turned * Quaternion.Inverse(s.DrawnTurn);
            var skin = 0f;
            for(var n = 0; n < s.Count; n++) if(s.P[n].State == 2) skin = MathF.Max(skin, Vector3.Distance(from[n], s.Drawn[n].From));
            for(var n = 0; n < s.Count; n++) {
                if(s.P[n].State == 2) continue;
                var was = s.Drawn[n];
                if(s.P[n].State == 4) was.Off = Vector3.Transform(was.Off, round);   // (hanging off the body: turned with it)
                var step = points[n] - from[n] - was.Off;
                var far = step.Length();
                if(far > most + skin) points[n] = from[n] + was.Off + step * ((most + skin) / far);
                var turn = MathF.Acos(Math.Clamp(Vector3.Dot(was.Up, normals[n]), -1f, 1f));
                var part = KeptSwingTurn * (float)dt;
                if(turn > part && turn < 3f) normals[n] = SafeNormal(was.Up * MathF.Sin(turn - part) + normals[n] * MathF.Sin(part), normals[n]);   // (the other way up: looks the same)
            }
        }
        for(var n = 0; n < s.Count; n++) s.Drawn[n] = (from[n], points[n] - from[n], normals[n]);
        s.DrawnAt = now;
        s.DrawnTurn = turned;
    }

    /// <summary>One kept stand-in: its blobs and its strands - put in the middle of them all, big enough to take them in.</summary>
    private void DrawKept(nint me, nint slot, List<(KeptGroup G, KeptBlob B, nint Body, float Far)> blobs, int blobFirst,
                                 List<(KeptGroup G, KeptStrand S, nint Body, float Far)> strands, int strandFirst, double now, string look) {
        // (the stand-in in the middle of its pieces, big enough to take them all in: the game leaves it out when where it
        // stands, at its size, is off screen - its pieces round the edge of the view flickered as it was)
        using var lent12 = Spare.List(out List<Vector3> where);
        for(var i = blobFirst; i < Math.Min(blobFirst + ShotPerStandIn, blobs.Count); i++)
            where.Add(blobs[i].B.OnSkin && Root(blobs[i].Body, out var bodyAt, out _, out _) ? bodyAt : blobs[i].B.Centre);
        for(var i = strandFirst; i < Math.Min(strandFirst + StrandTubes, strands.Count); i++)
            where.Add(strands[i].Body != 0 && Root(strands[i].Body, out var bodyAt, out _, out _) ? bodyAt : strands[i].S.P[0].At);
        var (spot, size) = KeptSpread(where);
        if(!KeptStandIn(me, slot, look, spot, size, now, out var stand)) return;
        DrawKeptBlobs(stand, spot, blobs, blobFirst);
        DrawKeptStrands(stand, spot, strands, strandFirst);
    }

    /// <summary>A kept stand-in got ready: made visible, faded in to the Solid setting, put at its spot.</summary>
    private bool KeptStandIn(nint me, nint slot, string look, Vector3 spot, float size, double now, out StandInFrame stand) {
        var there = needs.StandInFor(me, slot, look, spot, size, null, out stand);
        if(stand.Actor == 0 || there && !stand.Shown || !keptSlotSince.ContainsKey(slot)) keptSlotSince[slot] = now;   // (fading in from when it's there, and shown)
        if(there) stand.Fade(CumSolid * (float)Math.Clamp((now - keptSlotSince[slot]) / 0.5, 0.02, 1));
        return there;
    }

    private void DrawKeptBlobs(in StandInFrame stand, Vector3 spot, List<(KeptGroup G, KeptBlob B, nint Body, float Far)> near, int first) {
        for(var k = 0; k < ShotPerStandIn; k++) {
            var i = first + k;
            Vector3 centre = spot, stretch = new(0.0001f);
            var turn = Quaternion.Identity;
            if(i < near.Count) {
                var (_, b, body, _) = near[i];
                if(!b.OnSkin) { centre = b.Centre; turn = b.Turn; stretch = b.Stretch; }
                else if(Skin(body) is { } cloud && (cloud.Read == b.Read || KeptRemapBlob(b, cloud, body)) &&
                        needs.SkinSpotNow(body, b.Vertex, b.Around, out var skinAt, out var skinNormal, out var bodyTurn, b.Own))
                    KeptSkinBlobBone(b, body, skinAt, skinNormal, bodyTurn, out centre, out turn, out stretch);
            }
            PutShotBone(stand, k, centre, turn, stretch);
        }
    }

    private void KeptSkinBlobBone(KeptBlob b, nint body, Vector3 skinAt, Vector3 skinNormal, Quaternion bodyTurn, out Vector3 centre, out Quaternion turn, out Vector3 stretch) {
        var flat = b.Size * 0.09f;
        var w = b.Size * 1.35f;
        var halfWide = 0.005f * w;
        var lift = 0.0012f + 0.005f * flat + halfWide * halfWide / (2f * 0.04f);
        Vector3 along;
        float length;
        if(b.BehindVertex >= 0 && needs.SkinSpotNow(body, b.BehindVertex, b.BehindAround, out var behindAt, out var behindNormal, out _, b.BehindOwn) &&
           Vector3.Distance(behindAt, skinAt) is > 0.002f and < 0.06f) {
            var gap = behindAt - skinAt;
            var bend = MathF.Acos(Math.Clamp(Vector3.Dot(skinNormal, behindNormal), -1f, 1f));
            var middleNormal = SafeNormal(skinNormal + behindNormal, skinNormal);
            along = gap - middleNormal * Vector3.Dot(gap, middleNormal);
            length = (gap.Length() / 2f + 0.003f * b.Size) / 0.005f;
            skinAt += gap / 2f + middleNormal * (gap.Length() * bend / 8f);
            skinNormal = middleNormal;
        } else {
            along = Vector3.Transform(b.Lay, bodyTurn);
            length = b.Size * 1.3f * b.Streak;
            var halfLong = 0.005f * length;
            lift += halfLong * halfLong / (2f * 0.06f);
        }
        skinAt += skinNormal * lift;
        along = SafeNormal(along - skinNormal * Vector3.Dot(along, skinNormal), Vector3.Cross(skinNormal, Vector3.UnitX));
        var across = Vector3.Cross(skinNormal, along);
        turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, skinNormal.X, skinNormal.Y, skinNormal.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
        stretch = new Vector3(w, flat, length);
        centre = skinAt;
    }


    private void DrawKeptStrands(in StandInFrame stand, Vector3 spot, List<(KeptGroup G, KeptStrand S, nint Body, float Far)> near, int first) {
        using var lentPoints = Spare.Array(StrandPoints, out Vector3[] points);
        using var lentNormals = Spare.Array(StrandPoints, out Vector3[] normals);
        using var lentFrom = Spare.Array(StrandPoints, out Vector3[] from0);
        for(var tube = 0; tube < StrandTubes; tube++) {
            var i = first + tube;
            KeptStrand? s = null;
            nint body = 0;
            var rootTurn = Quaternion.Identity;
            var size = 1f;
            var ok = false;
            if(i < near.Count) {
                (_, s, body, _) = near[i];
                ok = s.Points == 0 || (Skin(body) is { } cloud && (cloud.Read == s.Read || KeptRemapStrand(s, cloud, body)));
                if(ok && body != 0) {
                    if(Root(body, out _, out var turnNow, out var scaleNow)) { rootTurn = turnNow; size = MathF.Max(scaleNow.Y, 0.01f); }
                    else ok = false;
                }
            }
            // (where each point is now: on the skin, lying, hanging off one on the skin)
            for(var n = 0; ok && n < s!.Count; n++) {
                var p = s.P[n];
                normals[n] = p.Normal;
                if(p.State == 2) {
                    if(!needs.SkinSpotNow(body, p.Vertex, p.Around, out var skinAt, out var skinNormal, out _, p.Own)) { ok = false; break; }
                    normals[n] = skinNormal;
                    points[n] = skinAt + skinNormal * (StrandModelRadius * p.Width * 0.36f + 0.001f);
                } else if(p.State != 4) points[n] = p.At;
            }
            for(var n = 0; ok && n < s!.Count; n++) {
                var p = s.P[n];
                if(p.State != 4) continue;
                points[n] = points[p.From] + Vector3.Transform(p.At * size, rootTurn);
                normals[n] = Vector3.UnitY;
            }
            // (a strand's never longer than it is: what isn't on the skin is pulled along after the skin it's tied to - a
            // body walked off from where part of it lay on the floor drags it along, not out into a rope metres long)
            if(ok && body != 0) {
                points.CopyTo(from0, 0);
                var most = MathF.Max(s!.Spacing, 0.01f) * 1.05f;
                for(var pass = 0; pass < 2; pass++)
                    for(var n0 = 0; n0 < s.Count; n0++) {
                        var n = pass == 0 ? n0 : s.Count - 1 - n0;
                        var tied = pass == 0 ? n - 1 : n + 1;
                        if(tied < 0 || tied >= s.Count || s.P[n].State == 2) continue;
                        var gap = points[n] - points[tied];
                        var far = gap.Length();
                        if(far <= most) continue;
                        // (sagging as far as it's pulled past its length: sagging the whole way at once put it a few
                        // centimetres off where it lay the moment it was first pulled - a body moving to and fro across that
                        // length (a DPS) made it jump back and forth. Pulled far, it hangs straight down off what it's tied to,
                        // not out into the air toward where it lay)
                        var sag = (far - most) / most * 0.6f;
                        points[n] = points[tied] + SafeNormal(gap / far + new Vector3(0, -sag, 0), -Vector3.UnitY) * most;
                        // (never under where it lay: the floor - what it's tied to lower than that: eased past it)
                        if(s.P[n].State == 3) points[n].Y = MathF.Max(points[n].Y, s.P[n].At.Y - 2f * MathF.Max(0f, s.P[n].At.Y - points[tied].Y));
                        normals[n] = Vector3.UnitY;
                    }
                KeptStrandSwing(s, rootTurn, from0, points, normals);
            }
            for(var k = 0; k < StrandPoints; k++) {
                var bone = tube * 5 + k;
                if(!ok) { PutTubeBone(stand, StrandBoneBase + bone, StrandModelSpacing, spot, Quaternion.Identity, 0.0001f, k); continue; }
                var last = s!.Count - 1;
                var n = Math.Min(k, last);
                var from = points[Math.Max(n - 1, 0)];
                var to = points[Math.Min(n + 1, last)];
                var along = SafeNormal(to - from, Vector3.UnitZ);
                var up = normals[n] - along * Vector3.Dot(normals[n], along);
                if(up.LengthSquared() < 1e-6f) up = Vector3.Cross(along, Vector3.UnitX);
                up = Vector3.Normalize(up);
                var across = Vector3.Cross(up, along);
                var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
                var grow = k <= last ? MathF.Max(s.P[n].Width, 0.0001f) : 0.0001f;
                PutTubeBone(stand, StrandBoneBase + bone, StrandModelSpacing, points[n], turn, grow, k);
            }
        }
    }
}
