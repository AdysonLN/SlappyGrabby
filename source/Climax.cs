using System;
using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// Climax (a test - stroking yourself for now): while your own hand strokes your own shaft, a round pink heart shows on
// your screen (dragged: moved - kept where it's left). Clicked: the hand stops at the base, the shaft throbs a few
// times, and with each throb it shoots - pieces of its own (LeashFiles/m8146b0001_cumshot.mdl: sixteen blobs, each on
// one of the leash skeleton's bones; two stand-ins of it, so thirty-two) flying from the tip's opening (where it is: set
// in the Cum settings, with a marker to see it by), stretched along the way they fly, landing on the floor (the game's
// own ground, as the chains find it), spreading flat there, then soaking away. On your screen only.
public sealed partial class Plugin {
    internal const string CumShotType = "cumshot";
    // (the live shot's stand-ins: each 128 blobs and 24 strands - the one cum model, four meshes of it (a mesh is skinned
    // to 64 bones at most); the second only if more than one holds is out)
    private static readonly nint[] CumShotSlots = { 8, 9 };
    private const int ShotPerStandIn = 128;
    internal const string CumSplatType = "cumsplat";   // (the other look: gobs with fingers, thrown-off droplets, uneven ropes - the same bones)
    private const int CumShotPieces = ShotPerStandIn * 2;
    private string CumShotLook => LookKey(config.CumSplats ? CumSplatType : CumShotType, "silver", config.CumColor);
    internal static bool CumType(string type) => type == DripType || type == CumShotType || type == CumSplatType || type == CumStrandType || type == SquirtType || type == MilkType || type == DroolType;
    internal static bool CumBigType(string type) => type == CumShotType || type == CumSplatType || type == SquirtType || type == MilkType || type == DroolType;   // (on the cum skeleton: all its bones)

    private double climaxAt = -100;
    private const double ClimaxLength = 4.2;
    private static readonly double[] ClimaxPulses = { 0.3, 1.0, 1.68, 2.32, 2.95, 3.55 };   // (a little more time between the shots - each its own throb)
    private static readonly float[] ClimaxPulseStrength = { 1f, 0.85f, 0.62f, 0.42f, 0.28f, 0.16f };
    private int climaxPulseNext;
    private Vector3 pulseAim;   // (this throb's aim off the tip's way - its drops go roughly that way too)
    private double climaxLastAt;
    private double cumShotUntil;
    private readonly Random climaxRandom = new();

    internal bool ClimaxOn => clock.Elapsed.TotalSeconds - climaxAt < ClimaxLength;
    /// <summary>The hand held at the base: while it lasts, and a moment after.</summary>
    private bool ClimaxHoldsHand => cumSource == 0 && clock.Elapsed.TotalSeconds - climaxAt < ClimaxLength + 0.4;

    // a flood (Cum settings, /slappy flood): the same shots, pushed out of a hole instead - slower, heavier, more of it,
    // running out in waves; no shaft to throb
    private int cumSource;   // (0 the shaft's tip, 1 the pussy, 2 the anus)
    private static readonly double[] FloodPulses = { 0.1, 0.45, 0.8, 1.1, 1.4, 1.7, 2.0, 2.3, 2.6, 2.9 };
    private static readonly float[] FloodPulseStrength = { 1f, 0.9f, 0.8f, 0.7f, 0.6f, 0.5f, 0.4f, 0.32f, 0.25f, 0.18f };
    private static readonly int[] FloodPulseStrand = { 5, 4, 0, 4, 3, 0, 3, 0, 2, 0 };
    private static readonly int[] FloodPulseDrops = { 4, 4, 3, 3, 3, 2, 2, 2, 1, 1 };
    /// <summary>How thick a rope is: somewhere between the two set - one rope's pieces all alike (picked by its number),
    /// a loose drop its own.</summary>
    private float RopeThickness(int rope, CumStyle? style = null) {
        style ??= MyCumStyle();
        var lo = style.RopeMin;
        var hi = style.RopeMax;
        var r = rope < 0 ? (float)climaxRandom.NextDouble() : (MathF.Sin(rope * 12.9898f + 4.1f) * 43758.547f) % 1f;
        return lo + (hi - lo) * MathF.Abs(r);
    }

    /// <summary>How far this throb goes: somewhere between the two set (the nearer, the slower it comes out).</summary>
    private float ShotDistance(CumStyle? style = null) {
        style ??= MyCumStyle();
        return style.DistanceMin + (style.DistanceMax - style.DistanceMin) * (float)climaxRandom.NextDouble();
    }

    /// <summary>Where the shots come out (world) and which way: the shaft's tip - or, flooding, the hole's opening, out
    /// of it and a little down.</summary>
    private bool EmitterWorld(nint me, out Vector3 at, out Vector3 dir) {
        if(cumSource == 0) return PenisTipWorld(me, true, out at, out dir);
        at = dir = default;
        var hole = cumSource - 1;
        if(MyHole(hole) is not { Set: true } h || !DpsHoleWorld(me, hole, h, out var opening, out var way)) return false;
        var outward = SafeNormal(-way, -Vector3.UnitY);
        at = opening + outward * 0.006f;
        dir = SafeNormal(outward + new Vector3(0, -0.45f, 0), outward);
        return true;
    }

    internal sealed class ShotPiece {
        public int Stage;              // (0 free, 1 flying, 2 on the floor, 3 soaking away, 4 on someone's skin, 5 fading off it, 6 kept - CumKeep.cs)
        public int WasStage;           // (kept: where it was - 2 the floor, 4 skin - for the one ahead of it to line up to)
        public nint OnActor;           // (on skin: whose, which of their skin points - and which way it lies, their model space)
        public int OnVertex = -1;
        public int OnRead;             // (the skin's reading that point is a number in - read again since: put back by OnAnchor)
        public KeptAnchor OnAnchor;    // (where it landed on the body at rest - CumKeep.cs)
        public int[] OnAround = Array.Empty<int>();   // (the skin points round it - their facing averaged: the skin's lie there, not one point's)
        public OwnPoint? OnOwn;        // (measured: right where it landed - gone by while the skin's reading is that one's, instead of OnVertex)
        public Vector3 OnLay;
        public Vector3 At, Speed, Lay;   // (Lay: which way it was going as it landed - a strand's piece lands as a streak)
        public float Size, Stretch, Floor, Streak;
        public double Since;
        public int Strand = -1, Next = -1;   // (part of a strand: its id, and the piece behind it in it)
        public nint From;              // (whose it is - shot out of whose tip)
    }

    /// <summary>Whose skin the shots can land on: yours, and your test copy - their skin read when it starts.</summary>
    private nint[] ShotTargets() {
        var me = SelfActor()?.Address ?? 0;
        var list = new List<nint> { me };
        if(testClone != 0) list.Add(testClone);
        foreach(var actor in actorAddresses) list.Add(actor);
        // (GPose, posing as someone else: yourself there can be landed on too)
        if(Client.IsGPosing && GposeSelfCopy() is { } yourself && !list.Contains(yourself.Address)) list.Add(yourself.Address);
        foreach(var (from, on, _, _) in dpsNow) {
            if(from != me && on != me) continue;
            if(from != 0 && !list.Contains(from)) list.Add(from);
            if(on != 0 && !list.Contains(on)) list.Add(on);
        }
        foreach(var o in otherClimaxes) if(!list.Contains(o.Actor)) list.Add(o.Actor);
        // (a hand stroking you, or yours stroking them: them too)
        foreach(var (from, on, _, _) in handStrokesNow) {
            if(from != me && on != me) continue;
            if(from != 0 && !list.Contains(from)) list.Add(from);
            if(on != 0 && !list.Contains(on)) list.Add(on);
        }
        // (and your pairs standing within 4 m of you - never anyone else: they've agreed to nothing)
        if(me != 0 && Root(me, out var mine, out _, out _))
            foreach(var remote in remotes.Values)
                if(remote.Owner != 0 && !list.Contains(remote.Owner) && ObjectAlive(remote.Owner) && Root(remote.Owner, out var theirs, out _, out _) && Vector3.Distance(mine, theirs) <= CumPairsWithin)
                    list.Add(remote.Owner);
        // (your group - no DPS needed - and whoever a shot's aimed at: you, your copy, a pair)
        foreach(var grouped in cumGroupActors) if(grouped != 0 && !list.Contains(grouped)) list.Add(grouped);
        if(!cumAims.IsEmpty)
            foreach(var aim in cumAims.Values)
                if(aim.Actor != 0 && !list.Contains(aim.Actor) && ObjectAlive(aim.Actor) && (LocalOne(aim.Actor) || RemoteFor(aim.Actor) != null)) list.Add(aim.Actor);
        // (never on a Lalafell: nothing lands on one, nothing's aimed at one)
        // (nor on someone who's gone: their body isn't there to read)
        list.RemoveAll(a => a != 0 && (!ObjectAlive(a) || DrawnLalafell(a)));
        return list.ToArray();
    }

    private const float CumPairsWithin = 4f;   // (m from you: pairs this near get cum on them)

