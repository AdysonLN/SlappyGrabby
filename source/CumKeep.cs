using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The cum that stays (Cum settings: Stays): once a blob or a strand has settled - on the floor, or on someone's skin - it's
// taken out of the climax's few pieces and kept as a few numbers: where it lies on the floor, or whose skin point it's on.
// Kept in groups - one for each body it's on, one for each few metres of floor - and only the groups near the camera get a
// stand-in to be drawn with (faded in); further off, the stand-in's let go and the numbers wait. Gone at a zone change,
// with Clean up, or (the copy's) when the test copy's taken away. On your screen only.
public sealed partial class Plugin {
    private static readonly nint[] KeptSlots = { 20, 21, 22, 23, 24, 25 };   // (each: 34 blobs and 6 strands - the one cum model)
    private const float KeptShowWithin = 25f, KeptHideBeyond = 35f, KeptFloorCell = 4f;
    private const int KeptBlobsMost = 600, KeptStrandsMost = 120;
    // (each one's own: past these, their oldest let go - however much they come, it never piles up past it)
    // (someone's not in a DPS with you: seen only if you were this close as they came; gone after five minutes - or at
    // once, your character this far from it; each time they come again, what's left of theirs shrinks to a tenth)
    private const float ForeignSeen = 15f, ForeignGone = 25f;
    private const double ForeignLasts = 300, ForeignLeast = 10;
    private readonly HashSet<nint> foreignShooters = new();   // (the bone update's: who's coming that isn't with you)
    private const uint KeptCloneOwner = uint.MaxValue;

    private sealed class KeptBlob {
        public nint Shooter;                     // (whose it is)
        public double ExpireAt = double.MaxValue;   // (someone's not in your DPS group: gone then - 5 minutes)
        public Vector3 Where;                    // (where it was kept - walk away from it: gone)
        public string? Look;                     // (whose look - their colour; none: yours)
        public bool OnSkin;
        public Vector3 Centre, Stretch;          // (on the floor: as it lies - for good)
        public Quaternion Turn = Quaternion.Identity;
        public int Vertex = -1, Points;          // (on skin: which point - and how many the skin had, read then)
        public int[] Around = Array.Empty<int>();
        public Vector3 Lay;
        public float Size, Streak;
        public bool Shown;
        public int BehindVertex = -1;            // (a strand's piece: the one behind it on the same skin - a line to it)
        public int[] BehindAround = Array.Empty<int>();
    }

    private sealed class KeptPoint {
        public int State;                        // (2 on skin, 3 lying still - the floor, 4 hanging off the point From)
        public Vector3 At, Normal = Vector3.UnitY;   // (lying: world; hanging: off From, in the body's own turn and size)
        public float Width;
        public int Vertex = -1, From = -1;
        public int[] Around = Array.Empty<int>();
    }

    private sealed class KeptStrand {
        public nint Shooter;
        public double ExpireAt = double.MaxValue;
        public Vector3 Where;
        public string? Look;                     // (whose look - their colour; none: yours)
        public int Count, Points;
        public bool Shown;
        public float Spacing = 0.04f;
        public KeptPoint[] P = Array.Empty<KeptPoint>();
    }

    private sealed class KeptGroup {
        public uint Owner;                       // (0: the floor)
        public Vector3 Anchor;
        public readonly List<KeptBlob> Blobs = new();
        public readonly List<KeptStrand> Strands = new();
        public double Born;
    }

    private readonly Dictionary<string, KeptGroup> keptGroups = new();
    private readonly List<(string Group, object Item)> keptOrder = new();   // (oldest first - the oldest let go past the most)
    private uint keptTerritory;
    private volatile bool keptClearAsked;
    private volatile uint[] keptOwnersWanted = Array.Empty<uint>();          // (bone update → UI: whose bodies to look up)
    private volatile Dictionary<uint, nint> keptOwnerAt = new();             // (UI → bone update: where they are)
    private readonly Dictionary<nint, double> keptSlotSince = new();
    private int keptMade;   // (how many of each kept stand-in are made - kept while any of it's near)

    internal volatile int KeptCount;   // (for the settings: how many kept - counted by the bone update)
    internal void CleanUpCum() => keptClearAsked = true;
    internal void CleanSelfCum() => keptCleanSelfAsked = true;
    private volatile bool keptOnMe;   // (some of it kept on your own body)
    private volatile bool keptCleanSelfAsked;
    private volatile nint keptCleanActorAsked;   // (an actor of yours wiped clean - the heart's Clean up while it's controlled)

