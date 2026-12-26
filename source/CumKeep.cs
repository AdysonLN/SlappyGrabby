using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// The cum that stays (Cum settings: Stays): once a blob or a strand has settled - on the floor, or on someone's skin - it's
// taken out of the climax's few pieces and kept as a few numbers: where it lies on the floor, or whose skin point it's on.
// Kept in groups - one for each body it's on, one for each few metres of floor - and only the groups near the camera get a
// stand-in to be drawn with (faded in); further off, the stand-in's let go and the numbers wait. Gone at a zone change,
// with Clean up, or (the copy's) when the test copy's taken away. On your screen only - but what's on your own body goes
// to your pairs, and what's on theirs is shown here as they sent it (CumKeepSync.cs).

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

/// <summary>What's kept, on whom and where: added as it settles, let go of when it's cleaned, too old or too much (KeptDrawing.cs: seen).</summary>
/// <param name="mainConfig">Yours, always.</param>
internal sealed class KeptFluid(Settings mainConfig, KeptOwners keptOwners, KeptDrawing drawing, FluidLooks fluidLooks, KeptFluid.Needs needs) {
    internal sealed class Needs {
        /// <summary>The settings in use.</summary>
        internal required Func<Settings> Settings { get; init; }
        /// <summary>Whose a piece is. (0: yours.)</summary>
        internal required Func<nint, nint> ShooterOf { get; init; }
        /// <summary>The bone update's clean-up, of all the liquids: whose (0: everybody's), and who asked.</summary>
        internal required Action<nint, CleanOf> CleanFluids { get; init; }
        /// <summary>Whoever sweeps the floor now: seen to.</summary>
        internal required Action<double> UpdateSweeping { get; init; }
        // (what goes to your pairs and comes from them - CumKeepSync.cs; ends with 6.2h, that asks here instead)
        internal required Action<uint, KeptBlob> BlobLanded { get; init; }
        internal required Action<uint, KeptStrand> StrandLanded { get; init; }
        internal required Action<bool> KeptSyncCleared { get; init; }
        internal required Action KeptSyncWiped { get; init; }
        internal required Action<double> KeptSyncFrame { get; init; }
    }

    private readonly KeptDrawing drawing = drawing;
    private Settings config => needs.Settings();
    private const float KeptFloorCell = 4f;
    internal const int KeptBlobsMost = 600, KeptStrandsMost = 120;
    // (each one's own: past these, their oldest let go - however much they come, it never piles up past it)
    // (someone's not in a DPS with you: seen only if you were this close as they came; gone after five minutes - or at
    // once, your character this far from it; each time they come again, what's left of theirs shrinks to a tenth)
    internal const float ForeignSeen = 15f, ForeignGone = 25f;
    private const double ForeignLasts = 300, ForeignLeast = 10;
    internal readonly HashSet<nint> foreignShooters = new();   // (the bone update's: who's coming that isn't with you)

    internal readonly Dictionary<string, KeptGroup> keptGroups = new();
    internal readonly List<(string Group, object Item)> keptOrder = new();   // (oldest first - the oldest let go past the most)
    internal uint keptTerritory;
    private volatile bool keptClearAsked;

    internal volatile int KeptCount;   // (for the settings: how many kept - counted by the bone update)

    // (a clean-up: asked for from anywhere - a window, a command, IPC - and done by the next bone update)
    /// <summary>All of it, everywhere.</summary>
    internal void AskCleanAll() => keptClearAsked = true;
    /// <summary>What's on your own body, and your holes.</summary>
    internal void AskCleanSelf() => keptCleanSelfAsked = true;
    /// <summary>What's on an actor of yours: the heart's Clean up while it's controlled, GPose's over IPC.</summary>
    internal void AskClean(nint actor) => keptCleanActorsAsked.Enqueue(actor);
    /// <summary>A pair cleaned themselves: off them here too.</summary>
    internal void PairCleaned(RemotePlayer pair) {
        while(cleanAsked.Count >= 32) cleanAsked.TryDequeue(out _);   // (nobody taking them: the oldest go)
        cleanAsked.Enqueue(pair);
    }
    /// <summary>One that takes what's on you is asked for, and not done yet.</summary>
    internal bool CleanWaits => keptCleanSelfAsked || keptClearAsked;