    /// <summary>A piece's path this frame against someone's skin: the skin point it hits (the nearest to the path, facing
    /// it, near enough) - its world spot and facing. Only the skin's patches near the path are looked through.</summary>
    private unsafe bool ShotHitSkin(nint actor, Vector3 from, Vector3 to, float reach, bool self, out int vertex, out Vector3 at, out Vector3 normal, out int read, out float along) {
        vertex = -1; at = normal = default; read = 0; along = 0f;
        if(actor == 0 || !skins.TryGetValue(actor, out var cloud) || !cloud.Done) return false;
        read = cloud.Read;   // (the reading the point found is a number in)
        if(cloud.Patches == null) MakePatches(cloud);   // (made the first time anything looks - the mouse did, before)
        if(cloud.Patches is not { } patches) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = BodyFor(actor);
        var size = MathF.Max(rootScale.Y, 0.01f);
        var undo = Quaternion.Inverse(rootTurn);
        // (the path in their model space)
        var a = Vector3.Transform(from - rootAt, undo) / size;
        var b = Vector3.Transform(to - rootAt, undo) / size;
        var ab = b - a;
        var abLength2 = MathF.Max(ab.LengthSquared(), 1e-10f);
        float Apart(Vector3 p, out float along) {
            along = Math.Clamp(Vector3.Dot(p - a, ab) / abLength2, 0f, 1f);
            return Vector3.Distance(p, a + ab * along);
        }
        var near = reach / size;
        var best = float.MaxValue;
        var bestAlong = 0f;   // (how far on its way)
        var found = -1;
        Vector3 bestAt = default, bestNormal = default;
        void Look(int index) {
            var v = cloud.Vertices[index];
            if(!CumSticksTo(cloud, v)) return;
            if(!SkinPointNow(body, pose, cloud, v, out var p, out var n)) return;
            var d = Apart(p, out var on);
            if(d > near || d >= best) return;
            // (coming at it from inside: no - unless it starts right at the skin: a tip pressed to it, the shot already
            // just under the surface, went straight through and never stuck)
            if(Vector3.Dot(n, ab) > 0.2f * MathF.Sqrt(abLength2) && Vector3.Distance(p, a) > 0.025f / size) return;
            best = d; found = index; bestAt = p; bestNormal = n; bestAlong = on;
        }
        for(var i = 0; i < patches.Length; i++) {
            var (bone, local, radius) = patches[i];
            // (the patch's middle is kept against its bone at rest: put back at rest in the model, then moved as the bone is now)
            if(bone < 0 || bone >= cloud.BoneNames.Count || !cloud.Rest.TryGetValue(cloud.BoneNames[bone], out var rest)) continue;
            if(!SkinBoneNow(body, pose, cloud, bone, out var m)) continue;
            var middle = Vector3.Transform(rest.At + Vector3.Transform(local, rest.Turn), m);
            // (the patch as big as its bone is now: grown with it - Customize+ on the breasts or thighs, say - else a
            // grown part's skin was left out of the look and the shots went through it)
            var grown = MathF.Max(new Vector3(m.M11, m.M12, m.M13).Length(), MathF.Max(new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length()));
            if(!float.IsFinite(grown) || grown < 0.1f) grown = 1f;
            if(Apart(middle, out _) > radius * 1.25f * grown + near) continue;
            if(i < cloud.PatchPoints.Length) foreach(var index in cloud.PatchPoints[i]) Look(index);
        }
        foreach(var index in cloud.LoosePoints) Look(index);
        vertex = found;
        if(vertex < 0) return false;
        along = bestAlong;
        at = rootAt + Vector3.Transform(bestAt * size, rootTurn);
        normal = SafeNormal(Vector3.Transform(bestNormal, rootTurn), Vector3.UnitY);
        return true;
    }

    /// <summary>A piece on someone's skin: where that skin point is now and its facing (world) - false: gone.</summary>
    private unsafe bool ShotOnSkin(ShotPiece p, out Vector3 at, out Vector3 normal, out Quaternion rootTurn) {
        at = normal = default; rootTurn = Quaternion.Identity;
        if(p.OnActor == 0 || !skins.TryGetValue(p.OnActor, out var cloud) || !cloud.Done || p.OnVertex < 0 || p.OnVertex >= cloud.Vertices.Count) return false;
        var pose = Pose(p.OnActor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(p.OnActor, out var rootAt, out rootTurn, out var rootScale)) return false;
        var body = BodyFor(p.OnActor);
        if(p.OnOwn is { } own && own.Read == cloud.Read && OwnPointNow(body, pose, cloud, own, out var ownAt, out var ownFacing)) {
            normal = SafeNormal(Vector3.Transform(ownFacing, rootTurn), Vector3.UnitY);
            at = rootAt + Vector3.Transform(ownAt * MathF.Max(rootScale.Y, 0.01f), rootTurn);
            return true;
        }
        if(!SkinPointNow(body, pose, cloud, cloud.Vertices[p.OnVertex], out var spot, out var facing)) return false;
        // (the skin's facing there: its own and the points round it together - one point's can lean off the surface)
        var smooth = facing;
        foreach(var other in p.OnAround)
            if(other >= 0 && other < cloud.Vertices.Count && SkinPointNow(body, pose, cloud, cloud.Vertices[other], out _, out var otherFacing) && Vector3.Dot(otherFacing, facing) > 0.3f)
                smooth += otherFacing;
        normal = SafeNormal(Vector3.Transform(SafeNormal(smooth, facing), rootTurn), Vector3.UnitY);
        at = rootAt + Vector3.Transform(spot * MathF.Max(rootScale.Y, 0.01f), rootTurn);
        return true;
    }

    /// <summary>A skin point cum can stick to: not a shaft, the balls or a hand (it slides off them, on by), nor anything
    /// hung on a penis's or testicle's bones (a flaccid one, the balls - whatever part it was read as), nor hair, ears or
    /// a tail (it passes them by - skin only).</summary>
    internal static bool CumSticksTo(SkinCloud cloud, SkinVertex v) {
        if(v.Kind is ZoneKind.Penis or ZoneKind.Balls or ZoneKind.Hand) return false;
        var genital = cloud.GenitalBone ??= cloud.BoneNames.Select(n => n.StartsWith("iv_ochinko", StringComparison.Ordinal) || n.StartsWith("iv_funyachin", StringComparison.Ordinal) ||
                                                                       n.StartsWith("iv_kintama", StringComparison.Ordinal) || n.StartsWith("iv_tama", StringComparison.Ordinal)).ToArray();
        for(var w = 0; w < v.Bones.Length; w++) if(v.Weights[w] > 0.25f && v.Bones[w] < genital.Length && genital[v.Bones[w]]) return false;
        return !(v.Area == TouchArea.Hair || v.Kind is ZoneKind.Ears or ZoneKind.Tail);
    }

    /// <summary>The skin points nearest one (at rest, a couple of centimetres round it): for its smoothed facing.</summary>
    private int[] SkinAround(nint actor, int vertex) =>
        skins.TryGetValue(actor, out var cloud) && cloud.Done ? SkinAround(cloud, vertex) : Array.Empty<int>();

    /// <summary>The same, from the skin itself (its grid: the cubes round the point, not every point).</summary>
    internal static int[] SkinAround(SkinCloud cloud, int vertex) {
        if(vertex < 0 || vertex >= cloud.Vertices.Count) return Array.Empty<int>();
        var centre = cloud.Vertices[vertex].Rest;
        var near = new List<(float D, int I)>();
        foreach(var i in cloud.RestGrid != null ? RestNear(cloud, centre) : Enumerable.Range(0, cloud.Vertices.Count)) {
            if(i == vertex) continue;
            var d = Vector3.DistanceSquared(cloud.Vertices[i].Rest, centre);
            if(d < 0.025f * 0.025f) near.Add((d, i));
        }
        near.Sort((a, b) => a.D.CompareTo(b.D));
        var take = Math.Min(8, near.Count);
        var result = new int[take];
        for(var i = 0; i < take; i++) result[i] = near[i].I;
        return result;
    }

    // (what's still to come out this throb: each a piece at its moment - a strand's pieces one right after another)
    private readonly List<(double At, int Strand, int Seg, float Speed, float Size, float Stretch, float Strength, nint From, Vector3 Aim)> shotsDue = new();
    private readonly Dictionary<int, int> strandLast = new();   // (each strand's piece last out - the next one links behind it)
    private int strandIds;
    // (each throb: the strand's length in pieces - 0 none - and the loose drops with it)
    private static readonly int[] ClimaxPulseStrand = { 6, 5, 4, 3, 0, 0 };
    private static readonly int[] ClimaxPulseDrops = { 2, 2, 1, 1, 2, 1 };
    private readonly ShotPiece[] shotPieces = MakeShotPieces();
    internal static ShotPiece[] MakeShotPieces() { var a = new ShotPiece[CumShotPieces]; for(var i = 0; i < a.Length; i++) a[i] = new ShotPiece(); return a; }

    // ---------------------------------------------------------------- the tip's opening

