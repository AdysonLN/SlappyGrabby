using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace GrabbySlappy;

// Kept cum on a pair, the same for everyone: what's on your own body, as your screen shows it, goes to your pairs - each
// piece by where it sits on your body at rest (the same in any outfit - CumKeep.cs), its size and way, whose colour it is,
// and how shut your eyes are by it - and what's on them is shown here as they sent it, in place of what this screen worked
// out itself. Whoever comes along later gets it too. It goes with what you hold ("kcp"), a page at a time (the relay takes
// 8 KB a message - the pieces written small, in bytes): the next page every 1.5 s, all of them twice round whenever it's
// changed, someone new is near or someone asks - then it rests. Which set you have now goes with every state ("kcv"):
// a pair near you a while without that one whole asks for it ("kcr"). A pair without this goes on as before: what lands
// on them is worked out here, as it always was.
//  - Not sent with cum off, as a Lalafell, or in GPose (what went before it stays with your pairs).
//  - Put on here with cum on, not as a Lalafell or in GPose; on their own body while they're a pair here (not paused, not
//    the copy walking with you, not drawn as a Lalafell here); within 25 m of you (taken off past 30) - the nearest first,
//    as much as the kept cum's own most. Drawn here as another race than on their own screen: hidden till it's the same.
//  - Gone here with everything else (cum off, the plugin off, GPose): on again after. Cleaned off (Clean up, or they
//    cleaned themselves): not again - only what's come on them since.
//  - What lands on them here meanwhile: shown at once, and gone after half a minute unless their next one has it too.
public sealed partial class Plugin {
    private const int KeptSyncLayout = 1;              // (how a page is written: another - not read here)
    private const double KeptSyncPageEvery = 1.5;      // (s: the next page)
    private const double KeptSyncPageGiveUp = 6;       // (s: a page with no room beside what you hold all that while - on without it)
    private const int KeptSyncPageBytes = 1800;        // (a page's pieces at most - about 2.4 KB written out)
    private const int KeptSyncRounds = 2;              // (all the pages this many times round - then it rests)
    private const int KeptSyncPagesMost = 24, KeptSyncBlobsMost = 300, KeptSyncStrandsMost = 60, KeptSyncLooksMost = 16;
    private const float KeptSyncUnit = 0.0001f;        // (m: a spot on the body at rest, in tenths of a millimetre)
    private const float KeptSyncPutWithin = 25f, KeptSyncOffBeyond = 30f;   // (m from you: put on within - taken off past)
    private const double KeptSyncLocalLasts = 30;      // (s: what lands on a pair here - their next one has it, or it's gone)
    private const double KeptSyncSettle = 2.5;         // (s: something landed on a pair here this recently - their newer set waits)
    private const double KeptSyncSettleMost = 10;      // (s: ...but no longer than this after it came)
    private const double KeptSyncNoBodyMost = 5;       // (s: a pair's body not to be had this long - being drawn again by a sync plugin: not off yet)
    private const double KeptSyncAskAfter = 6;         // (s here with nothing whole of theirs: asked - again later, a few times)
    private const double KeptSyncAskAgain = 15;        // (s more before each ask after the first)
    private const int KeptSyncAsksMost = 3;
    private const int KeptSyncSeenMost = 5000;         // (pieces remembered of a pair's, on them or cleaned off - past that: from the start again)
    private const double KeptSyncAskGap = 10;          // (s: one ask at most this often, whoever's it's for - each sends everyone near theirs again)

    // ---------------------------------------------------------------- yours

    internal sealed class KeptSyncOut {
        public int Version;
        public ushort Race;                            // (the race your body was read as: their spots at rest are that body's)
        public int EyeLeft, EyeRight;                  // (how shut it has your eyes: 0-100)
        public uint Territory;
        public int Wipe;                               // (how often it's all been wiped: since the one going out - that one's done)
        public int Blobs, Strands;
        public string[] Pages = Array.Empty<string>();
        public string[][] Looks = Array.Empty<string[]>();
    }

    private volatile KeptSyncOut? keptSyncMine;        // (the bone update's: yours, written out - for the UI to send)
    private volatile bool keptSyncStale;               // (yours just wiped - cleaned, cleared: nothing goes till it's written out again)
    private int keptSyncWipe;
    private double keptSyncMadeAt;
    private int keptSyncReadWas = -1;
    private double keptSyncReadAt;
    private (KeptGroup? G, int Blobs, KeptBlob? FirstBlob, KeptBlob? LastBlob, int Strands, KeptStrand? FirstStrand, KeptStrand? LastStrand,
        int Read, int Placed, int EyeLeft, int EyeRight, ushort Race, uint Territory, int Wipe) keptSyncWritten;   // (what it was written from)
    // (UI: how far the sending's got)
    private KeptSyncOut? keptSyncSending;
    private int keptSyncPage, keptSyncRoundsLeft, keptSyncTurn, keptSyncIncluded = -1, keptSyncAsk;
    private DateTime keptSyncPageAt, keptSyncHoldUntil, keptSyncAskedAt;
    private bool keptSyncAgain;                        // (someone new near, or someone asked: round again)
    private bool keptSyncNoRoomSaid;
    private string keptSyncAgainWhy = string.Empty;
    private readonly HashSet<string> keptSyncSeen = new();

    // ---------------------------------------------------------------- theirs

    /// <summary>A pair's whole set as it came - each page's looks and pieces - and how much is in it.</summary>
    internal sealed class KeptSyncSet {
        public int Version;
        public ushort Race;
        public float EyeLeft, EyeRight;
        public uint Territory;                         // (the zone it came in)
        public double CameAt;                          // (this screen's clock: its first page came - what lands after can't be in it)
        public (string[] Looks, byte[] Data)[] Pages = Array.Empty<(string[], byte[])>();
        public List<(Vector3, Vector3, float, int)> BlobsAre = new(), StrandsAre = new();   // (each piece of it: KeptSyncPiece)
        public int Blobs => BlobsAre.Count;
        public int Strands => StrandsAre.Count;
    }

    /// <summary>(UI, on the pair) their pages as they come in, the last whole set and whom it was handed over for - and
    /// how often they've asked for yours, and you for theirs.</summary>
    internal sealed class KeptSyncIn {
        public int Version, Pages;
        public uint Territory;
        public readonly Dictionary<int, (string[] Looks, byte[] Data)> Got = new();
        public KeptSyncSet? Done;
        public nint HandedTo;
        public int HandedVersion;
        public uint HandedOwner;                       // (whose body here it was handed over for - their game id)
        public int CleanSeen = -1;                     // (how often they've cleaned themselves, as last seen)
        public double FirstAt;                         // (this screen's clock: the first page of the one coming in)
        public int Theirs;                             // (the set they say they have now - 0: they don't say)
        public int Unreadable;                         // (a set of theirs that didn't read here: not asked for)
        public int AskSeen = -1, Asks, AskedFor;
        public DateTime WantSince;
    }

    /// <summary>(The bone update) a pair's newest set: on them now or not, cleaned off here.</summary>
    internal sealed class KeptSyncHeld {
        public nint Actor;                             // (0: not here now - handed over again once they are)
        public KeptSyncSet Set = null!;
        public bool On, Here, Cleaned, RaceOff, RaceSaid, EmptyDone, EyesDue;
        public int SentCount;                          // (how much of it was put on - none: gone from under it isn't a clean)
        public double GoneSince = -1;                  // (not among the pairs here since then - a moment's gap isn't gone)
        public double HeldAt;                          // (when it came: a newer one waits for what's landing only so long)
        public double NoBodySince = -1;                // (their body not to be had since then - being drawn again: a few seconds isn't off)
        public int Says;                               // (which set of theirs they say they have now, as last listed - 0: not saying)
        public Dictionary<string, object>? Placed;     // (what's on them now, by how it was written: the same again kept as it is)
        public HashSet<(Vector3, Vector3, float, int)>? Wiped;   // (what's been cleaned off them here, KeptSyncPiece: never on again)
        public HashSet<(Vector3, Vector3, float, int)> Seen = new();   // (what they sent since they were last cleaned here, put on or not: some of it under something worn now)
        public double WipedAt = -1;                    // (...last)
        public double StrandsTill = -1;                // (...with a strand on them not settled yet: till when a set can still come with that one)
        public int Blobs, Strands;                     // (how much of this set hasn't been: none - only their eyes may still be to show)
        public double HitLeft = -1, HitRight = -1;     // (when each of their eyes was last hit here)
        public float WipedLeft, WipedRight;            // (how shut their eyes were by it: as long as they're still that, open here)
        public float EyeLeft => Wiped != null && Set.EyeLeft == WipedLeft ? 0f : Set.EyeLeft;
        public float EyeRight => Wiped != null && Set.EyeRight == WipedRight ? 0f : Set.EyeRight;
    }

