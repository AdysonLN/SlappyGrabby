using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>How a holder's leashes sit (their Dev-window tuning) - sent with their leashes, so everyone draws them
/// the same as on the holder's screen.</summary>
internal readonly record struct LeashTune(float NippleOut, float CrotchOut, float CrotchDown, float RingAlong, float RingSize, float MinionOut, float Size) {
    internal static readonly LeashTune DefaultTune = new(0.006f, 0.03f, 0f, 0.12f, 1f, 0.003f, 1.5f);
}

/// <summary>Resolves world attachment points for collars, nipple clamps, cuffs, plugs, rings, and minions on character bodies.</summary>
internal sealed class LeashPoints(ActorSettings whose, SkinNow skinNow, MeasuredSpots measuredSpots, CreatureSkins creatures) {
    private Settings config => whose.Yours();

    // (the body's bones, two by two, and how thick round them it is: the torso / head, the arms, the legs)
    private static readonly (string A, string B, float Thick)[] BodyBones = {
        ("j_kao", "j_kubi", 0.13f), ("j_kubi", "j_sebo_c", 0.12f), ("j_sebo_c", "j_sebo_b", 0.17f), ("j_sebo_b", "j_sebo_a", 0.16f),
        ("j_sebo_a", "j_kosi", 0.17f), ("j_kosi", "j_asi_a_l", 0.15f), ("j_kosi", "j_asi_a_r", 0.15f),
        ("j_asi_a_l", "j_asi_b_l", 0.09f), ("j_asi_b_l", "j_asi_c_l", 0.07f), ("j_asi_c_l", "j_asi_d_l", 0.06f),
        ("j_asi_a_r", "j_asi_b_r", 0.09f), ("j_asi_b_r", "j_asi_c_r", 0.07f), ("j_asi_c_r", "j_asi_d_r", 0.06f),
        ("j_sebo_c", "j_ude_a_l", 0.07f), ("j_ude_a_l", "j_ude_b_l", 0.06f), ("j_ude_b_l", "j_te_l", 0.05f),
        ("j_sebo_c", "j_ude_a_r", 0.07f), ("j_ude_a_r", "j_ude_b_r", 0.06f), ("j_ude_b_r", "j_te_r", 0.05f),
    };

