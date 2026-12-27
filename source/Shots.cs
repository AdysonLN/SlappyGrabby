using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Runtime state of one flying, floor-settled, skin-stuck, or kept cum projectile piece.</summary>
internal sealed class ShotPiece {
    public int Stage;              // (0 free, 1 flying, 2 on the floor, 3 soaking away, 4 on someone's skin, 5 fading off it, 6 kept - CumKeep.cs)
    public nint OnActor;           // (on skin: whose, which of their skin points - and which way it lies, their model space)
    public int OnVertex = -1;
    public int OnRead;             // (the skin's reading that point is a number in - read again since: put back by OnAnchor)
    public KeptAnchor OnAnchor;    // (where it landed on the body at rest - CumKeep.cs)
    public int[] OnAround = Array.Empty<int>();   // (the skin points round it - their facing averaged: the skin's lie there, not one point's)
    public OwnPoint? OnOwn;        // (measured: right where it landed - gone by while the skin's reading is that one's, instead of OnVertex)
    public Vector3 OnLay;
    public Vector3 At, Speed, Lay;   // (Lay: which way it was going as it landed)
    public float Size, Stretch, Floor, Streak;
    public double Since;
    public nint From;              // (whose it is - shot out of whose tip)
}

/// <summary>Simulates and renders cum shot projectiles and multi-point strands emitted during climaxes for you and nearby pairs.</summary>
internal sealed partial class Shots(Scene scene, TestCopy copyForTests, Dictionary<string, RemotePlayer> remotes, CumGroup cumGroup,
    FluidLooks fluidLooks, KeptFluid keptFluid, FloorDebug floorDebug, ShotHits hits, CumAim cumAim, CumEyes eyes, PropModels propModels, Shots.Needs needs) {
    internal sealed class Needs {
        internal delegate bool TipOf(nint from, nint me, out Vector3 at, out Vector3 dir);
        internal required TipOf Tip { get; init; }
        internal required Func<nint?> SelfCopy { get; init; }
        internal required Action<List<nint>> AddComing { get; init; }
        internal required Func<bool> CumOn { get; init; }
        internal required Func<nint, int> CageSquirtMode { get; init; }
        internal required Func<nint, bool> Caged { get; init; }
    }

    private const int CumShotPieces = ShotPerStandIn * 2;
    private const double SettleFor = 12;   // (seconds after the last emission)
    private double climaxLastAt;
    private readonly Random climaxRandom = new();

    /// <summary>How long to keep stepping and holding the stand-ins, even between pulses.</summary>
    internal double Until { get; private set; }

    internal void ClimaxStarted(double at, bool mine) {
        var until = at + ClimaxLength + SettleFor;
        Until = mine ? until : Math.Max(Until, until);
    }

    /// <summary>How thick a rope or a loose drop is: somewhere between the two set, each its own.</summary>
    private float RopeThickness(CumStyle style) => style.RopeMin + (style.RopeMax - style.RopeMin) * (float)climaxRandom.NextDouble();

    /// <summary>How far this throb goes: somewhere between the two set (the nearer, the slower it comes out).</summary>
    private float ShotDistance(CumStyle style) => style.DistanceMin + (style.DistanceMax - style.DistanceMin) * (float)climaxRandom.NextDouble();

    /// <summary>Whose skin the shots can land on: yours, and your test copy - their skin read when it starts.</summary>
    internal nint[] ShotTargets() {
        var me = SelfActor()?.Address ?? 0;
        using var lent = Spare.List(out List<nint> list);
        list.Add(me);
        if(copyForTests.Address != 0) list.Add(copyForTests.Address);
        foreach(var actor in scene.Actors) list.Add(actor);
        // (GPose, posing as someone else: yourself there can be landed on too)
        if(Client.IsGPosing && needs.SelfCopy() is { } yourself && !list.Contains(yourself)) list.Add(yourself);
        foreach(var (from, on, _, _) in scene.Dps) {
            if(from != me && on != me) continue;
            if(from != 0 && !list.Contains(from)) list.Add(from);
            if(on != 0 && !list.Contains(on)) list.Add(on);
        }
        needs.AddComing(list);
        // (a hand stroking you, or yours stroking them: them too)
        foreach(var (from, on, _, _) in scene.Strokes) {
            if(from != me && on != me) continue;
            if(from != 0 && !list.Contains(from)) list.Add(from);
            if(on != 0 && !list.Contains(on)) list.Add(on);
        }
        // (and your pairs standing within 4 m of you - never anyone else: they've agreed to nothing)
        if(me != 0 && Root(me, out var mine, out _, out _))
            foreach(var remote in remotes.Values)
                if(remote.Owner != 0 && !list.Contains(remote.Owner) && Presence.Has(remote.Owner) && Root(remote.Owner, out var theirs, out _, out _) && Vector3.Distance(mine, theirs) <= CumPairsWithin)
                    list.Add(remote.Owner);
        // (your group - no DPS needed - and whoever a shot's aimed at: you, your copy, a pair)
        foreach(var grouped in cumGroup.Around) if(grouped != 0 && !list.Contains(grouped)) list.Add(grouped);
        cumAim.AddTargets(list);
        // (never on a Lalafell: nothing lands on one, nothing's aimed at one)
        // (nor on someone who's gone: their body isn't there to read)
        for(var i = list.Count - 1; i >= 0; i--) if(list[i] != 0 && (!Presence.Has(list[i]) || DrawnLalafell(list[i]))) list.RemoveAt(i);
        return hits.Targets(list);   // (never written into: given out again while it's the same ones - ShotsAt)
    }

    private const float CumPairsWithin = 4f;   // (m from you: pairs this near get cum on them)

    // (the loose drops still to come out this throb, each at its moment)
    private readonly List<(double At, float Speed, float Size, float Stretch, float Strength, nint From, Vector3 Aim)> shotsDue = new();
    // (each throb: the strand's length in pieces - 0 none - and the loose drops with it)
    private static readonly int[] ClimaxPulseStrand = { 6, 5, 4, 3, 0, 0 };
    private static readonly int[] ClimaxPulseDrops = { 2, 2, 1, 1, 2, 1 };
    private readonly ShotPiece[] shotPieces = MakeShotPieces();
    private static ShotPiece[] MakeShotPieces() { var a = new ShotPiece[CumShotPieces]; for(var i = 0; i < a.Length; i++) a[i] = new ShotPiece(); return a; }

    private readonly Dictionary<nint, (bool Known, Vector3 At, Vector3 Dir)> shooterTips = new();   // (this frame's)

    /// <summary>A shooter's tip this frame (worked out once a frame each): as its owner set it up - not known, as measured, else the shaft's end.</summary>
    private bool ShooterTip(nint from, nint me, out Vector3 at, out Vector3 dir) {
        if(from == 0) from = me;
        if(shooterTips.TryGetValue(from, out var known)) { at = known.At; dir = known.Dir; return known.Known; }
        var ok = needs.Tip(from, me, out at, out dir);
        shooterTips[from] = (ok, at, dir);
        return ok;
    }

    internal void ForgetGoneFluid(HashSet<nint> here) {
        foreach(var p in shotPieces)
            if(p.OnActor != 0 && !here.Contains(p.OnActor)) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; p.OnAround = Array.Empty<int>(); }
        foreach(var strand in cumStrands)
            if(strand.On) foreach(var p in strand.P) if(p.State == 2 && p.Actor != 0 && !here.Contains(p.Actor)) { strand.On = false; break; }
    }

    /// <summary>What's lying on them, kept or not, gone. 0: every piece, those in the air and still to come with it.</summary>
    internal void CleanShots(nint who) {
        if(who == 0) shotsDue.Clear();
        foreach(var p in shotPieces) {
            if(who == 0) p.OnAround = Array.Empty<int>();
            else if(p.OnActor != who || p.Stage is not (4 or 5 or 6)) continue;
            p.Stage = 0; p.OnActor = 0; p.OnVertex = -1;
        }
    }

    private readonly Dictionary<nint, bool> leftOutNow = new();

    /// <summary>(The bone update, before any of it's stepped, kept or drawn) someone drawn as a Lalafell now: what's on them and
    /// not kept yet let go at once - and the stand-ins it was on hidden, not only once they're let go (the ones still used are
    /// shown again as they're drawn). What's kept on them: KeptDrawing.</summary>
    private void DropLeftOut() {
        leftOutNow.Clear();
        var any = false;
        foreach(var p in shotPieces)
            if(p.Stage is 4 or 5 && Left(p.OnActor)) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; p.OnAround = Array.Empty<int>(); any = true; }
        foreach(var s in cumStrands)
            if(s.On && Array.Exists(s.P, x => x.State == 2 && Left(x.Actor))) { s.On = false; any = true; }
        if(!any || SelfActor() is not { } self) return;
        foreach(var slot in FluidSlots.Shots.Concat(FluidSlots.OthersShots)) propModels.Hide(self.Address, slot);

        // (each body looked up once - gone already: not touched)
        bool Left(nint actor) {
            if(actor == 0) return false;
            if(!leftOutNow.TryGetValue(actor, out var left)) leftOutNow[actor] = left = Presence.Has(actor) && KeptLeftOut(actor);
            return left;
        }
    }

    internal (double Now, float Dt) BeginFrame() {
        DropLeftOut();
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(climaxLastAt > 0 ? now - climaxLastAt : 0, 0, 0.05);
        climaxLastAt = now;
        return (now, dt);
    }

    internal void Restart() {
        // (the last shot's strands still settling: kept as they are, staying - not dropped for the new ones. Yours
        // only: someone else's are still flying)
        var mine = SelfActor()?.Address ?? 0;
        foreach(var strand in cumStrands) {
            if(strand.From != 0 && strand.From != mine) continue;
            if(strand.On && CumStays) keptFluid.KeepStrand(strand);
            strand.On = false;
        }
        shotsDue.RemoveAll(d => d.From == 0 || d.From == mine);
    }

    internal void ReleaseDrops(nint me, double now) {
        shooterTips.Clear();
        if(shotsDue.Count > 0) {
            for(var i = 0; i < shotsDue.Count;) {
                var due = shotsDue[i];
                if(now < due.At) { i++; continue; }
                if(!ShooterTip(due.From, me, out var tip, out var tipDir)) { if(!Presence.Has(due.From)) shotsDue.RemoveAt(i); else i++; continue; }
                shotsDue.RemoveAt(i);
                var style = fluidLooks.StyleOf(due.From);
                var thick = style.Thickness * (0.85f + 0.15f * style.Amount);
                var floorHere = CumFloor(tip, due.From != 0 ? due.From : me);
                var piece = FreeShotPiece();
                var jitter = Vector3.Normalize(new Vector3((float)climaxRandom.NextDouble() - 0.5f, (float)climaxRandom.NextDouble() - 0.5f, (float)climaxRandom.NextDouble() - 0.5f) + new Vector3(1e-4f));
                var way = SafeNormal(tipDir + due.Aim + jitter * (0.1f + 0.3f * style.Spread) + Vector3.UnitY * 0.12f, tipDir);
                // (aimed: thrown to land where you clicked - a little scatter left)
                var speedNow = due.Speed;
                if(cumAim.CumAimWay(due.From, me, tip, ref speedNow, out var aimedWay)) way = SafeNormal(aimedWay + (due.Aim + jitter * (0.1f + 0.3f * style.Spread)) * CumAim.CumAimSpread, aimedWay);
                piece.Stage = 1;
                piece.At = tip;
                piece.Speed = way * speedNow;
                piece.Size = due.Size * thick * RopeThickness(style) * (0.6f + 0.4f * due.Strength);
                piece.Stretch = due.Stretch;
                piece.Floor = floorHere;
                piece.From = due.From;
                piece.Since = now;
                piece.Streak = 1.1f + 0.5f * (float)climaxRandom.NextDouble();
            }
        }
    }

    internal void Step(nint me, double now, float dt, nint[] shotTargets) {
        StepStrands(me, now, dt, shotTargets);
        // a frame on for every piece
        foreach(var p in shotPieces) {
            switch(p.Stage) {
                case 1: {
                    p.Speed += new Vector3(0, -9.8f, 0) * dt;
                    var was = p.At;
                    p.At += p.Speed * dt;
                    // (onto someone's skin on the way: it sticks there - yours only once it's clear of the tip)
                    var shooter = p.From != 0 ? p.From : me;
                    // (out of a cage's hole: clear of the cage first - its bars and plate are around the hole)
                    var justOut = Array.IndexOf(shotTargets, shooter) >= 0 && ShooterTip(shooter, me, out var ownTip, out _) && Vector3.Distance(p.At, ownTip) < (needs.Caged(shooter) ? 0.1f : 0.035f);   // (just out of the tip: not yet - by distance, not time: pressed against you, it lands at once)
                    if(hits.ShotHit(shotTargets, shooter, justOut ? shooter : 0, was, p.At, 0.012f + 0.004f * p.Size, out var hit)) {
                        p.Stage = 4;
                        p.Since = now;
                        p.OnActor = hit.Actor;
                        eyes.CumEyeHit(hit.Actor, hit.At, hit.Own != null);
                        p.OnVertex = hit.Vertex;
                        p.OnRead = hit.Read;
                        p.OnAnchor = ShotHits.SkinAnchorOf(hit.Actor, hit.Read, hit.Vertex);
                        p.OnAround = SkinAround(hit.Actor, hit.Vertex);
                        p.OnOwn = hit.Own;
                        p.At = hit.At;
                        // (which way it lies: along the way it was going, flat to the skin - kept in their own space)
                        var slide = p.Speed - hit.Normal * Vector3.Dot(p.Speed, hit.Normal);
                        var lay = SafeNormal(slide, Vector3.Cross(hit.Normal, Vector3.UnitX));
                        p.OnLay = Root(hit.Actor, out _, out var tTurn, out _) ? Vector3.Transform(lay, Quaternion.Inverse(tTurn)) : lay;
                        break;
                    }
                    if(p.At.Y <= p.Floor + 0.001f || now - p.Since > 4) {
                        p.Lay = SafeNormal(new Vector3(p.Speed.X, 0, p.Speed.Z), Vector3.UnitZ);
                        p.At = new Vector3(p.At.X, p.Floor + 0.0012f, p.At.Z);
                        floorDebug.Landed("shot", p.At, p.Floor);
                        p.Stage = 2;
                        p.Since = now;
                    }
                    break;
                }
                case 4: {
                    // (the body read again since it landed - a new outfit: put back where it sat, or let go)
                    if(!ShotHits.SkinPointStill(p.OnActor, ref p.OnRead, ref p.OnVertex, ref p.OnAround, p.OnAnchor, ref p.OnOwn)) { p.Stage = 5; p.Since = now - 2; break; }
                    // (on skin: going with it - a while, then fading off; staying: kept)
                    if(hits.ShotOnSkin(p, out var skinAt, out _, out _)) p.At = skinAt;
                    if(CumStays && now - p.Since > 0.3 && keptFluid.KeepSkinBlob(p)) {
                        p.Stage = 6;
                        break;
                    }
                    if(now - p.Since > 7) { p.Stage = 5; p.Since = now; }
                    break;
                }
                case 5:
                    if(ShotHits.SkinPointStill(p.OnActor, ref p.OnRead, ref p.OnVertex, ref p.OnAround, p.OnAnchor, ref p.OnOwn) && hits.ShotOnSkin(p, out var fadingAt, out _, out _)) p.At = fadingAt;
                    if(now - p.Since > 2) { p.Stage = 0; p.OnActor = 0; p.OnVertex = -1; p.OnAround = Array.Empty<int>(); }
                    break;
                case 2: {
                    if(CumStays && now - p.Since > 0.4) {
                        keptFluid.KeepFloorBlob(p);
                        p.Stage = 6;
                        break;
                    }
                    if(now - p.Since > 2.6) { p.Stage = 3; p.Since = now; }
                    break;
                }
                case 3:
                    if(now - p.Since > 2.2) { p.Stage = 0; }
                    break;
            }
        }
        // (Customize+ & co: the bodies the shots land on compared, as we leave them, with how they're drawn - so their skin's
        // where their profile puts it, the copy's too, not just whoever a hand's on)
        foreach(var target in shotTargets) {
            if(target == 0) continue;
            RecordPre(target);
            ShotHits.ShotSoon(target);
            Follow(target);
        }
    }

    private bool AnyFlying => shotsDue.Count > 0 || Array.Exists(shotPieces, p => p.Stage is not (0 or 6)) || Array.Exists(cumStrands, x => x.On);

    internal bool SettlingOn(nint me) {
        foreach(var p in shotPieces) if(p.OnActor == me && p.Stage is 4 or 5) return true;
        return false;
    }

    /// <summary>(Dev) how many stand-in actors the cum has on screen now - and how many pieces they carry.</summary>
    internal void SayActors(PropModels propModels) {
        var (made, ready, shown, kept) = propModels.Liquids();
        var (flying, settling, strands) = Counts();
        Chat.Print($"[Slappy & Grabby] cum actors: {shown} shown ({ready} ready, {made} made - {kept} of them for what's kept). Pieces: {keptFluid.Count} kept, {flying} flying, {settling} settling, {strands} strands.");
    }

    internal (int Flying, int Settling, int Strands) Counts() {
        int flying = 0, settling = 0, strands = 0;
        foreach(var p in shotPieces) { if(p.Stage == 1) flying++; else if(p.Stage is 2 or 3 or 4 or 5) settling++; }
        foreach(var s in cumStrands) if(s.On) strands++;
        return (flying, settling, strands);
    }

    internal void Draw(nint me, double now, bool coming) {
        if(!coming && !AnyFlying) { Until = 0; return; }
        if(!Root(me, out var standFrom, out _, out _)) return;
        // (each look gets its own stand-ins, in its owner's colour)
        foreach(var one in fluidLooks.Live(me, shotPieces, cumStrands)) {
            for(var a = 0; a < one.Slots.Count; a++) {
                if(!propModels.StandInFor(me, one.Slots[a], one.Look, standFrom, 2f, CumSolid, out var stand, "ApplyClimax")) continue;
                for(var k = 0; k < ShotPerStandIn; k++) {
                    var i = a * ShotPerStandIn + k;
                    if(i >= one.Blobs.Count) { PutShotBone(stand, k, standFrom, Quaternion.Identity, new Vector3(0.0001f)); continue; }
                    PieceBone(one.Blobs[i], out var centre, out var turn, out var stretch);
                    PutShotBone(stand, k, centre, turn, stretch);
                }
                DrawStrandTubes(me, stand, one.Strands, a * StrandTubes, now, standFrom);
            }
        }

        void PieceBone(ShotPiece p, out Vector3 centre, out Quaternion turn, out Vector3 stretch) {
            switch(p.Stage) {
                case 1: {
                    var w = p.Size;
                    // (long along the way it goes)
                    var fast = p.Speed.Length();
                    turn = FromTo(Vector3.UnitY, SafeNormal(p.Speed, Vector3.UnitY));
                    stretch = new Vector3(w, w * (1f + (p.Stretch - 1f) * Math.Clamp(fast / 3f, 0.3f, 1f)), w);
                    centre = p.At;
                    break;
                }
                case 2:
                case 3: {
                    // (on the floor: spread out flat - soaking away after, down into it and smaller)
                    var gone = p.Stage == 3 ? Math.Min(1f, (float)(now - p.Since) / 2.2f) : 0f;
                    var grow = p.Stage == 2 ? Math.Min(1f, 0.3f + (float)(now - p.Since) / 0.35f) : 1f - 0.65f * gone;
                    var flat = p.Size * 0.1f * (1f - gone * 0.8f);
                    // (a splat, longer the way it was going)
                    var w = p.Size * 2.5f * grow;
                    turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(p.Lay.X, p.Lay.Z));
                    stretch = new Vector3(w, flat, w * p.Streak);
                    centre = p.At - Vector3.UnitY * (0.003f * gone);
                    break;
                }
                case 4:
                case 5: {
                    // (on someone's skin: flat to it, along the way it was going)
                    var gone = p.Stage == 5 ? Math.Min(1f, (float)(now - p.Since) / 2f) : 0f;
                    var grow = p.Stage == 4 ? Math.Min(1f, 0.4f + (float)(now - p.Since) / 0.25f) : 1f - 0.7f * gone;
                    if(!hits.ShotOnSkin(p, out var skinAt, out var skinNormal, out var bodyTurn)) { turn = Quaternion.Identity; stretch = new Vector3(0.0001f); centre = standFrom; break; }
                    var flat = p.Size * 0.09f * (1f - 0.8f * gone);
                    var w = p.Size * 1.35f * grow;
                    // (off the skin: by its own thickness, and by how far a flat piece this wide sinks into a curved
                    // surface at its edges - so it rests on the skin, not in it)
                    var halfWide = 0.005f * w;
                    var lift = 0.0012f + 0.005f * flat + halfWide * halfWide / (2f * 0.04f);
                    var along = Vector3.Transform(p.OnLay, bodyTurn);
                    var length = p.Size * 1.3f * grow * p.Streak;
                    // (a long splat sinks at its ends too)
                    var halfLong = 0.005f * length;
                    lift += halfLong * halfLong / (2f * 0.06f);
                    skinAt += skinNormal * lift;
                    along = SafeNormal(along - skinNormal * Vector3.Dot(along, skinNormal), Vector3.Cross(skinNormal, Vector3.UnitX));
                    // (its own axes: y out of the skin, z along it)
                    var across = Vector3.Cross(skinNormal, along);
                    turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, skinNormal.X, skinNormal.Y, skinNormal.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
                    stretch = new Vector3(w, flat, length);
                    centre = skinAt;
                    break;
                }
                default:
                    turn = Quaternion.Identity;
                    stretch = new Vector3(0.0001f);
                    centre = standFrom;
                    break;
            }
        }
    }

    /// <summary>One throb's shots (a strand, a few drops) out of <paramref name="from"/>'s tip - its own aim.</summary>
    internal void Emit(nint from, int pulse, double now) {
        if(!needs.CumOn()) return;   // (cum off: the throbs, nothing out)
        if(needs.CageSquirtMode(ShotHits.ShooterOf(from)) != 0) return;   // (in a cage set to squirt: no cum - it squirts instead, FluidTest.cs)
        var style = fluidLooks.StyleOf(from);
        var strength = ClimaxPulseStrength[pulse];
        var strandLength = ClimaxPulseStrand[pulse];
        var baseSpeed = (1.5f + 2.5f * strength) * ShotDistance(style);
        // (the strand: a rope of its own - CumStrands.cs)
        // (spread: each throb aimed a little off the tip's way - its own way each time, the weaker ones more)
        var spread = style.Spread;
        var aim = RandomUnit() * (0.05f + 0.35f * spread) * (1.2f - 0.4f * strength);
        // (how much: more blobs per throb, a second strand on the strong throbs, a strand on the weak ones too, thicker)
        var amount = style.Amount;
        if(strandLength == 0 && amount >= 1.4f && strength > 0.2f) strandLength = 3;
        // (ropes only - no droplets: every throb a rope, the weak ones short)
        if(!style.Droplets && strandLength == 0) strandLength = strength > 0.2f ? 3 : 2;
        if(amount < 0.6f && strength < 0.7f) strandLength = 0;
        if(strandLength > 0) StartStrand(Math.Min(strandLength, StrandPoints), baseSpeed, strength, now, aim, from);
        if(strandLength > 0 && amount >= 1.8f && strength >= 0.6f)
            StartStrand(Math.Min(strandLength, StrandPoints), baseSpeed * 0.9f, strength * 0.85f, now + 0.05, aim + RandomUnit() * 0.08f, from);
        var drops = !style.Droplets ? 0 : (int)MathF.Floor(ClimaxPulseDrops[pulse] * amount + (float)climaxRandom.NextDouble());
        for(var d = 0; d < drops; d++)
            shotsDue.Add((now + 0.03 + climaxRandom.NextDouble() * 0.12, baseSpeed * (0.55f + 0.35f * (float)climaxRandom.NextDouble()),
                0.7f + 0.6f * (float)climaxRandom.NextDouble(), 1.2f + 0.8f * (float)climaxRandom.NextDouble(), strength, from, aim));
    }

    /// <summary>The most anyone coming now wants.</summary>
    private float CumAmountMost() {
        using var lent = Spare.List(out List<nint> coming);
        needs.AddComing(coming);
        return fluidLooks.AmountMost(coming);
    }

    /// <summary>How many of the stand-in's blobs a shot may use - by the Amount: the rest stay folded away, hidden.</summary>
    private int ShotPiecesUsed => Math.Clamp((int)MathF.Round(32f * CumAmountMost()), 12, CumShotPieces);

    internal void Throw(nint pullGiver, Vector3 at, Vector3 speed, float thick, float floor, double now, Random pullRandom) {
        var p = FreeShotPiece();
        p.Stage = 1;
        p.From = pullGiver;   // (whose it is - a slot used before still had the last one's)
        p.At = at;
        p.Speed = speed;
        p.Size = thick * (0.45f + 0.35f * (float)pullRandom.NextDouble());
        p.Stretch = 1f;
        p.Floor = floor;
        p.Since = now;
        p.Streak = 1.1f + 0.5f * (float)pullRandom.NextDouble();
        Until = Math.Max(Until, now + SettleFor);
    }

    /// <summary>A piece free for the next shot - or, none free, the one that's lain on the floor the longest.</summary>
    private ShotPiece FreeShotPiece() {
        var oldest = -1;
        var kept = -1;
        var limit = ShotPiecesUsed;
        for(var i = 0; i < limit; i++) {
            var p = shotPieces[i];
            if(p.Stage == 0) { p.OnActor = 0; return p; }
            if(p.Stage == 6) { if(kept < 0 || p.Since < shotPieces[kept].Since) kept = i; continue; }   // (kept already)
            if(p.Stage >= 2 && (oldest < 0 || p.Since < shotPieces[oldest].Since)) oldest = i;   // (on the floor or on skin the longest)
        }
        var pick = kept >= 0 ? kept : oldest >= 0 ? oldest : climaxRandom.Next(limit);
        shotPieces[pick].OnActor = 0;   // (not on whoever it was on any more)
        return shotPieces[pick];
    }
}