    private readonly ConcurrentQueue<(nint Actor, uint Owner, KeptSyncSet? Set)> keptSyncGot = new();   // (UI → bone update - no set: they cleaned themselves)
    private readonly Dictionary<uint, double> keptSyncLandedAt = new();   // (the bone update's: when something last landed on whose, here - for a pair who sends theirs)
    // (UI → bone update: whose bodies are a pair's here now - not a copy - and which set of theirs they say they have, 0: none
    // said - they don't send now, or nothing heard from them yet)
    private volatile (uint Owner, nint Actor, int Says)[] keptSyncHere = Array.Empty<(uint, nint, int)>();
    private long keptSyncHereAt;                       // (...as of then: the UI not saying it any more (sync off) - no one's)
    private readonly Dictionary<uint, double> keptSyncTouchedAt = new();  // (...and the first thing to touch them since they were last cleaned here)
    private readonly Dictionary<uint, KeptSyncHeld> keptSyncHeld = new();   // (by whose)
    private readonly Dictionary<uint, KeptSyncHeld> keptSyncLeft = new();   // (...in the zone before: only for what's been cleaned off them)
    private readonly (double At, int Step, int Was)[] keptSyncEyeHits = new (double, int, int)[2];   // (yours: when each eye was last hit, as written out - and what it was then)
    private uint keptSyncHeldTerritory;
    private bool keptSyncGposeWas, keptSyncEyesWas;
    private double keptSyncGposeAt = -10;

    // ---------------------------------------------------------------- the bone update

    /// <summary>(The bone update, with the kept cum - after its cleans) yours written out now and then - and each pair's
    /// set put on them, or taken off.</summary>
    private void KeptSyncFrame(double now) {
        KeptSyncGposeJust(now);
        if(keptSyncHeldTerritory != keptFluid.keptTerritory) {
            // (what's been cleaned off them here remembered: you may be back, and they never left)
            foreach(var (owner, h) in keptSyncHeld)
                if(h.Wiped != null || h.Seen.Count > 0)
                    keptSyncLeft[owner] = new KeptSyncHeld { Wiped = h.Wiped, WipedAt = h.WipedAt, StrandsTill = h.StrandsTill, WipedLeft = h.WipedLeft, WipedRight = h.WipedRight, Seen = h.Seen };
            keptSyncHeld.Clear();
            keptSyncLandedAt.Clear();
            foreach(var owner in keptSyncTouchedAt.Keys) if(!keptSyncLeft.ContainsKey(owner)) keptSyncTouchedAt.Remove(owner);   // (since that clean, wherever)
            keptSyncHeldTerritory = keptFluid.keptTerritory;
        }
        // yours: once a second - at once after it's wiped (cleaned this frame, or all of it gone some other way - run out,
        // given way: what was going out is done with)
        if(!keptSyncStale && keptSyncMine is { Pages.Length: > 0 } && Objects.LocalPlayer is { } me && !keptFluid.keptGroups.ContainsKey(KeptGroup.On(keptOwners.KeptOwnerOf(me.Address)))) {
            KeptSyncWiped();
        }
        if(!keptFluid.keptCleanSelfAsked && (keptSyncStale || now - keptSyncMadeAt >= 1.0)) {
            keptSyncMadeAt = now;
            if(KeptSyncWrite(now) is { } written) { keptSyncMine = written; keptSyncStale = false; }
        }
        while(keptSyncGot.TryDequeue(out var got)) {
            keptSyncHeld.TryGetValue(got.Owner, out var had);
            // (they cleaned themselves: theirs off them here, not again till something new comes)
            if(got.Set == null) {
                keptSyncLeft.Remove(got.Owner);
                if(had == null) continue;
                had.Cleaned = true;
                had.Wiped = null;   // (gone on their own screen: whatever comes now came since)
                had.WipedAt = had.StrandsTill = -1;
                had.Seen.Clear();
                var key = KeptGroup.On(got.Owner);
                keptFluid.keptGroups.TryGetValue(key, out var group);
                KeptSyncOff(had, key, group, "they cleaned themselves");
                continue;
            }
            if(got.Set.Territory != keptFluid.keptTerritory || got.Owner == 0) continue;   // (from the zone before)
            // (the same set again - they were out of sight: where they are now)
            if(had != null && had.Set.Version == got.Set.Version) { KeptSyncMoved(had, got.Actor); continue; }
            var past = had ?? keptSyncLeft.GetValueOrDefault(got.Owner);   // (what's been cleaned off them)
            keptSyncLeft.Remove(got.Owner);
            var written = got.Set.CameAt - KeptSyncSlack(got.Set);   // (at the soonest)
            // (one still waiting to go on - something landing on them: its wait goes on, not from the start; one with none on them, or cleaned off, wasn't)
            var held = keptSyncHeld[got.Owner] = new KeptSyncHeld { Actor = got.Actor, Set = got.Set, Placed = had?.Placed, GoneSince = had?.GoneSince ?? -1,
                HeldAt = had is { On: false, Cleaned: false } && had.Blobs + had.Strands > 0 ? had.HeldAt : now, Says = had?.Says ?? 0,
                Wiped = past?.Wiped, WipedAt = past == null || got.Set.Blobs + got.Set.Strands == 0 ? -1 : past.WipedAt,   // (none on them: what comes next is new)
                WipedLeft = past?.WipedLeft == got.Set.EyeLeft ? past.WipedLeft : 0f, WipedRight = past?.WipedRight == got.Set.EyeRight ? past.WipedRight : 0f,
                Seen = past?.Seen ?? new(), HitLeft = had?.HitLeft ?? -1, HitRight = had?.HitRight ?? -1, StrandsTill = past?.StrandsTill ?? -1,
                Blobs = got.Set.Blobs, Strands = got.Set.Strands };
            // (everything of theirs, put on here or not: too far off now, or under something worn by the time they're near)
            if(held.Seen.Count > KeptSyncSeenMost) held.Seen.Clear();
            held.Seen.UnionWith(got.Set.BlobsAre);
            held.Seen.UnionWith(got.Set.StrandsAre);
            // (an eye hit just before it was cleaned, and what they sent as it was hit only came now: that's been cleaned off too)
            if(past is { WipedAt: >= 0 and var wiped } && written <= wiped) {
                if(held.HitLeft >= 0 && held.HitLeft <= wiped && held.HitLeft > wiped - KeptSyncLocalLasts) held.WipedLeft = got.Set.EyeLeft;
                if(held.HitRight >= 0 && held.HitRight <= wiped && held.HitRight > wiped - KeptSyncLocalLasts) held.WipedRight = got.Set.EyeRight;
            }
            // (cleaned off here, and nothing on them since - only less of it now, or a set still on its way as it was cleaned
            // (written before it, nothing landed on them after): still off)
            if(held.Wiped != null && got.Set.Blobs + got.Set.Strands > 0) {
                var since = keptSyncTouchedAt.TryGetValue(got.Owner, out var first) && first <= got.Set.CameAt;
                if((since ? got.Set.CameAt : written) <= held.WipedAt) KeptSyncWipe(held, held.WipedAt);
                else {
                    if(!since && written <= held.StrandsTill) held.Wiped.UnionWith(got.Set.StrandsAre);   // (only settled there by now: from before it too)
                    held.Blobs = got.Set.BlobsAre.FindAll(x => !held.Wiped.Contains(x)).Count;
                    held.Strands = got.Set.StrandsAre.FindAll(x => !held.Wiped.Contains(x)).Count;
                    held.Cleaned = held.Blobs + held.Strands == 0 && held.EyeLeft <= 0 && held.EyeRight <= 0;   // (an eye hit since: on them, with nothing else)
                }
            }
        }
        if(keptSyncHeld.Count > 0) KeptSyncPut();
    }

    /// <summary>(The bone update) cleaned off them here: what they have now isn't put on them again, with their next sets
    /// neither - nor what was on them before and is under something worn now, once that's off.</summary>
    internal static void KeptSyncWipe(KeptSyncHeld h, double at) {
        h.WipedAt = at;
        if(h.Wiped is { Count: > KeptSyncSeenMost }) h.Wiped.Clear();
        (h.Wiped ??= new()).UnionWith(h.Set.BlobsAre);
        h.Wiped.UnionWith(h.Set.StrandsAre);
        h.Wiped.UnionWith(h.Seen);
        h.Seen.Clear();
        // (an eye hit since then, seen here before what landed on it settled: shut by that)
        (h.WipedLeft, h.WipedRight) = (h.HitLeft > at ? 0f : h.Set.EyeLeft, h.HitRight > at ? 0f : h.Set.EyeRight);
        h.Blobs = h.Strands = 0;
        h.Cleaned = h.EyeLeft <= 0 && h.EyeRight <= 0;
    }

    /// <summary>(The bone update) one of their eyes hit here: shut by that from now on, whatever was cleaned off it before.</summary>
    private void KeptSyncEyeHit(nint actor, int side) {
        var now = clock.Elapsed.TotalSeconds;
        foreach(var h in keptSyncHeld.Values)
            if(h.Actor == actor) { if(side == 0) (h.WipedLeft, h.HitLeft) = (0f, now); else (h.WipedRight, h.HitRight) = (0f, now); }
    }