    /// <summary>How far the mouse is from someone's body on screen, in body thicknesses (under 1: on them).</summary>
    internal static unsafe float BodyUnderMouse(nint actor, Vector2 mouse) {
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale) || !CameraPosition(out var camera)) return float.MaxValue;
        var body = HandBody(actor);
        var best = float.MaxValue;
        foreach(var (a, b, thick) in BodyBones) {
            if(!Read(pose, BoneIndex(body, pose, a), out var am, out _) || !Read(pose, BoneIndex(body, pose, b), out var bm, out _)) continue;
            var aw = rootAt + Vector3.Transform(am * rootScale, rootTurn);
            var bw = rootAt + Vector3.Transform(bm * rootScale, rootTurn);
            if(!GameGui.WorldToScreen(aw, out var asn) || !GameGui.WorldToScreen(bw, out var bsn)) continue;
            // (how thick that is on screen: the middle, and a point that far off it across the view)
            var mid = (aw + bw) / 2;
            var across = SafeNormal(Vector3.Cross(Vector3.UnitY, mid - camera), Vector3.UnitX) * thick * rootScale.Y;
            if(!GameGui.WorldToScreen(mid, out var midOn) || !GameGui.WorldToScreen(mid + across, out var sideOn)) continue;
            var pixels = MathF.Max(Vector2.Distance(midOn, sideOn), 6f);
            best = MathF.Min(best, DistanceToSegment(mouse, asn, bsn) / pixels);
        }
        return best;
    }

    /// <summary>Where the clip hand reaches to put a leash of this type on (world): the throat; the breasts, between the
    /// nipples; the plug's place; their wrists (behind their back, held out).</summary>
    internal bool ClipSpot(nint actor, string type, out Vector3 point, LeashTune tune, bool crotch, Vector3? minion, Vector3? nipple) {
        point = default;
        if(crotch && CrotchPoint(actor, out point, out _, tune)) return true;
        if(minion is { } onMinion && MinionSpotNow(actor, onMinion, out point, out _, tune)) return true;
        switch(type) {
            case "cockring":
                if(!ShaftRing(actor, out point, out _, tune)) break;
                return true;
            case "nipple":
                // (the spot picked for the clamps - or the tips)
                if(nipple is { } picked && NippleSpotNow(actor, picked, 0, out var pl, out _, tune.NippleOut) &&
                   NippleSpotNow(actor, picked, 1, out var pr, out _, tune.NippleOut)) { point = (pl + pr) / 2; return true; }
                if(!NipplePoint(actor, 0, out var l, out _) || !NipplePoint(actor, 1, out var r, out _)) break;
                point = (l + r) / 2;
                return true;
            case "plug":
                if(!PlugPoint(actor, out point, out _, out _)) break;
                return true;
            case "cuffs":
                if(!WristPoint(actor, 0, out var lw, out _) || !WristPoint(actor, 1, out var rw, out _)) break;
                point = (lw + rw) / 2;
                return true;
        }
        return CollarPoint(actor, out point, out _);
    }

    /// <summary>The body's front (model space: out of the belly), its up, and the point between the hips' tops.</summary>
    internal static unsafe bool HipFrame(nint actor, hkaPose* pose, out Vector3 between, out Vector3 front, out Vector3 up) {
        between = front = up = default;
        var body = HandBody(actor);
        if(!Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var l, out _) || !Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var r, out _) ||
           !Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _)) return false;
        var left = SafeNormal(l - r, Vector3.UnitX);
        up = SafeNormal(hips - (l + r) / 2, Vector3.UnitY);
        front = SafeNormal(Vector3.Cross(up, left), Vector3.UnitZ);   // (model: up x left = front)
        if(Vector3.Dot(front, Vector3.UnitZ) < 0) front = -front;
        between = (l + r) / 2;
        return true;
    }

    /// <summary>A chain (penis bones) as it shows: from its first bone to its last (false: not there, or folded away to
    /// nothing - the other one shows).</summary>
    private static unsafe bool ShowingChain(nint actor, hkaPose* pose, string[] bones, out Vector3 start, out Vector3 end) {
        start = end = default;
        var body = HandBody(actor);
        if(!Read(pose, BoneIndex(body, pose, bones[0]), out start, out _)) return false;
        var found = false;
        for(var i = bones.Length - 1; i > 0 && !found; i--) found = Read(pose, BoneIndex(body, pose, bones[i]), out end, out _);
        return found && Vector3.Distance(start, end) > 0.015f;
    }

    /// <summary>The crotch, for a leash clipped there (world) - the chastity cage: the flaccid penis's base (its bone)
    /// if it has one, else between the hips - out in front by / down by the settings; and the way out (front).</summary>
    internal static unsafe bool CrotchPoint(nint actor, out Vector3 point, out Vector3 outWay, LeashTune tune) {
        point = outWay = default;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale) || !HipFrame(actor, pose, out var between, out var front, out var up)) return false;
        var body = HandBody(actor);
        var at = Read(pose, BoneIndex(body, pose, FlaccidBones[0]), out var base0, out _) ? base0 : between - up * 0.04f;
        var local = at + front * tune.CrotchOut - up * tune.CrotchDown;
        point = rootAt + Vector3.Transform(local * rootScale, rootTurn);
        outWay = Vector3.Normalize(Vector3.Transform(front, rootTurn));
        return float.IsFinite(point.X);
    }

    /// <summary>Where the penis ring goes (world) - on the erect shaft, a little way along from its base (or the flaccid
    /// one, or the crotch) - and the way along the shaft there. With the usual tuning a leash goes in the measured
    /// middle (MeasuredParts.cs). The toy remote asks for the bones alone.</summary>
    internal static unsafe bool ShaftRing(nint actor, out Vector3 point, out Vector3 shaft, LeashTune tune, bool measured = true) {
        point = shaft = default;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        Vector3 local, way;
        var erect = ShowingChain(actor, pose, ErectBones, out var a, out var b);
        if(erect || ShowingChain(actor, pose, FlaccidBones, out a, out b)) {
            if(measured && MathF.Abs(tune.RingAlong - DefaultTune.RingAlong) < 0.0001f && MeasuredShaftRing(actor, tune.RingAlong, !erect, out point, out shaft, out _)) return true;
            way = Vector3.Normalize(b - a);
            local = a + (b - a) * Math.Clamp(tune.RingAlong, 0f, 1f);
        } else {
            if(!HipFrame(actor, pose, out var between, out var front, out var up)) return false;
            way = SafeNormal(front - up, Vector3.UnitZ);
            local = between - up * 0.04f + front * tune.CrotchOut;
        }
        point = rootAt + Vector3.Transform(local * rootScale, rootTurn);
        shaft = Vector3.Normalize(Vector3.Transform(way, rootTurn));
        return float.IsFinite(point.X);
    }

    /// <summary>Where the plug sits (world), the way out of the body there, and the body's left. (Measured: in the butthole, the
    /// way its canal runs - MeasuredSpots.cs. Not one that's been <paramref name="moved"/> by hand, nor with its place tuned: that's
    /// from the hip joints.)</summary>
    internal unsafe bool PlugPoint(nint actor, out Vector3 point, out Vector3 outWay, out Vector3 leftWay, bool moved = false) {
        point = outWay = leftWay = default;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        if(!Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var l, out _) || !Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var r, out _) ||
           !Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _)) return false;
        var left = SafeNormal(l - r, Vector3.UnitX);
        var up = SafeNormal(hips - (l + r) / 2, Vector3.UnitY);
        // (model: up x left = back. Not turned to the model's back: lying on a side, the hips face the other way round)
        var back = SafeNormal(Vector3.Cross(up, left), -Vector3.UnitZ);
        var local = (l + r) / 2 + back * config.LeashPlugBack - up * config.LeashPlugDown;
        var inWay = SafeNormal(-back + up * config.LeashPlugTilt, Vector3.UnitZ);
        point = rootAt + Vector3.Transform(local * rootScale, rootTurn);
        outWay = Vector3.Normalize(Vector3.Transform(-inWay, rootTurn));
        leftWay = Vector3.Normalize(Vector3.Transform(left, rootTurn));
        if(!moved && config is { LeashPlugBack: 0.07f, LeashPlugDown: 0.04f, LeashPlugTilt: 0.4f } && measuredSpots.Plug(actor, out var opening, out var canal)) {
            point = opening;
            if(canal != default) {
                outWay = -canal;
                leftWay = SafeNormal(leftWay - outWay * Vector3.Dot(leftWay, outWay), leftWay);   // (square to it)
            }
        }
        return float.IsFinite(point.X);
    }

    /// <summary>A nipple (world: 0 left, 1 right) - the breast's tip bone if there is one, a little out on from it - and
    /// the way out there. (Measured: the nipple on the skin instead, or with <paramref name="front"/> the breast's front there - MeasuredParts.cs.)</summary>
    internal unsafe bool NipplePoint(nint actor, int side, out Vector3 point, out Vector3 outWay, bool front = false) {
        if(MeasuredNipple(actor, side, config.LeashNippleSkinOut, out point, out outWay, front)) return true;
        point = outWay = default;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        var s = SideName[side];
        if(!Read(pose, BoneIndex(body, pose, $"j_mune_{s}"), out var baseAt, out _)) return false;
        var way = Vector3.UnitZ;
        var tipAt = baseAt;
        if(Read(pose, BoneIndex(body, pose, $"iv_c_mune_{s}"), out var tip, out _)) { tipAt = tip; way = SafeNormal(tip - baseAt, Vector3.UnitZ); }
        if(Vector3.Dot(way, Vector3.UnitZ) < 0.2f) way = SafeNormal(way + Vector3.UnitZ, Vector3.UnitZ);
        var hasTip = tipAt != baseAt;
        var local = tipAt + way * (config.LeashNippleOut + (hasTip ? 0 : 0.06f)) - Vector3.UnitY * config.LeashNippleDown;
        point = rootAt + Vector3.Transform(local * rootScale, rootTurn);
        outWay = Vector3.Normalize(Vector3.Transform(way, rootTurn));
        return float.IsFinite(point.X);
    }

    /// <summary>A wrist (world: 0 left, 1 right) and the way along the forearm to it.</summary>
    internal static unsafe bool WristPoint(nint actor, int side, out Vector3 point, out Vector3 along) {
        point = along = default;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        var s = SideName[side];
        if(!Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wrist, out _) || !Read(pose, BoneIndex(body, pose, $"j_ude_b_{s}"), out var elbow, out _)) return false;
        var way = SafeNormal(wrist - elbow, -Vector3.UnitY);
        point = rootAt + Vector3.Transform((wrist - way * 0.01f) * rootScale, rootTurn);
        along = Vector3.Normalize(Vector3.Transform(way, rootTurn));
        return float.IsFinite(point.X);
    }

    /// <summary>The leashed one's chest and hips (world) - the chain kept round them.</summary>
    internal static unsafe bool TorsoLine(nint actor, out Vector3 chest, out Vector3 hips, out float scale) {
        chest = hips = default; scale = 1;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        if(!Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var c, out _) || !Read(pose, BoneIndex(body, pose, "j_kosi"), out var h, out _)) return false;
        chest = rootAt + Vector3.Transform(c * rootScale, rootTurn);
        hips = rootAt + Vector3.Transform(h * rootScale, rootTurn);
        scale = rootScale.Y;
        return true;
    }

    /// <summary>A point pushed out of the round shape round the line a-b (radius r), if it's inside. Past a (the chest's
    /// end - the neck, the head above it) the shape carries straight on, as far again: there a point's pushed out
    /// sideways, level - not up over a rounded top, which sent a chain clipped at the throat (and its clip) up into the
    /// chin as it was kept further off the chest.</summary>
    internal static Vector3 OutOfBody(Vector3 p, Vector3 a, Vector3 b, float r, Vector3 outward) {
        var ab = b - a;
        var t = ab.LengthSquared() > 1e-8f ? Math.Clamp(Vector3.Dot(p - a, ab) / ab.LengthSquared(), -1, 1) : 0;
        var c = a + ab * t;
        var d = p - c;
        var length = d.Length();
        if(length >= r) return p;
        return c + (length > 1e-5f ? d / length : outward) * r;
    }

    /// <summary>The front of the throat, where a collar's ring would be (world), and the way the body faces.</summary>
    internal bool CollarPoint(nint actor, out Vector3 point, out Vector3 facing) {
        var ringWay = Vector3.Zero;
        return CollarPoint(actor, out point, out facing, ref ringWay, null);
    }

    /// <summary>The collar's ring (world) - at the front of the throat, or slid round the neck toward
    /// <paramref name="pulledTo"/> (walked from behind: the back of the neck - not the chain back through them) - and the
    /// way it faces out.</summary>
    internal unsafe bool CollarPoint(nint actor, out Vector3 point, out Vector3 facing, ref Vector3 ringWay, Vector3? pulledTo) {
        point = facing = default;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        if(!Read(pose, BoneIndex(body, pose, "j_kubi"), out var neck, out _)) return false;
        var up = Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out _) ? SafeNormal(neck - chest, Vector3.UnitY) : Vector3.UnitY;
        var forward = SafeNormal(Vector3.UnitZ - up * up.Z, Vector3.UnitZ);
        var way = forward;
        var radius = config.LeashClipForward;
        if(pulledTo is { } hand && config.LeashRingSlides) {
            // toward the hand pulling, round the neck (flat to it); eased - the ring slides, it doesn't jump
            var toHand = Vector3.Transform(hand - rootAt, Quaternion.Inverse(rootTurn)) / rootScale - neck;
            var wanted = SafeNormal(toHand - up * Vector3.Dot(toHand, up), forward);
            if(ringWay == Vector3.Zero) ringWay = wanted;
            var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
            ringWay = SafeNormal(Vector3.Lerp(ringWay, wanted, 1 - MathF.Exp(-dt * 6)), wanted);
            ringWay = SafeNormal(ringWay - up * Vector3.Dot(ringWay, up), forward);
            way = ringWay;
            // (the neck's wider front to back than it's deep at the front: the back further out)
            var behind = (1 - Vector3.Dot(way, forward)) / 2;
            radius = config.LeashClipForward + (config.LeashClipBack - config.LeashClipForward) * behind;
        }
        var local = neck + way * radius - up * config.LeashClipDown;
        point = rootAt + Vector3.Transform(local * rootScale, rootTurn);
        facing = Vector3.Normalize(Vector3.Transform(way, rootTurn));
        // (measured, and the clip left as it comes: on the neck's own skin, all the way round)
        if(config is { LeashClipForward: 0.044f, LeashClipDown: -0.004f, LeashClipBack: 0.07f } && MeasuredCollar(actor, pulledTo != null && config.LeashRingSlides ? way : default, out var onSkin)) point = onSkin;
        return float.IsFinite(point.X);
    }

    /// <summary>Inside the closed hand (world) and the way the strap runs through it (across the palm).</summary>
    internal unsafe bool FistFromBones(nint actor, int side, out Vector3 point, out Vector3 strapWay) {
        point = strapWay = default;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        if(!PalmOf(body, pose, side, out var normal, out var fingers, out var palm)) return false;
        if(config.FlipPalm) normal = -normal;
        var hand = PalmFrame.Facing(side == 0 ? MotionSide.Left : MotionSide.Right, fingers, normal, 1) with { Wrist = palm };
        point = rootAt + Vector3.Transform(hand.ModelPoint(new(config.LeashGripAlong, config.LeashGripOut, -config.LeashGripSide)) * rootScale, rootTurn);
        strapWay = SafeNormal(Vector3.Transform(Vector3.Cross(normal, fingers), rootTurn), Vector3.UnitX);
        return float.IsFinite(point.X);
    }

    /// <summary>The turn taking the axes X, Y, Z onto these three (orthonormal) ones.</summary>
    internal static Quaternion Basis(Vector3 x, Vector3 y, Vector3 z) {
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    // A player's or a minion's skin: indices last only as long as that very cloud. Clamps search just the left breast,
    // so even at the same spot they can have a different vertex from a plain clip.
    private readonly Dictionary<(nint Actor, Vector3 Spot, bool Clamps), (object Cloud, int Index, int Mirror, long Added)> spotVertexCache =
        ByAddress.Map<(nint Actor, Vector3 Spot, bool Clamps), (object Cloud, int Index, int Mirror, long Added)>(k => k.Actor);
    private const float LeashSpotSkinOut = 0.004f;   // (a hair out of the skin as it comes)

    private void RememberSpot((nint Actor, Vector3 Spot, bool Clamps) key, object cloud, int index, int mirror = -1) {
        // Dragging a clip fills this quickly. Drop the oldest spot, so the others need no fresh search.
        if(spotVertexCache.Count >= 64 && !spotVertexCache.ContainsKey(key)) {
            var oldest = key;
            var first = long.MaxValue;
            foreach(var (where, entry) in spotVertexCache)
                if(entry.Added < first) { first = entry.Added; oldest = where; }
            spotVertexCache.Remove(oldest);
        }
        spotVertexCache[key] = (cloud, index, mirror, System.Diagnostics.Stopwatch.GetTimestamp());
    }

    /// <summary>A leash's own spot on a player (world, a hair out of their skin - and as much further as set) and the
    /// way out there.</summary>
    internal unsafe bool LeashSpotNow(nint actor, Vector3 rest, float outBy, out Vector3 point, out Vector3 outWay) {
        point = outWay = default;
        RequestSkin(actor);
        if(Skin(actor) is not { } cloud || cloud.Vertices.Count == 0) return false;
        var key = (actor, rest, Clamps: false);
        int index;
        if(spotVertexCache.TryGetValue(key, out var known) && known.Cloud == cloud) index = known.Index;
        else {
            index = -1;
            var bestDistance = float.MaxValue;
            for(var i = 0; i < cloud.Vertices.Count; i++) {
                if(cloud.Vertices[i].Kind == ZoneKind.Hand) continue;
                var d = Vector3.DistanceSquared(cloud.Vertices[i].WireRest, rest);
                if(d < bestDistance) { bestDistance = d; index = i; }
            }
            RememberSpot(key, cloud, index);
        }
        if(index < 0) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var at, out var turn, out var scale)) return false;
        if(!skinNow.SkinPointNow(BodyFor(actor), pose, cloud, cloud.Vertices[index], out var model, out var normal)) return false;
        var n = SafeNormal(normal, Vector3.UnitZ);
        point = at + Vector3.Transform((model + n * (LeashSpotSkinOut + outBy)) * scale, turn);
        outWay = SafeNormal(Vector3.Transform(n, turn), Vector3.UnitZ);
        return float.IsFinite(point.X + point.Y + point.Z);
    }

    /// <summary>The skin points a clamp spot is on: the left breast's nearest to it, and its mirror on the right.</summary>
    private bool NippleVertices(nint actor, Vector3 rest, out SkinCloud cloud, out int left, out int right) {
        left = right = -1;
        cloud = null!;
        RequestSkin(actor);
        if(Skin(actor) is not { } c) return false;
        cloud = c;
        var key = (actor, rest, Clamps: true);
        if(spotVertexCache.TryGetValue(key, out var known) && known.Cloud == c) {
            left = known.Index; right = known.Mirror;
            return left >= 0 && right >= 0;
        }
        var best = float.MaxValue;
        foreach(var v in c.Vertices) {
            if(v.Kind != ZoneKind.Breasts || !v.PartBone.EndsWith("_l", StringComparison.Ordinal)) continue;
            var d = Vector3.DistanceSquared(v.WireRest, rest);
            if(d < best) { best = d; left = v.Index; }
        }
        right = left >= 0 ? MirroredVertex(c, left) : -1;
        RememberSpot(key, c, left, right);
        return left >= 0 && right >= 0;
    }

    /// <summary>A clamp's place now (world: 0 left, 1 right) on its spot on the skin, a little out of it, and its way out.</summary>
    internal unsafe bool NippleSpotNow(nint actor, Vector3 rest, int side, out Vector3 point, out Vector3 outWay, float? outBy = null) {
        point = outWay = default;
        if(!NippleVertices(actor, rest, out var cloud, out var left, out var right)) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var at, out var turn, out var scale)) return false;
        if(!skinNow.SkinPointNow(BodyFor(actor), pose, cloud, cloud.Vertices[side == 0 ? left : right], out var model, out var normal)) return false;
        var n = SafeNormal(normal, Vector3.UnitZ);
        point = at + Vector3.Transform((model + n * (outBy ?? config.LeashNippleSkinOut)) * scale, turn);
        outWay = SafeNormal(Vector3.Transform(n, turn), Vector3.UnitZ);
        return float.IsFinite(point.X);
    }

    /// <summary>A leash's spot on a minion (world, a hair out of its skin) and the way out there.</summary>
    internal bool MinionSpotNow(nint actor, Vector3 spot, out Vector3 point, out Vector3 outWay, LeashTune tune) {
        point = outWay = default;
        if(creatures.CreatureSkin(actor) is not { } cloud || cloud.Points.Count == 0) return false;
        var key = (actor, spot, Clamps: false);
        int index;
        if(spotVertexCache.TryGetValue(key, out var known) && known.Cloud == cloud) index = known.Index;
        else {
            index = -1;
            var bestDistance = float.MaxValue;
            for(var i = 0; i < cloud.Points.Count; i++) {
                var d = Vector3.DistanceSquared(cloud.Points[i].Spot, spot);
                if(d < bestDistance) { bestDistance = d; index = i; }
            }
            RememberSpot(key, cloud, index);
        }
        using var lent = Spare.List(out List<(Vector3 World, Vector3 Normal, int Index)> points);
        if(index < 0 || !creatures.CreaturePointsNow(actor, cloud, points, index)) return false;
        var (world, normal, _) = points[0];
        point = world + normal * tune.MinionOut;
        outWay = normal;
        return float.IsFinite(point.X);
    }
}