    /// <summary>Where the opening of a shaft's tip is (world) and which way it points: past the chain's last joint by about
    /// a tenth of its length, then moved as set (along / up / to the side - cm). <paramref name="drawn"/>: read from the
    /// bones as posed this frame (the bone update) - else as the game last drew them (the UI).</summary>
    private const float FlaccidTipPast = 0.35f;   // (the flaccid shaft's skin past its last joint, as a share of its length: its last bone and the tip - not measured yet)

    private unsafe bool PenisTipWorld(nint actor, bool drawn, out Vector3 at, out Vector3 dir, bool bare = false, bool skinTip = false) {
        at = dir = default;
        // (a cage set up as one: out of its hole - its drip point for the drips)
        if(CageOf(actor) is { } cage) return CageHole(actor, cage, skinTip, out at, out dir);
        if(PenisZone < 0 || ZoneDef.All[PenisZone].Chains is not { Length: > 0 } chains) return false;
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var pose = drawn ? Pose(actor, out _) : null;
        if(drawn && (pose == null || pose->ModelInSync == 0)) return false;
        var body = drawn ? HandBody(actor) : BodyFor(actor);
        // (the shaft it wears: flaccid - its own chain first; erect (or not known) - the erect one's)
        var mode = PenisModeOf(actor);
        var order = mode == PenisFlaccid && chains.Length > 1 ? new[] { chains[1], chains[0] } : chains;
        var setUp = bare ? null : TipSettingsOf(actor);   // (as its owner set it up: yours, a pair's - none known, the shaft's own)
        foreach(var chain in order) {
            var points = new List<Vector3>();
            foreach(var name in chain) {
                Vector3 p;
                if(drawn) { if(!Read(pose, BoneIndex(body, pose, name), out p, out _)) break; }
                else if(!ModelPoint(actor, body, name, out p)) break;
                points.Add(rootAt + Vector3.Transform(p * rootScale, rootTurn));
            }
            if(points.Count < 2) continue;
            var length = 0f;
            for(var i = 1; i < points.Count; i++) length += Vector3.Distance(points[i - 1], points[i]);
            if(length < 0.01f || !ShaftCurveAt(points, 1f, out var end, out var way)) continue;
            // (the bone update: read before Customize+ & co change the shaft - so moved to where it's really drawn, as
            // measured on the last frame; the UI reads it as drawn already)
            var drawnBy = Vector3.Zero;   // (the bone update: how far the end is drawn from where it reads it)
            if(drawn && OnBoneThread) {
                var inv = Quaternion.Inverse(rootTurn);
                tipPosed[actor] = (Vector3.Transform(end - rootAt, inv) / rootScale, length, clock.Elapsed.TotalSeconds);
                if(tipFixes.TryGetValue(actor, out var fix)) { drawnBy = Vector3.Transform(fix.Delta * rootScale, rootTurn); end += drawnBy; length *= fix.Ratio; }
            }
            dir = way;
            if(bare) { at = end; return float.IsFinite(at.X + at.Y + at.Z); }   // (the shaft's own end - no tip offsets)
            var measured = MeasuredTip(actor, setUp, out var skinEnd);   // (left as it comes, on a measured body: where its skin ends - MeasuredBody.cs)
            if(skinTip) {
                if(measured) { at = skinEnd; return true; }
                // (clicked by its owner: right there)
                if(setUp != null && ClickedTipWorld(actor, setUp, out at)) return true;
                // (the very end of its skin: as far past the last joint as its model goes - against the shaft as it rests,
                // so a soft, shorter one's tip is still where its skin ends)
                var past = dpsTips.TryGetValue(actor, out var tips) ? tips.Past[chain == chains[0] ? 0 : 1] : 0f;
                if(past <= 0f) past = 0.12f;
                // (its length hard - as drawn, Customize+ and all: a soft one's shortened, so taken back out of that)
                var restLength = length;
                if(softStates.TryGetValue(actor, out var softNow) && softNow.Soft * (1f - softNow.InBlend) >= 0.002f)
                    restLength = length / (1f - (1f - SoftLength) * SmoothStep(Math.Clamp(softNow.Soft * (1f - softNow.InBlend), 0f, 1f)));
                at = end + dir * past * restLength;
                return float.IsFinite(at.X + at.Y + at.Z);
            }
            var up = Vector3.Transform(Vector3.UnitY, rootTurn);
            up = SafeNormal(up - dir * Vector3.Dot(up, dir), Vector3.UnitY);
            var side = Vector3.Cross(dir, up);
            // (the opening as its owner set it for the shaft worn - not known, the shaft's tip)
            var (along, upBy, sideBy) = measured ? (TipOut * 100f, 0f, 0f) : setUp == null ? (0f, 0f, 0f) : chain == chains[0] ? (setUp.Along, setUp.Up, setUp.Side) : (setUp.AlongF, setUp.UpF, setUp.SideF);
            // (the erect shaft's last joint is at its tip. The flaccid one's isn't: iv_funyachin_phy_d starts a good way
            // short of the end of its skin - shot from just past that joint, the cum began inside the shaft and got caught
            // in it. From where its skin really ends instead (as measured off its model; its owner's clicked tip if set))
            var opening = measured ? skinEnd : end + dir * (length * 0.1f);
            if(chain != chains[0]) {
                // (a measured one: moved as a clicked one is, so that the first slider touched - which keeps it as a clicked one -
                // leaves it where it was)
                if(measured) opening += drawnBy;
                else {
                    var skinPast = dpsTips.TryGetValue(actor, out var flaccidTips) ? flaccidTips.Past[1] : 0f;
                    opening = end + dir * length * (skinPast > 0.05f ? skinPast : FlaccidTipPast);
                    // (its owner's clicked tip: right there - not just as far along)
                    // (read on the bone update: before the game's own physics swings the soft shaft - moved as its end is
                    // drawn, else it came out where the shaft hangs unswung, down between the thighs)
                    if(setUp != null && ClickedTipWorld(actor, setUp, out var clicked)) opening = clicked + drawnBy;
                }
                // (and out the way the whole soft shaft points - root to opening: its last bone alone curls down and back
                // round the end, and shot that way it went down between the thighs)
                dir = SafeNormal(opening - points[0], dir);
                up = Vector3.Transform(Vector3.UnitY, rootTurn);
                up = SafeNormal(up - dir * Vector3.Dot(up, dir), Vector3.UnitY);
                side = Vector3.Cross(dir, up);
            }
            at = opening + dir * (along / 100f) + up * (upBy / 100f) + side * (sideBy / 100f);
            // (the way it shoots turned as set - the flaccid one's own way off its bones)
            if(setUp != null) {
                var (pitch, yaw) = chain == chains[0] ? (setUp.Pitch, setUp.Yaw) : (setUp.PitchF, setUp.YawF);
                if(pitch != 0 || yaw != 0)
                    dir = SafeNormal(Vector3.Transform(dir, Quaternion.CreateFromAxisAngle(up, yaw * MathF.PI / 180f) * Quaternion.CreateFromAxisAngle(side, pitch * MathF.PI / 180f)), dir);
            }
            return float.IsFinite(at.X + at.Y + at.Z);
        }
        return false;
    }

    // ---------------------------------------------------------------- the heart (UI)

    private bool heartDragged;
    private int climaxSyncCount;   // (the heart pressed in a DPS: counted - the pair's plugins play it too)
    private readonly System.Collections.Concurrent.ConcurrentQueue<RemotePlayer> climaxAsked = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(RemotePlayer Remote, bool Inside)> remoteClimaxes = new();

    private string ClimaxSyncState() => FloodSyncState() + HoleDripState() + FluidSyncState() + GrabTitsState() + MilkKeyState() + (climaxSyncCount == 0 ? string.Empty : $",\"cx\":{climaxSyncCount}") +
        (climaxStartCount == 0 || SelfLalafell ? string.Empty : $",\"cl\":[{climaxStartCount},{(climaxStartInside ? 1 : 0)}]") + (SelfLalafell ? string.Empty : CumAimState()) + CumGroupState() + SoloSeqState() + ReceiverState();

    private void ReceiveClimaxSync(RemotePlayer remote, System.Text.Json.JsonElement d) {
        ReceiveFloodSync(remote, d);
        ReceiveHoleDrip(remote, d);
        ReceiveFluidSync(remote, d);
        ReceiveGrabTits(remote, d);
        ReceiveMilkKey(remote, d);
        ReceiveCumAim(remote, d);
        ReceiveCumGroup(remote, d);
        ReceiveSoloSeq(remote, d);
        ReceiveReceiver(remote, d);   // (after theirs fingering themselves: that one has its own coming in it)
        var count = d.TryGetProperty("cx", out var cx) && cx.NumInt32(out var n) ? n : 0;
        if(remote.ClimaxCount >= 0 && count > remote.ClimaxCount && climaxAsked.Count < 32) climaxAsked.Enqueue(remote);
        remote.ClimaxCount = count;
        // (they came - their shots shown here too: out of their tip, or, in a hole, its throbs)
        if(d.TryGetProperty("cl", out var cl) && cl.ValueKind == System.Text.Json.JsonValueKind.Array && cl.GetArrayLength() == 2 &&
           cl[0].NumInt32(out var started) && cl[1].NumInt32(out var inside)) {
            if(remote.ClimaxStarts >= 0 && started > remote.ClimaxStarts && remoteClimaxes.Count < 32) remoteClimaxes.Enqueue((remote, inside != 0));
            remote.ClimaxStarts = started;
        } else if(remote.ClimaxStarts < 0) remote.ClimaxStarts = 0;
    }