    /// <summary>Each piece of a set, by where it is and its sizes (a strand: every point's - two on the same spots differ in
    /// those) - the same one again whatever its colour is by then, or what's worn over it.</summary>
    internal static (Vector3, Vector3, float, int) KeptSyncPiece(KeptBlob b) => (b.Anchor.Rest, b.Lay, b.Size, b.Streak.GetHashCode());

    internal static (Vector3, Vector3, float, int) KeptSyncPiece(KeptStrand s) {
        static Vector3 Spot(KeptPoint p) => p.State == 2 ? p.Anchor.Rest : p.At;
        var points = new HashCode();
        foreach(var p in s.P) { points.Add(p.State); points.Add(Spot(p)); points.Add(p.Width); }
        return (Spot(s.P[0]), Spot(s.P[s.Count - 1]), s.Spacing, points.ToHashCode());
    }

    /// <summary>(s: how long before its first page came a set can have been written)</summary>
    internal static double KeptSyncSlack(KeptSyncSet set) => 2 + KeptSyncPageEvery * Math.Max(set.Pages.Length, 1);

    /// <summary>(The bone update) all the kept cum about to go - theirs on again after. A Clean up (not cum off, the plugin
    /// off, a new zone, GPose or a clean in it): only what's come on them since.</summary>
    private void KeptSyncCleared(bool asked) {
        KeptSyncWiped();
        var cleanedUp = asked && CumOn && config.Enabled && !Client.IsGPosing && Client.TerritoryType == keptFluid.keptTerritory &&
            !KeptSyncGposeJust(clock.Elapsed.TotalSeconds);
        foreach(var h in keptSyncHeld.Values) h.On = h.EmptyDone = false;
        if(!cleanedUp) return;
        var now = clock.Elapsed.TotalSeconds;
        foreach(var (owner, h) in keptSyncHeld) {
            keptSyncTouchedAt.Remove(owner);
            if(KeptSyncComing(owner, h.Actor, now)) h.StrandsTill = now + KeptSyncStrandLate;   // (cleaned again meanwhile: still till then)
            KeptSyncWipe(h, now);
        }
        // (here, and their first set still on its way: what's in that was cleaned off as well)
        foreach(var (owner, actor, _) in keptSyncHere) {
            if(owner == 0 || actor == 0 || keptSyncHeld.ContainsKey(owner)) continue;
            keptSyncTouchedAt.Remove(owner);
            if(!keptSyncLeft.TryGetValue(owner, out var h)) keptSyncLeft[owner] = h = new KeptSyncHeld();
            h.WipedAt = now;
            if(KeptSyncComing(owner, actor, now)) h.StrandsTill = now + KeptSyncStrandLate;
            (h.Wiped ??= new()).UnionWith(h.Seen);
            h.Seen.Clear();
        }
    }

    private const double KeptSyncStrandLate = 7;   // (s: a strand's kept that long after it came out at the latest, half of that at the soonest - StepStrands)

    /// <summary>(The bone update) a strand on them or by them that isn't kept yet, or only just (it may hang on there a while
    /// longer): on their screen it's only sent once it is.</summary>
    private bool KeptSyncComing(uint owner, nint actor, double now) =>
        (keptFluid.keptGroups.TryGetValue(KeptGroup.On(owner), out var g) && g.Strands.Exists(s => s.SyncLocalAt >= 0 && now - s.SyncLocalAt < KeptSyncStrandLate / 2)) ||
        (actor != 0 && ObjectAlive(actor) && Root(actor, out var at, out _, out _) && Array.Exists(cumStrands, s => s.On &&
            Array.Exists(s.P, p => p.State == 2 ? p.Actor == actor : p.State == 1 && Vector3.Distance(p.At, at) < 2f)));

    /// <summary>(The bone update) something of the cum touched someone here: a set that comes after that may have it.</summary>
    private void KeptSyncTouched(nint actor) {
        if(actor != 0) KeptSyncTouched(keptOwners.KeptOwnerOf(actor));
    }

    private void KeptSyncTouched(uint owner) {
        if(owner != 0) keptSyncTouchedAt.TryAdd(owner, clock.Elapsed.TotalSeconds);
    }

    /// <summary>(The bone update) yours about to be wiped (cleaned, cleared): what was going out is done with - nothing
    /// goes till it's written out again.</summary>
    private void KeptSyncWiped() {
        keptSyncStale = true;
        keptSyncWipe++;
    }

    /// <summary>Into GPose or out of it just now (a couple of seconds) - its own clearing, not a Clean up.</summary>
    private bool KeptSyncGposeJust(double now) {
        if(Client.IsGPosing != keptSyncGposeWas) { keptSyncGposeWas = Client.IsGPosing; keptSyncGposeAt = now; }
        return now - keptSyncGposeAt < 2;
    }

    /// <summary>(The bone update) what lands on a pair here, kept: when noted (newer than their set: it goes on with it) -
    /// and while theirs is on them here, or they've none, gone after a while unless their next set has it too (it's theirs
    /// to say).</summary>
    private void KeptSyncLocal(uint owner, KeptBlob b) {
        if(owner == 0) return;
        KeptSyncTouched(owner);
        b.SyncLocalAt = keptSyncLandedAt[owner] = clock.Elapsed.TotalSeconds;
        if(keptSyncHeld.TryGetValue(owner, out var h) && KeptSyncLocalGoes(h)) b.ExpireAt = Math.Min(b.ExpireAt, b.SyncLocalAt + KeptSyncLocalLasts);
    }

    private void KeptSyncLocal(uint owner, KeptStrand s) {
        if(owner == 0) return;
        KeptSyncTouched(owner);
        s.SyncLocalAt = keptSyncLandedAt[owner] = clock.Elapsed.TotalSeconds;
        if(keptSyncHeld.TryGetValue(owner, out var h) && KeptSyncLocalGoes(h)) s.ExpireAt = Math.Min(s.ExpireAt, s.SyncLocalAt + KeptSyncLocalLasts);
    }

    internal static double KeptSyncLandedOf(object piece) => piece is KeptBlob b ? b.SyncLocalAt : piece is KeptStrand s ? s.SyncLocalAt : -1;

    // (only while they send - cum off there, GPose: their next set isn't coming)
    internal static bool KeptSyncLocalGoes(KeptSyncHeld h) => h.Here && h.Says != 0 && !h.RaceOff && (h.On || h.Cleaned || h.Set.Blobs + h.Set.Strands == 0);

    /// <summary>(The bone update) a held set's body somewhere else now (or not here): the eyes it shut on the one before let go.</summary>
    private void KeptSyncMoved(KeptSyncHeld h, nint to) {
        if(h.Actor == to) return;
        var was = h.Actor;
        if(was != 0 && (h.EmptyDone || h.On)) {
            ClearCumEyes(was);
            // (someone else of theirs there now, their eyes put on: theirs again)
            foreach(var other in keptSyncHeld.Values) if(other != h && other.Actor == was) { other.EmptyDone = false; other.EyesDue = true; }
        }
        h.EmptyDone = false;
        h.EyesDue = true;
        h.Actor = to;
    }