    private static bool KeptSlot(nint leashed) => leashed >= 20 && leashed <= 37;   // (the kept cum's - and the flood's, CumFlood.cs)

    /// <summary>The owner a body's kept by: the test copy one of its own, anyone else their game id.</summary>
    private unsafe uint KeptOwnerOf(nint actor) {
        if(actor == 0) return 0;
        if(actor == testClone) return KeptCloneOwner;
        var id = ((GameObjectStruct*)actor)->EntityId;
        // (a posed actor - GPose's, another plugin's: no game id of its own (all of them the same one) - by its place among
        // the objects)
        return id is 0 or 0xE0000000 ? KeptNoIdOwner | ((GameObjectStruct*)actor)->ObjectIndex : id;
    }

    private const uint KeptNoIdOwner = 0xF1000000;

    private KeptGroup KeptGroupFor(string key, uint owner, Vector3 anchor) {
        if(!keptGroups.TryGetValue(key, out var g)) keptGroups[key] = g = new KeptGroup { Owner = owner, Anchor = anchor, Born = clock.Elapsed.TotalSeconds };
        return g;
    }

    private static string FloorKey(Vector3 at) => $"f{(int)MathF.Floor(at.X / KeptFloorCell)},{(int)MathF.Floor(at.Z / KeptFloorCell)}";

    private void KeptAdded(string key, object item) {
        // (whose: theirs not in your group - lasts five minutes)
        var now = clock.Elapsed.TotalSeconds;
        if(item is KeptBlob kb) { if(foreignShooters.Contains(kb.Shooter)) kb.ExpireAt = now + ForeignLasts; }
        else if(item is KeptStrand ks) { if(foreignShooters.Contains(ks.Shooter)) ks.ExpireAt = now + ForeignLasts; }
        keptOrder.Add((key, item));
        // (no most of anyone's own: one for all of it - past that, the oldest let go, whoever's it is)
        var blobs = 0; var strands = 0;
        foreach(var (_, it) in keptOrder) if(it is KeptBlob) blobs++; else strands++;
        while((blobs > KeptBlobsMost || strands > KeptStrandsMost) && keptOrder.Count > 0) {
            var i = keptOrder.FindIndex(e => blobs > KeptBlobsMost ? e.Item is KeptBlob : e.Item is KeptStrand);
            if(i < 0) break;
            var (g, it) = keptOrder[i];
            keptOrder.RemoveAt(i);
            if(keptGroups.TryGetValue(g, out var group)) {
                if(it is KeptBlob b) { group.Blobs.Remove(b); blobs--; } else if(it is KeptStrand s) { group.Strands.Remove(s); strands--; }
                if(group.Blobs.Count == 0 && group.Strands.Count == 0) keptGroups.Remove(g);
            }
        }
    }

    private void RemoveKeptAt(int i) {
        var (g, it) = keptOrder[i];
        keptOrder.RemoveAt(i);
        if(!keptGroups.TryGetValue(g, out var group)) return;
        if(it is KeptBlob b) group.Blobs.Remove(b); else if(it is KeptStrand s) group.Strands.Remove(s);
        if(group.Blobs.Count == 0 && group.Strands.Count == 0) keptGroups.Remove(g);
    }

    /// <summary>(The bone update) the kept cum of someone not with you: gone when its time's up - or your character's walked
    /// away from it.</summary>
    private void ExpireKept(nint me, double now) {
        if(!Root(me, out var meAt, out _, out _)) return;
        for(var i = keptOrder.Count - 1; i >= 0; i--) {
            var it = keptOrder[i].Item;
            var (until, where) = it is KeptBlob b ? (b.ExpireAt, b.Where) : it is KeptStrand s ? (s.ExpireAt, s.Where) : (double.MaxValue, default);
            if(until == double.MaxValue) continue;
            if(now >= until || Vector3.Distance(meAt, where) > ForeignGone) RemoveKeptAt(i);
        }
    }

    /// <summary>Someone not with you came again: what's left of theirs shrinks to a tenth (ten seconds at least).</summary>
    private void ShrinkForeign(nint shooter, double now) {
        foreach(var (_, it) in keptOrder) {
            if(it is KeptBlob b && b.Shooter == shooter && b.ExpireAt != double.MaxValue) b.ExpireAt = now + Math.Max(ForeignLeast, (b.ExpireAt - now) * 0.1);
            else if(it is KeptStrand s && s.Shooter == shooter && s.ExpireAt != double.MaxValue) s.ExpireAt = now + Math.Max(ForeignLeast, (s.ExpireAt - now) * 0.1);
        }
    }

