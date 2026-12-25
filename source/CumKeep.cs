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
// with Clean up, or (the copy's) when the test copy's taken away. On your screen only - but what's on your own body goes
// to your pairs, and what's on theirs is shown here as they sent it (CumKeepSync.cs).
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

    internal sealed class KeptBlob {
        public nint Shooter;                     // (whose it is)
        public double ExpireAt = double.MaxValue;   // (someone's not in your DPS group: gone then - 5 minutes)
        public double SyncLocalAt = -1;          // (when it landed here - for a pair who sends what's on them: CumKeepSync.cs)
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
        public int Nth;                          // (its place in its group - KeptGroup.Add)
        public int BehindVertex = -1;            // (a pair on an older version sends a strand's piece: the one behind it on the same skin - a line to it)
        public int[] BehindAround = Array.Empty<int>();
        public KeptAnchor Anchor, BehindAnchor;  // (where those points sat on the body at rest, as first kept - the same in any outfit)
        public OwnPoint? Own, BehindOwn;         // (landed on a measured body: right where, gone by instead of those points while what's worn is the same - never sent: ShotHits.cs)
        public int Read;                         // (the skin's reading its points are numbers in - another: put on that)
        public ushort Race;                      // (the race the body was read as then - another: not put back)
    }

    internal sealed class KeptPoint {
        public int State;                        // (2 on skin, 3 lying still - the floor, 4 hanging off the point From)
        public Vector3 At, Normal = Vector3.UnitY;   // (lying: world; hanging: off From, in the body's own turn and size)
        public float Width;
        public int Vertex = -1, From = -1;
        public int[] Around = Array.Empty<int>();
        public KeptAnchor Anchor;                // (on skin: where its point sat on the body at rest, as first kept)
        public OwnPoint? Own;                    // (...and right where it landed: KeptBlob's Own)
    }

    internal sealed class KeptStrand {
        public nint Shooter;
        public double ExpireAt = double.MaxValue;
        public double SyncLocalAt = -1;          // (when it landed here - for a pair who sends what's on them: CumKeepSync.cs)
        public Vector3 Where;
        public string? Look;                     // (whose look - their colour; none: yours)
        public int Count, Points;
        public int Read;                         // (on a body: the skin's reading its points are numbers in)
        public ushort Race;                      // (...and the race it was read as)
        public bool Shown;
        public int Nth;                          // (its place in its group - KeptGroup.Add)
        public float Spacing = 0.04f;
        public KeptPoint[] P = Array.Empty<KeptPoint>();
        public double DrawnAt = -1;              // (when it was last drawn on a body, which way that was turned - and then, each point:)
        public Quaternion DrawnTurn = Quaternion.Identity;
        public (Vector3 From, Vector3 Off, Vector3 Up)[] Drawn = Array.Empty<(Vector3, Vector3, Vector3)>();   // (where it'd be not pulled, how far off that it was, and its facing)
    }

    internal sealed class KeptGroup {
        public uint Owner;                       // (0: the floor)
        public Vector3 Anchor;
        public readonly List<KeptBlob> Blobs = new();
        public readonly List<KeptStrand> Strands = new();
        public double Born;
        public int SentVersion;                  // (what's on a pair as they sent it: which of theirs - CumKeepSync.cs)
        // (each numbered as it's added: their order's known from that - looking each up in its list for it, every frame,
        // took longer and longer as they piled up)
        private int added;
        public void Add(KeptBlob b) { b.Nth = ++added; Blobs.Add(b); }
        public void Add(KeptStrand s) { s.Nth = ++added; Strands.Add(s); }

        /// <summary>The name of the group on that owner's body (asked for every frame).</summary>
        internal static string On(uint owner) {
            if(names.TryGetValue(owner, out var name)) return name;
            if(names.Count >= 256) names.Clear();
            return names[owner] = $"b{owner}";
        }
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, string> names = new();
    }

    private readonly Dictionary<string, KeptGroup> keptGroups = new();
    private readonly List<(string Group, object Item)> keptOrder = new();   // (oldest first - the oldest let go past the most)
    private uint keptTerritory;
    private volatile bool keptClearAsked;
    private volatile uint[] keptOwnersWanted = Array.Empty<uint>();          // (bone update → UI: whose bodies to look up)
    private volatile Dictionary<uint, nint> keptOwnerAt = new();             // (UI → bone update: where they are)
    private readonly Dictionary<nint, double> keptSlotSince = new();
    private int keptMade;   // (how many of each kept stand-in are made - kept while any of it's near)
    private readonly (string Look, int Part, nint Body)?[] keptSlotHolds = new (string, int, nint)?[KeptSlots.Length];   // (each kept stand-in's colour, which of that colour's stand-ins it is - and whose body it was given for)
    private readonly double[] keptSlotHeldAt = new double[KeptSlots.Length];   // (when its colour was last wanted on it)
    private readonly string?[] keptSlotLook = new string?[KeptSlots.Length];   // (the colour last asked of each - one asked for again isn't made again)
    private const int KeptMineFirst = 2;          // (your own colour: this many of its stand-ins before anyone else's)
    private const double KeptSlotRest = 0.5;      // (s: a colour gone from its stand-in - kept there, folded away, in case it's back)

    internal volatile int KeptCount;   // (for the settings: how many kept - counted by the bone update)
    internal void CleanUpCum() => keptClearAsked = true;
    internal void CleanSelfCum() => keptCleanSelfAsked = true;
    private volatile bool keptOnMe;   // (some of it kept on your own body)
    private volatile bool keptCleanSelfAsked;
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> keptCleanActorsAsked = new();   // (an actor of yours wiped clean - the heart's Clean up while it's controlled; GPose's over IPC)

    internal static bool KeptSlot(nint leashed) => leashed >= 20 && leashed <= 37;   // (the kept cum's - and the flood's, CumFlood.cs)

    /// <summary>The owner a body's kept by: the test copy one of its own, anyone else their game id. 0: nobody there (any more).</summary>
    private unsafe uint KeptOwnerOf(nint actor) {
        if(actor == 0) return 0;
        if(actor == testClone) return KeptCloneOwner;
        var body = ObjectAt(actor);
        if(body == null) return 0;
        var id = body->EntityId;
        // (a posed actor - GPose's, another plugin's: no game id of its own (all of them the same one) - by its place among
        // the objects)
        return id is 0 or 0xE0000000 ? KeptNoIdOwner | body->ObjectIndex : id;
    }

    private const uint KeptNoIdOwner = 0xF1000000;

    /// <summary>Drawn as a Lalafell right now (not just not drawn for a moment, with a Lalafell's settings under another look).</summary>
    internal static bool KeptLeftOut(nint actor) => DrawOf(actor) != 0 && DrawnLalafell(actor);

    private KeptGroup KeptGroupFor(string key, uint owner, Vector3 anchor) {
        if(!keptGroups.TryGetValue(key, out var g)) keptGroups[key] = g = new KeptGroup { Owner = owner, Anchor = anchor, Born = clock.Elapsed.TotalSeconds };
        return g;
    }

    internal static string FloorKey(Vector3 at) => $"f{(int)MathF.Floor(at.X / KeptFloorCell)},{(int)MathF.Floor(at.Z / KeptFloorCell)}";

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

    /// <summary>A blob settled on the floor: kept as it lies.</summary>
    private void KeepFloorBlob(ShotPiece p) {
        var w = p.Size * 2.5f;
        var b = new KeptBlob {
            Look = CumLookOf(p.From), Shooter = ShooterOf(p.From), Where = p.At, Centre = p.At,
            Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(p.Lay.X, p.Lay.Z)), Stretch = new Vector3(w, p.Size * 0.1f, w * p.Streak),
        };
        var key = FloorKey(b.Centre);
        KeptGroupFor(key, 0, b.Centre).Add(b);
        KeptAdded(key, b);
    }

    /// <summary>A blob settled on someone's skin: kept by whose it is and which skin point.</summary>
    private bool KeepSkinBlob(ShotPiece p) {
        var owner = KeptOwnerOf(p.OnActor);
        // (the body read again since it landed: its point is a number in the reading before - not kept)
        if(owner == 0 || !skins.TryGetValue(p.OnActor, out var cloud) || !cloud.Done || p.OnRead != cloud.Read) return false;
        var b = new KeptBlob {
            Look = CumLookOf(p.From), Shooter = ShooterOf(p.From), Where = p.At,
            OnSkin = true, Vertex = p.OnVertex, Around = p.OnAround, Lay = p.OnLay, Size = p.Size, Streak = p.Streak, Points = cloud.Vertices.Count,
            Anchor = p.OnAnchor.Known ? p.OnAnchor : KeptAnchorOf(cloud, p.OnVertex), Own = p.OnOwn, Read = cloud.Read, Race = cloud.Race,
        };
        var key = KeptGroup.On(owner);
        KeptGroupFor(key, owner, p.At).Add(b);
        KeptAdded(key, b);
        KeptSyncLocal(owner, b);   // (on a pair who sends what's on them: theirs to say - CumKeepSync.cs)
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
        if(body != 0 && owner == 0) return;   // (gone: nobody's to keep)
        SkinCloud? cloud = null;
        if(body != 0 && skins.TryGetValue(body, out cloud) && !cloud.Done) return;   // (being read again right now: its points mean nothing - not kept)
        if(body != 0 && cloud == null) { body = 0; owner = 0; }
        // (the body read again since a point of it landed: that point is a number in the reading before - not kept)
        if(body != 0) for(var i = 0; i <= last; i++) if(s.P[i].State == 2 && s.P[i].Actor == body && s.P[i].Read != cloud!.Read) return;
        var hasRoot = false;
        var rootTurn = Quaternion.Identity;
        var size = 1f;
        if(body != 0 && Root(body, out _, out var turnNow, out var scaleNow)) { hasRoot = true; rootTurn = turnNow; size = MathF.Max(scaleNow.Y, 0.01f); }
        var k = new KeptStrand { Look = CumLookOf(s.From), Shooter = ShooterOf(s.From), Where = s.P[0].At, Spacing = s.Spacing, Count = last + 1, P = new KeptPoint[last + 1], Drawn = new (Vector3, Vector3, Vector3)[last + 1], DrawnAt = clock.Elapsed.TotalSeconds, Points = cloud?.Vertices.Count ?? 0, Read = cloud?.Read ?? 0, Race = cloud?.Race ?? 0 };
        for(var i = 0; i <= last; i++) {
            var p = s.P[i];
            var kp = new KeptPoint { Width = p.Width, Normal = p.Normal, At = p.At, State = 3 };
            if(p.State == 2 && p.Actor == body && body != 0) {
                kp.State = 2; kp.Vertex = p.Vertex; kp.Around = p.Around; kp.Anchor = p.Anchor.Known ? p.Anchor : KeptAnchorOf(cloud!, p.Vertex); kp.Own = p.Own;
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
            k.Drawn[i] = (p.At, Vector3.Zero, p.State is 2 or 3 ? p.Normal : Vector3.UnitY);   // (as it is right now: from there on, KeptStrandSwing)
        }
        var key = owner != 0 ? KeptGroup.On(owner) : FloorKey(s.P[0].At);
        KeptGroupFor(key, owner, s.P[0].At).Add(k);
        KeptAdded(key, k);
        KeptSyncLocal(owner, k);   // (on a pair who sends what's on them - CumKeepSync.cs)
    }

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

    /// <summary>Where a kept point sat on the body at rest - its spot, its facing, whether that was the skin itself or
    /// something worn, which piece it was in, and (skin) the worn pieces already right in front of it then. Not Known:
    /// no such point. Sent: a pair's, as they sent it - any worn piece of theirs (the pieces' numbers are each screen's own),
    /// and what was worn in front of it known only as nothing (WornThen empty) or as something (null: shown as they show it) -
    /// CumKeepSync.cs.</summary>
    internal readonly record struct KeptAnchor(bool Known, Vector3 Rest, Vector3 Normal, bool OwnSkin, int Model, int[]? WornThen, bool Sent = false);

    private const float KeptOnSkinMost = 0.02f;    // (m at rest: the skin's read a point every centimetre or so)
    private const float KeptOnWornMost = 0.015f;   // (m at rest: the same piece - the thinning may keep a point of it a little off)
    private const int KeptRemapEachFrame = 64;     // (points looked for in a frame - a whole outfit's worth over a few)
    private int keptRemapLeft;
    private bool keptRemapBusy;                    // (something put back this frame, or waiting its turn: the log waits)
    private int keptBack, keptWornOver, keptNothingNear;

    /// <summary>Where a skin point sits on the body at rest, and what it is - not Known: no such point.</summary>
    internal static KeptAnchor KeptAnchorOf(SkinCloud cloud, int vertex) {
        if(vertex < 0 || vertex >= cloud.Vertices.Count) return default;
        var v = cloud.Vertices[vertex];
        var normal = SafeNormal(v.RestNormal, Vector3.Zero);
        return new KeptAnchor(true, v.Rest, normal, v.OwnSkin, v.Model, v.OwnSkin ? KeptWornAlong(cloud, v.Rest, normal) : null);
    }

    /// <summary>A body that's the same one in any outfit: one with a game id of its own. A posed actor (GPose's, another
    /// plugin's) or the test clone is kept by where it stands among the objects, and someone else may stand there next -
    /// its kept cum isn't moved onto a new reading, only shown while the reading has as many points as before.</summary>
    private unsafe bool KeptOwnBody(nint actor) {
        if(actor == 0 || actor == testClone) return false;
        var body = ObjectAt(actor);
        return body != null && body->EntityId is not (0 or 0xE0000000);
    }

    /// <summary>The point a kept one goes on in a new reading: the nearest of the same kind that cum sticks to, facing
    /// about the same way (not round a fold onto the other side of it) - -1: none that near, or skin with something worn
    /// right over it (<paramref name="wornOver"/>).</summary>
    internal static int KeptPlace(SkinCloud cloud, KeptAnchor anchor, out bool wornOver) {
        wornOver = false;
        if(!anchor.Known) return -1;
        var most = anchor.OwnSkin ? KeptOnSkinMost : KeptOnWornMost;
        var best = most * most;
        var found = -1;
        foreach(var i in RestNear(cloud, anchor.Rest)) {
            var v = cloud.Vertices[i];
            if(v.OwnSkin != anchor.OwnSkin || (!anchor.OwnSkin && !anchor.Sent && v.Model != anchor.Model) || !CumSticksTo(cloud, v)) continue;
            if(anchor.Normal != Vector3.Zero && Vector3.Dot(SafeNormal(v.RestNormal, anchor.Normal), anchor.Normal) < 0.3f) continue;
            var d = Vector3.DistanceSquared(v.Rest, anchor.Rest);
            if(d < best) { best = d; found = i; }
        }
        // (sent by the one it's on, with something worn right there on their screen too: shown as they show it)
        if(found >= 0 && anchor.OwnSkin && !(anchor.Sent && anchor.WornThen == null) && KeptWornOver(cloud, anchor)) { wornOver = true; return -1; }
        return found;
    }

    /// <summary>The worn pieces right in front of a spot of skin at rest: out along its facing (to 2.5 cm), and a little
    /// to each side of that line - a garment's points can be a couple of centimetres apart, none of them right on it -
    /// null: none.</summary>
    internal static int[]? KeptWornAlong(SkinCloud cloud, Vector3 rest, Vector3 normal) {
        if(normal == Vector3.Zero) return null;
        var side = SafeNormal(Vector3.Cross(normal, MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX), Vector3.UnitX) * 0.007f;
        var side2 = Vector3.Cross(normal, side);   // (as long: the facing's one long, square to it)
        List<int>? found = null;
        for(var t = 0.003f; t <= 0.025f; t += 0.006f)
            for(var k = 0; k < 5; k++) {
                var off = k switch { 1 => side, 2 => -side, 3 => side2, 4 => -side2, _ => Vector3.Zero };
                if(cloud.Worn.TryGetValue(CubeKey(rest + normal * t + off, 0.01f), out var pieces))
                    foreach(var piece in pieces) if(!(found ??= new()).Contains(piece)) found.Add(piece);
            }
        return found?.ToArray();
    }

    /// <summary>Something worn right over a spot of skin at rest that wasn't there when the cum was kept - a top put on
    /// over it. What was there already (a neckline, a strap beside it, that the cum landed next to) doesn't count.</summary>
    internal static bool KeptWornOver(SkinCloud cloud, KeptAnchor anchor) {
        var now = KeptWornAlong(cloud, anchor.Rest, anchor.Normal);
        if(now == null) return false;
        foreach(var piece in now) if(anchor.WornThen == null || Array.IndexOf(anchor.WornThen, piece) < 0) return true;
        return false;
    }

    /// <summary>(The bone update) a kept blob on a body read again: put on the new reading. False: not yet (being read, or
    /// waiting its turn), or nowhere to go - hidden till the next reading.</summary>
    private bool KeptRemapBlob(KeptBlob b, SkinCloud cloud, nint body) {
        if(!KeptOwnBody(body)) {                                                // (not one to move: as it always was)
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
        if(!KeptOwnBody(body)) {                                                // (not one to move: as it always was)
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
    private bool KeptHiddenNow(nint body, int read) => skins.TryGetValue(body, out var cloud) && cloud.Done && cloud.Read == read;

    internal static bool KeptStrandLost(KeptStrand s) {
        foreach(var p in s.P) if(p.State == 2 && p.Vertex < 0) return true;
        return false;
    }

    /// <summary>(The bone update, each frame first) a new frame's lookups - and, logging on, what a reading put back, once
    /// it's all been done.</summary>
    private void KeptRemapFrame() {
        if(!keptRemapBusy && keptBack + keptWornOver + keptNothingNear > 0) {
            if(LoggingOn) Log.Trace("kept", $"body read again: {keptBack} back on, {keptWornOver} hidden under something worn, {keptNothingNear} hidden (nothing of theirs near)");
            keptBack = keptWornOver = keptNothingNear = 0;
        }
        keptRemapBusy = false;
        keptRemapLeft = KeptRemapEachFrame;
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
        KeptRemapFrame();
        // (whoever's gone since the UI looked them up: not around - nothing below asks again)
        foreach(var body in keptOwnerAt.Values)
            if(!ObjectAlive(body)) { keptOwnerAt = keptOwnerAt.Where(o => ObjectAlive(o.Value)).ToDictionary(o => o.Key, o => o.Value); break; }
        var territory = Client.TerritoryType;
        // (cum turned off: all of it gone at once - what's flying too)
        if(cumWasOn && !CumOn) keptClearAsked = true;
        cumWasOn = CumOn;
        if(keptClearAsked || territory != keptTerritory || !config.Enabled) {
            KeptSyncCleared();   // (yours going out done with; a pair's sent set put on again after - not after a Clean up: CumKeepSync.cs)
            keptClearAsked = false;
            ClearCumEyes();
            ClearHoleUse();
            // (everything of it, not just what's kept: what's still flying or settling, the strands, the drips, the
            // puddles, a flood, the rope, a stringy drip)
            foreach(var p in shotPieces) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; p.OnAround = Array.Empty<int>(); }
            foreach(var s in cumStrands) s.On = false;
            shotsDue.Clear();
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
            if(!ObjectAlive(cleaned.Owner)) continue;
            var theirs = KeptGroup.On(KeptOwnerOf(cleaned.Owner));
            if(keptGroups.Remove(theirs)) keptOrder.RemoveAll(e => e.Group == theirs);
            foreach(var p in shotPieces) if(p.OnActor == cleaned.Owner && p.Stage is 4 or 5 or 6) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; }
            ClearCumEyes(cleaned.Owner);
        }
        keptOnMe = keptGroups.ContainsKey(KeptGroup.On(KeptOwnerOf(self.Address)));
        // (wiped clean: everything on your own body - kept, and still settling - gone)
        if(keptCleanSelfAsked) {
            KeptSyncWiped();   // (what of yours was going out to your pairs: done with - CumKeepSync.cs)
            keptCleanSelfAsked = false;
            var mine = KeptGroup.On(KeptOwnerOf(self.Address));
            ClearCumEyes(self.Address);
            ClearHoleUse();
            if(keptGroups.Remove(mine)) keptOrder.RemoveAll(e => e.Group == mine);
            foreach(var p in shotPieces) if(p.OnActor == self.Address && p.Stage is 4 or 5 or 6) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; }
            var me = self.Address;   // (its own: a frame without this makes nothing for it)
            foreach(var s in cumStrands) if(s.On && Array.Exists(s.P, x => x.State == 2 && x.Actor == me)) s.On = false;
        }
        while(keptCleanActorsAsked.TryDequeue(out var whom)) {
            if(ObjectAlive(whom)) {
                var theirs = KeptGroup.On(KeptOwnerOf(whom));
                ClearCumEyes(whom);
                if(keptGroups.Remove(theirs)) keptOrder.RemoveAll(e => e.Group == theirs);
                foreach(var p in shotPieces) if(p.OnActor == whom && p.Stage is 4 or 5 or 6) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; }
                foreach(var s in cumStrands) if(s.On && Array.Exists(s.P, x => x.State == 2 && x.Actor == whom)) s.On = false;
            }
        }
        // (what's on a pair as they sent it put on them - after any cleans this frame; yours written out to send: CumKeepSync.cs)
        KeptSyncFrame(now);
        if(keptGroups.Count == 0) {
            if(keptOwnersWanted.Length > 0) keptOwnersWanted = Array.Empty<uint>();
            Array.Clear(keptSlotHolds);
            Array.Clear(keptSlotLook);   // (their stand-ins let go: a colour coming back starts afresh)
            keptMade = 0;
            if(CumStays && now < cumShotUntil && Root(self.Address, out var meAt0, out _, out _)) {
                keptMade = 1;
                keptSlotLook[0] = CumShotLook;
                WarmKept(self.Address, KeptSlots[0], meAt0, now);
            }
            return;
        }
        // (the test copy gone: what was on it goes with it)
        if(testClone == 0 && keptGroups.Remove(KeptGroup.On(KeptCloneOwner))) keptOrder.RemoveAll(e => e.Group == KeptGroup.On(KeptCloneOwner));
        // whose bodies: asked of the UI; where they are: as it found them
        using var lent1 = Spare.List(out List<uint> owners);
        foreach(var g in keptGroups.Values) if(g.Owner != 0) owners.Add(g.Owner);
        var asked = owners.Count == keptOwnersWanted.Length;
        foreach(var owner in owners) asked &= Array.IndexOf(keptOwnersWanted, owner) >= 0;
        if(!asked) keptOwnersWanted = owners.ToArray();
        var at = keptOwnerAt;
        // every kept piece near the camera - the nearest first - packed onto as few stand-ins as can hold them (16 blobs to
        // one, 3 strands): only the ones needed are made, so nothing else is starved of the game's few object slots
        using var lent2 = Spare.List(out List<(KeptGroup G, KeptBlob B, nint Body, float Far)> blobsNear);
        using var lent3 = Spare.List(out List<(KeptGroup G, KeptStrand S, nint Body, float Far)> strandsNear);
        using var lent4 = Spare.List(out List<nint> bodiesNow);
        foreach(var g in keptGroups.Values) {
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
        // (the bodies' skin as drawn this frame - Customize+ and all)
        if(bodiesNow.Count > 0) {
            foreach(var body in bodiesNow)
                if(skins.TryGetValue(body, out var cloud) && cloud.FrameStamp.Length > 0) Array.Fill(cloud.FrameStamp, -1);
            using var lent5 = Spare.List(deltaActors, out var followedNow);
            foreach(var body in bodiesNow) { RecordPre(body); if(!followedNow.Contains(body)) followedNow.Add(body); }
            deltaActors = Spare.Same(deltaActors, followedNow);
        }
        // (the nearest as many as can be shown - then put back in their groups' order, so each stand-in holds pieces lying
        // together, and the same ones frame to frame: sorted by distance alone they swapped stand-ins as the camera moved)
        blobsNear.Sort((a, b) => a.Far.CompareTo(b.Far));
        strandsNear.Sort((a, b) => a.Far.CompareTo(b.Far));
        if(blobsNear.Count > KeptSlots.Length * ShotPerStandIn) blobsNear.RemoveRange(KeptSlots.Length * ShotPerStandIn, blobsNear.Count - KeptSlots.Length * ShotPerStandIn);
        if(strandsNear.Count > KeptSlots.Length * StrandTubes) strandsNear.RemoveRange(KeptSlots.Length * StrandTubes, strandsNear.Count - KeptSlots.Length * StrandTubes);
        blobsNear.Sort((a, b) => a.G.Born != b.G.Born ? a.G.Born.CompareTo(b.G.Born) : a.B.Nth.CompareTo(b.B.Nth));
        strandsNear.Sort((a, b) => a.G.Born != b.G.Born ? a.G.Born.CompareTo(b.G.Born) : a.S.Nth.CompareTo(b.S.Nth));
        // (each look - whose colour - on stand-ins of its own, shared out fairly: yours first (a couple of its stand-ins),
        // then a round at a time every body near (the floor counts as one) one more stand-in, the nearest first - a colour
        // of theirs not shown yet, or else the next stand-in of one that needs more. By the colours' names alone, as it
        // was, one body in many colours took every stand-in, and what landed on anyone else didn't show. A stand-in keeps
        // its colour, and the body it was given for, from frame to frame where it can - one given another colour is made
        // again)
        var myLook = CumShotLook;
        var shooting = CumStays && now < cumShotUntil;
        using var lentBlobs = Spare.Lists(out Dictionary<string, List<(KeptGroup G, KeptBlob B, nint Body, float Far)>> lookBlobs);
        using var lentStrands = Spare.Lists(out Dictionary<string, List<(KeptGroup G, KeptStrand S, nint Body, float Far)>> lookStrands);
        using var lent6 = Spare.Map(out Dictionary<string, float> lookNear);
        using var lent7 = Spare.Map(out Dictionary<nint, float> bodyNear);
        using var lentLooks = Spare.Lists(out Dictionary<nint, List<string>> bodyLooks);
        void Note(string look, nint body, float far) {
            if(!lookNear.TryGetValue(look, out var was) || far < was) lookNear[look] = far;
            if(!bodyNear.TryGetValue(body, out var bodyWas) || far < bodyWas) bodyNear[body] = far;
            var on = Spare.Under(bodyLooks, body);
            if(!on.Contains(look)) on.Add(look);
        }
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
        using var lent8 = Spare.Set(out HashSet<(string, int, nint)> held);
        foreach(var hold in keptSlotHolds) if(hold is { } h) held.Add(h);
        int Need(string look) => Math.Max(((lookBlobs.TryGetValue(look, out var lb) ? lb.Count : 0) + ShotPerStandIn - 1) / ShotPerStandIn,
            ((lookStrands.TryGetValue(look, out var ls) ? ls.Count : 0) + StrandTubes - 1) / StrandTubes);
        using var lent9 = Spare.Map(out Dictionary<string, int> granted);
        using var lent10 = Spare.Map(out Dictionary<(string, int), nint> grantedFor);   // (each stand-in given: for whose body)
        using var lent11 = Spare.Map(out Dictionary<nint, int> perBody);
        var free = KeptSlots.Length;
        if(lookNear.ContainsKey(myLook)) {
            // (yours: for your body if it's on it - else the nearest body it's on; your body counted only for what's on it)
            var onMe = bodyLooks.TryGetValue(self.Address, out var mineOn) && mineOn.Contains(myLook);
            var mineFor = onMe ? self.Address : 0;
            var nearest = float.PositiveInfinity;
            if(!onMe) foreach(var (body, on) in bodyLooks) if(on.Contains(myLook) && bodyNear[body] < nearest) { mineFor = body; nearest = bodyNear[body]; }
            var mine = Math.Min(Need(myLook), KeptMineFirst);
            granted[myLook] = mine;
            for(var part = 0; part < mine; part++) grantedFor[(myLook, part)] = mineFor;
            free -= mine;
            if(onMe) perBody[self.Address] = 1;
        }
        // (what a body would get next - and how near it counts for that: 3 m nearer for a stand-in it has already, so a
        // camera moving about doesn't swap the last ones back and forth)
        (string Look, int Part, float Key)? Next(nint body) {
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
            return (pick, part, body == self.Address ? float.MinValue : bodyNear[body] - (held.Contains((pick, part, body)) ? 3f : 0f));
        }
        using var lentWaiting = Spare.List(out List<(nint Body, float Key)> waiting);
        for(var round = 1; free > 0 && round <= KeptSlots.Length + 1; round++) {
            waiting.Clear();
            foreach(var body in bodyLooks.Keys)
                if(perBody.GetValueOrDefault(body) < round && Next(body) is { } w) waiting.Add((body, w.Key));
            waiting.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach(var (body, _) in waiting) {
                if(free == 0) break;
                if(Next(body) is not { } w) continue;   // (nothing left for it: given already this round, with someone else's)
                granted[w.Look] = w.Part + 1;
                grantedFor[(w.Look, w.Part)] = body;
                free--;
                perBody[body] = perBody.GetValueOrDefault(body) + 1;
            }
        }
        // (a colour on more than one stand-in: each stand-in filled with what's on the body it was given for first, then
        // with what's left - so each holds its own body's, not the oldest from anywhere)
        void Arrange<T>(List<T> pieces, Func<T, nint> bodyOf, int each, string look, int parts) {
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
        foreach(var (look, has) in granted) {
            if(lookBlobs.TryGetValue(look, out var lb) && lb.Count > ShotPerStandIn) Arrange(lb, x => x.Body, ShotPerStandIn, look, has);
            if(lookStrands.TryGetValue(look, out var ls) && ls.Count > StrandTubes) Arrange(ls, x => x.Body, StrandTubes, look, has);
        }
        // (the stand-ins: each colour where it was; one just gone rests where it was a moment, folded away, in case it's
        // back - a body drawn again by a sync plugin; the rest where that colour was last, else the first free - while a
        // shot's going, not the spare one of yours)
        bool Wanted((string Look, int Part, nint Body) h) => granted.TryGetValue(h.Look, out var has) && h.Part < has;
        for(var i = 0; i < KeptSlots.Length; i++) {
            if(keptSlotHolds[i] is not { } h) continue;
            if(Wanted(h)) { keptSlotHeldAt[i] = now; keptSlotHolds[i] = (h.Look, h.Part, grantedFor.GetValueOrDefault((h.Look, h.Part))); }
            else if(now - keptSlotHeldAt[i] > KeptSlotRest) keptSlotHolds[i] = null;
        }
        int FreeSlot(string look) {
            int any = -1, mySpare = -1, resting = -1;
            for(var i = 0; i < KeptSlots.Length; i++) {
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
        bool Held(string look, int part) {
            foreach(var hold in keptSlotHolds) if(hold is { } h && h.Look == look && h.Part == part) return true;
            return false;
        }
        foreach(var (look, has) in granted)
            for(var part = 0; part < has; part++) {
                if(Held(look, part)) continue;
                var i = FreeSlot(look);
                if(i < 0) break;
                keptSlotHolds[i] = (look, part, grantedFor.GetValueOrDefault((look, part)));
                keptSlotHeldAt[i] = now;
            }
        var top = 0;
        var hasRoot = Root(self.Address, out var meAt, out _, out _);
        for(var i = 0; i < KeptSlots.Length; i++) {
            if(keptSlotHolds[i] is not { } h) continue;
            top = i + 1;
            keptSlotLook[i] = h.Look;
            if(Wanted(h))
                DrawKept(self.Address, KeptSlots[i], Spare.Under(lookBlobs, h.Look), h.Part * ShotPerStandIn,
                    Spare.Under(lookStrands, h.Look), h.Part * StrandTubes, now, h.Look);
            else if(hasRoot) WarmKept(self.Address, KeptSlots[i], meAt, now, h.Look);   // (resting: kept, nothing on it)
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
            keptMade = Math.Min(Math.Max(keptMade, top), KeptSlots.Length);
            if(hasRoot) {
                var mineSpare = !shooting;
                for(var a = 0; a < keptMade; a++) if(keptSlotHolds[a] == null && keptSlotLook[a] == myLook) mineSpare = true;
                for(var a = 0; a < keptMade; a++) {
                    if(keptSlotHolds[a] != null) continue;
                    var look = keptSlotLook[a] ?? myLook;
                    if(!mineSpare) { look = myLook; mineSpare = true; }
                    keptSlotLook[a] = look;
                    WarmKept(self.Address, KeptSlots[a], meAt, now, look);
                }
                if(now >= cumShotUntil) WarmKept(self.Address, CumShotSlots[0], meAt, now);
            }
        } else keptMade = 0;
        for(var a = keptMade; a < KeptSlots.Length; a++)
            if(keptSlotHolds[a] == null) { keptSlotSince.Remove(KeptSlots[a]); keptSlotLook[a] = null; }   // (let go: its colour forgotten)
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
    private unsafe void WarmKept(nint me, nint slot, Vector3 spot, double now, string? look = null) {
        var pose = KeptStandIn(me, slot, look ?? CumShotLook, spot, now, out var standAt, out var toModel, out var standScale);
        keptSlotSince[slot] = now - 10;   // (used straight from a shot: solid at once - no blink as the live piece hands over)
        if(pose == null) return;
        FoldBlobs(pose, 0, standAt, toModel, standScale, spot);
        FoldTubes(pose, 0, standAt, toModel, standScale, spot);
    }

    /// <summary>The stand-in's blobs from <paramref name="from"/> on folded away - nothing, out of sight.</summary>
    internal static unsafe void FoldBlobs(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, int from, Vector3 standAt, Quaternion toModel, float standScale, Vector3 spot) {
        for(var k = from; k < ShotPerStandIn; k++) PutShotBone(pose, k, standAt, toModel, standScale, spot, Quaternion.Identity, new Vector3(0.0001f));
    }

    /// <summary>The stand-in's strands from tube <paramref name="from"/> on folded away.</summary>
    internal static unsafe void FoldTubes(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, int from, Vector3 standAt, Quaternion toModel, float standScale, Vector3 spot) {
        for(var t = from; t < StrandTubes; t++)
            for(var k = 0; k < StrandPoints; k++) PutStrandBone(pose, t * 5 + k, standAt, toModel, standScale, spot, Quaternion.Identity, 0.0001f, k);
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
    private unsafe void DrawKept(nint me, nint slot, List<(KeptGroup G, KeptBlob B, nint Body, float Far)> blobs, int blobFirst,
                                 List<(KeptGroup G, KeptStrand S, nint Body, float Far)> strands, int strandFirst, double now, string look) {
        // (the stand-in in the middle of its pieces, big enough to take them all in: the game leaves it out when where it
        // stands, at its size, is off screen - its pieces round the edge of the view flickered as it was)
        using var lent12 = Spare.List(out List<Vector3> where);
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
                else if(skins.TryGetValue(body, out var cloud) && cloud.Done && (cloud.Read == b.Read || KeptRemapBlob(b, cloud, body)) &&
                        SkinSpotNow(body, b.Vertex, b.Around, out var skinAt, out var skinNormal, out var bodyTurn, b.Own))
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
        if(b.BehindVertex >= 0 && SkinSpotNow(body, b.BehindVertex, b.BehindAround, out var behindAt, out var behindNormal, out _, b.BehindOwn) &&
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
                ok = s.Points == 0 || (skins.TryGetValue(body, out var cloud) && cloud.Done && (cloud.Read == s.Read || KeptRemapStrand(s, cloud, body)));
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
                    if(!SkinSpotNow(body, p.Vertex, p.Around, out var skinAt, out var skinNormal, out _, p.Own)) { ok = false; break; }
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