    /// <summary>(The bone update) each pair's set on them if it may be - the nearest first, as much as the kept cum's own
    /// most - else taken off.</summary>
    private void KeptSyncPut() {
        if(Objects.LocalPlayer is not { } self || !Root(self.Address, out var meAt, out _, out _)) return;
        // (GPose: its stand-ins would show up there as nameless actors)
        var may = config.Enabled && CumOn && !SelfLalafell && !Client.IsGPosing;
        var here = Environment.TickCount64 - Interlocked.Read(ref keptSyncHereAt) < 2000 ? keptSyncHere : Array.Empty<(uint Owner, nint Actor, int Says)>();
        var now = clock.Elapsed.TotalSeconds;
        var eyesAgain = config.CumEyeClose && !keptSyncEyesWas;   // (Cum on an eye just turned on: theirs as they are)
        keptSyncEyesWas = config.CumEyeClose;
        List<(uint Owner, KeptSyncHeld H, Vector3 At, float Far)>? near = null;
        foreach(var (owner, h) in keptSyncHeld) {
            var key = KeptGroup.On(owner);
            keptFluid.keptGroups.TryGetValue(key, out var group);
            // (gone from under it, not with everything else (KeptSyncCleared): cleaned off - only what's come on them since)
            if(h.On && group?.SentVersion != h.Set.Version) { h.On = false; if(h.SentCount > 0) { keptSyncTouchedAt.Remove(owner); KeptSyncWipe(h, now); } }
            if(h.Actor != 0 && (!ObjectAlive(h.Actor) || keptOwners.KeptOwnerOf(h.Actor) != owner)) { KeptSyncMoved(h, 0); KeptSyncOff(h, key, group, "gone from here"); group = null; }
            var listed = Array.Find(here, x => x.Owner == owner);
            var hereAt = listed.Actor;
            if(listed.Owner != 0) h.Says = listed.Says;
            if(hereAt != 0) h.GoneSince = -1; else if(h.GoneSince < 0) h.GoneSince = now;
            // (a moment's gap in who's here: not gone - walking with you as a copy: gone at once, their own body's hidden)
            var gone = hereAt == 0 && (listed.Owner != 0 || now - h.GoneSince > 1);
            // (back in sight: their body here again - the set they sent before put on again, if they say it's still theirs; else
            // their new one's coming)
            if(h.Actor == 0 && hereAt != 0 && h.Says == h.Set.Version && ObjectAlive(hereAt) && keptOwners.KeptOwnerOf(hereAt) == owner) KeptSyncMoved(h, hereAt);
            var at = Vector3.Zero;
            var body = h.Actor != 0 && keptOwners.KeptOwnBody(h.Actor) && !DrawnLalafell(h.Actor) && Root(h.Actor, out at, out _, out _);
            if(body) h.NoBodySince = -1; else if(h.NoBodySince < 0) h.NoBodySince = now;
            // (their body not to be had a few seconds - being drawn again (a sync plugin putting their looks on): left as it is,
            // not taken off and put on again)
            if(!body && h.On && h.Actor != 0 && !gone && may && !h.Cleaned && now - h.NoBodySince <= KeptSyncNoBodyMost) continue;
            // (not here now - out of sight, paused, not a pair any more, walking with you as a copy: off them till they are)
            var wasHere = h.Here;
            h.Here = !gone && may && body;
            if(!h.Here || h.Cleaned) {
                KeptSyncOff(h, key, group, h.Actor == 0 || gone ? "not a pair here now" : !may ? "cum not shown here now" : h.Cleaned ? "cleaned off" :
                    !keptOwners.KeptOwnBody(h.Actor) ? "not their own body here" : DrawnLalafell(h.Actor) ? "drawn as a Lalafell here" : "their body not here");
                if(wasHere && h.EmptyDone && h.Actor != 0) ClearCumEyes(h.Actor);   // (their eyes as they sent them: no more)
                h.EmptyDone = false;
                if(h.Here && h.Says != 0) KeptSyncEyesAged(h, now);   // (an eye hit here since)
                continue;
            }
            // (drawn here as another race than on their own screen: on all the same, each piece hidden till it's the same -
            // their body asked for again meanwhile, as it's wanted. Their race not known (their body never read): none)
            h.RaceOff = h.Set.Race != 0 && Skin(h.Actor) is { } cloud && cloud.Race != h.Set.Race;
            if(h.RaceOff && !h.RaceSaid) Log.Event("kept sync", $"{Who(h.Actor)}: drawn as another race here than on their screen - theirs hidden till it's the same");
            h.RaceSaid |= h.RaceOff;
            if(h.Set.Blobs + h.Set.Strands == 0) {
                // (none on them now: what they sent before taken off; their eyes as theirs are; what landed here meanwhile
                // gone after a while)
                KeptSyncOff(h, key, group, "none on them now");
                if(!h.EmptyDone || eyesAgain || h.EyesDue) {
                    h.EyesDue = false;
                    h.EmptyDone = true;
                    KeptSyncEyes(h.Actor, h.EyeLeft, h.EyeRight);
                    if(h.Says != 0) KeptSyncLocalExpire(key);   // (they send: what landed here is theirs to say)
                } else KeptSyncEyesAged(h, now);
                continue;
            }
            var far = Vector3.Distance(meAt, at);
            if(far > (h.On ? KeptSyncOffBeyond : KeptSyncPutWithin)) { KeptSyncOff(h, key, group, $"further than {(h.On ? KeptSyncOffBeyond : KeptSyncPutWithin):0} m"); continue; }
            if(h.On && (eyesAgain || h.EyesDue)) { h.EyesDue = false; KeptSyncEyes(h.Actor, h.EyeLeft, h.EyeRight); }
            else if(h.On) KeptSyncEyesAged(h, now);
            (near ??= new()).Add((owner, h, at, h.On ? far - 3f : far));   // (on already: kept a little longer than one coming)
        }
        if(near == null) return;
        near.Sort((a, b) => a.Far.CompareTo(b.Far));
        int blobs = 0, strands = 0;
        foreach(var (owner, h, at, _) in near) {
            var key = KeptGroup.On(owner);
            keptFluid.keptGroups.TryGetValue(key, out var group);
            // (more near you than the kept cum's own most: the further ones wait)
            if(blobs + h.Blobs > KeptBlobsMost || strands + h.Strands > KeptStrandsMost) { KeptSyncOff(h, key, group, "more near you than kept cum's most"); continue; }
            blobs += h.Blobs;
            strands += h.Strands;
            if(group?.SentVersion == h.Set.Version) h.On = true;   // (on them already)
            // (something landed on them here just now: their newer one waits till it's settled - put on once then, not with
            // every set while it's still coming)
            else if(keptSyncLandedAt.TryGetValue(owner, out var landed) && now - landed < KeptSyncSettle && now - h.HeldAt < KeptSyncSettleMost) continue;
            else KeptSyncOn(owner, h, key, at);
        }
    }

    /// <summary>(The bone update) a pair's set put on them: what this screen had on them let go of - theirs in its place.</summary>
    private void KeptSyncOn(uint owner, KeptSyncHeld h, string key, Vector3 at) {
        var blobs = new List<KeptBlob>();
        var strands = new List<KeptStrand>();
        var blobKeys = new List<string>();
        var strandKeys = new List<string>();
        foreach(var (looks, data) in h.Set.Pages) KeptSyncRead(data, looks, blobs, strands, blobKeys, strandKeys);   // (it read as it came in: it reads)
        // (cleaned off them here before: left off)
        var wiped = 0;
        if(h.Wiped is { Count: > 0 } off) {
            for(var i = blobs.Count - 1; i >= 0; i--) if(off.Contains(KeptSyncPiece(blobs[i]))) { blobs.RemoveAt(i); blobKeys.RemoveAt(i); wiped++; }
            for(var i = strands.Count - 1; i >= 0; i--) if(off.Contains(KeptSyncPiece(strands[i]))) { strands.RemoveAt(i); strandKeys.RemoveAt(i); wiped++; }
        }
        // (what's on them already, written the same - most of it, as a set grows: kept as it is, on this body already - only
        // what's new put on, a few points a frame: the rest doesn't blink)
        var before = keptFluid.keptGroups.TryGetValue(key, out var was) && was.SentVersion != 0 ? h.Placed : null;
        var placed = new Dictionary<string, object>();
        var same = 0;
        for(var i = 0; i < blobs.Count; i++) {
            if(before != null && before.Remove(blobKeys[i], out var old) && old is KeptBlob ob) { blobs[i] = ob; same++; }   // (each one once)
            placed.TryAdd(blobKeys[i], blobs[i]);
        }
        for(var i = 0; i < strands.Count; i++) {
            if(before != null && before.Remove(strandKeys[i], out var old) && old is KeptStrand os) { strands[i] = os; same++; }
            placed.TryAdd(strandKeys[i], strands[i]);
        }
        // (what landed here since a little before this set's first page came - it may not be in it, written out before that:
        // kept on with it. Landed after that page: as long as what lands on them lasts; just before: only till their next one)
        var now = clock.Elapsed.TotalSeconds;
        var pages = Math.Max(h.Set.Pages.Length, 1);
        var slack = KeptSyncSlack(h.Set);
        var carried = keptFluid.keptOrder.FindAll(e => e.Group == key && KeptSyncLandedOf(e.Item) > h.Set.CameAt - slack);
        // (lying on the floor: only near where they are - a world spot far off them is no spot of theirs)
        strands.RemoveAll(s => Array.Exists(s.P, p => p.State == 3 && Vector3.Distance(p.At, at) > 5f));
        if(keptFluid.keptGroups.Remove(key)) keptFluid.keptOrder.RemoveAll(e => e.Group == key);
        var g = keptFluid.KeptGroupFor(key, owner, at);
        g.SentVersion = h.Set.Version;
        // (not in keptOrder: a set has its own most, makes no one else's give way, and goes as a whole when their next one comes)
        foreach(var b in blobs) { b.Where = at; b.Race = h.Set.Race; g.Add(b); }
        foreach(var s in strands) { s.Where = at; s.Race = h.Set.Race; g.Add(s); }
        var shortly = now + 2 * KeptSyncPageEvery * pages + 3;
        foreach(var e in carried) {
            var landed = KeptSyncLandedOf(e.Item);
            var until = landed > h.Set.CameAt ? landed + KeptSyncLocalLasts : Math.Min(landed + KeptSyncLocalLasts, shortly);
            if(e.Item is KeptBlob b) { b.ExpireAt = Math.Min(b.ExpireAt, until); g.Add(b); }
            else if(e.Item is KeptStrand s) { s.ExpireAt = Math.Min(s.ExpireAt, until); g.Add(s); }
            keptFluid.keptOrder.Add(e);
        }
        // (their eyes as they sent them - an eye shut here by what landed since: still shut)
        var (left, right) = (h.EyeLeft, h.EyeRight);
        if(eyeCovers.TryGetValue(h.Actor, out var c) && now <= c.Until) {
            if(c.HitAt[0] > h.Set.CameAt - slack && now - c.HitAt[0] < KeptSyncLocalLasts) left = MathF.Max(left, c.Want[0]);
            if(c.HitAt[1] > h.Set.CameAt - slack && now - c.HitAt[1] < KeptSyncLocalLasts) right = MathF.Max(right, c.Want[1]);
        }
        KeptSyncEyes(h.Actor, left, right);
        h.On = true;
        h.EyesDue = false;
        h.SentCount = blobs.Count + strands.Count;
        h.Placed = placed;
        Log.Event("kept sync", $"{Who(h.Actor)}: their set {h.Set.Version} on them - {blobs.Count} blobs and {strands.Count} strands as they sent it ({same} on already, {carried.Count} of this screen's kept on, {wiped} cleaned off here before)");
    }