    /// <summary>A blob settled on the floor: kept as it lies (a strand's piece: a flat line to the one behind it).</summary>
    private void KeepFloorBlob(ShotPiece p, ShotPiece? behind) {
        var flat = p.Size * 0.1f;
        var gap = behind != null ? behind.At - p.At : Vector3.Zero;
        gap.Y = 0;
        var b = new KeptBlob { Look = CumLookOf(p.From), Shooter = ShooterOf(p.From), Where = p.At };
        if(behind != null && p.Strand >= 0 && behind.Strand == p.Strand && gap.Length() is > 0.002f and < 0.35f) {
            var half = gap.Length() / 2f;
            var w = p.Size * 1.25f;
            b.Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(gap.X, gap.Z));
            b.Stretch = new Vector3(w, flat, (half + 0.004f * w) / 0.005f);
            b.Centre = p.At + gap / 2f;
        } else {
            var w = p.Size * (p.Strand >= 0 ? 1.4f : 2.5f);
            b.Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(p.Lay.X, p.Lay.Z));
            b.Stretch = new Vector3(w, flat, w * p.Streak);
            b.Centre = p.At;
        }
        var key = FloorKey(b.Centre);
        KeptGroupFor(key, 0, b.Centre).Blobs.Add(b);
        KeptAdded(key, b);
    }

    /// <summary>A blob settled on someone's skin: kept by whose it is and which skin point.</summary>
    private bool KeepSkinBlob(ShotPiece p, ShotPiece? behind) {
        var owner = KeptOwnerOf(p.OnActor);
        if(owner == 0 || !skins.TryGetValue(p.OnActor, out var cloud) || !cloud.Done) return false;
        var b = new KeptBlob {
            Look = CumLookOf(p.From), Shooter = ShooterOf(p.From), Where = p.At,
            OnSkin = true, Vertex = p.OnVertex, Around = p.OnAround, Lay = p.OnLay, Size = p.Size, Streak = p.Streak, Points = cloud.Vertices.Count,
        };
        if(behind != null && p.Strand >= 0 && behind.Strand == p.Strand && behind.OnActor == p.OnActor && behind.OnVertex >= 0 &&
           (behind.Stage is 4 or 5 || behind is { Stage: 6, WasStage: 4 })) {
            b.BehindVertex = behind.OnVertex;
            b.BehindAround = behind.OnAround;
        }
        var key = $"b{owner}";
        KeptGroupFor(key, owner, p.At).Blobs.Add(b);
        KeptAdded(key, b);
        return true;
    }

    /// <summary>A strand settled: kept point by point - on skin by the skin point, lying on the floor where it is, hanging
    /// off the nearest point that's on skin.</summary>
    private unsafe void KeepStrand(CumStrand s) {
        var last = -1;
        for(var i = 0; i < s.Count; i++) if(s.P[i].State != 0) last = i;
        if(last < 1) return;
        nint body = 0;
        for(var i = 0; i <= last; i++) if(s.P[i].State == 2 && s.P[i].Actor != 0) { body = s.P[i].Actor; break; }
        var owner = body != 0 ? KeptOwnerOf(body) : 0;
        SkinCloud? cloud = null;
        if(body != 0 && (!skins.TryGetValue(body, out cloud) || !cloud.Done)) { body = 0; owner = 0; }
        var hasRoot = false;
        var rootTurn = Quaternion.Identity;
        var size = 1f;
        if(body != 0 && Root(body, out _, out var turnNow, out var scaleNow)) { hasRoot = true; rootTurn = turnNow; size = MathF.Max(scaleNow.Y, 0.01f); }
        var k = new KeptStrand { Look = CumLookOf(s.From), Shooter = ShooterOf(s.From), Where = s.P[0].At, Spacing = s.Spacing, Count = last + 1, P = new KeptPoint[last + 1], Points = cloud?.Vertices.Count ?? 0 };
        for(var i = 0; i <= last; i++) {
            var p = s.P[i];
            var kp = new KeptPoint { Width = p.Width, Normal = p.Normal, At = p.At, State = 3 };
            if(p.State == 2 && p.Actor == body && body != 0) {
                kp.State = 2; kp.Vertex = p.Vertex; kp.Around = p.Around;
            } else if(p.State == 1 && hasRoot) {
                // (hanging: off the nearest point that's on this skin)
                var from = -1;
                for(var d = 1; d <= last && from < 0; d++) {
                    if(i - d >= 0 && s.P[i - d].State == 2 && s.P[i - d].Actor == body) from = i - d;
                    else if(i + d <= last && s.P[i + d].State == 2 && s.P[i + d].Actor == body) from = i + d;
                }
                if(from >= 0) {
                    kp.State = 4; kp.From = from;
                    kp.At = Vector3.Transform(p.At - s.P[from].At, Quaternion.Inverse(rootTurn)) / size;
                }
            }
            k.P[i] = kp;
        }
        var key = owner != 0 ? $"b{owner}" : FloorKey(s.P[0].At);
        KeptGroupFor(key, owner, s.P[0].At).Strands.Add(k);
        KeptAdded(key, k);
    }

    /// <summary>(UI, every frame) whose bodies the kept cum's on: looked up, their skin read - the bone update reads where they are.</summary>
    private void UpdateKeptOwners() {
        var wanted = keptOwnersWanted;
        if(wanted.Length == 0) { if(keptOwnerAt.Count > 0) keptOwnerAt = new(); return; }
        var found = new Dictionary<uint, nint>();
        foreach(var id in wanted) if(id == KeptCloneOwner && testClone != 0) found[id] = testClone;
        foreach(var obj in Objects) {
            if(obj.EntityId == 0 || obj.EntityId == 0xE0000000) {
                // (no game id: looked for by its place among the objects)
                var byPlace = KeptNoIdOwner | obj.ObjectIndex;
                if(obj.Address != testClone && Array.IndexOf(wanted, byPlace) >= 0 && !found.ContainsKey(byPlace)) found[byPlace] = obj.Address;
                continue;
            }
            if(Array.IndexOf(wanted, obj.EntityId) >= 0 && !found.ContainsKey(obj.EntityId)) found[obj.EntityId] = obj.Address;
        }
        foreach(var address in found.Values) RequestSkin(address);
        keptOwnerAt = found;
    }

    /// <summary>(The bone update, after the climax) the kept cum drawn: the groups near the camera each given stand-ins.</summary>
    private bool cumWasOn = true;
    /// <summary>Cum shown at all (DPS > Cum, on unless turned off) - yours, the settings' own.</summary>
    private bool CumOn => mainConfig.CumOn;

    private unsafe void ApplyKeptCum() {
        var territory = Client.TerritoryType;
        // (cum turned off: all of it gone at once - what's flying too)
        if(cumWasOn && !CumOn) keptClearAsked = true;
        cumWasOn = CumOn;
        if(keptClearAsked || territory != keptTerritory || !config.Enabled) {
            keptClearAsked = false;
            ClearCumEyes();
            ClearHoleUse();
            // (everything of it, not just what's kept: what's still flying or settling, the strands, the drips, the
            // puddles, a flood, the rope, a stringy drip)
            foreach(var p in shotPieces) { p.Stage = 0; p.Strand = -1; p.Next = -1; p.OnActor = 0; p.OnVertex = -1; p.OnAround = Array.Empty<int>(); }
            foreach(var s in cumStrands) s.On = false;
            shotsDue.Clear();
            strandLast.Clear();
            dripPools.Clear();
            floodPools.Clear();
            if(floodHole >= 0) EndFlood();
            if(DripTestBusy) DripTestStop();
            if(StringDripOn) StringDripStop();
            pullHole = -1;
            if(territory != keptTerritory || !config.Enabled || keptGroups.Count > 0) { keptGroups.Clear(); keptOrder.Clear(); }
            keptTerritory = territory;
            foreach(var p in shotPieces) if(p.Stage == 6) p.Stage = 0;
        }
        if(SelfActor() is not { } self || !CameraPosition(out var camera)) return;
        var now = clock.Elapsed.TotalSeconds;
        ExpireKept(self.Address, now);
        UpdateSweeping(now);   // (the /sweep emote: the floor round whoever does it - SweepCum.cs)
        { var n = 0; foreach(var g in keptGroups.Values) n += g.Blobs.Count + g.Strands.Count; KeptCount = n; }
        // (someone cleaned themselves: off them here too)
        while(cleanAsked.TryDequeue(out var cleaned)) {
            if(cleaned.Owner == 0) continue;
            var theirs = $"b{KeptOwnerOf(cleaned.Owner)}";
            if(keptGroups.Remove(theirs)) keptOrder.RemoveAll(e => e.Group == theirs);
            foreach(var p in shotPieces) if(p.OnActor == cleaned.Owner && p.Stage is 4 or 5 or 6) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; p.Next = -1; }
            ClearCumEyes(cleaned.Owner);
        }
        keptOnMe = keptGroups.ContainsKey($"b{KeptOwnerOf(self.Address)}");
        // (wiped clean: everything on your own body - kept, and still settling - gone)
        if(keptCleanSelfAsked) {
            keptCleanSelfAsked = false;
            var mine = $"b{KeptOwnerOf(self.Address)}";
            ClearCumEyes(self.Address);
            ClearHoleUse();
            if(keptGroups.Remove(mine)) keptOrder.RemoveAll(e => e.Group == mine);
            foreach(var p in shotPieces) if(p.OnActor == self.Address && p.Stage is 4 or 5 or 6) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; p.Next = -1; }
            foreach(var s in cumStrands) if(s.On && Array.Exists(s.P, x => x.State == 2 && x.Actor == self.Address)) s.On = false;
        }
        if(keptCleanActorAsked is var whom and not 0) {
            keptCleanActorAsked = 0;
            if(ObjectAlive(whom)) {
                var theirs = $"b{KeptOwnerOf(whom)}";
                ClearCumEyes(whom);
                if(keptGroups.Remove(theirs)) keptOrder.RemoveAll(e => e.Group == theirs);
                foreach(var p in shotPieces) if(p.OnActor == whom && p.Stage is 4 or 5 or 6) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; p.Next = -1; }
                foreach(var s in cumStrands) if(s.On && Array.Exists(s.P, x => x.State == 2 && x.Actor == whom)) s.On = false;
            }
        }
        if(keptGroups.Count == 0) {
            if(keptOwnersWanted.Length > 0) keptOwnersWanted = Array.Empty<uint>();
            keptMade = 0;
            if(CumStays && now < cumShotUntil && Root(self.Address, out var meAt0, out _, out _)) {
                keptMade = 1;
                WarmKept(self.Address, KeptSlots[0], meAt0, now);
            }
            return;
        }
        // (the test copy gone: what was on it goes with it)
        if(testClone == 0 && keptGroups.Remove($"b{KeptCloneOwner}")) keptOrder.RemoveAll(e => e.Group == $"b{KeptCloneOwner}");
        // whose bodies: asked of the UI; where they are: as it found them
        var owners = new List<uint>();
        foreach(var g in keptGroups.Values) if(g.Owner != 0) owners.Add(g.Owner);
        if(owners.Count != keptOwnersWanted.Length || !owners.All(keptOwnersWanted.Contains)) keptOwnersWanted = owners.ToArray();
        var at = keptOwnerAt;
        // every kept piece near the camera - the nearest first - packed onto as few stand-ins as can hold them (16 blobs to
        // one, 3 strands): only the ones needed are made, so nothing else is starved of the game's few object slots
        var blobsNear = new List<(KeptGroup G, KeptBlob B, nint Body, float Far)>();
        var strandsNear = new List<(KeptGroup G, KeptStrand S, nint Body, float Far)>();
        var bodiesNow = new List<nint>();
        foreach(var g in keptGroups.Values) {
            nint body = 0;
            var bodyAt = g.Anchor;
            if(g.Owner != 0) {
                if(!at.TryGetValue(g.Owner, out body) || body == 0 || !Root(body, out bodyAt, out _, out _)) continue;   // (not around now: waits)
                bodiesNow.Add(body);
            }
            foreach(var b in g.Blobs) {
                var far = Vector3.Distance(camera, b.OnSkin ? bodyAt : b.Centre);
                if(far < KeptShowWithin || (far < KeptHideBeyond && b.Shown)) { b.Shown = true; blobsNear.Add((g, b, body, far)); } else b.Shown = false;
            }
            foreach(var k in g.Strands) {
                var far = Vector3.Distance(camera, k.Points != 0 ? bodyAt : k.P[0].At);
                if(far < KeptShowWithin || (far < KeptHideBeyond && k.Shown)) { k.Shown = true; strandsNear.Add((g, k, body, far)); } else k.Shown = false;
            }
        }
        // (the bodies' skin as drawn this frame - Customize+ and all)
        if(bodiesNow.Count > 0) {
            foreach(var body in bodiesNow)
                if(skins.TryGetValue(body, out var cloud) && cloud.FrameStamp.Length > 0) Array.Fill(cloud.FrameStamp, -1);
            var followedNow = new List<nint>(deltaActors);
            foreach(var body in bodiesNow) { RecordPre(body); if(!followedNow.Contains(body)) followedNow.Add(body); }
            deltaActors = followedNow.ToArray();
        }
        // (the nearest as many as can be shown - then put back in their groups' order, so each stand-in holds pieces lying
        // together, and the same ones frame to frame: sorted by distance alone they swapped stand-ins as the camera moved)
        blobsNear.Sort((a, b) => a.Far.CompareTo(b.Far));
        strandsNear.Sort((a, b) => a.Far.CompareTo(b.Far));
        if(blobsNear.Count > KeptSlots.Length * ShotPerStandIn) blobsNear.RemoveRange(KeptSlots.Length * ShotPerStandIn, blobsNear.Count - KeptSlots.Length * ShotPerStandIn);
        if(strandsNear.Count > KeptSlots.Length * StrandTubes) strandsNear.RemoveRange(KeptSlots.Length * StrandTubes, strandsNear.Count - KeptSlots.Length * StrandTubes);
        blobsNear.Sort((a, b) => a.G.Born != b.G.Born ? a.G.Born.CompareTo(b.G.Born) : a.G.Blobs.IndexOf(a.B).CompareTo(b.G.Blobs.IndexOf(b.B)));
        strandsNear.Sort((a, b) => a.G.Born != b.G.Born ? a.G.Born.CompareTo(b.G.Born) : a.G.Strands.IndexOf(a.S).CompareTo(b.G.Strands.IndexOf(b.S)));
        // (each look - whose colour - on stand-ins of its own: yours first)
        var myLook = CumShotLook;
        var looks = blobsNear.Select(x => x.B.Look ?? myLook).Concat(strandsNear.Select(x => x.S.Look ?? myLook)).Distinct()
            .OrderBy(l => l == myLook ? string.Empty : l, StringComparer.Ordinal).ToList();
        var actors = 0;
        foreach(var look in looks) {
            var bl = blobsNear.Where(x => (x.B.Look ?? myLook) == look).ToList();
            var st = strandsNear.Where(x => (x.S.Look ?? myLook) == look).ToList();
            var n = Math.Max((bl.Count + ShotPerStandIn - 1) / ShotPerStandIn, (st.Count + StrandTubes - 1) / StrandTubes);
            for(var a = 0; a < n && actors < KeptSlots.Length; a++) DrawKept(self.Address, KeptSlots[actors++], bl, a * ShotPerStandIn, st, a * StrandTubes, now, look);
        }
        // (while a shot's still going: the next stand-in of each made ahead, nothing on it - so what's kept next shows at
        // once, not after a gap while one's made)
        var shooting = CumStays && now < cumShotUntil;
        if(shooting) keptMade = Math.Max(keptMade, actors + 1);
        // (while any of it's near: every stand-in made so far kept, nothing on the spare ones - the shot's own too, between
        // shots - so none is taken away and made again: one made where another was just taken away can come out with
        // the other's model)
        if(blobsNear.Count + strandsNear.Count > 0 || shooting) {
            keptMade = Math.Min(Math.Max(keptMade, actors), KeptSlots.Length);
            if(Root(self.Address, out var meAt, out _, out _)) {
                for(var a = actors; a < keptMade; a++) WarmKept(self.Address, KeptSlots[a], meAt, now);
                if(now >= cumShotUntil) WarmKept(self.Address, CumShotSlots[0], meAt, now);
            }
        } else keptMade = 0;
        for(var a = Math.Max(actors, keptMade); a < KeptSlots.Length; a++) keptSlotSince.Remove(KeptSlots[a]);
    }

    /// <summary>Where a stand-in goes for these pieces (their middle) and how big (to take in the furthest, and then some).</summary>
    private static (Vector3 Spot, float Size) KeptSpread(List<Vector3> where) {
        if(where.Count == 0) return (default, 2f);
        var middle = Vector3.Zero;
        foreach(var w in where) middle += w;
        middle /= where.Count;
        var furthest = 0f;
        foreach(var w in where) furthest = MathF.Max(furthest, Vector3.Distance(w, middle));
        return (middle, 2f + furthest * 2f);
    }

    /// <summary>A kept stand-in made ahead of time: wanted, everything on it folded away out of sight.</summary>
    private unsafe void WarmKept(nint me, nint slot, Vector3 spot, double now) {
        var pose = KeptStandIn(me, slot, CumShotLook, spot, now, out var standAt, out var toModel, out var standScale);
        keptSlotSince[slot] = now - 10;   // (used straight from a shot: solid at once - no blink as the live piece hands over)
        if(pose == null) return;
        FoldBlobs(pose, 0, standAt, toModel, standScale, spot);
        FoldTubes(pose, 0, standAt, toModel, standScale, spot);
    }

    /// <summary>The stand-in's blobs from <paramref name="from"/> on folded away - nothing, out of sight.</summary>
    private static unsafe void FoldBlobs(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, int from, Vector3 standAt, Quaternion toModel, float standScale, Vector3 spot) {
        for(var k = from; k < ShotPerStandIn; k++) PutShotBone(pose, k, standAt, toModel, standScale, spot, Quaternion.Identity, new Vector3(0.0001f));
    }

    /// <summary>The stand-in's strands from tube <paramref name="from"/> on folded away.</summary>
    private static unsafe void FoldTubes(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, int from, Vector3 standAt, Quaternion toModel, float standScale, Vector3 spot) {
        for(var t = from; t < StrandTubes; t++)
            for(var k = 0; k < StrandPoints; k++) PutStrandBone(pose, t * 5 + k, standAt, toModel, standScale, spot, Quaternion.Identity, 0.0001f, k);
    }

    /// <summary>One kept stand-in: its blobs and its strands - put in the middle of them all, big enough to take them in.</summary>
    private unsafe void DrawKept(nint me, nint slot, List<(KeptGroup G, KeptBlob B, nint Body, float Far)> blobs, int blobFirst,
                                 List<(KeptGroup G, KeptStrand S, nint Body, float Far)> strands, int strandFirst, double now, string look) {
        // (the stand-in in the middle of its pieces, big enough to take them all in: the game leaves it out when where it
        // stands, at its size, is off screen - its pieces round the edge of the view flickered as it was)
        var where = new List<Vector3>();
        for(var i = blobFirst; i < Math.Min(blobFirst + ShotPerStandIn, blobs.Count); i++)
            where.Add(blobs[i].B.OnSkin && Root(blobs[i].Body, out var bodyAt, out _, out _) ? bodyAt : blobs[i].B.Centre);
        for(var i = strandFirst; i < Math.Min(strandFirst + StrandTubes, strands.Count); i++)
            where.Add(strands[i].Body != 0 && Root(strands[i].Body, out var bodyAt, out _, out _) ? bodyAt : strands[i].S.P[0].At);
        var (spot, size) = KeptSpread(where);
        var pose = KeptStandIn(me, slot, look, spot, now, out var standAt, out var toModel, out var standScale, size);
        if(pose == null) return;
        DrawKeptBlobs(pose, standAt, toModel, standScale, spot, blobs, blobFirst);
        DrawKeptStrands(pose, standAt, toModel, standScale, spot, strands, strandFirst);
    }

    /// <summary>A kept stand-in got ready: made visible, faded in to the Solid setting, put at its spot.</summary>
    private unsafe FFXIVClientStructs.Havok.Animation.Rig.hkaPose* KeptStandIn(nint me, nint slot, string look, Vector3 spot, double now, out Vector3 standAt, out Quaternion toModel, out float standScale, float size = 2f) {
        standAt = default; toModel = Quaternion.Identity; standScale = 1f;
        WantLeashActor(me, slot, look);
        var actor = LeashActorOf(me, slot);
        if(actor == 0) { keptSlotSince[slot] = now; return null; }   // (fading in from when it's there)
        if(!keptSlotSince.ContainsKey(slot)) keptSlotSince[slot] = now;
        var pose = MinionPose(actor, out var skeleton);
        if(pose == null || skeleton == null) return null;
        var ready = StandInChecked(me, slot);
        if(!ready) keptSlotSince[slot] = now;   // (fading in from when it's shown)
        if(((GameObjectStruct*)actor)->DrawObject is var shown && shown != null) {
            if(shown->IsVisible != ready) shown->IsVisible = ready;
            var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)shown;
            var fade = CumSolidOf(look) * (float)Math.Clamp((now - keptSlotSince[slot]) / 0.5, 0.02, 1);
            if(MathF.Abs(model->GetTransparency() - fade) > 0.005f) model->SetTransparency(fade);
        }
        PlaceStandIn(actor, skeleton, spot, size);
        var root = skeleton->Transform;
        standAt = (Vector3)root.Position;
        toModel = Quaternion.Inverse(root.Rotation);
        standScale = MathF.Max(root.Scale.Y, 0.01f);
        return pose;
    }

    private unsafe void DrawKeptBlobs(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Vector3 standAt, Quaternion toModel, float standScale, Vector3 spot,
                                      List<(KeptGroup G, KeptBlob B, nint Body, float Far)> near, int first) {
        for(var k = 0; k < ShotPerStandIn; k++) {
            var i = first + k;
            Vector3 centre = spot, stretch = new(0.0001f);
            var turn = Quaternion.Identity;
            if(i < near.Count) {
                var (_, b, body, _) = near[i];
                if(!b.OnSkin) { centre = b.Centre; turn = b.Turn; stretch = b.Stretch; }
                else if(skins.TryGetValue(body, out var cloud) && cloud.Done && cloud.Vertices.Count == b.Points &&
                        SkinSpotNow(body, b.Vertex, b.Around, out var skinAt, out var skinNormal, out var bodyTurn))
                    KeptSkinBlobBone(b, body, skinAt, skinNormal, bodyTurn, out centre, out turn, out stretch);
            }
            PutShotBone(pose, k, standAt, toModel, standScale, centre, turn, stretch);
        }
    }

    private void KeptSkinBlobBone(KeptBlob b, nint body, Vector3 skinAt, Vector3 skinNormal, Quaternion bodyTurn, out Vector3 centre, out Quaternion turn, out Vector3 stretch) {
        var flat = b.Size * 0.09f;
        var w = b.Size * 1.35f;
        var halfWide = 0.005f * w;
        var lift = 0.0012f + 0.005f * flat + halfWide * halfWide / (2f * 0.04f);
        Vector3 along;
        float length;
        if(b.BehindVertex >= 0 && SkinSpotNow(body, b.BehindVertex, b.BehindAround, out var behindAt, out var behindNormal, out _) &&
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


    private unsafe void DrawKeptStrands(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Vector3 standAt, Quaternion toModel, float standScale, Vector3 spot,
                                        List<(KeptGroup G, KeptStrand S, nint Body, float Far)> near, int first) {
        var points = new Vector3[StrandPoints];
        var normals = new Vector3[StrandPoints];
        for(var tube = 0; tube < StrandTubes; tube++) {
            var i = first + tube;
            KeptStrand? s = null;
            nint body = 0;
            var rootTurn = Quaternion.Identity;
            var size = 1f;
            var ok = false;
            if(i < near.Count) {
                (_, s, body, _) = near[i];
                ok = s.Points == 0 || (skins.TryGetValue(body, out var cloud) && cloud.Done && cloud.Vertices.Count == s.Points);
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
                    if(!SkinSpotNow(body, p.Vertex, p.Around, out var skinAt, out var skinNormal, out _)) { ok = false; break; }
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
                var most = MathF.Max(s!.Spacing, 0.01f) * 1.05f;
                for(var pass = 0; pass < 2; pass++)
                    for(var n0 = 0; n0 < s.Count; n0++) {
                        var n = pass == 0 ? n0 : s.Count - 1 - n0;
                        var tied = pass == 0 ? n - 1 : n + 1;
                        if(tied < 0 || tied >= s.Count || s.P[n].State == 2) continue;
                        var gap = points[n] - points[tied];
                        var far = gap.Length();
                        if(far <= most) continue;
                        points[n] = points[tied] + SafeNormal(gap / far + new Vector3(0, -0.6f, 0), -Vector3.UnitY) * most;
                        normals[n] = Vector3.UnitY;
                    }
            }
            for(var k = 0; k < StrandPoints; k++) {
                var bone = tube * 5 + k;
                if(!ok) { PutStrandBone(pose, bone, standAt, toModel, standScale, spot, Quaternion.Identity, 0.0001f, k); continue; }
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
                PutStrandBone(pose, bone, standAt, toModel, standScale, points[n], turn, grow, k);
            }
        }
    }
}