    /// <summary>Your own hand on your own shaft now.</summary>
    private bool StrokingYourself() {
        var me = SelfActor()?.Address ?? 0;
        if(me == 0) return false;
        foreach(var (from, on, _, finger) in handStrokesNow) if(from == me && on == me && !finger) return true;
        return false;
    }

    /// <summary>Every frame (UI): the heart while you stroke yourself (or it's going) - and, asked for, a marker at the tip.</summary>
    private void UpdateClimax() {
        SoftNearbyUpdate();
        UpdateTipFixes();
        DrawFloorDebug();
        DrawBodyView();
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) {
            // (not played for you: let go of - not piling up, and all played at once later)
            climaxAsked.Clear(); remoteClimaxes.Clear(); remoteFloods.Clear(); gposeFloods.Clear(); otherClimaxAsked.Clear();
            heartCan = heartPressed = 0;
            return;
        }
        // (the marker: only while the DPS window's open on the Penis dropdown)
        if(penisSettingsSeen) DrawClickedTip();
        // (an actor's settings shown: on the actor, as it has it set)
        if(EditingSettings.CumShowTip && penisSettingsSeen && PenisTipWorld(EditingAnActor ? gposeEditing : self.Address, false, out var tip, out var tipDir)) {
            var draw = ImGui.GetForegroundDrawList();
            if(GameGui.WorldToScreen(tip, out var screen)) {
                draw.AddCircleFilled(screen, 5f * UiScale, 0xFFB469FF, 16);
                draw.AddCircle(screen, 8f * UiScale, 0xFFFFFFFF, 20, 1.5f);
                if(GameGui.WorldToScreen(tip + tipDir * 0.06f, out var ahead)) draw.AddLine(screen, ahead, 0xFFB469FF, 2f);
            }
        }
        // (the skin to land on: read ahead of time - your copy's, and yours while you stroke - so the first shot can stick)
        var stroking = StrokingYourself();
        if(testClone != 0) RequestSkin(testClone);
        foreach(var actor in actorAddresses) RequestSkin(actor);
        // (yours kept read - looked at twice a second, read again only when what's worn changes: a penis put on or taken
        // off shows at once, not at the next DPS)
        if(config.DpsOn || stroking || ClimaxOn) RequestSkin(self.Address);
        if(tipDripAt > 0 || (stringSpot == 2 && stringActor == 0)) DpsLearnTip(self.Address);   // (the drip off the tip: where its skin ends)
        if(remoteTipDripAt > 0 && remoteTipDripWho != 0) DpsLearnTip(remoteTipDripWho);   // (a pair's, to come: theirs)
        else if(stringSpot == 2 && stringActor != 0) DpsLearnTip(stringActor);
        // (in a DPS: yours and theirs read - and read again as gear changes - which penis each wears)
        foreach(var a in DpsSpeedGroup()) RequestSkin(a);
        // (in a DPS - giving or taking: the heart plays the climax sequence for the pair - and theirs, a pair pressing it)
        UpdateRemoteFloods();   // (a pair's push-out: shown here too)
        while(remoteClimaxes.TryDequeue(out var came))
            if(came.Remote.Owner != 0 && ObjectAlive(came.Remote.Owner)) { if(!came.Inside) CumAimFor(came.Remote); OtherClimaxStart(came.Remote.Owner, came.Inside); }
        while(climaxAsked.TryDequeue(out var asker))
            if(asker.Owner != 0 && DpsSpeedGroup().Contains(asker.Owner) && !SequenceOn) {
                Log.Warning("[climax] someone in the chain pressed the heart - the sequence");
                SequenceStart();
                climaxSyncCount++;   // (passed on: whoever's in the chain with you but not paired with them starts too - already going, it's not taken again)
            }
            // (a DPS near you that you're not in: theirs played here as they play it - not passed on, nobody here comes)
            else if(asker.Owner != 0 && !SequenceOn && !Client.IsGPosing && DpsSpeedGroup().Count == 0 && DpsChainOf(asker.Owner, withSelf: false).Count > 0
                    && !FarAway(asker.Owner, KissShownWithin * 2)) {
                if(LoggingOn) Log.Warning($"[climax] {NameOf(asker.Owner)} pressed the heart near you - their sequence played here");
                SequenceStart(asker.Owner);
            }
        var inDps = DpsSpeedGroup().Count > 0;
        HeartWait(clock.Elapsed.TotalSeconds);
        if(heartPressed != 0) HeartPressesRun(self.Address, inDps);   // (pressed over IPC - IpcLive.cs)
        var going = HeartGoing(inDps);
        // (GPose with any fluid about: the heart out - its Clean up there for all of it)
        var gposeFluid = GposeFluid || GposeActorFilled(HeartGposeActor());   // (or the actor targeted there's full)
        // (an actor of yours controlled - Actor Controls: the heart out, its own)
        var controlling = ActorControlOn;
        heartCan = Environment.TickCount64 - heartAskedAt < HeartAskedFor ? HeartCan(self.Address, inDps, idle: !going && !controlling) : 0;
        // (...out of GPose only: there, posing as another actor doesn't bring it up - the DPS window's heart button does)
        var bringsUp = controlling && !Client.IsGPosing;
        if(!going && !heartForced && !gposeFluid && !bringsUp) return;
        // (hidden with the game's own UI; /slappy climax or a heart button: shown even with the Climax UI off)
        if((!GameGui.GameUiHidden || !config.HeartHideWithUi) && (config.ClimaxUi || heartForced || gposeFluid || bringsUp)) DrawClimaxHeart(self.Address, inDps, idle: !going && !controlling);
    }

    /// <summary><paramref name="inside"/>: it's in a hole - it throbs, and what comes out stays in there (nothing shot).</summary>
    internal void ClimaxStart(bool inside = false) {
        if(ClimaxOn || SelfLalafell || !MeHasPenis) return;   // (no penis on: nothing to shoot)
        FluidsOnClimax(0.3);   // (a pussy too: it squirts with it - milk if ticked)
        var caged = SelfActor() is { } caging && CageSquirtMode(caging.Address) != 0;
        if(caged && !inside) CageSquirtStart(0.3);   // (in a cage set to squirt: out of its hole instead of cum)
        Count(ref config.StatCame);
        cumSource = 0;
        climaxInside = inside;
        climaxStartCount++;
        climaxStartInside = inside;
        if(SelfActor() is { } aimer && !inside) CumAimStarted(aimer.Address);
        if(SelfActor() is { } self) { PenisCame(self.Address); if(inside) { holeCameIn.Enqueue(self.Address); MarkGposeFilled(self.Address); } }
        if(!inside && !caged) tipDripAt = clock.Elapsed.TotalSeconds + ClimaxLength;   // (after: the tip drips stringy, 30 to 60 seconds)
        climaxAt = clock.Elapsed.TotalSeconds;
        climaxPulseNext = 0;
        cumShotUntil = climaxAt + ClimaxLength + 12;
        foreach(var target in ShotTargets()) if(target != 0) RequestSkin(target);   // (their skin read, to land on)
        climaxRestart = true;   // (the rest on the bone update's own thread - what it works with)
    }

    private volatile bool climaxRestart;

    // ---------------------------------------------------------------- everyone else's (a pair's, your copy's)

    internal sealed class OtherClimax { public nint Actor; public double At; public int PulseNext; public bool Inside; }
    private readonly List<OtherClimax> otherClimaxes = new();   // (the bone update's)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, bool Inside)> otherClimaxAsked = new();
    private readonly Dictionary<nint, (bool Known, Vector3 At, Vector3 Dir)> shooterTips = new();   // (this frame's)
    private int climaxStartCount;     // (your climaxes - sent: the others' plugins show yours)
    private bool climaxStartInside;

    /// <summary>Someone else coming: their throbs and shots shown here, out of their own tip (in a hole: throbs only).</summary>
    internal void OtherClimaxStart(nint actor, bool inside) {
        if(actor == 0 || SelfActor()?.Address == actor || DrawnLalafell(actor)) return;
        ActorFluidsOnClimax(actor);   // (an actor of yours: its liquids - FluidActors.cs)
        // (coming inside your pussy or anus: it's full - push out)
        if(inside && !Client.IsGPosing && SelfActor() is { } me) {   // (GPose: kept by actor - GposeHeart.cs)
            var filledMe = false;
            foreach(var (from, on, which, _) in dpsNow) {
                if(from != actor || on != me.Address || which is not (0 or 1 or 2)) continue;
                filledMe = true;
                if(which is 0 or 1) { holeFilled[which] = true; FillDripStart(me.Address, which); if(which == 1) BellyFillAdd(); }   // (and it drips out a while)
            }
            if(filledMe) Count(ref config.StatFilled);   // (a pair came in you - your stats)
        }
        if(inside) MarkGposeFilled(actor);   // (GPose: the actor it's in - full, to push out)
        if(inside) holeCameIn.Enqueue(actor);   // (whoever's it's in: it stays open a while after - HoleOpen.cs)
        else if(CageSquirtMode(actor) == 0) RemoteTipDripAfter(actor, clock.Elapsed.TotalSeconds + ClimaxLength);   // (not inside: their tip drips after, as yours does)
        PenisCame(actor);   // (and theirs goes soft after - PenisSoft.cs)
        RequestSkin(actor);
        foreach(var target in ShotTargets()) if(target != 0) RequestSkin(target);
        otherClimaxAsked.Enqueue((actor, inside));
    }

    /// <summary>Whose a piece is: its shooter - none set, yours.</summary>
    private nint ShooterOf(nint from) => from != 0 ? from : SelfActor()?.Address ?? 0;

    /// <summary>A shooter's tip this frame (worked out once a frame each): as its owner set it up - not known, as measured, else the shaft's end.</summary>
    private bool ShooterTip(nint from, nint me, out Vector3 at, out Vector3 dir) {
        if(from == 0) from = me;
        if(shooterTips.TryGetValue(from, out var known)) { at = known.At; dir = known.Dir; return known.Known; }
        bool ok;
        at = default; dir = Vector3.UnitZ;
        if(from == me) ok = EmitterWorld(me, out at, out dir);
        else if(ObjectAlive(from) && (TipSettingsOf(from) != null || MeasuredTip(from, null, out _))) ok = PenisTipWorld(from, true, out at, out dir);   // (theirs, as they set it up)
        else {
            ok = ObjectAlive(from) && PenisTipWorld(from, true, out at, out dir, bare: true);
            if(ok) at += dir * 0.012f;   // (just past the shaft's last joint: the tip)
        }
        if(!ok) { at = default; dir = Vector3.UnitZ; }
        shooterTips[from] = (ok, at, dir);
        return ok;
    }
    private bool climaxInside;

    // ---------------------------------------------------------------- the throbs and the shots (bone update)

    private readonly HashSet<int> climaxTouched = new();

    // Drain incoming starts once. The shaft pose is needed by grips and emitters
    // even on frames when no new shot is due.
    private void PoseClimaxShafts() {
        var now = clock.Elapsed.TotalSeconds;
        while(otherClimaxAsked.TryDequeue(out var asked)) {
            if(!ObjectAlive(asked.Actor)) continue;   // (gone since they were asked for)
            // (someone not in a DPS with you: seen only if you're close - and what's left of their last shrinks)
            var me0 = SelfActor()?.Address ?? 0;
            var withYou = LocalOne(asked.Actor) || DpsSpeedGroup().Contains(asked.Actor) || CumGroupHas(asked.Actor) ||
                (me0 != 0 && cumAims.TryGetValue(asked.Actor, out var atYou) && atYou.Actor == me0);   // (in your group; or aimed at you: you're shown it)
            if(withYou) foreignShooters.Remove(asked.Actor);
            else {
                if(me0 == 0) continue;   // (nobody of yours here - GPose without your copy: they're near nobody)
                if(!Root(me0, out var meAt0, out _, out _) || !Root(asked.Actor, out var themAt0, out _, out _) || Vector3.Distance(meAt0, themAt0) > ForeignSeen) continue;
                foreignShooters.Add(asked.Actor);
                ShrinkForeign(asked.Actor, now);
            }
            otherClimaxes.RemoveAll(o => o.Actor == asked.Actor);
            otherClimaxes.Add(new OtherClimax { Actor = asked.Actor, At = now, Inside = asked.Inside });
            cumShotUntil = Math.Max(cumShotUntil, now + ClimaxLength + 12);
        }
        if(now > cumShotUntil) return;
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) return;
        var me = self.Address;
        var t = now - climaxAt;
        // the throbs: the shaft tipped up a little at each, the stronger ones more (yours - and anyone else's coming)
        if(cumSource == 0 && t < ClimaxLength) ThrobShaft(me, t);
        foreach(var o in otherClimaxes) if(now - o.At < ClimaxLength && ObjectAlive(o.Actor)) ThrobShaft(o.Actor, now - o.At);
    }

    /// <summary>Whoever came, or has some of it on them, gone from the game: what's theirs dropped - their body isn't
    /// there to read any more.</summary>
    private void ForgetGoneFluid() {
        var here = new HashSet<nint>();
        foreach(var obj in Objects) here.Add(obj.Address);
        otherClimaxes.RemoveAll(o => !here.Contains(o.Actor));
        foreach(var p in shotPieces)
            if(p.OnActor != 0 && !here.Contains(p.OnActor)) { p.Stage = 0; p.Strand = -1; p.Next = -1; p.OnActor = 0; p.OnVertex = -1; p.OnAround = Array.Empty<int>(); }
        foreach(var strand in cumStrands)
            if(strand.On && Array.Exists(strand.P, p => p.State == 2 && p.Actor != 0 && !here.Contains(p.Actor))) strand.On = false;
    }

    private readonly Dictionary<nint, bool> leftOutNow = new();

    /// <summary>(The bone update, before any of it's stepped, kept or drawn) someone drawn as a Lalafell now: what's on them and
    /// not kept yet let go at once - and the stand-ins it was on hidden, not only once they're let go (the ones still used are
    /// shown again as they're drawn). What's kept on them: ApplyKeptCum.</summary>
    private unsafe void DropLeftOut() {
        leftOutNow.Clear();
        var any = false;
        foreach(var p in shotPieces)
            if(p.Stage is 4 or 5 && Left(p.OnActor)) { p.Stage = 0; p.Strand = -1; p.Next = -1; p.OnActor = 0; p.OnVertex = -1; p.OnAround = Array.Empty<int>(); any = true; }
        foreach(var s in cumStrands)
            if(s.On && Array.Exists(s.P, x => x.State == 2 && Left(x.Actor))) { s.On = false; any = true; }
        if(!any || SelfActor() is not { } self) return;
        foreach(var slot in CumShotSlots.Concat(OtherLiveSlots))
            if(LeashActorOf(self.Address, slot) is var actor and not 0 && ObjectAt(actor) is var standIn && standIn != null && standIn->DrawObject is var shown && shown != null) shown->IsVisible = false;

        // (each body looked up once - gone already: not touched)
        bool Left(nint actor) {
            if(actor == 0) return false;
            if(!leftOutNow.TryGetValue(actor, out var left)) leftOutNow[actor] = left = ObjectAlive(actor) && KeptLeftOut(actor);
            return left;
        }
    }

    /// <summary>Emit and simulate from the finished pose.</summary>
    private unsafe void ApplyClimax() {
        DropLeftOut();
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(climaxLastAt > 0 ? now - climaxLastAt : 0, 0, 0.05);
        climaxLastAt = now;
        if(climaxRestart || now <= cumShotUntil) ForgetGoneFluid();
        if(climaxRestart) {
            climaxRestart = false;
            // (the last shot's strands still settling: kept as they are, staying - not dropped for the new ones. Yours
            // only: someone else's are still flying)
            var mine = SelfActor()?.Address ?? 0;
            foreach(var strand in cumStrands) {
                if(strand.From != 0 && strand.From != mine) continue;
                if(strand.On && CumStays) KeepStrand(strand);
                strand.On = false;
            }
            shotsDue.RemoveAll(d => d.From == 0 || d.From == mine);
            strandLast.Clear();
        }
        if(now > cumShotUntil) { ShotsOver(); return; }
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) { ShotsOver(); return; }
        var me = self.Address;
        var t = now - climaxAt;
        var shotTargets = ShotTargets();   // (this frame's - worked out once)
        ShotsAt(shotTargets);
        // (the skin worked out again for this frame - the jiggle and the rest have moved the bodies since the hands looked)
        foreach(var target in shotTargets)
            if(target != 0 && skins.TryGetValue(target, out var targetCloud) && targetCloud.FrameStamp.Length > 0) Array.Fill(targetCloud.FrameStamp, -1);
        // the shots: at each throb, a strand - pieces one right after another, the first fastest, each a little slower so
        // it draws out long as it flies, thicker and thinner along it - and a few loose drops
        var flood = cumSource != 0;
        var pulses = flood ? FloodPulses : ClimaxPulses;
        if(climaxInside && !flood) climaxPulseNext = pulses.Length;   // (in a hole: nothing comes out - it stays in there)
        if(t < ClimaxLength && climaxPulseNext < pulses.Length && t >= pulses[climaxPulseNext]) { EmitPulse(me, climaxPulseNext, flood, now); climaxPulseNext++; }
        // (anyone else coming - a pair's, your copy: their shots out of their own tips, here)
        foreach(var o in otherClimaxes) {
            var ot = now - o.At;
            if(o.Inside) o.PulseNext = ClimaxPulses.Length;
            if(ot < ClimaxLength && o.PulseNext < ClimaxPulses.Length && ot >= ClimaxPulses[o.PulseNext] && ObjectAlive(o.Actor)) { EmitPulse(o.Actor, o.PulseNext, false, now); o.PulseNext++; }
        }
        otherClimaxes.RemoveAll(o => now - o.At > ClimaxLength + 1);
        shooterTips.Clear();
        if(shotsDue.Count > 0) {
            for(var i = 0; i < shotsDue.Count;) {
                var due = shotsDue[i];
                if(now < due.At) { i++; continue; }
                if(!ShooterTip(due.From, me, out var tip, out var tipDir)) { if(!ObjectAlive(due.From)) shotsDue.RemoveAt(i); else i++; continue; }
                shotsDue.RemoveAt(i);   // (in order: a strand's pieces out first to last, each linked behind the one before)
                var style = CumStyleOf(due.From);
                var thick = style.Thickness * (0.85f + 0.15f * style.Amount);
                var ground = Root(due.From, out var rootAt, out _, out _) ? rootAt.Y : tip.Y - 1f;
                var floorHere = CumFloor(tip, due.From != 0 ? due.From : me);
                var index = FreeShotPieceIndex();
                var piece = shotPieces[index];
                // (the strand's pieces almost the same way - a loose drop more scattered)
                var jitter = Vector3.Normalize(new Vector3((float)climaxRandom.NextDouble() - 0.5f, (float)climaxRandom.NextDouble() - 0.5f, (float)climaxRandom.NextDouble() - 0.5f) + new Vector3(1e-4f));
                var way = SafeNormal(tipDir + due.Aim + jitter * (0.1f + 0.3f * style.Spread) + Vector3.UnitY * 0.12f, tipDir);
                // (aimed: thrown to land where you clicked - a little scatter left)
                var speedNow = due.Speed;
                if(CumAimWay(due.From, me, tip, ref speedNow, out var aimedWay)) way = SafeNormal(aimedWay + (due.Aim + jitter * (0.1f + 0.3f * style.Spread)) * CumAimSpread, aimedWay);
                piece.Stage = 1;
                piece.At = tip;
                piece.Speed = way * speedNow;
                piece.Size = due.Size * thick * RopeThickness(due.Strand, style) * (0.6f + 0.4f * due.Strength);
                piece.Stretch = due.Stretch;
                piece.Floor = floorHere;
                piece.From = due.From;
                piece.Since = now;
                piece.Strand = due.Strand;
                piece.Next = -1;
                piece.Streak = due.Strand >= 0 ? 1.5f + 0.6f * (float)climaxRandom.NextDouble() : 1.1f + 0.5f * (float)climaxRandom.NextDouble();
                // (linked behind the strand's last piece out)
                if(due.Strand >= 0) {
                    if(strandLast.TryGetValue(due.Strand, out var ahead) && shotPieces[ahead].Strand == due.Strand) shotPieces[ahead].Next = index;
                    strandLast[due.Strand] = index;
                }
            }
        }
        // the strands a frame on (their points out of the tip as they're due - where the tip is now)
        var tipKnownNow = EmitterWorld(me, out var tipNow, out var tipDirNow);
        StepStrands(me, now, dt, tipKnownNow, tipNow, tipDirNow);
        // a frame on for every piece
        for(var pieceIndex = 0; pieceIndex < shotPieces.Length; pieceIndex++) {
            var p = shotPieces[pieceIndex];
            switch(p.Stage) {
                case 1: {
                    p.Speed += new Vector3(0, -9.8f, 0) * dt;
                    var was = p.At;
                    p.At += p.Speed * dt;
                    // (onto someone's skin on the way: it sticks there - yours only once it's clear of the tip)
                    var shooter = p.From != 0 ? p.From : me;
                    // (out of a cage's hole: clear of the cage first - its bars and plate are around the hole)
                    var justOut = Array.IndexOf(shotTargets, shooter) >= 0 && ShooterTip(shooter, me, out var ownTip, out _) && Vector3.Distance(p.At, ownTip) < (CageOf(shooter) != null ? 0.1f : 0.035f);   // (just out of the tip: not yet - by distance, not time: pressed against you, it lands at once)
                    if(ShotHit(shotTargets, shooter, justOut ? shooter : 0, was, p.At, 0.012f + 0.004f * p.Size, out var hit)) {
                        p.Stage = 4;
                        p.Since = now;
                        p.OnActor = hit.Actor;
                        CumEyeHit(hit.Actor, hit.At, hit.Own != null);
                        p.OnVertex = hit.Vertex;
                        p.OnRead = hit.Read;
                        p.OnAnchor = SkinAnchorOf(hit.Actor, hit.Read, hit.Vertex);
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
                        if(floorDebugOn) floorLandings.Enqueue(("shot", p.At, p.Floor));
                        p.Stage = 2;
                        p.Since = now;
                    }
                    break;
                }
                case 4: {
                    // (the body read again since it landed - a new outfit: put back where it sat, or let go)
                    if(!SkinPointStill(p.OnActor, ref p.OnRead, ref p.OnVertex, ref p.OnAround, p.OnAnchor, ref p.OnOwn)) { p.Stage = 5; p.Since = now - 2; break; }
                    // (on skin: going with it - a while, then fading off; staying: kept, once the one behind it's down too)
                    if(ShotOnSkin(p, out var skinAt, out _, out _)) p.At = skinAt;
                    var behind = p.Next >= 0 ? shotPieces[p.Next] : null;
                    if(CumStays && now - p.Since > 0.3 && (behind is not { Stage: 1 } || now - p.Since > 1.5) && KeepSkinBlob(p, behind)) {
                        p.WasStage = 4; p.Stage = 6;
                        break;
                    }
                    if(now - p.Since > 7) { p.Stage = 5; p.Since = now; }
                    break;
                }
                case 5:
                    if(SkinPointStill(p.OnActor, ref p.OnRead, ref p.OnVertex, ref p.OnAround, p.OnAnchor, ref p.OnOwn) && ShotOnSkin(p, out var fadingAt, out _, out _)) p.At = fadingAt;
                    if(now - p.Since > 2) { p.Stage = 0; p.Strand = -1; p.Next = -1; p.OnActor = 0; p.OnVertex = -1; p.OnAround = Array.Empty<int>(); }
                    break;
                case 2: {
                    var behind = p.Next >= 0 ? shotPieces[p.Next] : null;
                    if(CumStays && now - p.Since > 0.4 && (behind is not { Stage: 1 } || now - p.Since > 2)) {
                        KeepFloorBlob(p, behind is { Stage: 2 or 3 } || behind is { Stage: 6, WasStage: 2 } ? behind : null);
                        p.WasStage = 2; p.Stage = 6;
                        break;
                    }
                    if(now - p.Since > 2.6) { p.Stage = 3; p.Since = now; }
                    break;
                }
                case 3:
                    if(now - p.Since > 2.2) { p.Stage = 0; p.Strand = -1; p.Next = -1; }
                    break;
            }
        }
        // onto the two stand-ins' bones
        // (Customize+ & co: the bodies the shots land on compared, as we leave them, with how they're drawn - so their skin's
        // where their profile puts it, the copy's too, not just whoever a hand's on)
        {
            var followedNow = new List<nint>(deltaActors);
            foreach(var target in shotTargets) {
                if(target == 0) continue;
                RecordPre(target);
                if(!followedNow.Contains(target)) followedNow.Add(target);
            }
            deltaActors = followedNow.ToArray();
        }
        var busy = t < ClimaxLength || otherClimaxes.Count > 0 || shotsDue.Count > 0 || Array.Exists(shotPieces, p => p.Stage is not (0 or 6)) || Array.Exists(cumStrands, x => x.On);
        if(!busy) { cumShotUntil = 0; return; }
        if(!Root(me, out var standFrom, out _, out _)) return;
        // onto the stand-ins: each one's cum on stand-ins of its own look (its owner's colour) - yours on yours, a pair's
        // on theirs - 34 blobs and 6 strands to one
        var groups = LiveLookGroups(me);
        var usedSlots = new HashSet<nint>();
        foreach(var (look, blobs, strands, mine) in groups) {
            var need = Math.Max(Math.Max((blobs.Count + ShotPerStandIn - 1) / ShotPerStandIn, (strands.Count + StrandTubes - 1) / StrandTubes), mine ? 1 : 0);
            var slots = LiveSlotsFor(look, mine, need);
            for(var a = 0; a < slots.Count; a++) {
                var slot = slots[a];
                usedSlots.Add(slot);
                WantLeashActor(me, slot, look);
                var actor = LeashActorOf(me, slot);
                if(actor == 0) continue;
                var pose = MinionPose(actor, out var skeleton);
                if(pose == null || skeleton == null) continue;
                var ready = StandInChecked(me, slot);
                if(((GameObjectStruct*)actor)->DrawObject is var shown && shown != null) {
                    if(shown->IsVisible != ready) shown->IsVisible = ready;
                    var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)shown;
                    var fade = CumSolidOf(look);
                    if(MathF.Abs(model->GetTransparency() - fade) > 0.005f) model->SetTransparency(fade);
                }
                PlaceStandIn(actor, skeleton, standFrom, 2f);
                var root = skeleton->Transform;
                var standAt = (Vector3)root.Position;
                var toModel = Quaternion.Inverse(root.Rotation);
                var standScale = MathF.Max(root.Scale.Y, 0.01f);
                for(var k = 0; k < ShotPerStandIn; k++) {
                    var i = a * ShotPerStandIn + k;
                    if(i >= blobs.Count) { PutShotBone(pose, k, standAt, toModel, standScale, standFrom, Quaternion.Identity, new Vector3(0.0001f)); continue; }
                    PieceBone(blobs[i], out var centre, out var turn, out var stretch);
                    PutShotBone(pose, k, standAt, toModel, standScale, centre, turn, stretch);
                }
                DrawStrandTubes(me, pose, standAt, toModel, standScale, strands, a * StrandTubes, now, standFrom);
            }
        }
        ReleaseLiveSlots(usedSlots);

        void PieceBone(ShotPiece p, out Vector3 centre, out Quaternion turn, out Vector3 stretch) {
            switch(p.Stage) {
                case 1: {
                    var w = p.Size;
                    var behind = p.Next >= 0 ? shotPieces[p.Next] : null;
                    var gap = behind != null ? behind.At - p.At : Vector3.Zero;
                    if(behind is { Stage: 1 } && behind.Strand == p.Strand && gap.Length() is > 0.002f and < 0.3f) {
                        // (a strand's piece: reaching back to the one behind it - the strand one unbroken rope, as long as
                        // the two are; thick and thin by each piece's own size)
                        var half = gap.Length() / 2f;
                        turn = FromTo(Vector3.UnitY, gap / (half * 2f));
                        stretch = new Vector3(w, (half + 0.004f * w) / 0.005f, w);
                        centre = p.At + gap / 2f;
                    } else {
                        // (a loose drop, or a strand's last: long along the way it goes)
                        var fast = p.Speed.Length();
                        turn = FromTo(Vector3.UnitY, SafeNormal(p.Speed, Vector3.UnitY));
                        stretch = new Vector3(w, w * (1f + (p.Stretch - 1f) * Math.Clamp(fast / 3f, 0.3f, 1f)), w);
                        centre = p.At;
                    }
                    break;
                }
                case 2:
                case 3: {
                    // (on the floor: spread out flat - soaking away after, down into it and smaller)
                    var gone = p.Stage == 3 ? Math.Min(1f, (float)(now - p.Since) / 2.2f) : 0f;
                    var grow = p.Stage == 2 ? Math.Min(1f, 0.3f + (float)(now - p.Since) / 0.35f) : 1f - 0.65f * gone;
                    var flat = p.Size * 0.1f * (1f - gone * 0.8f);
                    var behind = p.Next >= 0 ? shotPieces[p.Next] : null;
                    var gap = behind != null ? behind.At - p.At : Vector3.Zero;
                    gap.Y = 0;
                    if((behind is { Stage: 2 or 3 } || behind is { Stage: 6, WasStage: 2 }) && behind.Strand == p.Strand && p.Strand >= 0 && gap.Length() is > 0.002f and < 0.35f) {
                        // (a strand's piece, the one behind it down too: a flat line on the floor to it - the strand lies
                        // where it fell, one long uneven streak)
                        var half = gap.Length() / 2f;
                        var w = p.Size * 1.25f * grow;
                        turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(gap.X, gap.Z));
                        stretch = new Vector3(w, flat, (half + 0.004f * w) / 0.005f);
                        centre = p.At + gap / 2f - Vector3.UnitY * (0.003f * gone);
                    } else {
                        // (a loose drop - or a strand's end: a splat, longer the way it was going)
                        var w = p.Size * (p.Strand >= 0 ? 1.4f : 2.5f) * grow;
                        turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(p.Lay.X, p.Lay.Z));
                        stretch = new Vector3(w, flat, w * p.Streak);
                        centre = p.At - Vector3.UnitY * (0.003f * gone);
                    }
                    break;
                }
                case 4:
                case 5: {
                    // (on someone's skin: flat to it, along the way it was going - a strand's piece reaching to the one
                    // behind it if that's stuck on them too: a line over the skin)
                    var gone = p.Stage == 5 ? Math.Min(1f, (float)(now - p.Since) / 2f) : 0f;
                    var grow = p.Stage == 4 ? Math.Min(1f, 0.4f + (float)(now - p.Since) / 0.25f) : 1f - 0.7f * gone;
                    if(!ShotOnSkin(p, out var skinAt, out var skinNormal, out var bodyTurn)) { turn = Quaternion.Identity; stretch = new Vector3(0.0001f); centre = standFrom; break; }
                    var flat = p.Size * 0.09f * (1f - 0.8f * gone);
                    var w = p.Size * 1.35f * grow;
                    var behind = p.Next >= 0 ? shotPieces[p.Next] : null;
                    Vector3 along;
                    float length;
                    // (off the skin: by its own thickness, and by how far a flat piece this wide sinks into a curved
                    // surface at its edges - so it rests on the skin, not in it)
                    var halfWide = 0.005f * w;
                    var lift = 0.0012f + 0.005f * flat + halfWide * halfWide / (2f * 0.04f);
                    if((behind is { Stage: 4 or 5 } || behind is { Stage: 6, WasStage: 4 }) && behind.OnActor == p.OnActor && behind.OnRead == p.OnRead && behind.Strand == p.Strand && p.Strand >= 0 &&
                       ShotOnSkin(behind, out var behindAt, out var behindNormal, out _) && Vector3.Distance(behindAt, skinAt) is > 0.002f and < 0.06f) {
                        // (a line to the one behind: straight across, so lifted at its middle by how much the skin bulges
                        // between the two - from how far apart their facings are)
                        var gap = behindAt - skinAt;
                        var bend = MathF.Acos(Math.Clamp(Vector3.Dot(skinNormal, behindNormal), -1f, 1f));
                        var middleNormal = SafeNormal(skinNormal + behindNormal, skinNormal);
                        along = gap - middleNormal * Vector3.Dot(gap, middleNormal);
                        length = (gap.Length() / 2f + 0.003f * p.Size) / 0.005f;
                        skinAt += gap / 2f + middleNormal * (gap.Length() * bend / 8f);
                        skinNormal = middleNormal;
                    } else {
                        along = Vector3.Transform(p.OnLay, bodyTurn);
                        length = p.Size * 1.3f * grow * p.Streak;
                        // (a long splat sinks at its ends too)
                        var halfLong = 0.005f * length;
                        lift += halfLong * halfLong / (2f * 0.06f);
                    }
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
    private void EmitPulse(nint from, int pulse, bool flood, double now) {
        if(!CumOn) return;   // (cum off: the throbs, nothing out)
        if(!flood && CageSquirtMode(ShooterOf(from)) != 0) return;   // (in a cage set to squirt: no cum - it squirts instead, FluidTest.cs)
        var style = CumStyleOf(from);
        var strength = (flood ? FloodPulseStrength : ClimaxPulseStrength)[pulse];
        var strandLength = (flood ? FloodPulseStrand : ClimaxPulseStrand)[pulse];
        var strandId = strandLength > 0 ? ++strandIds : -1;
        var baseSpeed = (flood ? 0.35f + 0.9f * strength : 1.5f + 2.5f * strength) * (flood ? (0.9f + 0.2f * (float)climaxRandom.NextDouble()) * Math.Clamp(config.CumDistance, 0.1f, 1.5f) : ShotDistance(style));
        // (the strand: a rope of its own - CumStrands.cs)
        // (spread: each throb aimed a little off the tip's way - its own way each time, the weaker ones more)
        var spread = style.Spread;
        var aim = RandomUnit() * (0.05f + 0.35f * spread) * (1.2f - 0.4f * strength);
        // (how much: more blobs per throb, a second strand on the strong throbs, a strand on the weak ones too, thicker)
        var amount = style.Amount;
        if(strandLength == 0 && amount >= 1.4f && strength > 0.2f) { strandLength = 3; strandId = ++strandIds; }
        // (ropes only - no droplets: every throb a rope, the weak ones short)
        if(!style.Droplets && !flood && strandLength == 0) { strandLength = strength > 0.2f ? 3 : 2; strandId = ++strandIds; }
        if(amount < 0.6f && strength < 0.7f) strandLength = 0;
        if(strandLength > 0) StartStrand(Math.Min(strandLength, StrandPoints), baseSpeed, strength, now, aim, from);
        if(strandLength > 0 && amount >= 1.8f && strength >= 0.6f)
            StartStrand(Math.Min(strandLength, StrandPoints), baseSpeed * 0.9f, strength * 0.85f, now + 0.05, aim + RandomUnit() * 0.08f, from);
        var drops = !style.Droplets && !flood ? 0 : (int)MathF.Floor((flood ? FloodPulseDrops : ClimaxPulseDrops)[pulse] * amount + (float)climaxRandom.NextDouble());
        for(var d = 0; d < drops; d++)
            shotsDue.Add((now + 0.03 + climaxRandom.NextDouble() * 0.12, -1, 0, baseSpeed * (0.55f + 0.35f * (float)climaxRandom.NextDouble()),
                0.7f + 0.6f * (float)climaxRandom.NextDouble(), 1.2f + 0.8f * (float)climaxRandom.NextDouble(), strength, from, aim));
            }

    // (each throb's load runs up the shaft: a bulge from the root to the tip, there just as the shot comes out)
    private const float ThrobTravel = 0.3f;   // (seconds from root to tip - the pulses are 0.6 s apart at the least)
    private const float ThrobWidth = 0.24f;   // (the bulge's length, as a share of the shaft)
    private const float ThrobBulge = 0.16f;   // (how much thicker the strongest throb makes the shaft where the bulge is)

    /// <summary>A shaft throbbing (t: seconds into its climax): at each throb the balls draw in, a bulge runs up the shaft
    /// to its tip, and the shaft kicks up a little as it shoots.</summary>
    private unsafe void ThrobShaft(nint actor, double t) {
        if(PenisZone >= 0 && ZoneDef.All[PenisZone].Chains is { Length: > 0 } chains) {
            var lift = 0f;
            var balls = 0f;
            var front = float.NaN;   // (where this throb's bulge is: 0 the root, 1 the tip)
            var load = 0f;
            for(var i = 0; i < ClimaxPulses.Length; i++) {
                var x = (float)(t - ClimaxPulses[i] + 0.05);
                if(x is > 0f and < 0.32f) lift += MathF.Sin(MathF.PI * x / 0.32f) * ClimaxPulseStrength[i];
                var b = (float)(t - ClimaxPulses[i]) + ThrobTravel + 0.12f;   // (the balls: just before the bulge leaves the root)
                if(b is > 0f and < 0.3f) balls += MathF.Sin(MathF.PI * b / 0.3f) * ClimaxPulseStrength[i];
                var f = 1f + (float)(t - ClimaxPulses[i]) / ThrobTravel;
                if(f is > -0.3f and < 1.3f) { front = f; load = ClimaxPulseStrength[i]; }
            }
            var pose = Pose(actor, out _);
            if((lift > 0.001f || balls > 0.001f || load > 0f) && pose != null && pose->ModelInSync != 0) {
                var body = HandBody(actor);
                climaxMoved.Add(actor);
                foreach(var chain in chains) {
                    var b0 = BoneIndex(body, pose, chain[0]);
                    var b1 = BoneIndex(body, pose, chain[^1]);
                    if(b0 < 0 || b1 < 0 || !Read(pose, b0, out var baseAt, out _) || !Read(pose, b1, out var endAt, out _)) continue;
                    var along = SafeNormal(endAt - baseAt, Vector3.UnitZ);
                    var axis = Vector3.Cross(along, Vector3.UnitY);
                    if(axis.LengthSquared() < 1e-6f) continue;
                    if(lift > 0.001f) {
                        climaxTouched.Clear();
                        var pulse = 10f * MathF.PI / 180f * MathF.Min(lift, 1.2f);
                        var room = MathF.Acos(Math.Clamp(along.Y, -1, 1));
                        RotateSubtree(body, pose, b0, baseAt, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Min(pulse, room)), climaxTouched);
                    }
                    if(load > 0f) BulgeShaft(body, pose, chain, front, load);
                    break;
                }
                // (the balls: drawn in as the load leaves them)
                ScaleBalls(body, pose, 1f - 0.1f * MathF.Min(balls, 1.2f));
            }
        }
    }

    /// <summary>The bulge of a throb's load at <paramref name="front"/> along the shaft (0 the root, 1 the tip): the bones
    /// near it thicker across the shaft - not longer, so the shaft keeps its length while the bulge runs up it.</summary>
    internal static unsafe void BulgeShaft(Body body, hkaPose* pose, string[] chain, float front, float load) {
        var n = chain.Length;
        if(n < 2) return;
        Span<nint> bones = stackalloc nint[n];
        for(var k = 0; k < n; k++) {
            var bone = BoneAt(pose, BoneIndex(body, pose, chain[k]), hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            bones[k] = (nint)bone;
        }
        for(var k = 0; k < n; k++) {
            var d = (k / (float)(n - 1) - front) / ThrobWidth;
            var bump = ThrobBulge * MathF.Min(load, 1.2f) * MathF.Exp(-d * d);
            if(bump < 0.002f) continue;
            var bone = (hkQsTransformf*)bones[k];
            // (the shaft's way at this bone, in the bone's own axes: its scale is taken there)
            var from = k < n - 1 ? bone : (hkQsTransformf*)bones[k - 1];
            var to = k < n - 1 ? (hkQsTransformf*)bones[k + 1] : bone;
            var way = ToVector(to->Translation) - ToVector(from->Translation);
            if(way.LengthSquared() < 1e-10f) continue;
            var turn = new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W);
            var local = Vector3.Transform(Vector3.Normalize(way), Quaternion.Inverse(Quaternion.Normalize(turn)));
            if(!float.IsFinite(local.X + local.Y + local.Z)) continue;
            bone->Scale.X *= 1f + bump * (1f - local.X * local.X);
            bone->Scale.Y *= 1f + bump * (1f - local.Y * local.Y);
            bone->Scale.Z *= 1f + bump * (1f - local.Z * local.Z);
        }
    }

    /// <summary>A piece free for the next shot - or, none free, the one that's lain on the floor the longest.</summary>
    /// <summary>A live stand-in needed: the first always (while there's a shot); the second when the Amount wants more
    /// blobs or strands than one holds, or some of its own are still out.</summary>
    private bool LiveSlotUsed(int slot) {
        if(slot == 0) return true;
        if(ShotPiecesUsed > slot * ShotPerStandIn || StrandsUsed > slot * StrandTubes) return true;
        for(var i = slot * ShotPerStandIn; i < Math.Min((slot + 1) * ShotPerStandIn, shotPieces.Length); i++) if(shotPieces[i].Stage is not (0 or 6)) return true;
        for(var i = slot * StrandTubes; i < Math.Min((slot + 1) * StrandTubes, cumStrands.Length); i++) if(cumStrands[i].On) return true;
        return false;
    }

    /// <summary>How many of the stand-in's blobs a shot may use - by the Amount: the rest stay folded away, hidden.</summary>
    private int ShotPiecesUsed => Math.Clamp((int)MathF.Round(32f * CumAmountMost()), 12, CumShotPieces);

    private int FreeShotPieceIndex() {
        var oldest = -1;
        var kept = -1;
        var limit = ShotPiecesUsed;
        for(var i = 0; i < limit; i++) {
            var p = shotPieces[i];
            if(p.Stage == 0) { p.OnActor = 0; return i; }
            if(p.Stage == 6) { if(kept < 0 || p.Since < shotPieces[kept].Since) kept = i; continue; }   // (kept already: only a stand-in for the one ahead's line)
            if(p.Stage >= 2 && (oldest < 0 || p.Since < shotPieces[oldest].Since)) oldest = i;   // (on the floor or on skin the longest)
        }
        var pick = kept >= 0 ? kept : oldest >= 0 ? oldest : climaxRandom.Next(limit);
        // (taken from a strand: nothing links to it any more)
        foreach(var p in shotPieces) if(p.Next == pick) p.Next = -1;
        shotPieces[pick].OnActor = 0;   // (nor is it on whoever it was on)
        return pick;
    }

    /// <summary>One blob's bone: its middle at <paramref name="centre"/>, its own axes turned by <paramref name="turn"/> and
    /// stretched along them (world sizes - the model's blob is round, so how it rested doesn't matter).</summary>
    internal static unsafe void PutShotBone(hkaPose* pose, int bone, Vector3 standAt, Quaternion toModel, float standScale, Vector3 centre, Quaternion turn, Vector3 stretch) {
        var index = LeashBoneN(pose, bone);
        var b = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(b == null) return;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        stretch = Vector3.Max(stretch, new Vector3(0.0001f));
        // (the blob's middle - the model's origin - where it's wanted: the bone put back by its rest offset, stretched)
        var restLocal = Vector3.Transform(boneRest, Quaternion.Inverse(boneRestTurn));
        var world = centre + Vector3.Transform(restLocal * stretch, turn);
        var tr = Vector3.Transform(world - standAt, toModel) / standScale;
        var q = Quaternion.Normalize(toModel * turn);
        if(!float.IsFinite(tr.X + tr.Y + tr.Z + q.W)) return;
        b->Translation.X = tr.X; b->Translation.Y = tr.Y; b->Translation.Z = tr.Z; b->Translation.W = 1;
        b->Rotation.X = q.X; b->Rotation.Y = q.Y; b->Rotation.Z = q.Z; b->Rotation.W = q.W;
        b->Scale.X = stretch.X / standScale; b->Scale.Y = stretch.Y / standScale; b->Scale.Z = stretch.Z / standScale; b->Scale.W = 1;
    }
}