    /// <summary>(The bone update) what a pair sent taken off them here - with what landed here since it went on - their eyes
    /// open again. A group of this screen's own (nothing of theirs on it) stays as it is.</summary>
    private void KeptSyncOff(KeptSyncHeld h, string key, KeptGroup? group, string why) {
        h.On = false;
        if(group is not { SentVersion: not 0 }) return;
        keptFluid.keptGroups.Remove(key);
        keptFluid.keptOrder.RemoveAll(e => e.Group == key);
        h.Placed = null;
        if(h.Actor != 0) ClearCumEyes(h.Actor);
        Log.Event("kept sync", $"{(h.Actor != 0 && ObjectAlive(h.Actor) ? Who(h.Actor) : new Someone("a pair", "a pair"))}: theirs off them here ({new OurText(why)})");
    }

    /// <summary>(The bone update) what landed on a pair here and is kept: gone after a while, unless their next set has it.</summary>
    private void KeptSyncLocalExpire(string key) {
        var until = clock.Elapsed.TotalSeconds + KeptSyncLocalLasts;
        foreach(var (g, it) in keptFluid.keptOrder) {
            if(g != key) continue;
            if(it is KeptBlob b) b.ExpireAt = Math.Min(b.ExpireAt, until);
            else if(it is KeptStrand s) s.ExpireAt = Math.Min(s.ExpireAt, until);
        }
    }

    /// <summary>A pair's eyes, as shut as theirs are by it on their own screen (as far as Cum on an eye lets them here).</summary>
    private void KeptSyncEyes(nint actor, float left, float right) {
        if(left <= 0 && right <= 0) { ClearCumEyes(actor); return; }
        if(!config.CumEyeClose) return;
        if(!eyeCovers.TryGetValue(actor, out var c)) {
            if(eyeCovers.Count > 32) return;
            eyeCovers[actor] = c = new EyeCover();
        }
        c.Want[0] = left;
        c.Want[1] = right;
        c.Until = double.MaxValue;
    }

    /// <summary>(The bone update) an eye of a pair's shut here by what landed here: theirs again once that's had its time.</summary>
    private void KeptSyncEyesAged(KeptSyncHeld h, double now) {
        if(h.RaceOff || !eyeCovers.TryGetValue(h.Actor, out var c) || now > c.Until || now - Math.Max(c.HitAt[0], c.HitAt[1]) < KeptSyncLocalLasts) return;
        if(h.Cleaned) (h.WipedLeft, h.WipedRight) = (h.Set.EyeLeft, h.Set.EyeRight);   // (nothing new of theirs since: as it was cleaned)
        if(c.Want[0] != h.EyeLeft || c.Want[1] != h.EyeRight) KeptSyncEyes(h.Actor, h.EyeLeft, h.EyeRight);
    }

    /// <summary>What's on your own body as it's drawn now - only what's shown (on this reading, not hidden under something
    /// worn), the newest first if it's more than a set takes - written out in pages. Null: not now (your body being read,
    /// just read again and its pieces being put back on it; GPose).</summary>
    private KeptSyncOut? KeptSyncWrite(double now) {
        if(Client.IsGPosing || Objects.LocalPlayer is not { } self) return null;   // (GPose: what went before it stays with your pairs)
        var me = self.Address;
        keptFluid.keptGroups.TryGetValue(KeptGroup.On(keptOwners.KeptOwnerOf(me)), out var g);
        var cloud = Skin(me);
        var any = g != null && g.Blobs.Count + g.Strands.Count > 0;
        if(any) {
            if(cloud == null) return null;
            // (just read again - another outfit: its pieces being put back on it - a moment, as long as some still wait)
            if(cloud.Read != keptSyncReadWas) { keptSyncReadWas = cloud.Read; keptSyncReadAt = now; }
            if(now - keptSyncReadAt < 1.0) return null;
            if(now - keptSyncReadAt < 5.0 && (g!.Blobs.Exists(b => b.OnSkin && b.Read != cloud.Read) || g.Strands.Exists(s => s.Points != 0 && s.Read != cloud.Read))) return null;
        }
        var (eyeLeft, eyeRight) = eyeCovers.TryGetValue(me, out var eyes) && clock.Elapsed.TotalSeconds <= eyes.Until
            ? (KeptSyncEyeOut(eyes, 0), KeptSyncEyeOut(eyes, 1)) : (0, 0);
        var race = cloud?.Race ?? (ushort)0;
        var placed = 0;   // (on this reading and shown - one put back on it later, drawn only then: a change too)
        if(any && cloud != null) {
            foreach(var b in g!.Blobs) if(b.Read == cloud.Read && b.Vertex >= 0) placed++;
            foreach(var s in g.Strands) if(s.Read == cloud.Read) placed++;
        }
        // (nothing changed since it was last written - nothing come or gone, the body not read again: the same)
        var from = (any ? g : null, g?.Blobs.Count ?? 0, any && g!.Blobs.Count > 0 ? g.Blobs[0] : null, any && g!.Blobs.Count > 0 ? g.Blobs[^1] : null,
            g?.Strands.Count ?? 0, any && g!.Strands.Count > 0 ? g.Strands[0] : null, any && g!.Strands.Count > 0 ? g.Strands[^1] : null,
            cloud?.Read ?? -1, placed, eyeLeft, eyeRight, race, keptFluid.keptTerritory, keptSyncWipe);
        if(keptSyncMine is { } was && from == keptSyncWritten) return was;
        keptSyncWritten = from;
        // the pieces: the newest first (past a set's most, the oldest left out), as few looks as stand-ins - then oldest first again
        var pieces = new List<(string Look, byte[] Data)>();
        var looksUsed = new List<string>();
        int sentBlobs = 0, sentStrands = 0;
        if(any && cloud != null) {
            bool LookOk(string look) {
                if(looksUsed.Contains(look)) return true;
                if(looksUsed.Count >= FluidSlots.Kept.Length) return false;   // (more looks than stand-ins: not drawn anywhere)
                looksUsed.Add(look);
                return true;
            }
            for(var j = g!.Blobs.Count - 1; j >= 0 && sentBlobs < KeptSyncBlobsMost; j--) {
                var b = g.Blobs[j];
                if(!b.OnSkin || b.Read != cloud.Read || b.Vertex < 0 || !b.Anchor.Known || KeptSyncLookOut(b.Look) is not { } look || !LookOk(look)) continue;
                pieces.Add((look, KeptSyncBlobBytes(b, cloud)));
                sentBlobs++;
            }
            for(var j = g.Strands.Count - 1; j >= 0 && sentStrands < KeptSyncStrandsMost; j--) {
                var s = g.Strands[j];
                if(s.Points == 0 || s.Read != cloud.Read || KeptStrandLost(s) || KeptSyncLookOut(s.Look) is not { } look) continue;
                if(KeptSyncStrandBytes(s, cloud) is not { } data || !LookOk(look)) continue;
                pieces.Add((look, data));
                sentStrands++;
            }
            pieces.Reverse();
        }
        // pages: as many pieces as fit, each page with its own few looks. Which set it is: FNV-1a over all of it - the
        // same for the same cum (HashCode isn't, from one run to the next)
        var pages = new List<string>();
        var looks = new List<string[]>();
        var hash = 2166136261u;
        var i = 0;
        while(i < pieces.Count && pages.Count < KeptSyncPagesMost) {
            var pageLooks = new List<string>();
            var bytes = new MemoryStream();
            while(i < pieces.Count) {
                var (look, data) = pieces[i];
                var index = pageLooks.IndexOf(look);
                if(index < 0 && pageLooks.Count >= KeptSyncLooksMost) break;
                if(bytes.Length > 0 && bytes.Length + data.Length > KeptSyncPageBytes) break;
                if(index < 0) { index = pageLooks.Count; pageLooks.Add(look); }
                data[1] = (byte)index;   // (each piece's second byte: its look on this page)
                bytes.Write(data);
                i++;
            }
            var page = bytes.ToArray();
            foreach(var x in page) hash = (hash ^ x) * 16777619u;
            foreach(var l in pageLooks) foreach(var c in l) hash = (hash ^ c) * 16777619u;
            pages.Add(Convert.ToBase64String(page));
            looks.Add(pageLooks.ToArray());
        }
        foreach(var x in new[] { race, eyeLeft, eyeRight }) hash = (hash ^ (uint)x) * 16777619u;
        var version = (int)(hash & 0x7FFFFFFF);
        return new KeptSyncOut {
            Version = version == 0 ? 1 : version, Race = race, EyeLeft = eyeLeft, EyeRight = eyeRight, Territory = keptFluid.keptTerritory, Wipe = keptSyncWipe,
            Blobs = sentBlobs, Strands = sentStrands,
            Pages = pages.ToArray(), Looks = looks.ToArray(),
        };
    }