    internal volatile bool keptOnMe;   // (some of it kept on your own body)
    internal volatile bool keptCleanSelfAsked;
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> keptCleanActorsAsked = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<RemotePlayer> cleanAsked = new();

    private bool cumWasOn = true;
    private bool CumOn => mainConfig.CumOn;

    internal KeptGroup KeptGroupFor(string key, uint owner, Vector3 anchor) {
        if(!keptGroups.TryGetValue(key, out var g)) keptGroups[key] = g = new KeptGroup { Owner = owner, Anchor = anchor, Born = clock.Elapsed.TotalSeconds };
        return g;
    }

    internal static string FloorKey(Vector3 at) => $"f{(int)MathF.Floor(at.X / KeptFloorCell)},{(int)MathF.Floor(at.Z / KeptFloorCell)}";

    internal void KeptAdded(string key, object item) {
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
    internal void ShrinkForeign(nint shooter, double now) {
        foreach(var (_, it) in keptOrder) {
            if(it is KeptBlob b && b.Shooter == shooter && b.ExpireAt != double.MaxValue) b.ExpireAt = now + Math.Max(ForeignLeast, (b.ExpireAt - now) * 0.1);
            else if(it is KeptStrand s && s.Shooter == shooter && s.ExpireAt != double.MaxValue) s.ExpireAt = now + Math.Max(ForeignLeast, (s.ExpireAt - now) * 0.1);
        }
    }

    /// <summary>A blob settled on the floor: kept as it lies.</summary>
    internal void KeepFloorBlob(ShotPiece p) {
        var w = p.Size * 2.5f;
        var b = new KeptBlob {
            Look = fluidLooks.LookOf(p.From), Shooter = needs.ShooterOf(p.From), Where = p.At, Centre = p.At,
            Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(p.Lay.X, p.Lay.Z)), Stretch = new Vector3(w, p.Size * 0.1f, w * p.Streak),
        };
        var key = FloorKey(b.Centre);
        KeptGroupFor(key, 0, b.Centre).Add(b);
        KeptAdded(key, b);
    }

    /// <summary>A blob settled on someone's skin: kept by whose it is and which skin point.</summary>
    internal bool KeepSkinBlob(ShotPiece p) {
        var owner = keptOwners.KeptOwnerOf(p.OnActor);
        // (the body read again since it landed: its point is a number in the reading before - not kept)
        if(owner == 0 || Skin(p.OnActor) is not { } cloud || p.OnRead != cloud.Read) return false;
        var b = new KeptBlob {
            Look = fluidLooks.LookOf(p.From), Shooter = needs.ShooterOf(p.From), Where = p.At,
            OnSkin = true, Vertex = p.OnVertex, Around = p.OnAround, Lay = p.OnLay, Size = p.Size, Streak = p.Streak, Points = cloud.Vertices.Count,
            Anchor = p.OnAnchor.Known ? p.OnAnchor : KeptAnchorOf(cloud, p.OnVertex), Own = p.OnOwn, Read = cloud.Read, Race = cloud.Race,
        };
        var key = KeptGroup.On(owner);
        KeptGroupFor(key, owner, p.At).Add(b);
        KeptAdded(key, b);
        needs.BlobLanded(owner, b);   // (on a pair who sends what's on them: theirs to say - CumKeepSync.cs)
        return true;
    }

