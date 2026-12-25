using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The climax's strands: each a rope of five points (Climax.cs shoots them, one throb a strand), drawn as one bendy tube
// (LeashFiles/m8146b0001_cumstrand.mdl - three tubes, each on five of the leash skeleton's bones; two stand-ins of it,
// so six strands at once). The points come out of the tip one right after another and fly on their own - tied to the
// ones each side at a set spacing, so the strand can't drift apart or bridge a gap: the first to touch skin is pinned
// there, the rest swing on round it and lay themselves down on the body one by one where they touch, as a wet string
// thrown at someone would; what's past an edge hangs from the last one pinned. On the floor: they lie where they fall.
public sealed partial class Plugin {
    internal const string CumStrandType = "cumstrand";
    // (the strands are on the same stand-ins as the blobs - the one cum model: 128 blobs on j_leash_00..127, then 24 flat
    // tubes of five bones each on j_leash_128..247)
    private static nint[] CumStrandSlots => CumShotSlots;
    private const int StrandTubes = 24, StrandBoneBase = ShotPerStandIn;
    private const int CumBones = ShotPerStandIn + StrandTubes * 5;
    private const int StrandPoints = 5, StrandsMost = 6;
    private const float StrandModelSpacing = 0.02f, StrandModelRadius = 0.0035f;
    private string CumStrandLook => CumShotLook;

    internal sealed class StrandPoint {
        public int State;              // (0 not out yet, 1 flying, 2 on skin, 3 on the floor)
        public double OutAt;
        public Vector3 At, Speed, Normal = Vector3.UnitY;
        public float Width;
        public nint Actor;
        public int Vertex = -1;
        public int Read;               // (on skin: the skin's reading that point is a number in)
        public KeptAnchor Anchor;      // (...and where it landed on the body at rest - CumKeep.cs)
        public int[] Around = Array.Empty<int>();
        public OwnPoint? Own;          // (measured: right where it landed - ShotPiece's OnOwn)
    }

    internal sealed class CumStrand {
        public bool On;
        public double Born;
        public int Count;
        public float Spacing, Floor, Strength;
        public nint From;              // (whose tip it comes out of)
        public Vector3 Aim, Wiggle;    // (its own aim off the tip's way - and which way it snakes as it comes out)
        public float WigglePhase;
        public readonly StrandPoint[] P = { new(), new(), new(), new(), new() };
    }

    private readonly CumStrand[] cumStrands = MakeCumStrands();
    internal static CumStrand[] MakeCumStrands() { var a = new CumStrand[StrandTubes * 2]; for(var i = 0; i < a.Length; i++) a[i] = new CumStrand(); return a; }
    /// <summary>How many strands at once - by the Amount (the stand-in has 12 tubes; the rest stay hidden).</summary>
    private int StrandsUsed => Math.Clamp((int)MathF.Round(6f * CumAmountMost()), 3, StrandTubes * 2);

    /// <summary>A strand out of the tip: its points one after another, the first fastest - each a little slower, so it
    /// draws out as it flies - thicker and thinner along it.</summary>
    private void StartStrand(int points, float speed, float strength, double now, Vector3 aim, nint from = 0) {
        // (a free one - or the oldest)
        CumStrand? strand = null;
        var used = StrandsUsed;
        for(var i = 0; i < used; i++) if(!cumStrands[i].On) { strand = cumStrands[i]; break; }
        if(strand == null) { strand = cumStrands[0]; for(var i = 0; i < used; i++) if(cumStrands[i].Born < strand.Born) strand = cumStrands[i]; }
        var style = CumStyleOf(from);
        var thick = style.Thickness * (0.85f + 0.15f * style.Amount) * RopeThickness(-1, style);
        strand.On = true;
        strand.From = from;
        strand.Born = now;
        strand.Count = Math.Clamp(points, 2, StrandPoints);
        strand.Strength = strength;
        strand.Spacing = Math.Clamp(speed * 0.022f * 1.15f, 0.018f, 0.07f);
        strand.Floor = float.NaN;
        // (spread: each strand snakes a little as it comes out - side to side, each its own way)
        var spread = style.Spread;
        strand.Aim = aim;
        strand.Wiggle = RandomUnit() * (0.06f + 0.16f * spread);
        strand.WigglePhase = (float)(climaxRandom.NextDouble() * Math.PI * 2);
        for(var i = 0; i < StrandPoints; i++) {
            var p = strand.P[i];
            p.State = 0;
            p.OutAt = now + i * 0.022;
            p.Speed = new Vector3(speed * (1f - 0.07f * i) * (0.97f + 0.06f * (float)climaxRandom.NextDouble()), 0, 0);   // (its speed - the way's set as it comes out)
            var middle = 1f - MathF.Abs(i - (strand.Count - 1) * 0.35f) / strand.Count;
            p.Width = (0.75f + 0.55f * middle) * (0.8f + 0.4f * (float)climaxRandom.NextDouble()) * thick * (0.65f + 0.35f * strength);
            p.Actor = 0; p.Vertex = -1; p.Around = Array.Empty<int>();
        }
    }