    /// <summary>How shut one of your eyes is, as it's sent (%) - hit again since it was last written out: a hair off what it was
    /// (never more than 4 %), so a pair who cleaned it off you on their screen sees there's something new on it.</summary>
    private int KeptSyncEyeOut(EyeCover eyes, int side) {
        ref var hit = ref keptSyncEyeHits[side];
        var shut = (int)MathF.Round(Math.Clamp(eyes.Want[side], 0f, 1f) * 100);
        if(eyes.HitAt[side] > hit.At) {
            hit = (eyes.HitAt[side], (hit.Step + 1) % 5, hit.Was);
            if(shut - hit.Step == hit.Was) hit.Step = (hit.Step + 1) % 5;   // (further shut by just that much: the same again)
        }
        return hit.Was = shut > 4 ? shut - hit.Step : shut;
    }

    /// <summary>A piece's look as it's sent - one of the cum's (none: yours) - null: not one of them.</summary>
    private string? KeptSyncLookOut(string? look) => KeptSyncLookIn(look ?? CumShotLook);

    /// <summary>A look as it came, the cum's own way of writing it - null: not one of the cum's.</summary>
    internal static string? KeptSyncLookIn(string? sent) {
        if(sent is not { Length: > 0 and < 48 }) return null;
        var type = TypePart(sent);
        if(type is not (CumShotType or CumSplatType) || SkinPart(sent) != "silver" || HandlePart(sent) is not { } colour) return null;
        return LookKey(type, "silver", colour);
    }

    /// <summary>Skin with nothing worn right over it now (on a screen where something is: hidden there, as it'd be here).</summary>
    internal static bool KeptSyncBare(SkinCloud cloud, KeptAnchor anchor) => anchor.OwnSkin && KeptWornAlong(cloud, anchor.Rest, anchor.Normal) == null;

    // (written little-endian, as BinaryWriter always does - and read so: the game runs on nothing else)
    internal static byte[] KeptSyncBlobBytes(KeptBlob b, SkinCloud cloud) {
        using var bytes = new MemoryStream();
        using var w = new BinaryWriter(bytes);
        var behind = b.BehindAnchor.Known && b.BehindVertex >= 0;
        w.Write((byte)1);
        w.Write((byte)0);   // (its look - set as the page is made)
        w.Write((byte)((b.Anchor.OwnSkin ? 1 : 0) | (behind ? 2 : 0) | (behind && b.BehindAnchor.OwnSkin ? 4 : 0) |
                       (KeptSyncBare(cloud, b.Anchor) ? 8 : 0) | (behind && KeptSyncBare(cloud, b.BehindAnchor) ? 16 : 0)));
        KeptSyncSpot(w, b.Anchor.Rest);
        KeptSyncWay(w, b.Anchor.Normal);
        w.Write((Half)KeptSyncFinite(b.Size));
        w.Write((Half)KeptSyncFinite(b.Streak));
        KeptSyncWay(w, b.Lay);
        if(behind) { KeptSyncSpot(w, b.BehindAnchor.Rest); KeptSyncWay(w, b.BehindAnchor.Normal); }
        w.Flush();
        return bytes.ToArray();
    }

    internal static byte[]? KeptSyncStrandBytes(KeptStrand s, SkinCloud cloud) {
        if(s.Count < 2 || s.Count > StrandPoints || s.P.Length < s.Count) return null;
        using var bytes = new MemoryStream();
        using var w = new BinaryWriter(bytes);
        w.Write((byte)2);
        w.Write((byte)0);
        w.Write((byte)s.Count);
        w.Write((Half)KeptSyncFinite(s.Spacing));
        for(var i = 0; i < s.Count; i++) {
            var p = s.P[i];
            w.Write((byte)p.State);
            w.Write((Half)KeptSyncFinite(p.Width));
            switch(p.State) {
                case 2:
                    if(!p.Anchor.Known) return null;
                    w.Write((byte)((p.Anchor.OwnSkin ? 1 : 0) | (KeptSyncBare(cloud, p.Anchor) ? 2 : 0)));
                    KeptSyncSpot(w, p.Anchor.Rest);
                    KeptSyncWay(w, p.Anchor.Normal);
                    break;
                case 3:
                    w.Write(KeptSyncFinite(p.At.X)); w.Write(KeptSyncFinite(p.At.Y)); w.Write(KeptSyncFinite(p.At.Z));
                    KeptSyncWay(w, p.Normal);
                    break;
                case 4:
                    if(p.From < 0 || p.From >= s.Count) return null;
                    w.Write((byte)p.From);
                    KeptSyncSpot(w, p.At);
                    break;
                default: return null;
            }
        }
        w.Flush();
        return bytes.ToArray();
    }

    internal static float KeptSyncFinite(float v) => float.IsFinite(v) ? v : 0f;

    /// <summary>A spot on the body at rest: three shorts, tenths of a millimetre.</summary>
    internal static void KeptSyncSpot(BinaryWriter w, Vector3 v) {
        static short Of(float f) => (short)Math.Clamp(MathF.Round(KeptSyncFinite(f) / KeptSyncUnit), short.MinValue, short.MaxValue);
        w.Write(Of(v.X)); w.Write(Of(v.Y)); w.Write(Of(v.Z));
    }

    /// <summary>A way it faces: three signed bytes.</summary>
    internal static void KeptSyncWay(BinaryWriter w, Vector3 v) {
        var n = v.LengthSquared() > 1e-10f && float.IsFinite(v.X + v.Y + v.Z) ? Vector3.Normalize(v) : Vector3.Zero;
        w.Write((sbyte)MathF.Round(n.X * 127f)); w.Write((sbyte)MathF.Round(n.Y * 127f)); w.Write((sbyte)MathF.Round(n.Z * 127f));
    }

    // ---------------------------------------------------------------- the UI