    /// <summary>A strand settled: kept point by point - on skin by the skin point, lying on the floor where it is, hanging
    /// off the nearest point that's on skin.</summary>
    internal unsafe void KeepStrand(CumStrand s) {
        var last = -1;
        for(var i = 0; i < s.Count; i++) if(s.P[i].State != 0) last = i;
        if(last < 1) return;
        nint body = 0;
        for(var i = 0; i <= last; i++) if(s.P[i].State == 2 && s.P[i].Actor != 0) { body = s.P[i].Actor; break; }
        var owner = body != 0 ? keptOwners.KeptOwnerOf(body) : 0;
        if(body != 0 && owner == 0) return;   // (gone: nobody's to keep)
        if(SkinBeingRead(body)) return;   // (being read again right now: its points mean nothing - not kept)
        var cloud = Skin(body);
        if(body != 0 && cloud == null) { body = 0; owner = 0; }
        // (the body read again since a point of it landed: that point is a number in the reading before - not kept)
        if(body != 0) for(var i = 0; i <= last; i++) if(s.P[i].State == 2 && s.P[i].Actor == body && s.P[i].Read != cloud!.Read) return;
        var hasRoot = false;
        var rootTurn = Quaternion.Identity;
        var size = 1f;
        if(body != 0 && Root(body, out _, out var turnNow, out var scaleNow)) { hasRoot = true; rootTurn = turnNow; size = MathF.Max(scaleNow.Y, 0.01f); }
        var k = new KeptStrand { Look = fluidLooks.LookOf(s.From), Shooter = needs.ShooterOf(s.From), Where = s.P[0].At, Spacing = s.Spacing, Count = last + 1, P = new KeptPoint[last + 1], Drawn = new (Vector3, Vector3, Vector3)[last + 1], DrawnAt = clock.Elapsed.TotalSeconds, Points = cloud?.Vertices.Count ?? 0, Read = cloud?.Read ?? 0, Race = cloud?.Race ?? 0 };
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
        needs.StrandLanded(owner, k);   // (on a pair who sends what's on them - CumKeepSync.cs)
    }

    /// <summary>The cum lying on the floor within <paramref name="reach"/> of here - gone (true: something was).</summary>
    internal bool SweepFloor(Vector3 at, float reach) {
        bool Near(Vector3 p) => new Vector2(p.X - at.X, p.Z - at.Z).Length() <= reach && MathF.Abs(p.Y - at.Y) < 1.5f;
        var gone = new HashSet<object>();
        List<string>? empty = null;
        foreach(var (key, group) in keptGroups) {
            if(group.Owner != 0) continue;   // (on a body: not swept)
            foreach(var b in group.Blobs) if(Near(b.Centre)) gone.Add(b);
            foreach(var s in group.Strands) if(Array.Exists(s.P, p => p.State == 3 && Near(p.At))) gone.Add(s);
            group.Blobs.RemoveAll(b => gone.Contains(b));
            group.Strands.RemoveAll(s => gone.Contains(s));
            if(group.Blobs.Count == 0 && group.Strands.Count == 0) (empty ??= new()).Add(key);
        }
        if(empty != null) foreach(var key in empty) keptGroups.Remove(key);
        if(gone.Count > 0) keptOrder.RemoveAll(e => gone.Contains(e.Item));
        return gone.Count > 0;
    }

    /// <summary>(The bone update) what's kept on them gone. 0: all of it.</summary>
    internal void CleanKept(nint who) {
        if(who == 0) { keptGroups.Clear(); keptOrder.Clear(); return; }
        var theirs = KeptGroup.On(keptOwners.KeptOwnerOf(who));
        if(keptGroups.Remove(theirs)) keptOrder.RemoveAll(e => e.Group == theirs);
    }