    /// <summary>A direction at random.</summary>
    private Vector3 RandomUnit() => Vector3.Normalize(new Vector3((float)climaxRandom.NextDouble() - 0.5f, (float)climaxRandom.NextDouble() - 0.5f, (float)climaxRandom.NextDouble() - 0.5f) + new Vector3(1e-4f));

    /// <summary>A skin point of someone's: where it is now and its facing (smoothed with the points round it) - world.
    /// <paramref name="own"/>: the place gone by instead, while it's one of this reading.</summary>
    private unsafe bool SkinSpotNow(nint actor, int vertex, int[] around, out Vector3 at, out Vector3 normal, out Quaternion rootTurn, OwnPoint? own = null) {
        at = normal = default; rootTurn = Quaternion.Identity;
        if(actor == 0 || !skins.TryGetValue(actor, out var cloud) || !cloud.Done || vertex < 0 || vertex >= cloud.Vertices.Count) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out rootTurn, out var rootScale)) return false;
        var body = BodyFor(actor);
        if(own != null && own.Read == cloud.Read && OwnPointNow(body, pose, cloud, own, out var ownAt, out var ownFacing)) {
            normal = SafeNormal(Vector3.Transform(ownFacing, rootTurn), Vector3.UnitY);
            at = rootAt + Vector3.Transform(ownAt * MathF.Max(rootScale.Y, 0.01f), rootTurn);
            return true;
        }
        if(!SkinPointNow(body, pose, cloud, cloud.Vertices[vertex], out var spot, out var facing)) return false;
        var smooth = facing;
        foreach(var other in around)
            if(other >= 0 && other < cloud.Vertices.Count && SkinPointNow(body, pose, cloud, cloud.Vertices[other], out _, out var otherFacing) && Vector3.Dot(otherFacing, facing) > 0.3f)
                smooth += otherFacing;
        normal = SafeNormal(Vector3.Transform(SafeNormal(smooth, facing), rootTurn), Vector3.UnitY);
        at = rootAt + Vector3.Transform(spot * MathF.Max(rootScale.Y, 0.01f), rootTurn);
        return true;
    }

    /// <summary>(The bone update) every strand a frame on: out of the tip, flying, tied together, pinned where it touches.</summary>
    private void StepStrands(nint me, double now, float dt, bool tipKnown, Vector3 tip, Vector3 tipDir) {
        if(dt <= 0) return;
        var gravity = new Vector3(0, -9.8f, 0);
        var targets = ShotTargets();
        foreach(var s in cumStrands) {
            if(!s.On) continue;
            var age = now - s.Born;
            if(age > 11) { s.On = false; continue; }
            // (a body under it read again since a point of it landed - a new outfit: those points put back where they
            // sat - one with no place on it, and the strand's let go)
            var lost = false;
            for(var i = 0; i < s.Count && !lost; i++) {
                var q = s.P[i];
                if(q.State == 2) lost = !SkinPointStill(q.Actor, ref q.Read, ref q.Vertex, ref q.Around, q.Anchor, ref q.Own);
            }
            if(lost) { s.On = false; continue; }
            // (staying: kept once it's all down - or, still hanging somewhere, after a while)
            if(CumStays && age > 3.5) {
                var settled = true;
                for(var i = 0; i < s.Count; i++) if(s.P[i].State is 0 or 1) settled = false;
                if(settled || age > 7) { KeepStrand(s); s.On = false; continue; }
            }
            // out of the tip, each at its moment - the way it comes out set then (the tip's way, a little scattered)
            // (whose tip: yours - or the one coming it's from)
            if(s.From != 0 && s.From != me) tipKnown = ShooterTip(s.From, me, out tip, out tipDir);
            else tipKnown = ShooterTip(me, me, out tip, out tipDir);
            for(var i = 0; i < s.Count; i++) {
                var p = s.P[i];
                if(p.State != 0) continue;
                if(!tipKnown) continue;
                p.At = tip;
                if(now < p.OutAt) continue;
                var jitter = Vector3.Normalize(new Vector3((float)climaxRandom.NextDouble() - 0.5f, (float)climaxRandom.NextDouble() - 0.5f, (float)climaxRandom.NextDouble() - 0.5f) + new Vector3(1e-4f));
                var spreadNow = CumStyleOf(s.From).Spread;
                var snake = s.Wiggle * MathF.Sin(s.WigglePhase + i * 1.3f);
                var strandSpeed = p.Speed.X;
                p.Speed = CumAimWay(s.From, me, tip, ref strandSpeed, out var aimedWay)
                    ? SafeNormal(aimedWay + (s.Aim + snake + jitter * (0.02f + 0.05f * spreadNow)) * CumAimSpread, aimedWay) * strandSpeed
                    : SafeNormal(tipDir + s.Aim + snake + jitter * (0.02f + 0.05f * spreadNow) + Vector3.UnitY * 0.12f, tipDir) * strandSpeed;
                p.State = 1;
                if(float.IsNaN(s.Floor)) {
                    var ground = Root(s.From != 0 ? s.From : me, out var rootAt, out _, out _) ? rootAt.Y : tip.Y - 1f;
                    s.Floor = CumFloor(tip, s.From != 0 ? s.From : me);
                }
            }
            // the pinned ones go with the skin they're on
            for(var i = 0; i < s.Count; i++) {
                var p = s.P[i];
                if(p.State != 2) continue;
                if(SkinSpotNow(p.Actor, p.Vertex, p.Around, out var at, out var normal, out _, p.Own)) {
                    p.Normal = normal;
                    p.At = at + normal * (StrandModelRadius * p.Width * 0.36f + 0.001f);
                }
            }
            // (one lying on the floor tied to one on skin that's moved off: lifted off the floor to hang - not stretched out)
            // (and on along the strand: one lifted pulls the next off the floor too, if it's too far from it - so a strand
            // never lies stretched between where it landed and something it's caught on: it hangs off that instead)
            for(var round = 0; round < s.Count; round++) {
                var any = false;
                for(var i = 0; i < s.Count; i++) {
                    var p = s.P[i];
                    if(p.State != 3) continue;
                    bool Far(int j) => j >= 0 && j < s.Count && s.P[j].State is 1 or 2 && Vector3.Distance(s.P[j].At, p.At) > s.Spacing * 1.6f;
                    if(Far(i - 1) || Far(i + 1)) { p.State = 1; p.Speed = Vector3.Zero; any = true; }
                }
                if(!any) break;
            }
            // the flying ones: gravity, tied to their neighbours, and onto skin / the floor where they touch it
            var before = new Vector3[s.Count];
            for(var i = 0; i < s.Count; i++) {
                var p = s.P[i];
                before[i] = p.At;
                if(p.State != 1) continue;
                p.Speed += gravity * dt;
                p.At += p.Speed * dt;
            }
            for(var pass = 0; pass < 4; pass++)
                for(var i = 0; i + 1 < s.Count; i++) {
                    StrandPoint a = s.P[i], b = s.P[i + 1];
                    if(a.State == 0 || b.State == 0) continue;
                    var gap = b.At - a.At;
                    var far = gap.Length();
                    if(far <= s.Spacing || far < 1e-6f) continue;
                    var fix = gap / far * (far - s.Spacing);
                    var aFree = a.State == 1;
                    var bFree = b.State == 1;
                    if(aFree && bFree) { a.At += fix * 0.5f; b.At -= fix * 0.5f; }
                    else if(aFree) a.At += fix;
                    else if(bFree) b.At -= fix;
                }
            for(var i = 0; i < s.Count; i++) {
                var p = s.P[i];
                if(p.State != 1) continue;
                // (onto someone's skin on the way - yours once it's clear of the tip)
                var shooter = s.From != 0 ? s.From : me;
                if(ShotHit(targets, shooter, tipKnown && Vector3.Distance(p.At, tip) < 0.035f ? shooter : 0, before[i], p.At, StrandModelRadius * p.Width + 0.006f, out var hit)) {
                    p.State = 2;
                    p.Actor = hit.Actor;
                    CumEyeHit(hit.Actor, hit.At, hit.Own != null);
                    p.Vertex = hit.Vertex;
                    p.Read = hit.Read;
                    p.Anchor = SkinAnchorOf(hit.Actor, hit.Read, hit.Vertex);
                    p.Around = SkinAround(hit.Actor, hit.Vertex);
                    p.Own = hit.Own;
                    p.Normal = hit.Normal;
                    p.At = hit.At + hit.Normal * (StrandModelRadius * p.Width * 0.36f + 0.001f);
                    p.Speed = Vector3.Zero;
                    continue;
                }
                // (the floor)
                if(!float.IsNaN(s.Floor) && p.At.Y <= s.Floor + StrandModelRadius * p.Width) {
                    p.State = 3;
                    p.At = new Vector3(p.At.X, s.Floor + StrandModelRadius * p.Width * 0.38f, p.At.Z);
                    if(floorDebugOn) floorLandings.Enqueue(("rope", p.At, s.Floor));
                    p.Normal = Vector3.UnitY;
                    p.Speed = Vector3.Zero;
                    continue;
                }
                // (how fast it went, after being pulled by its neighbours - a little damped, so a hanging end settles)
                p.Speed = (p.At - before[i]) / dt * 0.985f;
                if(now - p.OutAt > 5) p.Speed *= 0.9f;
            }
        }
    }

    /// <summary>(The bone update) these strands (from <paramref name="first"/> on - six of them) onto a stand-in's tubes:
    /// each bone on its point, turned along the strand; the tubes with none folded away at <paramref name="foldAt"/>.</summary>
    private unsafe void DrawStrandTubes(nint me, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Vector3 standAt, Quaternion toModel, float standScale,
                                        List<CumStrand> strands, int first, double now, Vector3 foldAt) {
        for(var tube = 0; tube < StrandTubes; tube++) {
            var index = first + tube;
            var s = index < strands.Count ? strands[index] : null;
            if(s == null || !s.On) { for(var k = 0; k < StrandPoints; k++) PutStrandBone(pose, tube * 5 + k, standAt, toModel, standScale, foldAt, Quaternion.Identity, 0.0001f, k); continue; }
            ShooterTip(s.From != 0 ? s.From : me, me, out var tip, out var tipDir);
            var age = now - s.Born;
            var fade = age > 9 ? Math.Max(0f, 1f - (float)(age - 9) / 2f) : 1f;
            // (the last point out: where the ones not out yet - and past its end - are folded away)
            var last = -1;
            for(var i = 0; i < s.Count; i++) if(s.P[i].State != 0) last = i;
            for(var k = 0; k < StrandPoints; k++) {
                var bone = tube * 5 + k;
                if(last < 0) { PutStrandBone(pose, bone, standAt, toModel, standScale, tip, Quaternion.Identity, 0.0001f, k); continue; }
                var i = Math.Min(k, last);
                var p = s.P[i];
                var isOut = k <= last;
                // (along the strand there: from the point before to the one after)
                var from = s.P[Math.Max(i - 1, 0)].At;
                var to = s.P[Math.Min(i + 1, last)].At;
                var along = to - from;
                if(along.LengthSquared() < 1e-10f) along = p.State == 1 && p.Speed.LengthSquared() > 1e-8f ? -p.Speed : -tipDir;
                along = SafeNormal(along, Vector3.UnitZ);
                var up = p.State is 2 or 3 ? p.Normal : Vector3.UnitY;
                up = up - along * Vector3.Dot(up, along);
                if(up.LengthSquared() < 1e-6f) up = Vector3.Cross(along, Vector3.UnitX);
                up = Vector3.Normalize(up);
                var across = Vector3.Cross(up, along);
                var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
                var grow = isOut ? MathF.Max(p.Width * fade, 0.0001f) : 0.0001f;
                PutStrandBone(pose, bone, standAt, toModel, standScale, p.At, turn, grow, k);
            }
        }
    }

    /// <summary>One strand bone: the tube's ring for it (z = its place along the model times the spacing) on the point, turned
    /// as given, as thick as given (the model's tube round the origin - the bone put back by its rest offset).</summary>
    internal static unsafe void PutStrandBone(hkaPose* pose, int bone, Vector3 standAt, Quaternion toModel, float standScale, Vector3 point, Quaternion turn, float grow, int ring) {
        var index = LeashBoneN(pose, StrandBoneBase + bone);
        var b = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(b == null) return;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        // (the model's origin, so its ring k lands on the point)
        var at = point - Vector3.Transform(new Vector3(0, 0, ring * StrandModelSpacing) * grow, turn);
        var world = at + Vector3.Transform(boneRest * grow, turn);
        var tr = Vector3.Transform(world - standAt, toModel) / standScale;
        var q = Quaternion.Normalize(toModel * turn * boneRestTurn);
        if(!float.IsFinite(tr.X + tr.Y + tr.Z + q.W)) return;
        b->Translation.X = tr.X; b->Translation.Y = tr.Y; b->Translation.Z = tr.Z; b->Translation.W = 1;
        b->Rotation.X = q.X; b->Rotation.Y = q.Y; b->Rotation.Z = q.Z; b->Rotation.W = q.W;
        b->Scale.X = b->Scale.Y = b->Scale.Z = grow / standScale; b->Scale.W = 1;
    }
}