    /// <summary>(UI, with what you hold) the page of yours that's due now - nothing while it rests, or with no
    /// <paramref name="room"/> for it beside what you hold (tried again a moment later). Not one of the state's writers: a page isn't a
    /// change of what you hold (StateOut.cs).</summary>
    private string KeptSyncState(int room) {
        // (someone new near you - a pair here now, as the pairs list has it: round again - the one who just came has none of it)
        var near = new HashSet<string>();
        foreach(var uid in syncPeers.Keys) if(TryGetAuthorizedOwner(uid, out _)) near.Add(uid);
        foreach(var uid in near) if(keptSyncSeen.Add(uid)) { keptSyncAgain = true; keptSyncAgainWhy = "someone new near"; }
        keptSyncSeen.IntersectWith(near);
        // (cum off - or you a Lalafell: nothing said, what your pairs have on you stays as it is. Just wiped: written out
        // again first)
        if(!config.Enabled || !CumOn || SelfLalafell || keptSyncStale || keptFluid.CleanWaits || keptSyncMine is not { } mine) return string.Empty;
        if(mine.Territory != Client.TerritoryType) return string.Empty;   // (the zone before's: what's on you here once it's written out)
        var now = DateTime.UtcNow;
        var again = keptSyncAgain;
        keptSyncAgain = false;
        var sending = keptSyncSending;
        // (wiped since the one going out, or it's the zone before's: the new one at once - resting: a new one, or someone new)
        if(sending == null || sending.Wipe != mine.Wipe || sending.Territory != mine.Territory ||
           (keptSyncRoundsLeft <= 0 && (mine.Version != sending.Version || again))) {
            var why = sending == null ? "first" : sending.Wipe != mine.Wipe ? "wiped" : sending.Territory != mine.Territory ? "new zone" : mine.Version != sending.Version ? "changed" : keptSyncAgainWhy;
            keptSyncSending = sending = mine;
            keptSyncPage = 0;
            keptSyncRoundsLeft = KeptSyncRounds;
            keptSyncPageAt = now;
            keptSyncTurn++;
            Log.Event("kept sync", $"yours going out: set {mine.Version} - {mine.Blobs} blobs, {mine.Strands} strands, {mine.Pages.Length} pages ({new OurText(why)})");
        } else if(again) keptSyncRoundsLeft = Math.Max(keptSyncRoundsLeft, KeptSyncRounds);   // (come in partway round: one whole round after this one)
        if(keptSyncRoundsLeft <= 0) return string.Empty;
        // (the next page once this one's gone - or it's had no room beside what you hold for a good while: on without it)
        var waited = (now - keptSyncPageAt).TotalSeconds;
        if(waited >= KeptSyncPageEvery && (keptSyncIncluded == keptSyncTurn || waited >= KeptSyncPageGiveUp)) {
            if(keptSyncIncluded != keptSyncTurn && !keptSyncNoRoomSaid) {
                keptSyncNoRoomSaid = true;
                Log.Warning("[kept sync] no room for a page of the cum on you beside what you hold - gone on without it");
            }
            keptSyncPageAt = now;
            keptSyncTurn++;
            if(++keptSyncPage >= Math.Max(sending.Pages.Length, 1)) {
                keptSyncPage = 0;
                // (a round done, and it changed meanwhile: the new one from its first page - one changing all the time as it
                // went never got all the way round)
                if(mine.Version != sending.Version) {
                    keptSyncSending = sending = mine;
                    keptSyncRoundsLeft = KeptSyncRounds;
                    Log.Event("kept sync", $"yours going out: set {mine.Version} - {mine.Blobs} blobs, {mine.Strands} strands, {mine.Pages.Length} pages (changed)");
                }
                else if(--keptSyncRoundsLeft <= 0) return string.Empty;
            }
        }
        // (each page once: with the next state after it's turned to - not again with every other change that goes out
        // meanwhile, ten a second while hands move)
        if(keptSyncTurn == keptSyncIncluded || now < keptSyncHoldUntil) return string.Empty;
        var pages = sending.Pages.Length;
        var page = pages > 0 ? Math.Min(keptSyncPage, pages - 1) : 0;
        var text = new StringBuilder(",\"kcp\":[").Append(KeptSyncLayout).Append(',').Append(sending.Version);
        if(pages == 0) text.Append(",0,0");   // (none now)
        else text.Append(',').Append(page).Append(',').Append(pages);
        text.Append(',').Append(sending.Race).Append(',').Append(sending.EyeLeft).Append(',').Append(sending.EyeRight);
        if(pages > 0) {
            text.Append(",[");
            for(var l = 0; l < sending.Looks[page].Length; l++) text.Append(l > 0 ? ",\"" : "\"").Append(sending.Looks[page][l]).Append('"');
            text.Append("],\"").Append(sending.Pages[page]).Append('"');
        }
        var part = text.Append(']').ToString();
        if(part.Length > room) { keptSyncHoldUntil = now.AddSeconds(0.3); return string.Empty; }   // (too much with what you hold now)
        keptSyncIncluded = keptSyncTurn;
        keptSyncNoRoomSaid = false;
        return part;
    }

    /// <summary>(UI, with what you hold) which set of yours you have now (while it may go out) - and how often you've asked
    /// for theirs: each new one, your pairs near send theirs again.</summary>
    private string KeptSyncSaysState() {
        var text = string.Empty;
        if(config.Enabled && CumOn && !SelfLalafell && !keptSyncStale && keptSyncMine is { } mine && mine.Territory == Client.TerritoryType)
            text = $",\"kcv\":[{KeptSyncLayout},{(keptSyncSending is { } going && going.Wipe == mine.Wipe && going.Territory == mine.Territory ? going.Version : mine.Version)}]";
        return keptSyncAsk == 0 ? text : text + $",\"kcr\":{keptSyncAsk}";
    }