    /// <summary>(The bone update, after the climax) what's asked to be cleaned gone, then what's kept drawn.</summary>
    internal void ApplyKeptCum() {
        drawing.KeptRemapFrame();
        // (whoever's gone since the UI looked them up: not around - nothing below asks again)
        foreach(var body in keptOwners.keptOwnerAt.Values)
            if(!Presence.Has(body)) { keptOwners.keptOwnerAt = keptOwners.keptOwnerAt.Where(o => Presence.Has(o.Value)).ToDictionary(o => o.Key, o => o.Value); break; }
        var territory = Client.TerritoryType;
        // (cum turned off: all of it gone at once - what's flying too)
        if(cumWasOn && !CumOn) keptClearAsked = true;
        cumWasOn = CumOn;
        if(keptClearAsked || territory != keptTerritory || !config.Enabled) {
            needs.KeptSyncCleared(keptClearAsked);   // (yours going out done with; a pair's sent set put on again after - not after a Clean up: CumKeepSync.cs)
            keptClearAsked = false;
            needs.CleanFluids(0, CleanOf.All);
            keptTerritory = territory;
        }
        if(SelfActor() is not { } self || !CameraPosition(out var camera)) return;
        var now = clock.Elapsed.TotalSeconds;
        ExpireKept(self.Address, now);
        needs.UpdateSweeping(now);   // (the /sweep emote: the floor round whoever does it - SweepCum.cs)
        { var n = 0; foreach(var g in keptGroups.Values) n += g.Blobs.Count + g.Strands.Count; KeptCount = n; }
        // (someone cleaned themselves: off them here too)
        while(cleanAsked.TryDequeue(out var pair)) if(pair.Owner is var cleaned && Presence.Has(cleaned)) needs.CleanFluids(cleaned, CleanOf.Pair);
        keptOnMe = keptGroups.ContainsKey(KeptGroup.On(keptOwners.KeptOwnerOf(self.Address)));
        // (wiped clean: everything on your own body - kept, and still settling - gone)
        if(keptCleanSelfAsked) {
            needs.KeptSyncWiped();   // (what of yours was going out to your pairs: done with - CumKeepSync.cs)
            keptCleanSelfAsked = false;
            needs.CleanFluids(self.Address, CleanOf.Self);
        }
        while(keptCleanActorsAsked.TryDequeue(out var whom)) if(Presence.Has(whom)) needs.CleanFluids(whom, CleanOf.Actor);
        // (what's on a pair as they sent it put on them - after any cleans this frame; yours written out to send: CumKeepSync.cs)
        needs.KeptSyncFrame(now);
        if(keptGroups.Count == 0) {
            if(keptOwners.keptOwnersWanted.Length > 0) keptOwners.keptOwnersWanted = Array.Empty<uint>();
            drawing.DrawNothingKept(self.Address, now);
            return;
        }
        // (the test copy gone: what was on it goes with it)
        if(!keptOwners.TestCopyHere && keptGroups.Remove(KeptGroup.On(KeptOwners.KeptCloneOwner))) keptOrder.RemoveAll(e => e.Group == KeptGroup.On(KeptOwners.KeptCloneOwner));
        // whose bodies: asked of the UI; where they are: as it found them
        using var lent1 = Spare.List(out List<uint> owners);
        foreach(var g in keptGroups.Values) if(g.Owner != 0) owners.Add(g.Owner);
        var asked = owners.Count == keptOwners.keptOwnersWanted.Length;
        foreach(var owner in owners) asked &= Array.IndexOf(keptOwners.keptOwnersWanted, owner) >= 0;
        if(!asked) keptOwners.keptOwnersWanted = owners.ToArray();
        drawing.DrawKeptCum(keptGroups.Values, keptOwners.keptOwnerAt, self.Address, camera, now);
    }
}

internal enum CleanOf {
    /// <summary>Everything, everybody's: asked for, another zone, turned off.</summary>
    All,
    /// <summary>You cleaned yourself.</summary>
    Self,
    /// <summary>An actor of yours was asked for, you among them.</summary>
    Actor,
    /// <summary>A pair said they cleaned themselves.</summary>
    Pair
}
