using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The cum that stays (Cum settings: Stays): once a blob or a strand has settled - on the floor, or on someone's skin - it's
// taken out of the climax's few pieces and kept as a few numbers: where it lies on the floor, or whose skin point it's on.
// Kept in groups - one for each body it's on, one for each few metres of floor - and only the groups near the camera get a
// stand-in to be drawn with (faded in); further off, the stand-in's let go and the numbers wait. Gone at a zone change,
// with Clean up, or (the copy's) when the test copy's taken away. On your screen only - but what's on your own body goes
// to your pairs, and what's on theirs is shown here as they sent it (CumKeepSync.cs).

/// <summary>A blob or a strand.</summary>
internal abstract class KeptPiece {
    public nint Shooter;                     // (whose it is)
    public double ExpireAt = double.MaxValue;   // (someone's not in your DPS group: gone then - 5 minutes)
    public double SyncLocalAt = -1;          // (when it landed here - for a pair who sends what's on them: CumKeepSync.cs)
    public Vector3 Where;                    // (where it was kept - walk away from it: gone)
    public string? Look;                     // (whose look - their colour; none: yours)
    public int Points;                       // (on a body: how many points the skin had, read then)
    public int Read;                         // (the skin's reading its points are numbers in - another: put on that)
    public ushort Race;                      // (the race the body was read as then - another: not put back)
    public bool Shown;
    public int Nth;                          // (its place in its group - KeptGroup.Add)
}

internal sealed class KeptBlob : KeptPiece {
    public bool OnSkin;
    public Vector3 Centre, Stretch;          // (on the floor: as it lies - for good)
    public Quaternion Turn = Quaternion.Identity;
    public int Vertex = -1;                  // (on skin: which point)
    public int[] Around = Array.Empty<int>();
    public Vector3 Lay;
    public float Size, Streak;
    public int BehindVertex = -1;            // (a pair on an older version sends a strand's piece: the one behind it on the same skin - a line to it)
    public int[] BehindAround = Array.Empty<int>();
    public KeptAnchor Anchor, BehindAnchor;  // (where those points sat on the body at rest, as first kept - the same in any outfit)
    public OwnPoint? Own, BehindOwn;         // (landed on a measured body: right where, gone by instead of those points while what's worn is the same - never sent: ShotHits.cs)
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

internal sealed class KeptStrand : KeptPiece {
    public int Count;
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
    internal void Add(KeptPiece p) {
        p.Nth = ++added;
        if(p is KeptBlob b) Blobs.Add(b); else Strands.Add((KeptStrand)p);
    }
    internal bool Remove(KeptPiece p) => p is KeptBlob b ? Blobs.Remove(b) : Strands.Remove((KeptStrand)p);
    internal bool Has(KeptPiece p) => p is KeptBlob b ? Blobs.Contains(b) : Strands.Contains((KeptStrand)p);
    internal int Count => Blobs.Count + Strands.Count;

    /// <summary>The name of the group on that owner's body (asked for every frame).</summary>
    internal static string On(uint owner) => names.Get(owner, static o => $"b{o}");
    private static readonly Newest<uint, string> names = new(256);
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
        internal required Action<uint, KeptPiece> Landed { get; init; }
        internal required Action<bool> KeptSyncCleared { get; init; }
        internal required Action KeptSyncWiped { get; init; }
        internal required Action<double> KeptSyncFrame { get; init; }
    }

    private readonly KeptDrawing drawing = drawing;
    private readonly KeptStore store = new();
    /// <summary>The groups and pieces themselves, for CumKeepSync.cs alone. Gone with 6.2h.</summary>
    internal KeptStore Store => store;
    private Settings config => needs.Settings();
    private const float KeptFloorCell = 4f;
    // (someone's not in a DPS with you: seen only if you were this close as they came; gone after five minutes - or at
    // once, your character this far from it; each time they come again, what's left of theirs shrinks to a tenth)
    internal const float ForeignSeen = 15f, ForeignGone = 25f;   // (m)
    private const double ForeignLasts = 300, ForeignLeast = 10;
    private readonly HashSet<nint> foreignShooters = new();   // (the bone update's: who's coming that isn't with you)

    private uint keptTerritory;
    /// <summary>The area it's all in.</summary>
    internal uint Territory => keptTerritory;
    private volatile bool keptClearAsked;

    /// <summary>How many kept, as of the last bone update.</summary>
    internal int Count => keptCount;
    private volatile int keptCount;
    /// <summary>...on how many bodies and bits of floor.</summary>
    internal int Groups => store.Groups.Count;
    /// <summary>Some of it's on your own body.</summary>
    internal bool OnMe => keptOnMe;
    private volatile bool keptOnMe;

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

    /// <summary>Your own is, and not done yet.</summary>
    internal bool CleanSelfWaits => keptCleanSelfAsked;
    private volatile bool keptCleanSelfAsked;
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> keptCleanActorsAsked = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<RemotePlayer> cleanAsked = new();

    private bool cumWasOn = true;
    private bool CumOn => mainConfig.CumOn;

    internal static string FloorKey(Vector3 at) => $"f{(int)MathF.Floor(at.X / KeptFloorCell)},{(int)MathF.Floor(at.Z / KeptFloorCell)}";

    private void Keep(string key, uint owner, Vector3 at, KeptPiece piece) {
        // (whose: theirs not in your group - lasts five minutes)
        if(foreignShooters.Contains(piece.Shooter)) piece.ExpireAt = clock.Elapsed.TotalSeconds + ForeignLasts;
        store.Add(key, owner, at, piece);
    }