    /// <summary>(UI, a pair's state) a page of what's on them: kept till all of them are here - the whole set then kept on
    /// the pair, to be handed over (KeptSyncHandOver). Not sent: what's here stays as it is. They asked: yours again.</summary>
    private void ReceiveKeptSync(RemotePlayer remote, JsonElement d) {
        var k = remote.KeptIn ??= new KeptSyncIn();
        var asked = d.TryGetProperty("kcr", out var a) && a.NumInt32(out var count) ? count : 0;
        if(k.AskSeen >= 0 && asked != k.AskSeen) { keptSyncAgain = true; keptSyncAgainWhy = "asked"; }
        k.AskSeen = asked;
        // (they cleaned themselves - "cc", read just before: theirs off them here, the bone update, before any set after it)
        if(k.CleanSeen >= 0 && remote.CleanCount > k.CleanSeen) {
            if(k.HandedOwner != 0 && keptSyncGot.Count < 256) keptSyncGot.Enqueue((0, k.HandedOwner, null));   // (that many: nobody's taking them)
            k.Done = null;   // (what came in before it: from before the clean - not handed over after it)
            k.Got.Clear();
        }
        k.CleanSeen = remote.CleanCount;
        // (which one they have - written another way than this reads: as if they didn't say)
        k.Theirs = d.TryGetProperty("kcv", out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() >= 2 && v[0].NumInt32(out var said) &&
            said == KeptSyncLayout && v[1].NumInt32(out var theirs) ? theirs : 0;
        if(!d.TryGetProperty("kcp", out var kc) || kc.ValueKind != JsonValueKind.Array) return;
        // [how it's written, which set, page, pages, race, left eye, right eye - and with any pages: the page's looks, its pieces]
        var n = kc.GetArrayLength();
        if(n < 7 || !kc[0].NumInt32(out var layout) || layout != KeptSyncLayout) return;
        if(!kc[1].NumInt32(out var version) || !kc[2].NumInt32(out var page) || !kc[3].NumInt32(out var pages) || !kc[4].NumInt32(out var race) ||
           !kc[5].NumInt32(out var eyeLeft) || !kc[6].NumInt32(out var eyeRight) || race is < 0 or > ushort.MaxValue || pages is < 0 or > KeptSyncPagesMost) return;
        var territory = (uint)Client.TerritoryType;
        // (all of it here already: another round - what came of another one since (they went back to this) let go of)
        if(k.Done is { } done && done.Version == version && done.Territory == territory) { k.Got.Clear(); return; }
        var set = new KeptSyncSet { Version = version, Race = (ushort)race, EyeLeft = Math.Clamp(eyeLeft, 0, 100) / 100f, EyeRight = Math.Clamp(eyeRight, 0, 100) / 100f, Territory = territory };
        if(pages == 0) {
            set.CameAt = clock.Elapsed.TotalSeconds;
            k.Done = set;
            k.Got.Clear();
            Log.Event("kept sync", $"{Who(remote)}: their set {version} came in - none on them");
            return;
        }
        // (a page that doesn't read here: that set of theirs not asked for again)
        if(page < 0 || page >= pages || n < 9 || kc[7].ValueKind != JsonValueKind.Array || kc[8].ValueKind != JsonValueKind.String || kc[7].GetArrayLength() > KeptSyncLooksMost) { k.Unreadable = version; return; }
        var looks = new List<string>();
        foreach(var l in kc[7].EnumerateArray()) {
            if(l.ValueKind != JsonValueKind.String || KeptSyncLookIn(l.GetString()) is not { } look) { k.Unreadable = version; return; }
            looks.Add(look);
        }
        var text = kc[8].GetString();
        if(text == null || text.Length > 4000) { k.Unreadable = version; return; }
        var data = new byte[text.Length];
        if(!Convert.TryFromBase64String(text, data, out var length)) { k.Unreadable = version; return; }
        if(k.Version != version || k.Pages != pages || k.Territory != territory || k.Got.Count == 0) {
            if(k.Version != version || k.Pages != pages || k.Territory != territory) k.Got.Clear();
            if(k.Got.Count == 0) k.FirstAt = clock.Elapsed.TotalSeconds;
            k.Version = version; k.Pages = pages; k.Territory = territory;
        }
        k.Got[page] = (looks.ToArray(), data[..length]);
        if(k.Got.Count < pages) return;
        // (all of it here: read out once to see it reads, and how much is in it - read again as it's put on)
        var blobs = new List<KeptBlob>();
        var strands = new List<KeptStrand>();
        set.Pages = new (string[], byte[])[pages];
        for(var p = 0; p < pages; p++) {
            set.Pages[p] = k.Got[p];
            if(KeptSyncRead(k.Got[p].Data, k.Got[p].Looks, blobs, strands, null, null)) continue;
            Log.Warning($"[kept sync] {Who(remote)}: page {p + 1} of {pages} doesn't read - not taken");
            k.Got.Clear();
            k.Unreadable = version;
            return;
        }
        set.CameAt = k.FirstAt;
        set.BlobsAre = blobs.ConvertAll(KeptSyncPiece);
        set.StrandsAre = strands.ConvertAll(KeptSyncPiece);
        k.Done = set;
        k.Got.Clear();
        Log.Event("kept sync", $"{Who(remote)}: their set {version} came in whole - {set.Blobs} blobs, {set.Strands} strands, {pages} pages");
    }

    /// <summary>(UI, every frame, each pair - <paramref name="real"/> their own body here, 0: not here) their last whole set
    /// handed to the bone update - again each time they're back in sight. Here a while with nothing whole of theirs (or a
    /// newer one stuck partway): asked for, a few times.</summary>
    private void KeptSyncHandOver(RemotePlayer remote, nint real) {
        var k = remote.KeptIn;
        if(real == 0) {
            if(k != null) { k.HandedTo = 0; k.WantSince = default; }
            return;
        }
        k ??= remote.KeptIn = new KeptSyncIn();
        var territory = (uint)Client.TerritoryType;
        var set = k.Done is { } done && done.Territory == territory ? done : null;
        if(set == null) k.HandedTo = 0;   // (the zone before's: the one from here goes once it's whole)
        else if((k.HandedTo != real || k.HandedVersion != set.Version) && keptSyncGot.Count < 256) {   // (nobody taking them: later)
            k.HandedTo = real;
            k.HandedVersion = set.Version;
            k.HandedOwner = keptOwners.KeptOwnerOf(real);
            keptSyncGot.Enqueue((real, k.HandedOwner, set));
        }
        if(!config.Enabled || !CumOn) { k.WantSince = default; return; }   // (asked for only with cum on here)
        // (they say which one they have: that one here whole - nothing to ask. They don't say: an older plugin, cum off
        // there - nothing to ask either)
        if(k.Theirs == 0 || k.Theirs == k.Unreadable || set?.Version == k.Theirs) { k.WantSince = default; k.Asks = 0; return; }
        if(k.Theirs != k.AskedFor) { k.AskedFor = k.Theirs; k.Asks = 0; k.WantSince = default; }   // (a newer one of theirs: asked for afresh)
        if(SelfLalafell || Client.IsGPosing) return;   // (none of it shown here now)
        var coming = k.Got.Count > 0 && k.Territory == territory && k.Version == k.Theirs;
        var now = DateTime.UtcNow;
        if(k.WantSince == default) { k.WantSince = now; return; }
        var after = KeptSyncAskAfter + k.Asks * KeptSyncAskAgain + (coming ? k.Pages * KeptSyncPageEvery * KeptSyncRounds : 0);
        if(k.Asks < KeptSyncAsksMost && (now - k.WantSince).TotalSeconds > after && (now - keptSyncAskedAt).TotalSeconds > KeptSyncAskGap) {
            k.Asks++;
            keptSyncAsk++;
            keptSyncAskedAt = now;
            Log.Event("kept sync", $"asked {Who(real)} for their set {k.Theirs} ({k.Asks} of {KeptSyncAsksMost})");
        }
    }

    /// <summary>(UI, every frame) whose bodies here are a pair's now, as the pairs list has it (not only who's sent a state
    /// lately) - their own, not a copy walking with you - for the bone update: anyone else's set taken off them.</summary>
    private void KeptSyncHere() {
        var owners = new List<(uint Owner, nint Actor, int Says)>();
        // (walking with you as a copy: listed, but with no body of theirs to put it on - their own's hidden under the copy)
        foreach(var uid in syncPeers.Keys) {
            if(!TryGetAuthorizedOwner(uid, out var owner) || !ObjectAlive(owner)) continue;
            var says = remotes.TryGetValue(uid, out var remote) && remote.KeptIn is { } k ? k.Theirs : 0;
            owners.Add((keptOwners.KeptOwnerOf(owner), PairCopyOf(owner) == 0 ? owner : 0, says));
        }
        var was = keptSyncHere;
        if(owners.Count != was.Length || !owners.TrueForAll(o => Array.IndexOf(was, o) >= 0)) keptSyncHere = owners.ToArray();
        Interlocked.Exchange(ref keptSyncHereAt, Environment.TickCount64);
    }

    // ---------------------------------------------------------------- read out

    /// <summary>A page read out into kept pieces (put on this screen's reading of the body by their spot at rest) - and each
    /// one's key, how it was written (its look and bytes): the same piece in the next set known by it.</summary>
    internal static bool KeptSyncRead(byte[] data, string[] looks, List<KeptBlob> blobs, List<KeptStrand> strands, List<string>? blobKeys, List<string>? strandKeys) {
        var r = new KeptSyncReader(data);
        while(r.More) {
            var start = r.At;
            var kind = r.Byte();
            var lookIndex = r.Byte();
            if(!r.Ok || lookIndex >= looks.Length) return false;
            var look = looks[lookIndex];
            if(kind == 1) {
                var flags = r.Byte();
                var rest = r.Spot();
                var normal = r.Way();
                var size = Math.Clamp(r.Half(), 0f, 50f);
                var streak = Math.Clamp(r.Half(), 0f, 50f);
                var lay = r.Way();
                var b = new KeptBlob {
                    Look = look, OnSkin = true, Size = size, Streak = streak, Lay = lay, Read = -1,
                    Anchor = KeptSyncAnchor(rest, normal, (flags & 1) != 0, (flags & 8) != 0),
                };
                if((flags & 2) != 0) b.BehindAnchor = KeptSyncAnchor(r.Spot(), r.Way(), (flags & 4) != 0, (flags & 16) != 0);
                if(!r.Ok || !float.IsFinite(size + streak)) return false;
                if(blobs.Count < KeptSyncBlobsMost) { blobs.Add(b); blobKeys?.Add(KeptSyncKey(look, data, start, r.At)); }
            } else if(kind == 2) {
                var count = r.Byte();
                var spacing = r.Half();
                if(!r.Ok || count < 2 || count > StrandPoints || !float.IsFinite(spacing)) return false;
                var s = new KeptStrand { Look = look, Spacing = Math.Clamp(spacing, 0.01f, 0.1f), Count = count, P = new KeptPoint[count], Points = 1, Read = -1 };
                var onSkin = false;
                for(var i = 0; i < count; i++) {
                    var state = r.Byte();
                    var p = new KeptPoint { State = state, Width = Math.Clamp(r.Half(), 0f, 10f) };
                    switch(state) {
                        case 2:
                            var flags = r.Byte();
                            p.Anchor = KeptSyncAnchor(r.Spot(), r.Way(), (flags & 1) != 0, (flags & 2) != 0);
                            onSkin = true;
                            break;
                        case 3:
                            p.At = new Vector3(r.Float(), r.Float(), r.Float());
                            p.Normal = r.Way();
                            break;
                        case 4:
                            p.From = r.Byte();
                            p.At = r.Spot();
                            if(p.From >= count) return false;
                            break;
                        default: return false;
                    }
                    if(!r.Ok || !float.IsFinite(p.At.X + p.At.Y + p.At.Z + p.Width)) return false;
                    s.P[i] = p;
                }
                // (hanging off a point that isn't on the skin: it'd hang off nothing - that one strand not taken, the rest are)
                var hangsOffSkin = Array.TrueForAll(s.P, p => p.State != 4 || s.P[p.From].State == 2);
                if(onSkin && hangsOffSkin && strands.Count < KeptSyncStrandsMost) { strands.Add(s); strandKeys?.Add(KeptSyncKey(look, data, start, r.At)); }
            } else return false;
        }
        return r.Ok;
    }

    /// <summary>A sent spot at rest as a kept one: on any worn piece of theirs - skin bare there on their screen: hidden
    /// here under anything worn over it, as kept cum is; else shown as they show it (KeptPlace).</summary>
    internal static KeptAnchor KeptSyncAnchor(Vector3 rest, Vector3 normal, bool ownSkin, bool bare) =>
        new(true, rest, normal, ownSkin, 0, bare ? Array.Empty<int>() : null, Sent: true);

    /// <summary>A piece's key: its look and its bytes (its look's number on the page left out - another page, another number).</summary>
    internal static string KeptSyncKey(string look, byte[] data, int from, int to) => look + ":" + Convert.ToBase64String(data, from + 2, to - from - 2);

    internal sealed class KeptSyncReader(byte[] data) {
        private int at;
        public int At => at;
        public bool Ok { get; private set; } = true;
        public bool More => Ok && at < data.Length;
        private bool Has(int n) { if(at + n > data.Length) Ok = false; return Ok; }
        public byte Byte() => Has(1) ? data[at++] : (byte)0;
        public float Half() { if(!Has(2)) return 0f; var v = (float)BitConverter.ToHalf(data, at); at += 2; return v; }
        public float Float() { if(!Has(4)) return 0f; var v = BitConverter.ToSingle(data, at); at += 4; return v; }
        public Vector3 Spot() {
            if(!Has(6)) return Vector3.Zero;
            var v = new Vector3(BitConverter.ToInt16(data, at), BitConverter.ToInt16(data, at + 2), BitConverter.ToInt16(data, at + 4)) * KeptSyncUnit;
            at += 6;
            return v;
        }
        public Vector3 Way() {
            if(!Has(3)) return Vector3.Zero;
            var v = new Vector3((sbyte)data[at], (sbyte)data[at + 1], (sbyte)data[at + 2]) / 127f;
            at += 3;
            return v.LengthSquared() > 1e-6f ? Vector3.Normalize(v) : Vector3.Zero;
        }
    }
}