    /// <summary>One lying on the floor. Its group, to ask for it by.</summary>
    internal string KeepOnFloor(KeptBlob b) {
        var key = FloorKey(b.Centre);
        Keep(key, 0, b.Centre, b);
        return key;
    }
    internal bool StillHas(string group, KeptBlob b) => store.Has(group, b);
    internal void Take(string group, KeptBlob b) => store.Take(group, b);

    /// <summary>Somebody's coming, and is with you: theirs stays as yours does.</summary>
    internal void ComesWithYou(nint shooter) => foreignShooters.Remove(shooter);

    /// <summary>...isn't with you: theirs has its time, and what's left of the last shrinks to a tenth (ten seconds at least).</summary>
    internal void ComesApart(nint shooter, double now) {
        foreignShooters.Add(shooter);
        store.Shorten(shooter, ForeignLeast, now);
    }

    /// <summary>A blob settled on the floor: kept as it lies.</summary>
    internal void KeepFloorBlob(ShotPiece p) {
        var w = p.Size * 2.5f;
        KeepOnFloor(new KeptBlob {
            Look = fluidLooks.LookOf(p.From), Shooter = needs.ShooterOf(p.From), Where = p.At, Centre = p.At,
            Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(p.Lay.X, p.Lay.Z)), Stretch = new Vector3(w, p.Size * 0.1f, w * p.Streak),
        });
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
        Keep(KeptGroup.On(owner), owner, p.At, b);
        needs.Landed(owner, b);   // (on a pair who sends what's on them: theirs to say - CumKeepSync.cs)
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
        Keep(owner != 0 ? KeptGroup.On(owner) : FloorKey(s.P[0].At), owner, s.P[0].At, k);
        needs.Landed(owner, k);   // (on a pair who sends what's on them - CumKeepSync.cs)
    }

    /// <summary>The cum lying on the floor within <paramref name="reach"/> of here - gone (true: something was).</summary>
    internal bool SweepFloor(Vector3 at, float reach) => store.TakeFloor(at, reach);

    /// <summary>(The bone update) what's kept on them gone. 0: all of it.</summary>
    internal void CleanKept(nint who) {
        if(who == 0) store.Clear(); else store.TakeGroup(KeptGroup.On(keptOwners.KeptOwnerOf(who)));
    }

    /// <summary>(The bone update, after the climax) what's asked to be cleaned gone, then what's kept drawn.</summary>
    internal void ApplyKeptCum() {
        drawing.KeptRemapFrame();
        keptOwners.DropGone();
        CleanAll();
        if(SelfActor() is not { } self || !CameraPosition(out var camera)) return;
        var now = clock.Elapsed.TotalSeconds;
        // (someone's not with you: gone when its time's up - or your character's walked away from it)
        if(Root(self.Address, out var meAt, out _, out _)) store.TakeExpired(meAt, ForeignGone, now);
        needs.UpdateSweeping(now);   // (the /sweep emote: the floor round whoever does it - SweepCum.cs)
        keptCount = store.Count;
        CleanSome(self.Address);
        // (what's on a pair as they sent it put on them - after any cleans this frame; yours written out to send: CumKeepSync.cs)
        needs.KeptSyncFrame(now);
        if(store.Groups.Count == 0) {
            keptOwners.Want(store.Groups);
            drawing.DrawNothingKept(self.Address, now);
            return;
        }
        // (the test copy gone: what was on it goes with it)
        if(!keptOwners.TestCopyHere) store.TakeGroup(KeptGroup.On(KeptOwners.KeptCloneOwner));
        keptOwners.Want(store.Groups);
        drawing.DrawKeptCum(store.Groups, keptOwners.At, self.Address, camera, now);
    }

    /// <summary>Everybody's gone, if it's asked for, it's another area, or it's turned off (what's flying too).</summary>
    private void CleanAll() {
        var territory = Client.TerritoryType;
        if(cumWasOn && !CumOn) keptClearAsked = true;
        cumWasOn = CumOn;
        if(!keptClearAsked && territory == keptTerritory && config.Enabled) return;
        needs.KeptSyncCleared(keptClearAsked);   // (yours going out done with; a pair's sent set put on again after - not after a Clean up: CumKeepSync.cs)
        keptClearAsked = false;
        needs.CleanFluids(0, CleanOf.All);
        keptTerritory = territory;
    }

    /// <summary>One person's gone, whoever's is asked for.</summary>
    private void CleanSome(nint me) {
        // (someone cleaned themselves: off them here too)
        while(cleanAsked.TryDequeue(out var pair)) if(pair.Owner is var cleaned && Presence.Has(cleaned)) needs.CleanFluids(cleaned, CleanOf.Pair);
        keptOnMe = store.On(keptOwners.KeptOwnerOf(me)) != null;
        // (wiped clean: everything on your own body - kept, and still settling - gone)
        if(keptCleanSelfAsked) {
            needs.KeptSyncWiped();   // (what of yours was going out to your pairs: done with - CumKeepSync.cs)
            keptCleanSelfAsked = false;
            needs.CleanFluids(me, CleanOf.Self);
        }
        while(keptCleanActorsAsked.TryDequeue(out var whom)) if(Presence.Has(whom)) needs.CleanFluids(whom, CleanOf.Actor);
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
